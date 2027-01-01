namespace Calcpad.Tests
{
    public class MixedUnitSearchTests
    {
        private static string Run(params string[] lines)
        {
            var calc = new TestCalc(new());
            calc.Run(lines);
            return calc.ToString().Replace('\u2002', ' ');
        }

        [Theory]
        [InlineData("[1m; 2m; 3m]")]
        [InlineData("hp([1; 2; 3]*m)")]
        [Trait("Category", "Units")]
        public void SearchConvertsUnits(string vector)
        {
            var v = $"v = {vector}";
            Assert.Equal("1", Run(v, "count(v; 200cm; 1)"));
            Assert.Equal("2", Run(v, "search(v; 200cm; 1)"));
            Assert.Equal("[2]", Run(v, "find_eq(v; 200cm; 1)"));
            Assert.Equal("[1 3]", Run(v, "find_ne(v; 200cm; 1)"));
            Assert.Equal("[3]", Run(v, "find_gt(v; 200cm; 1)"));
            Assert.Equal("[0 1 1]", Run(v, "200cm ≤ v"));
            Assert.Equal("[1 1 0]", Run(v, "200cm ≥ v"));
        }

        [Fact]
        [Trait("Category", "Units")]
        public void SearchIgnoresInconsistentUnits()
        {
            Assert.Equal("0", Run("v = [1m; 2m]", "count(v; 2; 1)"));
            Assert.Equal("0", Run("v = [1m; 2m]", "count(v; 2s; 1)"));
        }

        [Theory]
        [InlineData("symmetric", 8)]
        [InlineData("utriang", 8)]
        [InlineData("ltriang", 8)]
        [InlineData("symmetric_hp", 8)]
        [InlineData("utriang_hp", 8)]
        [InlineData("ltriang_hp", 8)]
        [Trait("Category", "Matrices")]
        public void CountZeros(string type, double expected) =>
            Assert.Equal(expected, new TestCalc(new()).Run([$"M = {type}(3)", "M.(1; 1) = 1", "mcount(M; 0)"]));

        [Theory]
        [InlineData("utriang", 3)]
        [InlineData("ltriang", 3)]
        [InlineData("diagonal", 3)]
        [InlineData("utriang", 150)]
        [Trait("Category", "Matrices")]
        public void CountZerosWithUnits(string type, int n)
        {
            var size = type == "diagonal" ? $"{n}; 0" : $"{n}";
            Assert.Equal(n * n - 1, new TestCalc(new()).Run([$"A = {type}({size})", "A.(1; 1) = 1", "M = hp(A)*1m", "mcount(M; 0cm)"]));
        }

        [Theory]
        [InlineData("[1m; 2m|2m; 2m]")]
        [InlineData("hp([1; 2|2; 2]*m)")]
        [Trait("Category", "Units")]
        public void MatrixSearchConvertsUnits(string matrix)
        {
            var M = $"M = {matrix}";
            Assert.Equal("3", Run(M, "mcount(M; 200cm)"));
            Assert.Equal("[1 2]", Run(M, "msearch(M; 200cm; 1; 1)"));
            Assert.Equal("3", Run(M, "n_cols(mfind_eq(M; 200cm))"));
            Assert.Equal("3", Run(M, "sum(200cm ≤ M)"));
        }

        [Theory]
        [InlineData("vector(5)")]
        [InlineData("vector_hp(5)")]
        [Trait("Category", "Vectors")]
        public void CountZerosFromStart(string vector) =>
            Assert.Equal(3, new TestCalc(new()).Run([$"v = {vector}", "v.1 = 1", "count(v; 0; 3)"]));
    }
}
