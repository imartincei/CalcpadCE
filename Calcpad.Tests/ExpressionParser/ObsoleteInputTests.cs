using System.IO;
using System.Linq;

namespace Calcpad.Tests;

public class ObsoleteInputTests
{
    private static (string Html, string[] Codes) Run(string source, string included = null)
    {
        var dir = Directory.CreateTempSubdirectory("obsolete_input_");
        try
        {
            var library = Path.Combine(dir.FullName, "lib.cpd");
            if (included is not null)
                File.WriteAllText(library, included);

            var macroParser = new MacroParser { Include = File.ReadAllText, SourceFilePath = Path.Combine(dir.FullName, "main.cpd") };
            macroParser.Parse(source, out var code, null, 0, true);
            var parser = new ExpressionParser { Debug = true };
            parser.Parse(code, true, false);
            return (parser.HtmlResult, [.. macroParser.Errors.Concat(parser.Errors).Select(e => e.Code)]);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static void AssertIgnored(string source, string code, string expected, string included = null)
    {
        var (html, codes) = Run(source, included);
        Assert.Empty(codes);
        Assert.Equal(Run(expected, included).Html, html);
        if (code is null || included is not null)
            return;

        var macroParser = new MacroParser();
        macroParser.Parse(source, out var expanded, null, 0, true);
        var warning = Assert.Single(new ExpressionParser().Check(expanded));
        Assert.Equal((code, CalcpadErrorSeverity.Warning), (warning.Code, warning.Severity));
    }

    [Theory]
    [InlineData("a = ?{4}", "a = 4")]
    [InlineData("a = ? {4}m + 1m", "a = 4m + 1m")]
    [InlineData("a = ?{2.5}'note'", "a = 2.5'note'")]
    [InlineData("h = [?{1}; 2]", "h = [1; 2]")]
    [InlineData("a = ?{-5}^2", "a = (-5)^2")]
    [InlineData("a = 3*?{-5}", "a = 3*-5")]
    [InlineData("a = $Root{x - ?{2} @ x = 0 : 9}", "a = $Root{x - 2 @ x = 0 : 9}")]
    [InlineData("#if ?{1}\nb = 2\n#end if", "#if 1\nb = 2\n#end if")]
    [InlineData("#UI a = ?{4}", "#UI a = 4")]
    [InlineData("#def m$ = ?{1}\na = m$ + 1", "#def m$ = 1\na = m$ + 1")]
    public void StoredValue_IsUsedAsAPlainNumber(string source, string expected) =>
        AssertIgnored(source, "CPD-3419", expected);

    [Fact]
    public void StoredValueInALoop_IsReportedOnce() =>
        AssertIgnored("#repeat 2\na = ?{4}\n#loop", "CPD-3419", "#repeat 2\na = 4\n#loop");

    [Theory]
    [InlineData("a = ?")]
    [InlineData("a = ?m")]
    [InlineData("a = ? {}")]
    [InlineData("a = ?{b}")]
    public void FieldWithoutAValue_IsAnError(string source)
    {
        var (html, codes) = Run(source);
        Assert.Equal(["CPD-5107"], codes);
        Assert.Contains("Use #UI instead", html);
    }

    [Theory]
    [InlineData("#def m$ = 2\na = m$ + 1 #{5}", "a = 2 + 1")]
    [InlineData("#def m$ = 2\n#def w$ = m$ #{5}\na = w$", "a = 2")]
    [InlineData("#def m$(x$) = 2*x$\na = m$(3) #{5; 6", "a = 2*3")]
    [InlineData("a = 2 #{5} 'note", "a = 2 'note")]
    public void ValueList_IsIgnored(string source, string expected)
    {
        var lines = source.Split('\n').Length;
        AssertIgnored(source, "CPD-1103", string.Concat(Enumerable.Range(1, lines - 1).Select(i => $"#def z{i}$ = 1\n")) + expected);
    }

    [Theory]
    [InlineData("#include lib.cpd #{7}")]
    [InlineData("#include lib.cpd #{7} 'note")]
    [InlineData("#include lib.cpd 'note #1")]
    public void IncludeValueList_IsIgnored(string source) =>
        AssertIgnored(source + "\nb = a", null, "#include lib.cpd\nb = a", "a = 2");

    [Theory]
    [InlineData("#input")]
    [InlineData("#Input")]
    [InlineData("#def m$\n#input\n#end def\nm$")]
    public void InputKeyword_IsIgnored(string source) =>
        AssertIgnored(source + "\nb = 2", "CPD-3420", source.Replace("#input", "#show").Replace("#Input", "#show") + "\nb = 2");

    [Theory]
    [InlineData("\v5\t6")]
    [InlineData("b = 1\v5\t6")]
    public void SavedInputValues_AreIgnored(string line)
    {
        var (html, codes) = Run("aaa1 = 1\n" + line + "\nccc3 = 3");
        Assert.Empty(codes);
        Assert.Contains("ccc3", html);

        var trace = new MacroTrace();
        new MacroParser { Trace = trace }.Parse("aaa1 = 1\n" + line, out _, null, 0, true);
        var warning = Assert.Single(trace.Errors);
        Assert.Equal(("CPD-3419", true), (warning.Code, warning.IsWarning));
    }

    [Theory]
    [InlineData("'What is ?{6}? #{5}'")]
    [InlineData("#def m$ = 2\n'?{6} #{5}' a = m$")]
    [InlineData("#html\n<p>?{6} #{5}</p>\n#input\n#end html")]
    [InlineData("#markdown\n?{6} #{5}\n#end markdown")]
    [InlineData("#def m$ = 2\n#html\n<p>m$ ?{6} #{5}</p>\n#end html")]
    public void Text_IsKept(string source)
    {
        var (html, codes) = Run(source);
        Assert.Empty(codes);
        Assert.Contains("?{6}", html);
        Assert.Contains("#{5}", html);
    }
}
