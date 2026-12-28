using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Calcpad.Tests;

public class StringFormatTests
{
    private const string Complex = "#settings {\"complex\": true}\n";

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

    private static string Js(string definitions, string call)
    {
        var p = Parse($"{definitions}\n#html\n<script>x={call};</script>\n#end html");
        Assert.Empty(p.Errors);
        var json = Regex.Match(p.HtmlResult, "<script[^>]*>x=(.*?);</script>", RegexOptions.Singleline).Groups[1].Value;
        using var _ = JsonDocument.Parse(json);
        return json;
    }

    // Through js$, so the text is compared exactly
    private static string Text(string definitions, string call) =>
        JsonSerializer.Deserialize<string>(Js($"{definitions}\ns$ = {call}", "js$(s$)"))!;

    [Theory]
    [InlineData("12.5", "", "12.5")]
    [InlineData("12.3456", "F2", "12.35")]
    [InlineData("12.5", "F2", "12.50")]
    [InlineData("12.3456", "f1", "12.3")]
    [InlineData("12345.678", "E2", "1.23E+004")]
    [InlineData("12.3456", "G3", "12.3")]
    [InlineData("12.3456", " F2 ", "12.35")]
    [InlineData("42", "D", "42")]
    [InlineData("42", "D5", "42")]
    [InlineData("-42", "D5", "-42")]
    [InlineData("0", "D3", "0")]
    [InlineData("0", "#.##", "0")]
    [InlineData("0", "#.##E+0", "0")]
    [InlineData("0.5", "#.##", "0.5")]
    [InlineData("-0.5", "#.##", "-0.5")]
    [InlineData("-0.3", "#", "0")]
    [InlineData("7", "000", "7")]
    [InlineData("-7", "000.0", "-7.0")]
    [InlineData("12345.678", "0.00E+00", "1.23E+04")]
    [InlineData("100", "#", "100")]
    [InlineData("-0", "F0", "0")]
    [InlineData("-0", "F2", "-0.00")]
    [InlineData("0/0", "F2", "null")]
    public void Js_Format_StaysANumber(string value, string format, string expected) =>
        Assert.Equal(expected, Js($"a = {value}", $"js$(a; 'false'; '{format}')"));

    [Theory]
    [InlineData("F = 12.3456kN", "js$(F; 'true'; 'F2')", "\"12.35kN\"")]
    [InlineData("F = 12345.678kN", "js$(F; 'true'; 'N1')", "\"12,345.7kN\"")]
    [InlineData("F = 12345.678kN", "js$(F; 'true'; '#,##0.0')", "\"12,345.7kN\"")]
    [InlineData("a = 7", "js$(a; 'true'; '000')", "\"007\"")]
    [InlineData("v = [1; 2.555; 0/0]", "js$(v; 'false'; 'F1')", "[1.0,2.6,null]")]
    [InlineData("v = [1m; 25.55cm]", "js$(v; 'true'; 'F1')", "[\"1.0m\",\"25.6cm\"]")]
    [InlineData("M = [1/3; 2 | 3; 4]", "js$(M; 'false'; 'F2')", "[[0.33,2.00],[3.00,4.00]]")]
    [InlineData("M = diagonal(2; 5m)", "js$(M; 'false'; 'F1')", "[[5.0,0.0],[0.0,5.0]]")]
    [InlineData(Complex + "z = 1/3 - 4.567i", "js$(z; 'true'; 'F2')", "\"0.33 - 4.57i\"")]
    [InlineData("s$ = 'a'", "js$(s$; 'false'; 'F2')", "\"a\"")]
    [InlineData("s$ = 'a'", "js$(s$; 'false'; 'nonsense')", "\"a\"")]
    [InlineData("t$ = ['a'; 'b']", "js$(t$; 'false'; 'F2')", "[[\"a\",\"b\"]]")]
    [InlineData("a = 1/3\nn = 3", "js$(a; 'false'; 'F' + n)", "0.333")]
    public void Js_Format_EachValue(string definitions, string call, string expected)
    {
        var json = Js(definitions, call);
        Assert.Equal(expected, json);
    }

    [Theory]
    [InlineData("F = 12.3456kN", "string$(F; 'false'; 'F1')", "12.3")]
    [InlineData("F = 12.3456kN", "string$(F; 'true'; 'F1')", "12.3kN")]
    [InlineData("#settings {\"decimals\": 2}\na = 1/3", "string$(a; 'false'; 'F5')", "0.33333")]
    [InlineData("#settings {\"decimals\": 2}\na = 1/3", "string$(a; 'false'; '')", "0.33")]
    [InlineData("a = 12345.678", "string$(a; 'false'; 'N1')", "12,345.7")]
    [InlineData("a = 12345.678", "string$(a; 'false'; 'C1')", "¤12,345.7")]
    [InlineData("a = 12345.678", "string$(a; 'false'; 'E2')", "1.23E+004")]
    [InlineData("a = 12.3456", "string$(a; 'false'; 'G3')", "12.3")]
    [InlineData("a = 7", "string$(a; 'false'; 'D3')", "007")]
    [InlineData("a = 7", "string$(a; 'false'; '000')", "007")]
    [InlineData("a = 0", "string$(a; 'false'; '#.##')", "")]
    [InlineData("a = -0", "string$(a; 'false'; 'F0')", "0")]
    [InlineData("a = 0/0", "string$(a; 'false'; 'F2')", "NaN")]
    [InlineData("a = 1/0", "string$(a; 'false'; 'D')", "Infinity")]
    [InlineData(Complex + "z = 1/3 - 4.567i", "string$(z; 'false'; 'F2')", "0.33 – 4.57i")]
    [InlineData("q$ = 'a'", "string$(q$; 'false'; 'F2')", "a")]
    public void String_Format(string definitions, string call, string expected) =>
        Assert.Equal(expected, Text(definitions, call));

    [Theory]
    [InlineData("v = [1; 2.555]", "string$(v; 'false'; 'F1')", "[[\"1.0\",\"2.6\"]]")]
    [InlineData("v = [1m; 25.55cm]", "string$(v; 'true'; 'F1')", "[[\"1.0m\",\"25.6cm\"]]")]
    [InlineData("M = [1/3; 2 | 3; 4]", "string$(M; 'false'; 'F2')", "[[\"0.33\",\"2.00\"],[\"3.00\",\"4.00\"]]")]
    [InlineData("v = [1m; 2m]", "string$(v; 1)", "[[\"1\",\"2\"]]")]
    public void String_Format_GivesATable(string definitions, string call, string expected) =>
        Assert.Equal(expected, Js($"{definitions}\nt$ = {call}", "js$(t$)"));

    [Theory]
    [InlineData("de-DE")]
    [InlineData("bg-BG")]
    public void Format_AlwaysWritesDot(string culture)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal("1.50", Js("a = 1.5", "js$(a; 'false'; 'F2')"));
            Assert.Equal("1,234.50", Text("a = 1234.5", "string$(a; 'false'; 'N2')"));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Theory]
    [InlineData("js$(a; 'false'; 'Q')")]
    [InlineData("js$(a; 'true'; 'F2x')")]
    [InlineData("js$(a; 'false'; 'N2')")]
    [InlineData("js$(a; 'false'; 'c')")]
    [InlineData("js$(a; 'false'; '#,##0')")]
    [InlineData("string$(a; 'false'; 'Q')")]
    [InlineData("string$([1; 2]; 'true'; 'Q')")]
    public void InvalidFormat_IsReportedOnTheRunAndInLint(string call)
    {
        foreach (var line in new[] { $"x$ = {call}", $"#html\n<p>{call}</p>\n#end html", $"n = len$({call})" })
        {
            if (line.StartsWith("n =") && call.Contains("[1; 2]"))
                continue;

            var code = $"a = 1.5\n{line}";
            Assert.Equal(("run", line, "CPD-3601"), ("run", line, string.Join(',', Parse(code).Errors.Select(e => e.Code))));
            Assert.Equal(("check", line, "CPD-3601"), ("check", line, string.Join(',', Parse(code, true).Errors.Select(e => e.Code))));
            var lint = new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics;
            Assert.Single(lint, d => d.Code == "CPD-3601");
        }
    }

    [Theory]
    [InlineData("a = 1.5\n'js$(a; \"false\"; \"D\")")]
    [InlineData("a = -1.5*10^30\nx$ = string$(a + 0.5; 'false'; 'D')")]
    [InlineData("a = 1.5\nf$ = 'Q'\nx$ = string$(a; 'false'; f$)")]
    public void FormatKnownOnlyInARun_IsAnErrorThere(string code)
    {
        Assert.Equal("CPD-3601", Assert.Single(Parse(code).Errors).Code);
        Assert.Empty(Parse(code, true).Errors);
    }

    [Theory]
    [InlineData("x$ = js$(a; 'true'; 'N2')")]
    [InlineData("x$ = js$('text' + a; 'false'; 'Q')")]
    [InlineData("x$ = string$(a; 'false'; '')")]
    [InlineData("'js$(a; \"false\"; \"F2\") string$(a; \"false\"; \"N2\")")]
    public void ValidFormat_HasNoDiagnostics(string line)
    {
        var code = $"a = 1.5\n{line}";
        Assert.Empty(Parse(code).Errors);
        Assert.Empty(Parse(code, true).Errors);
        Assert.Empty(new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics);
    }
}
