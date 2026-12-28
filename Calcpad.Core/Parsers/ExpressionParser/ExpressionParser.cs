using Markdig;
using Markdig.Renderers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using System.Web;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private const int MaxHtmlLines = 200000;
        private const int MaxErrors = 40;
        private const int MaxErrorOccurrences = 1000;
        private int _errorCount;
        private int _errorOccurrences;
        private readonly HashSet<(int Line, string Code, string Message)> _errorKeys = [];
        private int _isVal;
        private int _currentLine;
        // Column of the parsed text in the current line, or -1 when unknown
        private int _lineOffset = -1;
        // Column where the keyword line's trimmed text starts, or -1
        private int _keywordOffset = -1;
        // Where each physical line of a continued statement starts in the joined text
        private readonly List<(int Start, int Length, int Line, int Column, int OutputLine)> _segments = [];
        private bool _isJoined;
        private int _htmlLines;
        private int _decimals;
        private bool _calculate;
        private bool _isVisible;
        private readonly Stack<bool> _visibilityStack = new();
        // Nesting depth of a #post block skipped by calculatePost: false
        private int _postSkipDepth;
        private readonly Stack<int> _outputModeStack = new();
        private readonly Stack<MathParser.VariableSubstitutionOptions> _substitutionStack = new();
        private readonly Stack<SettingsDto> _settingsStack = new();
        private bool _isMarkdownOn;
        private MathParser _parser;
        private readonly StringBuilder _sb = new(10000);
        private Queue<int> _errors;
        private int _errIndex;
        private Dictionary<int, int> _firstErrIndexByLine;
        private List<CalcpadError> _errorList;
        private LineInfo[] _lineCache;
        private static bool[] IsLineExtension = new bool[128];

        public Settings Settings { get; set; } = new();
        public string SourceFilePath { get; set; }
        private PathRoots _pathRoots = new();
        private bool _hasInheritedPathRoots;

        public PathRoots PathRoots
        {
            get => _pathRoots;
            set
            {
                _hasInheritedPathRoots = value is not null;
                _pathRoots = value ?? new PathRoots();
            }
        }
        public string HtmlResult { get; private set; }
        public IReadOnlyList<CalcpadError> Errors => _errorList;
        public bool Debug { get; set; }
        public bool ForPrint { get; set; }
        public bool ShowErrorLines { get; set; } = true;
        public readonly List<string> OpenXmlExpressions = new(100);

        static ExpressionParser()
        {
            foreach (var c in ";|&@:({[") IsLineExtension[c] = true;
            InitKeyWordStrings();
        }

        public void Cancel() => _parser?.Cancel();

        private bool IsSuppressed => _modeSuppressed || _postSkipDepth > 0;

        private string HtmlId => LineAttributes(_currentLine, _parser.Line);

        private string LineAttributes(int currentLine, int sourceLine)
        {
            if (!Debug) return string.Empty;
            var isFirstPass = _loops.Count == 0 || _loops.Peek().IsFirstPass;
            var idAttribute = isFirstPass ? $" id=\"line-{currentLine + 1}\"" : string.Empty;
            return $"{idAttribute} data-source-line=\"{sourceLine}\" class=\"line\"";
        }

        public void Parse(string sourceCode, bool calculate = true, bool getXml = true) =>
            Parse(sourceCode.AsSpan(), calculate, getXml);

        private void Parse(ReadOnlySpan<char> code, bool calculate, bool getXml)
        {
            var lines = new List<int> { 0 };
            var len = code.Length;
            for (int i = 0; i < len; ++i)
                if (code[i] == '\n')
                    lines.Add(i + 1);

            if (lines[^1] < len)
                lines.Add(len);

            Initialize(calculate, lines.Count);
            InitializePauseSteps(code, lines);
            var lineCount = lines.Count - 1;
            var s = string.Empty;
            var textSpan = s.AsSpan();
            try
            {
                while (++_currentLine < lineCount)
                {
                    if (_isCheck)
                        TakeReadNames(_currentLine - 1, _parser.Line);
                    try
                    {
                        // #UI metadata is scoped to the line that declared it. Clearing here
                        // covers the paths that skip ParseLine, e.g. an unsatisfied condition.
                        ResetUiState();
                        _lineOffset = _keywordOffset = -1;
                        _isJoined = false;
                        ref var currentLineCache = ref _lineCache[_currentLine];
                        var keyword = currentLineCache.Keyword;
                        if (keyword == Keyword.SkipLine)
                            continue;
                        if (keyword == Keyword.Continue && !IsSuppressed)
                        {
                            ParseKeywordContinue();
                            continue;
                        }
                        if (!IsSuppressed && currentLineCache.IsCached && keyword == Keyword.None)
                        {
                            if (IsEnabled())
                            {
                                _parser.Line = currentLineCache.SourceLine != 0
                                    ? currentLineCache.SourceLine
                                    : _currentLine + 1;
                                _parser.StatementLine = 0;
                                if (Trace is not null)
                                    TraceLine();
                                _condition.SetCondition(-1);
                                _parser.IsCalculation = _isVal != -1;
                                ParseLine(currentLineCache.Tokens, Keyword.None);
                            }
                            continue;
                        }
                        var i1 = lines[_currentLine];
                        var i2 = lines[_currentLine + 1];
                        var lineSpan = code[i1..i2];
                        var eolIndex = lineSpan.IndexOf('\v');
                        if (eolIndex > -1)
                        {
                            _parser.Line = int.Parse(lineSpan[(eolIndex + 1)..]);
                            lineSpan = lineSpan[..eolIndex];
                        }
                        else
                            _parser.Line = _currentLine + 1;

                        if (MacroParser.TryParseErrorLine(lineSpan, out var macroCode, out var macroLine, out var macroMessage))
                        {
                            textSpan = [];
                            if (!_isCheck)
                                AppendMacroError(macroLine, macroMessage, macroCode);
                            continue;
                        }

                        var rawLine = lineSpan.TrimEnd();
                        lineSpan = lineSpan.Trim();
                        var lineOffset = rawLine.Length - lineSpan.Length;
                        if (!IsNonCpdMode && HasLineExtension(textSpan.TrimEnd()))
                        {
                            var c = textSpan[^1];
                            var start = c == '_' ? textSpan.Length - 2 : textSpan.Length + 1;
                            if (c == '_')
                                s = textSpan[0..^2].ToString() + lineSpan.ToString();
                            else
                                s = $"{textSpan} {lineSpan}";

                            textSpan = s.AsSpan();
                            if (_segments.Count > 0)
                                _segments[^1] = _segments[^1] with { Length = Math.Min(_segments[^1].Length, start - _segments[^1].Start) };
                            _segments.Add((start, lineSpan.Length, _parser.Line, lineOffset, _currentLine + 1));
                            // The run maps joined columns back to each line; the check pass gets joined lines
                            _isJoined = !_isCheck;
                            lineOffset = _isJoined ? 0 : -1;
                        }
                        else
                        {
                            textSpan = lineSpan;
                            _parser.StatementLine = _parser.Line;
                            _segments.Clear();
                            _segments.Add((0, lineSpan.Length, _parser.Line, lineOffset, _currentLine + 1));
                        }

                        if (!IsNonCpdMode && HasLineExtension(textSpan.TrimEnd()))
                        {
                            if (_currentLine + 1 < lineCount)
                            {
                                _lineCache[_currentLine] = new(null, Keyword.SkipLine);
                                continue;
                            }
                            // Nothing follows the last line, so it is parsed as is
                            textSpan = textSpan.TrimEnd();
                            if (textSpan.EndsWith(" _"))
                                textSpan = textSpan[..^2].TrimEnd();
                        }

                        if (_parser.IsCanceled)
                            break;

                        if (textSpan.IsEmpty)
                        {
                            if (IsSuppressed)
                                continue;

                            if (IsNonCpdMode)
                            {
                                if (IsEnabled() && !_isCheck)
                                    ParseNonCpdModeLine(ReadOnlySpan<char>.Empty);

                                continue;
                            }
                            if (_isVisible && _isVal != 1 && _htmlLines < MaxHtmlLines && IsEnabled())
                                _sb.AppendLine($"<p{HtmlId}>&nbsp;</p>");

                            continue;
                        }
                        var lineCache = _currentLine;
                        _parser.IsConst = false;
                        if (Trace is not null)
                            TraceExpression(null);
                        _keywordOffset = lineOffset;
                        var result = ParseKeyword(textSpan, ref keyword);
                        if (keyword != currentLineCache.Keyword)
                            _lineCache[lineCache] = new(currentLineCache.Tokens, keyword, _parser.Line);

                        if (Trace is not null)
                        {
                            _parser.SyncTrace();
                            if (IsEnabled())
                                TraceLine();
                        }

                        if (result == KeywordResult.Continue)
                            continue;
                        else if (result == KeywordResult.Break)
                            break;

                        if (IsNonCpdMode)
                        {
                            if (IsEnabled() && !_isCheck)
                                ParseNonCpdModeLine(rawLine);
                            else if (_isCheck)
                                CheckInsertedText(rawLine.ToString(), false);

                            continue;
                        }
                        _parser.IsCalculation = _isVal != -1;
                        if (keyword == Keyword.None && StringsActive && ParseStringAssignment(textSpan, lineOffset))
                        {
                            _lineCache[_currentLine] = new(null, keyword, _parser.Line);
                            continue;
                        }
                        if ((textSpan[0] != '$' || !ParsePlot(textSpan, lineOffset)) &&
                            ParseCondition(textSpan, keyword))
                        {
                            List<Token> tokens;
                            if (_lineCache[_currentLine].IsCached)
                                tokens = _lineCache[_currentLine].Tokens;
                            else
                            {
                                var skipChars = keyword == Keyword.Ui ? _uiSkipChars :
                                    keyword == Keyword.Const ? KeywordLength(Keyword.Const) : _condition.KeywordLength;
                                if (lineOffset >= 0)
                                    _lineOffset = lineOffset + skipChars;
                                tokens = GetTokens(textSpan[skipChars..], _condition.KeywordLength > 0,
                                    keyword is Keyword.If or Keyword.Else_If);
                                if (!_isCheck)
                                {
                                    if (_isMarkdownOn)
                                        ParseMarkdown(tokens);

                                    ExpandImageSources(tokens);
                                }
                                _lineCache[_currentLine] = new(tokens, keyword, _parser.Line);
                            }
                            _parser.HasInputFields = false;
                            ParseLine(tokens, keyword);
                            // Lines with input fields are not cached, so new values are re-read
                            if (_parser.HasInputFields)
                                _lineCache[_currentLine] = new(null, keyword);
                        }
                    }
                    catch (Exception ex) when (_isCheck)
                    {
                        _parser.ResetStack();
                        if (ex is MathParserException mpe)
                            AppendError(textSpan.ToString(), mpe, _currentLine);
                        else
                            RecordError(_currentLine, string.Format(Messages.Unexpected_error_0_Please_check_the_expression_consistency, ex.Message), true, "CPD-5900", CalcpadErrorKind.Values);
                    }
                }
                FlushMarkdown();
                if (_isCheck)
                {
                    TakeReadNames(_currentLine - 1, _parser.Line);
                    ReportUndefinedNames();
                }
                if (_currentLine == lineCount)
                {
                    if (_condition.OpenIf is { } opening)
                        ReportUnclosed(Messages.if_block_not_closed_Missing_end_if, opening);
                    if (_loops.Count != 0)
                        ReportUnclosed(Messages.Iteration_block_not_closed_Missing_loop, (_loops.Peek().StartLine, _loops.Peek().SourceLine));
                    else if (_checkLoops.Count != 0)
                        ReportUnclosed(Messages.Iteration_block_not_closed_Missing_loop, (_checkLoops.Peek().Line, _checkLoops.Peek().SourceLine));
                }
            }
            catch (MathParserException ex)
            {
                AppendError(textSpan.ToString(), ex, _currentLine);
            }
            catch (Exception ex)
            {
                var msg = string.Format(Messages.Unexpected_error_0_Please_check_the_expression_consistency, ex.Message);
                if (_isVisible)
                    _sb.Append(ErrHtml(HtmlMessage(msg), _currentLine));
                RecordError(_currentLine, msg, Debug, "CPD-5900", CalcpadErrorKind.Values);
            }
            finally
            {
                FlushMarkdown();
                FinalizeOutput(lineCount);
            }

            void ReportUnclosed(string message, (int Line, int SourceLine) opening)
            {
                _sb.Append(ErrHtml(HtmlMessage(message), opening.Line));
                RecordError(opening.Line, message, Debug, "CPD-3105", CalcpadErrorKind.Structure, opening.SourceLine);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            bool HasLineExtension(ReadOnlySpan<char> s) => s.EndsWith(" _") || s.Length > 0 && CheckIsLineExtension(s[^1]) && !Validator.IsComment(s);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            bool CheckIsLineExtension(char c) => c < 128 && IsLineExtension[c];

            bool ParsePlot(ReadOnlySpan<char> s, int lineOffset)
            {
                if (s.StartsWith("$plot", StringComparison.OrdinalIgnoreCase) ||
                    s.StartsWith("$map", StringComparison.OrdinalIgnoreCase))
                {
                    if (_isVisible && IsEnabled())
                    {
                        var plotText = s;
                        var isSubstituted = false;
                        // What follows the plot is not part of it
                        var brace = s.IndexOf('{');
                        var close = brace < 0 ? -1 : StringSyntax.FindClose(s, brace, '{', '}');
                        var head = close < 0 ? s : s[..(close + 1)];
                        if (StringsActive && HasStringMarker(head) && (_calculate || _isCheck))
                        {
                            try
                            {
                                _isDynamicEval = false;
                                _checkToken = null;
                                if (SubstituteStrings(head.ToString(), out var substituted, false, isCondition: false))
                                {
                                    plotText = string.Concat(substituted, s[head.Length..]);
                                    isSubstituted = true;
                                }
                                if (_isDynamicEval)
                                    return true;
                            }
                            catch (MathParserException ex)
                            {
                                var (a, b) = lineOffset < 0 ? (-1, -1) : ErrorColumns(lineOffset, s, -1, -1);
                                AppendError(s.ToString(), ex, _currentLine, a, b);
                                return true;
                            }
                        }
                        else if (StringsActive && !_calculate && UsesStrings(head.ToString()))
                        {
                            // Without values, the line is shown as written
                            _sb.Append($"<p{HtmlId}><span class=\"eq\">{HttpUtility.HtmlEncode(head.ToString())}</span></p>");
                            return true;
                        }
                        PlotParser plotParser;
                        if (s.StartsWith("$p", StringComparison.OrdinalIgnoreCase))
                            plotParser = new ChartParser(_parser, Settings.Plot);
                        else
                            plotParser = new MapParser(_parser, Settings.Plot);

                        try
                        {
                            _parser.IsPlotting = true;
                            var s1 = plotParser.Parse(plotText, _calculate);
                            _parser.ReadNames?.RemoveAll(n => plotParser.Variables.Contains(n.Name));
                            if (_isCheck)
                                TakeReadNames(_currentLine, _parser.Line, nameColumn: isSubstituted ? -1 : lineOffset);
                            _sb.Append(InsertAttribute(s1, HtmlId));
                        }
                        catch (MathParserException ex)
                        {
                            ClearReads();
                            var (start, end) = lineOffset < 0 ? (-1, -1) :
                                isSubstituted ? ErrorColumns(lineOffset, s, -1, -1) : ErrorColumns(lineOffset, s, ex.Position, ex.EndPosition);
                            AppendError(plotText.ToString(), ex, _currentLine, start, end);
                        }
                        finally
                        {
                            _parser.IsPlotting = false;
                        }
                    }
                    return true;
                }
                return false;
            }

            void ParseMarkdown(List<Token> tokens)
            {
                if (tokens.Count == 0)
                    return;

                const char rs = '\u001E';
                StringBuilder sb = new();
                var startsWithExpression = tokens[0].Type == TokenTypes.Expression;
                if (startsWithExpression)
                    sb.Append(rs);

                var n = tokens.Count;
                for (int i = 0; i < n; ++i)
                {
                    var token = tokens[i];
                    if (token.Type != TokenTypes.Expression)
                    {
                        if (n == 1)
                            sb.Append(token.Value.TrimEnd());
                        else
                            sb.Append(token.Value).Append(rs);
                    }
                }
                var pipeline = new MarkdownPipelineBuilder().UseEmphasisExtras().UseListExtras().Build();
                var document = Markdown.Parse(sb.ToString(), pipeline);
                using StringWriter writer = new();
                HtmlRenderer renderer = new(writer)
                {
                    ImplicitParagraph = true
                };
                pipeline.Setup(renderer);
                renderer.Render(document); // using the renderer directly
                var result = writer.ToString();
                var sections = result.AsSpan().EnumerateSplits(rs);
                var cs = sections.Current;
                if (startsWithExpression)
                {
                    if (cs.IsEmpty)
                        sections.MoveNext();
                    else
                    {
                        tokens.Insert(0, new Token(cs.ToString(), TokenTypes.Html));
                        ++n;
                    }
                }
                for (int i = 0; i < n; ++i)
                {
                    var t = tokens[i].Type;
                    if (t != TokenTypes.Expression)
                    {
                        if (!sections.MoveNext())
                            break;

                        cs = sections.Current;
                        if (tokens[i].Value.StartsWith('#'))
                            t = TokenTypes.Html;

                        tokens[i] = new Token(cs.ToString(), t);
                    }
                }
                while (sections.MoveNext())
                {
                    cs = sections.Current;
                    if (!cs.IsEmpty)
                        tokens.Add(new Token(cs.ToString(), TokenTypes.Html));

                }
            }

            bool ParseCondition(ReadOnlySpan<char> s, Keyword keyword)
            {
                _condition.SetCondition(keyword - Keyword.If, _currentLine, _parser.Line);
                // Unclosed skipped loops inside a closed #if block
                while (_skippedLoops.Count > 0 && _skippedLoops.Peek() > _condition.Id)
                    _skippedLoops.Pop();

                if (IsEnabled())
                {
                    if (_condition.KeywordLength == s.Length)
                    {
                        if (_condition.IsUnchecked)
                            throw Exceptions.ConditionEmpty();

                        if (_isVisible && !_calculate)
                        {
                            if (keyword == Keyword.Else)
                                _sb.Append($"</div><p{HtmlId}>{_condition.ToHtml()}</p><div class = \"indent\">");
                            else
                                _sb.Append($"</div><p{HtmlId}>{_condition.ToHtml()}</p>");
                        }
                    }
                    else if (_condition.KeywordLength > 0 &&
                             _condition.IsFound &&
                             _condition.IsUnchecked &&
                             _calculate)
                        _condition.Check(0.0);
                    else
                        return true;
                }
                return false;
            }

            void ParseLine(List<Token> tokens, Keyword keyword)
            {
                var kwdLength = _condition.KeywordLength;
                var isOutput = _isVisible && !_isCheck &&
                    (!_calculate || kwdLength == 0) &&
                    _htmlLines < MaxHtmlLines;

                if (isOutput)
                {
                    ++_htmlLines;
                    if (_htmlLines == MaxHtmlLines)
                        AppendError(string.Concat(tokens), string.Format(Messages.The_output_is_longer_than_0_lines_The_rest_will_be_skipped, MaxHtmlLines), _currentLine, "CPD-5906", CalcpadErrorKind.Values);
                    else
                    {
                        bool isIndent = keyword == Keyword.Else_If || keyword == Keyword.End_If;
                        var lineType = tokens.Count != 0 ?
                            tokens[0].Type :
                            TokenTypes.Text;


                        string htmlId = null;
                        var lineTag = "p";
                        if (_isVal != 1)
                        {
                            htmlId = HtmlId;
                            if (HasUiControls)
                            {
                                htmlId = EnableUi
                                    ? _lineUiControls.Count == 1 ? htmlId + GetUiAttributes(_lineUiControls[0]) : htmlId
                                    : AddReportStyle(_lineUiControls[0], htmlId);
                            }

                            AppendHtmlLineStart(lineType, isIndent, htmlId, lineTag);
                        }
                        var htmlToken = lineType == TokenTypes.Html && !string.IsNullOrEmpty(htmlId)
                            ? tokens[0]
                            : null;
                        if (htmlToken is not null)
                            tokens[0] = new Token(InsertAttribute(htmlToken.Value, htmlId), TokenTypes.Html);

                        if (kwdLength > 0)
                            _sb.Append(_condition.ToHtml());

                        var tagStart = _sb.Length - (htmlId?.Length ?? 0) - 3;
                        _hasStringTable = false;
                        ParseTokens(tokens, true, getXml);
                        // A paragraph cannot hold a table
                        if (_hasStringTable && _isVal != 1 && lineType is TokenTypes.Expression or TokenTypes.Text)
                        {
                            lineTag = "div";
                            _sb.Remove(tagStart + 1, 1).Insert(tagStart + 1, lineTag);
                        }
                        // The list is the line's cache and a loop parses it again on every
                        // pass, so the attributes have to come back out
                        if (htmlToken is not null)
                            tokens[0] = htmlToken;
                        if (_isVal != 1)
                            AppendHtmlLineEnd(lineType, keyword == Keyword.If, lineTag);

                        if (_pendingUiError is not null)
                        {
                            _sb.Append(ErrHtml(_pendingUiError, _currentLine));
                            _pendingUiError = null;
                        }

                        if (EnableUi && HasUiControls)
                        {
                            foreach (var ui in _lineUiControls)
                                if (ui.Type == "datagrid")
                                {
                                    try
                                    {
                                        ResolveDatagridShape(ui);
                                        ResolveDatagridValues(ui);
                                        _sb.AppendLine(BuildUiDatagrid(ui));
                                    }
                                    catch (MathParserException ex)
                                    {
                                        _sb.Append(ErrHtml(HtmlMessage(ex.Message), _currentLine));
                                        RecordError(_currentLine, ex, Debug);
                                    }
                                }
                        }
                    }
                }
                else
                    ParseTokens(tokens, false, getXml);

                if (_condition.IsUnchecked)
                {
                    if (_calculate)
                        _condition.Check(_parser.Result);
                    else
                        _condition.Check();
                }
            }

            void AppendHtmlLineStart(TokenTypes lineType, bool isIndent, string htmlId, string lineTag)
            {
                if (isIndent)
                    _sb.Append("</div>");

                if (lineType == TokenTypes.Heading)
                    _sb.Append($"<h1{htmlId}>");
                else if (lineType != TokenTypes.Html)
                    _sb.Append($"<{lineTag}{htmlId}>");
            }

            void AppendHtmlLineEnd(TokenTypes lineType, bool indent, string lineTag)
            {
                if (lineType == TokenTypes.Heading)
                    _sb.Append("</h1>");
                else if (lineType != TokenTypes.Html)
                    _sb.Append($"</{lineTag}>");

                if (indent)
                    _sb.Append("<div class = \"indent\">");

                _sb.AppendLine();
            }
        }

        private void Initialize(bool calculate, int lineCount)
        {
            _htmlLines = 0;
            _errorCount = 0;
            _errorOccurrences = 0;
            _errorKeys.Clear();
            _calculate = calculate;
            _errors = new();
            _errIndex = 0;
            _firstErrIndexByLine = new();
            _errorList = new();
            Settings.Math.FormatString = null;
            _parser = new MathParser(Settings.Math);
            Trace = Debug ? new() : null;
            _parser.Trace = Trace;
            _decimals = Settings.Math.Decimals;
            _lineCache = new LineInfo[lineCount];
            _sb.Clear();
            _condition = new();
            _loops.Clear();
            _skippedLoops.Clear();
            ResetCheckState();
            _isVal = 0;
            _outputModeStack.Clear();
            _substitutionStack.Clear();
            _settingsStack.Clear();
            ResetStrings();
            _isMarkdownOn = false;
            _parseMode = ParseMode.Cpd;
            _modeSuppressed = false;
            _parseModeStack.Clear();
            _uiVarCounts.Clear();
            _uiDeclarationIndex.Clear();
            OpenXmlExpressions.Clear();
            if (!_hasInheritedPathRoots)
                _pathRoots = new PathRoots();

            _parser.IsUs = Settings.IsUs;
            _parser.IsEnabled = _calculate;
            _currentLine = -1;
            _isVisible = true;
            _visibilityStack.Clear();
            _postSkipDepth = 0;
            _mdBuffer.Clear();
            _mdLines.Clear();
            _inserts.Clear();
            ResetUiState();
        }

        private void FinalizeOutput(int lineCount)
        {
            if (NextPauseKey is not null)
                _sb.Append(Messages.Paused_Click_Next_to_continue);

            ResolveInserts();
            if (Debug && _errors.Count != 0)
                AppendErrors();

            if (Trace is not null)
                Trace.IsComplete = _currentLine == lineCount && _calculate;

            HtmlResult = _sb.ToString();

            if (_calculate)
            {
                _parser.ClearCache();
                _parser = null;
            }
        }

        private void AppendErrors()
        {
            if (_errors.Count == 1)
                _sb.AppendLine(Messages.Error_found_on_line);
            else
                _sb.AppendLine(string.Format(Messages.Errors_found_on_lines, _errors.Count));
            var count = 0;
            var prevLine = 0;
            while (_errors.Count != 0 && count < 20)
            {
                var srcLine = _errors.Dequeue();
                var errLine = srcLine + 1;
                if (errLine != prevLine)
                {
                    ++count;
                    var errAttr = _firstErrIndexByLine.TryGetValue(srcLine, out var idx)
                        ? $" data-error=\"err-{idx}\""
                        : string.Empty;
                    _sb.Append($" <span class=\"roundBox\" data-line=\"{errLine}\"{errAttr}>{errLine}</span>");
                }
                prevLine = errLine;
            }
            if (_errors.Count > 0)
                _sb.Append(" ...");

            _sb.Append("</div>");
            _errors.Clear();
        }

        private void ParseTokens(List<Token> tokens, bool isOutput, bool getXml)
        {
            var isLoop = _loops.Count > 0 && _calculate && _isVal > -1;
            for (int i = 0, count = tokens.Count; i < count; ++i)
            {
                var token = tokens[i];
                if (token.Type == TokenTypes.Expression)
                {
                    UiPropertyMetadata ui = null;
                    // What was actually parsed: a control's entered value replaces the right
                    // hand side, and an error has to name that rather than the source.
                    var expression = token.Value;
                    var isSubstituted = false;
                    _checkToken = token;
                    if (Trace is not null)
                        TraceExpression(expression);
                    try
                    {
                        if (token.IsTextCondition)
                        {
                            isSubstituted = true;
                            ParseTextCondition(token.Value, isOutput);
                            continue;
                        }
                        ui = TakeUiControl(token.Value);
                        var cacheID = ui is null ? token.CacheID : -1;
                        if (ui is not null)
                            expression = PrepareUiExpression(ui, token.Value);

                        if (StringsActive && HasStringMarker(token.Value))
                        {
                            var source = expression;
                            isSubstituted = true;
                            if (_isCheck)
                            {
                                var rest = CheckMathToken(source);
                                if (rest is null)
                                    continue;

                                expression = rest;
                                isSubstituted = rest != token.Value;
                            }
                            else if (!_calculate || _isVal == -1)
                            {
                                if (isOutput)
                                    AppendSource(token.Value, getXml);

                                continue;
                            }
                            else if (ui is null && TryEvalTable(source, out var shown))
                            {
                                if (isOutput)
                                    _sb.Append(shown.ToHtml());

                                continue;
                            }
                            else if (ui is null && TryInsertLine(source, out var inserted))
                            {
                                if (isOutput)
                                {
                                    _sb.Append(inserted);
                                }

                                continue;
                            }
                            else if (SubstituteStrings(source, out var substituted))
                                expression = substituted;
                            else
                                isSubstituted = false;

                            if (isSubstituted)
                                cacheID = -1;
                        }
                        if (ui is not null || isSubstituted)
                            _parser.Parse(expression);
                        else if (cacheID < 0)
                        {
                            _parser.Parse(token.Value);
                            if (isLoop)
                                tokens[i].CacheID = _parser.WriteEquationToCache(isOutput);
                        }
                        else if (!_parser.ReadEquationFromCache(cacheID))
                        {
                            _parser.Parse(token.Value);
                            tokens[i].CacheID = _parser.WriteEquationToCache(isOutput, cacheID);
                        }

                        TrackFunctionDefinition(false);
                        if (_isVal == -1)
                            ClearReads();
                        else if (_isCheck)
                        {
                            var (start, end) = ErrorColumns(token, -1);
                            var nameColumn = ui is null && !isSubstituted && _lineOffset >= 0 && token.Start >= 0 ? _lineOffset + token.Start : -1;
                            TakeReadNames(_currentLine, _parser.Line, start, end, _parser.IsFunctionDefinition, nameColumn,
                                isSubstituted ? token : null);
                        }

                        if (_calculate && _isVal > -1)
                        {
                            _parser.Calculate(isOutput, cacheID);
                            if (Trace is not null)
                                _parser.SyncTrace();
                        }
                        else
                            _parser.DefineCustomUnits();

                        if (isSubstituted && _condition.IsUnchecked)
                            ThrowIfNoValue(token.Value);

                        if (isOutput)
                        {
                            if (_isVal == 1 && _calculate)
                                _sb.Append(_parser.ResultAsVal);
                            else
                            {
                                var html = _parser.ToHtml();
                                if (EnableUi && ui is not null)
                                    html = ui.Type == "datagrid" ?
                                        string.Empty :
                                        InjectUiInput(ui, html);

                                if (html.Length != 0)
                                {
                                    if (getXml && Settings.Math.FormatEquations)
                                    {
                                        var xml = _parser.ToXml();
                                        OpenXmlExpressions.Add(xml);
                                        _sb.Append($"<span class=\"eq\" id=\"eq-{OpenXmlExpressions.Count - 1}\">{html}</span>");
                                    }
                                    else
                                        _sb.Append($"<span class=\"eq\">{html}</span>");
                                }
                            }
                        }
                    }
                    catch (MathParserException ex)
                    {
                        _parser.ResetStack();
                        ClearReads();
                        // A condition that failed must not take the last result
                        if (_calculate && !_isCheck && _condition.IsUnchecked && StringsActive && HasStringMarker(token.Value))
                            _condition.Check(0d);

                        var message = ex.Message;
                        string errText;
                        if (!_calculate && expression.Contains('?'))
                            errText = expression.Replace("?", "<input type=\"text\" size=\"2\" name=\"Var\">");
                        else
                            errText = HttpUtility.HtmlEncode(expression);
                        errText = FormatError(errText, message, _currentLine);
                        if (isOutput)
                        {
                            // Keeping the control is what lets the user correct the value that
                            // broke the line; the error goes below it rather than in its place.
                            if (EnableUi && ui is not null && ui.Type != "datagrid")
                            {
                                _sb.Append($"<span class=\"eq\">{BuildUiControlFromSource(ui)}</span>");
                                _pendingUiError = errText;
                            }
                            else
                                _sb.Append($"<span class=\"err\"{Id(_currentLine)}>{errText}</span>");
                        }
                        // A calculated condition line has no output of its own
                        else if (_isVisible && _calculate && !_isCheck && _condition.KeywordLength > 0)
                            _sb.Append(ErrHtml(errText, _currentLine));
                        var position = ex.Position;
                        var endPosition = ex.EndPosition;
                        if (isSubstituted)
                            (position, endPosition) = (-1, -1);
                        if (position < 0 && ex.Name is not null)
                            (position, endPosition) = FindName(token.Value, ex.Name);
                        var (start, end) = ErrorColumns(token, ui is null ? position : -1, endPosition);
                        var isCascade = _isCheck && ex.Code == "CPD-3305" && _recursiveFunctions.Contains(ex.Name);
                        TrackFunctionDefinition(ex.Code is "CPD-5305" or "CPD-5306");
                        if (_isCheck && ex.Code is "CPD-3301" or "CPD-3305" && IsEvalName(ex.Name))
                            continue;

                        if (!isCascade && _isCheck && _checkLoops.Count != 0 && ex.Name is not null)
                            _loopErrors.Add((new(ex.Name, _currentLine, _parser.Line, start, end), ex));
                        else if (!isCascade && RecordError(_currentLine, message, Debug, ex.Code, ex.Kind, 0, start, end, functions: ex.Functions))
                            ++_errorCount;
                        if (!_isCheck && (_errorCount == MaxErrors || ++_errorOccurrences == MaxErrorOccurrences))
                            throw new MathParserException(Messages.Too_many_errors, "CPD-5904", CalcpadErrorKind.Values);
                    }
                }
                else if (_isCheck)
                    CheckInsertedText(token.Value);
                else if (isOutput)
                {
                    _sb.Append(ExpandText(token.Value));
                }
            }
        }

        // Text shown uncalculated, with the equation XML that Word needs
        private void AppendSource(string source, bool getXml)
        {
            var id = string.Empty;
            if (getXml && Settings.Math.FormatEquations)
            {
                OpenXmlExpressions.Add(XmlWriter.Run(SecurityElement.Escape(source)));
                id = $" id=\"eq-{OpenXmlExpressions.Count - 1}\"";
            }
            _sb.Append($"<span class=\"eq\"{id}>{HttpUtility.HtmlEncode(source)}</span>");
        }

        private void ParseTextCondition(string condition, bool isOutput)
        {
            if (_isCheck)
                CheckTextCondition(condition);
            else if (!_calculate)
            {
                if (isOutput)
                    _sb.Append($"<span class=\"eq\">{HttpUtility.HtmlEncode(condition)}</span>");
            }
            else
            {
                var isTrue = false;
                try
                {
                    isTrue = EvalTextCondition(condition);
                }
                finally
                {
                    if (_condition.IsUnchecked)
                        _condition.Check(isTrue ? 1d : 0d);
                }
            }
        }

        void AppendError(string lineContent, MathParserException ex, int line, int startColumn = -1, int endColumn = -1) =>
            AppendError(lineContent, ex.Message, line, ex.Code, ex.Kind, startColumn, endColumn);

        void AppendError(string lineContent, string text, int line, string code, CalcpadErrorKind kind, int startColumn = -1, int endColumn = -1)
        {
            string s = lineContent.Replace("<", "&lt;").Replace(">", "&gt;");
            if (_isVisible)
                _sb.Append(ErrHtml(FormatError(s, text, line), line));
            RecordError(line, text, Debug, code, kind, 0, startColumn, endColumn);
        }

        // MacroParser.Errors already lists it, so it only goes to the HTML and the summary
        private void AppendMacroError(string lineContent, string message, string code)
        {
            if (!_isVisible)
                return;

            _sb.Append(ErrHtml(FormatError(HttpUtility.HtmlEncode(lineContent), message, _currentLine), _currentLine));
            if (Debug && _errorKeys.Add((_currentLine, code, message)))
                _errors.Enqueue(_currentLine);
        }

        private bool RecordError(int line, MathParserException ex, bool enabled) =>
            RecordError(line, ex.Message, enabled, ex.Code, ex.Kind);

        /// <returns>False when this line already reported the same error, e.g. on an earlier loop pass.</returns>
        private bool RecordError(int line, string message, bool enabled, string code, CalcpadErrorKind kind, int sourceLine = 0,
            int startColumn = -1, int endColumn = -1, CalcpadCallSite callSite = null, bool isFunctionBody = false,
            IReadOnlyList<CalcpadFunctionFrame> functions = null)
        {
            if (!_errorKeys.Add((line, code, message)))
                return false;
            if (!enabled && !_isCheck) return true;
            if (_isVisible)
                _errors.Enqueue(line);
            var outputLine = line + 1;
            List<CalcpadErrorRange> additionalRanges = null;
            if (sourceLine <= 0)
            {
                sourceLine = _parser?.Line > 0 ? _parser.Line : line + 1;
                if (_isJoined)
                    (sourceLine, outputLine, startColumn, endColumn, additionalRanges) = MapJoinedColumns(startColumn, endColumn);
            }
            if (!_isCheck)
                Trace?.MarkError(sourceLine, code);
            _errorList.Add(new CalcpadError
            {
                SourceLine = sourceLine,
                OutputLine = outputLine,
                Message = message,
                Source = CalcpadErrorSource.Expression,
                Code = code,
                Kind = kind,
                StartColumn = startColumn,
                EndColumn = endColumn,
                AdditionalRanges = additionalRanges,
                CallSite = callSite,
                IsFunctionBody = isFunctionBody,
                Functions = functions
            });
            return true;
        }

        // A span in a continued statement, split at its lines; the first line when unknown
        private (int Line, int OutputLine, int Start, int End, List<CalcpadErrorRange> More) MapJoinedColumns(int start, int end)
        {
            if (start < 0)
                return (_segments[0].Line, _segments[0].OutputLine, -1, -1, null);

            var i = _segments.Count - 1;
            while (i > 0 && _segments[i].Start > start)
                --i;
            var (segmentStart, length, line, column, outputLine) = _segments[i];
            var offset = Math.Min(start - segmentStart, length);
            var stop = Math.Min(Math.Max(end, start + 1) - segmentStart, length);
            List<CalcpadErrorRange> more = null;
            for (var j = i + 1; j < _segments.Count && _segments[j].Start < end; ++j)
            {
                var next = _segments[j];
                var count = Math.Min(end - next.Start, next.Length);
                if (count > 0)
                    (more ??= []).Add(new(next.Line, next.OutputLine, next.Column, next.Column + count));
            }
            return (line, outputLine, column + offset, column + Math.Max(stop, offset + 1), more);
        }

        // The failing word when the tokenizer found the position, otherwise the whole expression
        private (int Start, int End) ErrorColumns(Token token, int position, int endPosition = -1) =>
            _lineOffset < 0 || token.Start < 0
                ? (-1, -1)
                : ErrorColumns(_lineOffset + token.Start, token.Value, position, endPosition);

        private static (int Start, int End) ErrorColumns(int offset, ReadOnlySpan<char> value, int position, int endPosition)
        {
            if (position >= 0 && endPosition > position && endPosition <= value.Length)
                return (offset + position, offset + endPosition);
            if (position < 0 || position > value.Length)
            {
                var trimmed = value.TrimStart();
                return (offset + value.Length - trimmed.Length, offset + value.TrimEnd().Length);
            }
            int a = Math.Min(position, value.Length - 1), b = a + 1;
            if (!IsWordChar(value[a]) && a > 0 && IsWordChar(value[a - 1]))
                b = a--;
            if (IsWordChar(value[a]))
            {
                while (a > 0 && IsWordChar(value[a - 1])) --a;
                while (b < value.Length && IsWordChar(value[b])) ++b;
                // A unit written after its number, as in 5m
                var name = a;
                while (name < b && !char.IsLetter(value[name])) ++name;
                if (name < b)
                    a = name;
            }
            return (offset + a, offset + b);

            static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';
        }

        // The first whole-word occurrence of a name, for errors found while calculating
        private static (int, int) FindName(string text, string name)
        {
            var isString = name.EndsWith('$');
            for (var i = text.IndexOf(name, StringComparison.Ordinal); i >= 0; i = text.IndexOf(name, i + 1, StringComparison.Ordinal))
            {
                var end = i + name.Length;
                if ((i == 0 || !IsNameChar(text[i - 1]) || isString && (text[i - 1] == '$' || char.IsDigit(text[i - 1]))) &&
                    (isString || end == text.Length || !IsNameChar(text[end])))
                    return (i, end);
            }
            return (-1, -1);

            static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or ',' or '′' or '″' or '‴' or '⁗' or '$';
        }

        private (int Start, int End) KeywordColumns(int from, int to) =>
            _keywordOffset < 0 || to <= from ? (-1, -1) : (_keywordOffset + from, _keywordOffset + to);

        private static string LineHtml(int line) => $"[<a href=\"#0\" data-text=\"{line + 1}\">{line + 1}</a>]";
        // Messages are plain text, which may quote a string, and are encoded only for HTML
        private static string HtmlMessage(string message) =>
            message.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private string FormatError(string expr, string msg, int line) =>
            ShowErrorLines
                ? string.Format(Messages.Error_in_0_on_line_1_2, expr, LineHtml(line), HtmlMessage(msg))
                : string.Format(Messages.Error_in_0_1, expr, HtmlMessage(msg));
        private string ErrHtml(string text, int line) => $"<p class=\"err\"{Id(line)}>{text}</p>";
        private string Id(int line)
        {
            if (!Debug) return string.Empty;
            ++_errIndex;
            if (!_firstErrIndexByLine.ContainsKey(line))
                _firstErrIndexByLine[line] = _errIndex;
            return $" id=\"err-{_errIndex}\" data-source-line=\"{line + 1}\"";
        }

        private static string InsertAttribute(ReadOnlySpan<char> s, string attr)
        {
            if (s.Length > 2 && s[0] == '<' && char.IsLetter(s[1]))
            {
                var i = s.TagEndIndex();
                if (i > 1)
                {
                    var j = i;
                    while (j > 1)
                    {
                        --j;
                        if (s[j] != ' ')
                        {
                            if (s[j] == '/')
                                i = j;

                            break;
                        }
                    }
                    return s[..i].ToString() + attr + s[i..].ToString();
                }
            }
            return s.ToString();
        }
    }
}
