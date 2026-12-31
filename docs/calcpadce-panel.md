# The CalcpadCE Panel

> The panel described here is the same in the [VS Code extension](vscode-extension.md) and [desktop app](desktop-app.md) — it is built from one shared set of components. Where a host behaves differently, it is called out below.

The **CalcpadCE panel** is the tabbed sidebar that sits beside the editor.
It shows what your document defines, lets you insert symbols and snippets, controls the calculation and plot settings, and drives export.
Because every CalcpadCE frontend embeds the same panel, the tabs and settings are identical everywhere; only how you open it differs:

* **VS Code** — click the **CalcpadCE** icon in the activity bar. The view title bar has buttons to refresh and stop the background calculation engine.
* **Desktop app** — press **Ctrl+Shift+B** or use the sidebar reveal button.

## Panel tabs

The **CalcpadCE** view is organized into tabs:

| Tab | What it does |
| --- | ------------ |
| **Insert** | Searchable palette of symbols, built-in functions, and snippets. Click an item to insert it at the cursor. Includes an **Insert Image** button and a Symbol Palette. |
| **TOC** | Live table of contents built from your document headings. Click a heading to jump to that line. |
| **Settings** | All calculation, plot, unit, PDF export, theme, editor, formatting, and linter settings, plus named configurations. See [Settings Documentation](settings.md). |
| **Variables** | Everything defined in the document — macros, variables, functions, and custom units — with types and signatures. Click an entry to insert it; each is searchable. |
| **Properties** | Form-based editor for the [metadata comment](metadata-comments.md) at the cursor — descriptions, parameter/return types, per-file settings, lint-ignore, and per-document PDF export settings. Also allows editing #UI JSON, #settings JSON, and the UI Overrides line. |
| **Export** | PDF / HTML / Word save actions, grouped by which rendering they capture, plus per-plot and ZIP image exports and the portable formats. See  [Exports Documentation](exports.md). |
| **S3** | Sign in to an S3 server, insert references to its files, check files out to change them, and upload new ones. Only shown when **S3 Server URL** is set. See [S3 Server](s3-server.md). |

While a [`#UI` input form](ui-mode.md) (or a compiled `.cpdz` worksheet) is the active document, **Insert**, **Variables**, and **Properties** go inactive — they act on the document source, which the form doesn't edit.
**TOC**, **Settings**, and **Export** stay available.
**Prettify Document** is disabled in input mode.

### Insert

A searchable palette grouped by category.
Typing filters the list; clicking an item inserts it at the cursor.
Function entries insert with placeholders.
The **Symbol Palette** section is a condensed version of the symbols dropdown that allows inserting symbols by how they appear in the text.
An **Insert Image** button opens a file picker and inserts an `<img>` tag with the selected path.
Press **Alt+I** to jump to the search field.

Click the ☆ beside an item to add it to the **Favorites** section at the top of the tab.
Favorites are also listed first in autocomplete, marked with ★.

Click the **~** beside an item to add or remove its [quick-type](calcpadce-editor.md#quick-type-symbols) keys.
A key that is already used by another item can't be saved.

#### Custom snippets

**Custom Snippets** is the last category in the tab, and its items also show in autocomplete.
Click **Add custom snippet** to create one, or use **Save as Custom Snippet** from the [Variables](#variables) tab or the editor's right-click menu.

Like built-in items, each custom snippet has:

* **Name**, **Description**, and **Example**
* **Type** — Text, Function, Macro, Variable, or Unit
* **Inserted text** — `§` marks where each parameter goes
* **Parameters** — a name, type, and description for each, filling the `§` placeholders in order
* **Return type** (functions) or **Value type**
* **Quick type** keys

### Variables

Lists everything the current document defines, grouped and counted:

* **Macros** — with parameters and defaults
* **Variables** — with inferred type
* **Functions** — with signature and return type
* **Custom Units** — with their definition

Entries are from the active document (and its `#include` files).  
Click any entry to insert its name at the cursor.
Right-click an entry and choose **Save as Custom Snippet** to add it to the Insert tab's [custom snippets](#custom-snippets).

### Properties

A form-based editor for the [metadata comment](metadata-comments.md), `#settings` directive JSON, and `#UI` directive JSON.  
Put the cursor on a JSON line, and the tab shows exactly the fields that apply.
**Apply** writes the comment (creating one above the definition if none exists); **Reset** re-reads the current one.  
See [Metadata Comments](metadata-comments.md), [Settings](settings.md), and [UI Mode](ui-mode.md) for the full format.

### TOC

A live outline of the headings in your document. Define headings with \<h1\>, \<h2\>, etc. HTML or #, ##, etc. in Markdown.
Selecting a heading scrolls the editor to that line.
While a [`#UI` input form](ui-mode.md) is open and there is no editor to scroll, it scrolls the form and the report.  

### Formatting (Prettify)

Open **Settings → Formatting** to use the **Prettify Document** command, which reformats the active file:

* **Indent style** — Tab or Space
* **Spaces per level** — used when the indent style is Space
* **Trim trailing whitespace**

Set your options, then click **Prettify Document**.

### Export

Allows saving results from the CalcpadCE file into various formats. The tab is four collapsible sections — **HTML / PDF / Word**, **Write / Append**, **Plots**, and **Portable Exports** — and remembers which ones you left open.

| Section | Buttons |
| ------- | ------- |
| **HTML / PDF / Word** | Save PDF… · Save Word… · Save HTML…, grouped by which rendering they capture — **Report**, **Preview**, **Input form**, **Unwrapped** |
| **Write / Append** | **Write files** (when `#write`/`#append` run) and **Write to Disk** |
| **Plots** | **Refresh**, a **Save…** per plot, and **Download all (ZIP)** |
| **Portable Exports** | **Save Compiled…** (a `.cpdz` compiled worksheet) and **Export Portable…** (a `.zip` bundled with everything it reads) |

See [Exports](exports.md) for what each rendering captures, which formats it offers, how PDF page setup is resolved, and what the two portable formats produce.

### S3

Connects to a shared [S3 server](s3-server.md).
The tab is shown when **S3 Server URL** is set in [Settings](settings.md#user).

* **Account** — sign in and out
* **Buckets** — the buckets you can access. Admins can also create new ones
* **Files** — browse a bucket, see who has files checked out, [check a file out](s3-server.md#changing-a-file), and insert `#include`, `#read`, `#LibraryPath`, and `#ProjectPath` lines, except in [input mode](ui-mode.md)
* **Checked out on this computer** — **Open**, **Sync** (upload, and keep the file checked out and open), **Check in and close** (upload, release the lock, and close), or **Cancel check-out**
* **Pending outputs** — upload or discard the files that [`#write` and `#append`](s3-server.md#writing-results-to-a-bucket) made for a bucket
* **Upload active file** — add the open file to a bucket as a new file

## Settings

The **Settings** tab is the single place to control the calculation engine and the editor — Math, Plot, Units, Server, themes, Editor features, Keyboard Shortcuts, Linter, Diagnostics, and named configurations.  
Starred settings are pinned to a **Favorites** section at the top, and any setting can be given a hotkey.
See [Settings](settings.md) for the full reference.

## See also

* [Settings](settings.md)
* [Using the VS Code Extension](vscode-extension.md)
* [Using the Desktop App](desktop-app.md)
* [Exports](exports.md) · [Linter](linter.md) · [Metadata Comments](metadata-comments.md)
