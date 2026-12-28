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
    [InlineData("#UI {\"type\": \"datagrid\"} a$ = 'x'")]
    [InlineData("#UI {\"type\": \"entry\"} a$ = ['x'; 'y']")]
    [InlineData("#UI {\"type\": \"checkbox\"} a$ = ['x'; 'y']")]
    [InlineData("#UI {\"rows\": 2} a$ = 'x'")]
    [InlineData("#UI {\"rows\": 1000, \"columns\": 1000} a$ = ['x'; 'y']")]
    [InlineData("#UI a$ = ['x'; 'y']; b$ = 'z'")]
    [InlineData("#UI a$ = 'x'; b = 2")]
    [InlineData("#UI {\"mode\": \"text\"} a$ = 'x'")]
    public void Invalid_IsReported(string code) =>
        Assert.NotEmpty(Errors(code));

    [Theory]
    [InlineData("'true'", null, true)]
    [InlineData("'TRUE'", null, true)]
    [InlineData("'1'", null, true)]
    [InlineData("'0'", null, false)]
    [InlineData("'yes'", null, false)]
    [InlineData("''", null, false)]
    [InlineData("'false'", "1", true)]
    [InlineData("'false'", "True", true)]
    [InlineData("'true'", "0", false)]
    [InlineData("'true'", "no", false)]
    public void StringCheckbox_GivesTrueOrFalse(string value, string entered, bool isChecked)
    {
        var overrides = entered is null ? null : new Dictionary<string, string> { ["f$:1"] = entered };
        foreach (var enableUi in new[] { true, false })
        {
            var p = Parse($"#UI {{\"type\": \"checkbox\"}} f$ = {value}\nf$", enableUi, overrides);
            Assert.Empty(p.Errors);
            Assert.Equal(enableUi && isChecked, p.HtmlResult.Contains(" checked>"));
            Assert.Contains($">{(isChecked ? "true" : "false")}</p>", p.HtmlResult);
        }
    }

    [Theory]
    [InlineData("1", "1")]
    [InlineData("0", "0")]
    public void NumberCheckbox_GivesANumber(string value, string expected)
    {
        var p = Parse($"#UI {{\"type\": \"checkbox\"}} f = {value}\n#if f\n'on\n#else\n'off\n#end if", false, null);
        Assert.Empty(p.Errors);
        Assert.Contains(expected == "1" ? ">on " : ">off ", p.HtmlResult);
    }

    private const string Table = "#UI t$ = ['a'; 'b' | 'c'; 'd']\n";

    private static string Grid(ExpressionParser p)
    {
        Assert.Empty(p.Errors);
        var match = System.Text.RegularExpressions.Regex.Match(p.HtmlResult, "data-ui-values=\"([^\"]*)\"");
        return System.Text.RegularExpressions.Regex.Unescape(System.Web.HttpUtility.HtmlDecode(match.Groups[1].Value));
    }

    [Fact]
    public void Table_RendersADatagrid()
    {
        var p = Parse(Table + "join$(t$; '/')");
        Assert.Equal("[[\"a\",\"b\"],[\"c\",\"d\"]]", Grid(p));
        Assert.Contains("<div class=\"calcpad-ui-datagrid\" data-ui-var=\"t$:1\" data-ui-line=\"1\" data-ui-rows=\"2\" data-ui-columns=\"2\"", p.HtmlResult);
        Assert.Contains("data-ui-mode=\"string\"", p.HtmlResult);
        Assert.Contains(">a/b/c/d</p>", p.HtmlResult);
    }

    [Theory]
    [InlineData("#UI t$ = table$(1; 2)", "[[\"\",\"\"]]")]
    [InlineData("#UI {\"type\": \"datagrid\"} t$ = string$([1; 2])", "[[\"1\",\"2\"]]")]
    [InlineData("#UI {\"rows\": 3, \"columns\": 1} t$ = ['a'; 'b' | 'c'; 'd']", "[[\"a\"],[\"c\"],[\"\"]]")]
    [InlineData("#UI {\"rows\": 1} t$ = ['a'; 'b' | 'c'; 'd']", "[[\"a\",\"b\"]]")]
    [InlineData("#UI {\"columnHeaders\": [\"H\"]} t$ = ['<b>;|']", "[[\"<b>;|\"]]")]
    public void Table_DefaultsAndShape(string code, string expected) =>
        Assert.Equal(expected, Grid(Parse(code)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Table_OverrideReplacesTheCells(bool enableUi)
    {
        var p = Parse(Table + "t$(1; 2)\nt$(2; 1)\nt$(2; 2)", enableUi,
            new() { ["t$:1"] = "['x'; 'it''s' | 'p;q|]r'; 'ucase$(''n'')']" });
        Assert.Empty(p.Errors);
        Assert.Contains(">it&#39;s</p>", p.HtmlResult);
        Assert.Contains(">p;q|]r</p>", p.HtmlResult);
        Assert.Contains(">ucase$(&#39;n&#39;)</p>", p.HtmlResult);
        Assert.Equal(enableUi, p.HtmlResult.Contains("calcpad-ui-datagrid"));
    }

    [Theory]
    [InlineData("['x']", "[[\"x\",\"\"],[\"\",\"\"]]")]
    [InlineData("[ucase$('x'); 1]", "[[\"ucase$('x')\",\"1\"],[\"\",\"\"]]")]
    [InlineData("not a table", "[[\"a\",\"b\"],[\"c\",\"d\"]]")]
    public void Table_OverrideKeepsTheShape_AndIsNotCalculated(string value, string expected) =>
        Assert.Equal(expected, Grid(Parse(Table, true, new() { ["t$"] = value })));

    [Fact]
    public void Table_InCheckPass_IsATable()
    {
        Assert.Empty(Errors(Table + "x$ = t$(1; 1)\nu$ = transposeT$(t$)"));
        Assert.Contains(Errors("#UI t$ = ['a'; len$()]"), e => e.Code == "CPD-3302");
    }

    [Theory]
    [InlineData("x = 'test'", 0, 1)]
    [InlineData("  x_1 = \"test\"", 2, 5)]
    [InlineData("x = ['a'; 'b']", 0, 1)]
    [InlineData("#UI x = 'test'", 4, 5)]
    public void StringForANameWithoutDollar_PointsAtTheName(string line, int start, int end)
    {
        foreach (var check in new[] { false, true })
        {
            var error = Assert.Single(Errors(line, check));
            Assert.Equal("CPD-3217", error.Code);
            Assert.Equal((start, end), (error.StartColumn, error.EndColumn));
            Assert.Contains("$ instead of", error.Message);
        }
    }

    [Theory]
    [InlineData("x = 5 'mm'")]
    [InlineData("r = 'x' == 'y'")]
    [InlineData("s$ = 'x'\nr = 'x' ≠ s$")]
    [InlineData("s$ = '5'\nx = val$(s$)")]
    [InlineData("v = [val$('1'); 2]")]
    [InlineData("#UI 'b = 'b = 200mm', h = 'h = 400mm")]
    public void NumbersWithTextNearby_AreNotReported(string code)
    {
        foreach (var check in new[] { false, true })
            Assert.Empty(Errors(code, check));
    }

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

    [Fact]
    public void EscapedFooter_RunsCleanly_AndTheSavedValueStillApplies()
    {
        const string footer = "'<!--{\"uiOverrides\":{\"t\\u0024:1\":\"[\\u0027x\\u0027; \\u0027>\\u0027]\"}}-->";
        var code = "#UI t$ = ['a'; 'b']\njoin$(t$; '/')\n" + footer;
        var json = footer[5..^3];
        var overrides = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("uiOverrides")
            .EnumerateObject().ToDictionary(o => o.Name, o => o.Value.GetString());
        Assert.Equal("['x'; '>']", overrides["t$:1"]);
        foreach (var check in new[] { false, true })
            Assert.Empty(Parse(code, true, overrides, check).Errors);

        Assert.Contains(">x/&gt;</p>", Parse(code, true, overrides).HtmlResult);
        var lint = new Calcpad.Highlighter.Linter.CalcpadLinter().Lint(
            new Calcpad.Highlighter.ContentResolution.ContentResolver().GetStagedContent(code));
        Assert.Empty(lint.Diagnostics);
    }
}
