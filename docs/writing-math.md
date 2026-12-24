# Writing Math

Enter the math into the editor.
Spacing and indent are maintained automatically.
You can copy text from and to the editor or any external program (e.g. **Word**).

The source code is logically divided into lines, which are numbered automatically.
Each expression should be on a separate line.
By exception, it is possible to have several expressions on the same line, but they must be separated by comments.
When you finish the line, press "**Enter**" to start a new line.
Syntax highlighting is performed automatically.
Different code elements are displayed with different colors depending on their type.
All comments must be enclosed by quotes.
They can include both plain text and **HTML**.
You can use HTML to add pictures and tables, and format the report.

The "**=**" symbol does not calculate the answer as on simple calculators.
This is the assignment operator (e.g. "*a* = 4").
If you need to check the equality of two numbers, use the "≡" operator (for example, "*a* ≡ *b*" means: "Is *a* equal to *b*?").
You can type it as `==` and the editor converts it for you.

## The Editor

The editor is the same in the [desktop app](desktop-app.md) and the [VS Code extension](vscode-extension.md).
It suggests functions, units, and your own variables as you type, indents blocks automatically, and marks errors at the spot with the problem.

See [The CalcpadCE Editor](calcpadce-editor.md) for the common commands, autocomplete, symbol navigation, formatting hotkeys, and linting.

## Inserting Symbols

The **Insert** tab of the [CalcpadCE panel](calcpadce-panel.md#insert) is a searchable palette of symbols, built-in functions, and snippets.
Click an item to insert it at the cursor.
Function entries insert with placeholders, so you can press **Tab** to jump between arguments.

Greek letters and other special symbols can also be typed from the keyboard.
Type `~` followed by a key and press **space**: for example, `~a` gives `α` and `~D` gives `Δ`.
See [Quick-type symbols](calcpadce-editor.md#quick-type-symbols) for the full list.

The built-in constants *e* ≈ 2.7183, *π* ≈ 3.1416, and *g* ≈ 9.8066 are written as `e`, `π` (`~p`), and `g`.
