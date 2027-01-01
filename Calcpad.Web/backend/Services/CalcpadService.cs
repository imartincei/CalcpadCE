using Calcpad.Core;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;
using Calcpad.OpenXml;
using Calcpad.Server.Controllers;

namespace Calcpad.Server.Services
{
    /// <summary>Where a stepped <c>#UI</c> form stopped, returned in <c>X-Calcpad-Pause</c>.</summary>
    public sealed record PauseInfo(string? Next, string? Previous);

    public class CalcpadService
    {
        private readonly string _tempDirectory;

        // Scoped service, so this would otherwise re-read the ~200KB template on every request.
        private static readonly string _htmlTemplate = LoadHtmlTemplate();

        public CalcpadService()
        {
            _tempDirectory = Path.GetTempPath();
        }

        /// <summary>
        /// Maps Core's columns, which are in the parsed code, to the source line. Text from a macro
        /// body covers the call; included lines cover the whole line.
        /// </summary>
        internal static List<CalcpadError> MapColumns(List<CalcpadError> errors, MacroTrace trace)
        {
            Dictionary<int, MacroTraceOutputLine>? outputs = null;
            for (var i = 0; i < errors.Count; i++)
            {
                var e = errors[i];
                if (e.Source != CalcpadErrorSource.Expression || e.StartColumn < 0 && e.AdditionalRanges is null)
                    continue;

                if (outputs is null)
                {
                    outputs = [];
                    foreach (var output in trace.OutputLines)
                        if (output.OutputLine > 0)
                            outputs[output.OutputLine] = output;
                }
                var (start, end, body) = Map(e.OutputLine, e.StartColumn, e.EndColumn);
                List<CalcpadErrorRange>? more = null;
                foreach (var r in e.AdditionalRanges ?? [])
                {
                    var (rStart, rEnd, _) = Map(r.OutputLine, r.StartColumn, r.EndColumn);
                    if (rStart >= 0)
                        (more ??= []).Add(r with { StartColumn = rStart, EndColumn = rEnd });
                }

                errors[i] = new CalcpadError
                {
                    SourceLine = e.SourceLine,
                    OutputLine = e.OutputLine,
                    Message = e.Message,
                    Source = e.Source,
                    Code = e.Code,
                    Kind = e.Kind,
                    Severity = e.Severity,
                    StartColumn = start,
                    EndColumn = end,
                    AdditionalRanges = more,
                    CallSite = e.CallSite,
                    IsFunctionBody = e.IsFunctionBody,
                    Functions = WithMacroBody(e.Functions, body)
                };
            }
            return errors;

            (int, int, int) Map(int outputLine, int start, int end)
            {
                if (start < 0 || !outputs!.TryGetValue(outputLine, out var output) || output.SourceIndex < 0)
                    return (-1, -1, -1);

                var source = trace.SourceLines[output.SourceIndex];
                if (source.File is not null)
                    return (-1, -1, -1);
                if (output.SourceOffsets is not { } offsets)
                    return output.Text == source.Text ? (start, end, -1) : (-1, -1, -1);

                return MapMacroColumns(trace, output, source.Text, offsets, start, end);
            }

            // A body line in this document is marked like a custom function's body
            IReadOnlyList<CalcpadFunctionFrame>? WithMacroBody(IReadOnlyList<CalcpadFunctionFrame>? functions, int body)
            {
                if (body < 0 || trace.SourceLines[body].File is not null)
                    return functions;

                var name = trace.Macros.LastOrDefault(m => m.SourceIndex <= body && body <= m.EndSourceIndex)?.Name;
                if (name is null)
                    return functions;

                return [.. functions ?? [], new CalcpadFunctionFrame(name, trace.SourceLines[body].RootLine)];
            }
        }

        // Arguments map to themselves; any body text widens to the macro call it came from.
        // Body is the source index of the first body line the error covers, or -1.
        private static (int, int, int) MapMacroColumns(MacroTrace trace, MacroTraceOutputLine output, string line,
            IReadOnlyList<int> offsets, int start, int end)
        {
            end = Math.Min(Math.Max(end, start + 1), offsets.Count);
            int lo = int.MaxValue, hi = -1, body = -1;
            var hasBody = false;
            for (var k = start; k < end; k++)
            {
                var c = Column(k);
                if (c >= 0)
                    (lo, hi) = (Math.Min(lo, c), Math.Max(hi, c + 1));
                else
                {
                    hasBody = true;
                    if (body < 0 && offsets[k] >= 0 && trace.TryLocate(offsets[k], out var index, out _))
                        body = index;
                }
            }
            if (!hasBody)
                return hi < 0 ? (-1, -1, -1) : (lo, hi, -1);

            int before = -1, after = -1;
            for (var k = start - 1; k >= 0 && before < 0; k--)
                before = Column(k);
            for (var k = end; k < offsets.Count && after < 0; k++)
                after = Column(k);

            int callStart = -1, callEnd = -1;
            foreach (var (s, e) in MacroCalls(line, output.ExpandedMacros))
            {
                if (hi >= 0)
                {
                    // The smallest call holding the argument text
                    if (s <= lo && hi <= e && (callStart < 0 || e - s < callEnd - callStart))
                        (callStart, callEnd) = (s, e);
                }
                else if ((before < 0 || e > before) && (after < 0 || s <= after))
                    (callStart, callEnd) = callStart < 0 ? (s, e) : (Math.Min(callStart, s), Math.Max(callEnd, e));
            }
            return callStart >= 0 ? (callStart, callEnd, body) : hi >= 0 ? (lo, hi, body) : (-1, -1, body);

            int Column(int k) =>
                k < offsets.Count && offsets[k] >= 0 && trace.TryLocate(offsets[k], out var index, out var column) &&
                index == output.SourceIndex ? column : -1;
        }

        private static IEnumerable<(int Start, int End)> MacroCalls(string line, IReadOnlyList<string>? names)
        {
            foreach (var name in names?.Distinct() ?? [])
            {
                for (var at = line.IndexOf(name, StringComparison.Ordinal); at >= 0; at = line.IndexOf(name, at + 1, StringComparison.Ordinal))
                {
                    if (at > 0 && (char.IsLetterOrDigit(line[at - 1]) || line[at - 1] == '_'))
                        continue;

                    var stop = at + name.Length;
                    if (stop < line.Length && line[stop] == '(')
                    {
                        var depth = 0;
                        for (var j = stop; j < line.Length; j++)
                        {
                            if (line[j] == '(')
                                depth++;
                            else if (line[j] == ')' && --depth == 0)
                            {
                                stop = j + 1;
                                break;
                            }
                        }
                        if (depth > 0)
                            stop = line.Length;
                    }
                    yield return (at, stop);
                }
            }
        }

        /// <summary>
        /// Creates the Include delegate for MacroParser. Core only invokes this when the
        /// resolved path exists on disk, so a bare File.ReadAllText is sufficient and any I/O
        /// failure surfaces through the catch as a Calcpad error comment (URL-hosted includes
        /// are not currently supported).
        /// </summary>
        internal static Func<string, Queue<string>, string> CreateIncludeDelegate()
        {
            return (fileName, fields) =>
            {
                try
                {
                    return MacroParser.FilterIncludedContent(File.ReadAllText(fileName));
                }
                catch (Exception ex)
                {
                    FileLogger.LogError($"Error reading include file: {fileName}", ex);
                    return $"' Error reading file: {fileName} - {ex.Message}";
                }
            };
        }

        /// <param name="fragment">Return the rendered body without the page template.</param>
        /// <param name="throwOnFailure">Throw when the parser fails instead of returning a code listing.</param>
        /// <returns>Trace is what Core executed, recorded only when the run was in debug mode.</returns>
        public (string Html, IReadOnlyList<string> OpenXmlExpressions, IReadOnlyList<CalcpadError> Errors, RuntimeTrace? Trace, PauseInfo? Pause) Convert(
            string calcpadContent,
            Settings? settings = null,
            bool forceUnwrappedCode = false,
            string theme = "light",
            string? sourceFilePath = null,
            bool forPrint = false,
            bool captureOpenXml = false,
            bool enableUi = false,
            Dictionary<string, string>? uiOverrides = null,
            bool? debug = null,
            bool? hideErrorLines = null,
            bool write = false,
            bool stepPauses = false,
            string? pauseAfter = null,
            bool fragment = false,
            bool throwOnFailure = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(calcpadContent))
            {
                FileLogger.LogVerbose("Convert called with empty content");
                throw new ArgumentException("Content cannot be null or empty", nameof(calcpadContent));
            }

            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                FileLogger.LogVerbose("Starting conversion", $"Content length: {calcpadContent.Length}, Has settings: {settings != null}, Force unwrapped: {forceUnwrappedCode}, For print: {forPrint}");

                // 1. Use Calcpad.Core settings directly (defaults are set in constructors).
                //    Per-file overrides now come from the #settings directive, handled in Core.
                Settings coreSettings = settings ?? new Settings();

                // Printed output is a report by definition, so it never carries controls.
                // Overrides still apply - the report shows the values that were entered.
                enableUi &= !forPrint;
                // Only the interactive form stops at #pause; everything else runs past it.
                stepPauses &= enableUi;

                // Input mode hides the source editor, so its "on line [N]" links point at
                // nothing reachable. Defaults to following enableUi; the report pane beside
                // the form passes its own override since it isn't gated on enableUi.
                var showErrorLines = !(hideErrorLines ?? enableUi);

                // 2. Parse macros and includes (server reads referenced files from disk).
                // Debug records where each expanded character came from, to map error columns back
                var macroTrace = new MacroTrace();
                var macroParser = new MacroParser
                {
                    Include = CreateIncludeDelegate(),
                    SourceFilePath = sourceFilePath,
                    Trace = macroTrace,
                    Debug = true,
                    DefaultMacroCalls = coreSettings.MacroCalls
                };

                string outputText;
                macroParser.Parse(MetadataFooter.Remove(calcpadContent), out outputText, null, 0, true);

                cancellationToken.ThrowIfCancellationRequested();

                string htmlResult;
                PauseInfo? pause = null;
                IReadOnlyList<string> openXmlExpressions = Array.Empty<string>();
                var errors = new List<CalcpadError>(macroParser.Errors);
                RuntimeTrace? trace = null;

                if (forceUnwrappedCode)
                {
                    // Silently run ExpressionParser so the code view can highlight lines that
                    // would error in the wrapped preview.
                    try
                    {
                        // Hard-coded rather than threaded from `write`: this pass exists only to
                        // collect error lines, so it must never repeat the document's writes.
                        var silent = new ExpressionParser { Settings = coreSettings, SourceFilePath = sourceFilePath, PathRoots = macroParser.PathRoots, Debug = true, AllowDataWrite = false };
                        silent.Parse(outputText, true, false);
                        errors.AddRange(silent.Errors);
                        trace = silent.Trace;
                    }
                    catch (Exception silentEx)
                    {
                        FileLogger.LogWarning("Silent expression parse for error collection failed", silentEx.Message);
                    }
                    htmlResult = ConvertCodeToHtml(outputText, errors);
                }
                else
                {
                    try
                    {
                        // Debug mode makes Calcpad.Core emit per-line anchors (id="line-N"
                        // class="line") and the error-summary boxes the interactive preview
                        // uses for line links. It defaults to the opposite of forPrint but is
                        // independently settable: the on-screen report is a print layout that
                        // still wants line links.
                        var parser = new ExpressionParser
                        {
                            Settings = coreSettings,
                            SourceFilePath = sourceFilePath,
                            PathRoots = macroParser.PathRoots,
                            Debug = debug ?? !forPrint,
                            ForPrint = forPrint,
                            EnableUi = enableUi,
                            UiOverrides = uiOverrides,
                            ShowErrorLines = showErrorLines,
                            AllowDataWrite = write,
                            PauseMode = stepPauses ? PauseBehavior.Step : PauseBehavior.Ignore,
                            PauseAfter = pauseAfter
                        };
                        parser.Parse(outputText, true, captureOpenXml);
                        htmlResult = parser.HtmlResult;
                        if (stepPauses)
                            pause = new PauseInfo(parser.NextPauseKey, parser.PreviousPauseKey);
                        errors.AddRange(parser.Errors);
                        trace = parser.Trace;
                        if (captureOpenXml)
                            openXmlExpressions = parser.OpenXmlExpressions.ToList();
                    }
                    catch (Exception parseEx) when (!throwOnFailure)
                    {
                        FileLogger.LogWarning("Expression parsing failed, falling back to unwrapped code", parseEx.Message);
                        htmlResult = ConvertCodeToHtml(outputText, errors);
                    }
                }

                errors = MapColumns(errors, macroTrace);

                // 6. Apply HTML wrapper with theme support
                var finalHtml = fragment ? htmlResult : WrapHtmlResult(htmlResult, theme, enableUi);
                FileLogger.LogVerbose("Conversion completed successfully", $"Output length: {finalHtml.Length}");

                return (finalHtml, openXmlExpressions, errors, trace, pause);
            }
            catch (OperationCanceledException)
            {
                // Let this propagate as-is rather than the wrapped InvalidOperationException
                // below — it's an expected supersede/abort, not a conversion failure.
                throw;
            }
            catch (MathParserException ex)
            {
                FileLogger.LogError("Math parsing error during conversion", ex);
                throw new InvalidOperationException($"Math parsing error: {ex.Message}", ex);
            }
            catch (Exception ex)
            {
                FileLogger.LogError("Calcpad conversion failed", ex);
                throw new InvalidOperationException($"Calcpad conversion failed: {ex.Message}", ex);
            }
        }

        /// <summary>Renders to a Word document. OMML is captured, so equations stay native Word math.</summary>
        public byte[] ConvertToDocx(
            string calcpadContent,
            Settings? settings = null,
            bool forceUnwrappedCode = false,
            string theme = "light",
            string? sourceFilePath = null,
            bool forPrint = false,
            Dictionary<string, string>? uiOverrides = null,
            bool write = false,
            bool throwOnFailure = false,
            CancellationToken cancellationToken = default)
        {
            var (html, openXmlExpressions, _, _, _) = Convert(
                calcpadContent, settings, forceUnwrappedCode, theme, sourceFilePath,
                forPrint, captureOpenXml: true, uiOverrides: uiOverrides, debug: false,
                write: write, throwOnFailure: throwOnFailure, cancellationToken: cancellationToken);

            using var ms = new MemoryStream();
            new OpenXmlWriter(openXmlExpressions.ToList()).Convert(html, ms);
            return ms.ToArray();
        }

        public string GetSampleContent()
        {
            return @"""Sample Mathematical Calculations
'<hr/>
'Basic arithmetic operations:
a = 10
b = 5
'Addition:
sum = a + b
'Subtraction:
diff = a - b
'Multiplication:
prod = a * b
'Division:
ratio = a / b
'Power:
power = a^2
'Square root:
sqrt_a = sqr(a)
'Trigonometric functions (angle in degrees):
angle = 45
sin_angle = sin(angle°)
cos_angle = cos(angle°)
tan_angle = tan(angle°)";
        }


        private string ConvertCodeToHtml(string code, IReadOnlyList<CalcpadError>? errorList = null)
        {
            // Convert code to HTML with line numbers and syntax highlighting (following WPF pattern)
            const string ErrorString = "#Error";

            // Key by OutputLine so macro-expanded loops only highlight the exact
            // erroring row, not every iteration that came from the same source
            // line. Fall back to SourceLine when OutputLine isn't known (0).
            var errorsByOutputLine = new Dictionary<int, string>();
            var errorsBySourceLine = new Dictionary<int, string>();
            if (errorList != null)
            {
                foreach (var err in errorList)
                {
                    if (err.OutputLine > 0)
                    {
                        errorsByOutputLine[err.OutputLine] = errorsByOutputLine.TryGetValue(err.OutputLine, out var prevO)
                            ? prevO + "\n" + err.Message
                            : err.Message;
                    }
                    else
                    {
                        errorsBySourceLine[err.SourceLine] = errorsBySourceLine.TryGetValue(err.SourceLine, out var prevS)
                            ? prevS + "\n" + err.Message
                            : err.Message;
                    }
                }
            }

            var errors = new Queue<int>();
            var stringBuilder = new System.Text.StringBuilder();
            var lines = code.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            // One tokenizer pass over the whole listing: multi-line constructs need the state.
            var lineTexts = new string[lines.Length];
            var sourceLines = new string[lines.Length];
            for (var l = 0; l < lines.Length; l++)
            {
                var v = lines[l].IndexOf('\v');
                lineTexts[l] = v < 0 ? lines[l] : lines[l].Substring(0, v);
                sourceLines[l] = v < 0 ? (l + 1).ToString() : lines[l].Substring(v + 1);
            }
            var tokensByLine = TokenizeListing(lineTexts);

            stringBuilder.AppendLine("<div class=\"code\">");
            var lineNumber = 0;

            for (var l = 0; l < lineTexts.Length; l++)
            {
                ++lineNumber;
                var lineText = lineTexts[l];
                var sourceLine = sourceLines[l];

                // Format line number with proper padding
                var lineNumText = lineNumber.ToString();
                var n = lineNumText.Length;
                var spaceCount = Math.Max(0, 6 - n);
                var paddedSpaces = new string(' ', spaceCount).Replace(" ", "&nbsp;");

                errorsByOutputLine.TryGetValue(lineNumber, out var errMsg);
                if (errMsg == null && int.TryParse(sourceLine, out var srcLineNum))
                    errorsBySourceLine.TryGetValue(srcLineNum, out errMsg);
                var errClass = errMsg != null ? " err-line" : "";
                var errTitle = errMsg != null ? $" title=\"{System.Web.HttpUtility.HtmlAttributeEncode(errMsg)}\"" : "";
                if (errMsg != null) errors.Enqueue(lineNumber);

                // The paragraph id is the (output) line number for in-preview scrolling; the line-num
                // anchor carries data-text=sourceLine so clicking it navigates the editor to the
                // original source line (mirrors WPF's CodeToHtml).
                stringBuilder.Append($"<p class=\"line-text{errClass}\" id=\"line-{lineNumber}\"{errTitle}><a class=\"line-num\" href=\"#0\" data-text=\"{sourceLine}\" title=\"Source line {sourceLine}\">{paddedSpaces}{lineNumber}</a>&emsp;│&emsp;");

                if (MacroParser.TryParseErrorLine(lineText, out _, out var failedLine, out var macroMessage))
                {
                    stringBuilder.Append($"<span class=\"err\">{System.Web.HttpUtility.HtmlEncode(failedLine)}: {System.Web.HttpUtility.HtmlEncode(macroMessage)}</span>");
                }
                else if (lineText.StartsWith(ErrorString))
                {
                    var errorText = lineText.Length > ErrorString.Length ? lineText.Substring(ErrorString.Length) : "";
                    // MacroParser already HTML encoded the error text, but we need to preserve HTML links
                    // So we decode it first, then re-encode only the parts that aren't HTML links
                    var decodedError = System.Web.HttpUtility.HtmlDecode(errorText);
                    stringBuilder.Append($"<span class=\"err\">{decodedError}</span>");
                }
                else if (lineText.Contains("<a href=\"#0\" data-text=\"") || lineText.StartsWith("Error in"))
                {
                    // Line contains error HTML with data-text links - don't apply syntax highlighting
                    // The HTML tags are NOT encoded in the raw text from MacroParser
                    stringBuilder.Append($"<span class=\"err\">{lineText}</span>");
                }
                else
                {
                    stringBuilder.Append(HighlightLine(lineText, tokensByLine, l));
                }
                stringBuilder.AppendLine("</p>");
            }

            stringBuilder.AppendLine("</div>");

            // Add error summary
            if (errors.Count != 0)
            {
                stringBuilder.AppendLine($"<div class=\"errorHeader\">Found <b>{errors.Count}</b> errors in modules and macros:");
                var count = 0;
                while (errors.Count != 0 && ++count < 20)
                {
                    var errorLine = errors.Dequeue();
                    stringBuilder.Append($" <span class=\"roundBox\" data-line=\"{errorLine}\">{errorLine}</span>");
                }
                if (errors.Count > 0)
                    stringBuilder.Append(" ...");

                stringBuilder.AppendLine("</div>");
                stringBuilder.AppendLine("<style>body {padding-top:1.1em;} .code p {margin:0; line-height:1.55em;}</style>");
            }
            else
            {
                stringBuilder.AppendLine("<style>.code p {margin:0; line-height:1.55em;}</style>");
            }

            return stringBuilder.ToString();
        }

        // Names match the frontend's SEMANTIC_TOKEN_TYPES, so all three views share one palette.
        private static readonly string[] TokenClasses = BuildTokenClasses();

        private static string[] BuildTokenClasses()
        {
            var types = Enum.GetValues<TokenType>();
            var classes = new string[types.Max(t => (int)t) + 1];
            foreach (var t in types)
            {
                var name = t.ToString();
                classes[(int)t] = char.ToLowerInvariant(name[0]) + name[1..];
            }
            classes[(int)TokenType.JavaScript] = "javascript";
            return classes;
        }

        /// <summary>Falls back to no highlighting rather than failing an already-failing parse.</summary>
        private static Dictionary<int, List<Token>> TokenizeListing(string[] lineTexts)
        {
            try
            {
                return new CalcpadTokenizer().Tokenize(string.Join('\n', lineTexts)).TokensByLine;
            }
            catch (Exception ex)
            {
                FileLogger.LogWarning("Tokenizing the unwrapped listing failed", ex.Message);
                return [];
            }
        }

        /// <summary>Slices the source line, not token.Text, so normalized glyphs list as written.</summary>
        private static string HighlightLine(string line, Dictionary<int, List<Token>> tokensByLine, int lineIndex)
        {
            if (string.IsNullOrEmpty(line) || !tokensByLine.TryGetValue(lineIndex, out var tokens))
                return System.Web.HttpUtility.HtmlEncode(line);

            var result = new System.Text.StringBuilder(line.Length * 2);
            var pos = 0;
            foreach (var token in tokens)
            {
                var end = Math.Min(token.Column + token.Length, line.Length);
                if (token.Type == TokenType.None || token.Column < pos || end <= token.Column)
                    continue;

                if (token.Column > pos)
                    result.Append(System.Web.HttpUtility.HtmlEncode(line[pos..token.Column]));

                result.Append("<span class=\"")
                    .Append(TokenClasses[(int)token.Type])
                    .Append("\">")
                    .Append(System.Web.HttpUtility.HtmlEncode(line[token.Column..end]))
                    .Append("</span>");
                pos = end;
            }
            if (pos < line.Length)
                result.Append(System.Web.HttpUtility.HtmlEncode(line[pos..]));

            return result.ToString();
        }

        private static string LoadHtmlTemplate()
        {
            try
            {
                // First try to read from embedded resource (for single-file deployments)
                var assembly = System.Reflection.Assembly.GetExecutingAssembly();
                var resourceName = "Calcpad.Server.template.html";

                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    var template = reader.ReadToEnd();
                    FileLogger.LogVerbose("Loaded HTML template from embedded resource");
                    return template;
                }

                // Fallback to file system (for development and non-single-file deployments)
                var templatePath = Path.Combine(AppContext.BaseDirectory, "template.html");
                if (File.Exists(templatePath))
                {
                    var template = File.ReadAllText(templatePath);
                    FileLogger.LogVerbose("Loaded HTML template from file system", templatePath);
                    return template;
                }

                throw new FileNotFoundException($"Template file not found at {templatePath}");
            }
            catch (Exception ex)
            {
                FileLogger.LogError("Failed to load HTML template, using fallback", ex);
                return GetFallbackTemplate();
            }
        }

        private static string GetFallbackTemplate()
        {
            return @"<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>Calcpad Calculation</title>
    <style>
        body { font-family: Arial, sans-serif; margin: 20px; line-height: 1.6; }
        .math { font-family: 'Times New Roman', serif; }
        .error { color: red; }
        table { border-collapse: collapse; margin: 10px 0; }
        td, th { padding: 5px 10px; border: 1px solid #ccc; }
        .center { text-align: center; }
    </style>
</head>
<body>
    {{CONTENT}}
</body>
</html>";
        }

        private string WrapHtmlResult(string htmlContent, string theme = "light", bool enableUi = false)
        {
            // Use the comprehensive HTML template with theme support
            var themeClass = theme.ToLower() == "dark" ? " class=\"dark-theme\"" : "";
            var templateWithTheme = _htmlTemplate.Replace("<body>", $"<body{themeClass}>");

            // Register @font-face rules for fonts referenced by name in the
            // template CSS (e.g. Jost*), so they don't depend on OS installation.
            var headMarkup = BundledFonts.GetFontFaceStyleTag();

            // The datagrid libraries are large, so they only go in when a grid is
            // actually present. jspreadsheet has to be defined before the event
            // script runs, hence <head> rather than alongside it.
            if (enableUi && htmlContent.Contains("calcpad-ui-datagrid", StringComparison.Ordinal))
                headMarkup += BundledUiAssets.GetHeadMarkup();

            if (!string.IsNullOrEmpty(headMarkup))
            {
                var headCloseIdx = templateWithTheme.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (headCloseIdx >= 0)
                    templateWithTheme = templateWithTheme.Insert(headCloseIdx, headMarkup);
            }

            // Report and print output carry no controls, so they get no event script.
            if (enableUi)
            {
                var bodyCloseIdx = templateWithTheme.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                if (bodyCloseIdx >= 0)
                    templateWithTheme = templateWithTheme.Insert(bodyCloseIdx, UiPreviewScript.GetScriptTag());
            }

            return templateWithTheme.Replace("{{CONTENT}}", htmlContent);
        }

        private static void TryDeleteFile(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
    }
}
