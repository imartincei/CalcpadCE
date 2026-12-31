# Command Line

The desktop app and the VS Code extension include a command line interface.
It uses the same calculation engine as the editors, so it renders the same reports without opening a window.

## Starting it

| Edition | Command |
| ------- | ------- |
| Desktop app on Linux | `calcpad` |
| Desktop app on Windows | `Cli.exe` in the installation folder or the portable folder |
| VS Code extension | `calcpad` in a new integrated terminal, once the extension has started its server |

Without arguments, it opens an interactive prompt.
Type `HELP` there for the available commands.

## Exporting a worksheet

```shell
calcpad beam.cpd
calcpad beam.cpd pdf
calcpad beam.cpd reports/beam.docx -s
```

The first command writes `beam.html`, the second `beam.pdf`, and the third a Word document at the given path.
The input can be a CalcpadCE file (`.cpd`), a compiled worksheet (`.cpdz`), or a text file (`.txt`).

| Option | Meaning |
| ------ | ------- |
| `-s` | Silent: don't open the output, and don't wait for a key after an error |
| `-b` | Write only the page body as HTML, without the page styles, for embedding in another page |
| `--preview` | Export the preview, which also shows `#pre` content |
| `--input` | Export the input form (HTML and PDF only) |
| `--unwrapped` | Export the CalcpadCE file with macros and `#include`s expanded (HTML and PDF only) |

- Exports are reports, with `#pre` content hidden and `#post` content shown, unless you choose another [variant](exports.md#export-variants). Use only one variant at a time.
- `#write` and `#append` write their files.
- Local images are embedded in HTML and PDF output.
- PDF export needs a [Chromium-based browser](exports.md#browser-requirement). Page setup comes from the document's [`pdf` metadata comment](metadata-comments.md#pdf-export-settings).
- The exit code is `1` if the export fails. Errors inside the calculation appear in the report instead.

## Settings

Calculation and plot settings are stored in `Settings.xml`, in the same folder as the settings of the app the command line came with.
The command line does not read the app's own settings, and the app does not read `Settings.xml`.
Type `SETTINGS` at the prompt to edit them.

| Edition | Location |
| ------- | -------- |
| Desktop app on Windows | `%APPDATA%\org.calcpad-ce.desktop\settings` |
| Desktop app on Linux | `~/.local/share/org.calcpad-ce.desktop/settings` |
| VS Code extension | The `settings` folder in the extension's global storage |

To use another folder, set the `CALCPAD_SETTINGS_DIR` environment variable.
