using System.Globalization;
using System.Text.Json;
using Calcpad.Highlighter.HtmlComment;
using Calcpad.Server.Services;

namespace Calcpad.Tests.Server
{
    public class PdfHeaderFooterHtmlTests : IDisposable
    {
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

        public PdfHeaderFooterHtmlTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        public void Dispose() => CultureInfo.CurrentCulture = _culture;

        private static readonly DateTime Now = new(2026, 3, 4, 13, 5, 0);
        private static readonly PdfPageSize[] TwoPages = { new(612, 792), new(612, 792) };

        // Bound the way a /pdf request is.
        private static PdfSettingsDto Options(string json) =>
            JsonSerializer.Deserialize<PdfSettingsDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        private static string Expand(string text, string json = "{}") =>
            PdfHeaderFooterHtml.Substitute(text, Options(json), 2, 5, Now);

        private static string Body(string header, string extra = "") =>
            PdfHeaderFooterHtml.Build(Options($"{{\"header\":{header}{extra}}}"), TwoPages, Now).Body;

        [Fact]
        public void Fields_AreReplaced_IgnoringCaseAndSpaces() =>
            Assert.Equal("Page 2 of 5 - ACME 7 true", Expand(
                "Page {{ PAGE }} of {{pages}} - {{Client}} {{n}} {{b}}",
                "{\"properties\":{\"client\":\"ACME\",\"n\":7,\"b\":true}}"));

        [Fact]
        public void Fields_ReservedAndAbsentIsEmpty_UnknownIsAsTyped() =>
            Assert.Equal("[][{{ nope }}][{{x:yy}}]", Expand("[{{author}}][{{ nope }}][{{x:yy}}]"));

        [Fact]
        public void Fields_AreNotExpandedTwice() =>
            Assert.Equal("{{page}}", Expand("{{a}}", "{\"properties\":{\"a\":\"{{page}}\"}}"));

        [Fact]
        public void Properties_LaterNameWinsAcrossCase() =>
            Assert.Equal("2", Expand("{{a}}", "{\"properties\":{\"a\":\"1\",\"A\":\"2\"}}"));

        [Fact]
        public void Date_UsesOwnFormatThenDateTimeFormat()
        {
            Assert.Equal("2026-03-04 13:05 2026", Expand("{{date:yyyy-MM-dd HH:mm}} {{date}}", "{\"dateTimeFormat\":\"yyyy\"}"));
            Assert.Equal(Now.ToString("g"), Expand("{{date}}"));
        }

        [Fact]
        public void Date_InvalidFormatFallsBack()
        {
            Assert.Equal("2026", Expand("{{date:Q}}", "{\"dateTimeFormat\":\"yyyy\"}"));
            Assert.Equal(Now.ToString("g"), Expand("{{date:Q}}", "{\"dateTimeFormat\":\"Q\"}"));
        }

        [Fact]
        public void Date_FollowsTheCurrentCultureLikeTheBuiltInDate()
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal("04.03.2026", Expand("{{date:dd/MM/yyyy}}"));
        }

        [Fact]
        public void DateFields_IsoIsFormatted_OtherTextIsKept()
        {
            const string json = "{\"dateTimeFormat\":\"dd/MM/yyyy\",\"properties\":{\"createdAt\":\"2026-01-05T10:00:00\",\"reviewedAt\":\"last week\",\"due\":\"2026-01-05\"}}";
            Assert.Equal("05/01/2026 2026 last week 2026-01-05", Expand("{{createdAt}} {{createdAt:yyyy}} {{reviewedAt}} {{due}}", json));
        }

        [Fact]
        public void Text_ValuesAndClasses_AreEscaped()
        {
            var body = Body("{\"style\":\"ok \\\"><b> 2bad\",\"items\":[{\"text\":\"<i>{{v}}</i>\",\"style\":\"a b\"}]}",
                ",\"properties\":{\"v\":\"<script>&\"}");

            Assert.Contains("&lt;i&gt;&lt;script&gt;&amp;&lt;/i&gt;", body);
            Assert.Contains("class=\"cpd-pdf-header ok\"", body);
            Assert.Contains("class=\"cpd-pdf-item a b\"", body);
            Assert.DoesNotContain("<script>", body);
        }

        [Fact]
        public void Slots_GroupInOrder_AndMiddleGetsEqualSides()
        {
            var body = Body("{\"items\":[{\"text\":\"R\",\"position\":\"right\"},{\"text\":\"L1\"},{\"text\":\"M\",\"position\":\"Middle\"},{\"text\":\"L2\",\"position\":\"left\"}]}");

            Assert.Contains("minmax(0,1fr) fit-content(50%) minmax(0,1fr)", body);
            Assert.True(body.IndexOf(">L1<") < body.IndexOf(">L2<"));
            Assert.True(body.IndexOf(">L2<") < body.IndexOf(">M<"));
            Assert.True(body.IndexOf(">M<") < body.IndexOf(">R<"));
        }

        [Theory]
        [InlineData("left", null)]
        [InlineData("center", "translate:-50% 0;")]
        [InlineData("right", "translate:-100% 0;")]
        public void Absolute_AlignPicksTheEdgeAtX(string align, string translate)
        {
            var body = Body($"{{\"items\":[{{\"text\":\"A\",\"position\":\"absolute\",\"x\":\"50%\",\"y\":\"0.3in\",\"align\":\"{align}\"}}]}}");

            Assert.Contains("position:absolute;left:50%;top:0.3in;", body);
            if (translate is null)
                Assert.DoesNotContain("translate:", body);
            else
                Assert.Contains(translate, body);
        }

        [Fact]
        public void Lengths_InvalidOnesAreIgnored()
        {
            var body = Body("{\"paddingTop\":\"1in;color:red\",\"paddingLeft\":\"-2pt\",\"paddingRight\":\"30pt\",\"items\":[{\"text\":\"A\",\"position\":\"absolute\",\"x\":\"5\"}]}");

            Assert.DoesNotContain("color:red", body);
            Assert.DoesNotContain("padding-left", body);
            Assert.Contains("padding-right:30pt;", body);
            Assert.Contains("left:0;top:0;", body);
        }

        [Fact]
        public void Wrap_AndMaxWidth()
        {
            var body = Body("{\"items\":[{\"text\":\"a\\nb\",\"wrap\":false,\"maxWidth\":\"1in\"},{\"text\":\"c\",\"maxWidth\":\"40%\"},{\"text\":\"d\",\"position\":\"absolute\",\"maxWidth\":\"40%\"}]}");

            Assert.Contains("white-space:pre;max-width:none;\">a\nb<", body);
            Assert.Contains("max-width:40cqw;\">c<", body);
            Assert.Contains("max-width:40%;\">d<", body);
        }

        [Fact]
        public void Pages_OnePerReportPage_NumberedAndSized()
        {
            var overlay = PdfHeaderFooterHtml.Build(
                Options("{\"footer\":{\"items\":[{\"text\":\"{{page}}/{{pages}}\"}]}}"),
                new PdfPageSize[] { new(594.96, 841.92), new(841.92, 594.96) }, Now);

            Assert.Contains(">1/2<", overlay.Body);
            Assert.Contains(">2/2<", overlay.Body);
            Assert.Contains("@page{size:594.96pt 841.92pt;margin:0}", overlay.Css);
            Assert.Contains("@page cpd1{size:841.92pt 594.96pt;margin:0}", overlay.Css);
            Assert.DoesNotContain("cpd-pdf-header", overlay.Body);
        }

        [Fact]
        public void PageMargins_PlaceTheBands_AndInvalidOnesUseDefaults()
        {
            var css = PdfHeaderFooterHtml.Build(
                Options("{\"marginTop\":\"2cm\",\"marginLeft\":\"3pc\",\"marginRight\":\"1in;}\",\"header\":{\"items\":[]}}"),
                TwoPages, Now).Css;

            Assert.Contains(".cpd-pdf-region{padding:0 36pt 0 36pt!important}", css);
            Assert.Contains(".cpd-pdf-header{min-height:56.6929pt!important}", css);
            Assert.Contains(".cpd-pdf-footer{min-height:54pt!important}", css);
            Assert.DoesNotContain("1in;}", css);
        }

        [Theory]
        [InlineData("0", 0)]
        [InlineData("36", 27)]
        [InlineData(" 36 ", 27)]
        [InlineData("36 px", 27)]
        [InlineData("1in", 72)]
        [InlineData("1 in", 72)]
        [InlineData(" 1IN", 72)]
        [InlineData("+1in", 72)]
        [InlineData("2 cm", 56.7)]
        [InlineData("10 Mm", 28.35)]
        [InlineData("+4px", 3)]
        [InlineData("1in ", 36)]
        [InlineData("1 pc", 36)]
        [InlineData(null, 36)]
        [InlineData("-5", 36)]
        [InlineData("wide", 36)]
        public void PageMargin_BareNumberIsPx(string value, double points) =>
            Assert.Equal(points, PdfGeneratorService.PageMarginPoints(value, "0.5in"), 6);

        [Fact]
        public void DefaultPadding_BeatsElementSelectors_AndBoxesStayLeftToRight()
        {
            var css = PdfHeaderFooterHtml.Build(Options("{\"header\":{\"items\":[]}}"), TwoPages, Now).Css;

            Assert.Contains("div:where(.cpd-pdf-header){padding:20pt 0 0}", css);
            Assert.Contains("div:where(.cpd-pdf-footer){padding:0 0 20pt}", css);
            Assert.Contains("direction:ltr!important", css);
        }

        [Theory]
        [InlineData("short", 10, "short")]
        [InlineData("abcdefghij", 5, "abcd\u2026")]
        [InlineData("ab cdefghij", 4, "ab\u2026")]
        [InlineData("abc", 0, "")]
        [InlineData("\U0001F600\U0001F600\U0001F600", 4, "\U0001F600\u2026")]
        public void FitText_ShortensWithAnEllipsis(string text, int width, string expected) =>
            Assert.Equal(expected, PdfGeneratorService.FitText(text, width, s => s.Length));

        [Fact]
        public void FitText_MeasuresFewTimes()
        {
            var calls = 0;
            PdfGeneratorService.FitText(new string('a', 10_000), 50, s => { calls++; return s.Length; });

            Assert.InRange(calls, 1, 20);
        }

        [Theory]
        [InlineData("72pt", "1in")]
        [InlineData("6PC", "1in")]
        [InlineData(".5pt", "0.006944in")]
        [InlineData(".5in", ".5in")]
        [InlineData("2CM", "2CM")]
        [InlineData("96px", "96px")]
        [InlineData("wide", "wide")]
        public void PrintLength_ConvertsOnlyPointsAndPicas(string value, string expected) =>
            Assert.Equal(expected, PdfGeneratorService.PrintLength(value));

        [Theory]
        [InlineData("1in", 72.0)]
        [InlineData("2.54CM", 72.0)]
        [InlineData("25.4mm", 72.0)]
        [InlineData("96px", 72.0)]
        [InlineData("6pc", 72.0)]
        [InlineData(".5pt", 0.5)]
        [InlineData("72", null)]
        [InlineData("-1pt", null)]
        [InlineData(null, null)]
        public void LengthToPoints_ConvertsEveryUnit(string value, double? expected)
        {
            var points = PdfGeneratorService.LengthToPoints(value);

            if (expected is null)
                Assert.Null(points);
            else
                Assert.Equal(expected.Value, points!.Value, 6);
        }

        [Theory]
        [InlineData("both", 1)]
        [InlineData("footer", 0)]
        [InlineData("none", 0)]
        public void SeparatorLine_FollowsHeaderFooterLines(string mode, int expected)
        {
            var overlay = PdfHeaderFooterHtml.Build(
                Options($"{{\"headerFooterLines\":\"{mode}\",\"lineColor\":\"#ff0000\",\"header\":{{\"items\":[]}}}}"),
                new[] { TwoPages[0] }, Now);

            Assert.Equal(expected, overlay.Body.Split("class=\"cpd-pdf-line ").Length - 1);
            Assert.Contains("#ff0000", overlay.Css);
        }

        [Theory]
        [InlineData("{}", false)]
        [InlineData("{\"header\":{\"paddingTop\":\"1in\",\"style\":\"x\"}}", false)]
        [InlineData("{\"header\":5,\"footer\":\"x\",\"properties\":[1]}", false)]
        [InlineData("{\"header\":{\"items\":\"no\"},\"footer\":null}", false)]
        [InlineData("{\"header\":{\"items\":[]}}", true)]
        [InlineData("{\"footer\":{\"items\":[5,{\"wrap\":\"yes\",\"text\":3}]}}", true)]
        public void CustomBand_NeedsAnItemsArray_AndBindingNeverThrows(string json, bool custom) =>
            Assert.Equal(custom, PdfHeaderFooterHtml.HasCustomBand(Options(json)));
    }
}
