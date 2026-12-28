using System;
using System.Collections.Generic;
using System.Text;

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
            internal bool IsTextCondition;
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

        private List<Token> GetTokens(ReadOnlySpan<char> s, bool isCondition = false, bool canBeText = false)
        {
            var tokens = new List<Token>();
            var length = canBeText ? TextConditionLength(s) : -1;
            if (length >= 0)
            {
                tokens.Add(new Token(s[..length].ToString(), TokenTypes.Expression) { Start = 0, IsTextCondition = true });
                if (length < s.Length)
                    tokens.AddRange(GetTokens(s[length..]));

                return tokens;
            }
            var ts = new TextSpan(s);
            var currentSeparator = ' ';
            var strings = StringsActive && (isCondition || HasStringMarker(s));
            var literals = strings ? StringSyntax.FindLiterals(s, isCondition: isCondition) : null;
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
                tokenValue = CollapseQuotes(tokenValue, tokenType == TokenTypes.Heading);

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

        // In a string call only the delimiter's doubled quote is collapsed
        private string CollapseQuotes(string text, bool isHeading)
        {
            var (own, ownEntity) = isHeading ? ("\"\"", "&quot;") : ("''", "&apos;");
            var (other, otherEntity) = isHeading ? ("''", "&apos;") : ("\"\"", "&quot;");
            text = text.Replace(own, ownEntity);
            if (!StringsActive || text.IndexOf('$') < 0)
                return text.Replace(other, otherEntity);

            var sb = new StringBuilder(text.Length);
            var done = 0;
            for (var i = 0; i < text.Length;)
            {
                if (!StringSyntax.IsNameChar(text[i]))
                    ++i;
                else if (StringSyntax.TryReadName(text, i, out var start, out i) &&
                    i < text.Length && text[i] == '(' && StringCalculator.IsFunction(text[start..i]) &&
                    StringSyntax.FindClose(text, i) is var close && close >= 0)
                {
                    sb.Append(text[done..i].Replace(other, otherEntity)).Append(text, i, close - i);
                    done = i = close;
                }
            }
            return sb.Append(text[done..].Replace(other, otherEntity)).ToString();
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
