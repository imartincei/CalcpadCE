# S3 Server

The S3 server is a shared store for CalcpadCE files, with user accounts, access levels, and version history.
Use it to keep a firm-wide library or the files of a project in one place, and reference them from any computer.

It is a separate program from the [calculation server](web-deployment.md), which always runs on your own machine.
You need the [desktop app](desktop-app.md) or the [VS Code extension](vscode-extension.md) to connect to it.

## Connecting

1. Enter the address of the server in **Settings → User → S3 Server URL**, e.g. `https://s3.example.com`.
   An **S3** tab is added to the [CalcpadCE panel](calcpadce-panel.md).
2. Open the **S3** tab and sign in with the username and password you got from your administrator.

You have to sign in again after 24 hours, or when the calculation server restarts.
Changing or clearing the URL signs you out.

## Using files from a bucket

Files are stored in buckets.
Each shared bucket is marked as a **Library** or a **Project**, which is only a label.
You also have a [bucket of your own](#your-own-bucket).

Start a path with `{s3:bucket-name}` to use a file from a bucket.
It works in `#include`, `#read`, and `<img src="...">`, and as the folder of a [path root](working-with-files.md#path-roots-project-library-and-user):

```calcpad
#LibraryPath {s3:my-lib}
#include {library}/steel/beam.cpd
#read L from {s3:job-1042}/data/loads.csv
```

To insert these lines from the **S3** tab, select a **Bucket** under **Files**, and use the **#LibraryPath**, **#ProjectPath**, **#include**, and **#read** buttons.
Enter a **Folder** and click **Refresh** to list only the files in it.

Files are downloaded when they are needed, and downloaded again only when their content changes.
A new version uploaded to the server is used the next time the file is read, within a few seconds.
The list of files in the **S3** tab is updated about every 30 seconds while the tab is open.
If the server can't be reached while you are signed in, the last downloaded copy is used.
It is not used if your access to the file is removed, or your session ends.

Files can also be added or changed directly in the Garage store, without the S3 server.
The S3 server notices them when the bucket is next listed, at most 30 seconds later, and processes their content before they are listed as changed, so allow about a minute.
Such a file has no version or ID until it is uploaded through the server.

Files downloaded to be read are temporary copies, unlike [files you check out](#where-your-copies-are-kept).
They are deleted when you sign out, and when you sign in again.
When your session ends, they are deleted once the Calcpad server finds that it has, which can be some time after it expires.
They are also deleted when the Calcpad server on your computer stops:

- **Desktop app:** closing the app stops the server. Any copies left behind are deleted the next time you open it.
- **VS Code:** windows share the server, so it stops about 10 seconds after you close the last one. To delete the copies sooner, run **Stop CalcpadCE Server** or sign out.

If the server is ended before it can delete them, such as by a crash, they are deleted the next time it starts.

!!! warning
    `#write` and `#append` to a [path with an ID](#referencing-a-file-by-id), onto a checked-out worksheet, or to a bucket while you are signed out, are an error.
    See [Writing results to a bucket](#writing-results-to-a-bucket).

## Referencing a file by ID

Every file has a **Base ID**, which stays the same for all of its versions, and an **ID**, which is different for each version.
Use one of them in place of the file name, without an extension:

| Path | File that is used |
| ---- | ----------------- |
| `{s3:my-lib}/steel/beam.cpd` | The latest version of the file with this name |
| `{s3:my-lib}/steel/<Base ID>` | The latest version, even if the file is renamed |
| `{s3:my-lib}/steel/<ID>` | Exactly this version, even after a newer one is uploaded |

Reference a file by its **ID** when a finished calculation must not change with the library.

The **Reference by** option in the **S3** tab selects which of these the **#include** and **#read** buttons insert.
The IDs of the open file are shown in the **Properties** tab.

IDs also work for **\*.cpd** and **\*.cpdz** files in a local folder, without an S3 server.
See [File metadata footer](metadata-comments.md#file-metadata-footer).

## File types

Each file has a type, which decides how it can be changed:

| Type | What it is | How it changes |
| ---- | ---------- | -------------- |
| **Project** | A calculation, image, or data file in a shared bucket. Every file starts as this | Check it out, or upload another file under the same name. The old one is archived |
| **Module** | A file that was approved for everyone to use, and the images and data files it uses | Only by a new version that is tested, vetted, and approved. Only an admin can delete it |
| **User** | A file in your own bucket | Like a project file |

An archived file is still in the version history, and its **ID** still finds it.

### Modules

A module can't be checked out, replaced, or changed in place.
To change it, submit a new version, which keeps the **Base ID** and gets a new **ID**.
Everyone keeps getting the current version until an admin approves the new one.
See [Vetting Modules](module-vetting.md) for the steps, and for how to test a version.

When a module is approved, the images and data files it uses become modules too, so they are protected the same way.
To use another image in a module, upload it under a new name, and submit a version that uses it.

After a new version is approved, worksheets that use the module by its path or **Base ID** get the new version.
Use the **ID** for a calculation that must not change.

### When a module was changed outside the server

The server keeps the SHA-256 hash of each module version from when it was submitted and approved, in its own database.
If the content in the Garage store no longer matches, because someone changed the file there directly, the hash is not updated.
Instead, the file can't be used:

- A worksheet that uses it in `#include`, `#read`, or `<img src="...">` shows an error that the module was changed directly in storage.
- The **S3** tab shows the same next to the file.
- A submitted version that was changed can't be approved.

An admin can restore the original content in Garage, for example from a backup, and the error goes away.
Otherwise, approve a new version, or delete the module and submit it again.

This also applies to a file that is marked as a module in Garage, but that this server never approved.
Back up the server's database together with the Garage data, because the hashes are only in the database.

### Your own bucket

You have a bucket of your own, named `user-` and your username, for drafts and private files.
It is created the first time you open the **S3** tab.
Only you and the admins can open it, unless an admin grants access to someone else.
It can't have modules, so submit those to a shared bucket.

## Changing a file

To change a project file a file that is already on the server, check it out.
Checking out locks the file, so that nobody else can change it, and gives you an editable copy on your computer.
Other people can still read the file, and see that you have it checked out, and since when.
A lock has no time limit, and lasts until you check the file in or cancel, or an admin releases it.

1. In the **S3** tab, select the **Bucket** under **Files**, and click **Check out** next to the file.
2. Edit the copy that opens, and save it as usual.
   The desktop app opens worksheets, **\*.csv**, **\*.tsv**, and **\*.txt** files, and shows other files, such as Excel files, in their folder to edit with their own app.
   Saving only writes the copy on your computer, and does not contact the server.
3. Upload your changes with one of the two buttons under **Checked out on this computer**:

| Button | What it does |
| ------ | ------------ |
| **Sync** | Uploads your changes as a new version. The file stays checked out to you, and stays open, so you can carry on working |
| **Check in and close** | Uploads your changes, releases the lock, closes the file, and removes your copy |

If the file has unsaved changes, it is saved first, and nothing is uploaded if it can't be saved.
If you type while a file is being sent, the file is not closed, and a message tells you that the new text was not sent.
In the desktop app, a file that is open in several windows is closed in all of them.
If it has unsaved changes only in another window, nothing is sent, and a message asks you to save it there first.

Other worksheets that use the file see your changes only after **Sync** or **Check in and close**.
This includes your own worksheets that use it through `{s3:}`.
In a copy you checked out, a relative path such as `#include steel.cpd` reads from the same bucket folder as the file, not from your computer.

### Cancelling a check-out

Click **Cancel check-out** to release the lock without uploading.
If you have changed the file, you are asked what to do with the changes:

- **Keep as local file** — save them as a separate file in a folder you choose. A **\*.cpd** or **\*.cpdz** file saved this way gets new IDs.
- **Throw away** — discard them.

Dismiss the question to keep the file checked out.
If the server can't be reached, nothing is released, and your copy is kept.

### Releasing someone else's lock

An admin of the bucket can click **Release lock** next to a file that another person has checked out, for example when they are away.
Their copy and their changes stay on their computer, but if someone else changes the file first, they have to choose which version to keep.

You can also release your own lock from a computer that does not have the copy.

### When the server has a newer version

This can happen if an admin releases your lock and someone else then uploads the file.
**Sync** and **Check in and close** then show the server's version beside yours, and ask which to keep:

- **Keep Mine** — upload your version as a new version. The other version stays in the history.
- **Keep Theirs** — discard your changes, and take the server's version.
- **Keep Both** — save your version as a separate file in a folder you choose, and take the server's version.

In VS Code, the two versions open in the diff editor, and a notification asks which to keep.
Files that are not text, such as Excel files, and compiled worksheets are not shown side by side.
Dismiss the question to change nothing.

If you check a file out again while the editor still holds unsaved text from it, the text is kept, and saving asks what to do with the newer file.

### Where your copies are kept

Your copies are kept in your user data folder, separately for each server and user:

| System | Folder |
| ------ | ------ |
| Windows | `%APPDATA%\CalcpadCE\s3-checkouts` |
| Linux | `~/.local/share/CalcpadCE/s3-checkouts` |
| macOS | `~/Library/Application Support/CalcpadCE/s3-checkouts` |

They are kept when you sign out, restart, update the app, or lose the connection.
The desktop app and the VS Code extension share them.
After you sign in, **Checked out on this computer** lists them again, and shows if a file was deleted from your computer, or if your lock was released or is now held by someone else.

Using **Save As** on a checked-out file makes a separate local file with new IDs, and the file stays checked out.

### Pasting images into a checked-out worksheet

When you paste an image into a worksheet you checked out, you are asked how to store it:

- **Embed as Base64** — put the image in the worksheet itself.
- **Upload to ./images/ folder** — upload it to an `images` folder beside the worksheet in the bucket.
- **Upload to custom path** — enter where to upload it in the bucket, relative to the folder of the worksheet, such as `../shared/logo.png`. Start with `/` for the top of the bucket.

An uploaded image is in the bucket right away, before you sync or check in the worksheet, and stays there if you cancel the check-out.
If the name is taken, you can replace the image, which archives the old one, or enter another name.
An older version of a worksheet then shows the new image too, because it refers to the image by name.
An image that a [module](#modules) uses can't be replaced.

## Uploading a new file

Open the file, and go to **Upload active file** in the **S3** tab.
Select a **Bucket**, check the **Key**, which is the folder and name of the file in the bucket, and click **Upload**.
If the key already exists, click **Replace** to upload your file under that name.
The old file is archived, and your upload is the next version of it.
You can't replace a file that is checked out, or a [module](#modules).

To upload a module, select **Submit as a module version for approval**.
See [Vetting Modules](module-vetting.md#submitting-a-version).

You can also use this to copy a file you checked out, by uploading it under another key.
The copy is a new file, with a new **Base ID** and **ID**, and starts at version 1.
It is not linked to the original, so later changes to one don't affect the other.
The original stays checked out, and your changes to it are not uploaded until you sync or check it in.

The key must work as a file path on Windows, macOS, and Linux:

- Folder and file names can't contain control characters or `:`, `*`, `?`, `"`, `<`, `>`, or `|`, can't end in a dot or a space, and can't be Windows device names such as `CON` or `COM1`.
- The first folder can't be `.versions`.
- A file name can't be an ID without an extension, an ID followed by `.s3version` and an optional extension, or end in `.download`.
- A new key can't differ from an existing one only in upper and lower case, or be both a file and a folder.

A **\*.cpdz** file can only be uploaded with a key ending in `.cpdz`.

Each upload is stored as a new version, and the older versions are kept.
The new ID and version are written to the [metadata footer](metadata-comments.md#file-metadata-footer) of the open file, so save it after uploading.

## Writing results to a bucket

`#write` and `#append` can write to a bucket while you are signed in, either with a `{s3:}` path, or with a relative path in a file you checked out:

```calcpad
#write R to {s3:job-1042}/out/reactions.csv
```

Nothing is uploaded on its own.
The result is saved on your computer, and listed under **Pending outputs** in the **S3** tab, with the worksheet that wrote it, when it was written, and whether it is a new file or replaces one on the server.

| Button | What it does |
| ------ | ------------ |
| **Open** | Open the written file |
| **Upload** | Upload it to the bucket, and remove it from the list |
| **Discard** | Delete it without uploading, after a confirmation |
| **Upload all** | Upload every pending output, and report each one that could not be uploaded |

Until you upload an output, only the worksheet that wrote it reads it back.
All other worksheets, including yours and other people's, see the server's version.
If the server's file changed since the output was written, **Upload** shows both versions and asks which to keep.
**Keep Theirs** drops your output.
If the server's file was deleted after the output was written, **Upload** can't send it, so open it to save a copy elsewhere, and then discard it.
You can't check out a file while an output is pending for it.

A result that is the same as the server's version is not listed, so calculating again without changes adds nothing.
If you have the data file checked out, `#write` and `#append` change your copy instead, and it is uploaded when you sync or check in.

Pending outputs are kept like your checked-out copies, until you upload or discard them.

## Portable packages

A portable package of a worksheet that uses a bucket contains copies of the files from it, and can be opened without signing in.
A `#LibraryPath` or `#ProjectPath` that pointed to a bucket is changed to a folder in the package.

## Deleting a file

A file that someone else has checked out can't be deleted, and only an admin can delete a [module](#modules).
Deleting a file keeps its versions.
They can still be referenced by **ID**, but no longer by name or **Base ID**.
If you upload a file with the same key again, its version numbers continue from the deleted file.

## Access levels

| Role | Can do |
| ---- | ------ |
| **Viewer** | Read files, and test module versions |
| **Contributor** | Also check out, upload, and delete files, and submit module versions |
| **Admin** | Also approve and delete modules, release other people's locks, and manage buckets, users, and grants |

**QA rights** are separate from the role.
A user who has them can vet module versions, except their own, in every bucket they can read.

A user's role applies to all shared buckets, unless the user has a grant for a specific bucket.
A grant replaces the role for that bucket, and a grant of `None` blocks access to it.
Admins always have full access.
The last active admin can't be removed, demoted, or deactivated.

## Running the server

The server runs in Docker, together with a [Garage](https://garagehq.deuxfleurs.fr/) S3 store.
From a copy of the CalcpadCE repository:

```bash
cd Calcpad.Web/s3-server
cp .env.example .env
```

Fill in the empty values in `.env`, which are the secrets and the admin password.
You can generate each secret with `openssl rand -hex 32`.
Then start the server:

```bash
docker compose up --build
```

It listens on port `9430`, which you can change with `S3_SERVER_PORT`.
The first admin account is created from `ADMIN_USERNAME` and `ADMIN_PASSWORD`.

!!! warning
    The server itself uses plain HTTP. Put it behind a reverse proxy with HTTPS before you use it outside a trusted network.

### Managing buckets and users

Admins can create buckets in the **S3** tab.
A bucket can't be deleted while it has files or old versions, including versions of deleted files.
Users and grants are managed through the API.
For example, sign in and use the returned `token` to add a user:

```bash
curl http://localhost:9430/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"username": "admin", "password": "<password>"}'

curl http://localhost:9430/api/auth/register \
  -H "Authorization: Bearer <token>" \
  -H "Content-Type: application/json" \
  -d '{"username": "jsmith", "email": "jsmith@example.com", "password": "<password>", "role": "Viewer"}'
```

Add `"isQa": true` to give the user QA rights.
To change it for an existing user, look up the `id` of the user, and send the new value:

```bash
curl http://localhost:9430/api/users -H "Authorization: Bearer <token>"

curl -X PUT http://localhost:9430/api/users/<id> \
  -H "Authorization: Bearer <token>" \
  -H "Content-Type: application/json" \
  -d '{"isQa": true}'
```

All routes and configuration variables are listed in [Calcpad.Web/s3-server/README.md](https://github.com/imartincei/CalcpadCE/blob/main/Calcpad.Web/s3-server/README.md).

## See also

- [Vetting Modules](module-vetting.md) · [Working with Files](working-with-files.md) · [Metadata Comments](metadata-comments.md) · [The CalcpadCE Panel](calcpadce-panel.md)
