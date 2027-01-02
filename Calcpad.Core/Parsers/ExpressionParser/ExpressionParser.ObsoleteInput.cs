using System;
using System.Globalization;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private static bool IsInputKeyword(ReadOnlySpan<char> s) =>
            s.StartsWith("#input", StringComparison.OrdinalIgnoreCase) && (s.Length == 6 || !IsKeywordLetter(s[6]));

        /// <summary>Turns '?{4}' into 4 and blanks '#{1; 2}' outside comments. Columns don't change.</summary>
        private ReadOnlySpan<char> IgnoreObsoleteInput(ReadOnlySpan<char> s)
        {
            if (!s.Contains('?') && s.IndexOf("#{") < 0)
                return s;

            var result = s.ToArray();
            var offset = 0;
            foreach (var segment in s.EnumerateComments())
            {
                if (UiSyntax.IsCode(segment))
                    IgnoreObsoleteInput(segment, result.AsSpan(offset, segment.Length), offset);

                offset += segment.Length;
            }
            return result;
        }

        private void IgnoreObsoleteInput(ReadOnlySpan<char> code, Span<char> result, int offset)
        {
            for (var i = 0; i < code.Length; ++i)
            {
                if (code[i] != '?' && !code[i..].StartsWith("#{"))
                    continue;

                var open = i + 1;
                while (open < code.Length && code[open] == ' ')
                    ++open;

                if (open == code.Length || code[open] != '{')
                    continue;

                var length = code[open..].IndexOf('}');
                var close = length < 0 ? code.Length : open + length;
                var end = Math.Min(close + 1, code.Length);
                string message, warningCode;
                if (code[i] == '?')
                {
                    var value = code[(open + 1)..close].Trim();
                    // Without a number, the expression reports the error
                    if (length < 0 || !double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                        continue;

                    result[i..(open + 1)].Fill(' ');
                    result[close] = ' ';
                    // (-5)^2, not -5^2
                    if (value[0] == '-' && code[end..].TrimStart() is ['^' or '!', ..])
                        (result[open], result[close]) = ('(', ')');

                    message = string.Format(Messages.Obsolete_input_field_0, value.ToString());
                    warningCode = "CPD-3419";
                }
                else
                {
                    result[i..end].Fill(' ');
                    message = Messages.Obsolete_input_values;
                    warningCode = "CPD-1103";
                }
                var (from, to) = KeywordColumns(offset + i, offset + end);
                RecordWarning(message, warningCode, from, to);
                i = end - 1;
            }
        }
    }
}
