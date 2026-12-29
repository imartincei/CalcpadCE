# Command Line

The desktop app and the VS Code extension now include a command line interface.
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
| `-b` | Write only the report body as HTML, without the page styles, for embedding in another page |

- Exports are [reports](exports.md#export-variants): `#pre` content is hidden and `#post` content is shown. With `-b`, both are shown.
- `#write` and `#append` write their files.
- Local images are embedded in HTML and PDF output.
- PDF export needs a [Chromium-based browser](exports.md#browser-requirement). Page setup comes from the document's [`pdf` metadata comment](metadata-comments.md#pdf-export-settings).
- The exit code is `1` if the export fails. Errors inside the calculation appear in the report instead.

## Settings

Calculation and plot settings are stored in `Settings.xml`, separately from the editors' settings.
Type `SETTINGS` at the prompt to edit them.

| Platform | Location |
| -------- | -------- |
| Windows | `%APPDATA%\CalcpadCE\Cli\Settings.xml` |
| Linux, macOS | `.config/calcpad/Settings.xml` in your documents folder |
