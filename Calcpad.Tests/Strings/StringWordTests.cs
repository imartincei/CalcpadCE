using System.Text.RegularExpressions;
using Calcpad.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using M = DocumentFormat.OpenXml.Math;

namespace Calcpad.Tests;

public class StringWordTests
{
    private const string Table = "t$ = ['a'; 'b' | 'c'; 'd']\n";

    private static ExpressionParser Parse(string code)
    {
        var parser = new ExpressionParser();
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Parse(code);
        return parser;
    }

    // Each matrix as its rows, and the text of every run
    private static (string[] Matrices, string Text) Word(string code)
    {
        var parser = Parse(code);
        using var stream = new MemoryStream();
        var errors = new OpenXmlWriter([.. parser.OpenXmlExpressions]).Convert($"<html><body>{parser.HtmlResult}</body></html>", stream);
        Assert.Empty(errors);
        using var doc = WordprocessingDocument.Open(new MemoryStream(stream.ToArray()), false);
        var body = doc.MainDocumentPart.Document.Body;
        var matrices = body.Descendants<M.Matrix>().Select(m => string.Join("|",
            m.Elements<M.MatrixRow>().Select(r => string.Join(";", r.Elements<M.Base>().Select(c => c.InnerText))))).ToArray();
        return (matrices, body.InnerText);
    }

    [Theory]
    [InlineData("t$")]
    [InlineData("#val\nt$")]
    [InlineData("#equ\nt$")]
    [InlineData("'text 't$")]
    public void Table_IsAMatrixInWord(string line) =>
        Assert.Equal(["a;b|c;d"], Word(Table + line).Matrices);

    [Fact]
    public void Table_InALoop_IsAMatrixEachPass() =>
        Assert.Equal(2, Word(Table + "#for i = 1 : 2\nt$\n#loop").Matrices.Length);

    [Fact]
    public void Table_CellsStayLiteral() =>
        Assert.Equal(["<b>x</b>;&amp; & \"q\"|{1};  sp  |;Текст"],
            Word("c$ = ['<b>x</b>'; '&amp; & \"q\"' | '{1}'; '  sp  ' | ''; 'Текст']\nc$").Matrices);

    [Theory]
    [InlineData("<span class=\"matrix\">x</span>", "x")]
    [InlineData("<span class=\"matrix\"><span class=\"tr\"><span class=\"td\">a</span><span class=\"td\">b</span></span></span>", "ab")]
    public void HandWrittenMatrix_KeepsItsText(string html, string text)
    {
        var (matrices, body) = Word($"'<p>{html}</p>");
        Assert.Empty(matrices);
        Assert.Equal(text, body.Trim());
    }

    [Theory]
    [InlineData("t$")]
    [InlineData("s$")]
    public void Uncalculated_ShowsTheSource(string name)
    {
        var code = Table + $"s$ = 'x'\n#noc\n{name}";
        Assert.Matches($"<span class=\"eq\" id=\"eq-\\d+\">{Regex.Escape(name)}</span>", Parse(code).HtmlResult);
        Assert.Contains(name, Word(code).Text);
    }
}
