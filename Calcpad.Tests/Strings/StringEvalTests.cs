using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests;

public class StringEvalTests
{
    private static ExpressionParser Parse(string code, bool check = false, Dictionary<string, string> overrides = null)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true, EnableUi = overrides is not null, UiOverrides = overrides };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded, calculate: true, getXml: false);

        return parser;
    }

    private static string Run(string code)
    {
        var p = Parse(code);
        Assert.Empty(p.Errors);
        Assert.Empty(Parse(code, check: true).Errors);
        Assert.Empty(Lint(code));
        return p.HtmlResult;
    }

    private static string[] Lint(string code) =>
        new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics
            .Where(d => d.Severity == LinterSeverity.Error)
            .Select(d => d.Code)
            .Distinct()
            .ToArray();

    private static string Value(string code, string expression)
    {
        var html = Run($"{code}\n#val\n{expression}");
        return System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ").Trim().Split(' ', '\n')[^1];
    }

    // Run, check, and lint give the same single code
    private static string AssertError(string code, string expected)
    {
        var run = Parse(code);
        var error = Assert.Single(run.Errors);
        Assert.Equal(expected, error.Code);
        Assert.Equal(expected, Assert.Single(Parse(code, check: true).Errors).Code);
        Assert.Equal([expected], Lint(code));
        return error.Message;
    }

    #region 1. eval$

    [Theory]
    [InlineData("s$ = 'abc'\neval$('var_' + s$) = 1", "var_abc", "1")]
    [InlineData("e$ = '2 + 3'", "eval$(e$)", "5")]
    [InlineData("f$ = 'sqr'", "eval$(f$)(16)", "4")]
    [InlineData("s$ = 'f'\neval$(s$ + '_1')(x) = x*2", "f_1(4)", "8")]
    [InlineData("u$ = 'm'\nL = 5 eval$(u$)", "L|cm", "500")]
    [InlineData("e$ = 'x*2'\nf(x) = eval$(e$)", "f(4)", "8")]
    [InlineData("n$ = '3'\ns = 0\n#for i = 1 : eval$(n$)\ns = s + 1\n#loop", "s", "3")]
    [InlineData("n$ = '3'\ns = 0\n#repeat eval$(n$)\ns = s + 1\n#loop", "s", "3")]
    [InlineData("c$ = 's < 3'\ns = 0\n#while eval$(c$)\ns = s + 1\n#loop", "s", "3")]
    [InlineData("n$ = '4'\n#round eval$(n$)\nx = 1.23456", "x", "1.2346")]
    [InlineData("t$ = string$(eval$('2*3'))", "val$(t$)", "6")]
    [InlineData("n$ = '2'\nr$ = left$('hello'; eval$(n$))", "len$(r$)", "2")]
    public void Eval_PastesItsText(string setup, string expression, string expected) =>
        Assert.Equal(expected, Value(setup, expression));

    [Fact]
    public void Eval_WorksOnPlotLinesAndOnItsOwnLine()
    {
        Run("f$ = 'sqr'\n$Plot{eval$(f$)(x) @ x = 0 : 4}\n$Map{eval$(f$)(x + y) @ x = 0 : 1 & y = 0 : 1}");
        Assert.Contains("x", Run("e$ = 'x = 5'\neval$(e$)\nx"));
    }

    [Fact]
    public void Eval_ReadsTheTextAgainOnEachPass()
    {
        var html = Run("s = 0\nn = 0\n#repeat 3\nn = n + 1\ne$ = 's + ' + 10^n\ns = eval$(e$)\n#loop\n#val\ns");
        Assert.Contains("1110", html);
    }

    [Theory]
    [InlineData("x = eval$(5)")]
    [InlineData("n = 1\nx = eval$(n)")]
    [InlineData("x = eval$(eval$('1'))")]
    public void Eval_NeedsAText(string code) => AssertError(code, "CPD-3220");

    [Fact]
    public void Eval_IsAReservedName()
    {
        foreach (var (code, expected) in new[] { ("#def eval$ = 1", "CPD-2214"), ("eval$ = 'x'", "CPD-3212") })
        {
            var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
            macros.Parse(code, out _, null, 0, true);
            Assert.Equal(expected, Assert.Single(macros.Errors).Code);
            Assert.Equal([expected], Lint(code));
        }
    }

    #endregion

    #region 2. Limits

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("'a'")]
    [InlineData("\"a\"")]
    [InlineData("#val")]
    [InlineData("$Plot{x @ x = 0 : 1}")]
    [InlineData("$map{x}")]
    [InlineData("a$")]
    [InlineData("1 + eval$(1)")]
    public void Limits_FromAUiValue(string text)
    {
        var p = Parse("#UI q$ = '1'\nx = eval$(q$)", overrides: new() { ["q$:1"] = text });
        var error = Assert.Single(p.Errors);
        Assert.Equal("CPD-3220", error.Code);
        Assert.StartsWith("eval$ cannot run the text", error.Message);
    }

    [Theory]
    [InlineData("1\n2")]
    [InlineData("1 + a$")]
    [InlineData("'x'")]
    public void Limits_FromAFile(string text)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, text);
            var p = Parse($"#read q$ from {path} TYPE=X\nx = eval$(q$)");
            Assert.Equal("CPD-3220", Assert.Single(p.Errors).Code);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("x = eval$('')")]
    [InlineData("x = eval$('#val')")]
    [InlineData("x = eval$('$' + 'Plot')")]
    [InlineData("x = eval$('a' + '$')")]
    public void Limits_AreTheSameForLiterals(string code) => AssertError(code, "CPD-3220");

    [Theory]
    [InlineData("<script>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("1|<img src=x onerror=alert(1)>")]
    public void Markup_IsNeverRaw(string text)
    {
        var p = Parse("#UI q$ = '1'\nx = eval$(q$)", overrides: new() { ["q$:1"] = text });
        Assert.NotEmpty(p.Errors);
        Assert.DoesNotContain("<script", p.HtmlResult);
        Assert.DoesNotContain("<img", p.HtmlResult);
        Assert.All(p.Errors, e => Assert.DoesNotContain("<img", e.Message));
    }

    [Fact]
    public void TheMessage_IsPlainAndTheHtmlEncoded()
    {
        Assert.Contains("<b>#", AssertError("x = eval$('<b>#')", "CPD-3220"));
        Assert.DoesNotContain("<b>", Parse("x = eval$('<b>#')").HtmlResult.Split("errorHeader")[0]);
    }

    [Theory]
    [InlineData("s$ = '1'\n'v: eval$(s$)")]
    [InlineData("s$ = '1'\n\"v: eval$(s$)")]
    [InlineData("s$ = '1'\n'v: len$(left$(s$; eval$('1')))")]
    [InlineData("s$ = '1'\n#html\n<p>eval$(s$)</p>\n#end html")]
    [InlineData("s$ = '1'\n#markdown\n*eval$(s$)*\n#end markdown")]
    public void Eval_IsNotAllowedInText(string code) => AssertError(code, "CPD-3220");

    #endregion

    #region 3. Math

    [Theory]
    [InlineData("u$ = 'kN'\nF = 5 u$")]
    [InlineData("s$ = 'sin'\nx = s$(1)")]
    [InlineData("s$ = '1'\nx = s$ + 1")]
    [InlineData("s$ = '1'\ns$ + 1")]
    [InlineData("s$ = '1'\nx = s$")]
    [InlineData("s$ = '1'\nx = 2*ucase$(s$)")]
    [InlineData("s$ = '1'\nx = s$ + 'a'")]
    [InlineData("t$ = ['1'; '2']\nx = t$(1; 1)")]
    [InlineData("s$ = '1'\nf(x) = x\ny = f(s$)")]
    [InlineData("s$ = '1'\nx = 1\n#for i = 1 : s$\n#loop")]
    [InlineData("s$ = '1'\n#hide s$*2\n#end hide")]
    [InlineData("s$ = '1'\n#if s$*2\n#end if")]
    [InlineData("s$ = '1'\n$Plot{s$*x @ x = 0 : 1}")]
    public void Text_IsNotMath(string code)
    {
        var p = Parse(code);
        Assert.Contains(p.Errors, e => e.Code == "CPD-3218");
        Assert.Contains("eval$", p.Errors[0].Message);
        Assert.Contains("val$", p.Errors[0].Message);
        Assert.Contains(Parse(code, check: true).Errors, e => e.Code == "CPD-3218");
        Assert.Contains("CPD-3218", Lint(code));
    }

    [Theory]
    [InlineData("len$(s$)", "3")]
    [InlineData("val$(s$) + 1", "3.5")]
    [InlineData("find$('.'; s$)", "2")]
    [InlineData("instr$(1; s$; '5')", "3")]
    [InlineData("compare$(s$; s$)", "0")]
    public void NumberFunctions_WorkInMath(string expression, string expected) =>
        Assert.Equal(expected, Value("s$ = '2.5'", expression));

    [Fact]
    public void Tables_KeepTheirError()
    {
        AssertError("t$ = ['1'; '2']\nx = t$", "CPD-3216");
        AssertError("t$ = ['1'; '2']\nx = t$ + 1", "CPD-3216");
        AssertError("s$ = '1'\nx = s$(1; 1)", "CPD-3216");
        Assert.Contains("2", Run("t$ = ['1'; '2']\nt$\nM = val$(t$)\nM"));
    }

    #endregion

    #region 4. Conditions

    [Theory]
    [InlineData("s$", true)]
    [InlineData("eval$(s$)", false)]
    [InlineData("eval$(s$) ≡ 0", true)]
    [InlineData("eval$('1')", true)]
    public void Condition_EvalCalculatesTheContent(string condition, bool expected)
    {
        var html = Run($"s$ = '0'\n#if {condition}\n'yes\n#else\n'no\n#end if");
        Assert.Equal(expected, html.Contains(">yes"));
    }

    [Theory]
    [InlineData("eval$(c$)")]
    [InlineData("s$ > 0")]
    [InlineData("s$*1")]
    [InlineData("eval$('f(z) = z')")]
    public void FailedCondition_IsFalse_NotTheLastResult(string condition)
    {
        var p = Parse($"c$ = 'abc'\ns$ = '1'\nx = 5\n#if {condition}\n'yes\n#else\n'no\n#end if");
        Assert.Single(p.Errors);
        Assert.DoesNotContain(">yes", p.HtmlResult);
    }

    #endregion

    #region 5. Comparisons

    [Theory]
    [InlineData("s$ ≡ 'abc'", "1")]
    [InlineData("s$ ≠ 'abc'", "0")]
    [InlineData("s$ == 'ab' + 'c'", "1")]
    [InlineData("(s$) != 'x'", "1")]
    [InlineData("s$ ≡ 'x' ∨ len$(s$) ≡ 3", "1")]
    [InlineData("min(s$ ≡ 'abc'; 5)", "1")]
    [InlineData("s$ ≡ 'x' ≡ 0", "1")]
    public void Texts_CompareForEquality(string expression, string expected) =>
        Assert.Equal(expected, Value("s$ = 'abc'", expression));

    [Theory]
    [InlineData("#if s$ > 0\n#end if")]
    [InlineData("#if 'false' > 0\n#end if")]
    [InlineData("#if 5 ≡ 'x'\n#end if")]
    [InlineData("r = s$ ≡ 5")]
    [InlineData("r = 5 ≠ s$")]
    [InlineData("r = s$ < 'b'")]
    [InlineData("r = 'a' ≤ s$")]
    [InlineData("r = s$ ≥ s$")]
    [InlineData("r = len$(s$) ≡ s$")]
    [InlineData("r = s$ ≡ eval$('1')")]
    public void InvalidTypeComparison(string code) => AssertError($"s$ = 'abc'\n{code}", "CPD-3219");

    #endregion

    #region 6. Definitions

    [Theory]
    [InlineData("s$ = 1")]
    [InlineData("s$ = x > 1")]
    [InlineData("var_s$ = 1")]
    [InlineData("n$ = len$('ab')")]
    [InlineData("s$ = eval$('x')")]
    [InlineData("t$ = [1; 2]")]
    public void Number_ToAStringName_IsAnError(string line)
    {
        AssertError($"x = 2\n{line}", "CPD-3201");
        AssertError($"x = 2\ns$ = 'abc'\nt$ = ['a']\n{line}", "CPD-3201");
    }

    #endregion

    #region 7. Text

    [Fact]
    public void Text_StillInsertsTheContent()
    {
        var html = Run("s$ = '1+1'\n'v: s$\n\"h s$\ns$\n#html\n<i>s$</i>\n#end html\n#markdown\n**s$**\n#end markdown");
        Assert.Contains("v: 1+1", html);
        Assert.Contains(">1+1</i>", html);
        Assert.Contains("<strong>1+1</strong>", html);
    }

    #endregion

    #region 8. Lint and check

    [Theory]
    [InlineData("s$ = 'a'\nx = len$(s$) + zz")]
    [InlineData("s$ = 'a'\nx = len$(left$(s$; zz))")]
    [InlineData("s$ = 'a'\ns$ = 'b' + zz")]
    [InlineData("s$ = 'a'\nx = s$ ≡ 'a' + zz")]
    [InlineData("e$ = 'a'\nx = eval$(e$) + zz")]
    [InlineData("x = eval$('1') + zz")]
    [InlineData("eval$('v') = 1\nx = zz")]
    [InlineData("s$ = 'a'\neval$('var_' + s$) = 1\nx = zz")]
    [InlineData("s$ = 'a'\nx = var_b\neval$('var_' + s$) = 1")]
    public void UndefinedName_IsReported(string code)
    {
        Assert.Equal("CPD-3301", Assert.Single(Parse(code, check: true).Errors).Code);
        Assert.Contains("CPD-3301", Lint(code));
    }

    [Theory]
    [InlineData("s$ = 'a'\neval$('var_' + s$) = 1\nx = var_a + var_b")]
    [InlineData("s$ = 'a'\neval$(s$ + '_max') = 1\nx = a_max")]
    [InlineData("s$ = 'a'\neval$('f_' + s$)(t) = t\nx = f_a(1)")]
    [InlineData("s$ = 'a'\neval$(s$) = 1\nx = a + zz")]
    [InlineData("e$ = 'a = 1'\neval$(e$)\nx = a + zz\ny = f(1)")]
    public void Names_EvalMayCreate_AreNotReported(string code) =>
        Assert.Empty(Parse(code, check: true).Errors);

    [Theory]
    [InlineData("eval$('var_' + 'a') = 1\nx = var_a")]
    [InlineData("eval$('v = 2')\nx = v")]
    public void WholeLiteralName_IsDefined(string code) => Run(code);

    [Fact]
    public void Name_IsStillReportedBeforeEvalCreatesAny() =>
        Assert.Equal("CPD-3301", Assert.Single(Parse("e$ = 'a'\nx = zz\neval$(e$) = 1", check: true).Errors).Code);

    #endregion

    #region 9. Checkboxes

    [Theory]
    [InlineData("'0'", "off")]
    [InlineData("'1'", "on")]
    public void StringCheckbox_IsACondition(string value, string expected) =>
        Assert.Contains($">{expected} ", Run($"#UI {{\"type\": \"checkbox\"}} f$ = {value}\n#if f$\n'on\n#else\n'off\n#end if"));

    #endregion
}
