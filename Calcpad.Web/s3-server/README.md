# Calcpad S3 Server

User docs are in [docs/s3-server.md](../../docs/s3-server.md).

A shared library and project store for Calcpad worksheets.
It is an ASP.NET Core API (`Calcpad.S3Server`) in front of [Garage](https://garagehq.deuxfleurs.fr/), accessed through the AWS S3 SDK, with a SQLite user store.

The desktop app and VS Code don't talk to this server directly.
The local Calcpad server signs in through `/api/s3` (see [../backend/API_SCHEMA.md](../backend/API_SCHEMA.md)) and mirrors files into an `s3cache/` folder next to its `logs/` folder.
The mirrored files are deleted when the sign-in ends or the local server stops, and a killed server's files are deleted when a server next starts.
[Working copies](../backend/API_SCHEMA.md#check-out-and-working-copies) of checked-out files are kept in a separate folder, which none of that cleanup touches.

## Run

```sh
cp .env.example .env    # fill in the empty values
docker compose up --build
```

Compose refuses to start while a secret is empty.
Generate `GARAGE_RPC_SECRET`, `GARAGE_ADMIN_TOKEN`, and `JWT_SECRET` with `openssl rand -hex 32`.

On every start, `garage-init` (built from `Dockerfile.init`) assigns the Garage layout if there is none, ensures an access key that is allowed to create buckets, and writes the key to a volume that the S3 server reads.
If it fails, the S3 server does not start; see `docker compose logs garage-init`.
The S3 server seeds an admin user from `ADMIN_USERNAME`/`ADMIN_PASSWORD` when the user store is empty.
The API listens on `http://localhost:9430` (set with `S3_SERVER_PORT`).

## Worksheets

| Syntax | Meaning |
|--------|---------|
| `#LibraryPath {s3:my-lib}`<br>`#ProjectPath {s3:job-1042}` | Point a path root at a bucket |
| `#include {s3:my-lib}/steel/beam.cpd` | The latest version, by path |
| `#include {library}/steel/<baseId>` | The latest version of that file |
| `#include {library}/steel/<id>` | That exact version |
| `#read M from {s3:my-lib}/data/<id>` | Data files work by id too. The extension comes from the resolved file |

A path segment with no extension that parses as a GUID is looked up by id:

- **Locally:** the `.cpd`/`.cpdz` footers in that folder are scanned.
- **On S3:** the object metadata under that prefix is searched.

## Versions and ids

Every upload does the following:

- Keeps the file's `baseId`. It comes from the existing object, or the file's footer on the first upload, or is generated.
- Bumps `version`.
- Assigns a new `id`.

These, plus `lastUpdatedBy`/`lastUpdatedAt`, are written to both the worksheet's `fileInfo` footer and the S3 object metadata (`x-amz-meta-base-id`, `-id`, `-version`, `-sha256`, …).

Garage has no bucket versioning, so the previous version is copied to `.versions/{key}/{id}{ext}` before it is overwritten.

Uploading content that is already the latest version (as stored, or as it was sent) returns that version without adding one, so a retry after a lost reply succeeds.

Deleting a file archives its latest version first.
Its version ids keep working, but its `baseId` and path no longer resolve.
Uploading to the same path again continues the version numbers.

## Check-out locks

A lock belongs to one user per bucket and key, is stored in SQLite, and has no expiry.
Keys are case-sensitive.

- `PUT /api/buckets/{b}/locks/{key}` takes it (Contributor or higher), and returns `{ lock, alreadyHeld, info }`, where `lock` is `{ key, lockedBy, lockedAt, own }` and `info` is the latest version's `ObjectInfo` with its `sha256`. A missing key is 404, and another user's lock is 423 with `lockedBy` and `lockedAt`.
- `DELETE /api/buckets/{b}/locks/{key}` releases it, for the owner or a bucket Admin, and is 204 when there is no lock. Anyone else gets 423. With `?own=true`, another user's lock is left alone, the reply is 204, and no bucket access is needed.
- `GET /api/buckets/{b}/locks` lists the bucket's locks (Viewer).

Uploading to an existing key needs the caller's lock (423 otherwise) and the version the content is based on (409 otherwise), for data files too.
`If-Match` names that version by `id` or `sha256`; without it, a worksheet's footer `id` is used.
Files put straight into Garage have no id, so use the `sha256`.
`If-Match` on a key that no longer exists is 409.
A successful upload releases the lock, unless the request has `X-Calcpad-Keep-Lock: true`.
A new key needs no lock.
With `If-None-Match: *`, an existing key is 409 with `code: "exists"`, except for a repeat of its content by someone who holds no lock on it.
A lock on a key that was removed straight from Garage blocks nothing.
Changing a user's role or grant to below Contributor releases their locks in the affected buckets, as deactivating them does.

Deleting a file that someone else has locked is refused (423), and deleting one you have locked drops the lock.
Deleting or deactivating a user, or deleting a bucket, drops their locks.

## File types

`type` in `ObjectInfo` and in the change list is one of:

- `project`: any file in a shared bucket, until it is approved as a module.
- `module`: a file registered in the `ModuleVersions` table, or one whose S3 metadata claims to be.
- `user`: any file in a personal bucket.

**Replacing.** `PUT …/objects/{key}` with `X-Calcpad-Replace: true` and `If-Match` needs no lock, and archives the old version.
It is 423 while anyone has the file checked out, including the caller.
A 409 with `code: "exists"` has `current: { id, version, updatedBy, updatedAt }`, whose `id` goes in `If-Match`.

**Personal buckets.** `GET /api/buckets` creates the caller's bucket, `user-{username}`, if there is none.
Its owner is a Contributor in it, and other users have no access without a grant.
It keeps its files when the user is deleted.

### Modules

A lock, an upload, or a delete by anyone but an Admin is 409 with `code: "module"` for a module.

1. `PUT …/modules/{key}` stores a version under `.versions/`, with `state: "submitted"`. Only its own id finds it.
   The content has to be based on the latest version, or on an earlier submission that was (409 `outdated`).
   Its images and data files need a `{s3:bucket}` path in the same bucket, because the engine looks for relative ones beside the including worksheet.
   Its includes have to be approved modules in the same bucket, and can be relative (400).
2. `PUT …/submissions/{id}/testing` and `…/vetting`, with `{ approved, note? }`, set the caller's result, and `DELETE` removes it.
   `approved: false` asks for changes, and needs a note.
   `vetting` needs `isQa`, can't be the submitter, and is 409 `not_tested` until testing is approved.
   Each stage has a `status`: `pending` without results, `changes_requested` if any result asks for changes, and `approved` otherwise.
   When testing stops being approved, vetting approvals are removed.
3. `POST …/submissions/{id}/approve` needs both stages approved (409 `not_vetted`).
   It archives the current version, writes the submitted bytes to the key, and registers the images and data files as modules.
   It is 409 `files_changed` if one of those changed after the submission.
4. `POST …/submissions/{id}/reject` keeps the version in the history, but its id no longer resolves.

### Changes made straight in Garage

`ModuleVersions` holds the SHA-256, id, baseId, and version of every submitted, approved, and archived module file.
These are always reported from the database, and the S3 metadata is ignored for them.
When the ETag of a module differs from the registered one, its content is hashed.
If the hash differs too, the entry has `altered: true`, still with the registered `sha256`, and its content is 409 with `code: "module_changed"`.
Writing the original bytes back clears it.

An object with `type: module` in its metadata but no row is `altered` too.
Restoring Garage without the matching `s3server.db` therefore blocks every module.

## Change list and hashes

This contract needs only HTTP and JSON, so any client can use it, including a browser.
The local Calcpad server and the explorer are two such clients.

`GET /api/buckets/{bucket}/changes` returns every current and archived version whose hash is known:

```json
{
  "revision": "9c1f…",
  "objects": [
    { "key": "steel/beam.cpd", "sha256": "4be0…", "id": "…", "baseId": "…", "version": 3, "latest": true,
      "lockedBy": "alice", "lockedAt": "2026-01-05T10:00:00.0000000Z",
      "type": "project", "state": null, "altered": false }
  ]
}
```

- The response has `ETag: "<revision>"`, which changes when anything in the list changes.
  Send it back in `If-None-Match` to get **304** with no body while nothing has changed.
- `sha256` is the lowercase hex SHA-256 of the content.
- `lockedBy` and `lockedAt` are on the latest version of a checked-out file, and null otherwise.
- `state` is `submitted` for a module version waiting for approval. Rejected versions are not listed.
- `altered` is true for a module whose content must not be used. Its `sha256` is the approved one.
- An id names that exact version, and a baseId names the latest version, searched under a folder.
  `Calcpad.Core.S3ChangeList` implements this rule.
- A **403** or **404** means the bucket is no longer readable.

Content comes from `GET …/objects/{key}` or `GET …/ids/{id}/content`, with `X-Calcpad-Key` (percent-encoded), `X-Calcpad-Id`, `X-Calcpad-Base-Id`, `X-Calcpad-Version`, `X-Calcpad-Latest`, and `X-Calcpad-Sha256`.
Compare a download with its hash.
`X-Calcpad-Sha256` is missing while the hash is still being computed, and the key is then missing from the change list, so request it directly.

The server does not send CORS headers yet.
A browser client on another origin would need the `Authorization`, `Content-Type`, `If-Match`, and `If-None-Match` request headers allowed, and `ETag`, `Content-Length`, and the `X-Calcpad-*` response headers exposed.

### Objects put straight into Garage

Uploads and deletes through this server update its index at once.
Other changes are found by comparing the bucket listing, at most every 30 seconds per bucket, when a request needs it.
A direct change noticed by a request for that key refreshes the listing sooner.

An object without a current `sha256` is read once in the background, and the hash is saved in its S3 metadata by copying it onto itself, keeping its content type and other metadata.
It gets no id, baseId, or version.
The copy is conditional on the ETag, so an object replaced in the meantime is left alone.
A failed hash is tried again at the next refresh.

The `sha256-etag` metadata holds the ETag of the content that was hashed.
A `sha256` counts only while that matches the object's ETag, so a tool that rewrites content can safely keep the old metadata.
A `sha256` without `sha256-etag` is computed again once.

## Keys

Clients mirror keys to local files, so the server rejects keys that are not portable file paths:

- Empty, `.`, or `..` segments, and segments ending in a dot or a space.
- Control characters, `:`, `*`, `?`, `"`, `<`, `>`, `|`, and Windows device names such as `CON` or `COM1`.
- A first segment of `.versions`.
- A file name that is a GUID without an extension, is `<guid>.s3version` with or without an extension, or ends in `.download`.
- A new key that differs from an existing one only in case, or that would be both a file and a folder.

Bucket names cannot be Windows device names.

A bucket can only be deleted when it is empty, and archived versions count.

## Access levels

Users have a global role: `Viewer` (read), `Contributor` (upload and delete), or `Admin` (buckets, users, and grants).
`isQa` on a user allows vetting module versions, and is set with `POST /api/auth/register` or `PUT /api/users/{id}`.
A per-bucket grant overrides the global role, and a `None` grant denies access.
Global admins are always admins.

Role changes, deactivation, and deletion apply to the next request, not when the token expires.
The last active admin cannot be demoted, deactivated, or deleted.

## Server ID

The database holds a GUID for the server, which is created at the first start, never changes, and is returned by the login reply as `serverId`.
Clients use it, not the URL, to tell servers apart and to find a user's checked-out files.
They refuse to sign in to a server that sends none.
If you copy the database to set up a second server, delete the row in the `ServerInfo` table of the copy, so that it gets its own ID at the next start.

## API

All routes except login require `Authorization: Bearer <token>`.

| Route | Role |
|-------|------|
| `POST /api/auth/login` | — |
| `POST /api/auth/register`, `GET\|PUT\|DELETE /api/users[/{id}]` | Admin |
| `GET /api/auth/profile` | any |
| `GET /api/buckets` | lists the buckets you can read |
| `POST /api/buckets` `{ name, kind: "Library"\|"Project" }`, `DELETE /api/buckets/{b}` | Admin |
| `GET\|PUT /api/buckets/{b}/grants`, `DELETE /api/buckets/{b}/grants/{userId}` | Admin |
| `GET /api/buckets/{b}/objects?prefix=&versions=` | Viewer |
| `GET /api/buckets/{b}/changes` (supports `If-None-Match`) | Viewer |
| `GET /api/buckets/{b}/objects/{key}` (supports `If-None-Match: <id>`), `GET /api/buckets/{b}/meta/{key}` | Viewer |
| `PUT /api/buckets/{b}/objects/{key}` (supports `If-Match`), `DELETE …/objects/{key}` | Contributor |
| `GET /api/buckets/{b}/locks` | Viewer |
| `PUT /api/buckets/{b}/locks/{key}` | Contributor |
| `DELETE /api/buckets/{b}/locks/{key}?own=` | the lock's owner, or Admin |
| `GET /api/buckets/{b}/ids/{guid}[/content]?prefix=` | Viewer |
| `GET /api/buckets/{b}/ids/{baseId}/versions` | Viewer |
| `PUT /api/buckets/{b}/modules/{key}` (supports `If-Match`) | Contributor |
| `GET /api/buckets/{b}/submissions` | Viewer |
| `GET /api/buckets/{b}/ids/{id}/reviews` | Viewer |
| `PUT\|DELETE /api/buckets/{b}/submissions/{id}/testing` | Viewer |
| `PUT\|DELETE /api/buckets/{b}/submissions/{id}/vetting` | Viewer with `isQa` |
| `POST /api/buckets/{b}/submissions/{id}/approve` | Admin |
| `POST /api/buckets/{b}/submissions/{id}/reject` | Admin, or the submitter |

## Configuration

| Variable | Description |
|----------|-------------|
| `Jwt__Secret` | Required, at least 32 characters |
| `Admin__Username`, `Admin__Password` | Seed admin, used only when no users exist |
| `S3__ServiceURL`, `S3__AccessKey`, `S3__SecretKey`, `S3__Region` | Garage connection. Docker sets these from `garage-init` |
| `Data__Path` | SQLite file. Default `data/s3server.db` |
