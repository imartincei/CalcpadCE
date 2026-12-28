using System.Linq;

namespace Calcpad.Tests;

public class StringTableTests
{
    private static ExpressionParser Parse(string code, bool debug = false)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, debug);
        var parser = new ExpressionParser { Debug = debug };
        parser.Settings.MacroCalls = MacroCallMode.Auto;
        parser.Parse(expanded, calculate: true, getXml: false);
        return parser;
    }

    private static ExpressionParser Dbg(string code) => Parse(code, true);

    private static string Run(string code) => Parse(code).HtmlResult;

    private static void AssertHas(string html, string expected) =>
        Assert.True(html.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}' in: {html}");

    private static void AssertNo(string html, string unexpected) =>
        Assert.False(html.Contains(unexpected, StringComparison.Ordinal), $"Unexpected '{unexpected}' in: {html}");

    private static string Cells(string html) =>
        string.Join("", System.Text.RegularExpressions.Regex.Matches(html[html.LastIndexOf("<span class=\"matrix\">")..], "<span class=\"td\">([^<]*)</span>")
            .Select(m => m.Groups[1].Value).Where(v => v.Length > 0).Select(v => v + ","));

    private const string T = "t$ = ['a'; 'b' | 'c'; 'd']\n";

    #region Literals and access

    [Fact]
    public void Literal_ElementAccess()
    {
        var html = Run(T + "t$(1; 1)\nt$(1; 2)\nt$(2; 1)\nt$(2; 2)");
        AssertHas(html, "<p>a</p>");
        AssertHas(html, "<p>b</p>");
        AssertHas(html, "<p>c</p>");
        AssertHas(html, "<p>d</p>");
    }

    [Fact]
    public void Literal_RaggedRowsArePadded()
    {
        var html = Run("t$ = ['a'; 'b'; 'c' | 'd']\nt$");
        Assert.Equal("a,b,c,d,", Cells(html));
        var p = Dbg("t$ = ['a'; 'b'; 'c' | 'd']\nx$ = t$(2; 3)\nlen$(x$)");
        Assert.Empty(p.Errors);
    }

    [Fact]
    public void Literal_CellsAreStringExpressions()
    {
        var html = Run("s$ = 'x'\nn = 2\nt$ = [s$ + 'y'; ucase$('b') | string$(n); 'it''s']\nt$");
        Assert.Equal("xy,B,2,it&#39;s,", Cells(html));
    }

    [Fact]
    public void Literal_NumericMatrixIsNotATable()
    {
        var html = Run("#val\nM = [1; 2 | 3; 4]\ntypeOf$(M)");
        AssertHas(html, "matrix");
    }

    [Fact]
    public void ElementAccess_InTextAndExpressions()
    {
        var html = Run(T + "'Cell is t$(2; 1)\nx$ = t$(1; 2) + t$(2; 2)\nx$\ny = len$(t$(1; 1))\n#val\ny");
        AssertHas(html, "Cell is c");
        AssertHas(html, "<p>bd</p>");
    }

    [Fact]
    public void ElementAccess_IndexesAreExpressions()
    {
        var html = Run(T + "i = 1\nj = 2\nt$(i + 1; j - 1)");
        AssertHas(html, "<p>c</p>");
    }

    [Fact]
    public void ElementAccess_InComparison()
    {
        var html = Run(T + "#val\nt$(1; 1) ≡ 'a'\nt$(1; 1) == t$(2; 2)");
        AssertHas(html, "1");
        AssertHas(html, "0");
    }

    [Fact]
    public void ElementAccess_InCondition()
    {
        var html = Run(T + "#if t$(1; 2) ≡ 'b'\n'yes\n#else\n'no\n#end if");
        AssertHas(html, "yes");
        AssertNo(html, "no");
    }

    [Fact]
    public void ElementAssignment_ChangesOneCell()
    {
        var html = Run(T + "t$(1; 2) = 'x'\nt$(2; 2) = t$(1; 1) + '!'\nt$");
        Assert.Equal("a,x,c,a!,", Cells(html));
    }

    [Fact]
    public void ElementAssignment_NumberIsWrittenAsText()
    {
        var html = Run(T + "n = 5\nt$(1; 1) = n\nt$(1; 1)");
        AssertHas(html, "<p>5</p>");
    }

    [Fact]
    public void ElementAssignment_ProducesNoOutput()
    {
        AssertNo(Run(T + "t$(1; 1) = 'zzz'"), "zzz");
    }

    [Fact]
    public void ElementAssignment_InLoop()
    {
        var html = Run("t$ = table$(1; 3)\n#for i = 1 : 3\n  t$(1; i) = 'c' + string$(i)\n#loop\nt$");
        Assert.Equal("c1,c2,c3,", Cells(html));
    }

    [Fact]
    public void Copy_IsIndependent()
    {
        var html = Run(T + "u$ = t$\nu$(1; 1) = 'z'\nt$(1; 1)\nu$(1; 1)");
        AssertHas(html, "<p>a</p>");
        AssertHas(html, "<p>z</p>");
    }

    [Fact]
    public void Reassign_ScalarToTableAndBack()
    {
        var html = Run("x$ = 'abc'\nx$ = ['p'; 'q']\ntypeOf$(x$)\nx$ = 'abc'\ntypeOf$(x$)\nx$");
        AssertHas(html, "<p>table</p>");
        AssertHas(html, "<p>string</p>");
        AssertHas(html, "<p>abc</p>");
    }

    [Fact]
    public void Reassign_TableToScalarElementAccessFails()
    {
        var p = Dbg("x$ = ['p'; 'q']\nx$ = 'abc'\nx$(1; 1) = 'z'");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    #endregion

    #region Output

    [Fact]
    public void BareTable_RendersAsMatrix()
    {
        var html = Run(T + "t$");
        AssertHas(html, "<span class=\"matrix\">");
        Assert.Equal("a,b,c,d,", Cells(html));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "class=\"tr\"").Count);
    }

    [Fact]
    public void Assignment_ProducesNoOutput()
    {
        Assert.Equal(string.Empty, Run("t$ = ['a'; 'b']\nu$ = transposeT$(t$)\nv$ = string$([1; 2])").Trim());
    }

    [Fact]
    public void HtmlTable_RendersATable()
    {
        const string rows = "<tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></table>";
        var html = Run(T + "htmltable$(t$)");
        AssertHas(html, "<table class=\"bordered\">" + rows + "</div>");
        AssertNo(html, "<p");
        AssertHas(Run(T + "'Text: htmltable$(t$)"), "Text: <table class=\"bordered\">" + rows);
        AssertHas(Run(T + "h$ = htmltable$(t$)\n'raw$(h$)"), rows);
        AssertHas(Run(T + "h$ = htmltable$(t$)\nh$"), "&lt;table");
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 2)]
    [InlineData("5", 4)]
    public void HtmlTable_HeaderRows(string count, int headers)
    {
        var html = Run(T + $"htmltable$(t$; {count})");
        Assert.Equal(headers, System.Text.RegularExpressions.Regex.Matches(html, "<th>").Count);
        Assert.Equal(4 - headers, System.Text.RegularExpressions.Regex.Matches(html, "<td>").Count);
    }

    [Fact]
    public void HtmlTable_CellsAreEncoded_AndKeepLineBreaks()
    {
        var html = Run("t$ = ['<b>x</b>'; 'y' + chr$('newline') + 'z']\nhtmltable$(t$)");
        AssertHas(html, "<td>&lt;b&gt;x&lt;/b&gt;</td><td>y<br>z</td>");
    }

    [Fact]
    public void HtmlTable_OfAString_IsAnError() =>
        Assert.Contains(Dbg("s$ = 'x'\nhtmltable$(s$)").Errors, e => e.Code == "CPD-3216");

    [Fact]
    public void Cells_AreHtmlEncoded()
    {
        var html = Run("t$ = ['<b>x</b>'; 'y']\nt$");
        AssertHas(html, "&lt;b&gt;x&lt;/b&gt;");
        AssertNo(html, "<b>");
    }

    [Fact]
    public void BareTableFunction_Renders()
    {
        Assert.Equal("a,c,b,d,", Cells(Run(T + "transposeT$(t$)")));
    }

    #endregion

    #region Functions

    [Fact]
    public void Table_CreatesEmptyTable()
    {
        var p = Dbg("t$ = table$(2; 3)\nt$(2; 3) = 'x'\nrows = len$(join$(t$; ''; ''))\n#val\nrows");
        Assert.Empty(p.Errors);
        AssertHas(p.HtmlResult, "1");
    }

    [Fact]
    public void Table_NeedsAtLeastOneRowAndColumn()
    {
        var p = Dbg("t$ = table$(0; 3)");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3214");
    }

    [Fact]
    public void Split_RowsAndColumns()
    {
        var html = Run("t$ = split$('a,b;c,d'; ';'; ',')\nt$");
        Assert.Equal("a,b,c,d,", Cells(html));
    }

    [Fact]
    public void Split_WithoutColumnDelimiter()
    {
        var html = Run("t$ = split$('a;b;c'; ';')\nt$");
        Assert.Equal("a,b,c,", Cells(html));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html[html.LastIndexOf("<p>")..], "class=\"tr\"").Count);
    }

    [Fact]
    public void Split_RaggedRowsArePadded()
    {
        var html = Run("t$ = split$('a,b,c;d'; ';'; ',')\nt$(2; 3)\nt$(2; 1)");
        AssertHas(html, "<p>d</p>");
    }

    [Fact]
    public void Join_WithBothDelimiters()
    {
        AssertHas(Run(T + "join$(t$; ';'; ',')"), "<p>a,b;c,d</p>");
    }

    [Fact]
    public void Join_WithoutColumnDelimiterJoinsEveryCell()
    {
        AssertHas(Run(T + "join$(t$; '-')"), "<p>a-b-c-d</p>");
    }

    [Fact]
    public void Join_RoundTripsSplit()
    {
        AssertHas(Run("s$ = 'a,b;c,d'\nt$ = split$(s$; ';'; ',')\njoin$(t$; ';'; ',')"), "<p>a,b;c,d</p>");
    }

    [Fact]
    public void RowT_ColT()
    {
        Assert.Equal("c,d,", Cells(Run(T + "rowT$(t$; 2)")));
        Assert.Equal("b,d,", Cells(Run(T + "colT$(t$; 2)")));
    }

    [Fact]
    public void ExtractRowsT_ExtractColsT()
    {
        var code = "t$ = ['a'; 'b'; 'c' | 'd'; 'e'; 'f' | 'g'; 'h'; 'i']\n";
        Assert.Equal("g,h,i,a,b,c,", Cells(Run(code + "extractRowsT$(t$; 3; 1)")));
        Assert.Equal("a,c,d,f,g,i,", Cells(Run(code + "extractColsT$(t$; [1; 3])")));
    }

    [Fact]
    public void SubTable()
    {
        var code = "t$ = ['a'; 'b'; 'c' | 'd'; 'e'; 'f' | 'g'; 'h'; 'i']\n";
        Assert.Equal("e,f,h,i,", Cells(Run(code + "subTable$(t$; 2; 2; 3; 3)")));
        Assert.Equal("e,f,h,i,", Cells(Run(code + "subTable$(t$; 3; 3; 2; 2)")));
    }

    [Fact]
    public void TransposeT()
    {
        var html = Run("t$ = ['a'; 'b'; 'c']\nu$ = transposeT$(t$)\nu$(3; 1)\nu$(1; 1)");
        AssertHas(html, "<p>c</p>");
    }

    [Fact]
    public void AugmentT_StackT()
    {
        var html = Run(T + "u$ = ['x' | 'y']\naugmentT$(t$; u$)");
        Assert.Equal("a,b,x,c,d,y,", Cells(html));
        html = Run(T + "u$ = ['x'; 'y'; 'z']\nstackT$(t$; u$)");
        Assert.Equal("a,b,c,d,x,y,z,", Cells(html));
    }

    [Fact]
    public void AugmentT_PadsAShorterTable()
    {
        var html = Run(T + "u$ = ['x']\nv$ = augmentT$(t$; u$)\nv$(2; 3)\nlen$(v$(2; 3))\n#val\nlen$(v$(2; 3))");
        AssertHas(html, "0");
    }

    [Fact]
    public void NestedTableFunctions()
    {
        AssertHas(Run(T + "x$ = rowT$(transposeT$(t$); 2)\nx$(1; 2)"), "<p>d</p>");
    }

    [Fact]
    public void ToStringArrays()
    {
        var html = Run("t$ = ['a'; 'b\"q' | 'c'; 'd']\nrowToStringArray$(t$; 1)\ncolToStringArray$(t$; 2)\ntableToStringArray$(t$)");
        AssertHas(html, "[&quot;a&quot;, &quot;b\\&quot;q&quot;]");
        AssertHas(html, "[&quot;b\\&quot;q&quot;, &quot;d&quot;]");
        AssertHas(html, "[[&quot;a&quot;, &quot;b\\&quot;q&quot;], [&quot;c&quot;, &quot;d&quot;]]");
    }

    #endregion

    #region Numbers

    [Fact]
    public void String_OfAMatrixIsATable()
    {
        var html = Run("M = [1; 2 | 3.5; 4]\nt$ = string$(M)\nt$");
        Assert.Equal("1,2,3.5,4,", Cells(html));
    }

    [Fact]
    public void String_OfAVectorIsOneRow()
    {
        Assert.Empty(Dbg("v = [1; 2; 3]\nt$ = string$(v)\ntypeOf$(t$)\nt$(1; 3)").Errors);
        var html = Run("v = [1; 2; 3]\nt$ = string$(v)\ntypeOf$(t$)\nt$(1; 3)");
        AssertHas(html, "<p>table</p>");
        AssertHas(html, "<p>3</p>");
    }

    [Fact]
    public void String_OfAMatrixWithUnits()
    {
        var html = Run("L = [1m; 2m]\nt$ = string$(L; 'true')\nt$(1; 2)");
        AssertHas(html, "<p>2m</p>");
    }

    [Fact]
    public void String_OfAScalarIsStillAString()
    {
        var html = Run("x = 3\ns$ = string$(x)\ntypeOf$(s$)");
        AssertHas(html, "<p>string</p>");
    }

    [Fact]
    public void Val_OfATableIsAMatrix()
    {
        var html = Run("t$ = ['1'; '2' | '3'; '4.5']\nM = val$(t$)\n#val\nM\ntypeOf$(M)\nM*2");
        AssertHas(html, "matrix");
        AssertHas(html, "9");
    }

    [Fact]
    public void Val_OfASingleCellIsANumber()
    {
        var html = Run("t$ = ['7']\n#val\nval$(t$) + 1");
        AssertHas(html, "8");
    }

    [Fact]
    public void Val_OfATableKeepsUnits()
    {
        var html = Run("t$ = ['1m'; '2m']\nM = val$(t$; 'true')\n#val\nM");
        AssertHas(html, "2");
    }

    [Fact]
    public void Val_CellThatIsNotANumber_NamesTheCell()
    {
        var p = Dbg("t$ = ['1'; 'x' | '3'; '4']\nM = val$(t$)");
        var error = Assert.Single(p.Errors);
        Assert.Equal("CPD-3215", error.Code);
        Assert.Contains("(1; 2)", error.Message);
        Assert.Contains("x", error.Message);
    }

    #endregion

    #region typeOf$

    [Theory]
    [InlineData("t$ = ['a'; 'b']\ntypeOf$(t$)", "table")]
    [InlineData("t$ = ['a'; 'b']\ntypeOf$(t$(1; 1))", "string")]
    [InlineData("t$ = ['a'; 'b']\ntypeOf$(rowT$(t$; 1))", "table")]
    [InlineData("typeOf$(table$(1; 1))", "table")]
    public void TypeOf(string code, string expected) => AssertHas(Run(code), $"<p>{expected}</p>");

    #endregion

    #region Errors

    [Theory]
    [InlineData("t$(1.5; 1)")]
    [InlineData("t$(1; 1.5)")]
    [InlineData("t$([1; 2]; 1)")]
    [InlineData("x$ = rowT$(t$; 1.5)")]
    [InlineData("x$ = table$(1.5; 2)")]
    [InlineData("t$(1.5; 1) = 'x'")]
    public void NonIntegerOrArrayIndex_IsError(string line)
    {
        var p = Dbg(T + line);
        var error = Assert.Single(p.Errors);
        Assert.Equal("CPD-3214", error.Code);
        Assert.Contains("whole number", error.Message);
    }

    [Fact]
    public void IntegerValuedIndex_IsAccepted()
    {
        var p = Dbg(T + "n = 2\nx$ = t$(n - 1; 4 / 2)\nx$");
        Assert.Empty(p.Errors);
        AssertHas(p.HtmlResult, ">b</p>");
    }

    [Theory]
    [InlineData("t$(3; 1)", "row index 3")]
    [InlineData("t$(1; 0)", "column index 0")]
    [InlineData("t$(1; 3)", "column index 3")]
    [InlineData("t$(0; 1) = 'x'", "row index 0")]
    [InlineData("x$ = rowT$(t$; 5)", "row index 5")]
    [InlineData("x$ = colT$(t$; 5)", "column index 5")]
    [InlineData("x$ = subTable$(t$; 1; 1; 3; 3)", "row index 3")]
    [InlineData("x$ = extractColsT$(t$; 1; 4)", "column index 4")]
    [InlineData("x$ = rowToStringArray$(t$; 9)", "row index 9")]
    public void IndexOutOfRange_IsClear(string line, string expected)
    {
        var p = Dbg(T + line);
        var error = Assert.Single(p.Errors);
        Assert.Equal("CPD-3214", error.Code);
        Assert.Contains(expected, error.Message);
        Assert.Contains("(1 to 2)", error.Message);
    }

    [Fact]
    public void BareTableName_InAString_IsError()
    {
        var p = Dbg(T + "x$ = 'a' + t$");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
        p = Dbg(T + "len$(t$)");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
        p = Dbg(T + "'text t$");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    [Fact]
    public void TableFunction_InAString_IsError()
    {
        var p = Dbg(T + "x$ = 'a' + rowT$(t$; 1)");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    [Fact]
    public void NotATable_Argument_IsError()
    {
        var p = Dbg("s$ = 'x'\nx$ = transposeT$(s$)");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
        p = Dbg("s$ = 'x'\ns$(1; 1) = 'y'");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3216");
    }

    [Fact]
    public void WrongArgumentCount_IsError()
    {
        foreach (var call in new[] { "table$(1)", "rowT$(t$)", "subTable$(t$; 1; 1)", "transposeT$(t$; 1)", "augmentT$(t$)" })
        {
            var p = Dbg(T + "x$ = " + call);
            Assert.Contains(p.Errors, e => e.Code == "CPD-3302");
        }
    }

    [Fact]
    public void ElementAccess_WithOneIndex_IsError()
    {
        var p = Dbg(T + "t$(1)");
        Assert.Contains(p.Errors, e => e.Code == "CPD-3302");
    }

    [Fact]
    public void UndefinedTable_IsUndefinedMacro()
    {
        var macros = new MacroParser();
        macros.Parse("#def m$ = 1\nx$ = rowT$(q$; 1)", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3303");
    }

    #endregion

    #region Check pass and macros

    private static string[] CheckCodes(string code)
    {
        var macros = new MacroParser { DefaultMacroCalls = MacroCallMode.Auto };
        macros.Parse(code, out var expanded, null, 0, false);
        return [.. macros.Errors.Select(e => e.Code), .. new ExpressionParser().Check(expanded).Select(e => e.Code)];
    }

    [Fact]
    public void Check_ValidTableCode_HasNoErrors()
    {
        var code = T + "u$ = transposeT$(t$)\nu$(1; 2) = 'x'\nn$ = join$(u$; ';'; ',')\nM = val$(string$([1; 2]))\nt$(1; 1) + 'x'\nt$";
        Assert.Empty(CheckCodes(code));
    }

    [Fact]
    public void Check_ArgumentCountsOfTableFunctions()
    {
        Assert.Contains("CPD-3302", CheckCodes(T + "x$ = rowT$(t$)"));
        Assert.Contains("CPD-3302", CheckCodes(T + "x$ = subTable$(t$; 1; 2)"));
        Assert.Contains("CPD-3302", CheckCodes("x$ = table$(2)"));
        Assert.Empty(CheckCodes(T + "x$ = extractRowsT$(t$; 1; 2; 1)"));
    }

    [Fact]
    public void Check_UndefinedTableName()
    {
        Assert.Contains("CPD-3303", CheckCodes(T + "x$ = rowT$(q$; 1)"));
    }

    [Fact]
    public void Macro_RegistersTableLiteralAndFunctions()
    {
        var macros = new MacroParser();
        macros.Parse("#def m$ = 1\nt$ = ['a'; 'b']\nu$ = split$('a'; ';')\nv$ = table$(1; 1)\nw$ = string$([1; 2])\nx = len$(t$(1; 1)) + len$(u$(1; 1)) + len$(v$(1; 1)) + len$(w$(1; 1))", out _, null, 0, false);
        Assert.Empty(macros.Errors);
    }

    [Fact]
    public void Macro_RegistersCopyAndElementOfATable()
    {
        var macros = new MacroParser();
        macros.Parse("#def m$ = 1\nt$ = ['a']\nu$ = t$\nx$ = t$(1; 1)\nlen$(u$(1; 1))", out _, null, 0, false);
        Assert.Empty(macros.Errors);
    }

    [Fact]
    public void Macro_NumericMatrixDoesNotDeclare()
    {
        var macros = new MacroParser();
        macros.Parse("#def m$ = 1\nt$ = [1; 2]\nx = t$", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3303");
    }

    [Fact]
    public void Macro_NamedLikeATableIsNotSplit()
    {
        var macros = new MacroParser();
        macros.Parse("#def ng$ = test\nthing$ = ['a'; 'b']\nx$ = thing$(1; 2)", out var expanded, null, 0, false);
        Assert.Contains("thing$ = ['a'; 'b']", expanded);
        Assert.Contains("thing$(1; 2)", expanded);
        Assert.DoesNotContain("thi", expanded.Replace("thing$", ""));
    }

    [Fact]
    public void Macro_ExactNameWins()
    {
        var html = Run("#def t$ = x\nt$ = 5\n#val\nx");
        AssertHas(html, "5");
    }

    [Fact]
    public void Macro_ExpandsInsideATableLiteral()
    {
        var html = Run("#def w$ = world\nt$ = ['hello'; 'w$']\nt$(1; 2)");
        AssertHas(html, "<p>world</p>");
    }

    [Fact]
    public void Macro_TableNameEndingWithAMacroKeepsItsName()
    {
        var html = Run("#def g$ = zzz\nthing$ = ['a'; 'b']\nthing$(1; 2)");
        AssertHas(html, "<p>b</p>");
    }

    [Fact]
    public void TableNamedLikeAFunction_IsError()
    {
        var macros = new MacroParser();
        macros.Parse("rowT$ = ['a'; 'b']", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3212");
        macros = new MacroParser();
        macros.Parse("#def transposeT$ = 1\nx = 1", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-2214");
    }

    #endregion

    #region More behaviour

    [Fact]
    public void UndefinedTableElement_IsUndefinedMacro()
    {
        var macros = new MacroParser();
        macros.Parse("#def m$ = 1\ny = q$(1; 1)", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3303");
        macros = new MacroParser();
        macros.Parse("#def m$ = 1\nq$(1; 1) = 'x'", out _, null, 0, false);
        Assert.Contains(macros.Errors, e => e.Code == "CPD-3303");
    }

    [Fact]
    public void TableInAnUntakenBranch_IsNotAssigned()
    {
        var html = Run("#if 0\nt$ = ['a'; 'b']\n#end if\n'done");
        AssertNo(html, "matrix");
    }

    [Fact]
    public void TableFromAMacroBody_IsDeclared()
    {
        var html = Run("#def make$\n    t$ = ['a'; 'b']\n#end def\nmake$\nt$(1; 2)");
        AssertHas(html, "<p>b</p>");
    }

    [Fact]
    public void DocumentationExample_SplitColumnsAndJoin()
    {
        var html = Run("data$ = split$('beam,5;column,3'; ';'; ',')\nnames$ = colT$(data$; 1)\nswapped$ = transposeT$(data$)\ntext$ = join$(data$; '; '; '=')\ntext$");
        AssertHas(html, "<p>beam=5; column=3</p>");
    }

    [Fact]
    public void SingleQuoteComment_AfterATableAssignment()
    {
        var p = Dbg("t$ = ['a'; 'b'] 'a note\nt$(1; 2)");
        Assert.Empty(p.Errors);
    }

    #endregion

    #region Trace

    [Fact]
    public void Trace_RecordsTableAssignment()
    {
        var p = Parse(T + "x$ = 'abc'", debug: true);
        Assert.True(p.Trace.Variables.TryGetValue("t$", out var variable));
        Assert.Equal(TraceValueKind.Table, variable.FinalKind);
        Assert.Equal(1, variable.FirstLine);
        Assert.Equal(TraceValueKind.String, p.Trace.Variables["x$"].FinalKind);
    }

    [Fact]
    public void Trace_KindChangesFromStringToTable()
    {
        var p = Parse("t$ = 'a'\nt$ = ['a'; 'b']", debug: true);
        var variable = p.Trace.Variables["t$"];
        Assert.Equal(TraceValueKind.Table, variable.FinalKind);
        Assert.True(variable.KindChanged);
    }

    #endregion
}
