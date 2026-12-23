using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Calcpad.Highlighter.HtmlComment;
using Calcpad.Highlighter.Linter.Constants;
using Calcpad.Highlighter.Linter.Helpers;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Highlighter.Linter.Validators.Stage3
{
    /// <summary>
    /// Validates metadata comments ('<!--{...}-->): the JSON itself, its recognized
    /// keys, the paramTypes/returnType vocabulary, the LintIgnore region markers, and the
    /// nested <c>pdf</c> object of PDF export settings.
    /// <para>
    /// Blocks come from <see cref="HtmlCommentParser"/> rather than from individual
    /// tokens, so a comment continued across lines with <c>_</c> is validated as one
    /// payload instead of being skipped.
    /// </para>
    /// </summary>
    public class HtmlCommentValidator
    {
        private const string Code = "CPD-3412";
        private const string TypeCode = "CPD-3411";
        private const string PdfCode = "CPD-3414";
        private const string MisplacedUiOverridesCode = "CPD-3416";
        private const string DuplicateUiOverridesCode = "CPD-3417";
        private const string MixedUiOverridesCode = "CPD-3418";
        private const string MisplacedFileInfoCode = "CPD-3421";

        /// <summary>Recognized top-level keys of a metadata comment.</summary>
        private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
            { "desc", "paramTypes", "paramDesc", "returnType", "LintIgnore", "EndLintIgnore", "pdf", "uiOverrides", "fileInfo" };

        private readonly HtmlCommentParser _parser = new();

        public void Validate(Stage3Context stage3, LinterResult result, TokenizedLineProvider tokenProvider)
        {
            var sawUiOverrides = false;
            var blocks = _parser.Parse(tokenProvider.AllTokens).ToList();
            // The footer: 'fileInfo' closes the file, with 'uiOverrides' directly above it.
            var fileInfoEndLine = LastContentLine(stage3, stage3.Lines.Count);
            var fileInfoFooter = blocks.FirstOrDefault(b => b.EndLine == fileInfoEndLine && HasKey(b, "fileInfo"));
            var uiOverridesEndLine = fileInfoFooter is null ? fileInfoEndLine : LastContentLine(stage3, fileInfoFooter.StartLine);
            // Gathered up front: a comment may use a property that another one defines.
            var pdfProperties = PdfPropertyNames(blocks, tokenProvider);
            foreach (var block in blocks)
            {
                if (block.StartLine >= stage3.Lines.Count || !tokenProvider.IsCpdMode(block.StartLine))
                    continue;

                // A plain prose comment ('<!-- a note -->) is an HTML comment too, and
                // carries no metadata. Only a JSON object is ours to judge.
                if (block.RawJson is null || !block.RawJson.StartsWith("{", StringComparison.Ordinal))
                    continue;

                var reporter = new DirectiveJsonReporter(
                    result, block.StartLine, block.StartColumn, block.EndColumn, Code, "metadata comment");

                if (block.Status != HtmlCommentParseStatus.Success || block.Data is null)
                {
                    reporter.WarnInvalidJson();
                    continue;
                }

                var root = block.Data.Value;
                if (!reporter.RequireObject(root))
                    continue;

                reporter.CheckKnownKeys(root, KnownKeys.Contains, "metadata property");
                ValidateTypes(root, reporter);
                ValidateLintRegions(root, reporter);
                ValidateFileInfo(block, root, stage3, reporter, fileInfoEndLine);
                ValidateUiOverrides(block, root, stage3, reporter, uiOverridesEndLine, ref sawUiOverrides);
                ValidatePdf(root, reporter, pdfProperties);
            }
        }

        private static HashSet<string> PdfPropertyNames(List<HtmlCommentBlock> blocks, TokenizedLineProvider tokenProvider)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in blocks)
            {
                if (!tokenProvider.IsCpdMode(block.StartLine)
                    || block.Data is not { ValueKind: JsonValueKind.Object } root
                    || !root.TryGetProperty("pdf", out var pdf) || pdf.ValueKind != JsonValueKind.Object)
                    continue;

                foreach (var setting in pdf.EnumerateObject())
                {
                    if (!setting.Name.Equals("properties", StringComparison.OrdinalIgnoreCase)
                        || setting.Value.ValueKind != JsonValueKind.Object)
                        continue;

                    foreach (var property in setting.Value.EnumerateObject())
                        names.Add(property.Name);
                }
            }
            return names;
        }

        private static void ValidatePdfFields(PdfBandDto band, HashSet<string> properties, DirectiveJsonReporter reporter)
        {
            foreach (var item in band?.Items ?? new())
            {
                foreach (Match match in PdfFields.Field.Matches(item.Text ?? string.Empty))
                {
                    var name = match.Groups["name"].Value;
                    if (!PdfFields.Reserved.Contains(name) && !properties.Contains(name))
                        reporter.Warn($"'{band.Path}.items[{item.Index}].text' uses the unknown field '{{{{{name}}}}}'");
                }
            }
        }

        /// <summary>Checks returnType and paramTypes are value, vector, matrix, or any.</summary>
        private static void ValidateTypes(JsonElement root, DirectiveJsonReporter reporter)
        {
            var typeReporter = reporter.For(TypeCode, "metadata comment");

            if (root.TryGetProperty("returnType", out var returnProp) && returnProp.ValueKind == JsonValueKind.String)
            {
                var value = returnProp.GetString();
                if (!string.IsNullOrEmpty(value) && !DefinitionMetadata.ValidParamTypes.Contains(value))
                    typeReporter.Warn($"'{value}' is not a valid returnType. Expected value, vector, matrix, or any");
            }

            if (!root.TryGetProperty("paramTypes", out var typesProp) || typesProp.ValueKind != JsonValueKind.Array)
                return;

            foreach (var item in typesProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    continue;

                var value = item.GetString();
                if (!string.IsNullOrEmpty(value) && !DefinitionMetadata.ValidParamTypes.Contains(value))
                    typeReporter.Warn($"'{value}' is not valid. Expected value, vector, matrix, or any");
            }
        }

        /// <summary>
        /// Checks that the region markers list diagnostic codes. A typo here silently
        /// suppresses nothing, so it is worth reporting even though the region parser
        /// itself tolerates it.
        /// </summary>
        private static void ValidateLintRegions(JsonElement root, DirectiveJsonReporter reporter)
        {
            foreach (var name in new[] { "LintIgnore", "EndLintIgnore" })
            {
                if (!root.TryGetProperty(name, out var prop))
                    continue;

                if (prop.ValueKind != JsonValueKind.Array)
                {
                    reporter.Warn($"'{name}' must be an array of diagnostic codes (empty for all)");
                    continue;
                }

                foreach (var item in prop.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        reporter.Warn($"'{name}' must contain diagnostic codes, e.g. \"CPD-3301\"");
                        continue;
                    }

                    var code = item.GetString();
                    if (!ErrorCodes.Descriptions.ContainsKey(code))
                        reporter.Warn($"'{code}' is not a known diagnostic code");
                }
            }
        }

        /// <summary>
        /// Checks the shape of the saved <c>#UI</c> values: an object mapping a control identity to
        /// the expression entered for it, both written as strings. The keys themselves are not
        /// checked - a key may deliberately be broader than any single control, and one left behind
        /// by an edit is not an error.
        /// <para>
        /// The host keeps 'uiOverrides' at the end of the file, directly above the file-info comment,
        /// and moves one found elsewhere there on save, so anything else is flagged here - as
        /// is sharing the comment with another key, since both the Properties tab and the host's
        /// save/restore round-trip rewrite such a comment in place by its position. A comment
        /// reached through #include is skipped entirely, because <c>CalcpadService</c> strips
        /// 'uiOverrides' out of included content before rendering.
        /// </para>
        /// </summary>
        private static void ValidateUiOverrides(HtmlCommentBlock block, JsonElement root, Stage3Context stage3, DirectiveJsonReporter reporter, int expectedEndLine, ref bool sawUiOverrides)
        {
            if (!root.TryGetProperty("uiOverrides", out var overrides))
                return;

            if (IsIncluded(stage3, block.StartLine))
                return;

            if (HasKeyOtherThan(root, "uiOverrides"))
            {
                reporter.For(MixedUiOverridesCode, "metadata comment")
                    .Warn("'uiOverrides' should be the only key in its comment for predictable behavior");
            }

            var wasMisplacedOrDuplicate = false;
            if (block.EndLine != expectedEndLine)
            {
                reporter.For(MisplacedUiOverridesCode, "metadata comment")
                    .Warn("'uiOverrides' belongs at the end of the file, directly above the 'fileInfo' comment - saving moves it there");
                wasMisplacedOrDuplicate = true;
            }

            if (sawUiOverrides)
            {
                reporter.For(DuplicateUiOverridesCode, "metadata comment")
                    .Warn("a second 'uiOverrides' comment is ignored - only the first one in the file is read");
                wasMisplacedOrDuplicate = true;
            }
            sawUiOverrides = true;

            if (wasMisplacedOrDuplicate)
                return;

            if (overrides.ValueKind != JsonValueKind.Object)
            {
                reporter.Warn("'uiOverrides' must be an object of control identities to values, e.g. {\"L:1\": \"8\"}");
                return;
            }

            foreach (var prop in overrides.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                    reporter.Warn($"'uiOverrides' value for '{prop.Name}' must be a string, e.g. \"8\"");
            }
        }

        /// <summary>Checks the document's file info: an object of strings, read only off the last line.</summary>
        private static void ValidateFileInfo(HtmlCommentBlock block, JsonElement root, Stage3Context stage3, DirectiveJsonReporter reporter, int expectedEndLine)
        {
            if (!root.TryGetProperty("fileInfo", out var info))
                return;

            if (IsIncluded(stage3, block.StartLine))
                return;

            if (block.EndLine != expectedEndLine)
            {
                reporter.For(MisplacedFileInfoCode, "metadata comment")
                    .Warn("'fileInfo' has no effect unless its comment is on the last line of the file");
                return;
            }

            if (info.ValueKind != JsonValueKind.Object)
            {
                reporter.Warn("'fileInfo' must be a JSON object");
                return;
            }

            foreach (var prop in info.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                    reporter.Warn($"'fileInfo' value for '{prop.Name}' must be a string");
            }
        }

        private static bool IsIncluded(Stage3Context stage3, int line) =>
            stage3.IncludeMap.TryGetValue(line, out var sourceInfo) && sourceInfo.Source == "include";

        /// <summary>Last non-blank line of the file itself above <paramref name="before"/>, or -1.</summary>
        private static int LastContentLine(Stage3Context stage3, int before)
        {
            for (var i = Math.Min(before, stage3.Lines.Count) - 1; i >= 0; i--)
            {
                if (!string.IsNullOrWhiteSpace(stage3.Lines[i]) && !IsIncluded(stage3, i))
                    return i;
            }
            return -1;
        }

        private static bool HasKey(HtmlCommentBlock block, string key) =>
            block.Status == HtmlCommentParseStatus.Success
            && block.Data is { ValueKind: JsonValueKind.Object } data
            && data.TryGetProperty(key, out _);

        private static bool HasKeyOtherThan(JsonElement root, string key)
        {
            foreach (var prop in root.EnumerateObject())
            {
                if (!prop.NameEquals(key))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Defers to <see cref="PdfSettingsDto"/> for the PDF export settings, so the
        /// linter and the export path judge the payload by the same rules.
        /// </summary>
        private static void ValidatePdf(JsonElement root, DirectiveJsonReporter reporter, HashSet<string> properties)
        {
            if (!root.TryGetProperty("pdf", out var pdf))
                return;

            var pdfReporter = reporter.For(PdfCode, "pdf settings");
            if (!pdfReporter.RequireObject(pdf))
                return;

            pdfReporter.CheckKnownKeys(pdf, PdfSettingsDto.KnownKeys.Contains, "PDF setting");

            PdfSettingsDto dto;
            try
            {
                dto = PdfSettingsDto.Parse(pdf.GetRawText());
            }
            catch (JsonException)
            {
                pdfReporter.Warn("a pdf value has the wrong type");
                return;
            }

            foreach (var error in dto.Validate())
                pdfReporter.Warn(error.Message);

            ValidatePdfFields(dto.Header, properties, pdfReporter);
            ValidatePdfFields(dto.Footer, properties, pdfReporter);
        }
    }
}
