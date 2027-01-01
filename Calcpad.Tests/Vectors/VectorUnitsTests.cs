namespace Calcpad.Tests
{
    public class VectorUnitsTests
    {
        private static TestCalc Setup(bool hp, params string[] definitions)
        {
            var calc = new TestCalc(new());
            foreach (var definition in definitions)
            {
                var (name, value) = (definition[..1], definition[4..]);
                calc.Run(hp ? $"{name} = hp({value})" : definition);
            }
            return calc;
        }

        private static TestCalc Lengths(bool hp) =>
            Setup(hp, "a = [1m; 2m; 3m]", "b = [10dm; 5dm; 40dm]", "k = [1kg; 2kg; 3kg]");

        [Theory]
        [InlineData("a + b", "2m", "2.5m", "7m")]
        [InlineData("a - b", "0m", "1.5m", "-1m")]
        [InlineData("a*b", "1m^2", "1m^2", "12m^2")]
        [InlineData("a/b", "1", "4", "0.75")]
        [InlineData("a÷b", "1", "4", "0.75")]
        [InlineData("a\\b", "1", "4", "0")]
        [InlineData("a ≡ b", "1", "0", "0")]
        [InlineData("a ≠ b", "0", "1", "1")]
        [InlineData("a < b", "0", "0", "1")]
        [InlineData("a > b", "0", "1", "0")]
        [InlineData("a ≤ b", "1", "0", "1")]
        [InlineData("a ≥ b", "1", "1", "0")]
        [InlineData("k + [10hg; 5hg; 40hg]", "2kg", "2.5kg", "7kg")]
        [InlineData("[1m; 0m; 0m] ∧ b", "1", "0", "0")]
        [InlineData("[1m; 0m; 0m] ∨ [0m; 0m; 1m]", "1", "0", "1")]
        [InlineData("[1m; 0m; 0m] ⊕ [10dm; 5dm; 0dm]", "0", "1", "0")]
        [InlineData("a*k ≡ [1m*1kg; 2m*2kg; 3m*3kg]", "1", "1", "1")]
        [Trait("Category", "VectorUnits")]
        public void VectorWithVector(string expression, params string[] expected)
        {
            Assert.Equal(expected, Lengths(false).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Lengths(true).Elements(expression, "1", "2", "3"));
        }

        [Theory]
        [InlineData("a + 20dm", "3m", "4m", "5m")]
        [InlineData("20dm + a ≡ [3m; 4m; 5m]", "1", "1", "1")]
        [InlineData("a - 20dm", "-1m", "0m", "1m")]
        [InlineData("2m - a", "1m", "0m", "-1m")]
        [InlineData("a*2m", "2m^2", "4m^2", "6m^2")]
        [InlineData("2m*a", "2m^2", "4m^2", "6m^2")]
        [InlineData("a*20dm ≡ [2m^2; 4m^2; 6m^2]", "1", "1", "1")]
        [InlineData("20dm*a ≡ [2m^2; 4m^2; 6m^2]", "1", "1", "1")]
        [InlineData("a/2s", "0.5m∕s", "1m∕s", "1.5m∕s")]
        [InlineData("a/20dm", "0.5", "1", "1.5")]
        [InlineData("60dm/a", "6", "3", "2")]
        [InlineData("60dm÷a", "6", "3", "2")]
        [InlineData("50dm\\a", "5", "2", "1")]
        [InlineData("6/a ≡ [6m^-1; 3m^-1; 2m^-1]", "1", "1", "1")]
        [InlineData("6m^-1÷a ≡ [6m^-2; 3m^-2; 2m^-2]", "1", "1", "1")]
        [InlineData("5\\a ≡ [5m^-1; 2m^-1; 1m^-1]", "1", "1", "1")]
        [InlineData("[1m; 0m; 2m] ∧ 1", "1", "0", "1")]
        [InlineData("a ≥ 20dm", "0", "1", "1")]
        [InlineData("20dm ≥ a", "1", "1", "0")]
        [InlineData("a ≡ 20dm", "0", "1", "0")]
        [Trait("Category", "VectorUnits")]
        public void VectorWithScalar(string expression, params string[] expected)
        {
            Assert.Equal(expected, Lengths(false).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Lengths(true).Elements(expression, "1", "2", "3"));
        }

        [Theory]
        [InlineData("a^2", "1m^2", "4m^2", "9m^2")]
        [InlineData("a^[2; 2; 2]", "1m^2", "4m^2", "9m^2")]
        [InlineData("a⦼2", "1m", "0m", "1m")]
        [InlineData("a⦼[2; 2; 2]", "1m", "0m", "1m")]
        [Trait("Category", "VectorUnits")]
        public void UnitlessSecondOperand(string expression, params string[] expected)
        {
            Assert.Equal(expected, Lengths(false).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Lengths(true).Elements(expression, "1", "2", "3"));
        }

        [Theory]
        [InlineData("a + k", "CPD-5422")]
        [InlineData("a - k", "CPD-5422")]
        [InlineData("a ≡ k", "CPD-5422")]
        [InlineData("a < k", "CPD-5422")]
        [InlineData("a + 1kg", "CPD-5422")]
        [InlineData("1kg - a", "CPD-5422")]
        [InlineData("a + 1", "CPD-5422")]
        [InlineData("a ≥ 1kg", "CPD-5422")]
        [InlineData("a^b", "CPD-5401")]
        [InlineData("a!", "CPD-5409")]
        [InlineData("a⦼b", "CPD-5424")]
        [Trait("Category", "VectorUnits")]
        public void InvalidUnits(string expression, string code)
        {
            Assert.Equal(code, Assert.Throws<MathParserException>(() => Lengths(false).Run(expression)).Code);
            Assert.Equal(code, Assert.Throws<MathParserException>(() => Lengths(true).Run(expression)).Code);
        }

        [Theory]
        [InlineData("p + q", "2m", "2.5kg", "63s")]
        [InlineData("p - q", "0m", "1.5kg", "-57s")]
        [InlineData("p*r", "2m^2", "6kg·s", "12kg·s")]
        [InlineData("p/q", "1", "4", "0.05")]
        [InlineData("p > q", "0", "1", "0")]
        [Trait("Category", "VectorUnits")]
        public void DifferentUnitInEachElement(string expression, params string[] expected)
        {
            var calc = Setup(false, "p = [1m; 2kg; 3s]", "q = [10dm; 500g; 1min]", "r = [2m; 3s; 4kg]");
            Assert.Equal(expected, calc.Elements(expression, "1", "2", "3"));
        }

        [Fact]
        [Trait("Category", "VectorUnits")]
        public void HPVectorHasOneUnit()
        {
            var calc = new TestCalc(new());
            Assert.Equal(["1m", "2m", "3m"], calc.Elements("hp([1m; 20dm; 300cm])", "1", "2", "3"));
            var ex = Assert.Throws<MathParserException>(() => calc.Run("hp([1m; 2kg])"));
            Assert.Equal("CPD-5422", ex.Code);
        }

        [Theory]
        [InlineData("[1; 2; 3] + [4; 2]", "[5 4 3]")]
        [InlineData("[4; 2] + [1; 2; 3]", "[5 4 3]")]
        [InlineData("[1; 2; 3] - [4; 2]", "[-3 0 3]")]
        [InlineData("[4; 2] - [1; 2; 3]", "[3 0 -3]")]
        [InlineData("[1; 2; 3]*[4; 2]", "[4 4 0]")]
        [InlineData("[1; 2; 3]/[4; 2]", "[0.25 1 +∞]")]
        [InlineData("[4; 2]/[1; 2; 3]", "[4 1 0]")]
        [InlineData("[1; 2; 3] ≡ [4; 2]", "[0 1 0]")]
        [InlineData("[1; 2; 3] ≠ [4; 2]", "[1 0 1]")]
        [InlineData("[1; 2; 3] > [4; 2]", "[0 0 1]")]
        [InlineData("[4; 2] < [1; 2; 3]", "[0 0 1]")]
        [InlineData("[1; 2; 3] ∧ [4; 2]", "[1 1 0]")]
        [InlineData("[1; 2; 3] ∨ [4; 2]", "[1 1 1]")]
        [InlineData("[1; 2; 3] ⊕ [4; 2]", "[0 0 1]")]
        [InlineData("[1; 2; 3]÷[4; 2]", "[0.25 1 +∞]")]
        [InlineData("[4; 2]\\[7; 2; 3]", "[0 1 0]")]
        [InlineData("[4; 2]⦼[7; 2; 3]", "[4 0 0]")]
        [InlineData("[7; 2; 3]^[2; 2]", "[49 4 1]")]
        [InlineData("[4; 2]^[1; 2; 3]", "[4 4 0]")]
        [InlineData("[7; 2; 3] ≤ [4; 2]", "[0 1 0]")]
        [InlineData("[7; 2; 0] ≤ [4; 2]", "[0 1 1]")]
        [InlineData("[7; 2; 0] ≥ [4; 2]", "[1 1 1]")]
        [Trait("Category", "VectorSizes")]
        public void ShorterVectorIsPaddedWithZeros(string expression, string expected)
        {
            var calc = new TestCalc(new());
            calc.Run(expression);
            Assert.Equal(expected, calc.ToString());
            calc.Run(expression.Replace("[", "hp([").Replace("]", "])"));
            Assert.Equal(expected, calc.ToString());
        }

        [Theory]
        [InlineData("a + [10dm; 20dm]", "2m", "4m", "3m")]
        [InlineData("a - [10dm; 20dm]", "0m", "0m", "3m")]
        [InlineData("a ≥ [10dm; 30dm]", "1", "0", "1")]
        [InlineData("[10dm; 30dm] < a", "0", "0", "1")]
        [Trait("Category", "VectorSizes")]
        public void ShorterVectorWithUnits(string expression, params string[] expected)
        {
            Assert.Equal(expected, Lengths(false).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Lengths(true).Elements(expression.Replace("[", "hp([").Replace("]", "])"), "1", "2", "3"));
        }

        [Theory]
        [InlineData("t + u", "15°C", "40°C", "70°C")]
        [InlineData("t - u", "5°C", "0°C", "-10°C")]
        [InlineData("t < u", "0", "0", "1")]
        [InlineData("t ≡ u", "0", "1", "0")]
        [InlineData("t + 5°C", "15°C", "25°C", "35°C")]
        [InlineData("t + 5Δ°C", "15°C", "25°C", "35°C")]
        [InlineData("t*2", "20°C", "40°C", "60°C")]
        [InlineData("t/5°C", "2", "4", "6")]
        [InlineData("t > 15°C", "0", "1", "1")]
        [Trait("Category", "VectorUnits")]
        public void Temperatures(string expression, params string[] expected)
        {
            string[] definitions = ["t = [10°C; 20°C; 30°C]", "u = [5°C; 20°C; 40°C]"];
            Assert.Equal(expected, Setup(false, definitions).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Setup(true, definitions).Elements(expression, "1", "2", "3"));
        }

        [Theory]
        [InlineData("-a", "-1m", "-2m", "-3m")]
        [InlineData("-(a - 2m)", "1m", "0m", "-1m")]
        [InlineData("b - -a", "20dm", "25dm", "70dm")]
        [Trait("Category", "VectorUnits")]
        public void Negation(string expression, params string[] expected)
        {
            Assert.Equal(expected, Lengths(false).Elements(expression, "1", "2", "3"));
            Assert.Equal(expected, Lengths(true).Elements(expression, "1", "2", "3"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "VectorUnits")]
        public void InFunction(bool hp)
        {
            var calc = Lengths(hp);
            calc.Run(["f(x; y) = x + y", "g(x; y) = x*y", "h(x) = -x"]);
            Assert.Equal(["2m", "2.5m", "7m"], calc.Elements("f(a; b)", "1", "2", "3"));
            Assert.Equal(["1m^2", "1m^2", "12m^2"], calc.Elements("g(a; b)", "1", "2", "3"));
            Assert.Equal(["-1m", "-2m", "-3m"], calc.Elements("h(a)", "1", "2", "3"));
        }
    }
}
