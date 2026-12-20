using System.Linq;

namespace Calcpad.Tests;

public class StringLoopTests
{
    private static ExpressionParser Parse(string code, bool debug = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, false);
        var parser = new ExpressionParser { Debug = debug };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Parse(expanded, calculate: true, getXml: false);
        return parser;
    }

    private static string Run(string code) => Parse(code).HtmlResult;

    private static string Last(ExpressionParser parser) =>
        parser.HtmlResult.TrimEnd().Split('\n')[^1].Trim();

    private static void AssertHas(string html, string expected) =>
        Assert.True(html.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}' in: {html}");

    [Fact]
    public void While_LengthCondition_ReevaluatedEachPass()
    {
        var parser = Parse("s$ = ''\nn = 0\n#while len$(s$) < 3\ns$ = s$ + 'a'\nn = n + 1\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("3", Last(parser));
    }

    [Fact]
    public void While_StringComparisonCondition()
    {
        var parser = Parse("s$ = ''\nn = 0\n#while s$ ≠ 'aaa'\ns$ = s$ + 'a'\nn = n + 1\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("3", Last(parser));
    }

    [Fact]
    public void While_ConditionLiteralIsNotAComment()
    {
        var parser = Parse("s$ = 'x'\nn = 0\n#while s$ ≡ 'x'\nn = n + 1\ns$ = 'y'\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("1", Last(parser));
    }

    [Fact]
    public void While_DoubleQuotedLiteral()
    {
        var parser = Parse("s$ = ''\nn = 0\n#while s$ != \"aa\"\ns$ = s$ + 'a'\nn = n + 1\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("2", Last(parser));
    }

    [Fact]
    public void While_ContinueRechecksStringCondition()
    {
        var parser = Parse("s$ = ''\nn = 0\n#while len$(s$) < 4\ns$ = s$ + 'a'\n#continue\nn = n + 1\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("0", Last(parser));
    }

    [Fact]
    public void For_EndUsesStringFunction()
    {
        var parser = Parse("s$ = 'abcd'\nt = 0\n#for i = 1 : len$(s$)\nt = t + i\n#loop\n#val\nt");
        Assert.Empty(parser.Errors);
        Assert.Equal("10", Last(parser));
    }

    [Fact]
    public void For_StartUsesString()
    {
        var parser = Parse("s$ = '2'\nt = 0\n#for i = val$(s$) : 4\nt = t + i\n#loop\n#val\nt");
        Assert.Empty(parser.Errors);
        Assert.Equal("9", Last(parser));
    }

    [Fact]
    public void Repeat_CountUsesStringFunction()
    {
        var parser = Parse("s$ = 'abc'\nt = 0\n#repeat len$(s$)\nt = t + 2\n#loop\n#val\nt");
        Assert.Empty(parser.Errors);
        Assert.Equal("6", Last(parser));
    }

    [Fact]
    public void Repeat_NestedLoopHeaderChangesWithString()
    {
        var parser = Parse("s$ = ''\nt = 0\n#for i = 1 : 3\ns$ = s$ + 'a'\n#repeat len$(s$)\nt = t + 1\n#loop\n#loop\n#val\nt");
        Assert.Empty(parser.Errors);
        Assert.Equal("6", Last(parser));
    }

    [Fact]
    public void LoopHeaders_CheckPassHasNoErrors()
    {
        var errors = new ExpressionParser().Check("s$ = 'abc'\n#for i = 1 : len$(s$)\n#repeat len$(s$)\n#while s$ ≠ 'x'\n#break\n#loop\n#loop\n#loop");
        Assert.Empty(errors);
    }

    [Fact]
    public void UndefinedString_RunErrorPointsAtName()
    {
        var parser = Parse("x = q$ + 1", debug: true);
        var error = Assert.Single(parser.Errors);
        Assert.Equal("CPD-3303", error.Code);
        Assert.Equal((4, 6), (error.StartColumn, error.EndColumn));
    }

    [Fact]
    public void UndefinedString_RunErrorMatchesCheckSpan()
    {
        const string code = "y = 2\nx = y + q$ * 3";
        var run = Assert.Single(Parse(code, debug: true).Errors);
        var check = Assert.Single(new ExpressionParser().Check(code));
        Assert.Equal((check.StartColumn, check.EndColumn), (run.StartColumn, run.EndColumn));
    }

    [Theory]
    [InlineData("s$ = '5'\n#val\n5 ≡ s$", "1")]
    [InlineData("s$ = '5'\n#val\n5 ≠ s$", "0")]
    [InlineData("s$ = '5'\n#val\n5 == s$", "1")]
    [InlineData("s$ = 'abc'\n#val\nlen$(s$) ≡ 3", "1")]
    [InlineData("s$ = 'abc'\n#val\nlen$(s$) ≠ 3", "0")]
    [InlineData("s$ = '5'\n#val\n'5' ≡ s$", "1")]
    [InlineData("s$ = '5'\n#val\n'5' ≠ s$", "0")]
    [InlineData("s$ = 'abc'\n#val\n3 ≡ len$(s$)", "1")]
    public void Comparison_NumberOrLiteralOnTheLeft(string code, string expected)
    {
        var parser = Parse(code);
        Assert.Empty(parser.Errors);
        Assert.Equal(expected, Last(parser));
    }

    [Fact]
    public void Comparison_NumbersWithDoubleEqualsStaysAnError()
    {
        var parser = Parse("s$ = 'abc'\n#val\n3 == len$(s$)", debug: true);
        Assert.Single(parser.Errors);
    }

    [Theory]
    [InlineData("s$ = '5'\n#if 5 ≡ s$\nr = 1\n#else\nr = 2\n#end if\n#val\nr", "1")]
    [InlineData("s$ = '5'\n#if 5 ≠ s$\nr = 1\n#else\nr = 2\n#end if\n#val\nr", "2")]
    [InlineData("s$ = 'abc'\n#if 3 ≡ len$(s$)\nr = 1\n#else\nr = 2\n#end if\n#val\nr", "1")]
    [InlineData("s$ = 'abc'\n#if len$(s$) ≡ 5\nr = 1\n#else\nr = 2\n#end if\n#val\nr", "2")]
    [InlineData("s$ = '5'\n#if '5' ≡ s$\nr = 1\n#else\nr = 2\n#end if\n#val\nr", "1")]
    public void If_NumberOrLiteralOnTheLeft(string code, string expected)
    {
        var parser = Parse(code);
        Assert.Empty(parser.Errors);
        Assert.Equal(expected, Last(parser));
    }

    [Theory]
    [InlineData("s$ = '3'\nn = 0\n#while 3 ≡ s$\nn = n + 1\ns$ = 'x'\n#loop\n#val\nn", "1")]
    [InlineData("s$ = 'ab'\nn = 0\n#while 5 ≠ len$(s$)\nn = n + 1\ns$ = s$ + 'c'\n#loop\n#val\nn", "3")]
    [InlineData("s$ = 'ab'\nn = 0\n#while len$(s$) ≠ 5\nn = n + 1\ns$ = s$ + 'c'\n#loop\n#val\nn", "3")]
    [InlineData("s$ = 'a'\nn = 0\n#while 'a' ≡ s$\nn = n + 1\ns$ = 'b'\n#loop\n#val\nn", "1")]
    public void While_NumberOrLiteralOnTheLeft(string code, string expected)
    {
        var parser = Parse(code);
        Assert.Empty(parser.Errors);
        Assert.Equal(expected, Last(parser));
    }

    [Theory]
    [InlineData("n = 0\n#while n < 3 \"c\n n = n + 1\n#loop\n#val\nn", "3")]
    [InlineData("n = 0\n#while n < 3 'c\n n = n + 1\n#loop\n#val\nn", "3")]
    [InlineData("n = 0\n#for i = 1 : 2 \"c\n n = n + i\n#loop\n#val\nn", "3")]
    [InlineData("n = 0\n#for i = 1 : 2 'c\n n = n + i\n#loop\n#val\nn", "3")]
    [InlineData("n = 0\n#repeat 2 \"c\n n = n + 1\n#loop\n#val\nn", "2")]
    [InlineData("n = 0\n#repeat 2 'c\n n = n + 1\n#loop\n#val\nn", "2")]
    public void LoopHeaderComment_BothQuotesAreComments(string code, string expected)
    {
        var parser = Parse(code);
        Assert.Empty(parser.Errors);
        Assert.Equal(expected, Last(parser));
    }

    [Theory]
    [InlineData("#while n < 3 \"c")]
    [InlineData("#for i = 1 : 2 \"c")]
    [InlineData("#repeat 2 \"c")]
    [InlineData("#for i = 1 : 2 'c")]
    public void LoopHeaderComment_CheckPassHasNoErrors(string header)
    {
        var errors = new ExpressionParser().Check($"n = 0\n{header}\n#break\n#loop");
        Assert.Empty(errors);
    }

    [Fact]
    public void LoopHeaderComment_WithStringLiteralInTheCondition()
    {
        var parser = Parse("s$ = 'a'\nn = 0\n#while s$ ≡ 'a' \"it's a comment\n n = n + 1\n s$ = 'b'\n#loop\n#val\nn");
        Assert.Empty(parser.Errors);
        Assert.Equal("1", Last(parser));
    }

    [Fact]
    public void LoopHeaderWithoutStrings_QuoteIsNotSubstituted()
    {
        var parser = Parse("#for j = 1 : 2 'comment\n j\n#loop", debug: true);
        Assert.DoesNotContain(parser.Errors, e => e.Code == "CPD-3211");
    }

    [Theory]
    [InlineData("#for i = 1 : len$(undef$)\n#loop", "undef$")]
    [InlineData("#for i = undef$ : 3\n#loop", "undef$")]
    [InlineData("#repeat len$(undef$)\n#loop", "undef$")]
    [InlineData("#repeat undef$\n#loop", "undef$")]
    [InlineData("#while len$(undef$) < 3\n#loop", "undef$")]
    public void UndefinedStringInLoopHeader_IsCpd3303WithTheNameColumns(string code, string name)
    {
        var header = code.Split('\n')[0];
        var column = header.IndexOf(name, StringComparison.Ordinal);
        var run = Parse(code, debug: true).Errors.First(e => e.Code == "CPD-3303");
        Assert.Equal((column, column + name.Length), (run.StartColumn, run.EndColumn));
        var check = new ExpressionParser().Check(code).First(e => e.Code == "CPD-3303");
        Assert.Equal((column, column + name.Length), (check.StartColumn, check.EndColumn));
    }
}
