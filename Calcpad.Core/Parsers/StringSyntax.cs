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

        /// <summary>The string name a line declares: an assignment, <c>#read</c> or <c>#UI</c>.</summary>
        public static bool TryReadDeclaredName(ReadOnlySpan<char> line, out string name) =>
            TryReadAssignmentTarget(line, out name, out _) || TryReadDataTarget(line, out name) || TryReadUiTarget(line, out name, out _);

        /// <summary>Reads <c>#read name$ ...</c>, which declares the name.</summary>
        public static bool TryReadDataTarget(ReadOnlySpan<char> line, out string name)
        {
            name = null;
            var i = SkipBlanks(line, 0);
            if (!line[i..].StartsWith("#read", StringComparison.OrdinalIgnoreCase))
                return false;

            i = SkipBlanks(line, i + 5);
            var start = i;
            if (i >= line.Length || !IsNameStart(line[i]))
                return false;

            while (i < line.Length && IsNameChar(line[i]))
                ++i;

            if (i >= line.Length || line[i] != '$')
                return false;

            name = line[start..(i + 1)].ToString();
            return true;
        }

        /// <summary>The first character of the <c>type=</c> option of a #read or #write line, or '\0' when there is none.</summary>
        public static char ReadTypeOption(ReadOnlySpan<char> line)
        {
            var skipped = 0;
            foreach (var range in line.Split(' '))
            {
                var token = line[range];
                if (token.IsEmpty)
                    continue;

                if (++skipped > 4 && token.StartsWith("type=", StringComparison.OrdinalIgnoreCase) && token.Length > 5)
                    return token[5];
            }
            return '\0';
        }

        /// <summary>Syntax only: a bracket literal, a table function call, or a name that <paramref name="isTableName"/> accepts.</summary>
        public static bool IsTableShape(string expr, Func<string, bool> isTableName)
        {
            var t = expr.Trim();
            if (t.Length == 0)
                return false;

            if (t[0] == '[')
                return true;

            if (!TryReadName(t, 0, out var start, out var k) || start != 0)
                return false;

            var name = t[..k];
            if (k == t.Length)
                return isTableName(name);

            return t[k] == '(' && FindClose(t, k) == t.Length - 1 && StringCalculator.ReturnsTable(name);
        }

        /// <summary>Reads <c>#UI {json} name$ =</c>. <paramref name="bodyStart"/> is where <c>name$</c> starts.</summary>
        public static bool TryReadUiTarget(ReadOnlySpan<char> line, out string name, out int bodyStart)
        {
            name = null;
            bodyStart = -1;
            var i = SkipBlanks(line, 0);
            if (!line[i..].StartsWith("#UI", StringComparison.OrdinalIgnoreCase))
                return false;

            i = SkipBlanks(line, i + 3);
            if (i < line.Length && line[i] == '{')
            {
                var close = line[i..].IndexOf('}');
                if (close < 0)
                    return false;

                i = SkipBlanks(line, i + close + 1);
            }
            if (!TryReadAssignmentTarget(line[i..], out name, out _))
                return false;

            bodyStart = i;
            return true;
        }

        private static int SkipBlanks(ReadOnlySpan<char> s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
                ++i;

            return i;
        }

        /// <summary>Reads <c>name$(args) =</c> at the start of a line. <paramref name="args"/> is the text between the parentheses.</summary>
        public static bool TryReadElementTarget(ReadOnlySpan<char> line, out string name, out string args, out int rhsStart)
        {
            name = args = null;
            rhsStart = -1;
            var i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
                ++i;

            var start = i;
            if (i >= line.Length || !IsNameStart(line[i]))
                return false;

            while (i < line.Length && IsNameChar(line[i]))
                ++i;

            if (i + 1 >= line.Length || line[i] != '$' || line[i + 1] != '(')
                return false;

            var open = i + 1;
            var close = FindClose(line, open);
            if (close < 0)
                return false;

            i = close + 1;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
                ++i;

            if (i >= line.Length || line[i] != '=' || i + 1 < line.Length && line[i + 1] == '=')
                return false;

            name = line[start..open].ToString();
            args = line[(open + 1)..close].ToString();
            rhsStart = i + 1;
            return true;
        }

        /// <summary>
        /// Reads <c>part ('+' part)*</c>, where a part is a literal, a table literal, a built-in string function call,
        /// a declared string name, an element <c>name$(i; j)</c> or a run of other text up to the next top-level <c>+</c> or quote.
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
                else if (i < len && s[i] == '[' && TryReadTableLiteral(s, ref i, isStringName))
                    hasStringPart = true;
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

        /// <summary>
        /// Length of an <c>#if</c> or <c>#while</c> condition that is wholly text, or -1. Only a comment may follow it.
        /// </summary>
        public static int ReadTextCondition(ReadOnlySpan<char> s, Func<string, bool> isStringName, Func<string, bool> isTableName)
        {
            var end = ReadStringExpression(s, 0, isStringName, out _, out var unterminated);
            if (unterminated || !IsCommentOnly(s[end..]))
                return -1;

            var hasText = false;
            foreach (var part in SplitTopLevel(s[..end].ToString(), '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    return -1;

                if (IsTextOperand(t, isStringName, isTableName))
                    hasText = true;
                else if (t.AsSpan().IndexOfAny("=≡≠<>≤≥∧∨⊕!") >= 0)
                    return -1;
            }
            return hasText ? end : -1;
        }

        // A literal, a string name, a table cell, a call that returns text, or one of these in parentheses
        internal static bool IsTextOperand(string t, Func<string, bool> isStringName, Func<string, bool> isTableName)
        {
            if (t[0] is '\'' or '"')
                return LiteralEnd(t, 0) == t.Length;

            if (t[0] == '(')
            {
                if (FindClose(t, 0) != t.Length - 1)
                    return false;

                var inner = t[1..^1].Trim();
                return ReadTextCondition(inner, isStringName, isTableName) == inner.Length;
            }

            if (!TryReadName(t, 0, out var start, out var k) || start != 0)
                return false;

            var name = t[..k];
            var isCall = k < t.Length && t[k] == '(' && FindClose(t, k) == t.Length - 1;
            if (StringCalculator.IsFunction(name))
                return isCall && name != StringCalculator.Eval && !StringCalculator.ReturnsNumeric(name);

            // s$(x) on a string calls the function it names
            return isStringName(name) && (k == t.Length || isCall && isTableName(name));
        }

        private static bool IsCommentOnly(ReadOnlySpan<char> s)
        {
            var quote = ' ';
            foreach (var c in s)
            {
                if (c is '\'' or '"')
                    quote = quote == ' ' ? c : quote == c ? ' ' : quote;
                else if (quote == ' ' && !char.IsWhiteSpace(c))
                    return false;
            }
            return true;
        }

        /// <summary>True if the text is one bracket literal with a string in at least one cell.</summary>
        public static bool IsTableLiteral(ReadOnlySpan<char> s, Func<string, bool> isStringName)
        {
            var i = 0;
            return s.Length > 0 && s[0] == '[' && TryReadTableLiteral(s, ref i, isStringName) && i == s.Length;
        }

        /// <summary>Reads a literal whose cells are only quoted or plain text, without evaluating anything.</summary>
        internal static bool TryReadPlainTable(string text, out StringTable table)
        {
            table = null;
            var t = text?.Trim() ?? string.Empty;
            if (t.Length < 2 || t[0] != '[' || FindClose(t, 0, '[', ']') != t.Length - 1)
                return false;

            var rows = new List<IReadOnlyList<string>>();
            foreach (var row in SplitTopLevel(t[1..^1], '|'))
            {
                var cells = new List<string>();
                foreach (var part in SplitTopLevel(row, ';'))
                {
                    var cell = part.Trim();
                    cells.Add(cell.Length > 0 && cell[0] is '\'' or '"' && LiteralEnd(cell, 0) == cell.Length ? Unescape(cell) : cell);
                }
                rows.Add(cells);
            }
            table = StringTable.FromRows(rows);
            return true;
        }

        /// <summary>
        /// Reads <c>name = 'text'</c> or <c>name = ['a'; ...]</c>, where the name has no <c>$</c>.
        /// </summary>
        public static bool TryReadMissingDollar(ReadOnlySpan<char> line, out int start, out int end)
        {
            start = end = SkipBlanks(line, 0);
            if (start >= line.Length || !IsNameStart(line[start]))
                return false;

            while (end < line.Length && IsNameChar(line[end]))
                ++end;

            var i = SkipBlanks(line, end);
            if (i >= line.Length || line[i] != '=')
                return false;

            i = SkipBlanks(line, i + 1);
            if (i >= line.Length)
                return false;

            if (line[i] is '\'' or '"')
                return !HasComparison(line[i..]);

            var close = line[i] == '[' ? FindClose(line, i, '[', ']') : -1;
            if (close < 0)
                return false;

            foreach (var row in SplitTopLevel(line[(i + 1)..close].ToString(), '|'))
                foreach (var part in SplitTopLevel(row, ';'))
                {
                    var cell = part.Trim();
                    if (cell.Length > 0 && cell[0] is '\'' or '"' && LiteralEnd(cell, 0) == cell.Length)
                        return true;
                }

            return false;
        }

        // r = 'x' == s$ gives a number
        private static bool HasComparison(ReadOnlySpan<char> s)
        {
            for (var i = 0; i < s.Length; ++i)
            {
                if (s[i] is '\'' or '"')
                {
                    var end = LiteralEnd(s, i);
                    if (end < 0)
                        return false;

                    i = end - 1;
                }
                else if (s[i] is '≡' or '≠' or '<' or '>' or '≤' or '≥' || s[i] is '=' or '!' && i + 1 < s.Length && s[i + 1] == '=')
                    return true;
            }
            return false;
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
                isString = name != StringCalculator.Eval && !StringCalculator.ReturnsNumeric(name);
                return true;
            }
            if (!isStringName(name))
                return false;

            if (j < s.Length && s[j] == '(')
            {
                var close = FindClose(s, j);
                i = close < 0 ? s.Length : close + 1;
                return true;
            }
            i = j;
            return true;
        }

        // A bracket literal with a string in at least one cell
        private static bool TryReadTableLiteral(ReadOnlySpan<char> s, ref int i, Func<string, bool> isStringName)
        {
            var close = FindClose(s, i, '[', ']');
            if (close < 0)
                return false;

            var content = s[(i + 1)..close].ToString();
            foreach (var row in SplitTopLevel(content, '|'))
                foreach (var cell in SplitTopLevel(row, ';'))
                    if (IsStringExpression(cell, 0, isStringName))
                    {
                        i = close + 1;
                        return true;
                    }

            return false;
        }

        /// <summary>Index of the bracket closing the one at <paramref name="open"/>, skipping literals, or -1.</summary>
        public static int FindClose(ReadOnlySpan<char> s, int open, char opening = '(', char closing = ')')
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
                else if (c == opening)
                    ++depth;
                else if (c == closing && --depth == 0)
                    return i;
            }
            return -1;
        }

        /// <summary>Splits at top-level <paramref name="separator"/>, outside brackets and literals.</summary>
        public static List<string> SplitTopLevel(string t, char separator)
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

        /// <param name="anySide">Whether a comparison makes a literal even with a number on the other side.</param>
        internal static bool IsLiteralContext(ReadOnlySpan<char> s, int quote, bool inCall, Func<string, bool> isMacro = null,
            bool anySide = false)
        {
            if (inCall)
                return true;

            var j = SkipBack(s, quote - 1);
            if (j < 0)
                return IsLiteralBeforeComparison(s, quote, anySide);

            var c = s[j];
            // A quote after a comparison is a literal, whatever is on the other side
            if (anySide && IsAfterComparison(s, j) && LiteralEnd(s, quote) >= 0)
                return true;

            var op = -1;
            if (c is '≡' or '≠' or '<' or '>' or '≤' or '≥')
                op = j;
            else if (c == '=' && j > 0 && s[j - 1] is '=' or '!' or '<' or '>')
                op = j - 1;

            if (op >= 0)
            {
                var k = SkipBack(s, op - 1);
                return k >= 0 && EndsWithStringOperand(s, k, isMacro);
            }
            if (c == '=')
            {
                var k = SkipBack(s, j - 1);
                if (k > 0 && s[k] == '$' && IsNameChar(s[k - 1]) && !IsMacroEndingAt(s, k, isMacro))
                    return true;

                if (k > 0 && s[k] == ')' && IsElementTarget(s, k))
                    return true;
            }
            else if (c == '+')
            {
                var k = SkipBack(s, j - 1);
                if (k >= 0 && EndsWithStringOperand(s, k, isMacro))
                    return true;
            }
            return IsLiteralBeforeComparison(s, quote, anySide);
        }

        private static bool HasStringName(ReadOnlySpan<char> s)
        {
            for (var i = 1; i < s.Length; ++i)
                if (s[i] == '$' && IsNameChar(s[i - 1]))
                    return true;

            return false;
        }

        // j is the last character before the quote
        private static bool IsAfterComparison(ReadOnlySpan<char> s, int j)
        {
            var c = s[j];
            var length = c is '≡' or '≠' or '<' or '>' or '≤' or '≥' ? 1
                : c == '=' && j > 0 && s[j - 1] is '=' or '!' or '<' or '>' ? 2
                : 0;
            return length > 0 && SkipBack(s, j - length) >= 0;
        }

        // t$(i; j) =, with the name first on the line
        private static bool IsElementTarget(ReadOnlySpan<char> s, int close)
        {
            var depth = 0;
            for (var m = close; m >= 0; --m)
            {
                if (s[m] == ')')
                    ++depth;
                else if (s[m] == '(' && --depth == 0)
                {
                    var n = m > 0 && s[m - 1] == '$' ? NameStart(s, m - 1) : -1;
                    return n >= 0 && s[..n].IsWhiteSpace();
                }
            }
            return false;
        }

        // [ right after name$ =
        private static bool IsTableRoot(ReadOnlySpan<char> s, int bracket, Func<string, bool> isMacro)
        {
            var j = SkipBack(s, bracket - 1);
            if (j < 0 || s[j] != '=' || j > 0 && s[j - 1] is '<' or '>' or '=' or '!')
                return false;

            var k = SkipBack(s, j - 1);
            return k > 0 && s[k] == '$' && IsNameChar(s[k - 1]) && !IsMacroEndingAt(s, k, isMacro);
        }

        /// <summary>The ranges of the string literals in an expression, an unclosed one running to the end.</summary>
        public static List<(int Start, int End)> FindLiterals(ReadOnlySpan<char> s, Func<string, bool> isMacro = null,
            bool isCondition = false)
        {
            // Other lines keep their quotes as text, as without strings
            var anySide = isCondition || HasStringName(s);
            var found = new List<(int, int)>();
            var separator = ' ';
            var calls = new Stack<bool>();
            var brackets = new Stack<bool>();
            var stringCalls = 0;
            var tables = 0;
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
                    else if (c == '[')
                    {
                        var isTable = tables > 0 || IsTableRoot(s, i, isMacro);
                        brackets.Push(isTable);
                        if (isTable)
                            ++tables;
                    }
                    else if (c == ']')
                    {
                        if (brackets.Count > 0 && brackets.Pop())
                            --tables;
                    }
                    else if ((c == '\'' || c == '"') && IsLiteralContext(s, i, stringCalls > 0 || tables > 0, isMacro, anySide))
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

        /// <summary>True if <paramref name="index"/> is in a literal of the line, or of a string function call in its text.</summary>
        internal static bool IsInLiteral(string line, int index)
        {
            var literals = FindLiterals(line);
            var l = 0;
            var text = ' ';
            for (var i = 0; i < index;)
            {
                var c = line[i];
                if (l < literals.Count && literals[l].Start == i)
                {
                    i = literals[l++].End;
                    if (i > index)
                        return true;
                }
                else if (c is '\'' or '"')
                {
                    if (text == c && i + 1 < line.Length && line[i + 1] == c)
                        ++i;
                    else if (text == ' ' || text == c)
                        text = text == c ? ' ' : c;

                    ++i;
                }
                else if (!IsNameChar(c))
                    ++i;
                else if (TryReadName(line, i, out var start, out i) && i < index && line[i] == '(' &&
                    StringCalculator.IsFunction(line[start..i]))
                {
                    // The text's doubled quote is one quote, padded to keep positions
                    var call = text == ' ' ? line : string.Concat(line.AsSpan(0, i), line[i..].Replace($"{text}{text}", $"{text} "));
                    var close = FindClose(call, i);
                    if (close >= 0 && close < index)
                        continue;

                    for (var j = i + 1; j < index; ++j)
                        if (call[j] is '\'' or '"')
                        {
                            var end = LiteralEnd(call, j);
                            if (end < 0 || end > index)
                                return true;

                            j = end - 1;
                        }
                }
            }
            return false;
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
                    return n >= 0 && (StringCalculator.IsFunction(s[n..m].ToString()) || !IsMacroEndingAt(s, m - 1, isMacro));
                }
            }
            return false;
        }

        // 'a' == b$ or 'a' > 0
        private static bool IsLiteralBeforeComparison(ReadOnlySpan<char> s, int quote, bool anySide)
        {
            var end = LiteralEnd(s, quote);
            if (end < 0)
                return false;

            var p = end;
            while (p < s.Length && s[p] == ' ')
                ++p;

            if (p >= s.Length)
                return false;

            if (s[p] is '≡' or '≠' or '<' or '>' or '≤' or '≥')
                ++p;
            else if ((s[p] == '=' || s[p] == '!') && p + 1 < s.Length && s[p + 1] == '=')
                p += 2;
            else
                return false;

            if (anySide)
                return !s[p..].IsWhiteSpace();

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
                {
                    // A literal inside brackets belongs to the run
                    var n = depth > 0 ? LiteralEnd(s, i) : -1;
                    if (n < 0)
                        break;

                    i = n - 1;
                }
                else if (c == '(' || c == '[' || c == '{')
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
