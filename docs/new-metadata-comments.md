# Metadata Comments

Sometimes you want CalcpadCE to store information about your document without that note showing up in the printed report.
This is what **metadata comments** are used for.
These are HTML comments that CalcpadCE reads to pull information from.
You can either write write these manually, or the [Properties tab](new-calcpad-panel.md#properties) in the CalcpadCE panel fills them in for you.

## What they look like

A metadata comment is a normal CalcpadCE comment (it starts with `'` or `"`) with an HTML comment storing a JSON string `<!--{ … }-->`:

```text
'<!--{"desc": "Cross-sectional area"}-->
A(b; h) = b·h
```

Because it's an HTML comment, none of it appears in the HTML output.

Here are some considerations for using them:

- Notes about a definition go on the line **directly above** it.
- The whole comment has to stay on **one line** unless you use _ line separators.
- If the text inside is not valid JSON, CalcpadCE just ignores it and the linter points it out.
- Toggling line wrapping with **Alt+Z** can make these easier to read fully or take up less space.

## Documenting a definition

Put this on the line above a variable, function, macro, or custom unit:

| Field | What it's for |
| ----- | ------------- |
| **Description** | A sentence explaining what the definition is. |
| **Parameter types** | The kind of value each input expects: `value`, `vector`, `matrix`, or `any`. |
| **Parameter descriptions** | A short note for each input, in order. |
| **Return type** | What a function gives back: `value`, `vector`, `matrix`, or `any`. |

```text
'<!--{"desc": "Second moment of area of a rectangle", "paramTypes": ["value", "value"], "paramDesc": ["width", "height"], "returnType": "value"}-->
I(b; h) = b*h^3/12
```

Filling in parameter and return types helps the [linter](new-linter.md) catch places where the function is called with the wrong kind of value.
It also populates text when hovering over the name of the variable, function, macro, or custom unit in the CalcpadCE editor.

## PDF export settings

A document can pin its own PDF page setup, so it prints the same way wherever it's opened:

```text
'<!--{"pdf": {"format": "A4", "orientation": "landscape", "marginTop": "2cm"}}-->
```

Each key you set overrides the matching option on the [Settings tab](new-settings.md#pdf-export); everything you leave out keeps whatever the app is configured with.

The **Properties** tab has a picker for these, so you don't have to remember the names, and the linter flags an unknown key or a margin without a unit.
If more than one comment sets the same key, the last one wins.
See [Exports → PDF export](new-exports.md#pdf-export) for additional information.

### Custom headers and footers

A document can replace the built-in PDF header, footer, or both with its own text.
The text can use file info and your own named properties, take its looks from the document's CSS, and sit left, middle, right, or anywhere on the page.
This applies to PDF export only.

```calcpad
'<style>.hdr {color: #1f4e79} .hdr-title {font-size: 11pt; font-weight: bold}</style>
'<!--{"pdf": { _
  "format": "A4", "marginTop": "2.5cm", _
  "properties": {"client": "ACME", "jobNo": "24-017"}, _
  "header": {"style": "hdr", "paddingBottom": "4pt", "items": [ _
    {"text": "{{title}} - Job {{jobNo}} for {{client}}", "position": "left", "style": "hdr-title", "maxWidth": "60%"}, _
    {"text": "{{date:yyyy-MM-dd}}", "position": "right"}, _
    {"text": "DRAFT", "position": "absolute", "x": "50%", "y": "0.3in", "align": "center"} _
  ]}, _
  "footer": {"items": [{"text": "Page {{page}} of {{pages}}", "position": "right"}]} _
}}-->
```

A header or footer is custom only when it has `items`.
Setting just `style` or padding keeps the built-in one, and `"items": []` gives a blank one.

A custom `header` replaces the built-in title and date, so `showTitle` and `showDate` no longer apply.
A custom `footer` replaces the page numbers, so `showPageNumbers` no longer applies.
`headerFooterLines` and `lineColor` still control the separator lines.
Beside a custom header or footer, the line spans from the left page margin to the right one.

#### New keys

| Key | What it holds |
| --- | ------------- |
| `header`, `footer` | The band keys below. |
| `properties` | Your own named values, such as `{"client": "ACME"}`. |

#### Band keys

| Key | Default | What it does |
| --- | ------- | ------------ |
| `items` | none | The list of text items. |
| `style` | none | CSS class names, separated by spaces. |
| `paddingTop` | `20pt` header, `0pt` footer | Space inside the band, above the content. |
| `paddingBottom` | `0pt` header, `20pt` footer | Space inside the band, below the content. |
| `paddingLeft`, `paddingRight` | `0pt` | Space inside the band, at the sides. |

#### Item keys

| Key | Default | What it does |
| --- | ------- | ------------ |
| `text` | empty | The text to print. `\n` starts a new line. |
| `position` | `left` | `left`, `middle`, `right`, or `absolute`. |
| `align` | follows `position` (`left` for absolute) | `left`, `center`, or `right`. |
| `x`, `y` | required for absolute | Distance from the page's left and top edges. Used by absolute items only. |
| `wrap` | `true` | Whether long text wraps. |
| `maxWidth` | none | The widest the text may be before wrapping. Ignored when `wrap` is `false`. |
| `style` | none | CSS class names, separated by spaces. |

Lengths are a number with a unit: `cm`, `mm`, `in`, `pt`, `pc`, or `px`.
`x`, `y`, and `maxWidth` also accept `%`.
For `x`, `y`, and the `maxWidth` of an absolute item, it is a share of the page; for the `maxWidth` of other items, a share of the band's content width.
Negative values are not allowed.

#### Where things go

The page's margins place both bands.
A band's left and right edges are the page's `marginLeft` and `marginRight`.
The header starts at the top edge of the paper and is at least as tall as `marginTop`, with its content at the top.
The footer ends at the bottom edge of the paper and is at least as tall as `marginBottom`, with its content at the bottom.

A band grows when its content is taller than the margin, and then prints over the report.
The report doesn't move to make room for a tall header or footer.
If one prints over the report, raise `marginTop` or `marginBottom`.
A CSS `@page` margin in your own document overrides the export margins for the report.

Items with the same `left`, `middle`, or `right` position stack in the order listed.

An absolute item is measured from the top-left corner of the page, in the footer too.
`align` picks which part of the text sits at `x`: its left edge, center, or right edge.
Without a `maxWidth`, long absolute text is cut off at the edge of the page.

Headers and footers, built-in or custom, line up with the page's side margins.

#### Fields

Write `{{name}}` in `text` to print a value.
Names ignore case.

| Field | Prints |
| ----- | ------ |
| `{{page}}`, `{{pages}}` | The page number and the page count. |
| `{{date}}` | The time of export. |
| `{{fileName}}` | The name of the CalcpadCE file. |
| `{{title}}` | The title from file info, or else the file name. |
| `{{project}}`, `{{author}}` | From [file info](#file-metadata-footer). |
| `{{createdAt}}`, `{{lastUpdatedBy}}`, `{{lastUpdatedAt}}` | From file info. |
| `{{reviewedBy}}`, `{{reviewedAt}}` | From file info. |
| `{{programVersion}}` | The version of CalcpadCE that last saved the file. |
| `{{yourName}}` | The entry of that name in `properties`. |

A property name may hold letters, digits, spaces, `_`, `-`, and `.`, and can't reuse a built-in name.
A built-in field with no value prints nothing.
An unknown field prints as typed, so you can spot it, and the [linter](new-linter.md) flags it.

`date`, `createdAt`, `lastUpdatedAt`, and `reviewedAt` use `dateTimeFormat`.
A field can have its own [.NET date format](https://learn.microsoft.com/dotnet/standard/base-types/custom-date-and-time-format-strings) after a colon, such as `{{date:yyyy-MM-dd}}` or `{{reviewedAt:d MMMM yyyy}}`.

#### Styling with CSS

`style` takes class names, not CSS rules.
Define the classes in a `<style>` element in the document:

```calcpad
'<style> _
.hdr {color: #1f4e79} _
.cpd-pdf-footer {font-size: 7pt} _
</style>
```

The whole `<style>` element must be a single comment line, or continued with ` _` as above, because each `'` line becomes its own paragraph.
These styles reach custom headers and footers only.

These classes are always present, so you can style them without setting `style`:

| Class | Applies to |
| ----- | ---------- |
| `cpd-pdf-header` | The header. |
| `cpd-pdf-footer` | The footer. |
| `cpd-pdf-item` | Every item. |

Your classes override the default font, color, and padding.
Margins set by a class on `cpd-pdf-header` or `cpd-pdf-footer` are ignored, so use padding to move the content.
A border or background on a header or footer class covers the whole band, which reaches the edge of the paper and is at least as tall as the page margin.
A bottom border on a header therefore prints below the separator line, so set `"headerFooterLines": "none"` if you want only your own.
Plain element selectors in your document, such as `div`, also affect headers and footers, so classes are safer.
A key set in the comment, such as `align` or `paddingTop`, wins over CSS.
Item text is always printed as plain text, so HTML tags in it show up as typed.

#### Apostrophes

CalcpadCE ends a comment at an apostrophe, so write one inside the JSON as `\u0027`, as in `"Client\u0027s copy"`.
The Properties tab does this for you, and it prints as a normal apostrophe.

### Several pdf comments

Every setting that appears in only one comment is kept.
Where two comments set the same thing, the later one wins.
This also applies inside `header`, `footer`, and `properties`, so one comment can set `header.paddingTop` and another `header.items`.
`items` counts as a single setting: the later list replaces the earlier one.

## Quieting the linter

If the [linter](new-linter.md) flags something that isn't actually a problem, you can silence it for a stretch of the document.
Wrap those lines between a `LintIgnore` and an `EndLintIgnore` marker, listing the warning codes to hide (or leave the list empty to hide/unhide everything).

The **Properties** tab has a picker for the codes, so you don't have to memorize them.
See [Suppressing diagnostics](new-linter.md#suppressing-diagnostics-lint-ignore) for additional details.

## File metadata footer

CalcpadCE stores document-level data at the end of the file:

```calcpad
'<!--CalcpadCE Metadata-->
'<!--{"uiOverrides":{"L:1":"8"}}-->
'<!--{"fileInfo":{"title":"Beam Check","author":"J. Smith"}}-->
```

`uiOverrides` holds [saved input values](new-ui-mode.md#saving-what-was-entered).
`fileInfo` holds the title, author, reviewer, and timestamps, which gets created on save.
The footer is hidden unless **Show File Metadata** is on in [Settings](new-settings.md#editor-features), and never appears in the preview or exports.

## See also

- [The CalcpadCE Panel & Settings](new-calcpad-panel.md)
- [Linter and Diagnostics](new-linter.md) — the lint-ignore markers
- [Exports](new-exports.md#pdf-export) — page setup and print visibility
- [Using the VS Code Extension](new-vscode-extension.md)
