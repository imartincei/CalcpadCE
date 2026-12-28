using System.Text.RegularExpressions;
using Calcpad.Core;

namespace Calcpad.Tests;

public class StringLineTagTests
{
    private static string Run(string code, MacroCallMode mode = MacroCallMode.Auto)
    {
        var p = new ExpressionParser { Debug = true };
        p.Settings.MacroCalls = mode;
        p.Parse(code, calculate: true, getXml: false);
        Assert.Empty(p.Errors);
        return p.HtmlResult;
    }

    private static string LastTag(string html) =>
        Regex.Matches(html, "<(p|div)( [^>]*)? class=\"line\"").Last().Groups[1].Value;

    [Theory]
    [InlineData("htmltable$(t$)")]
    [InlineData("'Table: htmltable$(t$)")]
    [InlineData("'Result: raw$(h$)")]
    public void LineWithAStringTable_IsADiv(string line)
    {
        var html = Run("t$ = ['a'; 'b']\nh$ = htmltable$(t$)\n" + line);
        Assert.Equal("div", LastTag(html));
        Assert.EndsWith("</div>", html.TrimEnd());
    }

    [Theory]
    [InlineData("'<table><tr><td>1</td></tr></table>")]
    [InlineData("'<table></table> s$")]
    [InlineData("h$")]
    [InlineData("'h$")]
    [InlineData("len$(htmltable$(t$))")]
    [InlineData("t$")]
    [InlineData("A = [1; 2|3; 4]")]
    public void OtherLines_StayAParagraph(string line) =>
        Assert.DoesNotContain("<div", Run("t$ = ['a'; 'b']\nh$ = htmltable$(t$)\ns$ = 'x'\n" + line));

    [Fact]
    public void StringsOff_StaysAParagraph() =>
        Assert.Equal("p", LastTag(Run("'x <table></table>", MacroCallMode.Off)));
}
