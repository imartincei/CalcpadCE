namespace Calcpad.Tests
{
    public class HPMatrixUnitsTests
    {
        private static string Create(string type, int n, string unit)
        {
            var full = $"(matrix({n}; {n}) + 2)*{unit}";
            return type switch
            {
                "vector" => $"fill(vector({n}); 3)*{unit}",
                "full" => full,
                "diagonal" => $"diagonal({n}; 2)*{unit}",
                _ => $"copy({full}; {type}({n}); 1; 1)"
            };
        }

        public static TheoryData<string, string, int> Products()
        {
            string[] types = ["full", "diagonal", "ltriang", "utriang", "symmetric"];
            var data = new TheoryData<string, string, int>();
            foreach (var a in types)
                foreach (var b in types.Append("vector"))
                {
                    data.Add(a, b, 3);
                    data.Add(a, b, 20);
                }
            return data;
        }

        [Theory]
        [MemberData(nameof(Products))]
        [Trait("Category", "HPMatrixUnits")]
        public void ProductWithScaledUnits(string a, string b, int n)
        {
            var calc = new TestCalc(new());
            calc.Run([
                $"P = {Create(a, n, "1")}*{Create(b, n, "1")}/10",
                $"C = hp({Create(a, n, "1m")})*hp({Create(b, n, "1dm")})"
            ]);
            Assert.InRange(calc.Run("max(abs(C/1m^2 - P))"), 0d, 1e-12);
        }

        [Fact]
        [Trait("Category", "HPMatrixUnits")]
        public void RowTimesVectorWithScaledUnits()
        {
            var calc = new TestCalc(new());
            calc.Run("transp(vec2col(hp([2m; 3m; 4m])))*hp([10dm; 5dm; 40dm])");
            Assert.Equal("19.5m^2", calc.ToString());
        }

        [Fact]
        [Trait("Category", "HPMatrixUnits")]
        public void FprodWithScaledUnits()
        {
            var calc = new TestCalc(new());
            calc.Run("fprod(hp([1m; 2m|3m; 4m]); hp([10dm; 5dm|40dm; 20dm]))");
            Assert.Equal("22m^2", calc.ToString());
        }

        [Theory]
        [InlineData("A*2m + 1m^2", "[3m^2 5m^2|7m^2 9m^2]")]
        [InlineData("2m*A + 1m^2", "[3m^2 5m^2|7m^2 9m^2]")]
        [InlineData("A*20dm ≡ [2m^2; 4m^2|6m^2; 8m^2]", "[1 1|1 1]")]
        [InlineData("A*0m + 1m^2", "[1m^2 1m^2|1m^2 1m^2]")]
        [Trait("Category", "HPMatrixUnits")]
        public void ScalarProductInLargerExpression(string expression, string expected)
        {
            var calc = new TestCalc(new());
            calc.Run(["A = hp([1m; 2m|3m; 4m])", expression]);
            Assert.Equal(expected, calc.ToString());
        }

        [Fact]
        [Trait("Category", "HPMatrixUnits")]
        public void RemainderOfScalarKeepsUnits()
        {
            var calc = new TestCalc(new());
            Assert.Equal(3d, calc.Run(["C = 7m⦼hp([2; 3|4; 5])", "C.(2; 1)/1m"]));
            calc.Run("C");
            Assert.Equal("[1m 1m|3m 2m]", calc.ToString());
        }

        [Theory]
        [InlineData("hp([1; 0|2; 0]) ≥ hp([1; 0|3; 0])", "[1 1|0 1]")]
        [InlineData("matrix_hp(2; 2) ≥ matrix_hp(2; 2)", "[1 1|1 1]")]
        [InlineData("vector_hp(3) ≥ vector_hp(3)", "[1 1 1]")]
        [Trait("Category", "HPMatrixUnits")]
        public void GreaterOrEqualWithTrailingZeros(string expression, string expected)
        {
            var calc = new TestCalc(new());
            calc.Run(expression);
            Assert.Equal(expected, calc.ToString());
        }

        [Theory]
        [InlineData("hp([1m; 2m]) + 1kg")]
        [InlineData("hp([1m; 2m|3m; 4m]) + 1kg")]
        [InlineData("hp(copy([1m; 0m|3m; 4m]; ltriang(2); 1; 1)) + 1kg")]
        [Trait("Category", "HPMatrixUnits")]
        public void AdditionErrorShowsPlus(string expression)
        {
            var ex = Assert.Throws<MathParserException>(() => new TestCalc(new()).Run(expression));
            Assert.Equal("CPD-5422", ex.Code);
            Assert.Contains("m + kg", ex.Message);
        }

        [Theory]
        [InlineData("getunits([2dm; 3m])", "1dm")]
        [InlineData("getunits([5m])", "1m")]
        [InlineData("getunits([2dm; 3m|4m; 5m])", "1dm")]
        [InlineData("getunits(transp([1m; 2m]))", "1m")]
        [InlineData("[1m; 2kg]*[2m; 3s]", "[2m^2 6kg·s]")]
        [InlineData("[1m; 2kg|3s; 4]", "[1m 2kg|3s 4]")]
        [Trait("Category", "HPMatrixUnits")]
        public void UnitsOfElements(string expression, string expected)
        {
            var calc = new TestCalc(new());
            calc.Run(expression);
            Assert.Equal(expected, calc.ToString());
        }
    }
}
