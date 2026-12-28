using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Snippets;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Tests.Highlighter
{
    public class StringTableHighlighterTests : IClassFixture<HighlighterLinterFixture>
    {
        private readonly HighlighterLinterFixture _fixture;

        public StringTableHighlighterTests(HighlighterLinterFixture fixture) => _fixture = fixture;

        private static List<Token> Tokenize(string content)
        {
            var tokenizer = new CalcpadTokenizer();
            tokenizer.SetResolvedContent(new ContentResolver().GetStagedContent(content));
            return tokenizer.Tokenize(content).Tokens;
        }

        private static string Types(List<Token> tokens, int line, params TokenType[] types) =>
            string.Join(" ", tokens.Where(t => t.Line == line && types.Contains(t.Type)).Select(t => $"{t.Text}:{t.Type}"));

        private static CalcpadType TypeOf(string content, string name) =>
            new ContentResolver().GetStagedContent(content).Stage3.TypeTracker.GetVariableInfo(name).Type;

        private static LinterDiagnostic[] Lint(string content) =>
            [.. new CalcpadLinter().Lint(new ContentResolver().GetStagedContent(content)).Diagnostics];

        [Fact]
        public void ValidFile_HasNoDiagnosticsAndRunsWithoutErrors()
        {
            var path = Path.Combine(_fixture.ValidDir, "string-tables.cpd");
            var (result, runErrors, _) = _fixture.LintFileAfterRun(path);
            Assert.DoesNotContain(result.Diagnostics, d => d.Code != "CPD-3312");
            Assert.Empty(runErrors);
        }

        [Fact]
        public void Literal_CellsAreStringLiteralsAndTheNameIsAStringVariable()
        {
            var tokens = Tokenize("t$ = ['a'; \"b\" | 'c'; 'd']");
            Assert.Equal("t$:StringVariable 'a':StringLiteral \"b\":StringLiteral 'c':StringLiteral 'd':StringLiteral",
                Types(tokens, 0, TokenType.StringVariable, TokenType.StringLiteral));
        }

        [Fact]
        public void ElementAccessAndAssignment_KeepStringTokens()
        {
            var tokens = Tokenize("t$ = ['a'; 'b']\nt$(1; 2) = 'x'\nu$ = t$(1; 1) + 'y'");
            Assert.Equal("t$:StringVariable 'x':StringLiteral", Types(tokens, 1, TokenType.StringVariable, TokenType.StringLiteral));
            Assert.Equal("u$:StringVariable t$:StringVariable 'y':StringLiteral", Types(tokens, 2, TokenType.StringVariable, TokenType.StringLiteral));
        }

        [Fact]
        public void TableFunctions_AreFunctions()
        {
            var tokens = Tokenize("t$ = ['a'; 'b']\nu$ = transposeT$(rowT$(t$; 1))\nj$ = join$(u$; ';'; ',')");
            Assert.Equal("transposeT$:Function rowT$:Function", Types(tokens, 1, TokenType.Function));
            Assert.Equal("join$:Function", Types(tokens, 2, TokenType.Function));
        }

        [Fact]
        public void LiteralAfterAnElementComparison_IsStringLiteral()
        {
            var tokens = Tokenize("t$ = ['a'; 'b']\n#if t$(1; 2) ≡ 'b'\n'yes\n#end if");
            Assert.Equal("'b':StringLiteral", Types(tokens, 1, TokenType.StringLiteral));
        }

        [Theory]
        [InlineData("'x rowT$(t$; 1)")]
        [InlineData("'x join$(t$; t$)")]
        [InlineData("'x table$(1; 1)")]
        [InlineData("'x len$(t$)")]
        [InlineData("'x (split$('a'; ';'))")]
        public void TableInText_IsReportedAsAtRun(string line) =>
            Assert.Contains(Lint("t$ = ['a'; 'b']\n" + line), d => d.Code == "CPD-3216");

        [Theory]
        [InlineData("'Table: htmltable$(t$)")]
        [InlineData("'x join$(t$; ', ')")]
        [InlineData("'x join$(rowT$(t$; 1); ', ')")]
        [InlineData("'x htmltable$(augmentT$(t$; t$))")]
        [InlineData("'x typeOf$(t$) val$(t$)")]
        public void TableArgumentInText_IsClean(string line) =>
            Assert.DoesNotContain(Lint("t$ = ['a'; 'b']\n" + line), d => d.Code == "CPD-3216");

        [Theory]
        [InlineData("t$ = ['a'; 'b']")]
        [InlineData("t$ = table$(2; 2)")]
        [InlineData("t$ = split$('a;b'; ';')")]
        [InlineData("u$ = ['a']\nt$ = transposeT$(u$)")]
        [InlineData("u$ = ['a']\nt$ = u$")]
        [InlineData("M = [1; 2]\nt$ = string$(M)")]
        [InlineData("v = [1; 2]\nt$ = string$(v; 'true')")]
        public void Table_IsTypedTable(string content) =>
            Assert.Equal(CalcpadType.Table, TypeOf(content, "t$"));

        [Theory]
        [InlineData("t$ = 'abc'")]
        [InlineData("u$ = ['a']\nt$ = u$(1; 1)")]
        [InlineData("u$ = ['a']\nt$ = join$(u$)")]
        [InlineData("x = 1\nt$ = string$(x)")]
        public void NotATable_IsTypedString(string content) =>
            Assert.Equal(CalcpadType.String, TypeOf(content, "t$"));

        [Fact]
        public void ReassignedFromStringToTable_IsVarious() =>
            Assert.Equal(CalcpadType.Various, TypeOf("t$ = 'a'\nt$ = ['a'; 'b']", "t$"));

        [Fact]
        public void ValOfATable_IsAMatrix() =>
            Assert.Equal(CalcpadType.Matrix, TypeOf("t$ = ['1'; '2']\nM = val$(t$)", "M"));

        [Fact]
        public void ValOfAString_IsAValue() =>
            Assert.Equal(CalcpadType.Value, TypeOf("t$ = '1'\nn = val$(t$)", "n"));

        [Fact]
        public void TableFunctions_HaveSignaturesWithTableOrStringReturnTypes()
        {
            var tables = new[] { "table$", "split$", "rowT$", "colT$", "extractRowsT$", "extractColsT$", "subTable$", "transposeT$", "augmentT$", "stackT$" };
            foreach (var name in tables)
                Assert.Equal(CalcpadType.Table, Calcpad.Highlighter.Linter.Constants.FunctionSignatures.GetSignature(name)?.ReturnType);

            foreach (var name in new[] { "join$", "rowToStringArray$", "colToStringArray$", "tableToStringArray$", "htmltable$" })
                Assert.Equal(CalcpadType.String, Calcpad.Highlighter.Linter.Constants.FunctionSignatures.GetSignature(name)?.ReturnType);
        }

        [Fact]
        public void EveryTableFunction_HasASnippetAndCoreKnowsIt()
        {
            var names = SnippetRegistry.GetFunctionNames();
            foreach (var name in new[] { "table$", "split$", "join$", "rowT$", "colT$", "extractRowsT$", "extractColsT$", "subTable$",
                "transposeT$", "augmentT$", "stackT$", "rowToStringArray$", "colToStringArray$", "tableToStringArray$", "htmltable$" })
            {
                Assert.Contains(name, (IEnumerable<string>)names);
                Assert.True(StringCalculator.IsFunction(name));
            }
        }

        [Theory]
        [InlineData("rowT$(t$)")]
        [InlineData("subTable$(t$; 1; 1)")]
        [InlineData("table$(2)")]
        [InlineData("transposeT$(t$; 1)")]
        [InlineData("join$()")]
        public void WrongArgumentCount_IsReported(string call)
        {
            var diagnostics = Lint($"t$ = ['a'; 'b']\nx$ = {call}");
            Assert.Contains(diagnostics, d => d.Code == "CPD-3302" && d.Line == 1);
        }

        [Fact]
        public void UndefinedTable_IsReported()
        {
            var diagnostics = Lint("#def m$ = 1\nx$ = rowT$(q$; 1)");
            Assert.Contains(diagnostics, d => d.Code == "CPD-3303");
        }

        [Fact]
        public void TableNamedLikeAFunction_IsReported()
        {
            var diagnostics = Lint("rowT$ = ['a'; 'b']");
            Assert.Contains(diagnostics, d => d.Code == "CPD-3212");
        }

        [Fact]
        public void MacroNamedLikeATableFunction_IsReported()
        {
            var diagnostics = Lint("#def transposeT$ = 1\nx = 1");
            Assert.Contains(diagnostics, d => d.Code == "CPD-2214");
        }

        [Fact]
        public void RuntimeKind_Table_OverridesTheType()
        {
            var source = "x = 1\nt$ = string$([1; 2])\nu$ = string$(x)";
            var macroParser = new MacroParser();
            macroParser.Parse(source, out var code, null, 0, true);
            var parser = new ExpressionParser { Settings = new Settings(), Debug = true };
            parser.Parse(code, true, false);
            var staged = ContentResolver.ApplyRuntimeTrace(new ContentResolver().GetStagedContent(source), parser.Trace);
            Assert.Equal(CalcpadType.Table, staged.Stage3.TypeTracker.GetVariableInfo("t$").Type);
            Assert.Equal(CalcpadType.String, staged.Stage3.TypeTracker.GetVariableInfo("u$").Type);
        }

        private const string Table = "t$ = ['a'; 'b' | 'c'; 'd']\n";

        [Theory]
        [InlineData("n = len$(t$)")]
        [InlineData("j$ = t$ + 'x'")]
        [InlineData("j$ = 'x' + t$")]
        [InlineData("#if t$ ≡ 'a'\n#end if")]
        [InlineData("#if 'a' ≠ t$\n#end if")]
        [InlineData("#while t$ == 'a'\n#loop")]
        [InlineData("'text t$ here")]
        [InlineData("x$ = trim$(t$)")]
        [InlineData("x$ = left$(t$; 1)")]
        [InlineData("x$ = concat$('a'; t$)")]
        [InlineData("#write t$ to a.txt TYPE=X")]
        public void TableUsedAsString_IsReportedStatically(string line)
        {
            var diagnostic = Assert.Single(Lint(Table + line), d => d.Code == "CPD-3216");
            var last = line.Split('\n')[0];
            Assert.Equal(1, diagnostic.Line);
            Assert.Equal(last.LastIndexOf("t$", StringComparison.Ordinal), diagnostic.Column);
            Assert.Equal(diagnostic.Column + 2, diagnostic.EndColumn);
        }

        [Fact]
        public void TableAssignedToACell_IsReported()
        {
            var diagnostic = Assert.Single(Lint(Table + "t$(1; 1) = t$"), d => d.Code == "CPD-3216");
            Assert.Equal(1, diagnostic.Line);
            Assert.Equal(11, diagnostic.Column);
        }

        [Theory]
        [InlineData("x$ = t$(1; 1)")]
        [InlineData("x$ = t$(1; 1) + t$(2; 2)")]
        [InlineData("n = len$(t$(1; 2))")]
        [InlineData("u$ = t$")]
        [InlineData("u$ = transposeT$(t$)")]
        [InlineData("x$ = join$(t$; ','; ';')")]
        [InlineData("x$ = tableToStringArray$(t$)")]
        [InlineData("htmltable$(t$; 1)")]
        [InlineData("'Table: htmltable$(t$; 1)")]
        [InlineData("x$ = typeOf$(t$)")]
        [InlineData("M = val$(t$)")]
        [InlineData("t$(1; 1) = 'x'")]
        [InlineData("'cell: [t$(1; 1)]")]
        [InlineData("#write t$ to a.csv TYPE=T")]
        [InlineData("#write t$ to a.csv")]
        public void ValidTableUses_AreNotReported(string line) =>
            Assert.DoesNotContain(Lint(Table + line), d => d.Code == "CPD-3216");

        [Theory]
        [InlineData("s$(1; 2)")]
        [InlineData("x$ = s$(1; 1)")]
        [InlineData("s$(1; 1) = 'x'")]
        [InlineData("x = s$(2; 3)")]
        [InlineData("#write s$ to a.csv TYPE=T")]
        public void ScalarUsedAsATable_IsReported(string line) =>
            Assert.Contains(Lint("s$ = 'some text'\n" + line), d => d.Code == "CPD-3216" && d.Line == 1);

        [Theory]
        [InlineData("x = f$(4)")]
        [InlineData("x = eval$(f$)(2; 3)")]
        [InlineData("x$ = len$(s$)")]
        [InlineData("#write s$ to a.txt")]
        [InlineData("#write s$ to a.txt TYPE=X")]
        public void ValidScalarUses_AreNotReported(string line) =>
            Assert.DoesNotContain(Lint("s$ = 'some text'\nf$ = 'pow'\n" + line), d => d.Code == "CPD-3216");

        [Fact]
        public void KindThatDependsOnABranch_IsNotReported()
        {
            const string code = "n = 1\n#if n ≡ 1\nv$ = ['a'; 'b']\n#else\nv$ = 'x'\n#end if\nx = len$(v$)\ny$ = v$(1; 1)\n#write v$ to a.csv TYPE=T";
            Assert.DoesNotContain(Lint(code), d => d.Code == "CPD-3216");
        }
    }
}
