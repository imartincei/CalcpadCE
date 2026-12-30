# Installation

CalcpadCE comes in two editions:

| Edition | Platforms | Download |
| ------- | --------- | -------- |
| [Desktop app](desktop-app.md) | Windows, Linux | Installer or portable build from the [Releases page](https://github.com/imartincei/CalcpadCE/releases/latest) |
| [VS Code extension](vscode-extension.md) | Windows, Linux, macOS | `.vsix` package from the [Releases page](https://github.com/imartincei/CalcpadCE/releases/latest) |

## Choosing an edition

Both editions have the same [editor](calcpadce-editor.md), [side panel](calcpadce-panel.md), preview modes, linting, and [exports](exports.md).
They run the same calculation engine as a local server, so both work offline and open files directly from your computer.

They differ in the following:

| | Desktop app | VS Code extension |
| --- | --- | --- |
| **Best for** | Users who are less comfortable with developer tools | Developers, and anyone who already works in VS Code |
| **Platforms** | Windows, Linux | Windows, Linux, macOS |
| **Interface** | Streamlined for CalcpadCE. Looks slightly different on each operating system | The same on every operating system, but more cluttered, as VS Code supports more than CalcpadCE |
| **Size and speed** | Smaller install, lightweight and fast | Larger install if you don't have VS Code yet, slower and uses more memory |
| **Windows** | Tabs can be moved between windows, and each window can be split in two | Any number of windows and editor columns, but managing them is more complex |
| **Input forms** | Input mode takes over the window | The form opens as a panel beside the editor |
| **Opening files** | Better file opening from the system file explorer | Opened like any other file in VS Code |
| **Integrations** | Built-in [agent chat](desktop-app.md#agent-chat). No terminal, Git, or extensions | Terminal, Git, GitHub Copilot, Claude Code, and the rest of the VS Code extension library |

## Desktop app

On Windows, the easiest way to install the desktop app is with [winget](https://learn.microsoft.com/en-us/windows/package-manager/winget/).
Open a terminal and run:

```powershell
winget install -e --id Imartincei.CalcpadCE
```

Alternatively, download the setup program, the `.msi` installer, or the portable `.zip` build from the Releases page.
Linux packages are available for Debian (`.deb`), Fedora (`.rpm`), and Arch.

See [Desktop App → Installing](desktop-app.md#installing) for the runtimes each package needs and how to install for one user or for everyone.

## VS Code extension

The extension runs in Visual Studio Code or VS Codium on any platform VS Code supports, including macOS.
It needs the .NET 10 runtime, which VS Code offers to install if it is missing.

See [VS Code Extension → Installing the extension](vscode-extension.md#installing-the-extension) for the steps.

## PDF export

Both editions render PDF exports with a **Chromium-based browser** (Chrome, Edge, or Chromium).
If none is found, CalcpadCE offers to download one that it uses only for exports.
See [Exports → Browser requirement](exports.md#browser-requirement).

## Command line

Both editions include a [command line interface](command-line.md) that exports reports without opening a window.

## Other editors

Syntax highlighting definitions for [Notepad++, Sublime Text, and CudaText](https://github.com/imartincei/CalcpadCE/tree/main/Setup/Syntax-for-external-editors) are also available.
They only color the code, so you still need one of the editions above to calculate and preview the results.
