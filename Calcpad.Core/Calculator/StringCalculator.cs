using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Calcpad.Core
{
    /// <summary>The built-in string functions. Names are case-sensitive and end with <c>$</c>.</summary>
    public static class StringCalculator
    {
        private readonly record struct Function(int Min, int Max, bool ReturnsNumeric, bool NeedsParser, bool ReturnsTable = false, bool TakesTable = false);

        private const int Variadic = int.MaxValue;

        /// <summary>Pastes its text into the expression, so it returns neither text nor a number by itself.</summary>
        public const string Eval = "eval$";

        /// <summary>Inserts text without HTML encoding.</summary>
        public const string Raw = "raw$";

        /// <summary>A text, table, number, vector, or matrix as a JavaScript literal.</summary>
        public const string Js = "js$";

        private static readonly FrozenDictionary<string, Function> Functions =
            new Dictionary<string, Function>(StringComparer.Ordinal)
            {
                [Eval] = new(1, 1, false, true),
                [Raw] = new(1, 1, false, true),
                [Js] = new(1, 3, false, true, TakesTable: true),
                ["len$"] = new(1, 1, true, false),
                ["trim$"] = new(1, 1, false, false),
                ["ltrim$"] = new(1, 1, false, false),
                ["rtrim$"] = new(1, 1, false, false),
                ["ucase$"] = new(1, 1, false, false),
                ["lcase$"] = new(1, 1, false, false),
                ["string$"] = new(1, 3, false, true),
                ["val$"] = new(1, 2, true, false, TakesTable: true),
                ["space$"] = new(1, 1, false, false),
                ["chr$"] = new(1, 1, false, false),
                ["typeOf$"] = new(1, 1, false, true, TakesTable: true),
                ["left$"] = new(2, 2, false, false),
                ["right$"] = new(2, 2, false, false),
                ["compare$"] = new(2, 2, true, false),
                ["find$"] = new(2, 2, true, false),
                ["parsejson$"] = new(2, 2, false, false),
                ["mid$"] = new(3, 3, false, false),
                ["replace$"] = new(3, 3, false, false),
                ["instr$"] = new(3, 3, true, false),
                ["concat$"] = new(1, Variadic, false, false),
                ["table$"] = new(2, 2, false, true, true),
                ["split$"] = new(2, 3, false, true, true),
                ["join$"] = new(1, 3, false, true, TakesTable: true),
                ["rowT$"] = new(2, 2, false, true, true, true),
                ["colT$"] = new(2, 2, false, true, true, true),
                ["extractRowsT$"] = new(2, Variadic, false, true, true, true),
                ["extractColsT$"] = new(2, Variadic, false, true, true, true),
                ["subTable$"] = new(5, 5, false, true, true, true),
                ["transposeT$"] = new(1, 1, false, true, true, true),
                ["augmentT$"] = new(2, Variadic, false, true, true, true),
                ["stackT$"] = new(2, Variadic, false, true, true, true),
                ["rowToStringArray$"] = new(2, 2, false, true, TakesTable: true),
                ["colToStringArray$"] = new(2, 2, false, true, TakesTable: true),
                ["tableToStringArray$"] = new(1, 1, false, true, TakesTable: true),
                ["htmltable$"] = new(1, 3, false, true, TakesTable: true),
            }.ToFrozenDictionary(StringComparer.Ordinal);

        // The functions with optional parameters, which take keyword arguments. A default is an expression.
        private static readonly FrozenDictionary<string, (string Name, string Default)[]> Parameters =
            new Dictionary<string, (string Name, string Default)[]>(StringComparer.Ordinal)
            {
                [Js] = [("x", null), ("keepUnits", "'false'"), ("format", "''")],
                ["string$"] = [("x", null), ("keepUnits", "'false'"), ("format", "''")],
                ["val$"] = [("s", null), ("keepUnits", "'false'")],
                ["split$"] = [("s", null), ("rowDelimiter", null), ("colDelimiter", "''")],
                ["join$"] = [("t", null), ("rowDelimiter", "''"), ("colDelimiter", "''")],
                ["htmltable$"] = [("t", null), ("headerRows", "0"), ("class", "'bordered'")],
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, string> NamedChars =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["newline"] = "\n",
            }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyCollection<string> FunctionNames => Functions.Keys;

        public static bool IsFunction(string name) => Functions.ContainsKey(name);

        /// <summary>Whether the result is a number to splice into math, not text.</summary>
        public static bool ReturnsNumeric(string name) =>
            Functions.TryGetValue(name, out var f) && f.ReturnsNumeric;

        /// <summary>Whether the result is a table. <c>string$</c> is a table only for a vector or matrix, so it is not listed.</summary>
        public static bool ReturnsTable(string name) =>
            Functions.TryGetValue(name, out var f) && f.ReturnsTable;

        /// <summary>Whether the first argument can be a table.</summary>
        public static bool TakesTable(string name) =>
            Functions.TryGetValue(name, out var f) && f.TakesTable;

        /// <summary>Whether a table is never an argument and never the result.</summary>
        public static bool IsScalar(string name) =>
            Functions.TryGetValue(name, out var f) && !f.TakesTable && !f.ReturnsTable;

        /// <summary>Fewest and most arguments; <paramref name="max"/> is <see cref="int.MaxValue"/> for a variadic function.</summary>
        public static bool TryGetArity(string name, out int min, out int max)
        {
            if (Functions.TryGetValue(name, out var f))
            {
                min = f.Min;
                max = f.Max;
                return true;
            }
            min = max = 0;
            return false;
        }

        /// <summary>Whether arguments can be given as <c>name = value</c>.</summary>
        public static bool TakesKeywords(string name) => Parameters.ContainsKey(name);

        /// <summary>The position of a named parameter, or -1.</summary>
        public static int IndexOfParameter(string name, ReadOnlySpan<char> parameter)
        {
            if (Parameters.TryGetValue(name, out var parameters))
                for (var i = 0; i < parameters.Length; ++i)
                    if (parameter.SequenceEqual(parameters[i].Name))
                        return i;

            return -1;
        }

        /// <summary>The first parameter's argument, wherever it is in the list.</summary>
        public static string FirstArgument(string name, List<string> args)
        {
            foreach (var arg in args)
                if (TryReadKeyword(arg, out var key, out var value) && IndexOfParameter(name, key) == 0)
                    return value;

            return args[0];
        }

        /// <summary>Puts keyword arguments in position, with defaults for the optional ones left out before them.</summary>
        internal static List<string> BindArguments(string name, List<string> args)
        {
            if (!Parameters.TryGetValue(name, out var parameters))
                return args;

            var bound = new string[parameters.Length];
            var count = 0;
            var hasKeyword = false;
            for (var i = 0; i < args.Count; ++i)
            {
                var index = i;
                if (TryReadKeyword(args[i], out var key, out var value))
                {
                    hasKeyword = true;
                    index = IndexOfParameter(name, key);
                    if (index < 0)
                        throw Exceptions.UnknownKeywordArgument(key);

                    if (bound[index] is not null)
                        throw Exceptions.DuplicateArgument(key);

                    if (string.IsNullOrWhiteSpace(value))
                        throw Exceptions.EmptyArgument(i + 1, name);
                }
                else if (hasKeyword || i >= parameters.Length)
                    throw Exceptions.StringFunctionArguments();
                else
                    value = string.IsNullOrWhiteSpace(args[i]) ?
                        parameters[i].Default ?? throw Exceptions.EmptyArgument(i + 1, name) : args[i];

                bound[index] = value;
                count = Math.Max(count, index + 1);
            }
            for (var i = 0; i < parameters.Length; ++i)
                bound[i] ??= parameters[i].Default ?? throw Exceptions.StringFunctionArguments();

            return [.. bound.AsSpan(0, count)];
        }

        // "==" is a comparison
        private static bool TryReadKeyword(string arg, out string name, out string value)
        {
            name = value = null;
            var t = arg.AsSpan().Trim();
            if (t.IsEmpty || !StringSyntax.IsNameStart(t[0]))
                return false;

            var end = 1;
            while (end < t.Length && StringSyntax.IsNameChar(t[end]))
                ++end;

            var rest = t[end..].TrimStart();
            if (rest.IsEmpty || rest[0] != '=' || rest.Length > 1 && rest[1] == '=')
                return false;

            name = t[..end].ToString();
            value = rest[1..].ToString();
            return true;
        }

        /// <summary>True when <see cref="Evaluate"/> cannot compute the call and the math parser must.</summary>
        public static bool NeedsParser(string name, int argumentCount) =>
            Functions.TryGetValue(name, out var f) && (f.NeedsParser || name == "val$" && argumentCount == 2);

        /// <summary>Evaluates a call whose arguments are all text. Numbers are written with the invariant culture.</summary>
        public static string Evaluate(string name, string[] args)
        {
            if (!Functions.TryGetValue(name, out var f))
                throw Exceptions.InvalidFunction(name);

            if (args.Length < f.Min || args.Length > f.Max)
                throw Exceptions.StringFunctionArguments();

            if (NeedsParser(name, args.Length))
                throw new InvalidOperationException($"{name} needs the math parser.");

            return name switch
            {
                "len$" => Format(args[0].Length),
                "trim$" => args[0].Trim(),
                "ltrim$" => args[0].TrimStart(),
                "rtrim$" => args[0].TrimEnd(),
                "ucase$" => args[0].ToUpperInvariant(),
                "lcase$" => args[0].ToLowerInvariant(),
                "val$" => Val(args[0]),
                "space$" => new string(' ', Math.Max(ParseInt(args[0]), 0)),
                "chr$" => Chr(args[0]),
                "left$" => Left(args[0], ParseInt(args[1])),
                "right$" => Right(args[0], ParseInt(args[1])),
                "compare$" => Format(Math.Sign(string.CompareOrdinal(args[0], args[1]))),
                "find$" => Find(args[0], args[1]),
                "parsejson$" => ParseJson(args[0], args[1]),
                "mid$" => Mid(args[0], ParseInt(args[1]), ParseInt(args[2])),
                "replace$" => args[1].Length == 0 ? args[0] : args[0].Replace(args[1], args[2], StringComparison.Ordinal),
                "instr$" => InStr(ParseInt(args[0]), args[1], args[2]),
                "concat$" => string.Concat(args),
                _ => throw Exceptions.InvalidFunction(name)
            };
        }

        private static string Format(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static string Val(string s) =>
            TryParseNumber(s, out var d) ? d.ToString(CultureInfo.InvariantCulture) : "0/0";

        internal static bool TryParseNumber(string s, out double d)
        {
            s = s.Trim();
            // No thousands separators, or "1,5" would read as 15 before the decimal comma is tried
            return (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ||
                double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) &&
                double.IsFinite(d);
        }

        private static string Chr(string name) =>
            NamedChars.TryGetValue(name, out var c)
                ? c
                : throw Exceptions.UnknownCharacterName(name, string.Join(", ", NamedChars.Keys));

        private static string Left(string s, int count) =>
            s[..Math.Clamp(count, 0, s.Length)];

        private static string Right(string s, int count) =>
            s[^Math.Clamp(count, 0, s.Length)..];

        private static string Mid(string s, int start, int count)
        {
            var i = Math.Max(start - 1, 0);
            if (i >= s.Length || count <= 0)
                return string.Empty;

            return s.Substring(i, (int)Math.Min(count, (long)s.Length - i));
        }

        private static string InStr(int start, string s, string value)
        {
            var i = Math.Max(start, 1) - 1;
            if (i >= s.Length)
                return "0";

            var pos = s.IndexOf(value, i, StringComparison.Ordinal);
            return Format(pos < 0 ? 0 : pos + 1);
        }

        private static string Find(string needle, string haystack)
        {
            var indices = new List<int>();
            var offset = 0;
            while (offset < haystack.Length)
            {
                var pos = haystack.IndexOf(needle, offset, StringComparison.Ordinal);
                if (pos < 0)
                    break;

                indices.Add(pos + 1);
                offset = pos + 1;
            }
            return indices.Count switch
            {
                0 => "0",
                1 => Format(indices[0]),
                _ => "[" + string.Join("; ", indices) + "]"
            };
        }

        private static string ParseJson(string json, string path)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw Exceptions.InvalidJson(ex.Message);
            }
            using (doc)
            {
                var current = doc.RootElement;
                if (!string.IsNullOrEmpty(path))
                {
                    foreach (var (name, index, isIndex) in ParseJsonPath(path))
                    {
                        if (isIndex)
                        {
                            if (current.ValueKind != JsonValueKind.Array)
                                throw Exceptions.JsonCannotIndexNonArray(index);

                            if (index < 0 || index >= current.GetArrayLength())
                                throw Exceptions.JsonIndexOutOfRange(index);

                            current = current[index];
                        }
                        else
                        {
                            if (current.ValueKind != JsonValueKind.Object)
                                throw Exceptions.JsonCannotAccessProperty(name);

                            if (!current.TryGetProperty(name, out var next))
                                throw Exceptions.JsonPropertyNotFound(name);

                            current = next;
                        }
                    }
                }
                return current.ValueKind switch
                {
                    JsonValueKind.String => current.GetString() ?? string.Empty,
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => string.Empty,
                    _ => current.GetRawText()
                };
            }
        }

        private static List<(string Name, int Index, bool IsIndex)> ParseJsonPath(string path)
        {
            var segments = new List<(string, int, bool)>();
            var i = 0;
            while (i < path.Length)
            {
                if (path[i] == '[')
                {
                    ++i;
                    if (i < path.Length && (path[i] == '"' || path[i] == '\''))
                    {
                        var quote = path[i++];
                        var start = i;
                        while (i < path.Length && path[i] != quote)
                            ++i;

                        segments.Add((path[start..i], 0, false));
                        if (i < path.Length)
                            ++i;

                        if (i < path.Length && path[i] == ']')
                            ++i;
                    }
                    else
                    {
                        var start = i;
                        while (i < path.Length && path[i] != ']')
                            ++i;

                        var text = path[start..i];
                        if (i < path.Length)
                            ++i;

                        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                            throw Exceptions.JsonInvalidArrayIndex(text);

                        segments.Add((null, index, true));
                    }
                }
                else if (path[i] == '.')
                    ++i;
                else
                {
                    var start = i;
                    while (i < path.Length && path[i] != '.' && path[i] != '[')
                        ++i;

                    segments.Add((path[start..i], 0, false));
                }
            }
            return segments;
        }

        private static int ParseInt(string s)
        {
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !double.IsNaN(d))
                return (int)Math.Clamp(d, int.MinValue, int.MaxValue);

            return 0;
        }
    }
}
