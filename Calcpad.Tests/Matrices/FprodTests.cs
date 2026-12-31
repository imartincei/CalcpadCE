namespace Calcpad.Tests
{
    public class FprodTests
    {
        private static readonly string[] Types = ["full", "diagonal", "ltriang", "utriang", "symmetric"];

        // Values differ by row and column, and are symmetric.
        private static string Create(string type, string unit) => type switch
        {
            "full" => $"F*{unit}",
            "diagonal" => $"vec2diag(diag2vec(F)*{unit})",
            _ => $"copy(F*{unit}; {type}(n); 1; 1)"
        };

        public static TheoryData<string, string, int, bool> Pairs()
        {
            var data = new TheoryData<string, string, int, bool>();
            foreach (var a in Types)
                foreach (var b in Types)
                    foreach (var n in new[] { 1, 3, 120 })
                    {
                        data.Add(a, b, n, false);
                        data.Add(a, b, n, true);
                    }
            return data;
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        [Trait("Category", "Fprod")]
        public void EqualsSumOfElementProducts(string a, string b, int n, bool hp)
        {
            var calc = new TestCalc(new());
            calc.Run([
                $"n = {n}",
                "F = matrix(n; n)",
                "$Repeat{$Repeat{F.(i; j) = i + j + i*j @ j = 1 : n} @ i = 1 : n}"
            ]);
            var expected = 0d;
            for (int i = 1; i <= n; ++i)
                for (int j = 1; j <= n; ++j)
                    if (IsStored(a, i, j) && IsStored(b, i, j))
                        expected += Math.Pow(i + j + i * j, 2);

            var format = hp ? "fprod(hp({0}); hp({1}))" : "fprod({0}; {1})";
            var result = calc.Run(string.Format(format, Create(a, "1"), Create(b, "1")));
            Assert.Equal(1d, result / expected, 1e-12);
            result = calc.Run(string.Format(format, Create(a, "1m"), Create(b, "1dm")) + "/1m^2");
            Assert.Equal(1d, result * 10d / expected, 1e-12);
        }

        private static bool IsStored(string type, int i, int j) => type switch
        {
            "diagonal" => i == j,
            "ltriang" => i >= j,
            "utriang" => i <= j,
            _ => true
        };

        [Theory]
        [InlineData("fprod(vec2col([1m; 2m]); vec2col([3m; 4m]))", "11m^2")]
        [InlineData("fprod(vec2col([1m; 2m]); copy(vec2col([3m; 4m]); matrix(2; 1); 1; 1))", "11m^2")]
        [InlineData("fprod(hp(vec2col([1m; 2m])); hp(copy(vec2col([3m; 4m]); matrix(2; 1); 1; 1)))", "11m^2")]
        [InlineData("fprod([1m; 2kg|3s; 4]; [1kg; 2m|3kg*m/s; 4kg*m])/(1kg*m)", "30")]
        [Trait("Category", "Fprod")]
        public void ColumnsAndMixedUnits(string expression, string expected)
        {
            var calc = new TestCalc(new());
            calc.Run(expression);
            Assert.Equal(expected, calc.ToString());
        }

        [Fact]
        [Trait("Category", "Fprod")]
        public void InconsistentUnitsStillFail()
        {
            var calc = new TestCalc(new());
            var ex = Assert.Throws<MathParserException>(() => calc.Run("fprod([1m; 2m|3m; 4m]; [1; 2|3kg; 4])"));
            Assert.Equal("CPD-5422", ex.Code);
        }
    }
}
