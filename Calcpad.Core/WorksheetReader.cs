using System;
using System.Collections.Generic;
using System.Text;

namespace Calcpad.Core
{
    /// <summary>Prepares worksheet text that did not come through an editor.</summary>
    public static class WorksheetReader
    {
        /// <summary>Replaces C-style operators and removes leading tabs.</summary>
        public static string Read(string text)
        {
            var outputLines = new List<string>();
            foreach (var line in text.EnumerateLines())
                outputLines.Add(ReplaceCStyleOperators(line.TrimStart('\t')));

            return string.Join(Environment.NewLine, outputLines);
        }

        /// <summary>Replaces <c>==</c>, <c>!=</c>, <c>&amp;&amp;</c>, etc. outside comments.</summary>
        public static string ReplaceCStyleOperators(ReadOnlySpan<char> s)
        {
            if (s.IsEmpty)
                return string.Empty;

            var sb = new StringBuilder(s.Length);
            foreach (var item in s.EnumerateComments())
                if (!item.IsEmpty && item[0] != '"' && item[0] != '\'')
                {
                    foreach (var c in item)
                    {
                        var n = sb.Length - 1;
                        switch (c)
                        {
                            case '=':
                                if (n < 0)
                                    sb.Append(c);
                                else
                                    switch (sb[n])
                                    {
                                        case '=': sb[n] = '≡'; break;
                                        case '!': sb[n] = '≠'; break;
                                        case '>': sb[n] = '≥'; break;
                                        case '<': sb[n] = '≤'; break;
                                        default: sb.Append(c); break;
                                    }
                                break;
                            case '%':
                                ReplaceShortcut('%', '⦼');
                                break;
                            case '&':
                                ReplaceShortcut('&', '∧');
                                break;
                            case '|':
                                ReplaceShortcut('|', '∨');
                                break;
                            case '<':
                                ReplaceShortcut('<', '∠');
                                break;
                            case '*':
                                if (n >= 0 && sb[n] == '<')
                                    sb[n] = '←';
                                else
                                    sb.Append('*');
                                break;
                            default:
                                sb.Append(c);
                                break;
                        }
                    }
                }
                else
                    sb.Append(item);

            return sb.ToString();

            void ReplaceShortcut(char search, char replace)
            {
                var n = sb.Length - 1;
                if (n >= 0 && sb[n] == search)
                    sb[n] = replace;
                else
                    sb.Append(search);
            }
        }
    }
}
