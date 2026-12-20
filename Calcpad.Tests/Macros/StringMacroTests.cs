using System.Globalization;
using System.IO;
using System.Linq;

namespace Calcpad.Tests;

public class StringMacroTests
{
    private static (MacroParser Parser, string[] Lines) Parse(string source, MacroCallMode mode = MacroCallMode.Auto, MacroTrace trace = null)
    {
        var parser = new MacroParser { DefaultMacroCalls = mode, Trace = trace };
        parser.Parse(source, out var expanded, null, 0, false);
        return (parser, expanded.Split('\n', StringSplitOptions.TrimEntries));
    }

    private static string[] Codes(MacroParser parser, CalcpadErrorSeverity severity) =>
        [.. parser.Errors.Where(e => e.Severity == severity).Select(e => e.Code)];

    private static string[] WarningMessages(MacroParser parser) =>
        [.. parser.Errors.Where(e => e.Severity == CalcpadErrorSeverity.Warning).Select(e => e.Message)];

    [Fact]
    public void DeclaredString_PassesThrough()
    {
        var (parser, lines) = Parse("s$ = 'abc'\nx = len$(s$)\ns$");
        Assert.Empty(parser.Errors);
        Assert.Equal(["s$ = 'abc'", "x = len$(s$)", "s$"], lines.Take(3));
    }

    [Fact]
    public void UnknownName_IsStillUndefinedMacro()
    {
        var (parser, _) = Parse("#def m$ = 1\nx = q$");
        Assert.Equal(["CPD-3303"], Codes(parser, CalcpadErrorSeverity.Error));
    }

    [Fact]
    public void UseBeforeFirstAssignment_IsUndefinedMacro()
    {
        var (parser, _) = Parse("#def m$ = 1\nx = s$\ns$ = 'a'");
        Assert.Equal(["CPD-3303"], Codes(parser, CalcpadErrorSeverity.Error));
    }

    [Fact]
    public void NumericAssignment_DoesNotDeclare()
    {
        var (parser, _) = Parse("#def m$ = 1\nx$ = 5 'c\ny = x$");
        Assert.Equal(["CPD-3303", "CPD-3303"], Codes(parser, CalcpadErrorSeverity.Error));
        Assert.Equal([2, 3], parser.Errors.Select(e => e.SourceLine));
    }

    [Fact]
    public void NumericAssignment_ToDeclaredStringPassesThrough()
    {
        var (parser, lines) = Parse("s$ = 'a'\ns$ = 5");
        Assert.Empty(parser.Errors);
        Assert.Equal("s$ = 5", lines[1]);
    }

    [Fact]
    public void ExactMacro_Wins()
    {
        var (parser, lines) = Parse("#def x$ = abc\nx$ = 1\nx$ = 'test'");
        Assert.Empty(parser.Errors);
        Assert.Equal(["abc = 1", "abc = 'test'"], lines.Take(2));
    }

    [Fact]
    public void SuffixMacro_StillExpandsForNumericAssignment()
    {
        var (parser, lines) = Parse("#def x$ = abc\nax$ = 1");
        Assert.Empty(parser.Errors);
        Assert.Equal("aabc = 1", lines[0]);
    }

    [Fact]
    public void StringAssignment_WithSuffixMacro_DeclaresAndWarns()
    {
        var (parser, lines) = Parse("#def x$ = abc\nax$ = 'test'\nax$");
        Assert.Equal(["ax$ = 'test'", "ax$"], lines.Take(2));
        Assert.Empty(Codes(parser, CalcpadErrorSeverity.Error));
        Assert.Equal([string.Format(Core.Messages.String_name_0_ends_with_macro_1, "ax$", "x$")], WarningMessages(parser));
    }

    [Fact]
    public void BuiltInFunction_BeatsSuffixMacro()
    {
        var (parser, lines) = Parse("#def t$ = q\nx = left$(s; 2)");
        Assert.Empty(parser.Errors);
        Assert.Equal("x = left$(s; 2)", lines[0]);
    }

    [Fact]
    public void WarningExample_MacroAndParameter()
    {
        var (parser, lines) = Parse("#def ng$ = test\n#def test$(g$) = thing$ = \"hello\"\ntest$(text)\nthing$");
        Assert.Equal(["thing$ = \"hello\"", "thing$"], lines.Take(2));
        Assert.Empty(Codes(parser, CalcpadErrorSeverity.Error));
        Assert.Equal(
        [
            string.Format(Core.Messages.String_name_0_ends_with_macro_parameter_1, "thing$", "g$"),
            string.Format(Core.Messages.String_name_0_ends_with_macro_1, "thing$", "ng$"),
        ], WarningMessages(parser));
    }

    [Fact]
    public void Warnings_DoNotProduceErrorLines()
    {
        var (parser, lines) = Parse("#def x$ = abc\nax$ = 'a'");
        Assert.Single(parser.Errors);
        Assert.DoesNotContain(lines, l => l.Contains(MacroParser.ErrorLineMarker));
    }

    [Fact]
    public void Warnings_AreInTrace()
    {
        var trace = new MacroTrace();
        Parse("#def x$ = abc\nax$ = 'a'", trace: trace);
        var warning = Assert.Single(trace.Errors);
        Assert.Equal(CalcpadErrorSeverity.Warning, warning.Severity);
        Assert.Equal("CPD-3213", warning.Code);
    }

    [Fact]
    public void DefAfterString_WarnsOnce()
    {
        var (parser, lines) = Parse("ax$ = 'a'\n#def x$ = 1\nax$");
        Assert.Equal(["ax$ = 'a'", "ax$"], lines.Take(2));
        Assert.Equal([string.Format(Core.Messages.String_name_0_ends_with_macro_1, "ax$", "x$")], WarningMessages(parser));
    }

    [Fact]
    public void MacroNamedLikeStringFunction_IsError()
    {
        var (parser, _) = Parse("#def len$ = 1\nx = 1");
        Assert.Equal(["CPD-2214"], Codes(parser, CalcpadErrorSeverity.Error));
    }

    [Fact]
    public void StringNamedLikeFunction_IsError()
    {
        var (parser, lines) = Parse("len$ = 'x'");
        Assert.Equal(["CPD-3212"], Codes(parser, CalcpadErrorSeverity.Error));
        Assert.Contains(MacroParser.ErrorLineMarker, lines[0]);
    }

    [Fact]
    public void DefBody_IsNotScannedUntilExpanded()
    {
        var (parser, lines) = Parse("#def blk$\ns$ = 'a'\n#end def\nx = s$");
        Assert.Equal(["CPD-3303"], Codes(parser, CalcpadErrorSeverity.Error));
        Assert.Contains(MacroParser.ErrorLineMarker, lines[0]);
    }

    [Fact]
    public void ExpandedBody_RegistersStrings()
    {
        var (parser, lines) = Parse("#def blk$\ns$ = 'a'\nn = 1\n#end def\nblk$\nx = s$");
        Assert.Empty(parser.Errors);
        Assert.Equal(["s$ = 'a'", "n = 1", "x = s$"], lines.Take(3));
    }

    [Fact]
    public void ParameterInsideBuiltInName_IsKept()
    {
        var (parser, lines) = Parse("#def f$(n$) = len$(n$)\nx = f$(abc)");
        Assert.Empty(parser.Errors);
        Assert.Equal("x = len$(abc)", lines[0]);
    }

    [Fact]
    public void ParameterInsideNumericTarget_IsSubstituted()
    {
        var (parser, lines) = Parse("#def G$(suffix$) = Gsuffix$ = 1\nG$(x)");
        Assert.Empty(parser.Errors);
        Assert.Equal("Gx = 1", lines[0]);
    }

    [Fact]
    public void Greek_StringPassesThrough()
    {
        var (parser, lines) = Parse("α$ = 'a'\nα$");
        Assert.Empty(parser.Errors);
        Assert.Equal(["α$ = 'a'", "α$"], lines.Take(2));
    }

    [Fact]
    public void Greek_NameStillUsesSuffixMacro()
    {
        var (parser, lines) = Parse("#def x$ = 5\ny = αx$");
        Assert.Empty(parser.Errors);
        Assert.Equal("y = α5", lines[0]);
    }

    [Fact]
    public void Off_LeavesDollarAndRegistersNothing()
    {
        var trace = new MacroTrace();
        var (parser, lines) = Parse("s$ = 'a'\nx = q$", MacroCallMode.Off, trace);
        Assert.Empty(parser.Errors);
        Assert.Equal(["s$ = 'a'", "x = q$"], lines.Take(2));
        Assert.Empty(trace.StringNames);
    }

    [Fact]
    public void Auto_FirstStringActivatesParsing()
    {
        var (parser, lines) = Parse("'a$ is text\ns$ = 'a'\nx = q$");
        Assert.Equal("'a$ is text", lines[0]);
        Assert.Equal(["CPD-3303"], Codes(parser, CalcpadErrorSeverity.Error));
    }

    [Fact]
    public void Include_StringNamesAreTraced()
    {
        var path = Path.Combine(Path.GetTempPath(), $"strings-{Guid.NewGuid():N}.cpd");
        File.WriteAllText(path, "n = 1\ns$ = 'a'\n");
        try
        {
            var trace = new MacroTrace();
            var parser = new MacroParser { Trace = trace, Include = (p, _) => File.ReadAllText(p) };
            parser.Parse($"#include {path}\nt$ = \"b\"\nx = s$", out _, null, 0, false);
            Assert.Empty(parser.Errors);
            Assert.Equal(2, trace.StringNames["s$"]);
            Assert.Equal(3, trace.StringNames["t$"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RhsMacro_DeclaresString()
    {
        var (parser, lines) = Parse("#def m$ = 'abc'\ns$ = m$\nx = s$");
        Assert.Empty(parser.Errors);
        Assert.Equal(["s$ = 'abc'", "x = s$"], lines.Take(2));
    }

    [Fact]
    public void LiteralContinuedWithUnderscore_Registers()
    {
        var (parser, lines) = Parse("x$ = '123 _\n456'\ny = x$");
        Assert.Empty(parser.Errors);
        Assert.Equal("y = x$", lines[2]);
    }

    [Fact]
    public void StringCalculator_ValUsesInvariantThenCurrentCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("3.5", StringCalculator.Evaluate("val$", ["3,5"]));
            Assert.Equal("3.5", StringCalculator.Evaluate("val$", ["3.5"]));
            Assert.Equal("0/0", StringCalculator.Evaluate("val$", ["abc"]));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void StringCalculator_FunctionsAreCaseSensitive()
    {
        Assert.True(StringCalculator.IsFunction("typeOf$"));
        Assert.False(StringCalculator.IsFunction("typeof$"));
        Assert.False(StringCalculator.IsFunction("LEN$"));
    }

    [Theory]
    [InlineData("mid$", new[] { "hello", "2", "3" }, "ell")]
    [InlineData("left$", new[] { "hello", "9" }, "hello")]
    [InlineData("right$", new[] { "hello", "2" }, "lo")]
    [InlineData("find$", new[] { "l", "hello" }, "[3; 4]")]
    [InlineData("instr$", new[] { "1", "hello", "l" }, "3")]
    [InlineData("ucase$", new[] { "iı" }, "Iı")]
    [InlineData("parsejson$", new[] { "{\"a\":[1,{\"b\":\"x\"}]}", "a[1].b" }, "x")]
    public void StringCalculator_Evaluate(string name, string[] args, string expected)
    {
        Assert.Equal(expected, StringCalculator.Evaluate(name, args));
    }
}
