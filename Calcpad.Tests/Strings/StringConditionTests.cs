using Calcpad.Core;

namespace Calcpad.Tests;

public class StringConditionTests
{
    private const string Setup = "s$ = 'x'\ne$ = ''\nf$ = 'FalSE'\nz$ = '0'\nt$ = ['a'; 'false']\n";

    private static ExpressionParser Parse(string code, bool check = false, bool calculate = true) =>
        Parse(code, check, calculate, out _);

    private static ExpressionParser Parse(string code, bool check, bool calculate, out IReadOnlyList<CalcpadError> macroErrors)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        macroErrors = macros.Errors;
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded, calculate, getXml: false);

        return parser;
    }

    private static string Run(string code)
    {
        var p = Parse(code, false, true, out var macroErrors);
        Assert.Empty(macroErrors.Concat(p.Errors));
        Assert.Empty(Parse(code, check: true).Errors);
        return p.HtmlResult;
    }

    [Theory]
    [InlineData("'x'", true)]
    [InlineData("\"x\"", true)]
    [InlineData("'0'", true)]
    [InlineData("' '", true)]
    [InlineData("' false '", true)]
    [InlineData("''", false)]
    [InlineData("\"\"", false)]
    [InlineData("'false'", false)]
    [InlineData("\"False\"", false)]
    [InlineData("'FALSE'", false)]
    [InlineData("s$", true)]
    [InlineData("e$", false)]
    [InlineData("f$", false)]
    [InlineData("z$", true)]
    [InlineData("t$(1; 1)", true)]
    [InlineData("t$(1; 2)", false)]
    [InlineData("e$ + e$", false)]
    [InlineData("'fal' + 'se'", false)]
    [InlineData("e$ + 0", true)]
    [InlineData("lcase$('FALSE')", false)]
    [InlineData("string$(0)", true)]
    [InlineData("s$ 'comment", true)]
    [InlineData("s$ \"comment", true)]
    [InlineData("'false' 'comment", false)]
    [InlineData("\"false\" \"comment\"", false)]
    [InlineData("s$ ≡ 'x'", true)]
    [InlineData("f$ ≡ 'false'", false)]
    [InlineData("'a' == 'b'", false)]
    [InlineData("len$(e$)", false)]
    [InlineData("len$(s$) + 0", true)]
    [InlineData("find$('z'; s$)", false)]
    [InlineData("compare$(s$; s$)", false)]
    [InlineData("val$(z$)", false)]
    [InlineData("len$(s$) ≡ 1 'comment", true)]
    public void Condition_InIfElseIfAndWhile(string condition, bool expected)
    {
        var html = Run($"{Setup}#if {condition}\n'yes\n#else\n'no\n#end if");
        Assert.Equal(expected, html.Contains(">yes"));
        Assert.Equal(!expected, html.Contains(">no"));

        html = Run($"{Setup}#if 0\n'skipped\n#else if {condition}\n'yes\n#else\n'no\n#end if");
        Assert.Equal(expected, html.Contains(">yes"));

        html = Run($"{Setup}#while {condition}\n'yes\n#break\n#loop\n'done");
        Assert.Equal(expected, html.Contains(">yes"));
        Assert.Contains("done", html);
    }

    [Theory]
    [InlineData("#if \"false\"\n'yes\n#else\n'no\n#end if", ">no")]
    [InlineData("#if \"\"\n'yes\n#else\n'no\n#end if", ">no")]
    [InlineData("a = 1\n#if 'x'\n'yes\n#end if", ">yes")]
    public void Literal_WorksWithNoStringInTheFile(string code, string expected) =>
        Assert.Contains(expected, Run(code));

    [Fact]
    public void While_IsTestedOnEachPass()
    {
        var html = Run("s$ = 'go'\nn = 0\n#while s$\nn = n + 1\n#if n ≡ 3\ns$ = 'false'\n#end if\n#loop\n'n ='n");
        Assert.Contains("= 3", html);
        Assert.DoesNotContain("= 4", html);
        html = Run("s$ = 'go'\nn = 0\n#while s$ 'c\nn = n + 1\ns$ = ''\n#continue\n#loop\nn");
        Assert.Contains("= 1", html);
    }

    [Theory]
    [InlineData("x = 1\n#if x > 0 'comment\n'yes\n#end if")]
    [InlineData("x = 1\n#if x \"comment\"\n'yes\n#end if")]
    [InlineData("s$ = 'x'\nx = 2\n#if s$ ≡ 'x' ∧ x > 1\n'yes\n#end if")]
    [InlineData("s$ = 'sqr'\n#if eval$(s$)(4) ≡ 2\n'yes\n#end if")]
    [InlineData("s$ = '1'\n#if 1 < 2 + val$(s$)\n'yes\n#end if")]
    [InlineData("#if 'label 'x = 1\n'yes\n#end if")]
    public void MathConditions_AreUnchanged(string code) =>
        Assert.Contains(">yes", Run(code));

    [Fact]
    public void ElseAndEndIf_KeepAQuotedComment()
    {
        var html = Run("#if 0\n'no\n#else 'a'\n'yes\n#end if 'b'");
        Assert.Contains(">yes", html);
        Assert.DoesNotContain(">no", html);
    }

    [Theory]
    [InlineData("#hide", "f$", true)]
    [InlineData("#hide", "ucase$(s$)", false)]
    [InlineData("#hide", "t$(1; 2)", true)]
    [InlineData("#hide", "s$ 'comment", false)]
    [InlineData("#hide", "e$", true)]
    public void DirectiveCondition(string keyword, string condition, bool shown) =>
        Assert.Equal(shown, Run($"{Setup}{keyword} {condition}\n'visible\n#end hide").Contains(">visible"));

    // As before strings could be conditions: math, so a word is an error
    [Theory]
    [InlineData("#hide 'note'", true)]
    [InlineData("#hide \"note\"", true)]
    [InlineData("#val ''", true)]
    [InlineData("#noc 'note'", true)]
    public void QuotedDirectiveCondition_IsNotAText(string line, bool isError)
    {
        var p = Parse($"{line}\n'visible\nx = 2 + 3");
        Assert.Equal(isError, p.Errors.Count > 0);
        Assert.Contains(">visible", p.HtmlResult);
        Assert.Contains("= 5", p.HtmlResult);
        var code = Assert.Single(p.Errors).Code;
        Assert.Equal(code, Assert.Single(Parse($"{line}\nx = 2", check: true).Errors).Code);
        var lint = new Calcpad.Highlighter.Linter.CalcpadLinter().Lint(
            new Calcpad.Highlighter.ContentResolution.ContentResolver().GetStagedContent(line));
        Assert.Equal(code, Assert.Single(lint.Diagnostics).Code);
    }

    [Theory]
    [InlineData("#if t$")]
    [InlineData("#while t$")]
    [InlineData("#hide t$")]
    public void BareTable_IsAnError(string line)
    {
        var p = Parse($"{Setup}{line}");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    [Theory]
    [InlineData("#if u$")]
    [InlineData("#if s$ + u$")]
    [InlineData("#if concat$(u$)")]
    [InlineData("#while u$")]
    [InlineData("#hide s$ + u$")]
    public void UndefinedName_IsReportedByRunAndCheck(string line)
    {
        foreach (var check in new[] { false, true })
        {
            var parser = Parse($"{Setup}{line}", check, true, out var macroErrors);
            Assert.Contains(macroErrors.Concat(parser.Errors), e => e.Code == "CPD-3303");
        }
    }

    [Fact]
    public void ShownCondition_IsTheTextAsWritten()
    {
        var html = Parse("s$ = 'x'\n#if s$ 'c\n#end if\n#if \"false\"\n#end if", calculate: false).HtmlResult;
        Assert.Contains("<span class=\"eq\"> s$</span>", html);
        Assert.Contains("&quot;false&quot;", html);
    }
}
