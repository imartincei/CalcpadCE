using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        // Check pass: an eval$ text is unknown, so the line cannot be fully checked
        private bool _isDynamicEval;
        private bool _isUncheckable;
        // Check pass: names that eval$ may create
        private readonly List<Regex> _evalNames = [];
        private bool _isAnyNameCreated;
        // Check pass: the token whose string arguments are being checked
        private Token _checkToken;
        // Check pass: inside typeOf$, where an undefined name is allowed
        private bool _isTypeQuery;

        // The text to paste, or null when the check pass cannot know it
        private string EvalPaste(string argsText)
        {
            var args = SplitArguments(argsText);
            CheckArity(StringCalculator.Eval, args.Count);
            var arg = args[0];
            if (!IsText(arg))
                throw Exceptions.EvalNeedsText(arg.Trim());

            string text;
            if (!_isCheck)
                text = EvalText(arg);
            else if (!TryReadConstant(arg, out text))
            {
                CheckText(arg);
                _isDynamicEval = true;
                return null;
            }
            // The only way from text to code, so the limits are checked here
            CheckEvalText(text);
            return text;
        }

        private static void CheckEvalText(string text)
        {
            var isAllowed = !string.IsNullOrWhiteSpace(text) &&
                text.AsSpan().IndexOfAny("'\"#") < 0 &&
                !text.Contains("$plot", StringComparison.OrdinalIgnoreCase) &&
                !text.Contains("$map", StringComparison.OrdinalIgnoreCase);

            for (var i = 0; isAllowed && i < text.Length; ++i)
            {
                var c = text[i];
                isAllowed = !(char.IsControl(c) && c != '\t' || c is '\u2028' or '\u2029' ||
                    c == '$' && i > 0 && StringSyntax.IsNameChar(text[i - 1]));
            }
            if (!isAllowed)
                throw Exceptions.EvalTextNotAllowed(text);
        }

        // The value of an argument made only of literals
        private static bool TryReadConstant(string arg, out string text)
        {
            text = null;
            var sb = new StringBuilder();
            foreach (var part in StringSyntax.SplitTopLevel(Unwrap(arg), '+'))
            {
                var t = part.Trim();
                if (t.Length == 0 || t[0] is not ('\'' or '"') || StringSyntax.LiteralEnd(t, 0) != t.Length)
                    return false;

                sb.Append(StringSyntax.Unescape(t));
            }
            text = sb.ToString();
            return true;
        }

        private static bool IsPlainName(ReadOnlySpan<char> s)
        {
            if (s.IsEmpty || !StringSyntax.IsNameStart(s[0]))
                return false;

            foreach (var c in s)
                if (!StringSyntax.IsNameChar(c))
                    return false;

            return true;
        }

        private static int IndexOfTopLevelAssignment(string t)
        {
            var depth = 0;
            for (var i = 0; i < t.Length; ++i)
            {
                var c = t[i];
                if (c is '\'' or '"')
                    i = SkipLiteral(t, i) - 1;
                else if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (c == '=' && depth == 0)
                {
                    if (i + 1 < t.Length && t[i + 1] == '=')
                        ++i;
                    else if (i == 0 || t[i - 1] is not ('!' or '<' or '>'))
                        return i;
                }
            }
            return -1;
        }

        // Records the names an eval$ with an unknown text could define
        private void NoteEvalNames(string text)
        {
            var calls = FindDynamicEvals(text);
            if (calls.Count == 0)
                return;

            var eq = IndexOfTopLevelAssignment(text);
            var brace = text.IndexOf('{');
            if (brace >= 0 && calls.Exists(c => c.Start > brace && text.IndexOf('=', c.End) >= 0))
                _isAnyNameCreated = true;

            var first = calls[0].Start;
            if (eq < 0 ? text.AsSpan(0, first).IsWhiteSpace() : first < eq)
                AddEvalName(text, eq < 0 ? text.Length : eq, calls);

            // A text with its own definition, as in a header
            foreach (var (_, _, pattern) in calls)
                if (IndexOfTopLevelAssignment(pattern) is var at && at > 0)
                    AddNamePattern(pattern[..at]);
        }

        private void AddEvalName(string text, int length, List<(int Start, int End, string Pattern)> calls)
        {
            var target = new StringBuilder();
            var at = 0;
            foreach (var (start, end, pattern) in calls)
            {
                if (start >= length)
                    break;

                target.Append(text, at, start - at).Append(pattern);
                at = end;
            }
            if (at < length)
                target.Append(text, at, length - at);

            AddNamePattern(target.ToString());
        }

        private void AddNamePattern(string target)
        {
            var name = target.TrimStart();
            var n = 0;
            while (n < name.Length && (name[n] == '*' || StringSyntax.IsNameChar(name[n])))
                ++n;

            name = name[..n];
            if (name.AsSpan().IndexOfAnyExcept('*') < 0)
                _isAnyNameCreated = true;
            else
                _evalNames.Add(new Regex($"^{Regex.Escape(name).Replace("\\*", ".*")}$", RegexOptions.CultureInvariant));
        }

        // Each eval$ call whose text is unknown, with its literals kept and the rest as *
        private static List<(int Start, int End, string Pattern)> FindDynamicEvals(string text)
        {
            var found = new List<(int, int, string)>();
            for (var i = 0; i < text.Length; ++i)
            {
                if (text[i] is '\'' or '"')
                {
                    i = SkipLiteral(text, i) - 1;
                    continue;
                }
                if (!StringSyntax.IsNameChar(text[i]) || !StringSyntax.TryReadName(text, i, out var start, out var k))
                    continue;

                i = k - 1;
                if (!text.AsSpan(start, k - start).SequenceEqual(StringCalculator.Eval) ||
                    k >= text.Length || text[k] != '(' || StringSyntax.FindClose(text, k) is var close && close < 0)
                    continue;

                var arg = text[(k + 1)..close];
                if (!TryReadConstant(arg, out _))
                {
                    var pattern = new StringBuilder();
                    foreach (var part in StringSyntax.SplitTopLevel(Unwrap(arg), '+'))
                    {
                        var t = part.Trim();
                        pattern.Append(TryReadConstant(t, out var literal) ? literal : "*");
                    }
                    found.Add((start, close + 1, pattern.ToString()));
                }
                i = close;
            }
            return found;
        }

        private bool IsEvalName(string name) =>
            _isCheck && name is not null && (_isAnyNameCreated || _evalNames.Exists(r => r.IsMatch(name)));
    }
}
