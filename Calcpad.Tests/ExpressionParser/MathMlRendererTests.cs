using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace Calcpad.Tests
{
    public class MathMlRendererTests
    {
        private const string MathMl = "#settings {\"mathRenderer\": \"mathml\"}\n";

        private static string Render(string source, bool calculate = true)
        {
            var parser = new ExpressionParser { Settings = new Settings() };
            parser.Parse(source, calculate, false);
            return parser.HtmlResult;
        }

        private static void AssertWellFormed(string html)
        {
            Assert.DoesNotContain("<math></math>", html);
            var maths = MathElements(html);
            Assert.NotEmpty(maths);
            Assert.Equal(html.Split("<math>").Length, html.Split("</math>").Length);
            foreach (var math in maths)
            {
                var xml = XElement.Parse($"<math>{Regex.Replace(math, "<input([^>]*)>", "<input$1/>")}</math>");
                Assert.Empty(StrayText(math));
                foreach (var e in xml.DescendantsAndSelf())
                {
                    int? count = e.Name.LocalName switch
                    {
                        "mfrac" or "msup" or "msub" or "mroot" or "mover" => 2,
                        "munderover" => 3,
                        _ => null
                    };
                    if (count is not null)
                        Assert.Equal(count, e.Elements().Count());
                }
            }
        }

        private static string Last(string source)
        {
            var html = Render(MathMl + source);
            Assert.DoesNotContain("class=\"err\"", html);
            AssertWellFormed(html);
            return Regex.Matches(html, "<span class=\"eq\">(.*?)</span></p>", RegexOptions.Singleline)[^1].Groups[1].Value;
        }

        private static int Count(string s, string value) => s.Split(value).Length - 1;

        private static string[] MathElements(string html) =>
            Regex.Matches(html, "<math>(.*?)</math>", RegexOptions.Singleline)
                .Select(m => m.Groups[1].Value)
                .ToArray();

        private static List<string> StrayText(string math)
        {
            var stray = new List<string>();
            var depth = 0;
            foreach (var part in Regex.Split(math, "(<[^>]+>)"))
            {
                if (part.StartsWith('<'))
                {
                    var name = Regex.Match(part, "^</?([a-zA-Z]+)").Groups[1].Value;
                    if (name is "mi" or "mn" or "mo" or "mtext" or "ms" && !part.EndsWith("/>"))
                        depth += part.StartsWith("</") ? -1 : 1;
                }
                else if (depth == 0 && part.Trim().Length > 0)
                    stray.Add(part);
            }
            return stray;
        }

        [Fact]
        public void Default_RendersClassicHtml()
        {
            var html = Render("x = 1/1^(5/4)");
            Assert.DoesNotContain("<math>", html);
            Assert.Contains("class=\"dvc\"", html);
        }

        [Fact]
        public void MathMl_RendersFractionExponentInDenominator()
        {
            var html = Render(MathMl + "x = 1/1^(5/4)");
            var math = Assert.Single(MathElements(html));
            Assert.Contains("<mfrac linethickness=\"1px\"><mrow><mn>1</mn></mrow><mrow><msup><mrow><mn>1</mn></mrow><mrow><mfrac linethickness=\"1px\">", math);
            Assert.DoesNotContain("dvc", html);
        }

        [Fact]
        public void MathMl_SwitchesMidFile()
        {
            var html = Render("a = 1/2\n" + MathMl + "b = 1/2\n#settings {\"mathRenderer\": \"html\"}\nc = 1/2");
            var equations = Regex.Matches(html, "<span class=\"eq\">(.*?)</span></p>", RegexOptions.Singleline)
                .Select(m => m.Groups[1].Value.StartsWith("<math>"))
                .ToArray();
            Assert.Equal([false, true, false], equations);
        }

        [Theory]
        [InlineData("latex")]
        [InlineData("1")]
        public void MathMl_InvalidValueReportsError(string value)
        {
            var html = Render($"#settings {{\"mathRenderer\": \"{value}\"}}\nx = 1");
            Assert.Contains("'mathRenderer' must be one of: html, mathml", html);
            Assert.DoesNotContain("<math>", html);
        }

        [Fact]
        public void MathMl_SolverBlocksUseUnderOver()
        {
            var html = Render(MathMl + "s = $Sum{1/k^2 @ k = 1 : 10}\nr = $Root{x^2 - 2 @ x = 0 : 2}");
            Assert.Contains("<munderover><mo class=\"m-nary\"", html);
            Assert.Contains("<mtext class=\"cond\">", html);
            Assert.DoesNotContain("class=\"dvr\"", html);
        }

        [Fact]
        public void MathMl_InputFieldSitsInsideMtext()
        {
            var parser = new ExpressionParser { Settings = new Settings() };
            parser.Parse(MathMl + "a = ?", false, false);
            Assert.Contains("<mtext><input type=\"text\"", parser.HtmlResult);
        }

        [Theory]
        [InlineData("x = -(-3)^2")]
        [InlineData("L = 2.5m\nA = L^2/(3kN/m^2)")]
        [InlineData("y = sqrt(2)^(3/2) + root(8; 3)")]
        [InlineData("f(x; y) = x^2/y\nf(2; 3)")]
        [InlineData("v = [1; 2; 3]\nw = v/norm(v)")]
        [InlineData("M = [1; 2|3; 4]\nN = inverse(M)/det(M)")]
        [InlineData("t = if(1 < 2; 1/2; 2/1)\nu = 1/(1 + switch(t < 1; t/2; t < 2; t^2/3; 1))")]
        [InlineData("h = $Block{p = 2; q = p^2/3; q + 1}\ng = $Repeat{k = k + 1 @ j = 1 : 5}")]
        [InlineData("θ = 30°\nT = 20°C\ns = 1/(0.5*10^(-8))")]
        public void MathMl_HasNoTextOutsideTokens(string source)
        {
            var html = Render(MathMl + source);
            Assert.DoesNotContain("class=\"err\"", html);
            var maths = MathElements(html);
            Assert.NotEmpty(maths);
            foreach (var math in maths)
            {
                Assert.Empty(StrayText(math));
                Assert.DoesNotMatch("<(span|b|i|sup|sub|var|em|small)\\b", math);
            }
        }

        [Fact]
        public void EndSettingsRestoresRenderer()
        {
            var html = Render(MathMl + "a = 1/2\n#end settings\nb = 1/2");
            Assert.Equal(1, html.Split("<math>").Length - 1);
        }

        [Theory]
        [InlineData("x = 2\nn = 3\na = (x^2)^(n + 1)")]
        [InlineData("x = 2\na = (x^(x + 1))^2")]
        [InlineData("x = 2\na = (x^-1)^2")]
        [InlineData("x = 2\na = (x^2)^-1")]
        [InlineData("x = 2\na = (x^(1/2))^3")]
        public void MathMl_CompoundPowerOfPowerIsBracketed(string source)
        {
            // Both the symbolic and the substituted forms
            Assert.Equal(2, Count(Last(source), "m-paren\">(</mo><msup>"));
        }

        [Fact]
        public void MathMl_SimpleExponentsMerge()
        {
            var math = Last("x = 2\nn = 3\na = (x^2)^n");
            Assert.Contains("<mrow><mn>2</mn><mo>·</mo><mi class=\"var\" mathvariant=\"normal\">n</mi></mrow></msup>", math);
            Assert.Contains("<mrow><mn>2</mn><mo>·</mo><mn>3</mn></mrow></msup>", math);
            Assert.DoesNotContain("(</mo>", math);
        }

        [Theory]
        [InlineData("x = 2\ny = -x", 2)]
        [InlineData("x = 2m\ny = -x", 2)]
        [InlineData("a = -π", 2)]
        [InlineData("a = -e", 2)]
        [InlineData("a = 10^-15", 1)]
        [InlineData("a = 10^16", 1)]
        [InlineData("v = [1; 2]\ny = -v.1", 2)]
        public void MathMl_DoesNotRepeatValues(string source, int equals) =>
            Assert.Equal(equals, Count(Last(source), "<mo>=</mo>"));

        [Theory]
        [InlineData("x = -4\na = 5 - sqrt(-x)")]
        [InlineData("x = -4\na = 2*cbrt(-x)")]
        [InlineData("x = -4\na = 1 - root(-x; 4)")]
        [InlineData("x = -4\na = 4 - sqrt(-x)^2")]
        public void MathMl_RootsWithMinusAreNotBracketed(string source)
        {
            var math = Last(source);
            Assert.DoesNotContain("(</mo><msqrt", math);
            Assert.DoesNotContain("(</mo><mroot", math);
            Assert.DoesNotContain("(</mo><msup><mrow><msqrt", math);
        }

        [Fact]
        public void MathMl_SecondRootHasNoIndex()
        {
            var math = Last("x = 9\na = root(x; 2)");
            Assert.Contains("<msqrt><mrow class=\"m-radicand\"><mi class=\"m-surd\"></mi>", math);
            Assert.DoesNotContain("<mroot>", math);
        }

        [Theory]
        [InlineData("en-US", "F2", "-2")]
        [InlineData("de-DE", "F2", "-2")]
        [InlineData("en-US", "E3", "-2.000")]
        public void MathMl_FormatsUnitExponentsLikeClassic(string culture, string format, string exponent)
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var math = Last($"#format {format}\np = 3*m^-2");
                Assert.Contains($"<mo form=\"prefix\">-</mo><mn>{exponent[1..]}</mn>", math);
                var classic = Render($"#format {format}\np = 3*m^-2");
                Assert.Contains($"<sup class=\"unit\">{exponent}", classic);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        public void MathMl_ForHeaderUsesOneRenderer()
        {
            var html = Render(MathMl + "a = 3\n#for i = 1 : a\n#loop", false);
            AssertWellFormed(html);
            Assert.DoesNotContain("<var", html);
            Assert.Contains("<math><mi class=\"var\" mathvariant=\"normal\">i</mi><mo>=</mo><mn>1</mn><mo>:</mo><mi class=\"var\" mathvariant=\"normal\">a</mi></math>", html);
        }

        [Fact]
        public void MathMl_ShortEquationStaysWhole() =>
            Assert.Equal(1, Count(Last("x = 2\ny = x^2 + 1"), "<math>"));

        [Fact]
        public void MathMl_LongSumBreaksBeforeOperators()
        {
            var math = Last("x = 2\na = " + string.Join(" + ", Enumerable.Repeat("x", 30)));
            Assert.True(Count(math, "<math>") > 30);
            Assert.Contains("<math><mo form=\"infix\" lspace=\"0.2222em\" rspace=\"0.2222em\">+</mo>", math);
            Assert.DoesNotContain("<math><mo>", math);
        }

        [Theory]
        [InlineData("a = 30°\nb = ", "a")]
        [InlineData("a = 5\nb = ", "a!")]
        public void MathMl_BreaksAfterPostfixMarks(string source, string term)
        {
            var math = Last(source + string.Join(" + ", Enumerable.Repeat(term, 14)));
            // Both the symbolic and the substituted terms
            Assert.True(Count(math, "<math><mo form=\"infix\" lspace=\"0.2222em\" rspace=\"0.2222em\">+</mo>") >= 26);
        }

        [Fact]
        public void MathMl_UnitDivision_UsesAPlainSlash()
        {
            var math = Last("q = 3kN/m\nw = q*2");
            Assert.Contains(">/</mo><mi class=\"unit\" mathvariant=\"normal\">m</mi>", math);
            Assert.DoesNotContain("∕", math);
        }

        [Fact]
        public void MathMl_BreaksAfterVectorNames()
        {
            var math = Last("v = [1; 2]\nr = " + string.Join(" + ", Enumerable.Repeat("v", 40)));
            Assert.Contains("</mover></math><math><mo form=\"infix\"", math);
        }

        [Fact]
        public void MathMl_ProductsBreakButScientificNotationStays()
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
                const string times = "<math><mo form=\"infix\" lspace=\"0.1667em\" rspace=\"0.1667em\">×</mo>";
                var math = Last("a = 3\nb = " + string.Join("*", Enumerable.Repeat("a", 20)));
                Assert.Equal(38, Count(math, times));

                math = Last("a = 2*10^20\nb = " + string.Join("*", Enumerable.Repeat("a", 8)));
                Assert.Equal(8, Count(math, "<mn>2</mn><mo>×</mo><msup><mn>10</mn><mn>20</mn></msup>"));
                Assert.DoesNotContain(times + "<msup><mn>10</mn>", math);
                Assert.Contains(times + "<mn>2</mn><mo>×</mo><msup><mn>10</mn>", math);
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        [Fact]
        public void MathMl_SpacesMakeValuesDiffer()
        {
            var looksSame = typeof(ExpressionParser).Assembly.GetType("Calcpad.Core.MathMlWriter")
                .GetMethod("LooksSame", BindingFlags.NonPublic | BindingFlags.Static);
            static string Value(string source) => Last(source).Split("<mo>=</mo>")[^1];
            var two = Value("v = [1; 2]");
            var one = Value("v = [12]");
            Assert.False((bool)looksSame.Invoke(null, [two, one]));
            Assert.True((bool)looksSame.Invoke(null, [two, two]));
        }

        [Theory]
        [InlineData(20)]
        [InlineData(21)]
        [InlineData(30)]
        public void MathMl_ClosingBracketStaysWithTheLastElement(int count)
        {
            var math = Last($"w = range(1; {count}; 1)");
            Assert.Matches("</math><math>(?:(?!</math>).)*<m(n|text)(?:(?!</math>).)*>]</mo></mrow></math>$", math);
        }

        [Theory]
        [InlineData("w = range(1; 21; 1)", "[", "]", "0.85em")]
        [InlineData("x = 2\na = (x + x + x + x + x + x + x + x + x + x + x + x + x + x + x + x)*2", "(", ")", "0.85em")]
        [InlineData("x_1 = 2\na = (x_1^2 + x_1 + x_1 + x_1 + x_1 + x_1 + x_1 + x_1 + x_1 + x_1 + x_1)*2", "(", ")", "1.15em")]
        public void MathMl_OpenedFencesStretchToAStrut(string source, string left, string right, string height)
        {
            var math = Last(source);
            var strut = $"<mspace height=\"{height}\" depth=\"0.25em\"/>";
            var shape = left == "[" ? "m-bracket" : "m-paren";
            Assert.Contains($"<mrow class=\"m-open\">{strut}<mo form=\"prefix\" symmetric=\"false\" class=\"m-left {shape}\">{left}</mo></mrow>", math);
            Assert.Contains($"<mrow class=\"m-close\">{strut}<mo form=\"postfix\" symmetric=\"false\" class=\"m-right {shape}\">{right}</mo></mrow>", math);
        }

        [Fact]
        public void MathMl_LongVectorBreaksBetweenElements()
        {
            var math = Last("#settings {\"maxOutputCount\": 100}\nv = range(1; 60; 1)");
            Assert.True(Count(math, "<math>") >= 60);
            Assert.Contains("<mo form=\"prefix\" symmetric=\"false\" class=\"m-left m-bracket\">[</mo>", math);
        }

        [Fact]
        public void MathMl_TallGroupStaysWhole()
        {
            var math = Last("x = 2\na = (" + string.Join(" + ", Enumerable.Repeat("x/3", 20)) + ")*2");
            Assert.Contains("<mrow class=\"m-group\"><mo symmetric=\"false\" class=\"m-left m-paren\">(</mo><mfrac linethickness=\"1px\">", math);
        }

        [Fact]
        public void MathMl_SplitLeavesNoEmptyMath()
        {
            var math = Last("x = 2\n#split\na = x + 1");
            Assert.Contains("</math><br/><span class=\"indent\"><math>", math);
        }

        [Theory]
        [InlineData("M = [1/2; 2|3; 4]", "<mo>;</mo><mn>2</mn><mo stretchy=\"true\" symmetric=\"false\" class=\"m-divider\"")]
        [InlineData("M = [111111; 222222; 333333|444444; 555555; 666666]", "<mrow><mspace height=\"0.85em\" depth=\"0.25em\"/><mo stretchy=\"true\" symmetric=\"false\" class=\"m-divider\"")]
        public void MathMl_RowDividerIsAsHighAsBrackets(string source, string expected)
        {
            var html = Render(MathMl + source);
            AssertWellFormed(html);
            Assert.Contains(expected, html);
        }

        [Fact]
        public void MathMl_VariableWithValueUsesHtmlVar()
        {
            var math = Render(MathMl + "#settings {\"substitute\": false}\nx_1 = 2\nv = [1; 2]\ny = x_1*v\nM = [1; 2|3; 4]\nN = M*2");
            AssertWellFormed(math);
            Assert.Contains("<mrow><mi class=\"var value\" mathvariant=\"normal\">x</mi><mtext><var class=\"value\" data-value='2'></var></mtext></mrow>", math);
            Assert.Contains("<mi class=\"var bold value\"", math);
        }

        [Theory]
        [InlineData("#settings {\"complex\": true}\nz = 3 + 4i\nw = z^2 - sqrt(z)")]
        [InlineData("#settings {\"complex\": true}\n#phasor\nz = (3 + 4i)*V\nw = z/2")]
        [InlineData("v = range(1; 50; 1)\nM = mfill(matrix(30; 30); 2)\nH = mfill(matrix_hp(30; 30); 2)")]
        [InlineData("a = $Find{x^2 - 4 @ x = 0 : 5}\nb = $Sup{x - x^2 @ x = 0 : 1}\nc = $Inf{x^2 - x @ x = 0 : 1}")]
        [InlineData("a = $Area{x^2 @ x = 0 : 1}\nb = $Integral{x^2 @ x = 0 : 1}")]
        [InlineData("a = $Slope{x^2 @ x = 2}\nb = $Derivative{x^2 @ x = 2}")]
        [InlineData("a = $Product{k @ k = 1 : 4}\nb = $Repeat{k^2 @ k = 1 : 4}")]
        [InlineData("i = 0\na = $While{i < 0; i = i + 1}\nb = $Block{c = 2; c^2}\nd = $Inline{c = 3; c + 1}")]
        public void MathMl_IsWellFormed(string source)
        {
            var html = Render(MathMl + source);
            Assert.DoesNotContain("class=\"err\"", html);
            AssertWellFormed(html);
        }

        [Fact]
        public void MathRenderer_IsNotSerialized()
        {
            var settings = new MathSettings { MathRenderer = MathRenderers.MathMl };
            using var xml = new StringWriter();
            new XmlSerializer(typeof(MathSettings)).Serialize(xml, settings);
            Assert.DoesNotContain("MathRenderer", xml.ToString());
            Assert.DoesNotContain("MathRenderer", JsonSerializer.Serialize(settings));
            Assert.Equal(MathRenderers.Html, JsonSerializer.Deserialize<MathSettings>("{\"MathRenderer\": 1}").MathRenderer);
        }
    }
}
