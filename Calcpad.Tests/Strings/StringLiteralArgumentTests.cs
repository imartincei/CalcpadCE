using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;

namespace Calcpad.Tests;

public class StringLiteralArgumentTests
{
    private const string Table = "e$ = ['a'; 'b']\n";

    private string[] _macroErrors = [];

    private ExpressionParser Parse(string code, bool check = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, true);
        if (code.Contains("zz$"))
            _macroErrors = [.. macros.Errors.Select(e => e.Code)];

        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        if (check)
            parser.Check(expanded);
        else
            parser.Parse(expanded);

        return parser;
    }

    private string Run(string code)
    {
        var p = Parse(code);
        Assert.Empty(p.Errors);
        Assert.Empty(_macroErrors);
        Assert.Empty(Parse(code, true).Errors);
        Assert.DoesNotContain(new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics,
            d => d.Code is "CPD-3303" or "CPD-3218" or "CPD-3211");
        return p.HtmlResult;
    }

    [Theory]
    [InlineData("x$ = ucase$(\"zz$\")")]
    [InlineData("x$ = 'zz$'")]
    [InlineData("e$ = stackT$(e$; ['a'; \"zz$ = 1\"])")]
    [InlineData("e$ = augmentT$(e$; ['zz$'])")]
    [InlineData("e$ = transposeT$(['zz$'])")]
    [InlineData("e$ = rowT$(['zz$']; 1)")]
    [InlineData("e$ = colT$(['zz$']; 1)")]
    [InlineData("e$ = extractRowsT$(['zz$']; 1)")]
    [InlineData("e$ = extractColsT$(['zz$']; 1)")]
    [InlineData("e$ = subTable$(['zz$']; 1; 1; 1; 1)")]
    [InlineData("e$ = split$('zz$'; ';')")]
    [InlineData("e$ = stackT$(e$; transposeT$(['zz$']))")]
    [InlineData("x$ = join$(['zz$']; \"\")")]
    [InlineData("x$ = rowToStringArray$(['zz$']; 1)")]
    [InlineData("x$ = colToStringArray$(['zz$']; 1)")]
    [InlineData("x$ = tableToStringArray$(['zz$'])")]
    [InlineData("x$ = htmltable$(['zz$'])")]
    [InlineData("x$ = js$(['zz$'])")]
    [InlineData("e$(1;1) = 'zz$'")]
    [InlineData("htmltable$(['zz$'])")]
    [InlineData("#html\nhtmltable$(stackT$(e$; ['zz$']))\n#end html")]
    [InlineData("#markdown\nhtmltable$(['zz$'])\n#end markdown")]
    [InlineData("'htmltable$([\"zz$\"])")]
    [InlineData("'htmltable$([''zz$''])")]
    [InlineData("\"H join$(e$; \"\"zz$\"\")")]
    [InlineData("'js$(stackT$(e$; [\"zz$\"]))")]
    [InlineData("#if len$(join$(['zz$']; \"\")) > 0\n'on\n#end if")]
    [InlineData("#if 'zz$' ≡ e$(1;1)\n#end if")]
    public void Literal_IsNotSearchedForNames(string code) => Run(Table + code);

    [Theory]
    [InlineData("e$ = stackT$(e$; [zz$])")]
    [InlineData("'x htmltable$(stackT$(e$; [zz$]))")]
    [InlineData("'len$(\"zz$\") and zz$")]
    [InlineData("'He said \"zz$\"")]
    [InlineData("x$ = 'q' 'note zz$")]
    public void UnquotedName_IsStillUndefined(string code)
    {
        Parse(Table + code);
        Assert.Contains("CPD-3303", _macroErrors);
    }

    [Fact]
    public void Literal_KeepsADefinedName() =>
        Assert.Contains("<td>n$</td><td>e$</td>", Run(Table + "n$ = 'v'\ne$ = stackT$(e$; ['n$'; \"e$\"])\n'htmltable$(e$)"));

    [Theory]
    [InlineData("'A len$(\"a\"\"b\") end", "A 3 end")]
    [InlineData("'A raw$(\"<i class=\"\"k\"\">x</i>\") end", "<i class=\"k\">x</i>")]
    [InlineData("'A join$(e$; \"\") end", "A ab end")]
    [InlineData("'A len$(\"\") end", "A 0 end")]
    [InlineData("\"H len$('a''b') end", "H 3 end")]
    [InlineData("\"H len$('') end", "H 0 end")]
    [InlineData("'A len$(''ab'') end", "A 2 end")]
    [InlineData("\"H len$(\"\"ab\"\") end", "H 2 end")]
    [InlineData("x = 1\n'a 'x' b len$(\"a\"\"b\")", "b 3")]
    [InlineData("#md on\n'A len$(\"a\"\"b\") len$(\"\")", "A 3 0")]
    [InlineData("#md on\n\"len$('a''b') len$('')", "3 0")]
    [InlineData("#markdown\nlen$(\"a\"\"b\") len$(\"\")\n#end markdown", "3 0")]
    public void OnlyTheDelimiterQuoteCollapses(string code, string expected) => Assert.Contains(expected, Run(Table + code));

    [Fact]
    public void DoubledQuoteOutsideACall_IsOneQuote() =>
        Assert.Contains("a &quot;b&quot; 1", Run(Table + "'a \"\"b\"\" len$(\"x\")"));
}
