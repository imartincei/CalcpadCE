# String Variables

A string variable stores text.
You can join it, measure it, compare it, insert it into text and headings, and calculate it with [`eval$`](#calculating-a-text-with-eval).
String names end with `$`, and they behave similar to inline macros.
The primary difference is that they can be modified later in the code.
A `#def name$ = text` without parameters is a [string constant](programming.md#macros-and-string-constants), which is a separate feature.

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
That includes Greek letters, primes, and subscripts with `_`, so `α$` and `M_Ed$` are valid.
Names are case-sensitive: `Title$` and `title$` are different strings.

The name must end with `$`.
`title = 'Beam'` is an error that points at the name and suggests `title$` (`CPD-3217`).

A string cannot be used before its first assignment.
An undefined `name$` is reported as `CPD-3303`, "Macro or string variable not defined", both in the editor and when the document runs.

## Using a string

A string variable only holds text.
`s$` behaves exactly like the quoted literal that it holds.

A string name is replaced by its text in:

- `'` text and `"` headings
- `#html` and `#markdown` lines

```calcpad
name$ = 'B1'
"Results for name$
'Member name$ is checked.
```

On a line of its own, a string is shown as text.
So is a string expression made of strings, string functions, and `+`, such as `trim$('  x  ') + '|'` or `name$ + 'x'`.

The inserted text is [HTML-encoded](#html-javascript-and-encoding).

## HTML, JavaScript, and encoding

A string, a table cell, a join, or a string function inserted in `'` text, a heading, an HTML line, `#html`, or `#markdown` is HTML-encoded, quotes included.
So between tags and inside a quoted attribute, a `<` or a quote in it is shown as such and adds no markup.
In a tag outside quotes, every character other than an ASCII letter or digit is written as a character reference, such as `&#32;`, so it cannot end the value or add an attribute.
A string cannot be the text inside an HTML tag, as in `<s$>`, which is an error (`CPD-3223`) when the document runs.
Text between tags, as in `<b>s$</b>`, and attribute values, as in `<span title="s$">`, work.
If you trust the text, use [`raw$`](#raw), as in `<raw$(s$)>Title</raw$(s$)>`.
The text of the line itself is not changed, and Markdown inside a string is not rendered.
Numbers, such as the result of `len$` or `val$`, are inserted as numbers.

```calcpad
note$ = '<b>not bold</b>'
'Note: note$
'<span title="note$">Hover here</span>
```

### What encoding does not protect

Encoding does not protect a text placed:

- directly in a script, where you should use [`js$`](#js)
- in a link address, such as `href` or `src`
- in an event handler, such as `onclick`, without `js$`, with or without quotes
- in `srcdoc`
- as the name of an attribute

Do not put text from a `#UI` input or a file in `href` or `src` unless you trust it, because a `javascript:` address runs when it is clicked.
A string in `<img src="s$">` can contain `..`, so it can point outside the library folder.

A CalcpadCE file from someone you do not trust can run scripts in its report.

Putting `s$` directly in a script is bad practice.
Use `js$(s$)` for text and `val$(s$)` for numbers, above all when the text comes from a `#UI` input or a file, or was built from such text.
Even for text you wrote yourself, `s$` in a script is HTML-encoded, so `&` or a quote arrives as `&amp;` or `&quot;`.

`val$` puts a number into the script.
A text that is not a number, such as `'abc'`, `''`, or `'1,5'`, is inserted as `0/0`, which JavaScript reads as `NaN`.
A text with a unit, such as `'2m'`, is also inserted as `0/0`.
With `'true'` as the second argument, `val$` keeps the unit and inserts `2m`, which is not valid JavaScript.

To use a library in a worksheet, see [Using a JavaScript library](#using-a-javascript-library).

### `raw$`

`raw$(s)` inserts the text without encoding it, so markup in it works:

```calcpad
mark$ = '<b>bold</b>'
'This is raw$(mark$).
```

`raw$` can only be used on its own, where text is inserted or on its own line.
In an assignment, inside another function, or in a join on its own line, it is an error (`CPD-3221`).
Its argument can be any string expression, as in `'raw$("<i>" + note$ + "</i>")`.

> **Warning:** `raw$` on text from a `#UI` input or from a file lets whoever writes that text add markup and scripts to the report.

### `js$`

`js$(s)` gives the text as a JavaScript string, with its quotes.
The characters `<`, `>`, `&`, `'`, `"`, and `$` are written as `\uXXXX`, so a text cannot end the string or the `<script>` block.
Do not put `js$` inside quotes or backticks, since it supplies its own quotes.
On its own or in text, the result is not HTML-encoded.
Inside a tag, as in `onclick="f(js$(s$))"`, it is encoded, with or without quotes around the value, so it cannot end the attribute.

Write a script in an `#html` block, where quotes are plain characters.
In a `'` line, a `'` ends the text.

```calcpad
name$ = 'O''Brien </script>'
#html
<p id="greeting"></p>
<script>
const name = js$(name$);
document.getElementById('greeting').textContent = 'Hello ' + name;
</script>
#end html
```

> **Note:** Put a string on the page with `textContent`, not `innerHTML`, which reads it as HTML again.

`js$(t)` on a table gives an array of rows, each an array of strings, also for one row or one cell:

```calcpad
t$ = ['a'; 'b' | 'c'; 'd']
'<script>const rows = js$(t$);</script>
```

Elsewhere `js$` is an ordinary string function, as in `x$ = js$(s$)` or `'raw$("var a = " + js$(s$) + ";")`.
A stored or nested result, such as `x$` or `trim$(js$(s$))`, is encoded like any other string.

#### Numbers, vectors, and matrices

`js$(x)` also takes a number, which can be any expression, such as `js$(2*F)`.
A number gives a JavaScript number, a vector gives a flat array, and a matrix gives an array of rows.
The values are in the units in which they are shown, without the units.

```calcpad
F = 12.5kN
v = [1; 2.5; 3]
M = [1; 2|3; 4]
#html
<script>
const force = js$(2*F);
const list = js$(v);
const rows = js$(M);
</script>
#end html
```

`force` is `25`, `list` is `[1,2.5,3]`, and `rows` is `[[1,2],[3,4]]`.

`js$(x; 'true')` gives each value as a text with its own unit:

```calcpad
F = 12.5kN
v = [1m; 2cm]
#html
<script>
const force = js$(F; 'true');
const lengths = js$(v; 'true');
</script>
#end html
```

`force` is `"12.5kN"` and `lengths` is `["1m","2cm"]`.
Without `'true'`, values with different units in one vector or matrix are an error (`CPD-3222`), even compatible ones, so `js$(v)` fails here.
A value without a unit among values with units counts as different.
The zeros that a diagonal, symmetric, or triangular matrix fills in by itself do not count, so `js$(diagonal(2; 5m))` gives `[[5,0],[0,5]]`.

`js$` gives full precision, and `string$` rounds to the Decimals setting:

```calcpad
#settings {"decimals": 2}
a = 1/3
s$ = string$(a)
#html
<script>
const full = js$(a);
const rounded = js$(s$);
</script>
#end html
```

`full` is `0.3333333333333333` and `rounded` is `"0.33"`.
The number is written as it is stored, so it can end in digits that the report does not show, such as `12.345600000000001` for `12.3456`.

To choose the precision, give a [format](#number-formats) as the third argument.
Without units, the result is still a JavaScript number:

```calcpad
F = 12.3456kN
v = [1/3; 2]
#html
<script>
const force = js$(F; format='F2');
const label = js$(F; 'true'; 'F2');
const list = js$(v; format='F2');
</script>
#end html
```

`force` is `12.35`, `label` is `"12.35kN"`, and `list` is `[0.33,2.00]`.

- `N`, `C`, and formats with `,` add separators or a currency sign, so they need `'true'`. Without it they are an error (`CPD-3601`).
- Leading zeros are dropped and an empty result becomes `0`, because a JavaScript number cannot have either. With `'true'` the text is kept as formatted.

Undefined values become `null`, and infinity is an error (`CPD-3222`), so `js$(1/0)` fails:

```calcpad
v = [1; 0/0]
#html
<script>
const values = js$(v);
</script>
#end html
```

`values` is `[1,null]`.

Complex numbers need `'true'` and arrive as text, so `js$(z)` fails here:

```calcpad
#settings {"complex": true}
z = 3 - 4i
#html
<script>
const impedance = js$(z; 'true');
</script>
#end html
```

`impedance` is `"3 - 4i"`.

| Use | To get |
| --- | ------ |
| `js$(x)` | a text, table, number, vector, or matrix into a script |
| `string$(x)` | a number, vector, or matrix as text in CalcpadCE |
| `val$(s$)` | a text as a number in CalcpadCE |

## Strings in math

A text is not a number, so a string, a function that returns text, a `+` join, or a table cell in math is an error (`CPD-3218`).
Say what you mean instead:

| Instead of | Write | Meaning |
| ---------- | ----- | ------- |
| `5 u$` | `5 eval$(u$)` | calculate the text as part of the expression |
| `s$(x)` | `eval$(s$)(x)` | call the function that the text names |
| `s$ + 1` | `val$(s$) + 1` | read the text as a number |

Functions that return a number, such as `len$`, `val$`, `find$`, `instr$`, and `compare$`, work in math:

```calcpad
s$ = '2.5'
x = val$(s$) + 1
y = 10*len$(s$)
```

`x` is `3.5` and `y` is `30`.

A name that ends with `$` can only be given a text or a table.
`s$ = 1`, `s$ = x > 1`, and `s$ = len$('ab')` are errors (`CPD-3201`), whether or not `s$` already holds a string.
Use `string$` to store a number as text.

## Calculating a text with `eval$`

`eval$(text)` pastes its text, as written, into the expression.
It is the only way to turn text into code.

```calcpad
u$ = 'kN'
F = 5 eval$(u$)
f$ = 'sin'
y = eval$(f$)(0)
```

`F = 5 eval$(u$)` runs as `F = 5 kN`.

No parentheses are added around the text, so the order of operations applies to the whole line:

```calcpad
a = 1
b = 2
e$ = 'a + b'
x = 2*eval$(e$)
y = 2*(eval$(e$))
```

`x = 2*eval$(e$)` runs as `x = 2*a + b` and gives `4`, while `y` is `6`.

The argument must be a text, and it can be built with `+`.
This works on the left of `=` too, so the name of a variable or function can be built from a string:

```calcpad
s$ = 'abc'
eval$('var_' + s$) = 1
var_abc
```

The variable `var_abc` is created.
A definition line never builds a name by itself: `var_s$ = 1` reads `var_s$` as one string name, so it is an error.

`eval$` works in math, conditions, `#for` and `#repeat` limits, `#while` conditions, `$Plot` and `$Map` lines, on the left of `=`, as a function name, and on a line of its own.
The counter name of a `#for` loop is written as it is.
`eval$` does not return a text, so `t$ = eval$(s$)` is an error.
Use `string$(eval$(s$))` to store the result as text.
It cannot be used in `'` text, headings, `#html`, or `#markdown` (`CPD-3220`).

### Limits and safety

> **Note:** `eval$` runs its text as an expression.
> Take care when the text comes from a `#UI` input or from a file, because whoever writes the text decides what is calculated.

To limit what a text can do, `eval$` reports an error (`CPD-3220`) when the text is empty or contains:

- a quote
- a line break
- a `#`, so no keyword
- `$Plot` or `$Map`
- a name ending with `$`, so a text is never expanded twice

The same checks apply to every text, wherever it comes from.

The text cannot extend a number that is written next to it.
`3eval$('2')`, or two `eval$` calls that would join into one number, is an error (`CPD-3220`), while `5 eval$(u$)` and `2*eval$(e$)` work.

These checks do not make untrusted text safe: it can still change results, and it can take a very long time to calculate.

### Checking before the run

When the document runs, every error in the text is reported on the line with the `eval$` call, such as an undefined name, an incomplete expression, or inconsistent units.
It appears in the report and in the Problems panel, like any other run error.

Only what the editor shows without running the document is limited, because it cannot know a text that is built during the run:

- **Linter:** The names inside such a text are not checked. After `eval$('var_' + s$) = 1`, undefined names that start with `var_` are not reported. After `eval$(s$) = 1`, where the argument has no quoted part, no undefined names are reported. The run still reports them. A text made only of quoted literals is checked in full.
- **Auto-completion and the Variables tab:** A name that `eval$` creates is not listed, even after a run.

## Comparing strings

The operators `≡`, `≠`, `==`, and `!=` compare two texts.
The comparison is case-sensitive.
The result is `1` or `0`, so it works in `#if`:

```calcpad
status$ = 'OK'
#if status$ ≡ 'OK'
    'All checks passed
#end if
```

A literal can be on either side: `r = 'x' != status$` and `r = 'x' == 'y'` give `1` or `0`.
Comparing a text with a number is an "invalid type comparison" error (`CPD-3219`), and so is a text with `<`, `>`, `≤`, or `≥`.
Compare numbers with `val$`, as in `#if val$(s$) > 0`.
Between two numbers, `==` and `!=` are still an error.

## Strings as conditions

A condition can be a string on its own.
It is false for `''` and for `'false'` in any case, and true for every other string.

> **Note:** `'0'` is true, and so are `' '` and `' false '`.
> Test a `'1'` or `'0'` string with `f$ ≡ '1'`.

```calcpad
done$ = 'False'
#if done$
    'Done
#else
    'Not done
#end if
```

- This applies to `#if`, `#else if`, `#while`, and the condition of keywords such as `#hide`.
- The string can be a literal, a string variable, a table cell, a `+` join, or a function that returns text.
- To calculate the text instead, use `eval$`, as in `#if eval$(s$)`.
- Comparisons and functions that return a number, such as `len$` and `find$`, give a number as usual.
- A table on its own is an error.
- A comment can follow the condition, as in `#if done$ 'check`. A quoted text alone, as in `#if "false"`, is the condition and not a comment.
- On `#hide` and similar keywords, a condition that starts with a quote is math, so `#hide 'note'` is an error.

## Strings in loops

The headers of `#for`, `#repeat`, and `#while` can use string functions, comparisons, and `eval$`.
A `#while` condition is evaluated again on every pass, so it sees the current value of the string:

```calcpad
s$ = ''
#while len$(s$) < 3
    s$ = s$ + 'a'
#loop
```

A string comparison works in the condition too, as in `#while s$ ≠ 'aaa'`.
A quote that opens a string literal is not the start of a comment.
Any other `'` or `"` starts a comment, in the header of `#for`, `#repeat`, and `#while` as in `#if`.

A `#for` or `#repeat` header is evaluated once, when the loop starts:

```calcpad
s$ = 'abcd'
#for i = 1 : len$(s$)
    'Item i
#loop
```

A text in a loop body is read again on every pass, so `eval$` follows a string that changes.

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
| `string$(x; 'true')` | the same, keeping the unit of each value |
| `string$(x; format='F2')` | the same, in a [number format](#number-formats) |
| `val$(s)` | **number**: the text `s` as a number, or `Undefined` if it is not one. A table gives a matrix |
| `val$(s; 'true')` | the same, keeping the units |
| `space$(n)` | `n` spaces |
| `chr$('newline')` | a character that cannot be typed in a literal, by name |
| `eval$(s)` | calculates the text `s` [as an expression](#calculating-a-text-with-eval) |
| `raw$(s)` | inserts `s` [without HTML encoding](#raw) |
| `js$(x)` | a text, table, number, vector, or matrix as a [JavaScript literal](#js) |
| `js$(x; 'true')` | the same, with each number as a text with its unit |
| `js$(x; format='F2')` | the same, in a [number format](#number-formats) |
| `typeOf$(x)` | `string`, `table`, `value`, `vector`, `matrix`, `complex`, or `undefined` |
| `left$(s; n)` | the first `n` characters |
| `right$(s; n)` | the last `n` characters |
| `mid$(s; start; len)` | `len` characters from position `start` |
| `compare$(s1; s2)` | **number**: -1, 0, or 1 |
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

The results are `HELLO`, `world`, `hello there`, and `7`.

Function names are case-sensitive and written exactly as above.
Arguments can be strings, string names, numbers, or numeric expressions: `left$(s$; n + 1)`.

### Optional parameters and keyword arguments

These functions have optional parameters:

| Function | Defaults |
| -------- | -------- |
| `js$(x; keepUnits; format)` | `keepUnits='false'`, `format=''` |
| `string$(x; keepUnits; format)` | `keepUnits='false'`, `format=''` |
| `val$(s; keepUnits)` | `keepUnits='false'` |
| `split$(s; rowDelimiter; colDelimiter)` | `colDelimiter=''` |
| `join$(t; rowDelimiter; colDelimiter)` | `rowDelimiter=''`, `colDelimiter=''` |
| `htmltable$(t; headerRows; class)` | `headerRows=0`, `class='bordered'` |

Their arguments can be given by name, with the same rules as for [custom functions](functions.md#optional-parameters-and-keyword-arguments):

```calcpad
F = 12.3456kN
t$ = ['a'; 'b' | 'c'; 'd']
a$ = string$(F; format='F1')
b$ = string$(F; format='F1'; keepUnits='true')
c$ = join$(t$; colDelimiter=', ')
htmltable$(t$; class='wide')
```

- Text values need quotes, as in `format='F1'`. In a `'` line, write them with `"`, as in `format="F1"`.
- Names are case-sensitive. An unknown name is an error (`CPD-3315`), and so is a parameter given twice (`CPD-5112`).
- An optional argument left blank, as in `js$(x; ; 'F2')`, takes its default. A blank required argument is an error (`CPD-3311`).
- The other string functions take arguments only by position.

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
With `'true'`, `string$` keeps the unit of each value, so `string$([1m; 2cm]; 'true')` holds `1m` and `2cm`.

`string$` always writes `.` as the decimal separator, so its result can be used with `eval$` under any regional setting.
`val$` reads either `.` or the system decimal separator.
It does not read thousands separators.

With `'true'` the units are kept:

```calcpad
L = 5m
s$ = string$(L; 'true')
x = val$(s$; 'true') + 2m
```

`s$` is `5m` and `x` is 7 m.

#### Number formats

The third argument of `string$` and [`js$`](#js) is a format, written as in [Custom Format Strings](results.md#custom-format-strings).
The second argument says whether to keep the units:

```calcpad
F = 12.3456kN
a$ = string$(F; format='F1')
b$ = string$(F; 'true'; 'F1')
```

`a$` is `12.3` and `b$` is `12.3kN`.

- The format replaces the rounding to the Decimals setting, and the value is not rounded first.
- It applies to each value of a vector or matrix, and to both parts of a complex number.
- `D` works only for whole numbers.
- `N`, `C`, and formats with `,` do not read back, because `val$` and `eval$` cannot read group separators or currency signs.
- The regional settings are not used: the decimal separator is always `.`, the group separator is `,`, and `C` writes `¤`.
- An empty format means no format, and the format of a text or a table is ignored.
- An invalid format is an error (`CPD-3601`).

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

Each cell is a string expression, so it can use names, functions, and `+`.
A row with fewer cells than the longest row is padded with empty cells.

The right-hand side decides whether the name holds a string or a table.
A bracket literal with a string in at least one cell, a table function, or the name of another table makes a table.
`[1; 2]` stays a numeric vector.
A name can change from a string to a table and back, as a numeric variable can change type.

As with strings, assigning a table shows nothing in the output.
On a line of its own, a table is shown as a matrix of its cells:

```calcpad
t$
```

To show it as a table with borders, use [`htmltable$`](#showing-a-table).

### Cells

`t$(row; col)` is the text in one cell.
Rows and columns start at 1, and an index can be any expression that gives a single whole number.
A cell is used like a string, in text, in comparisons, in `+`, and with `eval$` or `val$` in math:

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

An index outside the table is an error that names the table, the index, and the valid range (`CPD-3214`).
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
| `split$(s; rowDelimiter; colDelimiter)` | splits `s` at every `rowDelimiter` into rows and each row at every `colDelimiter` into cells. Without `colDelimiter` each row is one cell |
| `join$(t; rowDelimiter; colDelimiter)` | **text**: the cells of a row are joined with `colDelimiter`, and the rows with `rowDelimiter`. Without `colDelimiter` every cell is joined with `rowDelimiter` |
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
| `htmltable$(t; headerRows; class)` | **text**: the table as an HTML table. The first `headerRows` rows are header cells, or none if it is left out. `class` replaces the default `bordered` |

```calcpad
data$ = split$('beam,5;column,3'; ';'; ',')
names$ = colT$(data$; 1)
swapped$ = transposeT$(data$)
text$ = join$(data$; '; '; '=')
```

`text$` is `beam=5; column=3`.

A table function used where a string is expected is an error, as a table is.
A table function with the wrong number of arguments is reported by the linter (`CPD-3302`).
A name of a built-in table function cannot be used for a string, a table, or a macro (`CPD-3212`, `CPD-2214`).

### Showing a table

`htmltable$` shows a table in the report as an HTML table, on a line of its own or inside text:

```calcpad
t$ = ['Member'; 'Section' | 'B1'; 'W12x26' | 'B2'; 'W14x30']
htmltable$(t$; 1)
'Members: htmltable$(t$; 1)
```

The first row is a header here.
A table on its own line, shown without `htmltable$`, is exported to Word as one equation, which does not continue on the next page.
Use `htmltable$` for a long table.
The text of the cells is escaped, so HTML in a cell is shown as text, and a line break in a cell is kept.
The table has the class `bordered`, which you can style with CSS.

A third argument gives your own class or classes instead, separated by spaces:

```calcpad
t$ = ['Member'; 'Section' | 'B1'; 'W12x26']
c$ = 'bordered wide'
htmltable$(t$; 1; c$)
'Members: htmltable$(t$; 0; "striped")
```

`bordered` is used only when the argument is left out, so include it to keep it, as in `'bordered wide'`.
With `0` header rows, you can give a class to a table without a header.
An empty or blank text gives a table with no class.
In a `'` line, a `'` ends the text, so use a string name or a `"` literal there.

A string that holds the result is text like any other, so it is encoded when inserted.
Use [`raw$`](#raw) to show it as a table:

```calcpad
h$ = htmltable$(t$)
'raw$(h$)
```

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
- In a CSV file, `#write` puts a cell in double quotes when it holds the separator, a double quote, or a line break, and doubles the quotes inside it. `#read` reads quoted fields the same way, with separators and line breaks inside the quotes.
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

- `entry` is the default for a string and is a text input.
- `dropdown` and `radio` work as they do for numbers. The `values` are the texts the string takes, and the one equal to the current string is selected.
- `checkbox` on `f$` gives the text `'true'` or `'false'`, so it works directly as `#if f$`. A default or entered value of `'1'` or `'true'` in any case ticks it, and anything else gives `'false'`. A checkbox on a plain name `f` gives the number `1` or `0` instead, used as `#if f`.
- `datagrid` is the default for a table. See [Tables as inputs](#tables-as-inputs).
- The default must be a string expression or a table, and the line holds only that one assignment.
- `"mode": "string"` is accepted, and it needs a name ending with `$`.

Entered text is always quoted, with `'` doubled, so it cannot end the string early.
It is also escaped in the input.
Like any substituted string, a quote in it breaks an expression that receives it.

A saved value is kept in the `uiOverrides` comment under the control key, such as `name$:1`.
It is never written into the `#UI` line.
In a report, a `#UI` string line shows nothing, like any other string assignment.

### Tables as inputs

`#UI` on a table makes an editable grid of text:

```calcpad
#UI {"columnHeaders": ["Member", "Section"]} t$ = ['B1'; 'W12x26' | 'B2'; 'W14x30']
#UI notes$ = table$(3; 2)
```

- The default can be a table literal, a table function, or another table.
- For `string$` of a vector or matrix, set `"type": "datagrid"`.
- The grid has the size of the default. `rows` and `columns` override it: extra cells are dropped, and missing cells are empty.
- The headers and widths work as for a [numeric grid](ui-mode.md#datagrid-an-editable-grid).
- A cell can hold any text, including `;`, `|`, and quotes. Text that starts with `=` is not a formula.

A saved table is a table literal of quoted cells, such as `['B1'; 'W12x26']`, under the control key `t$:1`.
Its cells are read as plain text and are never calculated.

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

[`macroCalls`](settings.md#in-a-document) controls strings as well as macros.
With `"off"`, every `$` stays text, so a `$` in JavaScript or in a URL is left alone:

```calcpad
#settings {"macroCalls": "off"}
#html
<script>const el = $('#id');</script>
#end html
#end settings
```

`#end settings` restores the value that was active before.
With `"auto"`, the default, it turns on once a macro or a string is defined.

### Using a JavaScript library

A library that you include runs as written.
[`js$`, `raw$`, and encoding](#html-javascript-and-encoding) apply only to text that comes from strings.

A library can have names or regular expressions that end with `$`, such as `foo$` or `/abc$/`, and minified libraries often do.
Once the worksheet has a macro or a string, these are read as macro calls or string names, which fails with `CPD-3303` or replaces a name that matches.
Turn `macroCalls` off around the library, in the included file, here `lib.cpd`:

```text
#settings {"macroCalls": "off"}
#html
<script>
function greet(name, count) {
    const el$ = document.getElementById('greeting');
    el$.textContent = 'Hello ' + name + ', ' + count;
}
</script>
#end html
#end settings
```

The worksheet then needs only the `#include`.
`off` also stops `js$`, `val$`, and every other string call until `#end settings`, so pass values to the library in a separate block after it:

```text
#include lib.cpd
name$ = 'O''Brien'
count$ = '3'
#html
<p id="greeting"></p>
<script>greet(js$(name$), val$(count$));</script>
#end html
```

A `#def` that holds the library does not suit one with `$` names.
Its body is read where it is called, and with `off` there the call is not expanded either.

## Error codes

These codes are new, except `CPD-3302` and `CPD-3303`, which now also cover strings.
For the others, see [Linter and Diagnostics](linter.md).

| Code | Severity | Meaning |
| ---- | -------- | ------- |
| CPD-2214 | Error | Macro name is a built-in string function |
| CPD-3208 | Error | Unknown character name in `chr$` (reported only when the document runs) |
| CPD-3209 | Error | `parsejson$` error: invalid JSON or path (reported only when the document runs) |
| CPD-3211 | Error | String literal not closed |
| CPD-3212 | Error | String name is a built-in string function |
| CPD-3213 | Warning | String name ends with a macro or macro parameter name |
| CPD-3214 | Error | A table row or column index is out of range, or a table has no rows or columns (reported only when the document runs) |
| CPD-3215 | Error | A table cell is not a number in `val$` (reported only when the document runs) |
| CPD-3216 | Error | A table is used as a string, or a string is used as a table |
| CPD-3217 | Error | A string or a table is assigned to a name that does not end with `$` |
| CPD-3218 | Error | A string, a text function, a join, or a table cell is used in math |
| CPD-3219 | Error | Invalid type comparison: a text with a number, or a text with `<`, `>`, `≤`, or `≥` |
| CPD-3220 | Error | `eval$` cannot run its text, or is used in text, a heading, `#html`, or `#markdown` |
| CPD-3221 | Error | `raw$` is used where no text is inserted |
| CPD-3222 | Error | `js$` cannot write a value: different units, infinity, or a complex number without `'true'`. Found when the document runs, not by the linter |
| CPD-3223 | Error | A string cannot be the text inside an HTML tag, as in `<s$>`. Found when the document runs, not by the linter |
| CPD-3302 | Error | Function or string function called with the wrong number of parameters |
| CPD-3303 | Error | Macro or string variable not defined |

## Changes to existing worksheets

Three existing patterns change:

- `#def` with the name of a built-in string function, such as `#def left$ = …`, is an error (`CPD-2214`).
- A `$` macro call that has the same name as a built-in string function now uses the function. `#def t$ = …`, `left$` used to be `lef` followed by the macro `t$`. It now calls the function `left$` instead.
- `#if`, `#else if`, or `#while` followed only by quoted text, such as `#if 'note'`, is now a [string condition](#strings-as-conditions): it is false for `''` and `'false'`, and true for any other text, such as `'note'`. It used to test the last calculated result.

Rename the macro or the macro call that ends with it.
Put a note after a real condition, as in `#if x > 0 'note`, or on its own line.

## Limitations

- **Custom functions** keep the value that `eval$` or a string function had when the function was defined.
  To read the current value, use a macro that expands to the expression.
- **`$Inline` and `$Block`** cannot assign strings.
  Assign the string outside, or use a macro.
- **A `#for` counter** cannot be named with `eval$`.

## See also

- [Settings](settings.md) · [Linter](linter.md)
- [Keyword Arguments](functions.md#optional-parameters-and-keyword-arguments) for macro parameters
