using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Calcpad.Tests;

public class StringReviewRoundTests
{
    private static ExpressionParser Parse(string code, bool check = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded);

        return parser;
    }

    private static string Run(string code)
    {
        var p = Parse(code);
        Assert.Empty(p.Errors);
        return p.HtmlResult;
    }

    private static LinterDiagnostic[] Lint(string code) =>
        [.. new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics];

    #region F1 element access after eval$

    [Theory]
    [InlineData("v = [1; 2]\ni$ = '2'\nx = v.eval$(i$)")]
    [InlineData("v1 = [1; 2]\ni$ = '2'\nx = v1.eval$(i$)")]
    [InlineData("v = [1; 2]\ni$ = '2'\nv.eval$(i$) = 5\nx = v.2")]
    [InlineData("v = [1; 2]\ni$ = '2'\n#for k = 1 : 2\nv.eval$(i$) = k\n#loop\nx = v.2")]
    [InlineData("v = [1; 2]\nn$ = 'v1'\nv1 = [3; 4]\nx = eval$(n$).2")]
    public void Eval_CanIndexAnElement(string code)
    {
        Run(code);
        Assert.Empty(Parse(code, true).Errors);
    }

    [Theory]
    [InlineData("x = 1.eval$('5')")]
    [InlineData("x = eval$('2').5")]
    [InlineData("x = 2 + 12.eval$('5')")]
    [InlineData("v = [1; 2]\nx = v.2eval$('1')")]
    public void Eval_StillCannotExtendANumber(string code) =>
        Assert.Contains(Parse(code).Errors, e => e.Code == "CPD-3220");

    #endregion

    #region F2 markdown size

    [Fact]
    public void Markdown_CountsOnlyTheValuesInItsBlock()
    {
        var block = "#markdown\nbig$\n#end markdown\n";
        var code = "big$ = space$(1500000)\n" + block + block + block + "#markdown\nthe end\n#end markdown";
        var p = Parse(code);
        Assert.Empty(p.Errors);
        Assert.Contains("the end", p.HtmlResult);
    }

    #endregion

    #region F3 values outside quotes

    private const string Payload = "s$ = ' autofocus onfocus=alert(1) x'\n";

    [Theory]
    [InlineData("'<input value=s$>")]
    [InlineData("'<input value=js$(s$)>")]
    [InlineData("'<input s$>")]
    [InlineData("'<input js$(s$)>")]
    [InlineData("'<input value=a-s$-b>")]
    [InlineData("#html\n<input\n value=s$>\n#end html")]
    [InlineData("#markdown\n<input value=s$>\n#end markdown")]
    public void ValueOutsideQuotes_CannotAddAnAttribute(string line)
    {
        var tag = Regex.Match(Run(Payload + line), "<input[^>]*>").Value;
        Assert.Contains("&#32;autofocus&#32;onfocus&#61;alert&#40;1&#41;&#32;x", tag);
    }

    [Fact]
    public void ValueOutsideQuotes_StillWorks() =>
        Assert.Contains("<img width=50&#37; ", Run("s$ = '50%'\n'<img width=s$>"));

    [Theory]
    [InlineData("s$ = 'script'\n'<s$>alert(1)</s$>")]
    [InlineData("s$ = 'ript'\n'<x-s$>alert(1)")]
    [InlineData("s$ = '/div'\n'<s$>")]
    public void TagName_FromAString_IsAnError(string code)
    {
        var p = Parse(code);
        Assert.Equal("CPD-3223", Assert.Single(p.Errors).Code);
        Assert.DoesNotContain("<script>", p.HtmlResult);
    }

    [Fact]
    public void LessThanBeforeANumber_IsText()
    {
        var html = Run("s$ = '5 mm'\n'x <s$");
        Assert.Contains("x <&#53;&#32;", html);
    }

    #endregion

    #region F5 table in a scalar function

    [Theory]
    [InlineData("'trim$(transposeT$(t$))")]
    [InlineData("'len$((transposeT$(t$)))")]
    public void Linter_TableInAScalarFunction(string line) =>
        Assert.Contains(Lint("t$ = ['a'; 'b']\n" + line), d => d.Code == "CPD-3216");

    [Theory]
    [InlineData("'join$(transposeT$(t$))")]
    [InlineData("'htmltable$(transposeT$(t$))")]
    public void Linter_TableInATableFunction(string line) =>
        Assert.DoesNotContain(Lint("t$ = ['a'; 'b']\n" + line), d => d.Code == "CPD-3216");

    #endregion

    #region F6 units in string$

    [Theory]
    [InlineData("v = [1m; 2cm]", "1m,2cm")]
    [InlineData("v = [1m; 2]", "1m,2")]
    [InlineData("v = [1m; 2cm | 3mm; 4kN]", "1m,2cm,3mm,4kN")]
    [InlineData("v = vector_hp(2)*m", "0m,0m")]
    public void String_KeepsTheUnitOfEachValue(string definition, string cells)
    {
        var html = Run($"{definition}\nt$ = string$(v; 'true')\n'[join$(t$; \",\")]");
        Assert.Contains($"[{cells}]", html);
    }

    [Fact]
    public void String_UnitsReadBack()
    {
        var html = Run("v = [1m; 2cm]\nt$ = string$(v; 'true')\nw = val$(t$; 'true')\n'[string$(w.2; \"true\")] tableToStringArray$(t$)");
        Assert.Contains("[2cm]", html);
        Assert.Contains("&quot;1m&quot;, &quot;2cm&quot;", html);
    }

    #endregion

    #region J1 js$ with numbers

    private static string Js(string definitions, string call)
    {
        var html = Run($"{definitions}\n#html\n<script>x={call};</script>\n#end html");
        var json = Regex.Match(html, "<script[^>]*>x=(.*?);</script>", RegexOptions.Singleline).Groups[1].Value;
        using var _ = JsonDocument.Parse(json);
        return json;
    }

    [Theory]
    [InlineData("F = 12.5kN", "js$(F)", "12.5")]
    [InlineData("F = 12.5kN", "js$(2*F)", "25")]
    [InlineData("F = 12.5kN", "js$(F; 'true')", "\"12.5kN\"")]
    [InlineData("a = 1/3", "js$(a)", "0.3333333333333333")]
    [InlineData("a = 10^20", "js$(a)", "1E+20")]
    [InlineData("a = -0", "js$(a)", "-0")]
    [InlineData("v = [1; 2.5; 3]", "js$(v)", "[1,2.5,3]")]
    [InlineData("v = [1m; 2.5m; 3m]", "js$(v; 'true')", "[\"1m\",\"2.5m\",\"3m\"]")]
    [InlineData("v = [1m; 2cm]", "js$(v; 'true')", "[\"1m\",\"2cm\"]")]
    [InlineData("v = [1m; 2m]", "js$(v)", "[1,2]")]
    [InlineData("M = [1; 2 | 3; 4]", "js$(M)", "[[1,2],[3,4]]")]
    [InlineData("", "js$([1; 2])", "[1,2]")]
    [InlineData("v = vector_hp(2)*m", "js$(v)", "[0,0]")]
    [InlineData("a = 0/0", "js$(a)", "null")]
    [InlineData("v = [1; 0/0]", "js$(v; 'true')", "[\"1\",null]")]
    [InlineData("s$ = 'abc'", "js$(len$(s$))", "3")]
    [InlineData("s$ = '2'", "js$(val$(s$)*3)", "6")]
    [InlineData("t$ = ['1'; '2']", "js$(t$)", "[[\"1\",\"2\"]]")]
    [InlineData("s$ = '1'", "js$(s$)", "\"1\"")]
    [InlineData("M = [1; 2]", "js$(string$(M))", "[[\"1\",\"2\"]]")]
    public void Js_WritesNumbers(string definitions, string call, string expected) =>
        Assert.Equal(expected, Js(definitions, call));

    [Fact]
    public void Js_Complex_NeedsUnitsArgument()
    {
        Assert.Equal("CPD-3222", Assert.Single(Parse("#settings {\"complex\": true}\nz = 3 - 4i\n'js$(z)").Errors).Code);
        Assert.Equal("\"3 - 4i\"", Js("#settings {\"complex\": true}\nz = 3 - 4i", "js$(z; 'true')"));
    }

    [Theory]
    [InlineData("v = [1m; 2cm]\n'js$(v)")]
    [InlineData("v = [1m; 2]\n'js$(v)")]
    [InlineData("v = [1; 2m]\n'js$(v)")]
    [InlineData("a = 1/0\n'js$(a)")]
    [InlineData("a = 1/0\n'js$(a; \"true\")")]
    [InlineData("v = [1; -1/0]\n'js$(v)")]
    public void Js_ValueWithoutAJsonForm_IsAnError(string code) =>
        Assert.Equal("CPD-3222", Assert.Single(Parse(code).Errors).Code);

    [Theory]
    [InlineData("s$ = 'a'\nx = 1\n'js$(zzz)")]
    [InlineData("s$ = 'a'\njs$(zzz)")]
    [InlineData("s$ = 'a'\ny$ = js$(2*zzz)")]
    public void Js_UndefinedName_IsReportedEverywhere(string code)
    {
        Assert.Contains(Parse(code).Errors, e => e.Code == "CPD-3301");
        Assert.Contains(Parse(code, true).Errors, e => e.Code == "CPD-3301");
        Assert.Contains(Lint(code), d => d.Code == "CPD-3301");
    }

    [Fact]
    public void Js_NumericCall_PassesCheckAndLint()
    {
        const string code = "s$ = 'a'\nF = 2kN\nM = [1; 2|3; 4]\n'js$(2*F) js$(M) js$(F; \"true\")\nx$ = js$(M)\njs$(F)";
        Run(code);
        Assert.Empty(Parse(code, true).Errors);
        Assert.Empty(Lint(code));
    }


    [Fact]
    public void Js_InHtmlBlock_CountsAsUse() =>
        Assert.DoesNotContain(Lint("a = 1\nv = [1; 2]\n#html\n<script>x = [js$(2*a), js$(v)];</script>\n#end html"), d => d.Code == "CPD-3312");

    #endregion

    #region Last batch

    [Fact]
    public void HtmlTable_InAQuotedAttribute_CannotAddAttributes()
    {
        var html = Run("s$ = 'a'\nc$ = 'a autofocus onfocus=alert(1) b'\n#html\n<div title=\"htmltable$([s$]; 0; c$)\">x</div>\n#end html");
        Assert.Matches("<div title=\"&lt;table class=&quot;a autofocus onfocus=alert\\(1\\) b&quot;[^\"]*\"", html);
    }

    [Theory]
    [InlineData("#html\nhtmltable$(t$)\n#end html", "<table class=\"bordered\" id=\"line-3\" data-source-line=\"3\" class=\"line\">")]
    [InlineData("'htmltable$(t$)", "<table class=\"bordered\">")]
    public void HtmlTable_OutsideTags_IsUnchanged(string line, string expected) =>
        Assert.Contains(expected, Run("t$ = ['a'; 'b']\n" + line));

    [Theory]
    [InlineData("js$(s$)")]
    [InlineData("js$([s$])")]
    public void Js_EscapesTheDollar(string call)
    {
        var json = Js("s$ = '${alert(1)}'", call);
        Assert.DoesNotContain("$", json);
        Assert.Contains("\\u0024{alert(1)}", json);
    }

    [Theory]
    [InlineData("M = diagonal(2; 5m)", "[[5,0],[0,5]]")]
    [InlineData("M = symmetric(2)\nM.(1;1) = 5m", "[[5,0],[0,0]]")]
    [InlineData("M = utriang(2)\nM.(1;1) = 5m\nM.(1;2) = 5m\nM.(2;2) = 5m", "[[5,5],[0,5]]")]
    [InlineData("M = ltriang(2)\nM.(1;1) = 5m\nM.(2;1) = 5m\nM.(2;2) = 5m", "[[5,0],[5,5]]")]
    public void Js_StructuralZeros_HaveNoUnitOfTheirOwn(string definition, string expected) =>
        Assert.Equal(expected, Js(definition, "js$(M)"));

    [Fact]
    public void Js_StoredValueWithoutAUnit_IsStillDifferent() =>
        Assert.Contains(Parse("M = symmetric(2)\nM.(1;1) = 5m\nM.(1;2) = 3\n'js$(M)").Errors, e => e.Code == "CPD-3222");

    [Fact]
    public void Js_Literal_IsNotAUse() =>
        Assert.Contains(Lint("x = 2\n#html\njs$(\"x\") ucase$('x')\n#end html"), d => d.Code == "CPD-3312");

    [Fact]
    public void Linter_TableInExtraParentheses() =>
        Assert.Contains(Lint("t$ = ['a'; 'b']\n'join$((transposeT$(t$)))"), d => d.Code == "CPD-3216");

    [Theory]
    [InlineData("'js$(.q = 5m)\n'js$(.q = 5m)")]
    [InlineData("s$ = 'a'\na$ = js$(.q = 5m)\na$ = js$(.q = 5m)")]
    public void Js_CustomUnitTwice_DoesNotCrashTheCheck(string code)
    {
        Assert.DoesNotContain(Parse(code, true).Errors, e => e.Code == "CPD-5900");
        Assert.DoesNotContain(Lint(code), d => d.Code == "CPD-5900");
        Assert.Contains(Parse(code).Errors, e => e.Code == "CPD-5303");
    }

    #endregion
}
