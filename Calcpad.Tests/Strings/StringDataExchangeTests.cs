using System.Linq;
using Calcpad.Core;

namespace Calcpad.Tests;

public class StringDataExchangeTests
{
    private sealed class Dir : IDisposable
    {
        private readonly string _dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName());

        public Dir() => Directory.CreateDirectory(_dir);

        public string Path(string name) => System.IO.Path.Combine(_dir, name);

        public void Put(string name, string content) => File.WriteAllText(Path(name), content);

        public ExpressionParser Parse(params string[] lines) => Parse(true, lines);

        public ExpressionParser Parse(bool allowWrite, params string[] lines)
        {
            var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto, SourceFilePath = Path("worksheet.cpd") };
            macros.Parse(string.Join('\n', lines), out var expanded, null, 0, true);
            Assert.Empty(macros.Errors);
            var parser = new ExpressionParser { Debug = true, SourceFilePath = Path("worksheet.cpd"), AllowDataWrite = allowWrite };
            parser.Settings.MacroCalls = MacroCallMode.Auto;
            parser.Parse(expanded, calculate: true, getXml: false);
            return parser;
        }

        public string Run(params string[] lines) => Parse(lines).HtmlResult;

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { /* best-effort cleanup */ }
        }
    }

    private static void AssertLine(string html, string text) =>
        Assert.True(html.Contains($">{text}</p>", StringComparison.Ordinal), $"Expected a line '{text}' in: {html}");

    [Fact]
    public void ReadX_ReadsTheWholeFile_AndTheNameIsDeclaredOnTheNextLine()
    {
        using var d = new Dir();
        d.Put("note.txt", "Hello, world");
        var p = d.Parse("#read s$ from note.txt TYPE=X", "len$(s$)", "s$");
        Assert.Empty(p.Errors);
        Assert.Contains("12 = 12", p.HtmlResult);
        AssertLine(p.HtmlResult, "Hello, world");
        Assert.DoesNotContain("CPD-3303", p.HtmlResult);
    }

    [Fact]
    public void ReadX_KeepsLineBreaks()
    {
        using var d = new Dir();
        d.Put("two.txt", "a\r\nb\r\nc");
        var p = d.Parse("#read s$ from two.txt TYPE=X", "n = len$(s$)", "n");
        Assert.Empty(p.Errors);
        Assert.Contains("= 5", p.HtmlResult);
    }

    [Fact]
    public void ReadX_RowRangePicksLines()
    {
        using var d = new Dir();
        d.Put("lines.txt", "one\ntwo\nthree\nfour");
        var p = d.Parse("#read s$ from lines.txt@R2:R3 TYPE=X", "len$(s$)", "left$(s$; 3)");
        Assert.Empty(p.Errors);
        Assert.Contains("9 = 9", p.HtmlResult);
        AssertLine(p.HtmlResult, "two");
    }

    [Fact]
    public void ReadX_IsUsableInStringFunctions()
    {
        using var d = new Dir();
        d.Put("n.txt", "  padded  ");
        var p = d.Parse("#read s$ from n.txt TYPE=X", "t$ = trim$(s$)", "len$(t$)");
        Assert.Empty(p.Errors);
        Assert.Contains("6 = 6", p.HtmlResult);
    }

    [Fact]
    public void ReadT_KeepsCellsAsText()
    {
        using var d = new Dir();
        d.Put("t.csv", "007,a b\n1.50,x");
        var p = d.Parse("#read t$ from t.csv TYPE=T", "t$(1; 1)", "t$(2; 1)", "t$(1; 2)", "typeOf$(t$)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "007");
        AssertLine(p.HtmlResult, "1.50");
        AssertLine(p.HtmlResult, "a b");
        AssertLine(p.HtmlResult, "table");
    }

    [Fact]
    public void ReadT_UsesTheSeparatorOption_AndPadsRaggedRows()
    {
        using var d = new Dir();
        d.Put("t.txt", "a;b;c\nd");
        var p = d.Parse("#read t$ from t.txt TYPE=T SEP=';'", "t$(1; 3)", "x$ = t$(2; 3)", "len$(x$)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "c");
        Assert.Contains("0 = 0", p.HtmlResult);
    }

    [Fact]
    public void ReadT_RangeSelectsRowsAndColumns()
    {
        using var d = new Dir();
        d.Put("t.csv", "a,b,c\nd,e,f\ng,h,i");
        var p = d.Parse("#read t$ from t.csv@R2C2:R3C3 TYPE=T", "t$(1; 1)", "t$(2; 2)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "e");
        AssertLine(p.HtmlResult, "i");
    }

    [Fact]
    public void ReadT_RedeclaresAScalarAsATable()
    {
        using var d = new Dir();
        d.Put("t.csv", "a,b");
        var p = d.Parse("s$ = 'x'", "#read s$ from t.csv TYPE=T", "s$(1; 2)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "b");
    }

    [Fact]
    public void ReadT_UsedAsAString_IsAnError()
    {
        using var d = new Dir();
        d.Put("t.csv", "a,b");
        var p = d.Parse("#read t$ from t.csv TYPE=T", "x$ = t$ + 'c'");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    [Fact]
    public void Read_MissingFile_IsAnError()
    {
        using var d = new Dir();
        var p = d.Parse("#read s$ from nope.txt TYPE=X");
        Assert.NotEmpty(p.Errors);
    }

    [Fact]
    public void ReadWithoutTypeIntoAStringName_IsAnError()
    {
        using var d = new Dir();
        d.Put("a.csv", "1,2");
        var p = d.Parse("#read s$ from a.csv");
        Assert.Contains(p.Errors, e => e.Message.Contains("TYPE=X"));
    }

    [Fact]
    public void ReadXIntoANumericName_IsAnError()
    {
        using var d = new Dir();
        d.Put("a.txt", "abc");
        var p = d.Parse("#read s from a.txt TYPE=X");
        Assert.Contains(p.Errors, e => e.Message.Contains("must end with $"));
    }

    [Fact]
    public void NumericReadIsUnchanged()
    {
        using var d = new Dir();
        d.Put("m.csv", "1,2\n3,4");
        var p = d.Parse("#read M from m.csv", "sum(M)");
        Assert.Empty(p.Errors);
        Assert.Contains("10", p.HtmlResult);
    }

    [Fact]
    public void WriteX_WritesTheStringAsIs()
    {
        using var d = new Dir();
        var p = d.Parse("s$ = 'a' + 'b,c'", "#write s$ to out.txt TYPE=X");
        Assert.Empty(p.Errors);
        Assert.Equal("ab,c", File.ReadAllText(d.Path("out.txt")));
        Assert.Contains("String", p.HtmlResult);
    }

    [Fact]
    public void WriteWithoutType_UsesTheKindTheNameHolds()
    {
        using var d = new Dir();
        var p = d.Parse("s$ = 'plain'", "t$ = ['a'; 'b' | 'c'; 'd']", "#write s$ to s.txt", "#write t$ to t.csv");
        Assert.Empty(p.Errors);
        Assert.Equal("plain", File.ReadAllText(d.Path("s.txt")));
        Assert.Equal("a,b\nc,d", File.ReadAllText(d.Path("t.csv")).Replace("\r\n", "\n").TrimEnd('\n'));
    }

    [Fact]
    public void AppendX_AddsToTheFile()
    {
        using var d = new Dir();
        d.Put("log.txt", "one;");
        var p = d.Parse("s$ = 'two'", "#append s$ to log.txt TYPE=X");
        Assert.Empty(p.Errors);
        Assert.Equal("one;two", File.ReadAllText(d.Path("log.txt")));
    }

    [Fact]
    public void WriteT_UsesTheSeparator()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['a'; 'b' | 'c'; 'd']", "#write t$ to t.csv TYPE=T SEP=';'");
        Assert.Empty(p.Errors);
        Assert.Equal("a;b\nc;d", File.ReadAllText(d.Path("t.csv")).Replace("\r\n", "\n").TrimEnd('\n'));
    }

    [Fact]
    public void WriteT_RoundTripsThroughReadT()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['a'; 'b' | 'c'; 'd']", "#write t$ to t.csv TYPE=T", "#read u$ from t.csv TYPE=T", "u$(2; 1)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "c");
    }

    [Fact]
    public void WriteX_OfATable_IsAnError()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['a'; 'b']", "#write t$ to t.txt TYPE=X");
        Assert.NotEmpty(p.Errors);
        Assert.False(File.Exists(d.Path("t.txt")));
    }

    [Fact]
    public void WriteT_OfAScalar_IsAnError()
    {
        using var d = new Dir();
        var p = d.Parse("s$ = 'a'", "#write s$ to s.csv TYPE=T");
        Assert.NotEmpty(p.Errors);
        Assert.False(File.Exists(d.Path("s.csv")));
    }

    [Fact]
    public void WriteOfAnUndefinedString_IsAnError()
    {
        using var d = new Dir();
        var p = d.Parse("#write q$ to q.txt TYPE=X");
        Assert.NotEmpty(p.Errors);
    }

    [Fact]
    public void WriteX_ToASpreadsheet_IsAnError()
    {
        using var d = new Dir();
        var p = d.Parse("s$ = 'a'", "#write s$ to s.xlsx TYPE=X");
        Assert.NotEmpty(p.Errors);
    }

    [Fact]
    public void WritingOff_LeavesNoFileForAString()
    {
        using var d = new Dir();
        var html = d.Parse(false, "s$ = 'a'", "#write s$ to out.txt TYPE=X").HtmlResult;
        Assert.False(File.Exists(d.Path("out.txt")));
        Assert.Contains("will be written to", html);
    }

    [Fact]
    public void ReadInsideAnInactiveBranch_DoesNotRead()
    {
        using var d = new Dir();
        d.Put("a.txt", "abc");
        var p = d.Parse("#if 0", "#read s$ from a.txt TYPE=X", "#end if", "s$ = 'x'", "s$");
        Assert.Empty(p.Errors);
    }

    [Fact]
    public void WriteT_QuotesCellsWithTheSeparatorAQuoteOrANewline()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['a,b'; 'say \"hi\"' | 'x' + chr$('newline') + 'y'; 'plain']", "#write t$ to q.csv TYPE=T");
        Assert.Empty(p.Errors);
        Assert.Equal("\"a,b\",\"say \"\"hi\"\"\"\n\"x\ny\",plain\n", File.ReadAllText(d.Path("q.csv")).Replace("\r\n", "\n"));
    }

    [Fact]
    public void WriteT_ThenReadT_RoundTripsQuotedCells()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['a,b'; 'c' | 'say \"hi\"'; 'x' + chr$('newline') + 'y']", "#write t$ to q.csv TYPE=T",
            "#read u$ from q.csv TYPE=T", "u$(1; 1)", "u$(1; 2)", "u$(2; 1)", "len$(u$(2; 2))");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "a,b");
        AssertLine(p.HtmlResult, "c");
        AssertLine(p.HtmlResult, "say &quot;hi&quot;");
        Assert.Contains("3 = 3", p.HtmlResult);
    }

    [Fact]
    public void ReadT_ParsesQuotedFields()
    {
        using var d = new Dir();
        d.Put("q.csv", "\"a,b\", c ,\"d\"\"e\"\n\"l1\nl2\",,x\n");
        var p = d.Parse("#read t$ from q.csv TYPE=T", "t$(1; 1)", "t$(1; 2)", "t$(1; 3)", "len$(t$(2; 1))", "len$(t$(2; 2))", "t$(2; 3)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "a,b");
        AssertLine(p.HtmlResult, "c");
        AssertLine(p.HtmlResult, "d&quot;e");
        Assert.Contains("5 = 5", p.HtmlResult);
        Assert.Contains("0 = 0", p.HtmlResult);
    }

    [Fact]
    public void ReadT_QuotedFieldsRespectTheRange()
    {
        using var d = new Dir();
        d.Put("q.csv", "h1,h2,h3\n\"a,b\",c,d\n");
        var p = d.Parse("#read t$ from q.csv@R2C2:R2C3 TYPE=T", "t$(1; 1)", "t$(1; 2)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "c");
        AssertLine(p.HtmlResult, "d");
    }

    [Fact]
    public void NumericRead_IsNotQuoteAware()
    {
        using var d = new Dir();
        d.Put("m.csv", "1,2\n3,4\n");
        var p = d.Parse("#read M from m.csv", "#write M to m2.csv", "M");
        Assert.Empty(p.Errors);
        Assert.Equal("1,2\n3,4\n", File.ReadAllText(d.Path("m2.csv")).Replace("\r\n", "\n"));
    }

    [Fact]
    public void ExcelT_KeepsNumericLookingCellsAsText()
    {
        using var d = new Dir();
        var p = d.Parse("t$ = ['007'; '1e3' | ' 5 '; 'a']", "#write t$ to b.xlsx@Sheet1!A1:B2 TYPE=T",
            "#read r$ from b.xlsx@Sheet1!A1:B2 TYPE=T", "r$(1; 1)", "r$(1; 2)", "len$(r$(2; 1))", "r$(2; 2)");
        Assert.Empty(p.Errors);
        AssertLine(p.HtmlResult, "007");
        AssertLine(p.HtmlResult, "1e3");
        Assert.Contains("3 = 3", p.HtmlResult);
        var written = Calcpad.OpenXml.ExcelData.Read(d.Path("b.xlsx"), "Sheet1", "A1", "B2");
        Assert.Equal("007", written[0][0]);
    }

    [Fact]
    public void Write_ReportsTheKindThatWasWritten()
    {
        using var d = new Dir();
        var html = d.Run("s$ = 'a'", "t$ = ['a'; 'b']", "#write s$ to s.txt", "#write t$ to t.csv", "#write s$ to s2.txt TYPE=X");
        Assert.Contains("<small>TYPE</small>=X", html);
        Assert.Contains("<small>TYPE</small>=T", html);
        Assert.DoesNotContain("<small>TYPE</small>=N", html);
    }

    [Fact]
    public void CheckPass_FlagsAWriteOfTheWrongKind()
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse("t$ = ['a'; 'b']\ns$ = 'x'\n#write t$ to a.txt TYPE=X\n#write s$ to a.csv TYPE=T", out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Check(expanded);
        Assert.True(parser.Errors.Count(e => e.Code == "CPD-3216") == 2, string.Join("|", parser.Errors.Select(e => e.Code + e.Message)));
    }

    [Fact]
    public void CheckPass_DoesNotFlagAWriteWhenTheKindDependsOnABranch()
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse("n = 1\n#if n ≡ 1\nv$ = ['a'; 'b']\n#else\nv$ = 'x'\n#end if\n#write v$ to a.csv TYPE=T", out var expanded, null, 0, true);
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Check(expanded);
        Assert.DoesNotContain(parser.Errors, e => e.Code == "CPD-3216");
    }

    [Fact]
    public void JsonOutput_EscapesControlCharacters()
    {
        using var d = new Dir();
        d.Put("c.csv", "a\u0008b,c\u000cd\ne\u001ff,g\th\n");
        var p = d.Parse("#read t$ from c.csv TYPE=T", "tableToStringArray$(t$)");
        Assert.Empty(p.Errors);
        Assert.Contains("[[&quot;a\\bb&quot;, &quot;c\\fd&quot;], [&quot;e\\u001ff&quot;, &quot;g\\th&quot;]]", p.HtmlResult);
    }

    [Fact]
    public void CheckPass_RegistersTheNames()
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse("#read s$ from a.txt TYPE=X\n#read t$ from a.csv TYPE=T\nlen$(s$)\nt$(1; 1)\njoin$(t$; ','; ';')", out var expanded, null, 0, true);
        Assert.Empty(macros.Errors);
        var parser = new ExpressionParser { Debug = true };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Check(expanded);
        Assert.DoesNotContain(parser.Errors, e => e.Code == "CPD-3303" || e.Code == "CPD-3216");
    }
}
