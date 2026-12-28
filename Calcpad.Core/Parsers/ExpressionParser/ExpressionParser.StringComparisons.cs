using System;
using System.Collections.Generic;
using System.Text;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private static int SkipLiteral(string t, int i)
        {
            var end = StringSyntax.LiteralEnd(t, i);
            return end < 0 ? t.Length : end;
        }

        // Splits at the operators that bind looser than a comparison
        private string Rewrite(string t)
        {
            var sb = new StringBuilder(t.Length + 16);
            var depth = 0;
            var start = 0;
            for (var i = 0; i < t.Length; ++i)
            {
                var c = t[i];
                if (c is '\'' or '"')
                    i = SkipLiteral(t, i) - 1;
                else if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (depth == 0 && (c is ';' or '|' or '&' or '@' or ':' or '∧' or '∨' or '⊕' or '←' ||
                    c == '=' && (i == 0 || t[i - 1] is not ('=' or '!' or '<' or '>')) && (i + 1 >= t.Length || t[i + 1] != '=')))
                {
                    sb.Append(RewriteComparisons(t[start..i])).Append(c);
                    start = i + 1;
                }
            }
            sb.Append(RewriteComparisons(t[start..]));
            return sb.ToString();
        }

        private static List<(int Start, int Length, bool IsEquality)> FindComparisons(string t)
        {
            var found = new List<(int, int, bool)>();
            var depth = 0;
            for (var i = 0; i < t.Length; ++i)
            {
                var c = t[i];
                var next = i + 1 < t.Length ? t[i + 1] : ' ';
                if (c is '\'' or '"')
                    i = SkipLiteral(t, i) - 1;
                else if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (depth != 0)
                    continue;
                else if (c is '≡' or '≠')
                    found.Add((i, 1, true));
                else if (c is '=' or '!' && next == '=')
                    found.Add((i++, 2, true));
                else if (c is '<' or '>' or '≤' or '≥')
                {
                    var length = next == '=' ? 2 : 1;
                    found.Add((i, length, false));
                    i += length - 1;
                }
            }
            return found;
        }

        // Left to right, as the math parser does
        private string RewriteComparisons(string t)
        {
            var operators = FindComparisons(t);
            if (operators.Count == 0)
                return RewriteOperands(t);

            var left = t[..operators[0].Start];
            var isRewritten = false;
            for (var i = 0; i < operators.Count; ++i)
            {
                var (start, length, isEquality) = operators[i];
                var from = start + length;
                var right = t[from..(i + 1 < operators.Count ? operators[i + 1].Start : t.Length)];
                var isLeftText = !isRewritten && IsText(left);
                var isRightText = IsText(right);
                if (!isLeftText && !isRightText)
                    left = (isRewritten ? left : RewriteOperands(left)) + t.Substring(start, length) + RewriteOperands(right);
                else
                {
                    // Errors inside the other side come first
                    if (!isLeftText && !isRewritten)
                        RewriteOperands(left);
                    if (!isRightText)
                        RewriteOperands(right);

                    ThrowIfBareTable(left);
                    ThrowIfBareTable(right);
                    if (!isEquality || !isLeftText || !isRightText)
                        throw Exceptions.InvalidTypeComparison();

                    if (_isCheck)
                    {
                        CheckText(left);
                        CheckText(right);
                        left = "1";
                    }
                    else
                    {
                        var equal = string.Equals(EvalText(left), EvalText(right), StringComparison.Ordinal);
                        left = equal == (t[start] is '≡' or '=') ? "1" : "0";
                    }
                }
                isRewritten = true;
            }
            return left;
        }

        private void ThrowIfBareTable(string side)
        {
            var name = Unwrap(side);
            if (_tableNames.Contains(name) && !IsMixedKind(name))
                throw Exceptions.TableUsedAsString(name, true);
        }

        private bool IsMixedKind(string name) => _isCheck && _mixedKinds.Contains(name);

        // Trimmed, without parentheses around the whole
        private static string Unwrap(string t)
        {
            t = t.Trim();
            while (t.Length > 1 && t[0] == '(' && StringSyntax.FindClose(t, 0) == t.Length - 1)
                t = t[1..^1].Trim();

            return t;
        }

        /// <summary>A literal, string, cell or text function, or a join with one.</summary>
        private bool IsText(string expression)
        {
            foreach (var part in StringSyntax.SplitTopLevel(Unwrap(expression), '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    continue;

                // An open literal counts, so that it is reported as one
                if (t[0] is '\'' or '"' && StringSyntax.LiteralEnd(t, 0) < 0 ||
                    (t[0] == '(' ? StringSyntax.FindClose(t, 0) == t.Length - 1 && IsText(t) :
                        StringSyntax.IsTextOperand(t, IsDeclaredString, _tableNames.Contains)))
                    return true;
            }
            return false;
        }

        // name$ or name$(args) and nothing else
        private static bool TryReadCall(string t, out string name, out string args)
        {
            name = args = null;
            if (t.Length == 0 || !StringSyntax.TryReadName(t, 0, out var start, out var k) || start != 0)
                return false;

            name = t[..k];
            if (k == t.Length)
                return true;

            if (t[k] != '(' || StringSyntax.FindClose(t, k) != t.Length - 1)
                return false;

            args = t[(k + 1)..^1];
            return true;
        }

        private static List<string> SplitArguments(string args) =>
            args.AsSpan().IsWhiteSpace() ? [] : StringSyntax.SplitTopLevel(args, ';');

        // The arguments of a built-in string function, in position
        private static List<string> SplitArguments(string name, string args) =>
            StringCalculator.BindArguments(name, SplitArguments(args));

        private string RewriteOperands(string t)
        {
            var sb = new StringBuilder(t.Length);
            for (var i = 0; i < t.Length;)
            {
                var c = t[i];
                if (c is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(t, i);
                    if (end < 0)
                        throw Exceptions.UnterminatedStringLiteral();

                    throw Exceptions.TextInMath(t[i..end]);
                }
                if (c is '(' or '[' or '{' &&
                    StringSyntax.FindClose(t, i, c, c == '(' ? ')' : c == '[' ? ']' : '}') is var close && close > i)
                {
                    sb.Append(c).Append(Rewrite(t[(i + 1)..close])).Append(t[close]);
                    i = close + 1;
                    continue;
                }
                if (!StringSyntax.IsNameChar(c))
                {
                    sb.Append(c);
                    ++i;
                    continue;
                }
                if (!StringSyntax.TryReadName(t, i, out var start, out var k))
                {
                    sb.Append(t, i, k - i);
                    i = k;
                    continue;
                }
                sb.Append(t, i, start - i);
                var name = t[start..k];
                var end2 = k < t.Length && t[k] == '(' ? StringSyntax.FindClose(t, k) : -1;
                var args = end2 < 0 ? null : t[(k + 1)..end2];
                i = end2 < 0 ? k : end2 + 1;
                if (name == StringCalculator.Eval && args is not null)
                {
                    var isJoined = i < t.Length && StringSyntax.IsNameChar(t[i]);
                    var pasted = EvalPaste(args);
                    if (pasted is not null && (JoinsNumber(sb.ToString(), pasted[0]) ||
                        i < t.Length && JoinsNumber(sb + pasted, t[i])))
                        throw Exceptions.EvalJoinsNumber(pasted);

                    sb.Append(pasted ?? "1");
                    // Nothing can be checked next to an unknown text
                    _isUncheckable |= isJoined && _isDynamicEval;
                }
                else if (StringCalculator.IsFunction(name))
                    sb.Append(NumericCall(name, args));
                else if (!_declaredStrings.Contains(name))
                    throw Exceptions.UndefinedMacro(name);
                else if (IsMixedKind(name))
                    sb.Append('1');
                else
                    throw TextOperandError(name, args, t[start..i]);
            }
            return sb.ToString();
        }

        // A '.' is part of a number only after one; after a name or a bracket it indexes an element
        private static bool JoinsNumber(string left, char right)
        {
            if (left.Length == 0 || !char.IsAsciiDigit(right) && right != '.')
                return false;

            var last = left[^1];
            if (last == '.')
                return IsNumberTail(left.AsSpan(0, left.Length - 1));

            return char.IsAsciiDigit(last) && (right != '.' || IsNumberTail(left));
        }

        private static bool IsNumberTail(ReadOnlySpan<char> s)
        {
            if (s.Length > 0 && s[^1] is ')' or ']')
                return false;

            var i = s.Length;
            while (i > 0 && (StringSyntax.IsNameChar(s[i - 1]) || s[i - 1] == '.'))
                --i;

            return i == s.Length || char.IsAsciiDigit(s[i]) || s[i] == '.';
        }

        private MathParserException TextOperandError(string name, string args, string operand)
        {
            if (!_isCheck && !_strings.ContainsKey(name) && !_tables.ContainsKey(name))
                return Exceptions.UndefinedMacro(name);

            if (_tableNames.Contains(name))
                return args is null ? Exceptions.TableUsedAsString(name, true) : Exceptions.TextInMath(operand);

            return args is not null && SplitArguments(args).Count == 2
                ? Exceptions.NotATable(name, true)
                : Exceptions.TextInMath(args is null ? name : operand);
        }

        // A built-in call in math: only one that returns a number is allowed
        private string NumericCall(string name, string args)
        {
            if (args is null)
                throw Exceptions.UndefinedMacro(name);

            if (name == StringCalculator.Raw)
                throw Exceptions.RawNotAllowed();

            if (StringCalculator.ReturnsNumeric(name))
            {
                if (!_isCheck)
                    return EvalCall(name, args);

                CheckCall(name, args);
                return "1";
            }
            CheckArity(name, SplitArguments(name, args).Count);
            if (StringCalculator.ReturnsTable(name))
                throw Exceptions.TableUsedAsString($"{name}({args})");

            throw Exceptions.TextInMath($"{name}({args})");
        }
    }
}
