using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Snippets.Data;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Tests;

public class StringKeywordArgumentTests
{
    private const string Definitions = "a = 12.3456m\nv = [1; 2.555]\ns$ = '5m'\nt$ = ['a'; 'b' | 'c'; 'd']\n";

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

    private static LinterDiagnostic[] Lint(string code) =>
        [.. new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(code)).Diagnostics];

    // The keyword call gives what the positional one does, in every kind of line
    [Theory]
    [InlineData("js$(a; format = 'F2')", "js$(a; 'false'; 'F2')")]
    [InlineData("js$(a; keepUnits='true')", "js$(a; 'true')")]
    [InlineData("js$(format='F2'; keepUnits='true'; x=a)", "js$(a; 'true'; 'F2')")]
    [InlineData("js$(a; 'true'; format='F2')", "js$(a; 'true'; 'F2')")]
    [InlineData("js$(a; ; 'F2')", "js$(a; 'false'; 'F2')")]
    [InlineData("js$(v; format='F1')", "js$(v; 'false'; 'F1')")]
    [InlineData("js$(s$; format='F1')", "js$(s$)")]
    [InlineData("string$(a; format='F1')", "string$(a; 'false'; 'F1')")]
    [InlineData("string$(a; format='F1'; keepUnits='true')", "string$(a; 'true'; 'F1')")]
    [InlineData("string$(a; ;)", "string$(a)")]
    [InlineData("string$(val$(s$; keepUnits='true'); keepUnits='true')", "string$(val$(s$; 'true'); 'true')")]
    [InlineData("join$(t$; colDelimiter=',')", "join$(t$; ''; ',')")]
    [InlineData("join$(rowDelimiter='/'; t=t$)", "join$(t$; '/')")]
    [InlineData("join$(t=transposeT$(t$); rowDelimiter='/')", "join$(transposeT$(t$); '/')")]
    [InlineData("join$(split$('a,b/c,d'; colDelimiter=','; rowDelimiter='/'); '-'; '+')", "trim$('a+b-c+d')")]
    [InlineData("join$(string$(v; format='F1'); colDelimiter='+')", "trim$('1.0+2.6')")]
    [InlineData("htmltable$(t$; class='wide')", "htmltable$(t$; 0; 'wide')")]
    [InlineData("htmltable$(t$; headerRows=1)", "htmltable$(t$; 1)")]
    [InlineData("htmltable$(t$; 1; )", "htmltable$(t$; 1; 'bordered')")]
    public void Keyword_GivesTheSameAsPositional(string keyword, string positional)
    {
        foreach (var line in new[] { "r$ = {0}\nr$", "{0}", "#html\n<p>{0}</p>\n#end html", "#if len$({0}) ≡ 1\n'x\n#else\n'{0}'\n#end if" })
        {
            if (line.StartsWith("#if") && (keyword + positional).Contains('\''))
                continue;

            var code = Definitions + line.Replace("{0}", keyword);
            var expected = Parse(Definitions + line.Replace("{0}", positional));
            var actual = Parse(code);
            Assert.Empty(expected.Errors);
            Assert.Empty(actual.Errors);
            Assert.Equal(expected.HtmlResult, actual.HtmlResult);
            Assert.Empty(Parse(code, true).Errors);
            Assert.DoesNotContain(Lint(code), d => d.Severity == LinterSeverity.Error);
        }
    }

    [Theory]
    [InlineData("x = val$(s$; keepUnits='true') + 1m")]
    [InlineData("x = val$(keepUnits = 'true'; s = s$)/2")]
    [InlineData("#if string$(a; format='F0') ≡ '12'\nx = 1\n#end if\nx = 1")]
    [InlineData("'js$(a; format=\"F2\") join$(t=t$; rowDelimiter=\"/\") join$(t=transposeT$(t$))")]
    [InlineData("\"htmltable$(t=t$; class='wide')")]
    public void Keyword_HasNoErrors(string line)
    {
        Assert.Empty(Parse(Definitions + line).Errors);
        Assert.Empty(Parse(Definitions + line, true).Errors);
        Assert.DoesNotContain(Lint(Definitions + line), d => d.Severity == LinterSeverity.Error);
    }

    [Theory]
    [InlineData("js$(a; formt='F2')", "CPD-3315")]
    [InlineData("js$(a; Format='F2')", "CPD-3315")]
    [InlineData("js$(a; x=a)", "CPD-5112")]
    [InlineData("js$(a; format='F2'; format='F3')", "CPD-5112")]
    [InlineData("js$(format='F2')", "CPD-3302")]
    [InlineData("js$(x=a; 'true')", "CPD-3302")]
    [InlineData("js$(a; format=)", "CPD-3311")]
    [InlineData("js$(; format='F2')", "CPD-3311")]
    [InlineData("js$(a; format='Q')", "CPD-3601")]
    [InlineData("js$(a; format='N2')", "CPD-3601")]
    [InlineData("string$(a; formt='F2')", "CPD-3315")]
    [InlineData("split$('a'; colDelimiter=',')", "CPD-3302")]
    [InlineData("join$(t$; delimiter=',')", "CPD-3315")]
    [InlineData("htmltable$(t$; css='wide')", "CPD-3315")]
    public void WrongKeyword_IsReportedEverywhere(string call, string expected)
    {
        foreach (var line in new[] { $"r$ = {call}", $"#html\n<p>{call}</p>\n#end html" })
        {
            var code = Definitions + line;
            var isTableInText = call.StartsWith("split$") && line.StartsWith("#html");
            Assert.Equal((line, expected), (line, string.Join(',', Parse(code).Errors.Select(e => e.Code))));
            if (isTableInText)
                continue;

            Assert.Equal((line, expected), (line, string.Join(',', Parse(code, true).Errors.Select(e => e.Code))));
            Assert.Equal((line, expected), (line, string.Join(',', Lint(code).Where(d => d.Severity == LinterSeverity.Error).Select(d => d.Code))));
        }
    }

    [Fact]
    public void Names_MatchTheSnippets()
    {
        foreach (var name in StringCalculator.FunctionNames)
        {
            var parameters = StringFunctionSnippets.Items.Single(s => s.Insert.StartsWith(name + "(")).Parameters;
            Assert.Equal(parameters.Any(p => p.IsOptional), StringCalculator.TakesKeywords(name));
            for (var i = 0; StringCalculator.TakesKeywords(name) && i < parameters.Length; ++i)
                Assert.Equal(i, StringCalculator.IndexOfParameter(name, parameters[i].Name));
        }
    }

    [Fact]
    public void Name_IsALocalVariableAndNotAUse()
    {
        const string code = "format = 1\na = 2\nr$ = js$(a; format = 'F2')\nr$";
        Assert.Equal(TokenType.LocalVariable, new CalcpadTokenizer().Tokenize(code).Tokens.First(t => t.Line == 2 && t.Text == "format").Type);
        Assert.Contains(Lint(code), d => d.Code == "CPD-3312");
    }
}
