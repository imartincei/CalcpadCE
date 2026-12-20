using System;
using System.Collections.Generic;
using System.Text;

namespace Calcpad.Core
{
    /// <summary>Lexical rules for string variables, shared by the parsers and the linter.</summary>
    public static class StringSyntax
    {
        public static bool IsNameStart(char c) => Validator.IsVarStartingChar(c);

        public static bool IsNameChar(char c) => Validator.IsVarChar(c);

        /// <summary>Start of the string name whose <c>$</c> is at <paramref name="dollar"/>, or -1 if the name is empty.</summary>
        public static int NameStart(ReadOnlySpan<char> s, int dollar)
        {
            var i = dollar;
            while (i > 0 && IsNameChar(s[i - 1]))
                --i;

            while (i < dollar && !IsNameStart(s[i]))
                ++i;

            return i < dollar ? i : -1;
        }

        /// <summary>Index after the closing quote of the literal starting at <paramref name="quote"/>, or -1 if it is not closed.</summary>
        public static int LiteralEnd(ReadOnlySpan<char> s, int quote)
        {
            var q = s[quote];
            for (var i = quote + 1; i < s.Length; ++i)
            {
                if (s[i] != q)
                    continue;

                if (i + 1 < s.Length && s[i + 1] == q)
                    ++i;
                else
                    return i + 1;
            }
            return -1;
        }

        /// <summary>The value of a literal, given with its quotes: no quotes, doubled quotes collapsed.</summary>
        public static string Unescape(ReadOnlySpan<char> literal)
        {
            if (literal.Length < 2)
                return string.Empty;

            var q = literal[0];
            var inner = literal[1..(literal[^1] == q ? ^1 : literal.Length)];
            if (inner.IndexOf(q) < 0)
                return inner.ToString();

            var sb = new StringBuilder(inner.Length);
            for (var i = 0; i < inner.Length; ++i)
            {
                sb.Append(inner[i]);
                if (inner[i] == q && i + 1 < inner.Length && inner[i + 1] == q)
                    ++i;
            }
            return sb.ToString();
        }

        /// <summary>Reads <c>name$ =</c> at the start of a line. <paramref name="name"/> includes the <c>$</c>.</summary>
        public static bool TryReadAssignmentTarget(ReadOnlySpan<char> line, out string name, out int rhsStart)
        {
            name = null;
            rhsStart = -1;
            var i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
                ++i;

            var start = i;
            if (i >= line.Length || !IsNameStart(line[i]))
                return false;

            while (i < line.Length && IsNameChar(line[i]))
                ++i;

            if (i >= line.Length || line[i] != '$')
                return false;

            var end = ++i;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
                ++i;

            if (i >= line.Length || line[i] != '=' || i + 1 < line.Length && line[i + 1] == '=')
                return false;

            name = line[start..end].ToString();
            rhsStart = i + 1;
            return true;
        }

        /// <summary>
        /// Reads <c>part ('+' part)*</c>, where a part is a literal, a built-in string function call,
        /// a declared string name or a run of other text up to the next top-level <c>+</c> or quote.
        /// Returns the index after the last part.
        /// </summary>
        public static int ReadStringExpression(ReadOnlySpan<char> s, int start, Func<string, bool> isStringName,
            out bool hasStringPart, out bool unterminated)
        {
            hasStringPart = false;
            unterminated = false;
            var i = start;
            var end = start;
            var len = s.Length;
            while (true)
            {
                while (i < len && (s[i] == ' ' || s[i] == '\t'))
                    ++i;

                if (i < len && (s[i] == '\'' || s[i] == '"'))
                {
                    var n = LiteralEnd(s, i);
                    hasStringPart = true;
                    if (n < 0)
                    {
                        unterminated = true;
                        return len;
                    }
                    i = n;
                }
                else if (!TryReadNamePart(s, ref i, isStringName, out var isString))
                    i = SkipNumericRun(s, i);
                else if (isString)
                    hasStringPart = true;

                end = i;
                while (i < len && (s[i] == ' ' || s[i] == '\t'))
                    ++i;

                if (i < len && s[i] == '+')
                    ++i;
                else
                    return end;
            }
        }

        /// <summary>True if the text from <paramref name="start"/> is a string expression with a string part, optionally followed by a quoted comment.</summary>
        public static bool IsStringExpression(ReadOnlySpan<char> s, int start, Func<string, bool> isStringName)
        {
            var end = ReadStringExpression(s, start, isStringName, out var hasStringPart, out _);
            if (!hasStringPart)
                return false;

            var rest = s[end..].TrimStart();
            return rest.IsEmpty || rest[0] == '\'' || rest[0] == '"';
        }

        // A function call or declared name at i; false if the text there is neither
        private static bool TryReadNamePart(ReadOnlySpan<char> s, ref int i, Func<string, bool> isStringName, out bool isString)
        {
            isString = true;
            if (i >= s.Length || !IsNameStart(s[i]))
                return false;

            var j = i;
            while (j < s.Length && IsNameChar(s[j]))
                ++j;

            if (j >= s.Length || s[j] != '$')
                return false;

            var name = s[i..(j + 1)].ToString();
            ++j;
            if (StringCalculator.IsFunction(name))
            {
                if (j >= s.Length || s[j] != '(')
                    return false;

                var close = FindClose(s, j);
                i = close < 0 ? s.Length : close + 1;
                return true;
            }
            if (!isStringName(name))
                return false;

            i = j;
            return true;
        }

        /// <summary>Index of the bracket closing the one at <paramref name="open"/>, skipping literals, or -1.</summary>
        internal static int FindClose(ReadOnlySpan<char> s, int open)
        {
            var depth = 0;
            for (var i = open; i < s.Length; ++i)
            {
                var c = s[i];
                if (c == '\'' || c == '"')
                {
                    var end = LiteralEnd(s, i);
                    if (end < 0)
                        return -1;

                    i = end - 1;
                }
                else if (c == '(')
                    ++depth;
                else if (c == ')' && --depth == 0)
                    return i;
            }
            return -1;
        }

        /// <summary>Splits at top-level <paramref name="separator"/>, outside brackets and literals.</summary>
        internal static List<string> SplitTopLevel(string t, char separator)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < t.Length; ++i)
            {
                var c = t[i];
                if (c == '\'' || c == '"')
                {
                    var end = LiteralEnd(t, i);
                    if (end < 0)
                        break;

                    i = end - 1;
                }
                else if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (c == separator && depth == 0)
                {
                    parts.Add(t[start..i]);
                    start = i + 1;
                }
            }
            parts.Add(t[start..]);
            return parts;
        }

        /// <summary>
        /// Reads the run of name characters at <paramref name="i"/>.
        /// True when it ends in <c>$</c>: <paramref name="end"/> is then after the <c>$</c>.
        /// Otherwise <paramref name="end"/> is where to continue scanning.
        /// </summary>
        internal static bool TryReadName(ReadOnlySpan<char> s, int i, out int start, out int end)
        {
            start = i;
            end = i + 1;
            if (!IsNameChar(s[i]))
                return false;

            var j = i + 1;
            while (j < s.Length && IsNameChar(s[j]))
                ++j;

            end = j;
            if (j >= s.Length || s[j] != '$' || (start = NameStart(s, j)) < 0)
                return false;

            end = j + 1;
            return true;
        }

        internal static bool IsLiteralContext(ReadOnlySpan<char> s, int quote, bool inCall, Func<string, bool> isMacro = null)
        {
            if (inCall)
                return true;

            var j = SkipBack(s, quote - 1);
            if (j < 0)
                return IsLiteralBeforeComparison(s, quote);

            var c = s[j];
            var op = -1;
            if (c == '≡' || c == '≠')
                op = j;
            else if (c == '=' && j > 0 && (s[j - 1] == '=' || s[j - 1] == '!'))
                op = j - 1;

            if (op >= 0)
            {
                var k = SkipBack(s, op - 1);
                return k >= 0 && EndsWithStringOperand(s, k, isMacro);
            }
            if (c == '=' && (j == 0 || s[j - 1] is not ('<' or '>')))
            {
                var k = SkipBack(s, j - 1);
                if (k > 0 && s[k] == '$' && IsNameChar(s[k - 1]) && !IsMacroEndingAt(s, k, isMacro))
                    return true;
            }
            else if (c == '+')
            {
                var k = SkipBack(s, j - 1);
                if (k >= 0 && EndsWithStringOperand(s, k, isMacro))
                    return true;
            }
            return IsLiteralBeforeComparison(s, quote);
        }

        /// <summary>The ranges of the string literals in an expression, an unclosed one running to the end.</summary>
        public static List<(int Start, int End)> FindLiterals(ReadOnlySpan<char> s, Func<string, bool> isMacro = null)
        {
            var found = new List<(int, int)>();
            var separator = ' ';
            var calls = new Stack<bool>();
            var stringCalls = 0;
            for (var i = 0; i < s.Length; ++i)
            {
                var c = s[i];
                if (separator == ' ')
                {
                    if (c == '(')
                    {
                        var isCall = i > 0 && s[i - 1] == '$' && NameStart(s, i - 1) is var n && n >= 0 &&
                            StringCalculator.IsFunction(s[n..i].ToString());
                        calls.Push(isCall);
                        if (isCall)
                            ++stringCalls;
                    }
                    else if (c == ')')
                    {
                        if (calls.Count > 0 && calls.Pop())
                            --stringCalls;
                    }
                    else if ((c == '\'' || c == '"') && IsLiteralContext(s, i, stringCalls > 0, isMacro))
                    {
                        var end = LiteralEnd(s, i);
                        if (end < 0)
                        {
                            found.Add((i, s.Length));
                            break;
                        }
                        found.Add((i, end));
                        i = end - 1;
                        continue;
                    }
                }
                if ((c == '\'' || c == '"') && (separator == ' ' || separator == c))
                {
                    if (separator == c && i + 1 < s.Length && s[i + 1] == c)
                        ++i;
                    else
                        separator = separator == c ? ' ' : c;
                }
            }
            return found;
        }

        private static int SkipBack(ReadOnlySpan<char> s, int i)
        {
            while (i >= 0 && s[i] == ' ')
                --i;

            return i;
        }

        private static bool IsMacroEndingAt(ReadOnlySpan<char> s, int dollar, Func<string, bool> isMacro)
        {
            if (isMacro is null)
                return false;

            var start = NameStart(s, dollar);
            return start >= 0 && isMacro(s[start..(dollar + 1)].ToString());
        }

        // A quote counts only if it closed a literal, not a text segment
        private static bool EndsWithStringOperand(ReadOnlySpan<char> s, int k, Func<string, bool> isMacro)
        {
            var c = s[k];
            if (c == '\'' || c == '"')
            {
                var m = k - 1;
                while (m >= 0)
                {
                    if (s[m] != c)
                        --m;
                    else if (m > 0 && s[m - 1] == c)
                        m -= 2;
                    else
                        break;
                }
                return m >= 0 && IsLiteralContext(s, m, false, isMacro);
            }
            if (c == '$')
                return !IsMacroEndingAt(s, k, isMacro);

            if (c != ')')
                return false;

            var depth = 0;
            for (var m = k; m >= 0; --m)
            {
                if (s[m] == ')')
                    ++depth;
                else if (s[m] == '(' && --depth == 0)
                {
                    var n = m > 0 && s[m - 1] == '$' ? NameStart(s, m - 1) : -1;
                    return n >= 0 && StringCalculator.IsFunction(s[n..m].ToString());
                }
            }
            return false;
        }

        // 'a' == b$ or 'a' ≡ 'b'
        private static bool IsLiteralBeforeComparison(ReadOnlySpan<char> s, int quote)
        {
            var end = LiteralEnd(s, quote);
            if (end < 0)
                return false;

            var p = end;
            while (p < s.Length && s[p] == ' ')
                ++p;

            if (p >= s.Length)
                return false;

            if (s[p] == '≡' || s[p] == '≠')
                ++p;
            else if ((s[p] == '=' || s[p] == '!') && p + 1 < s.Length && s[p + 1] == '=')
                p += 2;
            else
                return false;

            while (p < s.Length && s[p] == ' ')
                ++p;

            if (p >= s.Length)
                return false;

            if (s[p] == '\'' || s[p] == '"')
                return true;

            var j = p;
            while (j < s.Length && IsNameChar(s[j]))
                ++j;

            return j > p && j < s.Length && s[j] == '$';
        }

        private static int SkipNumericRun(ReadOnlySpan<char> s, int i)
        {
            var depth = 0;
            for (; i < s.Length; ++i)
            {
                var c = s[i];
                if (c == '\'' || c == '"')
                    break;

                if (c == '(' || c == '[' || c == '{')
                    ++depth;
                else if ((c == ')' || c == ']' || c == '}') && depth > 0)
                    --depth;
                else if (c == '+' && depth == 0)
                    break;
            }
            return i;
        }

        /// <summary>The <c>macroCalls</c> value of the JSON after <c>#settings</c>, or null if absent or invalid.</summary>
        internal static MacroCallMode? ReadMacroCalls(ReadOnlySpan<char> json)
        {
            json = json.Trim();
            if (json.IndexOf("macroCalls", StringComparison.OrdinalIgnoreCase) < 0)
                return null;

            try
            {
                return SettingsDto.Parse(json.ToString())?.ParsedMacroCalls;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }

    /// <summary>The macro call mode through nested <c>#settings</c> blocks.</summary>
    public sealed class MacroCallsTracker
    {
        private readonly Stack<MacroCallMode> _stack = new();

        public MacroCallMode Mode { get; private set; }

        public void Reset(MacroCallMode mode)
        {
            Mode = mode;
            _stack.Clear();
        }

        public void EnterSettings(ReadOnlySpan<char> json)
        {
            _stack.Push(Mode);
            if (StringSyntax.ReadMacroCalls(json) is MacroCallMode mode)
                Mode = mode;
        }

        public void ExitSettings()
        {
            if (_stack.Count > 0)
                Mode = _stack.Pop();
        }
    }
}
