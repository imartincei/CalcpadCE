using System.Collections.Generic;
using System.IO;
using System.Linq;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Tests.Highlighter
{
    public class StringDataUiHighlighterTests : IClassFixture<HighlighterLinterFixture>
    {
        private readonly HighlighterLinterFixture _fixture;

        public StringDataUiHighlighterTests(HighlighterLinterFixture fixture) => _fixture = fixture;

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
            var path = Path.Combine(_fixture.ValidDir, "string-data-ui.cpd");
            var (result, runErrors, _) = _fixture.LintFileAfterRun(path);
            Assert.DoesNotContain(result.Diagnostics, d => d.Code != "CPD-3312");
            Assert.Empty(runErrors);
        }

        [Theory]
        [InlineData("#read s$ from a.txt TYPE=X\nx = len$(s$)")]
        [InlineData("#read s$ from a.txt TYPE=T\nx$ = s$(1; 1)")]
        [InlineData("#UI s$ = 'x'\nx = len$(s$)")]
        [InlineData("#UI {\"type\": \"entry\"} s$ = 'x'\nx = len$(s$)")]
        [InlineData("#UI {\"type\": \"dropdown\", \"keys\": [\"a\"], \"values\": [\"a\"]} s$ = 'a'\nx = len$(s$)")]
        public void NextLine_HasNoUndefinedStringError(string content) =>
            Assert.DoesNotContain(Lint(content), d => d.Code == "CPD-3303");

        [Fact]
        public void UiTable_HasTheTableType()
        {
            Assert.Equal(CalcpadType.Table, TypeOf("#UI t$ = ['a'; 'b']", "t$"));
            Assert.Equal(CalcpadType.Table, TypeOf("#UI t$ = table$(2; 2)", "t$"));
            Assert.Equal(CalcpadType.String, TypeOf("#UI s$ = 'a'", "s$"));
            Assert.Contains(Lint("#UI t$ = ['a'; 'b']\nx = len$(t$)"), d => d.Code == "CPD-3216");
        }

        [Theory]
        [InlineData("#if \"false\"\n#end if")]
        [InlineData("#if \"\"\n#end if")]
        [InlineData("#if ''\n#else if 'x' 'c\n#end if")]
        [InlineData("s$ = 'x'\n#while s$ \"c\"\n#break\n#loop")]
        [InlineData("s$ = 'x'\n#if 'a' + s$\n#end if")]
        [InlineData("t$ = ['a'; 'b']\n#if t$(1; 1)\n#end if")]
        public void TextCondition_IsClean(string content) =>
            Assert.Empty(Lint(content));

        [Theory]
        [InlineData("#if \"false\"", "\"false\":StringLiteral")]
        [InlineData("#while ''", "'':StringLiteral")]
        [InlineData("#if 'a' + 'b'", "'a':StringLiteral 'b':StringLiteral")]
        public void TextCondition_LiteralsAreNotComments(string line, string expected) =>
            Assert.Equal(expected, Types(Tokenize(line), 0, TokenType.StringLiteral, TokenType.Comment));

        [Theory]
        [InlineData("s$ = 'x'\n#if z$\n#end if")]
        [InlineData("s$ = 'x'\n#if s$ + z$\n#end if")]
        public void TextCondition_UndefinedNameIsReported(string content) =>
            Assert.Contains(Lint(content), d => d.Code == "CPD-3303");

        [Fact]
        public void UndefinedStringIsStillReported() =>
            Assert.Contains(Lint("#read s$ from a.txt TYPE=X\nx = len$(z$)"), d => d.Code == "CPD-3303");

        [Fact]
        public void ReadX_NameIsAStringVariableToken()
        {
            var tokens = Tokenize("#read s$ from a.txt TYPE=X\nlen$(s$)");
            Assert.Equal("s$:StringVariable", Types(tokens, 0, TokenType.StringVariable));
            Assert.Equal("s$:StringVariable", Types(tokens, 1, TokenType.StringVariable));
        }

        [Fact]
        public void UiString_NameAndLiteralTokens()
        {
            var tokens = Tokenize("#UI s$ = 'x'\nlen$(s$)");
            Assert.Equal("s$:StringVariable 'x':StringLiteral", Types(tokens, 0, TokenType.StringVariable, TokenType.StringLiteral));
        }

        [Fact]
        public void Types_FollowTheReadType()
        {
            Assert.Equal(CalcpadType.String, TypeOf("#read s$ from a.txt TYPE=X", "s$"));
            Assert.Equal(CalcpadType.Table, TypeOf("#read s$ from a.csv TYPE=T", "s$"));
            Assert.Equal(CalcpadType.String, TypeOf("#UI s$ = 'x'", "s$"));
            Assert.Equal(CalcpadType.String, TypeOf("#UI {\"type\": \"radio\", \"keys\": [\"a\"], \"values\": [\"a\"]} s$ = 'a'", "s$"));
        }

        [Fact]
        public void ReadTarget_IsNotDefinedAsAMatrixNamedAfterTheType()
        {
            var staged = new ContentResolver().GetStagedContent("#read s$ from a.txt TYPE=X\n#read t$ from a.csv TYPE=T");
            Assert.DoesNotContain(staged.Stage3.VariablesWithDefinitions, v => v.Name is "X" or "T");
            Assert.DoesNotContain("X", staged.Stage3.DefinedVariables);
        }

        [Fact]
        public void ReadX_WithANumericName_IsReported() =>
            Assert.Contains(Lint("#read s from a.txt TYPE=X"), d => d.Message.Contains("must end with $"));

        [Fact]
        public void ReadWithoutTypeIntoAStringName_IsReported() =>
            Assert.Contains(Lint("#read s$ from a.csv"), d => d.Message.Contains("TYPE=X"));

        [Fact]
        public void Write_OfAnUndefinedString_IsReported() =>
            Assert.Contains(Lint("#write q$ to a.txt TYPE=X"), d => d.Code == "CPD-3303");

        [Fact]
        public void UiString_WithANumericValue_IsReported() =>
            Assert.Contains(Lint("#UI s$ = 1"), d => d.Code == "CPD-3415");

        [Fact]
        public void UiNumber_WithStringMode_IsReported() =>
            Assert.Contains(Lint("#UI {\"mode\": \"string\"} x = 1"), d => d.Code == "CPD-3415");

        [Fact]
        public void UiString_WithModeString_IsAccepted() =>
            Assert.DoesNotContain(Lint("#UI {\"mode\": \"string\"} s$ = 'x'\nlen$(s$)"), d => d.Severity == LinterSeverity.Error);

        [Fact]
        public void UiString_OnTheLineAfter_ReadAndUiNamesAreListedAsVariables()
        {
            var staged = new ContentResolver().GetStagedContent("#read s$ from a.txt TYPE=X\n#UI t$ = 'x'");
            var names = staged.Stage3.VariablesWithDefinitions.Select(v => v.Name).ToList();
            Assert.Contains("s$", names);
            Assert.Contains("t$", names);
        }

        [Theory]
        [InlineData("#read s$ from a.txt TYPE=X", 'X')]
        [InlineData("#read t$ from a.csv type=T SEP=';'", 'T')]
        [InlineData("#read t$ from a.csv SEP=';' TYPE=T", 'T')]
        [InlineData("#read t$ from a.csv TYPE=X_hp", 'X')]
        [InlineData("#read s$ from a-TYPE=T.txt TYPE=X", 'X')]
        [InlineData("#read s$ from a.txt", '\0')]
        [InlineData("#write t$ to a.csv TYPE=T", 'T')]
        public void ReadTypeOption_ParsesTheTypeOption(string line, char expected) =>
            Assert.Equal(expected, StringSyntax.ReadTypeOption(line));

        [Fact]
        public void ReadType_IsTakenFromTheOptionNotThePath()
        {
            Assert.Equal(CalcpadType.String, TypeOf("#read s$ from a-TYPE=T.txt TYPE=X", "s$"));
            Assert.Equal(CalcpadType.Table, TypeOf("#read s$ from a.csv sep=',' TYPE=T", "s$"));
        }

        [Theory]
        [InlineData("['a']", true)]
        [InlineData("t$", true)]
        [InlineData("u$", false)]
        [InlineData("transposeT$(t$)", true)]
        [InlineData("join$(t$)", false)]
        [InlineData("t$(1; 1)", false)]
        [InlineData("'x'", false)]
        public void IsTableShape_IsSyntaxOnly(string expression, bool expected) =>
            Assert.Equal(expected, StringSyntax.IsTableShape(expression, name => name == "t$"));

        [Theory]
        [InlineData("#for i = 1 : len$(undef$)\n#loop", 18)]
        [InlineData("#repeat len$(undef$)\n#loop", 13)]
        [InlineData("#for i = undef$ : 3\n#loop", 9)]
        public void UndefinedStringInALoopHeader_IsCpd3303AtTheName(string code, int column)
        {
            var diagnostic = Assert.Single(Lint(code), d => d.Code == "CPD-3303");
            Assert.Equal((0, column), (diagnostic.Line, diagnostic.Column));
        }

        [Theory]
        [InlineData("n = 0\n#while n < 3 \"c\nn = n + 1\n#loop")]
        [InlineData("n = 0\n#for i = 1 : 2 \"c\n#loop")]
        [InlineData("n = 0\n#repeat 2 \"c\n#loop")]
        [InlineData("n = 0\n#for i = 1 : 2 'c\n#loop")]
        public void LoopHeaderComments_AreNotErrors(string code) =>
            Assert.DoesNotContain(Lint(code), d => d.Code == "CPD-3211");

        [Theory]
        [InlineData("#UI u$ = 'a'; v$ = 'b'", "CPD-3415")]
        [InlineData("rr$ = [1; 2]", "CPD-3201")]
        [InlineData("rr$ = 5", "CPD-3201")]
        public void RunAndLint_AgreeOnTheTwoMessages(string code, string expected) =>
            Assert.Contains(Lint(code), d => d.Code == expected);
    }
}
