# Working with Files

Input data in CalcpadCE can be saved to disk and reused multiple times.
The supported file formats are:

| Format | Contents | Editable |
| ------ | -------- | -------- |
| **\*.cpd** | A CalcpadCE file, saved as plain text | Yes |
| **\*.cpdz** | A [compiled worksheet](exports.md#save-as-compiled-worksheet) with everything it depends on built in | No, only the input values |

Because a **\*.cpd** file is plain text, it can also be compared and tracked with version control tools.
Values entered into an [input form](ui-mode.md) and other document data are stored in a [metadata footer](metadata-comments.md#file-metadata-footer) at the end of the file, which the editor hides by default.

A **\*.cpdz** file opens as its input form, and the code inside the CalcpadCE file cannot be modified.
Values entered into it can still be saved back into the file.
It is created from a **\*.cpd** file with **Save Compiled…** on the **Export** tab, so you keep working on the editable original.

To hand a document to someone who needs to read or edit it, along with every file it includes, reads, or shows, export a [portable package](exports.md#export-portable-package) instead.

## New, Open, and Save

Files are created, opened, and saved the same way as in other programs, with **Ctrl+N**, **Ctrl+O**, and **Ctrl+S**.
If you close a file with unsaved changes, you will be prompted to save it first.

- **Desktop app** - several files can be open at once in tabs, and the **Files** tab of the side panel browses a folder.
  See [Desktop App → Working with tabs](desktop-app.md#working-with-tabs) and [Opening files](desktop-app.md#opening-files).
- **VS Code** - files are opened and saved as any other file in VS Code.
  A file with a **\*.cpd** extension is recognized as a CalcpadCE file automatically.
  See [VS Code Extension → Your first document](vscode-extension.md#your-first-document).

## Other Files

A CalcpadCE file can use other files:

- `#include` inserts another CalcpadCE file, so shared constants, functions, and macros can be kept in one place.
- `#read`, `#write`, and `#append` read and write matrix data in text, CSV, and Excel files.
- Images are shown with an HTML `<img>` tag.

See [Modules (Include)](programming.md#modules-include), [Import/Export of External Data](programming.md#importexport-of-external-data), and [Images](reporting.md#images).

Their paths can be absolute, relative to the CalcpadCE file, or start with a path root.

### Path roots: `{project}`, `{library}`, and `{user}`

Path roots replace the part of a path that is specific to your machine.
You can use them in `#include`, `#read`, `#write`, `#append`, and `<img src="...">`:

```calcpad
#ProjectPath C:/Jobs/1042
#LibraryPath %APPDATA%/Calcpad/lib
#include {library}/steel/aisc.cpd
#read L from {project}/data/loads.csv
#write R to {project}/out/results.csv
'<img src="{user}/logo.png">
```

| Root | Folder | Declared with |
| ---- | ------ | ------------- |
| `{project}` | The folder of the current job or document, for files that change from project to project | `#ProjectPath folder` |
| `{library}` | A shared folder of reusable files, such as a firm-wide function or materials library | `#LibraryPath folder` |
| `{user}` | The home folder of the current user: `%USERPROFILE%` on Windows, `$HOME` on macOS/Linux | Always available |

To keep edits to a central library from breaking older files, point `#LibraryPath` to a project-specific copy of it.

The following rules apply to `#ProjectPath` and `#LibraryPath`:

- **Declare each one only once per document.** A second declaration of the same root is an error. In files that you intend to `#include` elsewhere, put the declarations in a `#local` section.
- **Declare before first use.** An `#include` that uses a root above its declaration is an error.
- **The folder has to exist.** Otherwise, the declaration is an error.
- **A relative folder starts from the file that declares it.** If an included module declares `#ProjectPath .`, it means the module's own folder, not that of the document that includes it.
- **The folder can start with `{user}`**, e.g. `#LibraryPath {user}/calcpad/lib`.

### Environment variables

`%VAR%` is expanded in all of the above paths, with or without a path root, on every platform including macOS and Linux:

```calcpad
#include %APPDATA%/Calcpad/scratch/notes.cpd
```
