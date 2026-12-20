using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Tests.Highlighter
{
    public class StringTokenizerTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"string_tokens_{Guid.NewGuid():N}");

        public StringTokenizerTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        private static List<Token> Tokenize(string content, string path = null)
        {
            var tokenizer = new CalcpadTokenizer();
            tokenizer.SetResolvedContent(new ContentResolver().GetStagedContent(content, path));
            return tokenizer.Tokenize(content).Tokens;
        }

        private static string Types(List<Token> tokens, int line, params TokenType[] types) =>
            string.Join(" ", tokens.Where(t => t.Line == line && types.Contains(t.Type)).Select(t => $"{t.Text}:{t.Type}"));

        private static Token Find(List<Token> tokens, int line, string text) =>
            tokens.Single(t => t.Line == line && t.Text == text);

        [Fact]
        public void Assignment_TargetIsStringVariableAndLiteralIsStringLiteral()
        {
            var tokens = Tokenize("s$ = 'hello'\ns$");
            Assert.Equal(TokenType.StringVariable, Find(tokens, 0, "s$").Type);
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 0, "'hello'").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "s$").Type);
        }

        [Fact]
        public void ConditionStartingWithCommentQuote_HasNoStringLiteral()
        {
            var tokens = Tokenize("a = 1\nb = 2\n#if '<!--'b < a'-->\n'yes\n#else\n'no\n#end if");
            Assert.DoesNotContain(tokens, t => t.Type == TokenType.StringLiteral);
            Assert.Contains(tokens, t => t.Line == 2 && t.Type == TokenType.HtmlComment);
        }

        [Fact]
        public void LiteralOnTheLeftOfComparison_IsStringLiteral()
        {
            var tokens = Tokenize("s$ = 'x'\nr = 'x' != s$\nq = 'x' == 'y'");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 1, "'x'").Type);
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 2, "'x'").Type);
        }

        [Fact]
        public void BothQuoteStylesAndEscapes_AreOneLiteral()
        {
            var tokens = Tokenize("a$ = \"say \"\"hi\"\"\" + 'it''s'");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 0, "\"say \"\"hi\"\"\"").Type);
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 0, "'it''s'").Type);
        }

        [Fact]
        public void NameBeforeItsFirstAssignment_IsNotAString()
        {
            var tokens = Tokenize("x = early$\nearly$ = 'a'");
            Assert.Equal(TokenType.Macro, Find(tokens, 0, "early$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "early$").Type);
        }

        [Fact]
        public void GreekName_IsOneToken()
        {
            var tokens = Tokenize("α$ = 'a'\nω$ = α$ + 'b'");
            Assert.Equal(TokenType.StringVariable, Find(tokens, 0, "α$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "ω$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "α$").Type);
        }

        [Fact]
        public void StringFunctionCall_IsFunction()
        {
            var tokens = Tokenize("s$ = 'abc'\nn = len$(s$) + 1\nt$ = left$(s$; 2)");
            Assert.Equal(TokenType.Function, Find(tokens, 1, "len$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "s$").Type);
            Assert.Equal(TokenType.Function, Find(tokens, 2, "left$").Type);
        }

        [Fact]
        public void StringFunctionBeatsSuffixMacro()
        {
            var tokens = Tokenize("#def t$ = q\nx = left$('abc'; 2)");
            Assert.Equal(TokenType.Function, Find(tokens, 1, "left$").Type);
        }

        [Fact]
        public void LiteralInsideFunctionCall_IsStringLiteral()
        {
            var tokens = Tokenize("x = len$('abc')");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 0, "'abc'").Type);
        }

        [Fact]
        public void QuoteAfterNumericAssignment_StaysComment()
        {
            var tokens = Tokenize("a = 5 'comment");
            Assert.Equal(TokenType.Comment, Find(tokens, 0, "'comment").Type);
        }

        [Fact]
        public void QuoteAfterStringLiteral_StaysComment()
        {
            var tokens = Tokenize("s$ = 'x' 'comment");
            Assert.Equal("'x':StringLiteral 'comment:Comment", Types(tokens, 0, TokenType.StringLiteral, TokenType.Comment));
        }

        [Fact]
        public void TextAndHeading_ExpandStringNames()
        {
            var tokens = Tokenize("s$ = 'x'\n'Value s$ ok'\n\"Title s$");
            Assert.Equal(TokenType.StringVariable, Find(tokens, 1, "s$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 2, "s$").Type);
        }

        [Fact]
        public void NameInTextBeforeDeclaration_IsNotAString()
        {
            var tokens = Tokenize("'Value s$ ok'\ns$ = 'x'");
            Assert.DoesNotContain(tokens, t => t.Line == 0 && t.Type == TokenType.StringVariable);
        }

        [Fact]
        public void ComparisonOperands_AreLiterals()
        {
            var tokens = Tokenize("s$ = 'a'\n#if s$ ≡ 'a'\n'same\n#end if\nb = s$ ≡ 'a'");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 1, "'a'").Type);
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 4, "'a'").Type);
        }

        [Fact]
        public void LiteralContinuedWithLineBreak_SpansBothLines()
        {
            var tokens = Tokenize("u$ = 'long _\n continued'\nx = 1");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 0, "'long").Type);
            Assert.Equal(TokenType.LineContinuation, Find(tokens, 0, " _").Type);
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 1, " continued'").Type);
            Assert.Equal(TokenType.Variable, Find(tokens, 2, "x").Type);
        }

        [Fact]
        public void LiteralAfterContinuedAssignment_IsStringLiteral()
        {
            var tokens = Tokenize("w$ = _\n 'abc'");
            Assert.Equal(TokenType.StringLiteral, Find(tokens, 1, "'abc'").Type);
        }

        [Fact]
        public void ExactMacroBeatsString()
        {
            var tokens = Tokenize("#def x$ = abc\nx$ = 'test'");
            Assert.Equal(TokenType.Macro, Find(tokens, 1, "x$").Type);
            Assert.Equal(TokenType.Comment, Find(tokens, 1, "'test'").Type);
        }

        [Fact]
        public void StringFromInclude_CountsFromTheIncludeLine()
        {
            File.WriteAllText(Path.Combine(_dir, "lib.cpd"), "libName$ = 'lib'\n");
            var main = "'Before: libName$\n#include lib.cpd\nx = len$(libName$)\n'After: libName$";
            var tokens = Tokenize(main, Path.Combine(_dir, "main.cpd"));
            Assert.DoesNotContain(tokens, t => t.Line == 0 && t.Type == TokenType.StringVariable);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 2, "libName$").Type);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 3, "libName$").Type);
        }

        [Fact]
        public void StringFromMacroOutput_IsStringVariable()
        {
            var tokens = Tokenize("#def make$\n    made$ = 'x'\n#end def\nmake$\n'Made: made$");
            Assert.Equal(TokenType.StringVariable, Find(tokens, 4, "made$").Type);
        }

        [Fact]
        public void MacroCallsOff_LeavesDollarTextAlone()
        {
            var content = "s$ = 'a'\n#settings {\"macroCalls\": \"off\"}\n'var price$ = total$; s$\ns$ = 'b'\n#end settings\n'On again s$";
            var tokens = Tokenize(content);
            Assert.DoesNotContain(tokens, t => t.Line is 2 or 3 && t.Type is TokenType.Macro or TokenType.StringVariable);
            Assert.Equal(TokenType.StringVariable, Find(tokens, 5, "s$").Type);
        }

        [Fact]
        public void MacroCallsOffByDefault_LeavesDollarTextAlone()
        {
            var content = "s$ = 'a'\n'Text s$";
            var tokenizer = new CalcpadTokenizer();
            tokenizer.SetResolvedContent(new ContentResolver().GetStagedContent(content, null, Calcpad.Core.MacroCallMode.Off));
            var tokens = tokenizer.Tokenize(content).Tokens;
            Assert.DoesNotContain(tokens, t => t.Type is TokenType.StringVariable or TokenType.StringLiteral);
        }

        [Fact]
        public void HtmlContentLine_MarksStringNames()
        {
            var tokens = Tokenize("s$ = 'a'\n#html\n<p>s$</p>\n#end html");
            Assert.Equal(TokenType.StringVariable, Find(tokens, 2, "s$").Type);
        }

        [Fact]
        public void FindStringNames_ReadsDeclarationsInExpandedText()
        {
            var names = CalcpadTokenizer.FindStringNames(["a = 1", "s$ = 'x'", "t$ = s$ + 'y'", "n$ = 5"]);
            Assert.Equal(1, names["s$"]);
            Assert.Equal(2, names["t$"]);
            Assert.DoesNotContain("n$", names.Keys);
        }
    }
}
