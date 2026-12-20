# String Variables

A string variable stores text.
You can join it, measure it, compare it, and insert it into expressions, text, and headings.
String names end with `$`, and they behave similar to inline macros.
The primary difference is that they can be modified later in the code.

## Declaring a string

A string is declared by its first assignment.
Later assignments of the same form change the value.

```calcpad
title$ = 'Beam B1'
title$ = 'Beam B2'
```

Write the text between single quotes or between double quotes.
Double the quote character to put a quote inside the text:

```calcpad
a$ = 'It''s perfect'
b$ = "It's perfect"
```

Join strings with `+`.
A number in the join is written as text:

```calcpad
n = 3
label$ = 'Beam ' + n + ' of ' + string$(12)
```

Like inline `#def` macros, string definitions and re-definitions are not shown in the output.
To display the current value, write the string name on its own line, as you would call an inline macro:

```calcpad
title$
```

A quoted string can continue on the next line with a trailing ` _`:

```calcpad
x$ = '123 _
456'
```

`x$` is `123456`.

### Names

A string name uses the same characters as a variable name, followed by `$`.
That includes Greek letters, primes and subscripts with `_`, so `α$` and `M_Ed$` are valid.
Names are case-sensitive: `Title$` and `title$` are different strings.

A string cannot be used before its first assignment.
An undefined `name$` is reported as `CPD-3303`, "Macro or string variable not defined", both in the editor and when the document runs.

## Using a string

A string name is replaced by its value in:

- expressions, where the value becomes part of the expression
- `'` text and `"` headings
- `#html` and `#markdown` lines
- `$Plot` and `$Map` lines

```calcpad
u$ = 'kN'
F = 5 u$
"Results for title$
'Load: F
```

`F = 5 u$` runs as `F = 5 kN`.

A string is inserted as it is.
HTML in a string renders as HTML in text and in `#html` lines.
On a line of its own, a string is shown as text.
So is a string expression made of strings, string functions and `+`, such as `trim$('  x  ') + '|'` or `s$ + 'x'`.

## Comparing strings

The operators `≡`, `≠`, `==` and `!=` compare strings when either side is a string.
The comparison is case-sensitive.
The result is `1` or `0`, so it works in `#if`:

```calcpad
status$ = 'OK'
#if status$ ≡ 'OK'
    'All checks passed
#end if
```

A literal can be on either side: `r = 'x' != s$` and `r = 'x' == 'y'` give `1` or `0`.
Between two numbers, `==` and `!=` are still an error.

## Strings in loops

The headers of `#for`, `#repeat` and `#while` can use strings and string functions.
A `#while` condition is evaluated again on every pass, so it sees the current value of the string:

```calcpad
s$ = ''
#while len$(s$) < 3
    s$ = s$ + 'a'
#loop
```

A string comparison works in the condition too, as in `#while s$ ≠ 'aaa'`.
A quote that opens a string literal is not the start of a comment.
Any other `'` or `"` starts a comment, in the header of `#for`, `#repeat` and `#while` as in `#if`.

A `#for` or `#repeat` header is evaluated once, when the loop starts:

```calcpad
s$ = 'abcd'
#for i = 1 : len$(s$)
    'Item i
#loop
```

Reassigning a string in the loop body takes effect on every pass.

## String functions

Arguments are separated by `;`, and positions start at 1.
The functions marked **number** return a number you can use in math.
All others return text.

| Function | Description |
| -------- | ----------- |
| `len$(s)` | **number**: length of `s` |
| `trim$(s)` | removes spaces from both ends |
| `ltrim$(s)` | removes spaces from the start |
| `rtrim$(s)` | removes spaces from the end |
| `ucase$(s)` | upper case |
| `lcase$(s)` | lower case |
| `string$(x)` | the number `x` as text, or a vector or matrix as a [table](#string-tables) |
| `string$(x; 'true')` | the same, keeping the units |
| `val$(s)` | **number**: the text `s` as a number, or `Undefined` if it is not one. A table gives a matrix |
| `val$(s; 'true')` | the same, keeping the units |
| `space$(n)` | `n` spaces |
| `chr$('newline')` | a character that cannot be typed in a literal, by name |
| `typeOf$(x)` | `string`, `table`, `value`, `vector`, `matrix` or `complex` |
| `left$(s; n)` | the first `n` characters |
| `right$(s; n)` | the last `n` characters |
| `mid$(s; start; len)` | `len` characters from position `start` |
| `compare$(s1; s2)` | **number**: -1, 0 or 1 |
| `find$(needle; haystack)` | **number**: position of `needle`, 0 if absent, a vector if there are several |
| `instr$(start; s; needle)` | **number**: position of `needle` in `s`, searching from `start`, 0 if absent |
| `replace$(s; find; repl)` | replaces every `find` with `repl` |
| `concat$(s1; s2; …)` | joins any number of strings |
| `parsejson$(json; path)` | the value at `path` in a JSON string |

```calcpad
s$ = 'hello world'
ucase$(left$(s$; 5))
mid$(s$; 7; 5)
replace$(s$; 'world'; 'there')
#val
instr$(1; s$; 'world')
```

The results are `HELLO`, `world`, `hello there` and `7`.

Function names are case-sensitive and written exactly as above.
Arguments can be strings, string names, numbers or numeric expressions: `left$(s$; n + 1)`.

### Numbers and strings

`string$` and `val$` convert between numbers and text:

```calcpad
x = 2.25
s$ = string$(x)
#val
val$(s$)*2
```

The result is `4.5`.

`string$` rounds a number to the current Decimals setting, so `string$` followed by `val$` may not give back the original number.
With 2 decimals, `string$(1/3)` is `0.33`.

`string$` always writes `.` as the decimal separator, so its result can be used in an expression under any regional setting.
`val$` reads either `.` or the system decimal separator.
It does not read thousands separators.

With `'true'` the units are kept:

```calcpad
L = 5m
s$ = string$(L; 'true')
x = val$(s$; 'true') + 2m
```

`s$` is `5m` and `x` is 7 m.

### `chr$` and `parsejson$`

`chr$('newline')` gives a line break.
An unknown name is an error (`CPD-3208`).

`parsejson$` reads a value from JSON text with a dot and bracket path:

```calcpad
j$ = '{"a": {"b": [10, 20]}}'
parsejson$(j$; 'a.b[1]')
```

The result is `20`, with the array index starting at 0 as in JSON.
A bad JSON text or path is an error (`CPD-3209`).

## String tables

A table is a grid of strings.
It is declared like a string, with a bracket literal on the right.
`;` separates the cells of a row and `|` separates the rows, as in a matrix:

```calcpad
t$ = ['a'; 'b' | 'c'; 'd']
```

Each cell is a string expression, so it can use names, functions and `+`.
A row with fewer cells than the longest row is padded with empty cells.

The right-hand side decides whether the name holds a string or a table.
A bracket literal with a string in at least one cell, a table function, or the name of another table makes a table.
`[1; 2]` stays a numeric vector.
A name can change from a string to a table and back, as a numeric variable can change type.

On a line of its own, or when it is assigned, a table is shown as a matrix of its cells:

```calcpad
t$
```

### Cells

`t$(row; col)` is the text in one cell.
Rows and columns start at 1, and an index can be any expression that gives a single whole number.
A cell is used like a string, in text, in expressions, in comparisons and in `+`:

```calcpad
t$ = ['a'; 'b' | 'c'; 'd']
'Cell: t$(2; 1)
#if t$(1; 2) ≡ 'b'
    'Found b
#end if
```

Assign to a cell with `t$(row; col) = 'x'`.
A cell assignment produces no output.

```calcpad
t$(1; 2) = 'z'
```

An index outside the table is an error that names the table, the index and the valid range (`CPD-3214`).
An index that is not a whole number, such as `t$(1.5; 1)`, or that is a vector or a matrix, is an error too (`CPD-3214`).
It is not rounded.
The same holds for the row and column numbers of the table functions and the sizes in `table$`.
A table on its own cannot be used where a string is expected, for example `len$(t$)` or `'x' + t$` (`CPD-3216`).
Use a cell, or `join$`, instead.
The linter reports this before the run where it knows that the name is a table, and also a string used with a cell index, such as `s$(1; 1)`.
It does not report a name that holds a string in one branch and a table in another.
`u$ = t$` copies the table, and the copy does not change when `t$` does.

### Table functions

Table functions are case-sensitive and their names end in `$`.
They take tables and indexes, count from 1, and return a new table.

| Function | Description |
| -------- | ----------- |
| `table$(rows; cols)` | a table of empty strings |
| `split$(s; rowDelim; colDelim)` | splits `s` at every `rowDelim` into rows and each row at every `colDelim` into cells. Without `colDelim` each row is one cell |
| `join$(t; rowDelim; colDelim)` | **text**: the cells of a row are joined with `colDelim`, and the rows with `rowDelim`. Without `colDelim` every cell is joined with `rowDelim` |
| `rowT$(t; row)` | one row, as a table of one row |
| `colT$(t; col)` | one column, as a table of one column |
| `extractRowsT$(t; r1; r2; …)` | the given rows, in that order. The indexes can be one vector, `[1; 3]` |
| `extractColsT$(t; c1; c2; …)` | the given columns, in that order |
| `subTable$(t; r1; c1; r2; c2)` | the cells from (`r1`; `c1`) to (`r2`; `c2`). Corners in reverse order are swapped |
| `transposeT$(t)` | rows and columns swapped |
| `augmentT$(t1; t2; …)` | tables side by side. A shorter table is padded with empty cells |
| `stackT$(t1; t2; …)` | tables one below the other. A narrower table is padded with empty cells |
| `rowToStringArray$(t; row)` | **text**: a row as JSON, `["a", "b"]` |
| `colToStringArray$(t; col)` | **text**: a column as JSON |
| `tableToStringArray$(t)` | **text**: the table as JSON, an array of rows |

```calcpad
data$ = split$('beam,5;column,3'; ';'; ',')
names$ = colT$(data$; 1)
swapped$ = transposeT$(data$)
text$ = join$(data$; '; '; '=')
```

`text$` is `beam=5; column=3`.

A table function used where a string is expected is an error, as a table is.
A table function with the wrong number of arguments is reported by the linter (`CPD-3302`).
A name of a built-in table function cannot be used for a string, a table or a macro (`CPD-3212`, `CPD-2214`).

### Tables and numbers

`string$` turns a vector or a matrix into a table of formatted numbers.
A vector gives one row.
The numbers are rounded to the Decimals setting, as for a single number, and `'true'` keeps the units:

```calcpad
M = [1; 2.5 | 3; 4]
t$ = string$(M)
```

`val$` turns a table of numbers into a matrix:

```calcpad
t$ = ['1'; '2' | '3'; '4.5']
M = val$(t$)
```

A cell that is not a number is an error that names the cell, as in "cell (1; 2) is not a number" (`CPD-3215`).
A table of one cell gives a number.
With `'true'` the units in the cells are kept.

## Reading and writing files

`#read` fills a string or a table from a file, and `#write` and `#append` save one.
The name ends with `$`, and the `TYPE` says which kind it is.

| `TYPE` | `#read` | `#write` and `#append` |
| ------ | ------- | ---------------------- |
| `X` | the whole file as one string | a string, as it is |
| `T` | delimited data as a table of text | a table, one line per row |

```calcpad
#read text$ from notes.txt TYPE=X
#read cells$ from table.csv TYPE=T SEP=';'
n = len$(text$)
first$ = cells$(1; 1)
#write text$ to copy.txt TYPE=X
#write cells$ to copy.csv TYPE=T SEP=','
```

The name is declared on the `#read` line, so the lines after it can use it.

With `TYPE=X`:

- The file is read as text, and line endings become a single line feed.
- A row range such as `@R2:R5` picks lines. Column bounds do not apply.
- A spreadsheet is read as a range and joined, with `SEP` between the cells.
- `#write` and `#append` add no line ending, and a spreadsheet cannot be written.

With `TYPE=T`:

- The cells are kept as text, so `007` stays `007`.
- In a CSV file, `#write` puts a cell in double quotes when it holds the separator, a double quote or a line break, and doubles the quotes inside it. `#read` reads quoted fields the same way, with separators and line breaks inside the quotes.
- In an Excel file, every cell of a table is written as text, so `007` and `1e3` come back unchanged.
- `SEP`, the range, and the Excel sheet and range work as they do for a matrix.
- Rows that are shorter than the longest are padded with empty cells.

On `#write` and `#append` the `TYPE` can be left out.
The kind the name holds decides: a string is written as text and a table as rows.
`TYPE=X` on a table, or `TYPE=T` on a string, is an error.

These are errors:

- `#read s$ from file` with no `TYPE`, because `s$` could be either kind
- `TYPE=X` or `TYPE=T` with a name that does not end with `$`
- writing a string that was never defined (`CPD-3303`)

## Strings as `#UI` inputs

`#UI` on a string makes a text input.
The text you enter replaces the default, the way a number does for a numeric input:

```calcpad
#UI name$ = 'Beam'
#UI {"type": "dropdown", "keys": ["Steel", "Concrete"], "values": ["S355", "C30"]} grade$ = 'S355'
label$ = name$ + ' / ' + grade$
```

- `entry` is the default and is a text input.
- `dropdown` and `radio` work as they do for numbers. The `values` are the texts the string takes, and the one equal to the current string is selected.
- `checkbox` and `datagrid` are not supported for strings.
- The default must be a string expression, and the line holds only that one assignment.
- `"mode": "string"` is accepted, and it needs a name ending with `$`.

Entered text is always quoted, with `'` doubled, so it cannot end the string early.
It is also escaped in the input.
Like any substituted string, a quote in it breaks an expression that receives it.

A saved value is kept in the `uiOverrides` comment under the control key, such as `name$:1`.
It is never written into the `#UI` line.
In a report, a `#UI` string line shows nothing, like any other string assignment.

## Strings and macros

Macros are expanded first, so an exact macro name always wins:

```calcpad
#def x$ = abc
x$ = 1
```

This runs as `abc = 1`.

A known string name is never split by a shorter macro or by a macro parameter that it ends with.
With `#def ng$ = test`, a string named `thing$` stays `thing$`, and does not become `thi` followed by `test`.
This is a warning, `CPD-3213`, because renaming one of them removes the ambiguity:

```calcpad
#def ng$ = test
#def test$(g$) = thing$ = "hello"
test$(text)
```

The call expands to `thing$ = "hello"`, and `thing$` is the string from then on.

These are errors:

- a string named like a built-in function, such as `len$ = 'x'` (`CPD-3212`)
- a macro named like a string function, such as `#def len$ = 5` (`CPD-2214`)
- an undefined `name$` (`CPD-3303`)
- the wrong number of arguments to a string function (`CPD-3302`)
- a literal that is not closed (`CPD-3211`)

Macro bodies are not scanned for string assignments.
Their output is, after the macro is expanded.

## The `macroCalls` setting

[`macroCalls`](new-settings.md) controls strings as well as macros.
With `"off"`, every `$` stays text, so a `$` in JavaScript or in a URL is left alone:

```calcpad
#settings {"macroCalls": "off"}
#html
<script>const el = $('#id');</script>
#end html
#end settings
```

With `"auto"`, the default, it turns on once a macro or a string is defined.

## Limitations

- **Custom functions** keep the value a string had when the function was defined.
  To read the current value, use a macro that expands to the expression.
- **`$Inline` and `$Block`** cannot assign strings.
  Assign the string outside, or use a macro.
- **A quote inside a substituted value** breaks the expression that receives it, as it does for macros.
- **A table `#UI` input** is not available.
  `#UI` takes a string, not a table.

## See also

- [Settings](new-settings.md) · [Linter](new-linter.md)
- [Keyword Arguments](new-keyword-arguments.md) for macro parameters
- [Migration Guide](migration-guide.md)
