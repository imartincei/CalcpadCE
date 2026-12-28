using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Snippets.Models;

namespace Calcpad.Highlighter.Snippets.Data
{
    /// <summary>Snippet definitions for the built-in string functions, whose names end with $ and are case-sensitive.</summary>
    public static class StringFunctionSnippets
    {
        public static readonly SnippetItem[] Items =
        [
            new SnippetItem
            {
                Insert = "name$ = '§'",
                Description = "Assigns a string to a string variable",
                Documentation = "Declares or reassigns a string variable. The value is a literal in single or double quotes, a string variable, a string function call, or any of them joined with `+`. A string name ends with `$` and is case-sensitive.",
                Example = "greeting$ = 'Hello' + ' ' + 'world'",
                Category = "Functions/String"
            },
            new SnippetItem
            {
                Insert = "eval$(§)",
                Description = "Calculates a text as an expression",
                Documentation = "Pastes the text of `s` into the expression, as written. The text cannot be empty or contain quotes, line breaks, `#`, `$Plot`, `$Map`, or names ending with `$`. Take care with text from `#UI` inputs and files.",
                Example = "x = eval$('2' + '*3')  ' 6",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Unknown,
                ReturnTypeDescription = "Result of the expression",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "js$(§)",
                Description = "Value as a JavaScript literal",
                Documentation = "Gives a JavaScript string for a text, an array of rows for a table, and a number or array at full precision for a number, vector, or matrix. With `'true'` as the second argument each number is a text with its unit, as in `js$(x; 'true')`. The third argument is a number format, as in `js$(x; format='F2')`. It is safe inside `<script>`.",
                Example = "'var name = js$(s$);",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Text",
                Parameters =
                [
                    new SnippetParameter { Name = "x", Type = ParameterType.Any, Description = "Text, table, number, vector, or matrix" },
                    new SnippetParameter { Name = "keepUnits", Type = ParameterType.Any, Description = "Pass 'true' to keep the units", IsOptional = true },
                    new SnippetParameter { Name = "format", Type = ParameterType.Any, Description = "Number format, such as 'F2'", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "raw$(§)",
                Description = "Inserts text without HTML encoding",
                Documentation = "Strings in text are HTML-encoded, and `raw$` inserts them as they are. Use it only on its own, in text or on its own line. Take care with text from `#UI` inputs and files.",
                Example = "'raw$(s$)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Text",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "len$(§)",
                Description = "Length of a string",
                Documentation = "Returns the number of characters in `s`.",
                Example = "n = len$('hello')  ' 5",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Value,
                ReturnTypeDescription = "Number of characters",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "trim$(§)",
                Description = "Removes leading and trailing spaces",
                Documentation = "Returns `s` without the spaces at its start and end.",
                Example = "t$ = trim$('  a b  ')  ' 'a b'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Trimmed string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "ltrim$(§)",
                Description = "Removes leading spaces",
                Documentation = "Returns `s` without the spaces at its start.",
                Example = "t$ = ltrim$('  a b')  ' 'a b'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Trimmed string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "rtrim$(§)",
                Description = "Removes trailing spaces",
                Documentation = "Returns `s` without the spaces at its end.",
                Example = "t$ = rtrim$('a b  ')  ' 'a b'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Trimmed string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "ucase$(§)",
                Description = "Converts a string to upper case",
                Documentation = "Returns `s` in upper case, using the invariant culture.",
                Example = "u$ = ucase$('abc')  ' 'ABC'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Upper case string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "lcase$(§)",
                Description = "Converts a string to lower case",
                Documentation = "Returns `s` in lower case, using the invariant culture.",
                Example = "l$ = lcase$('ABC')  ' 'abc'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Lower case string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" }
                ]
            },
            new SnippetItem
            {
                Insert = "string$(§; §)",
                Description = "Converts a number to a string, or a vector or matrix to a table",
                Documentation = "Writes the scalar `x` as text, always with a dot as the decimal separator. The value is rounded to the Decimals setting. A vector gives a table of one row and a matrix a table of the same shape. With `'true'` as the second argument the units are kept. The third argument is a number format that replaces the rounding, as in `string$(x; format='F2')`.",
                Example = "s$ = string$(12.5)  ' '12.5'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "String",
                Parameters =
                [
                    new SnippetParameter { Name = "x", Type = ParameterType.Any, Description = "Number, vector or matrix to convert" },
                    new SnippetParameter { Name = "keepUnits", Type = ParameterType.Any, Description = "Pass 'true' to keep the units", IsOptional = true },
                    new SnippetParameter { Name = "format", Type = ParameterType.Any, Description = "Number format, such as 'F2'", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "val$(§; §)",
                Description = "Converts a string to a number, or a table to a matrix",
                Documentation = "Reads `s` as a number, with a dot or the system decimal separator, or `NaN` if it is not one. A table gives a matrix, and a cell that is not a number is an error. With `'true'` as the second argument the units are kept.",
                Example = "n = val$('12.5')  ' 12.5",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Value,
                ReturnTypeDescription = "Number",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text to convert" },
                    new SnippetParameter { Name = "keepUnits", Type = ParameterType.Any, Description = "Pass 'true' to keep the units", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "space$(§)",
                Description = "A string of n spaces",
                Documentation = "Returns `n` space characters.",
                Example = "s$ = space$(3)  ' '   '",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "String of spaces",
                Parameters =
                [
                    new SnippetParameter { Name = "n", Type = ParameterType.Integer, Description = "Number of spaces" }
                ]
            },
            new SnippetItem
            {
                Insert = "chr$(§)",
                Description = "A character by name",
                Documentation = "Returns a character that cannot be typed in a literal, by name. The only name today is `'newline'`.",
                Example = "n$ = chr$('newline')",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Single character string",
                Parameters =
                [
                    new SnippetParameter { Name = "name", Type = ParameterType.Any, Description = "Character name, such as 'newline'" }
                ]
            },
            new SnippetItem
            {
                Insert = "typeOf$(§)",
                Description = "The type of a value",
                Documentation = "Returns the type of `x` as text: `string`, `table`, `value`, `vector`, `matrix` or `complex`.",
                Example = "t$ = typeOf$(a)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Type name",
                Parameters =
                [
                    new SnippetParameter { Name = "x", Type = ParameterType.Any, Description = "A value" }
                ]
            },
            new SnippetItem
            {
                Insert = "left$(§; §)",
                Description = "The first n characters",
                Documentation = "Returns the first `n` characters of `s`.",
                Example = "l$ = left$('hello'; 2)  ' 'he'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Leading characters",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" },
                    new SnippetParameter { Name = "n", Type = ParameterType.Integer, Description = "Number of characters" }
                ]
            },
            new SnippetItem
            {
                Insert = "right$(§; §)",
                Description = "The last n characters",
                Documentation = "Returns the last `n` characters of `s`.",
                Example = "r$ = right$('hello'; 2)  ' 'lo'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Trailing characters",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" },
                    new SnippetParameter { Name = "n", Type = ParameterType.Integer, Description = "Number of characters" }
                ]
            },
            new SnippetItem
            {
                Insert = "compare$(§; §)",
                Description = "Compares two strings",
                Documentation = "Returns -1, 0 or 1 when `s1` sorts before, equal to or after `s2`.",
                Example = "c = compare$('a'; 'b')  ' -1",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Value,
                ReturnTypeDescription = "-1, 0 or 1",
                Parameters =
                [
                    new SnippetParameter { Name = "s1", Type = ParameterType.Any, Description = "First text" },
                    new SnippetParameter { Name = "s2", Type = ParameterType.Any, Description = "Second text" }
                ]
            },
            new SnippetItem
            {
                Insert = "find$(§; §)",
                Description = "Position of a substring",
                Documentation = "Returns the 1-based position of `needle` in `haystack`, 0 when it is not found, or a vector when there are several.",
                Example = "p = find$('ll'; 'hello')  ' 3",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Value,
                ReturnTypeDescription = "Position or 0",
                Parameters =
                [
                    new SnippetParameter { Name = "needle", Type = ParameterType.Any, Description = "Text to find" },
                    new SnippetParameter { Name = "haystack", Type = ParameterType.Any, Description = "Text to search" }
                ]
            },
            new SnippetItem
            {
                Insert = "parsejson$(§; §)",
                Description = "Reads a value from JSON",
                Documentation = "Returns the value at `path` in the JSON text `json`, as a string.",
                Example = "v$ = parsejson$('{\"a\": 1}'; 'a')",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Value as text",
                Parameters =
                [
                    new SnippetParameter { Name = "json", Type = ParameterType.Any, Description = "JSON text" },
                    new SnippetParameter { Name = "path", Type = ParameterType.Any, Description = "Path of the value" }
                ]
            },
            new SnippetItem
            {
                Insert = "mid$(§; §; §)",
                Description = "A part of a string",
                Documentation = "Returns `n` characters of `s` from the 1-based position `start`.",
                Example = "m$ = mid$('hello'; 2; 3)  ' 'ell'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Substring",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" },
                    new SnippetParameter { Name = "start", Type = ParameterType.Integer, Description = "Start position" },
                    new SnippetParameter { Name = "n", Type = ParameterType.Integer, Description = "Number of characters" }
                ]
            },
            new SnippetItem
            {
                Insert = "replace$(§; §; §)",
                Description = "Replaces text",
                Documentation = "Replaces every `old` in `s` with `new`.",
                Example = "r$ = replace$('a-b'; '-'; '+')  ' 'a+b'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Resulting string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" },
                    new SnippetParameter { Name = "old", Type = ParameterType.Any, Description = "Text to replace" },
                    new SnippetParameter { Name = "new", Type = ParameterType.Any, Description = "Replacement" }
                ]
            },
            new SnippetItem
            {
                Insert = "instr$(§; §; §)",
                Description = "Position of a substring from a start",
                Documentation = "Returns the 1-based position of `needle` in `s`, searching from `start`, or 0 when it is not found.",
                Example = "p = instr$(1; 'hello'; 'l')  ' 3",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Value,
                ReturnTypeDescription = "Position or 0",
                Parameters =
                [
                    new SnippetParameter { Name = "start", Type = ParameterType.Integer, Description = "Start position" },
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text to search" },
                    new SnippetParameter { Name = "needle", Type = ParameterType.Any, Description = "Text to find" }
                ]
            },
            new SnippetItem
            {
                Insert = "concat$(§; §)",
                Description = "Joins strings",
                Documentation = "Joins all arguments into one string.",
                Example = "c$ = concat$('a'; 'b'; 'c')  ' 'abc'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Joined string",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text" },
                    new SnippetParameter { Name = "more", Type = ParameterType.Any, Description = "More text", IsVariadic = true }
                ]
            },
            new SnippetItem
            {
                Insert = "name$ = ['§'; '§' | '§'; '§']",
                Description = "Assigns a table of strings to a string variable",
                Documentation = "Declares or reassigns a table. Cells in a row are separated by `;` and rows by `|`, as in a matrix. A cell is any string expression. Short rows are padded with empty cells. Read a cell with `name$(row; column)` and change it with `name$(row; column) = 'x'`. Rows and columns start at 1.",
                Example = "t$ = ['a'; 'b' | 'c'; 'd']",
                Category = "Functions/String"
            },
            new SnippetItem
            {
                Insert = "table$(§; §)",
                Description = "Creates a table of empty strings",
                Documentation = "Returns a table with `rows` rows and `cols` columns of empty strings.",
                Example = "t$ = table$(2; 3)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of empty strings",
                Parameters =
                [
                    new SnippetParameter { Name = "rows", Type = ParameterType.Integer, Description = "Number of rows" },
                    new SnippetParameter { Name = "cols", Type = ParameterType.Integer, Description = "Number of columns" }
                ]
            },
            new SnippetItem
            {
                Insert = "split$(§; §; §)",
                Description = "Splits a string into a table",
                Documentation = "Splits `s` at every `rowDelimiter` into rows, and each row at every `colDelimiter` into cells. Without a column delimiter each row is one cell. Short rows are padded with empty cells.",
                Example = "t$ = split$('a,b;c,d'; ';'; ',')",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of the pieces",
                Parameters =
                [
                    new SnippetParameter { Name = "s", Type = ParameterType.Any, Description = "Text to split" },
                    new SnippetParameter { Name = "rowDelimiter", Type = ParameterType.Any, Description = "Text between rows" },
                    new SnippetParameter { Name = "colDelimiter", Type = ParameterType.Any, Description = "Text between cells", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "join$(§; §; §)",
                Description = "Joins a table into a string",
                Documentation = "Joins the cells of `t`, with `colDelimiter` between the cells of a row and `rowDelimiter` between rows. Without a column delimiter every cell is joined with the row delimiter.",
                Example = "s$ = join$(t$; ';'; ',')",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "Joined string",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "rowDelimiter", Type = ParameterType.Any, Description = "Text between rows", IsOptional = true },
                    new SnippetParameter { Name = "colDelimiter", Type = ParameterType.Any, Description = "Text between cells", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "rowT$(§; §)",
                Description = "One row of a table",
                Documentation = "Returns row `row` of `t` as a table of one row.",
                Example = "r$ = rowT$(t$; 2)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of one row",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "row", Type = ParameterType.Integer, Description = "Row number, from 1" }
                ]
            },
            new SnippetItem
            {
                Insert = "colT$(§; §)",
                Description = "One column of a table",
                Documentation = "Returns column `col` of `t` as a table of one column.",
                Example = "c$ = colT$(t$; 2)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of one column",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "col", Type = ParameterType.Integer, Description = "Column number, from 1" }
                ]
            },
            new SnippetItem
            {
                Insert = "extractRowsT$(§; §)",
                Description = "Selected rows of a table",
                Documentation = "Returns the given rows of `t`, in the given order. The row numbers can be separate arguments or a vector.",
                Example = "r$ = extractRowsT$(t$; 3; 1)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of the rows",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "rows", Type = ParameterType.Any, Description = "Row numbers, from 1", IsVariadic = true }
                ]
            },
            new SnippetItem
            {
                Insert = "extractColsT$(§; §)",
                Description = "Selected columns of a table",
                Documentation = "Returns the given columns of `t`, in the given order. The column numbers can be separate arguments or a vector.",
                Example = "c$ = extractColsT$(t$; [1; 3])",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of the columns",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "cols", Type = ParameterType.Any, Description = "Column numbers, from 1", IsVariadic = true }
                ]
            },
            new SnippetItem
            {
                Insert = "subTable$(§; §; §; §; §)",
                Description = "A rectangular part of a table",
                Documentation = "Returns the cells from (`r1`; `c1`) to (`r2`; `c2`). Corners given in reverse order are swapped.",
                Example = "s$ = subTable$(t$; 2; 2; 3; 3)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Table of the cells",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "r1", Type = ParameterType.Integer, Description = "First row" },
                    new SnippetParameter { Name = "c1", Type = ParameterType.Integer, Description = "First column" },
                    new SnippetParameter { Name = "r2", Type = ParameterType.Integer, Description = "Last row" },
                    new SnippetParameter { Name = "c2", Type = ParameterType.Integer, Description = "Last column" }
                ]
            },
            new SnippetItem
            {
                Insert = "transposeT$(§)",
                Description = "Swaps the rows and columns of a table",
                Documentation = "Returns `t` with its rows and columns swapped.",
                Example = "u$ = transposeT$(t$)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Transposed table",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" }
                ]
            },
            new SnippetItem
            {
                Insert = "augmentT$(§; §)",
                Description = "Puts tables side by side",
                Documentation = "Returns the tables joined left to right. A shorter table is padded with empty cells.",
                Example = "u$ = augmentT$(a$; b$)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Combined table",
                Parameters =
                [
                    new SnippetParameter { Name = "t1", Type = ParameterType.Any, Description = "First table" },
                    new SnippetParameter { Name = "t2", Type = ParameterType.Any, Description = "Second table" },
                    new SnippetParameter { Name = "more", Type = ParameterType.Any, Description = "More tables", IsVariadic = true }
                ]
            },
            new SnippetItem
            {
                Insert = "stackT$(§; §)",
                Description = "Puts tables one below the other",
                Documentation = "Returns the tables joined top to bottom. A narrower table is padded with empty cells.",
                Example = "u$ = stackT$(a$; b$)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.Table,
                ReturnTypeDescription = "Combined table",
                Parameters =
                [
                    new SnippetParameter { Name = "t1", Type = ParameterType.Any, Description = "First table" },
                    new SnippetParameter { Name = "t2", Type = ParameterType.Any, Description = "Second table" },
                    new SnippetParameter { Name = "more", Type = ParameterType.Any, Description = "More tables", IsVariadic = true }
                ]
            },
            new SnippetItem
            {
                Insert = "rowToStringArray$(§; §)",
                Description = "A row as a JSON array of strings",
                Documentation = "Returns row `row` of `t` as JSON text, such as `[\"a\", \"b\"]`.",
                Example = "j$ = rowToStringArray$(t$; 1)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "JSON text",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "row", Type = ParameterType.Integer, Description = "Row number, from 1" }
                ]
            },
            new SnippetItem
            {
                Insert = "colToStringArray$(§; §)",
                Description = "A column as a JSON array of strings",
                Documentation = "Returns column `col` of `t` as JSON text, such as `[\"a\", \"c\"]`.",
                Example = "j$ = colToStringArray$(t$; 1)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "JSON text",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "col", Type = ParameterType.Integer, Description = "Column number, from 1" }
                ]
            },
            new SnippetItem
            {
                Insert = "tableToStringArray$(§)",
                Description = "A table as a JSON array of arrays",
                Documentation = "Returns `t` as JSON text, an array of rows, each an array of strings.",
                Example = "j$ = tableToStringArray$(t$)",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "JSON text",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" }
                ]
            },
            new SnippetItem
            {
                Insert = "htmltable$(§)",
                Description = "A table as an HTML table",
                Documentation = "Returns `t` as an HTML table. The first `headerRows` rows are header cells, none by default. `class` replaces the default CSS class `bordered`. On its own line, the table is shown in the report.",
                Example = "htmltable$(t$; 1; 'bordered wide')",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "HTML text",
                Parameters =
                [
                    new SnippetParameter { Name = "t", Type = ParameterType.Any, Description = "Table" },
                    new SnippetParameter { Name = "headerRows", Type = ParameterType.Integer, Description = "Number of header rows", IsOptional = true },
                    new SnippetParameter { Name = "class", Type = ParameterType.Any, Description = "CSS classes, as text", IsOptional = true }
                ]
            },
        ];
    }
}
