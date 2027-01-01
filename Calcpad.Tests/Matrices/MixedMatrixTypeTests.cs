namespace Calcpad.Tests
{
    public class MixedMatrixTypeTests
    {
        private static readonly string[] ElementwiseOperators =
            ["+", "-", "/", "\\", "÷", "⦼", "^", "≡", "≠", "<", ">", "≤", "≥", "∧", "∨", "⊕"];

        private static readonly string[] Types = ["rectangular", "diagonal", "ltriang", "utriang", "symmetric"];

        private static string Left(string type) => type switch
        {
            "rectangular" => "[2; -1; 4|3; 0; 5|1; -2; 3]",
            "diagonal" => "vec2diag([2; -3; 4])",
            "ltriang" => "copy([2; 0; 0|-1; 3; 0|4; 0; -2]; ltriang(3); 1; 1)",
            "utriang" => "copy([2; -1; 4|0; 3; 0|0; 0; -2]; utriang(3); 1; 1)",
            "symmetric" => "copy([2; -1; 4|-1; 3; 0|4; 0; -2]; symmetric(3); 1; 1)",
            _ => throw new ArgumentException(type)
        };

        private static string Right(string type) => type switch
        {
            "rectangular" => "[1; -1; 2|3; 2; 0|-4; 5; 3]",
            "diagonal" => "vec2diag([2; 5; -1])",
            "ltriang" => "copy([1; 0; 0|-1; 4; 0|2; 5; 3]; ltriang(3); 1; 1)",
            "utriang" => "copy([1; -1; 2|0; 4; 5|0; 0; 3]; utriang(3); 1; 1)",
            "symmetric" => "copy([1; -1; 2|-1; 4; 5|2; 5; 3]; symmetric(3); 1; 1)",
            _ => throw new ArgumentException(type)
        };

        public static TheoryData<string, string, bool> Pairs()
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var left in Types)
                foreach (var right in Types)
                    if (left != right)
                    {
                        data.Add(left, right, false);
                        data.Add(left, right, true);
                    }
            return data;
        }

        public static TheoryData<string, string, bool> PairsAndSameTypes()
        {
            var data = Pairs();
            foreach (var type in Types)
            {
                data.Add(type, type, false);
                data.Add(type, type, true);
            }
            return data;
        }

        public static TheoryData<string, bool> AllTypes()
        {
            var data = new TheoryData<string, bool>();
            foreach (var type in Types)
            {
                data.Add(type, false);
                data.Add(type, true);
            }
            return data;
        }

        private static string Hp(string expression, bool hp) => hp ? $"hp({expression})" : expression;

        private static TestCalc Setup(string a, string b, bool hp, string sizeA = "3; 3", string sizeB = "3; 3",
            string unitA = "1", string unitB = "1")
        {
            var calc = new TestCalc(new() { Decimals = 10 });
            var matrix = hp ? "matrix_hp" : "matrix";
            calc.Run([
                $"A = {Hp(a, hp)}",
                $"B = {Hp(b, hp)}",
                $"A_full = copy(A; {matrix}({sizeA})*{unitA}; 1; 1)",
                $"B_full = copy(B; {matrix}({sizeB})*{unitB}; 1; 1)"
            ]);
            return calc;
        }

        private static void AssertSameAsFull(TestCalc calc, IEnumerable<string> operators)
        {
            List<string> expected = [], actual = [], inFunction = [];
            foreach (var o in operators)
            {
                calc.Run($"A_full {o} B_full");
                expected.Add(Result(o));
                calc.Run($"A {o} B");
                actual.Add(Result(o));
                calc.Run([$"f(x; y) = x {o} y", "f(A; B)"]);
                inFunction.Add(Result(o));
            }
            Assert.Equal(expected, actual);
            Assert.Equal(expected, inFunction);

            // Undefined can have a unit or not, depending on the matrix type.
            string Result(string o) => $"{o} {calc}".Replace("Undefined m", "Undefined ");
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        [Trait("Category", "MixedMatrixTypes")]
        public void SameResultAsFullMatrices(string left, string right, bool hp) =>
            AssertSameAsFull(Setup(Left(left), Right(right), hp), [.. ElementwiseOperators, "*"]);

        [Theory]
        [MemberData(nameof(PairsAndSameTypes))]
        [Trait("Category", "MixedMatrixTypes")]
        public void SameResultAsFullMatricesWithUnits(string left, string right, bool hp)
        {
            // Standard matrices have no units in the zeros outside their structure.
            var (unitA, unitB) = hp ? ("1m", "1dm") : ("1", "1");
            AssertSameAsFull(Setup(Left(left) + "*1m", Right(right) + "*1dm", hp, unitA: unitA, unitB: unitB),
                ElementwiseOperators.Except(["^", "⦼"]));
            AssertSameAsFull(Setup(Left(left) + "*1m", Right(right), hp, unitA: unitA), ["⦼"]);
        }

        [Theory]
        [InlineData("vec2diag([1m; 2m])", "vec2diag([10dm; 5dm])", "2m", "2.5m")]
        [InlineData("mfill(ltriang(2); 1)*1m", "mfill(ltriang(2); 5)*1dm", "1.5m", "1.5m")]
        [InlineData("mfill(utriang(2); 1)*1m", "mfill(utriang(2); 5)*1dm", "1.5m", "1.5m")]
        [InlineData("mfill(symmetric(2); 1)*1m", "mfill(symmetric(2); 5)*1dm", "1.5m", "1.5m")]
        [Trait("Category", "MixedMatrixTypes")]
        public void SpecialMatricesWithScaledUnits(string a, string b, params string[] diagonal)
        {
            Assert.Equal(diagonal, new TestCalc(new()).Elements($"{a} + {b}", "(1; 1)", "(2; 2)"));
            Assert.Equal(diagonal, new TestCalc(new()).Elements($"hp({a}) + hp({b})", "(1; 1)", "(2; 2)"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "MixedMatrixTypes")]
        public void ColumnWithRectangular(bool hp)
        {
            const string column = "vec2col([2; -3; 4])";
            const string rectangular = "copy(vec2col([2; 5; -1]); matrix(3; 1); 1; 1)";
            AssertSameAsFull(Setup(column, rectangular, hp, "3; 1", "3; 1"), ElementwiseOperators);
            AssertSameAsFull(Setup(rectangular, column, hp, "3; 1", "3; 1"), ElementwiseOperators);
            AssertSameAsFull(Setup(column, "matrix(1; 3) + 2", hp, "3; 1", "1; 3"), ["*"]);
            AssertSameAsFull(Setup(Left("rectangular"), column, hp, "3; 3", "3; 1"), ["*"]);
        }

        [Theory]
        [InlineData("rectangular", "[23 31 15]", false)]
        [InlineData("rectangular", "[23 31 15]", true)]
        [InlineData("diagonal", "[4 -3 20]", false)]
        [InlineData("diagonal", "[4 -3 20]", true)]
        [InlineData("ltriang", "[4 1 -2]", false)]
        [InlineData("ltriang", "[4 1 -2]", true)]
        [InlineData("utriang", "[23 3 -10]", false)]
        [InlineData("utriang", "[23 3 -10]", true)]
        [InlineData("symmetric", "[23 1 -2]", false)]
        [InlineData("symmetric", "[23 1 -2]", true)]
        [Trait("Category", "MatrixTimesVector")]
        public void MatrixTimesVector(string type, string expected, bool hp)
        {
            var calc = new TestCalc(new());
            calc.Run($"{Hp(Left(type), hp)}*{Hp("[2; 1; 5]", hp)}");
            Assert.Equal(expected, calc.ToString());
        }

        [Theory]
        [MemberData(nameof(AllTypes))]
        [Trait("Category", "MatrixSizes")]
        public void MatrixWithShorterVector(string type, bool hp)
        {
            var calc = new TestCalc(new());
            var ex = Assert.Throws<MathParserException>(() => calc.Run($"{Hp(Left(type), hp)}*{Hp("[2; 1]", hp)}"));
            Assert.Equal("CPD-5512", ex.Code);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "MatrixSizes")]
        public void RowMatrixWithVector(bool hp)
        {
            var calc = new TestCalc(new());
            calc.Run([$"M = {Hp("matrix(1; 3) + 2", hp)}", $"v = {Hp("[1; 2; 3]", hp)}"]);
            Assert.All(ElementwiseOperators, o =>
            {
                Assert.Equal("CPD-5512", Assert.Throws<MathParserException>(() => calc.Run($"M {o} v")).Code);
                Assert.Equal("CPD-5512", Assert.Throws<MathParserException>(() => calc.Run($"v {o} M")).Code);
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "MatrixSizes")]
        public void MatricesWithDifferentSizes(bool hp)
        {
            var calc = new TestCalc(new());
            calc.Run([$"M = {Hp("matrix(2; 3) + 2", hp)}", $"N = {Hp("matrix(3; 2) + 2", hp)}"]);
            Assert.All(ElementwiseOperators, o =>
                Assert.Equal("CPD-5512", Assert.Throws<MathParserException>(() => calc.Run($"M {o} N")).Code));
            Assert.Equal("CPD-5512", Assert.Throws<MathParserException>(() => calc.Run("M*M")).Code);
        }
    }
}
