#nullable enable
using System.Globalization;
using Calcpad.Server.Services;

namespace Calcpad.Tests.Server
{
    public class PdfGeneratorHelperTests
    {
        [Theory]
        [InlineData("72pt", 72)]
        [InlineData("6PC", 72)]
        [InlineData("1in", 72)]
        [InlineData("2.54cm", 72)]
        [InlineData("25.4mm", 72)]
        [InlineData("96px", 72)]
        public void LengthToPoints_ConvertsEveryUnit(string value, double points) =>
            Assert.Equal(points, PdfGeneratorService.LengthToPoints(value)!.Value, 6);

        [Theory]
        [InlineData(null)]
        [InlineData("2")]
        [InlineData("-1pt")]
        [InlineData("2 cm")]
        public void LengthToPoints_RejectsNonLengths(string? value) =>
            Assert.Null(PdfGeneratorService.LengthToPoints(value));

        [Theory]
        [InlineData("36pt", "0.5in")]
        [InlineData("6PC", "1in")]
        [InlineData("2cm", "2cm")]
        [InlineData("0.5in", "0.5in")]
        [InlineData("96", "96")]
        [InlineData("2 pt", "2 pt")]
        public void PrintLength_ConvertsOnlyPtAndPc(string value, string expected) =>
            Assert.Equal(expected, PdfGeneratorService.PrintLength(value));

        [Theory]
        [InlineData("1in", 72)]
        [InlineData("96", 72)]
        [InlineData(" 1 in", 72)]
        [InlineData("1cm", 28.3464567)]
        [InlineData("1 cm", 28.35)]
        [InlineData(null, 36)]
        [InlineData("wide", 36)]
        public void PageMarginPoints_ReadsLooseValues(string? value, double points) =>
            Assert.Equal(points, PdfGeneratorService.PageMarginPoints(value, "0.5in"), 6);

        [Theory]
        [InlineData("short", "short")]
        [InlineData("abcdefghijklmnop", "abcdefghi\u2026")]
        [InlineData("abcdefgh ijklmnop", "abcdefgh\u2026")]
        [InlineData("abcdefgh\U0001F600ijk", "abcdefgh\u2026")]
        public void FitText_ShortensWithAnEllipsis(string text, string expected) =>
            Assert.Equal(expected, PdfGeneratorService.FitText(text, 10, s => s.Length));

        [Fact]
        public void FitText_MeasuresALongTitleFewTimes()
        {
            var calls = 0;
            PdfGeneratorService.FitText(new string('a', 100_000), 50, s => { calls++; return s.Length; });

            Assert.InRange(calls, 1, 20);
        }

        [Theory]
        [InlineData("landscape", true)]
        [InlineData("Landscape", true)]
        [InlineData("LANDSCAPE", true)]
        [InlineData("Portrait", false)]
        [InlineData(null, false)]
        public void IsLandscape_IgnoresCase(string? orientation, bool expected) =>
            Assert.Equal(expected, PdfGeneratorService.IsLandscape(orientation));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("x")]
        [InlineData("'open")]
        public void FormatTimestamp_FallsBackToDefault(string? format)
        {
            var time = new DateTime(2026, 3, 4, 13, 5, 0);

            Assert.Equal(time.ToString("g", CultureInfo.CurrentCulture), PdfGeneratorService.FormatTimestamp(time, format));
        }

        [Fact]
        public void FormatTimestamp_KeepsAValidFormat() =>
            Assert.Equal("2026", PdfGeneratorService.FormatTimestamp(new DateTime(2026, 3, 4), "yyyy"));
    }
}
