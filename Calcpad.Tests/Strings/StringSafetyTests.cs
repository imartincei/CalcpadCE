using System.Text.RegularExpressions;
using Calcpad.Core;

namespace Calcpad.Tests;

public class StringSafetyTests
{
    private static ExpressionParser Parse(string code, Dictionary<string, string> overrides = null)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true, EnableUi = overrides is not null, UiOverrides = overrides };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Parse(expanded, calculate: true, getXml: false);
        return parser;
    }

    // The report without its error summary
    private static string Run(string code)
    {
        var p = Parse(code);
        Assert.Empty(p.Errors);
        return p.HtmlResult;
    }

    private const string Breakout = "s$ = ' autofocus onfocus=alert(1) x'\n";

    [Theory]
    [InlineData("'<button onclick=\"f(js$(s$))\">go</button>")]
    [InlineData("'<button title=\"a>b\" onclick=\"f(js$(s$))\">go</button>")]
    [InlineData("#html\n<button\n  title=\"a>b\"\n  onclick=\"f(js$(s$))\">go</button>\n#end html")]
    [InlineData("n = 1\n#val\n'<button title=\"'n'\" onclick=\"f(js$(s$))\">go</button>")]
    [InlineData("'<div js$(s$)>x</div>")]
    [InlineData("'<div title=js$(s$)>x</div>")]
    [InlineData("#markdown\n<span title=\"t\" onclick=\"f(js$(s$))\">x</span>\n#end markdown")]
    [InlineData("'<button onclick=\"f(x)\" data-x=\"'raw$(\"a\")'js$(s$)\">go</button>")]
    public void Js_InsideATag_IsEncoded(string line)
    {
        var html = Run(Breakout + line);
        Assert.Matches("(&quot;|&#34;)( |&#32;)autofocus", html);
        Assert.DoesNotContain("\" autofocus", html);
    }

    [Theory]
    [InlineData("'<p>js$(s$)</p>")]
    [InlineData("#html\n<script>\nif (1 < 2) f(\"<a b=\", js$(s$));\n</script>\n#end html")]
    [InlineData("#html\n<!-- <a title=\" -->\n<p>js$(s$)</p>\n#end html")]
    [InlineData("#html\n<style>a::after{content:'<b title=\"'}</style>\n<p>js$(s$)</p>\n#end html")]
    public void Js_OutsideTags_IsNotEncoded(string line) =>
        Assert.Contains("\" autofocus onfocus=alert(1) x\"", Run(Breakout + line));

    [Fact]
    public void Markdown_ValuesCannotPullInEachOther()
    {
        var html = Run("a$ = 'qzv1vzq \uE000x-1\uE001'\nb$ = 'B'\n#markdown\n<span title=\"a$\">qzv0vzq</span> b$ `a$` [l](http://x/b$ \"b$\")\n#end markdown");
        Assert.Contains("title=\"qzv1vzq x-1\"", html);
        Assert.Contains(">qzv0vzq</span> B <code>qzv1vzq x-1</code>", html);
        Assert.Contains("<a href=\"http://x/B\" title=\"B\">", html);
        Assert.DoesNotContain("\uE000", html);
        Assert.DoesNotContain("%EE%80", html);
    }

    [Theory]
    [InlineData("htmltable$(t$)")]
    [InlineData("Members: htmltable$(t$)")]
    public void Markdown_TableCells_AreNotReadAsMarkdown(string line)
    {
        var html = Run($"t$ = ['[c](javascript:alert(1)) **b**']\n#markdown\n{line}\n#end markdown");
        Assert.Contains("<td>[c](javascript:alert(1)) **b**</td>", html);
        Assert.DoesNotContain("<p", html);
        Assert.Matches("<div[^>]*>.*<table", html);
    }

    private const string Img = "<img src=x onerror=alert(1)>";

    [Theory]
    [InlineData("x$ = chr$(s$)")]
    [InlineData("'chr$(s$)")]
    [InlineData("'parsejson$(\"{}\"; s$)")]
    [InlineData("x$ = parsejson$(\"{}\"; s$)")]
    [InlineData("t$ = [s$]\nM = val$(t$)")]
    [InlineData("#if chr$(s$)\n#end if")]
    [InlineData("x = len$(chr$(s$))")]
    [InlineData("#UI n$ = chr$(s$)")]
    public void ErrorText_FromAString_IsPlainInTheListAndEncodedInHtml(string line)
    {
        var p = Parse($"s$ = '{Img}'\n{line}");
        Assert.Contains(p.Errors, e => e.Message.Contains("<img") && !e.Message.Contains("&lt;"));
        Assert.DoesNotContain("<img", p.HtmlResult);
        Assert.DoesNotContain("&amp;lt;", p.HtmlResult);
    }

    [Theory]
    [InlineData("#html\n<img src=\"s$\">\n#end html")]
    [InlineData("#markdown\n![i](s$)\n#end markdown")]
    [InlineData("#html\n<img src=\"raw$(s$)\">\n#end html")]
    [InlineData("'<img src=\"s$\">")]
    public void Image_FromAString_DoesNotExpandVariables(string line)
    {
        Environment.SetEnvironmentVariable("CALCPAD_TEST_DIR", "/secret");
        var html = Run("s$ = '%CALCPAD_TEST_DIR%/x.png'\n" + line);
        if (!line.Contains("raw$"))
            Assert.DoesNotContain("/secret", html);
    }

    [Fact]
    public void Image_FromTheAuthor_StillExpandsVariables()
    {
        Environment.SetEnvironmentVariable("CALCPAD_TEST_DIR", "/author");
        var html = Run("s$ = 'x'\n#html\n<img src=\"%CALCPAD_TEST_DIR%/s$.png\">\n#end html");
        Assert.Contains("src=\"/author/x.png\"", html);
    }
}
