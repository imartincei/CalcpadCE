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

## Using files from a bucket

Files are stored in buckets.
Each bucket is marked as a **Library** or a **Project**, which is only a label.

Start a path with `{s3:bucket-name}` to use a file from a bucket.
It works in `#include`, `#read`, and `<img src="...">`, and as the folder of a [path root](working-with-files.md#path-roots-project-library-and-user):

```calcpad
#LibraryPath {s3:my-lib}
#include {library}/steel/beam.cpd
#read L from {s3:job-1042}/data/loads.csv
```

To insert these lines from the **S3** tab, select a **Bucket** under **Files**, and use the **#LibraryPath**, **#ProjectPath**, **#include**, and **#read** buttons.
Enter a **Folder** and click **Refresh** to list only the files in it.

Files are downloaded when they are needed, and checked for a newer version at most every 30 seconds.
If the server can't be reached while you are signed in, the last downloaded copy is used.

!!! warning
    `#write` and `#append` do not upload to a bucket. Write to a local folder instead.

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

## Uploading a file

Open the file, and go to **Upload active file** in the **S3** tab.
Select a **Bucket**, check the **Key**, which is the folder and name of the file in the bucket, and click **Upload**.

Each upload is stored as a new version, and the older versions are kept.
The new ID and version are written to the [metadata footer](metadata-comments.md#file-metadata-footer) of the open file, so save it after uploading.

The upload is rejected if your file is not based on the latest version in the bucket, for example because someone else has uploaded in the meantime.
Get the latest version and repeat your changes in it, or click **Force overwrite** to upload your file anyway.
The version you overwrite is still kept.

## Access levels

| Role | Can do |
| ---- | ------ |
| **Viewer** | Read files |
| **Contributor** | Also upload and delete files |
| **Admin** | Also manage buckets, users, and grants |

A user's role applies to all buckets, unless the user has a grant for a specific bucket.
A grant replaces the role for that bucket, and a grant of `None` blocks access to it.
Admins always have full access.

## Running the server

The server runs in Docker, together with a [Garage](https://garagehq.deuxfleurs.fr/) S3 store.
From a copy of the CalcpadCE repository:

```bash
cd Calcpad.Web/s3-server
cp .env.example .env
```

Replace every value in `.env`, and start the server:

```bash
docker compose up --build
```

It listens on port `9430`, which you can change with `S3_SERVER_PORT`.
The first admin account is created from `ADMIN_USERNAME` and `ADMIN_PASSWORD`.

!!! warning
    The server itself uses plain HTTP. Put it behind a reverse proxy with HTTPS before you use it outside a trusted network.

### Managing buckets and users

Admins can create buckets in the **S3** tab.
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

All routes and configuration variables are listed in [Calcpad.Web/s3-server/README.md](https://github.com/imartincei/CalcpadCE/blob/main/Calcpad.Web/s3-server/README.md).

## See also

- [Working with Files](working-with-files.md) · [Metadata Comments](metadata-comments.md) · [The CalcpadCE Panel](calcpadce-panel.md)
