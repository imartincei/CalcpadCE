using System.Globalization;
using System.Linq;

namespace Calcpad.Tests;

public class StringFunctionTests
{
    private static ExpressionParser Parse(string code, MacroCallMode mode = MacroCallMode.Auto, bool debug = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = mode };
        macros.Parse(code, out var expanded, null, 0, debug);
        var parser = new ExpressionParser { Debug = debug };
        parser.Settings.MacroCalls = mode;
        parser.Parse(expanded, calculate: true, getXml: false);
        return parser;
    }

    private static string Run(string code, MacroCallMode mode = MacroCallMode.Auto) => Parse(code, mode).HtmlResult;

    private static void AssertHas(string html, string expected) =>
        Assert.True(html.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}' in: {html}");

    private static void AssertNo(string html, string unexpected) =>
        Assert.False(html.Contains(unexpected, StringComparison.Ordinal), $"Unexpected '{unexpected}' in: {html}");

    [Fact]
    public void Declaration_ProducesNoOutput()
    {
        var html = Run("s$ = 'hello'");
        AssertNo(html, "hello");
    }

    [Fact]
    public void BareName_OutputsValue()
    {
        AssertHas(Run("s$ = 'hello'\ns$"), "<p>hello</p>");
    }

    [Fact]
    public void BareName_IsHtmlEncoded()
    {
        var html = Run("s$ = '<b>x</b>'\ns$");
        AssertHas(html, "&lt;b&gt;x&lt;/b&gt;");
        AssertNo(html, "<b>");
    }

    [Fact]
    public void BareName_WithComment()
    {
        AssertHas(Run("s$ = 'hello'\ns$ 'note"), "hello");
    }

    [Fact]
    public void Reassignment_ReplacesValue()
    {
        var html = Run("s$ = 'hello'\ns$ = 'world'\ns$");
        AssertHas(html, "world");
        AssertNo(html, "hello");
    }

    [Theory]
    [InlineData("s$ = 'it''s'\ns$", "it&#39;s")]
    [InlineData("s$ = \"say \"\"hi\"\"\"\ns$", "say &quot;hi&quot;")]
    [InlineData("s$ = \"it's\"\ns$", "it&#39;s")]
    [InlineData("s$ = 'a' + \"b\"\ns$", "<p>ab</p>")]
    public void QuoteStylesAndEscapes(string code, string expected) => AssertHas(Run(code), expected);

    [Fact]
    public void CaseSensitiveNames_AreDifferentStrings()
    {
        var macros = new MacroParser();
        macros.Parse("s$ = 'a'\nS$", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3303");
    }

    [Fact]
    public void GreekName()
    {
        AssertHas(Run("α$ = 'alpha'\nucase$(α$)"), "ALPHA");
    }

    [Fact]
    public void ShortNameIsNotInsideLongerName()
    {
        var html = Run("s$ = 'one'\nss$ = 'two'\n'a s$ b ss$ c");
        AssertHas(html, "a one b two c");
    }

    #region Functions

    [Theory]
    [InlineData("s$ = 'hello'\n#val\nlen$(s$)", "5")]
    [InlineData("s$ = '  hello  '\ntrim$(s$)", "<p>hello</p>")]
    [InlineData("s$ = '  hello'\nltrim$(s$)", "<p>hello</p>")]
    [InlineData("s$ = 'hello  '\nrtrim$(s$)", "<p>hello</p>")]
    [InlineData("s$ = 'hello'\nucase$(s$)", "HELLO")]
    [InlineData("s$ = 'HELLO'\nlcase$(s$)", "hello")]
    [InlineData("s$ = space$(3)\n#val\nlen$(s$)", "3")]
    [InlineData("s$ = 'hello world'\nleft$(s$; 5)", "<p>hello</p>")]
    [InlineData("s$ = 'hello world'\nright$(s$; 5)", "<p>world</p>")]
    [InlineData("s$ = 'abc'\n#val\ncompare$(s$; 'abc')", "0")]
    [InlineData("#val\ncompare$('Apple'; 'Banana')", "-1")]
    [InlineData("#val\nfind$('xyz'; 'abcab')", "0")]
    [InlineData("s$ = 'hello world'\nmid$(s$; 7; 5)", "<p>world</p>")]
    [InlineData("s$ = 'hello world'\nreplace$(s$; 'world'; 'there')", "hello there")]
    [InlineData("s$ = 'hello world'\n#val\ninstr$(1; s$; 'world')", "7")]
    [InlineData("a$ = 'hello'\nb$ = ' world'\nconcat$(a$; b$)", "hello world")]
    [InlineData("concat$('hello'; ' '; 'world')", "hello world")]
    [InlineData("s$ = 'hello world'\nn = 2 + 3\nleft$(s$; n)", "<p>hello</p>")]
    [InlineData("s$ = 'hello world'\nstart = 7\ncount = 5\nmid$(s$; start; count)", "<p>world</p>")]
    [InlineData("s$ = string$(42)\ns$", "<p>42</p>")]
    [InlineData("x = 10\ns$ = string$(x * 2 + 1)\ns$", "<p>21</p>")]
    [InlineData("s$ = '123'\n#val\nval$(s$) + 2", "125")]
    [InlineData("s$ = 'abc'\n#val\nval$(s$)", "NaN")]
    [InlineData("ucase$(left$('hello world'; 5))", "<p>HELLO</p>")]
    [InlineData("s$ = 'hello world'\nleft2$ = left$(s$; 5)\nleft2$", "<p>hello</p>")]
    [InlineData("a$ = 'test'\nb$ = a$\nb$", "<p>test</p>")]
    [InlineData("s$ = 'hello'\nr$ = s$ + ' world'\nr$", "hello world")]
    [InlineData("a$ = 'hello'\nb$ = ' world'\nucase$(a$ + b$)", "HELLO WORLD")]
    [InlineData("s$ = 'x'\nn = 3\nr$ = s$ + n\nr$", "<p>x3</p>")]
    public void Function(string code, string expected) => AssertHas(Run(code), expected);

    [Fact]
    public void Find_ReturnsAllPositions()
    {
        var html = Run("#val\nfind$('ab'; 'abcab')");
        AssertHas(html, "1");
        AssertHas(html, "4");
    }

    [Fact]
    public void StringInForLoop_ConcatenatesEachPass()
    {
        AssertHas(Run("s$ = 'a'\n#for i = 1 : 3\n  s$ = concat$(s$; string$(i))\n#loop\ns$"), "a123");
    }

    [Fact]
    public void LoopSubstitution_IsNotFrozenByTheEquationCache()
    {
        var html = Run("s$ = ''\n#for i = 1 : 3\n  s$ = s$ + 'x'\n  n = len$(s$)\n  #val\n  n\n  #equ\n#loop");
        AssertHas(html, "1");
        AssertHas(html, "2");
        AssertHas(html, "3");
    }

    [Fact]
    public void LoopOutput_ChangesEachPass()
    {
        var html = Run("s$ = 'a'\n#for i = 1 : 3\ns$ = s$ + string$(i)\ns$\n#loop");
        AssertHas(html, "<p>a1</p>");
        AssertHas(html, "<p>a12</p>");
        AssertHas(html, "<p>a123</p>");
    }

    #endregion

    #region Units, json and types

    [Fact]
    public void String_WithUnits()
    {
        AssertHas(Run("L = 5m\ns$ = string$(L; 'true')\ns$"), "<p>5m</p>");
    }

    [Fact]
    public void String_WithoutUnitsFlag()
    {
        AssertHas(Run("L = 5m\ns$ = string$(L; 'false')\ns$"), "<p>5</p>");
    }

    [Fact]
    public void Val_WithUnits_ParsesBackIntoMath()
    {
        var html = Run("s$ = '5m'\nx = val$(s$; 'true') + 2m\nr$ = string$(x; 'true')\nr$");
        AssertHas(html, "<p>7m</p>");
    }

    [Fact]
    public void ParseJson()
    {
        AssertHas(Run("j$ = '{\"a\": {\"b\": [10, 20]}}'\nparsejson$(j$; 'a.b[1]')"), "<p>20</p>");
    }

    [Theory]
    [InlineData("s$ = 'x'\ntypeOf$(s$)", "string")]
    [InlineData("x = 5\ntypeOf$(x)", "value")]
    [InlineData("v = [1; 2; 3]\ntypeOf$(v)", "vector")]
    [InlineData("m = [1; 2 | 3; 4]\ntypeOf$(m)", "matrix")]
    [InlineData("#settings {\"complex\": true}\nc = 1 + 2i\ntypeOf$(c)", "complex")]
    public void TypeOf(string code, string expected) => AssertHas(Run(code), $"<p>{expected}</p>");

    #endregion

    #region Comparison and conditions

    [Theory]
    [InlineData("s$ = 'hello world'\n#val\ns$ == 'hello world'", "1")]
    [InlineData("s$ = 'hello'\n#val\ns$ == 'world'", "0")]
    [InlineData("s$ = 'hello'\n#val\ns$ != 'world'", "1")]
    [InlineData("s$ = 'hello'\n#val\ns$ ≡ 'hello'", "1")]
    [InlineData("s$ = 'hello'\n#val\ns$ ≠ 'hello'", "0")]
    [InlineData("s$ = 'Hello'\n#val\ns$ ≡ 'hello'", "0")]
    [InlineData("s$ = \"x\"\n#val\n\"x\" ≡ s$", "1")]
    [InlineData("s$ = 'x'\n#val\nucase$(s$) ≡ 'X'", "1")]
    public void Comparison(string code, string expected) => AssertHas(Run(code), expected);

    [Fact]
    public void Comparison_ReplacesOnlyTheComparison()
    {
        var html = Run("s$ = 'x'\na = s$ ≡ 'x'\n#val\na");
        AssertHas(html, "1");
    }

    [Fact]
    public void NumericEquals_StillUnsupported()
    {
        var parser = Parse("a = 1\nb = a == 1", debug: true);
        Assert.Contains(parser.Errors, e => e.Code == "CPD-3404");
    }

    [Fact]
    public void If_SelectsBranchByString()
    {
        var html = Run("s$ = 'Beam'\n#if s$ ≡ 'Beam'\n'is beam\n#else\n'not beam\n#end if");
        AssertHas(html, "is beam");
        AssertNo(html, "not beam");
    }

    [Fact]
    public void ElseIf_SelectsBranchByString()
    {
        var html = Run("s$ = 'Slab'\n#if s$ ≡ 'Beam'\n'is beam\n#else if s$ ≡ 'Slab'\n'is slab\n#else\n'none\n#end if");
        AssertHas(html, "is slab");
        AssertNo(html, "is beam");
    }

    [Fact]
    public void If_WithLiteralFirst()
    {
        var html = Run("s$ = 'Beam'\n#if 'Beam' ≡ s$\n'yes\n#end if");
        AssertHas(html, "yes");
    }

    [Fact]
    public void Hide_ConditionUsesStrings()
    {
        var html = Run("s$ = 'x'\n#hide s$ ≡ 'x'\n'secret\n#end hide\n'shown");
        AssertNo(html, "secret");
        AssertHas(html, "shown");
    }

    #endregion

    #region Dynamic assignment

    [Fact]
    public void NumericAssignmentToDeclaredString_IsAnError()
    {
        var parser = Parse("n$ = 'a'\nn$ = 5", debug: true);
        Assert.Equal("CPD-3201", Assert.Single(parser.Errors).Code);
    }

    [Fact]
    public void DynamicTarget_FeedsLaterMath()
    {
        var html = Run("n$ = 'a'\neval$(n$) = 5\nb = 2*a\n#val\nb");
        AssertHas(html, "10");
    }

    #endregion

    #region Text

    [Fact]
    public void Text_ExpandsNamesAndCalls()
    {
        var html = Run("s$ = 'Beam'\n'Title: s$ and ucase$(s$)");
        AssertHas(html, "Title: Beam and BEAM");
    }

    [Fact]
    public void Text_PlainTextIsKept()
    {
        AssertHas(Run("s$ = 'Beam'\n'Cost: 5 USD for s$"), "Cost: 5 USD for Beam");
    }

    [Fact]
    public void Heading_Expands()
    {
        AssertHas(Run("s$ = 'Beam'\n\"Design of s$\""), "<h1>Design of Beam");
    }

    [Fact]
    public void Text_IsExpandedOnEveryLoopPass()
    {
        var html = Run("s$ = 'a'\n#for i = 1 : 2\ns$ = s$ + 'b'\n'Now s$\n#loop");
        AssertHas(html, "Now ab");
        AssertHas(html, "Now abb");
    }

    [Fact]
    public void Html_Expands()
    {
        var html = Run("s$ = 'Beam'\n#html\n<b>s$</b>\n#end html");
        AssertHas(html, "<b>Beam</b>");
    }

    [Fact]
    public void Html_EncodesMarkup()
    {
        AssertHas(Run("s$ = '<b>x</b>'\n#html\ns$\n#end html"), "&lt;b&gt;x&lt;/b&gt;");
    }

    [Theory]
    [InlineData("s$ = '5'\n#val\n5 ≡ s$")]
    [InlineData("s$ = '5'\nn = 2 + 3\n#val\nn ≡ s$")]
    [InlineData("s$ = '5'\nn = 4\n#val\nn ≠ s$")]
    [InlineData("s$ = '5'\nn = 4\na = n ≡ s$")]
    public void Comparison_NumberWithText_IsAnError(string code) =>
        Assert.Equal("CPD-3219", Assert.Single(Parse(code, debug: true).Errors).Code);

    [Fact]
    public void Markdown_Expands()
    {
        var html = Run("s$ = 'Beam'\n#markdown\n# Title s$\n#end markdown");
        AssertHas(html, "Title Beam");
    }

    [Fact]
    public void Text_EncodesValue()
    {
        AssertHas(Run("s$ = '<b>x</b>'\n'v: s$"), "v: &lt;b&gt;x&lt;/b&gt;");
    }

    #endregion

    #region Plot, continuation and macroCalls

    [Fact]
    public void Plot_RangeWithString()
    {
        var parser = Parse("s$ = '3'\n$Plot{x^2 @ x = 0 : val$(s$)}", debug: true);
        Assert.Empty(parser.Errors);
        AssertHas(parser.HtmlResult, "class=\"plot\"");
    }

    [Fact]
    public void LineContinuation_JoinsLiteral()
    {
        AssertHas(Run("x$ = '123 _\n456'\nx$"), "<p>123456</p>");
    }

    [Fact]
    public void UnterminatedLiteral_IsReported()
    {
        var parser = Parse("x$ = 'abc", debug: true);
        Assert.Contains(parser.Errors, e => e.Code == "CPD-3211");
    }

    [Fact]
    public void MacroCallsOff_LeavesDollarAlone()
    {
        var code = "#settings {\"macroCalls\": \"off\"}\n'<script>var a$ = 1;</script>\nx$ = 'q'\n#end settings";
        var html = Run(code);
        AssertHas(html, "var a$ = 1;");
    }

    [Fact]
    public void MacroCallsOff_DoesNotExpandNames()
    {
        var code = "s$ = 'Beam'\n#settings {\"macroCalls\": \"off\"}\n'Name: s$\n#end settings\n'Name: s$";
        var html = Run(code);
        AssertHas(html, "Name: s$");
        AssertHas(html, "Name: Beam");
    }

    [Fact]
    public void MacroCallsOff_AppliesInUntakenBranches()
    {
        var code = "s$ = 'Beam'\n#if 0\n#settings {\"macroCalls\": \"off\"}\n#end if\n'Name: s$\n";
        AssertHas(Run(code), "Name: s$");
    }

    #endregion

    #region Errors

    [Fact]
    public void WrongArity_IsReported()
    {
        var parser = Parse("s$ = left$('abc')", debug: true);
        Assert.Contains(parser.Errors, e => e.Code == "CPD-3302");
    }

    [Fact]
    public void UndefinedAtRuntime_IsReported()
    {
        var parser = Parse("#if 0\ns$ = 'a'\n#end if\nx = s$ ≡ 'a'", debug: true);
        Assert.Contains(parser.Errors, e => e.Code == "CPD-3303");
    }

    [Fact]
    public void SubstitutedLine_ErrorCoversTheWholeToken()
    {
        var parser = Parse("s$ = 'abc'\nx = s$ + * 2", debug: true);
        var error = Assert.Single(parser.Errors);
        Assert.Equal(2, error.SourceLine);
        Assert.Equal(0, error.StartColumn);
        Assert.Equal("x = s$ + * 2".Length, error.EndColumn);
    }

    [Fact]
    public void StringAssignmentError_CoversTheWholeLine()
    {
        var parser = Parse("s$ = 'a' + 1 / 'x'", debug: true);
        var error = Assert.Single(parser.Errors);
        Assert.Equal(0, error.StartColumn);
    }

    #endregion

    #region Trace

    [Fact]
    public void Trace_RecordsStringAssignment()
    {
        var parser = Parse("s$ = 'abc'\nx = 1", debug: true);
        Assert.True(parser.Trace.Variables.TryGetValue("s$", out var variable));
        Assert.Equal(TraceValueKind.String, variable.FinalKind);
        Assert.Equal(1, variable.FirstLine);
        Assert.Equal("'abc'", variable.FirstExpression);
    }

    #endregion

    #region Culture

    private static void InCulture(string name, Action action)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("bg-BG")]
    [InlineData("tr-TR")]
    public void StringOfNumber_AlwaysWritesDot(string culture)
    {
        InCulture(culture, () => AssertHas(Run("s$ = string$(1.5)\ns$"), "<p>1.5</p>"));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("bg-BG")]
    [InlineData("tr-TR")]
    public void Val_ReadsDotInEveryCulture(string culture)
    {
        InCulture(culture, () => AssertHas(Run("#val\nval$('1.5') + 1"), "2.5"));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("bg-BG")]
    public void Val_ReadsSystemSeparator(string culture)
    {
        InCulture(culture, () => AssertHas(Run("#val\nval$('1,5') + 1"), "2.5"));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("bg-BG")]
    [InlineData("tr-TR")]
    public void StringValRoundTrip(string culture)
    {
        InCulture(culture, () => AssertHas(Run("x = 2.25\ns$ = string$(x)\n#val\nval$(s$) * 2"), "4.5"));
    }

    [Fact]
    public void Turkish_UCaseIsInvariant()
    {
        InCulture("tr-TR", () =>
        {
            AssertHas(Run("ucase$('i')"), "<p>I</p>");
            AssertHas(Run("lcase$('I')"), "<p>i</p>");
        });
    }

    #region Literal context

    [Fact]
    public void ConditionStartingWithCommentQuote_IsNotALiteral()
    {
        var parser = Parse("a = 1\nb = 2\n#if '<!--'b < a'-->\n'yes\n#else\n'no\n#end if");
        AssertHas(parser.HtmlResult, "no");
        AssertNo(parser.HtmlResult, "yes");
        AssertNo(parser.HtmlResult, "class=\"err\"");
    }

    [Theory]
    [InlineData("s$ = 'x'\nr = 'x' != s$\nr", "= 0</span>")]
    [InlineData("s$ = 'x'\nr = 'y' == s$\nr", "= 0</span>")]
    [InlineData("s$ = 'x'\nr = 'x' == s$\nr", "= 1</span>")]
    [InlineData("r = 'x' != 'y'\nr", "= 1</span>")]
    [InlineData("r = 'x' == 'y'\nr", "= 0</span>")]
    public void LiteralOnTheLeft_IsComparedAsString(string code, string expected)
    {
        var html = Run(code);
        AssertNo(html, "class=\"err\"");
        AssertHas(html, expected);
    }

    [Theory]
    [InlineData("trim$('  x  ') + '|'", "<p>x|</p>")]
    [InlineData("s$ = 'a'\ns$ + 'x'", "<p>ax</p>")]
    [InlineData("s$ = 'a'\ns$ + 'x' + s$", "<p>axa</p>")]
    public void BareStringExpression_OutputsText(string code, string expected)
    {
        var html = Run(code);
        AssertNo(html, "class=\"err\"");
        AssertHas(html, expected);
    }

    [Fact]
    public void QuoteAfterTextSegment_IsNotALiteral()
    {
        var html = Run("s$ = 'a'\nx = 1'm' + 'note'");
        AssertNo(html, "'note'");
    }

    [Theory]
    [InlineData("x = q$ + 1")]
    [InlineData("x = q$")]
    [InlineData("x = 1 + q$ + 2")]
    [InlineData("s$ = 'a'\nx = s$ + q$")]
    public void UndefinedName_ReportsTheSameWhenChecked(string code)
    {
        var errors = new ExpressionParser().Check(code);
        var error = Assert.Single(errors);
        Assert.Equal("CPD-3303", error.Code);
        Assert.Equal("Macro or string variable not defined: q$.", error.Message);
    }

    [Fact]
    public void UndefinedName_ReportsTheSameWhenRun()
    {
        var parser = Parse("#if 0\ns$ = 'a'\n#end if\nx = s$ + 'a'", debug: true);
        var error = Assert.Single(parser.Errors);
        Assert.Equal(("CPD-3303", "Macro or string variable not defined: s$."), (error.Code, error.Message));
    }

    #endregion

    #endregion
}
