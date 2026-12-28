using System.Text.Json;
using System.Text.RegularExpressions;
using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests;

public class StringEncodingTests
{
    private const string Value = "s$ = '<b>&\"'\n";
    private const string Encoded = "&lt;b&gt;&amp;&quot;";

    private static ExpressionParser Parse(string code, bool check = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded, calculate: true, getXml: false);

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

    [Theory]
    [InlineData("'v: s$")]
    [InlineData("\"v: s$")]
    [InlineData("'<span title=\"s$\">x</span>")]
    [InlineData("x = 1 'v: s$")]
    [InlineData("s$")]
    [InlineData("ucase$(s$)")]
    [InlineData("s$ + 'a'")]
    [InlineData("'ucase$(s$)")]
    [InlineData("t$ = [s$]\n't$(1; 1)")]
    [InlineData("t$ = [s$]\nt$(1; 1)")]
    [InlineData("t$ = [s$]\n'join$(t$; \"a\")")]
    [InlineData("#html\n<i title=\"s$\">s$</i>\n#end html")]
    [InlineData("#markdown\n**v** s$ and `s$`\n#end markdown")]
    [InlineData("#md on\n'**v** s$ and `s$`")]
    public void Text_IsEncodedOnce(string line)
    {
        var html = Run(Value + line);
        Assert.Contains(Encoded, html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("&amp;lt;", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("qzv", html);
    }

    [Theory]
    [InlineData("'ucase$(''a'')")]
    [InlineData("#md on\n'ucase$(''a'')")]
    public void DoubledQuoteArgument_IsEncodedOnce(string line)
    {
        var html = Run("s$ = 'a'\n" + line);
        Assert.Contains("A", html);
        Assert.DoesNotContain("&amp;", html);
    }

    [Theory]
    [InlineData("raw$(s$)")]
    [InlineData("'v: raw$(s$)")]
    [InlineData("\"v: raw$(s$)")]
    [InlineData("#html\n<p>raw$(s$)</p>\n#end html")]
    [InlineData("#markdown\nv raw$(s$)\n#end markdown")]
    [InlineData("'raw$(\"<u>\" + \"x</u>\")")]
    public void Raw_IsNotEncoded(string line) =>
        Assert.Contains("<u>x</u>", Run("s$ = '<u>x</u>'\n" + line));

    [Theory]
    [InlineData("'ucase$(raw$(s$))")]
    [InlineData("ucase$(raw$(s$))")]
    [InlineData("x$ = raw$(s$)")]
    [InlineData("x$ = 'a' + raw$(s$)")]
    [InlineData("raw$(s$) + 'a'")]
    [InlineData("typeOf$(raw$(s$))")]
    [InlineData("x = len$(raw$(s$))")]
    [InlineData("'raw$(js$(raw$(s$)))")]
    [InlineData("#if raw$(s$) ≡ 'a'\n#end if")]
    [InlineData("#html\n<i>len$(raw$(s$))</i>\n#end html")]
    public void Raw_ElsewhereIsAnError(string line)
    {
        var code = "s$ = 'a'\n" + line;
        Assert.Equal("CPD-3221", Assert.Single(Parse(code).Errors).Code);
        Assert.Equal("CPD-3221", Assert.Single(Parse(code, check: true).Errors).Code);
        Assert.Equal(["CPD-3221"], Lint(code));
    }

    private const string ScriptValues = """
        a$ = '</script><script>alert(1)</script>'
        b$ = '6" pipe'
        c$ = "O'Brien"
        d$ = 'C:\temp'
        e$ = 'x' + chr$('newline') + 'y'
        f$ = ''
        """;

    [Theory]
    [InlineData("#html\n<script>\nvar a = js$(a$);\nvar b = js$(b$);\nvar c = js$(c$);\nvar d = js$(d$);\nvar e = js$(e$);\nvar f = js$(f$);\n</script>\n#end html")]
    [InlineData("'<script>\n'var a = js$(a$);\n'var b = js$(b$);\n'var c = js$(c$);\n'var d = js$(d$);\n'var e = js$(e$);\n'var f = js$(f$);\n'</script>")]
    public void Js_InAScript_ParsesBackToTheText(string script)
    {
        var html = Run(ScriptValues.ReplaceLineEndings("\n") + "\n" + script);
        var literals = Regex.Matches(html, "var [a-f] = (\"[^\"]*\");").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["</script><script>alert(1)</script>", "6\" pipe", "O'Brien", "C:\\temp", "x\ny", ""],
            literals.Select(s => JsonSerializer.Deserialize<string>(s)));
        Assert.All(literals, s => Assert.DoesNotContain(s[1..^1], c => c is '<' or '>' or '&' or '\''));
        Assert.Single(Regex.Matches(html, "</script>"));
    }

    [Theory]
    [InlineData("t$ = ['a'; 'b' | 'c'; 'd']\n'js$(t$)", "a,b|c,d")]
    [InlineData("t$ = ['a']\n'js$(t$)", "a")]
    [InlineData("t$ = ['a'; 'b']\njs$(t$)", "a,b")]
    [InlineData("t$ = ['a'; 'b']\n'js$(transposeT$(t$))", "a|b")]
    public void Js_OfATable_IsAlwaysTwoLevels(string code, string expected)
    {
        var json = Regex.Match(Run(code), @"\[\[.*\]\]").Value;
        var rows = JsonSerializer.Deserialize<string[][]>(json);
        Assert.Equal(expected, string.Join('|', rows.Select(r => string.Join(',', r))));
    }

    [Theory]
    [InlineData("'trim$(js$(s$))")]
    [InlineData("x$ = js$(s$)\n'x$")]
    public void Js_OnlyUnencodedWhenOutermost(string line) =>
        Assert.Contains("&quot;a&quot;", Run("s$ = 'a'\n" + line));

    [Fact]
    public void Raw_AroundAJoinWithJs_Works() =>
        Assert.Contains("var a = \"x\"", Run("s$ = 'x'\n'raw$(\"var a = \" + js$(s$))"));

    [Theory]
    [InlineData("htmltable$(t$)")]
    [InlineData("'htmltable$(t$)")]
    [InlineData("h$ = htmltable$(t$)\nraw$(h$)")]
    [InlineData("h$ = htmltable$(t$)\n'raw$(h$)")]
    public void HtmlTable_IsInsertedInADiv(string line)
    {
        var html = Run("t$ = ['<']\n" + line);
        Assert.Matches("<div[^>]*><table class=\"bordered\"><tr><td>&lt;</td>", html);
    }

    [Fact]
    public void HtmlTable_FromAStringIsEncoded() =>
        Assert.Contains("&lt;table", Run("t$ = ['a']\nh$ = htmltable$(t$)\n'h$"));

    [Theory]
    [InlineData("f(x) = eval$('x < 1s')\na = f(1m)")]
    [InlineData("f(x) = eval$('x < 1s')\ny = 1\na = f(1m)\n'a")]
    public void PastedText_InALaterError_IsEncodedOnceInTheHtml(string code)
    {
        var p = Parse(code);
        Assert.Contains("m < s", Assert.Single(p.Errors).Message);
        Assert.Contains("m &lt; s", p.HtmlResult);
        Assert.DoesNotContain("&amp;lt;", p.HtmlResult);
    }
}
