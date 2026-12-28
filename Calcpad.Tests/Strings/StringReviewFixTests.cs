using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests;

public class StringReviewFixTests
{
    private static ExpressionParser Parse(string code, bool check = false, bool calculate = true,
        Dictionary<string, string> overrides = null)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true, EnableUi = overrides is not null, UiOverrides = overrides };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded, calculate, getXml: false);

        return parser;
    }

    private static string[] Lint(string code) =>
        new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics
            .Where(d => d.Severity == LinterSeverity.Error)
            .Select(d => d.Code)
            .Distinct()
            .ToArray();

    private static string Run(string code)
    {
        var p = Parse(code);
        Assert.Empty(p.Errors);
        Assert.Empty(Parse(code, check: true).Errors);
        Assert.Empty(Lint(code));
        return p.HtmlResult;
    }

    private static void AssertError(string code, string expected)
    {
        Assert.Equal(expected, Assert.Single(Parse(code).Errors).Code);
        Assert.Equal(expected, Assert.Single(Parse(code, check: true).Errors).Code);
        Assert.Equal([expected], Lint(code));
    }

    [Theory]
    [InlineData("$Plot{x @ x = 0 : 1}'caption")]
    [InlineData("$Map{x*y @ x = 0 : 1 & y = 0 : 1}\"caption")]
    [InlineData("s$ = 'a'\n$Plot{x @ x = 0 : 1}' s$")]
    [InlineData("s$ = 'x'\n$Plot{eval$(s$) @ x = 0 : 1}")]
    public void Plot_WithoutCalculation_IsShown(string code) =>
        Assert.Matches("<img|<svg|\\$Plot|class = \"eq\"", Parse(code, calculate: false).HtmlResult);

    [Theory]
    [InlineData("$Plot{x @ x = 0 : 1}' Member 's$")]
    [InlineData("$Map{x*y @ x = 0 : 1 & y = 0 : 1}' Member 's$")]
    public void Plot_IgnoresTextAfterTheBrace(string line) => Run("s$ = 'q'\n" + line);

    [Theory]
    [InlineData("typeOf$(zzz)")]
    [InlineData("x$ = typeOf$(zzz)\n'x$")]
    [InlineData("'typeOf$(zzz)")]
    [InlineData("x$ = typeOf$(zzz + 1)\n'x$")]
    public void TypeOf_AnUnknownName_IsNotAnError(string code) => Assert.Contains("undefined", Run(code));

    [Fact]
    public void TypeOf_DoesNotHideAnotherUndefinedName() =>
        AssertError("s$ = typeOf$(zzz)\nx = yy", "CPD-3301");

    [Theory]
    [InlineData("t$ = ['a']\n'Table: 't$")]
    [InlineData("t$ = ['a'; 'b']\n'x: 'transposeT$(t$)")]
    [InlineData("t$ = ['a']\n\"Table: \"t$")]
    public void Linter_ATableAfterAClosedText_IsNotInText(string code) => Run(code);

    [Theory]
    [InlineData("s$ = 'x'\n#if (s$)\n'yes\n#end if")]
    [InlineData("s$ = 'x'\n#if ((s$) + 'a') 'c\n'yes\n#end if")]
    [InlineData("s$ = 'x'\n#while ((s$))\n'yes\ns$ = ''\n#loop")]
    [InlineData("s$ = ''\n#if ('false')\n#else\n'yes\n#end if")]
    [InlineData("s$ = 'x'\n#if 1 > 2\n#else if (('a'))\n'yes\n#end if")]
    public void Condition_InParentheses_IsATextCondition(string code) => Assert.Contains("yes", Run(code));

    [Theory]
    [InlineData("3eval$('2')")]
    [InlineData("a$ = '1'\nx = 3eval$(a$)")]
    [InlineData("a$ = '1'\nx = eval$(a$)eval$(a$)")]
    [InlineData("a$ = '1.'\nx = eval$(a$)5")]
    [InlineData("a$ = '.5'\nx = 2eval$(a$)")]
    public void Eval_CannotExtendANumber(string code) =>
        Assert.Equal("CPD-3220", Assert.Single(Parse(code).Errors).Code);

    [Theory]
    [InlineData("u$ = 'm'\nx = 5 eval$(u$)")]
    [InlineData("a$ = '5'\nx = 2*eval$(a$)")]
    public void Eval_ApartFromANumber_Works(string code) => Run(code);

    [Theory]
    [InlineData("s$ = 'a'\n#for i = 1 : eval$(s$ + '_n = 2')\n#loop\nx = a_n")]
    [InlineData("s$ = 'a'\n#repeat eval$(s$ + '_r = 2')\n#loop\nx = a_r")]
    [InlineData("s$ = 'a'\n#if eval$(s$ + '_m = 2') > 0\n#end if\nx = a_m")]
    public void Check_NotesNamesEvalCreatesInAHeader(string code) => Run(code);

    [Theory]
    [InlineData("#for i = 1 : 2\n#loop")]
    [InlineData("#repeat 2\n#loop")]
    public void LoopHeader_HasNoExtraSpace(string code) =>
        Assert.Contains("</span></p>", Parse(code, calculate: false).HtmlResult);

    [Theory]
    [InlineData("hide$debug = 0", 0, 5)]
    [InlineData("g = 1intest$('a')", 5, 12)]
    public void UndefinedMacro_IsUnderlinedAtItsName(string line, int start, int end)
    {
        var found = new CalcpadLinter().Lint(new ContentResolver().GetStagedContent("s$ = 'x'\n" + line)).Diagnostics;
        var error = Assert.Single(found, d => d.Code == "CPD-3303");
        Assert.Equal((start, end), (error.Column, error.EndColumn));
    }

    #region htmltable$ class

    private const string Table = "t$ = ['a']\n";

    [Theory]
    [InlineData("", "<table class=\"bordered\">")]
    [InlineData("; 0; 'wide'", "<table class=\"wide\">")]
    [InlineData("; 0; 'bordered wide'", "<table class=\"bordered wide\">")]
    [InlineData("; 0; ''", "<table>")]
    [InlineData("; 0; '   '", "<table>")]
    [InlineData("; 0; '\"<'", "<table class=\"&quot;&lt;\">")]
    public void HtmlTable_TakesAClass(string args, string tag)
    {
        Assert.Contains(tag, Run($"{Table}htmltable$(t${args})"));
        Assert.Contains(tag, Run($"{Table}#markdown\nhtmltable$(t${args})\n#end markdown"));
    }

    [Fact]
    public void HtmlTable_ClassFromAStringVariableOrAnOverride()
    {
        Assert.Contains("<table class=\"wide\">", Run(Table + "c$ = 'wide'\n'T: htmltable$(t$; 0; c$)"));
        Assert.Contains("<table class=\"wide\">", Run(Table + "'T: htmltable$(t$; 0; \"wide\")"));
        var p = Parse(Table + "#UI c$ = 'a'\n'htmltable$(t$; 0; c$)", overrides: new() { ["c$:1"] = "\"><script>" });
        Assert.Contains("<table class=\"&quot;&gt;&lt;script&gt;\">", p.HtmlResult);
    }

    [Theory]
    [InlineData("htmltable$(t$; 0; 5)")]
    [InlineData("htmltable$(t$; 0; t$)")]
    [InlineData("htmltable$(t$; 0; len$('a'))")]
    [InlineData("h$ = htmltable$(t$; 0; 5)")]
    [InlineData("'T: htmltable$(t$; 0; 5)")]
    [InlineData("#html\nhtmltable$(t$; 0; t$)\n#end html")]
    [InlineData("htmltable$(t$; 0; 'a'; 'b')")]
    public void HtmlTable_ClassMustBeAText(string line) => AssertError(Table + line, "CPD-3302");

    #endregion
}
