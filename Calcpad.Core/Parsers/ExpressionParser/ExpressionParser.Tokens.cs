using System;
using System.Collections.Generic;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private sealed class Token
        {
            internal string Value { get; set; }
            internal TokenTypes Type;
            internal int CacheID = -1;
            internal int Start = -1;
            internal Token(string value, TokenTypes type)
            {
                Value = value;
                Type = type;
            }
            public override string ToString() => Value;
        }

        private enum TokenTypes
        {
            Expression,
            Heading,
            Text,
            Html,
            Error
        }

        private List<Token> GetTokens(ReadOnlySpan<char> s, bool isCondition = false)
        {
            var tokens = new List<Token>();
            var ts = new TextSpan(s);
            var currentSeparator = ' ';
            var strings = StringsActive && (isCondition || HasStringMarker(s));
            var literals = strings ? StringSyntax.FindLiterals(s) : null;
            var literal = 0;
            for (int i = 0, len = s.Length; i < len; ++i)
            {
                var c = s[i];
                if (literals is not null && literal < literals.Count && literals[literal].Start == i)
                {
                    var end = literals[literal++].End;
                    ts.ExpandBy(end - i);
                    i = end - 1;
                    continue;
                }
                if (c == '\'' || c == '\"')
                {
                    if (currentSeparator == ' ' || currentSeparator == c)
                    {
                        if (currentSeparator == c)
                        {
                            var i1 = i + 1;
                            if (i1 < len && s[i1] == currentSeparator)
                            {
                                ts.Expand();
                                ts.Expand();
                                i = i1;
                                continue;
                            }
                        }
                        if (!ts.IsEmpty)
                            AddToken(tokens, ts.Cut(), currentSeparator, ts.Start);

                        ts.Reset(i + 1);
                        currentSeparator = currentSeparator == c ? ' ' : c;
                    }
                    else if (currentSeparator != ' ')
                        ts.Expand();
                }
                else
                    ts.Expand();
            }
            if (!ts.IsEmpty)
                AddToken(tokens, ts.Cut(), currentSeparator, ts.Start);

            return tokens;
        }

        private void AddToken(List<Token> tokens, ReadOnlySpan<char> value, char separator, int start)
        {
            var tokenType = GetTokenType(separator);
            var tokenValue = value.ToString();
            if (tokenType != TokenTypes.Expression)
                tokenValue = tokenValue.Replace("\"\"", "&quot;").Replace("''", "&apos;");

            if (tokenType == TokenTypes.Expression)
            {
                if (value.IsWhiteSpace())
                    return;
            }
            else if (_isVal < 1)
            {
                if (tokens.Count == 0)
                    tokenValue += " ";
                else
                    tokenValue = string.Concat(" ", tokenValue," ");
            }

            var token = new Token(tokenValue, tokenType) { Start = start };
            if (token.Type == TokenTypes.Text)
            {
                tokenValue = tokenValue.TrimStart();
                if (tokenValue.Length > 0 && tokenValue[0] == '<')
                    token.Type = TokenTypes.Html;
            }
            tokens.Add(token);
        }

        private string SourceDirectory => string.IsNullOrEmpty(SourceFilePath)
            ? null : System.IO.Path.GetDirectoryName(SourceFilePath);

        /// <summary>Resolves path-root tokens in any &lt;img src&gt; the markup carries.</summary>
        private string ExpandImages(string html, int line) =>
            html.Contains("<img", StringComparison.OrdinalIgnoreCase)
                ? ImageReferences.ExpandSources(html, _pathRoots, SourceDirectory,
                    error => AppendError(html, error, line, "CPD-1106", CalcpadErrorKind.Syntax))
                : html;

        private void ExpandImageSources(List<Token> tokens)
        {
            foreach (var token in tokens)
            {
                if (token.Type != TokenTypes.Expression)
                    token.Value = ExpandImages(token.Value, _currentLine);
            }
        }

        private static TokenTypes GetTokenType(char separator)
        {
            return separator switch
            {
                ' ' => TokenTypes.Expression,
                '\"' => TokenTypes.Heading,
                '\'' => TokenTypes.Text,
                _ => TokenTypes.Error,
            };
        }
    }
}
