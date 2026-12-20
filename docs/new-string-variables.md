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
| `string$(x)` | the number `x` as text |
| `string$(x; 'true')` | the same, keeping the units |
| `val$(s)` | **number**: the text `s` as a number, or `NaN` if it is not one |
| `val$(s; 'true')` | the same, keeping the units |
| `space$(n)` | `n` spaces |
| `chr$('newline')` | a character that cannot be typed in a literal, by name |
| `typeOf$(x)` | `string`, `value`, `vector`, `matrix` or `complex` |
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
- Not available yet:
  - string tables
  - `#read` and `#write` of strings
  - strings in loop headers and in a `#while` condition
  - `#UI` on strings

## See also

- [Settings](new-settings.md) · [Linter](new-linter.md)
- [Keyword Arguments](new-keyword-arguments.md) for macro parameters
- [Migration Guide](migration-guide.md)
