using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Web;

namespace Calcpad.Core
{
    // Where a string's content enters text. HtmlInserts encodes it when the report is complete.
    public partial class ExpressionParser
    {
        private const string HtmlTable = "htmltable$";
        private static readonly JsonSerializerOptions JsOptions = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
        private readonly HtmlInserts _inserts = new();

        // '$' is escaped so a template literal cannot run it
        private static string ToJs(string text) => EscapeDollar(JsonSerializer.Serialize(text, JsOptions));

        private static string EscapeDollar(string json) => json.Replace("$", "\\u0024");

        private static string ToJs(StringTable table)
        {
            var rows = new List<string[]>(table.Rows());
            return EscapeDollar(JsonSerializer.Serialize(rows, JsOptions));
        }

        private string Insert(string value, InsertKind kind) =>
            value.Length == 0 && kind == InsertKind.Text ? value :
            _inserts.Add(new(value, kind, _currentLine, _parser.Line, _isVisible, IsNonCpdMode));

        // raw$ and htmltable$ give markup, which goes in as it is
        private string Markup(string html, bool isRaw)
        {
            _hasStringTable |= html.Contains("<table", StringComparison.Ordinal);
            return isRaw ? HtmlInserts.Strip(html) : Insert(html, InsertKind.Table);
        }

        // The outermost call of a text decides how it goes in
        private string InsertCall(string name, string args)
        {
            if (name == StringCalculator.Raw)
                return Markup(EvalText(RawArgument(args)), true);

            var value = EvalCall(name, args);
            return name == HtmlTable ? Markup(value, false) :
                Insert(value, name == StringCalculator.Js ? InsertKind.Js : InsertKind.Text);
        }

        // raw$ is allowed only as the outermost call where text is inserted
        private static void ThrowIfRaw(string name, string args)
        {
            if (name == StringCalculator.Raw || ContainsCall(args, StringCalculator.Raw, true))
                throw Exceptions.RawNotAllowed();
        }

        // The argument of an outermost raw$
        private string RawArgument(string args)
        {
            ThrowIfRaw(string.Empty, args);
            var list = SplitArguments(args);
            CheckArity(StringCalculator.Raw, list.Count);
            return list[0];
        }

        // A line that is only a text: a table call, join or name
        private bool TryInsertLine(string token, out string html)
        {
            if (TryReadCall(token.Trim(), out var name, out var args) && args is not null &&
                name is StringCalculator.Raw or StringCalculator.Js or HtmlTable)
                html = InsertCall(name, args);
            else if (TryGetWholeString(token, out var whole))
                html = Insert(whole, InsertKind.Text);
            else
            {
                html = null;
                return false;
            }
            return true;
        }

        private static bool ContainsCall(ReadOnlySpan<char> text, string name, bool skipLiterals = false)
        {
            for (var i = 0; i < text.Length; ++i)
            {
                if (skipLiterals && text[i] is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(text, i);
                    if (end < 0)
                        break;

                    i = end - 1;
                }
                else if (text[i..].StartsWith(name, StringComparison.Ordinal) && (i == 0 || !StringSyntax.IsNameChar(text[i - 1])) &&
                    i + name.Length < text.Length && text[i + name.Length] == '(')
                    return true;
            }
            return false;
        }

        // Check pass: the errors a run finds while inserting into text
        private void CheckInsertedText(string text, bool isToken = true)
        {
            if (_macroCalls.Mode == MacroCallMode.Off || text.IndexOf('$') < 0)
                return;

            if (ContainsCall(text, StringCalculator.Eval))
                AppendError(text, Exceptions.EvalInText(text.Trim()), _currentLine);
            else if (HasNestedRaw(text))
                AppendError(text, Exceptions.RawNotAllowed(), _currentLine);
            else
            {
                CheckTableClasses(text, isToken);
                CheckJsValues(text, text, isToken, false);
            }
        }

        // The math in a js$ argument, wherever the call is in the text
        private void CheckJsValues(string line, string text, bool isToken, bool isArgument)
        {
            for (var i = 0; i < text.Length;)
            {
                if (isArgument && text[i] is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(text, i);
                    if (end < 0)
                        return;

                    i = end;
                }
                else if (!StringSyntax.IsNameChar(text[i]))
                    ++i;
                else if (StringSyntax.TryReadName(text, i, out var start, out i))
                {
                    var name = text[start..i];
                    if (!StringCalculator.IsFunction(name) || i >= text.Length || text[i] != '(' ||
                        StringSyntax.FindClose(text, i) is var close && close < 0)
                        continue;

                    var args = SourceArguments(text[(i + 1)..close], isToken);
                    i = close + 1;
                    if (name != StringCalculator.Js)
                        CheckJsValues(line, args, false, true);

                    // CheckTableClasses reports htmltable$
                    if (!StringCalculator.TakesKeywords(name) || name == HtmlTable)
                        continue;

                    try
                    {
                        if (name != StringCalculator.Js)
                        {
                            var list = SplitArguments(name, args);
                            CheckArity(name, list.Count);
                            CheckFormat(name, list);
                            continue;
                        }
                        _checkToken = null;
                        _isDynamicEval = false;
                        CheckCall(name, args);
                    }
                    catch (MathParserException ex)
                    {
                        _parser.ResetStack();
                        AppendError(line, ex, _currentLine);
                    }
                }
            }
        }

        private void CheckTableClasses(string text, bool isToken)
        {
            for (var i = text.IndexOf(HtmlTable + "(", StringComparison.Ordinal); i >= 0;
                i = text.IndexOf(HtmlTable + "(", i + 1, StringComparison.Ordinal))
            {
                var open = i + HtmlTable.Length;
                var close = StringSyntax.FindClose(text, open);
                if (close < 0 || i > 0 && StringSyntax.IsNameChar(text[i - 1]))
                    continue;

                try
                {
                    var args = SplitArguments(HtmlTable, SourceArguments(text[(open + 1)..close], isToken));
                    CheckArity(HtmlTable, args.Count);
                    if (args.Count == 3)
                        ThrowIfNotAClass(args[2]);
                }
                catch (MathParserException ex)
                {
                    AppendError(text, ex, _currentLine);
                }
            }
        }

        private bool HasNestedRaw(string text)
        {
            for (var i = 0; i < text.Length;)
            {
                if (!StringSyntax.IsNameChar(text[i]))
                {
                    ++i;
                    continue;
                }
                if (!StringSyntax.TryReadName(text, i, out var start, out i))
                    continue;

                var name = text[start..i];
                if ((StringCalculator.IsFunction(name) || _declaredStrings.Contains(name)) && i < text.Length && text[i] == '(' &&
                    StringSyntax.FindClose(text, i) is var close && close >= 0)
                {
                    if (ContainsCall(text.AsSpan(i + 1, close - i - 1), StringCalculator.Raw, true))
                        return true;

                    i = close + 1;
                }
            }
            return false;
        }

        // A doubled quote in a text token is one quote in a call argument
        private string SourceArguments(string args, bool isToken) =>
            !isToken ? args
            : _isMarkdownOn ? HttpUtility.HtmlDecode(args)
            : args.Replace("&quot;", "\"").Replace("&apos;", "'");

        /// <summary>Declared names and string function calls in text, replaced by their values. Anything else stays.</summary>
        private string ExpandStringsInText(string text, bool isToken)
        {
            if (text.IndexOf('$') < 0)
                return text;

            if (ContainsCall(text, StringCalculator.Eval))
                throw Exceptions.EvalInText(text.Trim());

            var sb = new StringBuilder(text.Length + 16);
            var changed = false;

            void Append(string value)
            {
                changed = true;
                sb.Append(value);
            }

            for (var i = 0; i < text.Length;)
            {
                if (!StringSyntax.IsNameChar(text[i]))
                {
                    sb.Append(text[i++]);
                    continue;
                }
                if (!StringSyntax.TryReadName(text, i, out var start, out var k))
                {
                    sb.Append(text, i, k - i);
                    i = k;
                    continue;
                }
                sb.Append(text, i, start - i);
                var name = text[start..k];
                var close = k < text.Length && text[k] == '(' ? StringSyntax.FindClose(text, k) : -1;
                var args = close < 0 ? null : SourceArguments(text[(k + 1)..close], isToken);
                i = k;
                if (StringCalculator.IsFunction(name) && args is not null)
                {
                    Append(InsertCall(name, args));
                    i = close + 1;
                }
                else if (_tableNames.Contains(name))
                {
                    if (args is null)
                        throw Exceptions.TableUsedAsString(name);

                    Append(Insert(ReadElement(name, args), InsertKind.Text));
                    i = close + 1;
                }
                else if (_strings.TryGetValue(name, out var value))
                    Append(Insert(value, InsertKind.Text));
                else
                    sb.Append(name);
            }
            return changed ? sb.ToString() : text;
        }

        [GeneratedRegex("<p>((?:(?!</p>).)*)</p>", RegexOptions.Singleline)]
        private static partial Regex Paragraph();

        // A paragraph cannot hold a table
        private string TablesInDivs(string html) =>
            _inserts.Count == 0 ? html :
            Paragraph().Replace(html, m => _inserts.HasTable(m.Value) ? $"<div>{m.Groups[1].Value}</div>" : m.Value);

        // Writes the string values into the finished report
        private void ResolveInserts()
        {
            if (_inserts.Count == 0)
                return;

            var html = _inserts.Resolve(_sb.ToString(), ExpandStringImage, TagNameError);
            _sb.Clear().Append(html);
        }

        // Path tokens work from a string, environment variables do not
        private string ExpandStringImage(InsertedValue inserted, string src) =>
            inserted.ExpandsImages && (PathRoots.HasToken(src) || PathRoots.IsUserToken(src)) ?
                ImageReferences.ExpandFromString(src, _pathRoots, SourceDirectory,
                    error => RecordError(inserted.Line, error, Debug, "CPD-1106", CalcpadErrorKind.Syntax, inserted.SourceLine)) :
                null;

        private string TagNameError(InsertedValue inserted)
        {
            var error = Exceptions.StringTagName();
            var isVisible = _isVisible;
            _isVisible = inserted.IsVisible;
            RecordError(inserted.Line, error.Message, Debug, error.Code, error.Kind, inserted.SourceLine);
            _isVisible = isVisible;
            return $"<span class=\"err\"{Id(inserted.Line)}>{FormatError("&lt;", error.Message, inserted.Line)}</span>";
        }

        private string ExpandText(string text, bool isToken = true)
        {
            if (!StringsActive || !_calculate || _isCheck || text.IndexOf('$') < 0)
                return text;

            try
            {
                return ExpandStringsInText(text, isToken);
            }
            catch (MathParserException ex)
            {
                _parser.ResetStack();
                RecordError(_currentLine, ex.Message, Debug, ex.Code, ex.Kind);
                return $"<span class=\"err\"{Id(_currentLine)}>{FormatError(HttpUtility.HtmlEncode(text.Trim()), ex.Message, _currentLine)}</span>";
            }
        }
    }
}
