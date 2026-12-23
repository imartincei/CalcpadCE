using System.Collections.Generic;
using System.Linq;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests.Highlighter
{
    /// <summary>
    /// The <c>pdf</c> object of a metadata comment, and the metadata-comment checks that
    /// share its code path: recognized keys, region markers, and multi-line payloads.
    /// </summary>
    public class PdfMetadataHighlighterTests
    {
        private static LinterResult Lint(string content)
        {
            var staged = new ContentResolver().GetStagedContent(content);
            var ignore = new LintIgnoreRegionParser().ExtractRegions(content);
            return new CalcpadLinter().Lint(staged, ignore);
        }

        [Fact]
        public void PdfSettings_Valid_ReportsNothing()
        {
            var result = Lint(
                "'<!--{\"pdf\":{\"format\":\"A4\",\"orientation\":\"landscape\",\"marginTop\":\"2cm\",\"showDate\":false}}-->\nx = 1");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3414");
            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3412");
        }

        [Fact]
        public void PdfSettings_UnknownKey_WarnsCpd3414()
        {
            // 'author' is a real PdfOptions field but is deliberately not offered yet,
            // so a document naming it should be told rather than silently ignored.
            var result = Lint("'<!--{\"pdf\":{\"author\":\"Me\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414");
        }

        [Fact]
        public void PdfSettings_UnknownPaperFormat_WarnsCpd3414()
        {
            var result = Lint("'<!--{\"pdf\":{\"format\":\"A9\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414" && d.Message.Contains("format"));
        }

        [Fact]
        public void PdfSettings_UnitlessMargin_WarnsCpd3414()
        {
            var result = Lint("'<!--{\"pdf\":{\"marginTop\":\"2 centimetres\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414" && d.Message.Contains("marginTop"));
        }

        [Fact]
        public void PdfSettings_BareNumberMargin_WarnsCpd3414()
        {
            // Puppeteer reads a unitless margin as pixels, which is never the intent.
            var result = Lint("'<!--{\"pdf\":{\"marginLeft\":\"2\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414" && d.Message.Contains("marginLeft"));
        }

        [Fact]
        public void PdfSettings_WrongValueType_WarnsCpd3414()
        {
            var result = Lint("'<!--{\"pdf\":{\"showDate\":\"yes\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414");
        }

        [Fact]
        public void PdfSettings_NotAnObject_WarnsCpd3414()
        {
            var result = Lint("'<!--{\"pdf\":5}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414");
        }

        [Fact]
        public void MetadataComment_MalformedJson_WarnsCpd3412()
        {
            var result = Lint("'<!--{\"pdf\":{bad}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412");
        }

        [Fact]
        public void MetadataComment_UnknownTopLevelKey_WarnsCpd3412()
        {
            var result = Lint("'<!--{\"nonsense\":1}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("nonsense"));
        }

        [Fact]
        public void MetadataComment_PlainProseComment_ReportsNothing()
        {
            // A non-JSON HTML comment is not metadata; flagging it would light up
            // every ordinary commented-out block of markup.
            var result = Lint("'<!-- a note to self -->\nx = 1");

            Assert.DoesNotContain(result.Diagnostics, d =>
                d.Code == "CPD-3412" || d.Code == "CPD-3414" || d.Code == "CPD-3411");
        }

        [Fact]
        public void LintIgnore_UnknownCode_WarnsCpd3412()
        {
            var result = Lint("'<!--{\"LintIgnore\":[\"CPD-9999\"]}-->\nx = 1\n'<!--{\"EndLintIgnore\":[]}-->");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("CPD-9999"));
        }

        [Fact]
        public void LintIgnore_KnownCode_ReportsNothing()
        {
            var result = Lint("'<!--{\"LintIgnore\":[\"CPD-3301\"]}-->\nx = 1\n'<!--{\"EndLintIgnore\":[]}-->");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3412");
        }

        [Fact]
        public void LintIgnore_NotAnArray_WarnsCpd3412()
        {
            var result = Lint("'<!--{\"LintIgnore\":\"CPD-3301\"}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("LintIgnore"));
        }

        [Fact]
        public void UiOverrides_SavedValues_ReportNothing()
        {
            var result = Lint("'<!--{\"uiOverrides\":{\"L:1\":\"8\",\"v:1\":\"[4; 5; 6]\",\"y:1:2\":\"5\"}}-->\n#UI L = 4");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3412");
        }

        [Fact]
        public void UiOverrides_NotAnObject_WarnsCpd3412()
        {
            var result = Lint("x = 1\n'<!--{\"uiOverrides\":[\"L:1\"]}-->");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("uiOverrides"));
        }

        [Fact]
        public void UiOverrides_NonStringValue_WarnsCpd3412()
        {
            // The host writes every entered value as a string; a bare number here would
            // come back as a value the form can't round-trip.
            var result = Lint("x = 1\n'<!--{\"uiOverrides\":{\"L:1\":8}}-->");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("L:1"));
        }

        [Fact]
        public void UiOverrides_NotAtEnd_WarnsCpd3416()
        {
            // The host keeps 'uiOverrides' at the end of the file, not above the #UI line it targets.
            var result = Lint("#UI L = 4\n'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI q = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3416");
        }

        [Fact]
        public void UiOverrides_AtEnd_DoesNotWarnCpd3416()
        {
            var result = Lint("#UI L = 4\n'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3416");
        }

        [Fact]
        public void UiOverrides_AboveFileInfo_DoesNotWarnCpd3416()
        {
            var result = Lint("#UI L = 4\n'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n'<!--{\"fileInfo\":{\"title\":\"Beam\"}}-->");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3416" || d.Code == "CPD-3421");
        }

        [Fact]
        public void FileInfo_AboveUiOverrides_WarnsCpd3421()
        {
            var result = Lint("#UI L = 4\n'<!--{\"fileInfo\":{\"title\":\"Beam\"}}-->\n'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3421");
            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3416");
        }

        [Fact]
        public void UiOverrides_AboveContent_WarnsCpd3416()
        {
            var result = Lint("x = 1\n'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI L = 4");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3416");
        }

        [Fact]
        public void FileInfo_OnLastLine_ReportsNothing()
        {
            var result = Lint("x = 1\n'<!--{\"fileInfo\":{\"title\":\"Beam\",\"author\":\"jsmith\"}}-->\n\n");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3421" || d.Code == "CPD-3412");
        }

        [Fact]
        public void FileInfo_NotOnLastLine_WarnsCpd3421()
        {
            var result = Lint("'<!--{\"fileInfo\":{\"title\":\"Beam\"}}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3421");
        }

        [Fact]
        public void FileInfo_NonStringValue_WarnsCpd3412()
        {
            var result = Lint("x = 1\n'<!--{\"fileInfo\":{\"title\":3}}-->");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3412" && d.Message.Contains("title"));
        }

        [Fact]
        public void UiOverrides_Duplicate_WarnsCpd3417ForTheSecondOne()
        {
            // Only the first 'uiOverrides' comment in a file is ever read back, so a second
            // one - e.g. from a merge or a stray copy-paste - would otherwise fail silently.
            var result = Lint(
                "'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI L = 4\n'<!--{\"uiOverrides\":{\"q:1\":\"2\"}}-->\n#UI q = 1");

            var duplicateWarnings = result.Diagnostics.Where(d => d.Code == "CPD-3417").ToList();
            Assert.Single(duplicateWarnings);
            Assert.Equal(2, duplicateWarnings[0].Line);
        }

        [Fact]
        public void UiOverrides_SharingCommentWithAnotherKey_WarnsCpd3418()
        {
            // The Properties tab and the host's save/restore both rewrite this comment by
            // position, so mixing 'uiOverrides' with another key makes the result unpredictable.
            var result = Lint("'<!--{\"desc\":\"Beam span\",\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI L = 4");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3418");
        }

        [Fact]
        public void UiOverrides_Alone_DoesNotWarnCpd3418()
        {
            var result = Lint("'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI L = 4");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3418");
        }

        [Fact]
        public void UiOverrides_Single_DoesNotWarnCpd3417()
        {
            var result = Lint("'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI L = 4");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3417");
        }

        [Fact]
        public void UiOverrides_FromInclude_ReportsNothing()
        {
            // A comment only reached through #include never applies, so it isn't flagged as misplaced.
            var dir = System.IO.Directory.CreateTempSubdirectory("uioverrides-include-");
            try
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir.FullName, "sub.cpd"),
                    "'<!--{\"uiOverrides\":{\"L:1\":\"8\"}}-->\n#UI q = 1");
                var content = "#UI L = 4\n#include sub.cpd\n";

                var staged = new ContentResolver().GetStagedContent(content,
                    sourceFilePath: System.IO.Path.Combine(dir.FullName, "main.cpd"));
                var ignore = new LintIgnoreRegionParser().ExtractRegions(content);
                var result = new CalcpadLinter().Lint(staged, ignore);

                Assert.DoesNotContain(result.Diagnostics, d =>
                    d.Code == "CPD-3416" || d.Code == "CPD-3417" || d.Code == "CPD-3418" || d.Code == "CPD-3412");
            }
            finally
            {
                dir.Delete(true);
            }
        }

        [Fact]
        public void PdfSettings_SpanningLines_IsValidatedNotSkipped()
        {
            // A `_`-continued comment used to be invisible to this validator, which read
            // one token at a time; the payload below has to be judged as a whole.
            var result = Lint(
                "'<!--{\"pdf\":{\"format\":\"A9\"}, _\n\"documentTitle\":\"Beam\"}-->\nx = 1");

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414");
        }

        [Fact]
        public void PdfSettings_SpanningLines_ValidPayloadReportsNothing()
        {
            // The companion to the case above: the halves must be rejoined into valid
            // JSON, not reported as malformed for ending mid-object.
            var result = Lint(
                "'<!--{\"pdf\":{\"format\":\"A4\"}, _\n\"desc\":\"Beam check\"}-->\nx = 1");

            Assert.DoesNotContain(result.Diagnostics, d =>
                d.Code == "CPD-3412" || d.Code == "CPD-3414");
        }

        [Fact]
        public void MetadataComment_AboveDefinition_KeepsDescAndPdfTogether()
        {
            var result = Lint(
                "'<!--{\"desc\":\"Area\",\"returnType\":\"value\",\"pdf\":{\"format\":\"A4\"}}-->\nA(b; h) = b*h");

            Assert.DoesNotContain(result.Diagnostics, d =>
                d.Code == "CPD-3411" || d.Code == "CPD-3412" || d.Code == "CPD-3414");
        }

        [Fact]
        public void MetadataComment_ArrowInParamDesc_ReportsNothing()
        {
            // "1->W" is ordinary prose, not a comment terminator; only "-->" closes.
            var result = Lint(
                "'<!--{\"desc\":\"Base plate\",\"paramTypes\":[\"value\"], _\n" +
                "\"paramDesc\":[\"Shape: 1->W Section, 2->Rect HSS, 3->Round HSS\"]}-->\nA(b) = b");

            Assert.DoesNotContain(result.Diagnostics, d =>
                d.Code == "CPD-3411" || d.Code == "CPD-3412");
        }

        private static LinterResult LintPdf(string pdf) => Lint("'<!--{\"pdf\":" + pdf + "}-->\nx = 1");

        [Fact]
        public void PdfBands_Valid_ReportsNothing()
        {
            var result = LintPdf(
                "{\"properties\":{\"client\":\"ACME\",\"job No.\":7},\"header\":{\"style\":\"a b\",\"paddingTop\":\"20pt\"," +
                "\"items\":[{\"text\":\"{{ Client }} {{job No.}} {{date:HH:mm}}\",\"wrap\":true,\"maxWidth\":\"50%\"}," +
                "{\"text\":\"D\",\"position\":\"absolute\",\"x\":\"50%\",\"y\":\"1in\",\"align\":\"center\"}]},\"footer\":{\"items\":[]}}");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3414" || d.Code == "CPD-3412");
        }

        [Theory]
        [InlineData("{\"header\":5}", "'header' must be an object")]
        [InlineData("{\"header\":{\"colour\":1}}", "'header.colour' is not a recognized")]
        [InlineData("{\"footer\":{\"items\":{}}}", "'footer.items' must be an array")]
        [InlineData("{\"header\":{\"paddingTop\":\"5%\"}}", "'header.paddingTop'")]
        [InlineData("{\"header\":{\"marginTop\":\"5pt\"}}", "'header.marginTop' is not a recognized")]
        [InlineData("{\"header\":{\"style\":\"1x\"}}", "'header.style'")]
        [InlineData("{\"header\":{\"items\":[{\"x\":\"-1pt\"}]}}", "'header.items[0].x'")]
        [InlineData("{\"header\":{\"items\":[{\"position\":\"absolute\",\"x\":\"1pt\"}]}}", "'header.items[0].y' is required")]
        [InlineData("{\"header\":{\"items\":[{},{\"position\":\"top\"}]}}", "'header.items[1].position'")]
        [InlineData("{\"header\":{\"items\":[{\"wrap\":\"yes\"}]}}", "'header.items[0].wrap'")]
        [InlineData("{\"header\":{\"items\":[{\"size\":1}]}}", "'header.items[0].size' is not a recognized")]
        [InlineData("{\"footer\":{\"items\":[{\"text\":\"{{nope}}\"}]}}", "unknown field '{{nope}}'")]
        [InlineData("{\"properties\":{\"Title\":\"x\"}}", "'properties.Title' is a reserved")]
        [InlineData("{\"properties\":{\"a:b\":\"x\"}}", "'properties.a:b' is not a valid name")]
        [InlineData("{\"properties\":{\"a\":[1]}}", "'properties.a' must be")]
        public void PdfBands_Problems_NameThePath(string pdf, string expected)
        {
            var result = LintPdf(pdf);

            Assert.Contains(result.Diagnostics, d => d.Code == "CPD-3414" && d.Message.Contains(expected));
        }

        [Fact]
        public void PdfBands_PropertiesFromAnyPdfComment_AreKnownFields()
        {
            var result = Lint(
                "'<!--{\"pdf\":{\"header\":{\"items\":[{\"text\":\"{{client}}\"}]}}}-->\n" +
                "x = 1\n'<!--{\"pdf\":{\"properties\":{\"Client\":\"ACME\"}}}-->");

            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "CPD-3414");
        }
    }
}
