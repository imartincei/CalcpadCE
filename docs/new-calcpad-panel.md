# The CalcpadCE Panel

> The panel described here is the same in the [VS Code extension](new-vscode-extension.md) and [desktop app](new-desktop-app.md) — it is built from one shared set of components. Where a host behaves differently, it is called out below.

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
| **Settings** | All calculation, plot, unit, PDF export, theme, editor, formatting, and linter settings, plus named configurations. See [Settings Documentation](new-settings.md). |
| **Variables** | Everything defined in the document — macros, variables, functions, and custom units — with types and signatures. Click an entry to insert it; each is searchable. |
| **Properties** | Form-based editor for the [metadata comment](new-metadata-comments.md) at the cursor — descriptions, parameter/return types, per-file settings, lint-ignore, and per-document PDF export settings. Also allows editing #UI JSON, #settings JSON, and the UI Overrides line. |
| **Export** | PDF / HTML / Word save actions, grouped by which rendering they capture, plus per-plot and ZIP image exports and the portable formats. See  [Exports Documentation](new-exports.md). |

While a [`#UI` input form](new-ui-mode.md) (or a compiled `.cpdz` worksheet) is the active document, **Insert**, **Variables**, and **Properties** go inactive — they act on the document source, which the form doesn't edit.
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

Click the **~** beside an item to add or remove its [quick-type](new-calcpadce-editor.md#quick-type-symbols) keys.
A key that is already used by another item can't be saved.

#### Custom snippets

**Custom Snippets** is the last category in the tab, and its items also show in autocomplete.
Click **Add custom snippet** to create one, or use **Save as Custom Snippet** from the [Variables](#variables) tab or the editor's right-click menu.

Like built-in items, each custom snippet has:

* **Name**, **Description** and **Example**
* **Type** — Text, Function, Macro, Variable or Unit
* **Inserted text** — `§` marks where each parameter goes
* **Parameters** — a name, type and description for each, filling the `§` placeholders in order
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

A form-based editor for the [metadata comment](new-metadata-comments.md), `#settings` directive JSON, and `#UI` directive JSON.  
Put the cursor on a JSON line, and the tab shows exactly the fields that apply.
**Apply** writes the comment (creating one above the definition if none exists); **Reset** re-reads the current one.  
See [Metadata Comments](new-metadata-comments.md), [Settings](new-settings.md), and [UI Mode](new-ui-mode.md) for the full format.

#### PDF section

The **PDF** section, below **File Info**, edits the document's [PDF export settings](new-metadata-comments.md#pdf-export-settings) wherever the cursor is.

| Part | What it edits |
| ---- | ------------- |
| **Page setup** | Paper size, orientation, margins, and the other overrides of the [PDF defaults](new-settings.md#pdf-export). |
| **Custom properties** | Names and values the header and footer can print. |
| **Header** and **Footer** | A **Use custom header/footer** switch, style class, padding, and the items. |

Turning a custom header or footer on starts with items that match the built-in one.
Turning it off removes its items when you click **Apply**.

Each item has **Text**, an **Insert field** menu, **Position**, **Alignment**, **Max width**, **Style class**, and **Wrap long text**.
**X** and **Y** appear for absolute items.
Items can be added, reordered, and removed.
See [Custom headers and footers](new-metadata-comments.md#custom-headers-and-footers) for what each one does.

**Apply** edits the existing `pdf` comment in place.
If there is none, the section names the line where it will create one, based on the cursor.

With several `pdf` comments, **Comment to edit** picks one.
It starts on the last, and follows the cursor onto a `pdf` comment when you have no unapplied changes.
A setting that a later comment replaces is marked **Overridden by a later comment**, with a link to that line.

### TOC

A live outline of the headings in your document. Define headings with \<h1\>, \<h2\>, etc. HTML or #, ##, etc. in Markdown.
Selecting a heading scrolls the editor to that line.
While a [`#UI` input form](new-ui-mode.md) is open and there is no editor to scroll, it scrolls the form and the report.  

### Formatting (Prettify)

Open **Settings → Formatting** to use the **Prettify Document** command, which reformats the active file:

* **Indent style** — Tab or Space
* **Spaces per level** — used when the indent style is Space
* **Trim trailing whitespace**

Set your options, then click **Prettify Document**.

### Export

Allows saving results from the CalcpadCE file into various formats. The tab is four collapsible sections — **HTML / PDF / Word**, **Write / Append**, **Plots** and **Portable Exports** — and remembers which ones you left open.

| Section | Buttons |
| ------- | ------- |
| **HTML / PDF / Word** | Save PDF… · Save Word… · Save HTML…, grouped by which rendering they capture — **Report**, **Preview**, **Input form**, **Unwrapped** |
| **Write / Append** | **Write files** (when `#write`/`#append` run) and **Write to Disk** |
| **Plots** | **Refresh**, a **Save…** per plot, and **Download all (ZIP)** |
| **Portable Exports** | **Save Compiled…** (a `.cpdz` compiled worksheet) and **Export Portable…** (a `.zip` bundled with everything it reads) |

See [Exports](new-exports.md) for what each rendering captures, which formats it offers, how PDF page setup is resolved, and what the two portable formats produce.

## Settings

The **Settings** tab is the single place to control the calculation engine and the editor — Math, Plot, Units, Server, themes, Editor features, Keyboard Shortcuts, Linter, Diagnostics, and named configurations.  
Starred settings are pinned to a **Favorites** section at the top, and any setting can be given a hotkey.
See [Settings](new-settings.md) for the full reference.

## See also

* [Settings](new-settings.md)
* [Using the VS Code Extension](new-vscode-extension.md)
* [Using the Desktop App](new-desktop-app.md)
* [Exports](new-exports.md) · [Linter](new-linter.md) · [Metadata Comments](new-metadata-comments.md)
