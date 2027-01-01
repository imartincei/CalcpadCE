namespace Calcpad.Tests
{
    public class TemperatureComparisonTests
    {
        private static string Run(params string[] lines)
        {
            var calc = new TestCalc(new());
            calc.Run(lines);
            return calc.ToString().Replace('\u2002', ' ');
        }

        [Theory]
        [InlineData("30°C > 283.15K", 1)]
        [InlineData("30°C < 283.15K", 0)]
        [InlineData("283.15K < 30°C", 1)]
        [InlineData("30°C ≡ 303.15K", 1)]
        [InlineData("30°C ≠ 303.15K", 0)]
        [InlineData("0.1°C ≡ 273.25K", 1)]
        [InlineData("30°C ≥ 303.15K", 1)]
        [InlineData("30°C ≤ 303.15K", 1)]
        [InlineData("212°F ≡ 100°C", 1)]
        [InlineData("-40°F ≡ -40°C", 1)]
        [InlineData("50°F > 11°C", 0)]
        [InlineData("491.67°R ≡ 0°C", 1)]
        [InlineData("540°R ≡ 300K", 1)]
        [InlineData("30°C > 20°C", 1)]
        [Trait("Category", "Temperature")]
        public void AbsoluteTemperatures(string expression, double expected)
        {
            Assert.Equal(expected, new TestCalc(new()).Run(expression));
            Assert.Equal(expected, new TestCalc(new() { IsComplex = true }).Run(expression));
        }

        [Theory]
        [InlineData("10Δ°C ≡ 18Δ°F")]
        [InlineData("10Δ°C < 20K")]
        [InlineData("10°C + 5Δ°C ≡ 15°C")]
        [InlineData("2m ≡ 200cm")]
        [Trait("Category", "Temperature")]
        public void DifferencesAndOtherUnitsAreUnchanged(string expression) =>
            Assert.Equal(1, new TestCalc(new()).Run(expression));

        [Theory]
        [InlineData("[30°C; 10°C; 20°C]")]
        [InlineData("hp([30; 10; 20]*°C)")]
        [Trait("Category", "Temperature")]
        public void VectorsAgainstKelvin(string vector)
        {
            Assert.Equal("[1 0 0]", Run($"v = {vector}", "v > 293.15K"));
            Assert.Equal("[1 0 1]", Run($"v = {vector}", "293.15K ≤ v"));
            Assert.Equal("[0 0 1]", Run($"v = {vector}", "v ≡ 293.15K"));
            Assert.Equal("[0 0 1]", Run($"v = {vector}", "v ≡ hp([283.15; 293.15; 293.15]*K)"));
            Assert.Equal("[1 3]", Run($"v = {vector}", "find_ge(v; 293.15K; 1)"));
            Assert.Equal("1", Run($"v = {vector}", "count(v; 293.15K; 1)"));
            Assert.Equal("3", Run($"v = {vector}", "search(v; 293.15K; 1)"));
        }

        // Elements that were never filled are 0°C, not 0K.
        [Fact]
        [Trait("Category", "Temperature")]
        public void HpZerosAreConverted()
        {
            Assert.Equal("[1 1 1]", Run("v = hp([30; 0; 0]*°C)", "v > 270K"));
            Assert.Equal(4, new TestCalc(new()).Run(["M = hp([30; 0|0; 0]*°C)", "sum(M > 270K)"]));
            Assert.Equal(3, new TestCalc(new()).Run(["M = hp([30; 0|0; 0]*°C)", "mcount(M; 273.15K)"]));
        }

        [Fact]
        [Trait("Category", "Temperature")]
        public void MinMaxAndSort()
        {
            Assert.Equal("16.85°C", Run("min(30°C; 290K)"));
            Assert.Equal("30°C", Run("max(30°C; 290K)"));
            Assert.Equal("16.85°C", Run("v = [30°C; 290K]", "min(v)"));
            Assert.Equal("30°C", Run("v = [30°C; 290K]", "max(v)"));
            Assert.Equal("[10°C 290K 30°C]", Run("sort([30°C; 290K; 10°C])"));
            Assert.Equal("[3 2 1]", Run("order([30°C; 290K; 10°C])"));
        }

        [Fact]
        [Trait("Category", "Temperature")]
        public void MatrixLookup()
        {
            foreach (var matrix in new[] { "[10°C; 20°C|30°C; 40°C]", "hp([10; 20|30; 40]*°C)" })
            {
                var M = $"M = {matrix}";
                Assert.Equal(1, new TestCalc(new()).Run([M, "v = vlookup_eq(M; 303.15K; 1; 2)", "v.1 ≡ 40°C"]));
                Assert.Equal(1, new TestCalc(new()).Run([M, "v = hlookup_eq(M; 293.15K; 1; 2)", "v.1 ≡ 40°C"]));
                Assert.Equal(1, new TestCalc(new()).Run([M, "mcount(M; 303.15K)"]));
            }
        }
    }
}
