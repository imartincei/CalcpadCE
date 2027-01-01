namespace Calcpad.Tests
{
    public class MatrixUnitsTests
    {
        private static readonly string[] Indexes = ["(1; 1)", "(1; 2)", "(2; 1)", "(2; 2)"];

        private static TestCalc Setup(bool hp)
        {
            var calc = new TestCalc(new());
            foreach (var (name, value) in new[]
            {
                ("A", "[1m; 2m|3m; 4m]"),
                ("B", "[10dm; 5dm|40dm; 20dm]"),
                ("K", "[1kg; 2kg|3kg; 4kg]"),
                ("C", "vec2col([1m; 2m; 3m])"),
                ("v", "[10dm; 5dm; 40dm]")
            })
                calc.Run(hp ? $"{name} = hp({value})" : $"{name} = {value}");
            return calc;
        }

        [Theory]
        [InlineData("A + B", "2m", "2.5m", "7m", "6m")]
        [InlineData("A - B", "0m", "1.5m", "-1m", "2m")]
        [InlineData("A*B", "9m^2", "4.5m^2", "19m^2", "9.5m^2")]
        [InlineData("A/B", "1", "4", "0.75", "2")]
        [InlineData("A÷B", "1", "4", "0.75", "2")]
        [InlineData("A\\B", "1", "4", "0", "2")]
        [InlineData("A ≡ B", "1", "0", "0", "0")]
        [InlineData("A ≠ B", "0", "1", "1", "1")]
        [InlineData("A < B", "0", "0", "1", "0")]
        [InlineData("A > B", "0", "1", "0", "1")]
        [InlineData("A ≤ B", "1", "0", "1", "0")]
        [InlineData("A ≥ B", "1", "1", "0", "1")]
        [InlineData("(A - 1m) ∧ B", "0", "1", "1", "1")]
        [InlineData("(A - 1m) ∨ (B - 10dm)", "0", "1", "1", "1")]
        [InlineData("(A - 1m) ⊕ B", "1", "0", "0", "0")]
        [Trait("Category", "MatrixUnits")]
        public void MatrixWithMatrix(string expression, params string[] expected)
        {
            Assert.Equal(expected, Setup(false).Elements(expression, Indexes));
            Assert.Equal(expected, Setup(true).Elements(expression, Indexes));
        }

        [Theory]
        [InlineData("A + 20dm", "3m", "4m", "5m", "6m")]
        [InlineData("2m + A", "3m", "4m", "5m", "6m")]
        [InlineData("A - 20dm", "-1m", "0m", "1m", "2m")]
        [InlineData("2m - A", "1m", "0m", "-1m", "-2m")]
        [InlineData("A*2m", "2m^2", "4m^2", "6m^2", "8m^2")]
        [InlineData("2m*A", "2m^2", "4m^2", "6m^2", "8m^2")]
        [InlineData("A/2s", "0.5m∕s", "1m∕s", "1.5m∕s", "2m∕s")]
        [InlineData("A/20dm", "0.5", "1", "1.5", "2")]
        [InlineData("120dm/A", "12", "6", "4", "3")]
        [InlineData("120dm÷A", "12", "6", "4", "3")]
        [InlineData("50dm\\A", "5", "2", "1", "1")]
        [InlineData("12/A ≡ [12m^-1; 6m^-1|4m^-1; 3m^-1]", "1", "1", "1", "1")]
        [InlineData("-A", "-1m", "-2m", "-3m", "-4m")]
        [InlineData("A ≥ 20dm", "0", "1", "1", "1")]
        [InlineData("20dm ≥ A", "1", "1", "0", "0")]
        [Trait("Category", "MatrixUnits")]
        public void MatrixWithScalar(string expression, params string[] expected)
        {
            Assert.Equal(expected, Setup(false).Elements(expression, Indexes));
            Assert.Equal(expected, Setup(true).Elements(expression, Indexes));
        }

        [Theory]
        [InlineData("A^2", "1m^2", "4m^2", "9m^2", "16m^2")]
        [InlineData("A^[2; 2|2; 2]", "1m^2", "4m^2", "9m^2", "16m^2")]
        [InlineData("A⦼2", "1m", "0m", "1m", "0m")]
        [InlineData("A⦼[2; 2|2; 2]", "1m", "0m", "1m", "0m")]
        [Trait("Category", "MatrixUnits")]
        public void UnitlessSecondOperand(string expression, params string[] expected)
        {
            Assert.Equal(expected, Setup(false).Elements(expression, Indexes));
            Assert.Equal(expected, Setup(true).Elements(expression, Indexes));
        }

        [Theory]
        [InlineData("C + v", "2m", "2.5m", "7m")]
        [InlineData("v + C ≡ vec2col([2m; 2.5m; 7m])", "1", "1", "1")]
        [InlineData("C - v", "0m", "1.5m", "-1m")]
        [InlineData("C/v", "1", "4", "0.75")]
        [InlineData("v/C", "1", "0.25", "1.33")]
        [InlineData("C ≥ v", "1", "1", "0")]
        [InlineData("v ≥ C", "1", "0", "1")]
        [Trait("Category", "MatrixUnits")]
        public void ColumnMatrixWithVector(string expression, params string[] expected)
        {
            string[] indexes = ["(1; 1)", "(2; 1)", "(3; 1)"];
            Assert.Equal(expected, Setup(false).Elements(expression, indexes));
            Assert.Equal(expected, Setup(true).Elements(expression, indexes));
        }

        [Theory]
        [InlineData("A + K", "CPD-5422")]
        [InlineData("A - K", "CPD-5422")]
        [InlineData("A ≡ K", "CPD-5422")]
        [InlineData("A < K", "CPD-5422")]
        [InlineData("A + 1kg", "CPD-5422")]
        [InlineData("1kg - A", "CPD-5422")]
        [InlineData("A + 1", "CPD-5422")]
        [InlineData("A ≥ 1kg", "CPD-5422")]
        [InlineData("A^B", "CPD-5401")]
        [InlineData("A!", "CPD-5409")]
        [InlineData("A⦼B", "CPD-5424")]
        [Trait("Category", "MatrixUnits")]
        public void InvalidUnits(string expression, string code)
        {
            Assert.Equal(code, Assert.Throws<MathParserException>(() => Setup(false).Run(expression)).Code);
            Assert.Equal(code, Assert.Throws<MathParserException>(() => Setup(true).Run(expression)).Code);
        }

        [Fact]
        [Trait("Category", "MatrixUnits")]
        public void MatrixTimesVector() =>
            Assert.Equal(["2m^2", "5m^2"], Setup(false).Elements("A*[10dm; 5dm]", "1", "2"));

        [Fact]
        [Trait("Category", "MatrixUnits")]
        public void HPMatrixHasOneUnit()
        {
            var calc = new TestCalc(new());
            Assert.Equal(["1m", "2m", "3m", "4m"], calc.Elements("hp([1m; 20dm|300cm; 4m])", Indexes));
            var ex = Assert.Throws<MathParserException>(() => calc.Run("hp([1m; 2m|3kg; 4m])"));
            Assert.Equal("CPD-5422", ex.Code);
        }

        [Theory]
        [InlineData("T + U", "15°C", "40°C", "70°C")]
        [InlineData("T - U", "5°C", "0°C", "-10°C")]
        [InlineData("T < U", "0", "0", "1")]
        [InlineData("T + 4°C", "14°C", "24°C", "34°C")]
        [InlineData("4°C - T", "-6°C", "-16°C", "-26°C")]
        [InlineData("T/5°C", "2", "4", "6")]
        [InlineData("T ≥ 20°C", "0", "1", "1")]
        [Trait("Category", "MatrixUnits")]
        public void ColumnMatrixWithTemperatures(string expression, params string[] expected)
        {
            string[] indexes = ["(1; 1)", "(2; 1)", "(3; 1)"];
            foreach (var hp in new[] { "", "hp" })
            {
                var calc = new TestCalc(new());
                calc.Run([$"T = {hp}(vec2col([10°C; 20°C; 30°C]))", $"U = {hp}(vec2col([5°C; 20°C; 40°C]))"]);
                Assert.Equal(expected, calc.Elements(expression, indexes));
            }
        }
    }
}
