using Calcpad.OpenXml;
using System.Globalization;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Calcpad.Tests
{
    public class EquationOutputTests
    {
        private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        private static ExpressionParser Run(string source, bool formatEquations = true)
        {
            var culture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                var settings = new Settings();
                settings.Math.FormatEquations = formatEquations;
                var parser = new ExpressionParser { Settings = settings };
                parser.Parse(source, true, true);
                return parser;
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        private static string Html(string source) => Run(source).HtmlResult;

        private static XElement LastXml(string source) => XElement.Parse(
            $"<x xmlns:m=\"{M}\" xmlns:w=\"{W}\">{Run(source).OpenXmlExpressions[^1]}</x>");

        private static string[] Exponents(string source) =>
            [.. LastXml(source).Descendants(M + "sup").Select(e => e.Value.Trim())];

        private static XDocument ExportToWord(string source, bool formatEquations = true)
        {
            var parser = Run(source, formatEquations);
            using var stream = new MemoryStream();
            Assert.Empty(new OpenXmlWriter(parser.OpenXmlExpressions).Convert(parser.HtmlResult, stream));
            using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
            using var document = zip.GetEntry("word/document.xml").Open();
            return XDocument.Load(document);
        }

        private static string WordText(string source, bool formatEquations)
        {
            var document = ExportToWord(source, formatEquations);
            Assert.Empty(document.Descendants(M + "oMath"));
            var text = string.Concat(document.Descendants(W + "t").Select(t => t.Value));
            return string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        }

        [Theory]
        [InlineData("F2", "m^2", "2")]
        [InlineData("F2", "m^12", "12")]
        [InlineData("F2", "m^-2", "-2")]
        [InlineData("E3", "m^2", "2")]
        [InlineData("E3", "m^12", "12")]
        [InlineData("E3", "m^-2", "-2")]
        public void UnitExponent_IgnoresTheNumberFormat(string format, string unit, string exponent)
        {
            var source = $"#format {format}\np = 3*{unit}";
            Assert.Equal(exponent, Exponents(source)[^1]);
            Assert.Contains($"<i>m</i><sup class=\"unit\">{exponent}</sup>", Html(source));
        }

        [Theory]
        [InlineData("a = (x^2)^3", "2·3")]
        [InlineData("a = (x^n)^2", "n·2")]
        [InlineData("a = ((x^2)^3)^2", "2·3·2")]
        public void PowerOfAPower_MergesSimpleExponents(string line, string exponent) =>
            Assert.Equal(exponent, Exponents($"x = 2\nn = 3\n{line}")[0]);

        [Theory]
        [InlineData("a = (x^2)^(n + 1)", "( <var>x</var><sup>2</sup> ) <sup><var>n</var> + 1</sup>")]
        [InlineData("a = (x^(n + 1))^2", "( <var>x</var><sup><var>n</var> + 1</sup> ) <sup>2</sup>")]
        [InlineData("a = (x^-2)^3", "( <var>x</var><sup>-2</sup> ) <sup>3</sup>")]
        public void PowerOfAPower_KeepsBothPowersOtherwise(string line, string expected)
        {
            var source = $"x = 2\nn = 3\n{line}";
            Assert.Contains(expected, Html(source).Replace('\u200A', ' ').Replace("  ", " "));
            Assert.Single(LastXml(source).Elements(M + "sSup").First().Elements(M + "e").Elements(M + "d"));
        }

        [Fact]
        public void PowerOfAUnitPower_IsMerged() =>
            Assert.Equal("2·3", Exponents("a = (m^2)^3")[0]);

        [Fact]
        public void PowerOfAPower_ExportsToWord() =>
            Assert.NotEmpty(ExportToWord("x = 2\na = (x^2)^3\nb = (x^2)^(x + 1)").Descendants(M + "sSup"));

        [Fact]
        public void FractionalUnitExponent_ExportsToWord() =>
            Assert.NotEmpty(ExportToWord("k = 2m^(1/2)\nq = k*3").Descendants(M + "sSup"));

        [Theory]
        [InlineData("x_1 = 2\nc = x_1^2", "x1=2c=x12=22=4")]
        [InlineData("d = 3kN/m^2", "d=3kN∕m2")]
        [InlineData("a = 3\nb = a/2", "a=3b=a/2=3/2=1.5")]
        [InlineData("e = sqrt(3 + 1)*2", "e=√(3+1)·2=4")]
        [InlineData("M = [1; 2|3; 4]", "M=[1;2|3;4]=[12|34]")]
        public void InlineEquations_AreWrittenToWordAsText(string source, string expected) =>
            Assert.Equal(expected, WordText(source, false));

        [Fact]
        public void InlineEquations_SetInTheFile_AreWrittenToWordAsText() =>
            Assert.Equal("a=3b=a/2=3/2=1.5",
                WordText("#settings {\"formatEquations\": false}\na = 3\nb = a/2", true));

        [Fact]
        public void FormatEquations_ChangesWithTheDirective()
        {
            var lines = Html(
                "#settings {\"formatEquations\": false}\n" +
                "b = 1/2\n" +
                "#settings {\"formatEquations\": true}\n" +
                "c = 1/2\n" +
                "#settings {\"formatEquations\": false}\n" +
                "d = 1/2\n" +
                "#end settings\n" +
                "e = 1/2").Split("</p>");
            bool IsStacked(string name) =>
                lines.Single(s => s.Contains($"<var>{name}</var>")).Contains("class=\"dvc\"");

            Assert.False(IsStacked("b"));
            Assert.True(IsStacked("c"));
            Assert.False(IsStacked("d"));
            Assert.True(IsStacked("e"));
        }

        private const string Complex = "#settings {\"complex\": true}\n";

        [Theory]
        [InlineData("a = (2i)^2")]
        [InlineData("z = 2i\na = z^2")]
        public void ScaledImaginaryBase_GetsBrackets(string source) =>
            Assert.Contains("(\u200A2i\u200A)\u200A<sup>2</sup>", Html(Complex + source));

        [Fact]
        public void ImaginaryUnitBase_GetsNoBrackets() =>
            Assert.DoesNotContain("(", Html(Complex + "a = i^2"));

        [Fact]
        public void ComplexNumber_IsShownOnce() =>
            Assert.Contains("<var>w</var> = 3 − 4i</span>", Html(Complex + "w = 3 - 4i"));

        [Fact]
        public void NegativeImaginaryResult_KeepsItsSignInWord() =>
            Assert.EndsWith("=-2i", LastXml(Complex + "a = -1*2i").Value);

        [Theory]
        [InlineData("v_ = [1; 2; 3]\nr = v_.2^2", "v_</var><sub>2</sub><sup>2</sup> = 4")]
        [InlineData("M_ = [1; 2|3; 4]\nr = M_.(1; 2)", "M_</var></b><sub>1,2</sub> = 2")]
        [InlineData("v_a = [1; 2; 3]\nr = v_a.2", "v</var><sub>a.2</sub> = 2")]
        public void IndexAfterTrailingUnderscore_IsBalanced(string source, string expected)
        {
            var html = Html(source);
            Assert.Contains(expected, html);
            foreach (var tag in new[] { "var", "sub" })
                Assert.Equal(html.Split($"<{tag}>").Length, html.Split($"</{tag}>").Length);

            Assert.Equal(2, Run(source).OpenXmlExpressions.Count);
        }
    }
}
