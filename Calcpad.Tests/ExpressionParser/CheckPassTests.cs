using System.IO;
using System.Linq;

namespace Calcpad.Tests
{
    public class CheckPassTests
    {
        private static (int Line, string Code)[] Check(string code) =>
            new ExpressionParser().Check(code).Select(e => (e.SourceLine, e.Code)).OrderBy(e => e).ToArray();

        [Fact]
        public void StrayElse_DoesNotStopTheCheck()
        {
            Assert.Equal([(1, "CPD-3105"), (2, "CPD-3401"), (3, "CPD-3105")], Check("#else\nx = 1 + * 2\n#end if"));
        }

        [Fact]
        public void UntakenBranch_IsChecked()
        {
            Assert.Equal([(3, "CPD-3407"), (5, "CPD-3101")], Check("x = 1\n#if x > 5\na = 1 +\n#else\nb = (2\n#end if"));
        }

        [Theory]
        [InlineData("c = undefinedvar + 1", 1)]
        [InlineData("Q = 1\nc = q", 2)]
        [InlineData("#if 0\nc = typo + 1\n#end if", 2)]
        [InlineData("f(x) = $Inline{q = 1; q + zz}", 1)]
        [InlineData("#hide zz > 0\n#end hide", 1)]
        [InlineData("a = b + 1\nb = 2", 1)]
        [InlineData("#if zz > 0\n#end if\nzz = 1", 1)]
        [InlineData("#for i = 1 : 2\ny = z\n#loop\nz = 1", 2)]
        public void NameUndefinedWhenRead_IsReported(string code, int line)
        {
            Assert.Equal([(line, "CPD-3301")], Check(code));
        }

        [Theory]
        [InlineData("#for i = 1 : 2\n#if i > 1\ny = z\n#end if\nz = i\n#loop")]
        [InlineData("#while 1\n#if 0\ny = z\n#end if\n#for i = 1 : 2\nz = i\n#loop\n#loop")]
        [InlineData("f(x) = x*k\nk = 2\ny = f(1)")]
        [InlineData("#if 1\nx = 1\n#else\ny = x\n#end if")]
        [InlineData("L = 2m\nA = L*kN/m")]
        [InlineData("f(x; y) = x*y + z\nz = 1")]
        [InlineData("r = $Root{x^2 - 4 @ x = 0 : 5}")]
        [InlineData("s = $Sum{k @ k = 1 : 3}")]
        [InlineData("#for i = 1 : 3\ny = i\n#loop")]
        [InlineData("$Plot{sin(t) @ t = 0 : 1}")]
        [InlineData("$Map{x*y @ x = 0 : 1 & y = 0 : 1}")]
        [InlineData("f(x; z = 1) = x + z\nr = f(1; z = 2)")]
        [InlineData("M = [1; 2|3; 4]\nL = lu(M)\np = ind")]
        [InlineData("#noc\ny = undefinedvar\n#equ")]
        [InlineData("x_min = $Inf{x^2 @ x = -1 : 1}\ny = x_inf")]
        public void NameDefinedWhenRead_IsNotReported(string code)
        {
            Assert.Empty(Check(code));
        }

        [Fact]
        public void ReadTarget_IsDefined()
        {
            Assert.Empty(Check("#read M from data.csv\ny = M"));
        }

        [Theory]
        [InlineData("s$ = 'abc'\nn = len$(s$)\nm = n + 1")]
        [InlineData("s$ = 'abc'\nt$ = s$ + 'd' + string$(1)\n'Name: t$")]
        [InlineData("s$ = 'abc'\na = s$ ≡ 'abc'\n#if s$ ≡ 'abc'\nb = a\n#end if")]
        [InlineData("s$ = 'a'\nb = left$(s$; 1) ≡ 'a'")]
        public void StringLines_WithoutMistakes_ReportNothing(string code)
        {
            var errors = Check(code);
            Assert.DoesNotContain(errors, e => e.Code == "CPD-3301");
            Assert.DoesNotContain(errors, e => e.Code == "CPD-3401");
        }

        [Fact]
        public void StringFunctionDefinition_IsRegistered()
        {
            Assert.Empty(Check("s$ = 'abc'\nf(x) = len$(s$)*x\ny = f(2)"));
        }

        [Fact]
        public void StringLine_HasSyntaxChecks()
        {
            Assert.Equal([(2, "CPD-3407")], Check("s$ = 'abc'\nx = len$(s$) + \n"));
            Assert.Equal([(2, "CPD-3401")], Check("s$ = 'abc'\nx = len$(s$) +* 2 + val$('1')"));
        }

        [Fact]
        public void StringTarget_WithNumber_IsAnError()
        {
            Assert.Equal([(2, "CPD-3201"), (3, "CPD-3301")], Check("var$ = 'zz'\nvar$ = 5\nb = zz + 1"));
        }

        [Fact]
        public void StringTarget_WithoutNumber_StillReportsUndefinedNames()
        {
            Assert.Equal([(2, "CPD-3301")], Check("var$ = 'zz'\nb = zz + 1"));
        }

        [Theory]
        [InlineData("s$ = left$('abc')", 1)]
        [InlineData("s$ = 'a'\nx = len$(s$; 1)", 2)]
        [InlineData("s$ = 'a'\nx = len$(left$(s$))", 2)]
        [InlineData("s$ = concat$()", 1)]
        public void StringFunction_WrongArity_IsReported(string code, int line)
        {
            Assert.Equal([(line, "CPD-3302")], Check(code));
        }

        [Fact]
        public void UnterminatedLiteral_IsReported()
        {
            Assert.Equal([(1, "CPD-3211")], Check("s$ = 'abc"));
        }

        [Fact]
        public void MacroCallsOff_ChecksDollarAsPlainText()
        {
            Assert.Empty(Check("#settings {\"macroCalls\": \"off\"}\n'Cost a$\n#end settings"));
        }

        [Fact]
        public void UndefinedName_CoversTheName()
        {
            var error = new ExpressionParser().Check("'Text' c = 2*zz 'more'").Single();
            Assert.Equal((13, 15), (error.StartColumn, error.EndColumn));
        }

        [Fact]
        public void EmptyLoopHeader_DoesNotStopTheCheck()
        {
            Assert.Equal([(1, "CPD-3105"), (1, "CPD-5102"), (3, "CPD-3401")], Check("#while\nw = 1\nq = 1 + * 2"));
        }

        [Fact]
        public void HiddenKeywordLines_AreChecked()
        {
            Assert.Contains((2, "CPD-5121"), Check("#hide\n#for i 1 2\n#loop\n#show"));
        }

        [Theory]
        [InlineData("#loop", 1)]
        [InlineData("#continue", 1)]
        [InlineData("#for i = 1 : 3\n#if i > 1\n#loop\n#end if", 3)]
        [InlineData("#repeat 2\nx = 1", 1)]
        public void LoopStructure_IsChecked(string code, int line)
        {
            Assert.Equal([(line, "CPD-3105")], Check(code));
        }

        [Fact]
        public void TopLevelBreak_IsAllowed()
        {
            Assert.Empty(Check("x = 1\n#break\ny = 2"));
        }

        [Fact]
        public void FunctionBody_IsCheckedOnTheDefinitionLine()
        {
            Assert.Equal([(1, "CPD-3407")], Check("f(x) = x +\ny = 1"));
        }

        [Theory]
        [InlineData("f(x) = x + qq\ny = f(2)\nqq = 3", "f", 2, 4, 8)]
        [InlineData("f(x) = x + qq\ny = 1 + f(2)\nqq = 3\nz = f(1)", "f", 2, 8, 12)]
        [InlineData("f(x) = x + qq\ng(x) = 2*f(x)\ny = g(2)\nqq = 3", "f", 3, 4, 8)]
        [InlineData("f(x) = x + qq\n#if f(1) > 0\n#end if\nqq = 3", "f", 2, 4, 8)]
        public void FunctionBody_IsJudgedAtTheFirstCall(string code, string function, int callLine, int start, int end)
        {
            var error = new ExpressionParser().Check(code).Single();
            Assert.Equal((1, "CPD-3301"), (error.SourceLine, error.Code));
            Assert.Equal((11, 13), (error.StartColumn, error.EndColumn));
            Assert.Equal(new CalcpadCallSite(function, callLine, start, end), error.CallSite);
        }

        [Theory]
        [InlineData("f(x) = x + qq\nqq = 3\ny = f(2)")]
        [InlineData("f(x) = x + qq\nqq = 3")]
        [InlineData("f(x) = x + qq\n#for i = 1 : 2\ny = f(2)\nqq = 3\n#loop")]
        [InlineData("f(x) = x + qq\nqq = 1\nf(x) = x + ww\nww = 1\ny = f(1)")]
        public void FunctionBody_DefinedByTheFirstCall_IsNotReported(string code)
        {
            Assert.Empty(Check(code));
        }

        [Fact]
        public void FunctionBody_NeverCalled_IsJudgedAtTheEnd()
        {
            var error = new ExpressionParser().Check("f(x) = x + qq").Single();
            Assert.Equal((1, "CPD-3301"), (error.SourceLine, error.Code));
            Assert.Null(error.CallSite);
        }

        [Fact]
        public void PauseAndInput_DoNotStopTheCheck()
        {
            Assert.Equal([(4, "CPD-3401")], Check("x = 1\n#pause\n#input\ny = 1 + * 2"));
        }

        [Fact]
        public void Write_TouchesNoFile()
        {
            var path = Path.Combine(Path.GetTempPath(), $"calcpad-check-{System.Guid.NewGuid():N}.csv");
            Check($"M = [1; 2]\n#write M to {path}");
            Assert.False(File.Exists(path));
        }

        [Theory]
        [InlineData("#for i = 1 : 2\n#if i > 1\nzz ← 2\n#end if\nzz = 1\n#loop")]
        [InlineData("#for i = 1 : 2\n#if i > 1\ny = g(1)\n#end if\ng(x) = x\n#loop")]
        [InlineData("#for i = 1 : 2\ni ← 3\n#loop")]
        public void NameDefinedLaterInLoop_IsNotReported(string code)
        {
            Assert.Empty(Check(code));
        }

        [Theory]
        [InlineData("#for i = 1 : 2\nzz ← 2\n#loop", 2, "CPD-3410")]
        [InlineData("#for i = 1 : 2\ny = nofn(1)\n#loop", 2, "CPD-3305")]
        [InlineData("#if 0\ny = nofn(1)\n#end if", 2, "CPD-3305")]
        [InlineData("#if 0\nπ = 3\n#end if", 2, "CPD-3409")]
        [InlineData("#if 0\ny = 5 qqq\n#end if", 2, "CPD-3310")]
        public void NameErrors_AreReportedOnLinesThatDidNotRun(string code, int line, string expected)
        {
            Assert.Equal([(line, expected)], Check(code));
        }

        [Theory]
        [InlineData("x = (1 + 2", "CPD-3101", 4, 5)]
        [InlineData("x = sin((1 + 2)", "CPD-3101", 7, 8)]
        [InlineData("x = 1 + 2)", "CPD-3102", 9, 10)]
        [InlineData("x = [1; 2", "CPD-3103", 4, 5)]
        [InlineData("x = 1; 2]", "CPD-3104", 8, 9)]
        [InlineData("x = $Root{x - 1 @ x = 0 : 5", "CPD-3105", 4, 10)]
        [InlineData("x = $Root x - 1", "CPD-3106", 4, 9)]
        [InlineData("x = 1*2}", "CPD-3106", 7, 8)]
        [InlineData("x = (1 + [2)]", "CPD-5114", 11, 12)]
        public void BracketErrors_PointAtTheBracket(string code, string expected, int start, int end)
        {
            var error = Assert.Single(new ExpressionParser().Check(code));
            Assert.Equal((expected, start, end), (error.Code, error.StartColumn, error.EndColumn));
        }

        [Fact]
        public void LoopErrors_AreNotCapped()
        {
            var code = string.Join('\n', Enumerable.Range(0, 60).Select(_ => "x = 1 + * 2"));
            Assert.Equal(60, Check(code).Length);
        }
    }
}
