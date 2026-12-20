using System;
using System.Collections.Generic;
using System.Text;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        // operand ('+' operand)*
        private bool TryReadChain(string t, int start, out List<Operand> chain)
        {
            chain = [];
            var pos = start;
            while (pos < t.Length && TryReadOperand(t, pos, out var operand))
            {
                chain.Add(operand);
                var p = SkipSpaces(t, operand.End);
                if (p >= t.Length || t[p] != '+')
                    break;

                pos = SkipSpaces(t, p + 1);
            }
            return chain.Count > 0;
        }

        private static bool ReadComparison(string t, int pos, out int length, out bool isEqual)
        {
            length = 0;
            isEqual = true;
            if (pos >= t.Length)
                return false;

            var c = t[pos];
            if (c == '≡' || c == '≠')
            {
                length = 1;
                isEqual = c == '≡';
            }
            else if ((c == '=' || c == '!') && pos + 1 < t.Length && t[pos + 1] == '=')
            {
                length = 2;
                isEqual = c == '=';
            }
            return length > 0;
        }

        private static bool HasString(List<Operand> chain) => chain.Exists(o => o.IsString);

        private static string Join(List<Operand> chain)
        {
            if (chain.Count == 1)
                return chain[0].Value;

            var sb = new StringBuilder();
            foreach (var o in chain)
                sb.Append(o.Value);

            return sb.ToString();
        }

        private static void AppendSplice(StringBuilder sb, string t, List<Operand> chain)
        {
            var at = chain[0].Start;
            foreach (var o in chain)
            {
                sb.Append(t, at, o.Start - at);
                if (t[o.Start] == '\'' || t[o.Start] == '"')
                    sb.Append(t, o.Start, o.End - o.Start);
                else
                    sb.Append(o.Value);

                at = o.End;
            }
        }

        // The chain, or the comparison it starts, appended to sb; returns where the text continues
        private int AppendChain(StringBuilder sb, string text, List<Operand> chain)
        {
            var end = chain[^1].End;
            var p = SkipSpaces(text, end);
            if (ReadComparison(text, p, out var opLength, out var isEqual))
            {
                var q = SkipSpaces(text, p + opLength);
                if (q < text.Length && TryReadChain(text, q, out var other))
                {
                    if (HasString(chain) || HasString(other))
                    {
                        var equal = string.Equals(Join(chain), Join(other), StringComparison.Ordinal);
                        sb.Append(equal == isEqual ? '1' : '0');
                    }
                    else
                    {
                        AppendSplice(sb, text, chain);
                        sb.Append(text, end, other[0].Start - end);
                        AppendSplice(sb, text, other);
                    }
                    return other[^1].End;
                }
            }
            if (HasString(chain) && TryCompareWithLeft(sb, Join(chain), out var left))
            {
                sb.Length = left.Length;
                sb.Append(left.Result);
                return end;
            }
            AppendSplice(sb, text, chain);
            return end;
        }

        // 5 ≡ s$: the numeric text already written to sb before the operator is the left side
        private bool TryCompareWithLeft(StringBuilder sb, string right, out (int Length, char Result) left)
        {
            left = default;
            var s = sb.ToString();
            var p = s.Length;
            while (p > 0 && s[p - 1] == ' ')
                --p;

            int opLength;
            bool isEqual;
            if (p >= 1 && (s[p - 1] == '≡' || s[p - 1] == '≠'))
            {
                opLength = 1;
                isEqual = s[p - 1] == '≡';
            }
            else if (p >= 2 && s[p - 1] == '=' && (s[p - 2] == '=' || s[p - 2] == '!'))
            {
                opLength = 2;
                isEqual = s[p - 2] == '=';
            }
            else
                return false;

            var opStart = p - opLength;
            var depth = 0;
            var start = opStart;
            while (start > 0)
            {
                var c = s[start - 1];
                if (c is ')' or ']' or '}')
                    ++depth;
                else if (c is '(' or '[' or '{')
                {
                    if (depth == 0)
                        break;

                    --depth;
                }
                else if (depth == 0 && (c is ';' or '|' or '&' or '@' or ':' || c == '=' && start > 1 && s[start - 2] is not ('=' or '!' or '<' or '>')))
                    break;

                --start;
            }
            var lhs = s[start..opStart].Trim();
            if (lhs.Length == 0)
                return false;

            EvalNumeric(lhs);
            var equal = string.Equals(_parser.ResultAsVal, right, StringComparison.Ordinal);
            left = (start, equal == isEqual ? '1' : '0');
            return true;
        }
    }
}
