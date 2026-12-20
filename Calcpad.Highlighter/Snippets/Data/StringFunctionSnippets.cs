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
                Description = "Converts a number to a string",
                Documentation = "Writes the scalar `x` as text, always with a dot as the decimal separator. With `'true'` as the second argument the units are kept.",
                Example = "s$ = string$(12.5)  ' '12.5'",
                Category = "Functions/String",
                KeywordType = "Function",
                ReturnType = CalcpadType.String,
                ReturnTypeDescription = "String",
                Parameters =
                [
                    new SnippetParameter { Name = "x", Type = ParameterType.Scalar, Description = "Number to convert" },
                    new SnippetParameter { Name = "keepUnits", Type = ParameterType.Any, Description = "Pass 'true' to keep the units", IsOptional = true }
                ]
            },
            new SnippetItem
            {
                Insert = "val$(§; §)",
                Description = "Converts a string to a number",
                Documentation = "Reads `s` as a number, with a dot or the system decimal separator, or `NaN` if it is not one. With `'true'` as the second argument the units are kept.",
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
                Documentation = "Returns the type of `x` as text: `string`, `value`, `vector`, `matrix` or `complex`.",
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
        ];
    }
}
