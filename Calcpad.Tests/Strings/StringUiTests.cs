using Calcpad.Core;

namespace Calcpad.Tests;

public class StringUiTests
{
    private static ExpressionParser Parse(string code, bool enableUi = true, Dictionary<string, string> overrides = null, bool check = false) =>
        Parse(code, enableUi, overrides, check, out _);

    private static List<CalcpadError> Errors(string code, bool check = true)
    {
        var p = Parse(code, true, null, check, out var macroErrors);
        return [.. macroErrors, .. p.Errors];
    }

    private static ExpressionParser Parse(string code, bool enableUi, Dictionary<string, string> overrides, bool check, out IReadOnlyList<CalcpadError> macroErrors)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        macroErrors = macros.Errors;
        var parser = new ExpressionParser { EnableUi = enableUi, UiOverrides = overrides, Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded, calculate: true, getXml: false);

        return parser;
    }

    private static string Run(string code, Dictionary<string, string> overrides = null) =>
        Parse(code, true, overrides).HtmlResult;

    [Fact]
    public void Entry_RendersATextInput_AndTheStringIsDeclared()
    {
        var p = Parse("#UI greeting$ = 'hello'\nupper$ = ucase$(greeting$)\nupper$\nlen$(greeting$)");
        Assert.Empty(p.Errors);
        var html = p.HtmlResult;
        Assert.Contains("<input type=\"text\"", html);
        Assert.Contains("data-ui-type=\"entry\"", html);
        Assert.Contains("data-ui-mode=\"string\"", html);
        Assert.Contains("data-ui-var=\"greeting$:1\"", html);
        Assert.Contains("value=\"hello\"", html);
        Assert.Contains(">HELLO</p>", html);
        Assert.Contains("5 = 5", html);
    }

    [Fact]
    public void DoubleQuotedDefault_IsAccepted()
    {
        var p = Parse("#UI msg$ = \"hi there\"");
        Assert.Empty(p.Errors);
        Assert.Contains("value=\"hi there\"", p.HtmlResult);
    }

    [Fact]
    public void Concatenation_AsTheDefault()
    {
        var p = Parse("a$ = 'John'\n#UI full$ = a$ + ' Doe'\nfull$");
        Assert.Empty(p.Errors);
        Assert.Contains("value=\"John Doe\"", p.HtmlResult);
    }

    [Theory]
    [InlineData("name$:1")]
    [InlineData("name$")]
    public void Override_ReplacesTheValue_ByKeyOrName(string key)
    {
        var html = Run("#UI name$ = 'hello'\nname$", new() { [key] = "world" });
        Assert.Contains("value=\"world\"", html);
        Assert.DoesNotContain("value=\"hello\"", html);
        Assert.Contains(">world</p>", html);
    }

    [Fact]
    public void Override_WithQuotes_CannotBreakTheString()
    {
        var p = Parse("#UI s$ = 'x'\nn = len$(s$)\nn", true, new() { ["s$"] = "it's \"a\" '; evil = 1" });
        Assert.Empty(p.Errors);
        Assert.Contains("= 20", p.HtmlResult);
    }

    [Fact]
    public void Override_WithHtml_IsEscapedInTheInput()
    {
        var html = Run("#UI s$ = 'x'\ns$", new() { ["s$"] = "\"><script>alert(1)</script>" });
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("value=\"&quot;>&lt;script>alert(1)&lt;/script>\"", html);
    }

    [Fact]
    public void Default_WithHtml_IsEscapedInTheInput()
    {
        var html = Run("#UI s$ = '\"><img src=x>'");
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;img src=x>", html);
    }

    [Fact]
    public void Dropdown_SelectsTheMatchingValue()
    {
        var p = Parse("#UI {\"type\": \"dropdown\", \"keys\": [\"Red\", \"Blue\"], \"values\": [\"red\", \"blue\"]} c$ = 'blue'\nc$");
        Assert.Empty(p.Errors);
        Assert.Contains("<select", p.HtmlResult);
        Assert.Contains("<option value=\"red\">Red</option>", p.HtmlResult);
        Assert.Contains("<option value=\"blue\" selected>Blue</option>", p.HtmlResult);
    }

    [Fact]
    public void Dropdown_OverrideChangesTheSelectionAndTheString()
    {
        var html = Run("#UI {\"type\": \"dropdown\", \"keys\": [\"Red\", \"Blue\"], \"values\": [\"red\", \"blue\"]} c$ = 'blue'\nc$",
            new() { ["c$"] = "red" });
        Assert.Contains("<option value=\"red\" selected>Red</option>", html);
        Assert.Contains(">red</p>", html);
    }

    [Fact]
    public void Dropdown_ValuesAreEscaped()
    {
        var html = Run("#UI {\"type\": \"dropdown\", \"keys\": [\"<b>\"], \"values\": [\"\\\"x\\\"\"]} c$ = 'y'");
        Assert.Contains("value=\"&quot;x&quot;\"", html);
        Assert.Contains("&lt;b&gt;", html);
    }

    [Fact]
    public void Radio_ChecksTheMatchingValue()
    {
        var p = Parse("#UI {\"type\": \"radio\", \"keys\": [\"A\", \"B\"], \"values\": [\"a\", \"b\"]} r$ = 'b'");
        Assert.Empty(p.Errors);
        Assert.Contains("value=\"b\" checked", p.HtmlResult);
    }

    [Fact]
    public void StyleIsApplied()
    {
        var html = Run("#UI {\"style\": \"wide\"} s$ = 'x'");
        Assert.Contains("calcpad-ui-input wide", html);
    }

    [Fact]
    public void ReportMode_ShowsNothingMoreThanAPlainAssignment()
    {
        var plain = Parse("s$ = 'x'\ns$", false).HtmlResult;
        var ui = Parse("#UI s$ = 'x'\ns$", false).HtmlResult;
        Assert.Equal(System.Text.RegularExpressions.Regex.Replace(plain, "line-\\d+|data-source-line=\"\\d+\"", ""),
            System.Text.RegularExpressions.Regex.Replace(ui, "line-\\d+|data-source-line=\"\\d+\"", ""));
        Assert.DoesNotContain("<input", ui);
    }

    [Fact]
    public void SkippedBranch_DoesNotAssign_ButStaysDeclared()
    {
        var p = Parse("#if 0\n#UI s$ = 'skipped'\n#end if\ns$ = 'kept'\ns$");
        Assert.Empty(p.Errors);
        Assert.Contains(">kept</p>", p.HtmlResult);
        Assert.DoesNotContain("skipped", p.HtmlResult);
    }

    [Fact]
    public void ExplicitStringMode_IsAccepted()
    {
        var p = Parse("#UI {\"mode\": \"string\"} s$ = 'x'");
        Assert.Empty(p.Errors);
        Assert.Contains("value=\"x\"", p.HtmlResult);
    }

    [Theory]
    [InlineData("#UI {\"mode\": \"string\"} a = 1")]
    [InlineData("#UI {\"mode\": \"number\"} a$ = 'x'")]
    [InlineData("#UI a$ = 1")]
    [InlineData("#UI {\"type\": \"checkbox\"} a$ = 'x'")]
    [InlineData("#UI {\"type\": \"datagrid\"} a$ = 'x'")]
    [InlineData("#UI a$ = ['x'; 'y']")]
    [InlineData("#UI a$ = 'x'; b = 2")]
    [InlineData("#UI {\"mode\": \"text\"} a$ = 'x'")]
    public void Invalid_IsReported(string code) =>
        Assert.NotEmpty(Errors(code));

    [Fact]
    public void CheckPass_RegistersTheName()
    {
        Assert.Empty(Errors("#UI s$ = 'x'\nlen$(s$)\nt$ = s$ + '!'\nt$"));
        Assert.Empty(Errors("#UI s$ = 'x'\nlen$(s$)\nt$ = s$ + '!'\nt$", check: false));
    }

    [Fact]
    public void CheckPass_FlagsATypoedName()
    {
        Assert.Contains(Errors("#UI s$ = 'x'\nlen$(z$)"), e => e.Code == "CPD-3303");
    }

    [Fact]
    public void Numeric_IsUnchanged()
    {
        var html = Run("#UI x = 5\nx * 2");
        Assert.Contains("data-ui-var=\"x:1\"", html);
        Assert.DoesNotContain("data-ui-mode=\"string\"", html);
    }

    [Fact]
    public void InALoop_EachPassHasItsOwnKey()
    {
        var html = Run("#repeat 2\n#UI s$ = 'x'\n#loop");
        Assert.Contains("data-ui-var=\"s$:1:1\"", html);
        Assert.Contains("data-ui-var=\"s$:1:2\"", html);
    }

    [Fact]
    public void MacroParser_RegistersTheNameBeforeAMacroSplitsIt()
    {
        Assert.DoesNotContain(Errors("#def n$ = 1\n#UI an$ = 'x'\nlen$(an$)", false), e => e.Code == "CPD-3303");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoAssignmentsOnAUiStringLine_ReportTheOnlyAssignmentError(bool check)
    {
        var errors = Errors("#UI u$ = 'a'; v$ = 'b'", check);
        var error = Assert.Single(errors);
        Assert.Contains("only that one assignment", error.Message);
        Assert.NotEqual("CPD-3303", error.Code);
    }

    [Theory]
    [InlineData("rr$ = [1; 2]")]
    [InlineData("rr$ = 5")]
    [InlineData("rr$ = 3 + 4")]
    public void NumericValueForAStringName_ReportsThatItNeedsAStringOrTable(string line)
    {
        foreach (var check in new[] { false, true })
        {
            var error = Assert.Single(Errors(line, check));
            Assert.Equal("CPD-3201", error.Code);
            Assert.Contains("needs a string or table value", error.Message);
        }
    }

    [Fact]
    public void UndefinedStringOnTheRight_IsStillUndefined()
    {
        var error = Assert.Single(Errors("rr$ = undef$"));
        Assert.Equal("CPD-3303", error.Code);
    }
}
