namespace Calcpad.Tests
{
    public class EigenAccuracyTests
    {
        // Eigenvalues are 4·sin²(k·π/(2·(n + 1))).
        private static string[] Chain(int n) =>
        [
            $"n = {n}",
            "K = symmetric_hp(n)",
            "$Repeat{K.(i; i) = 2 @ i = 1 : n}",
            "$Repeat{K.(i; i + 1) = -1 @ i = 1 : n - 1}"
        ];

        private static double ChainValue(int k, int n) => 4 * Math.Pow(Math.Sin(k * Math.PI / (2 * (n + 1))), 2);

        private static void AssertClose(double expected, double actual) =>
            Assert.InRange(actual / expected, 1 - 1e-8, 1 + 1e-8);

        [Theory]
        [InlineData(200)]
        [InlineData(250)]
        [InlineData(1000)]
        [Trait("Category", "Eigen")]
        public void CloselySpacedEigenvalues(int n)
        {
            var calc = new TestCalc(new());
            calc.Run([.. Chain(n), "a = eigenvals(K; 5)", "b = eigenvals(K; -5)"]);
            for (int k = 1; k <= 5; ++k)
            {
                AssertClose(ChainValue(k, n), calc.Run($"a.{k}"));
                AssertClose(ChainValue(n + 1 - k, n), calc.Run($"b.{k}"));
            }
        }

        [Fact]
        [Trait("Category", "Eigen")]
        public void EigenvectorsSatisfyDefinition()
        {
            var calc = new TestCalc(new());
            calc.Run([.. Chain(250), "E = eigen(K; 3)", "V = eigenvecs(K; 3)"]);
            for (int k = 1; k <= 3; ++k)
            {
                Assert.InRange(calc.Run($"norm(K*row(V; {k}) - E.({k}; 1)*row(V; {k}))"), 0, 1e-8);
                Assert.Equal(1, calc.Run($"norm(row(V; {k}))"), 10);
            }
        }

        // A square grid has pairs of equal eigenvalues.
        [Fact]
        [Trait("Category", "Eigen")]
        public void RepeatedEigenvalues()
        {
            const int p = 15;
            var calc = new TestCalc(new());
            calc.Run(
            [
                $"p = {p}",
                "n = p^2",
                "A = symmetric_hp(n)",
                "$Repeat{A.(i; i) = 4 @ i = 1 : n}",
                "$Repeat{A.(i; i + 1) = if(mod(i; p) ≡ 0; 0; -1) @ i = 1 : n - 1}",
                "$Repeat{A.(i; i + p) = -1 @ i = 1 : n - p}",
                "a = eigenvals(A; 6)"
            ]);
            (int, int)[] modes = [(1, 1), (1, 2), (2, 1), (2, 2), (1, 3), (3, 1)];
            for (int k = 0; k < modes.Length; ++k)
                AssertClose(ChainValue(modes[k].Item1, p) + ChainValue(modes[k].Item2, p), calc.Run($"a.{k + 1}"));
        }

        [Fact]
        [Trait("Category", "Eigen")]
        public void AllEigenvaluesEqual()
        {
            var calc = new TestCalc(new());
            calc.Run(["A = symmetric_hp(250)", "$Repeat{A.(i; i) = 2 @ i = 1 : 250}", "a = eigenvals(A; 4)"]);
            Assert.Equal(4, calc.Run("len(a)"));
            Assert.Equal(8, calc.Run("sum(a)"), 10);
        }

        [Fact]
        [Trait("Category", "Eigen")]
        public void EmptyLastRow()
        {
            var calc = new TestCalc(new());
            calc.Run(["A = symmetric_hp(250)", "$Repeat{A.(i; i) = i @ i = 1 : 249}", "a = eigenvals(A; 3)"]);
            Assert.Equal(0, calc.Run("a.1"), 10);
            Assert.Equal(1, calc.Run("a.2"), 8);
            Assert.Equal(2, calc.Run("a.3"), 8);
        }

        // Very stiff supports remove the end nodes, and leave a chain with n - 2 nodes.
        [Theory]
        [InlineData(50, 1e12)]
        [InlineData(200, 1e12)]
        [InlineData(300, 1e10)]
        [InlineData(300, 1e12)]
        [InlineData(300, 1e15)]
        [Trait("Category", "Eigen")]
        public void StiffSupports(int n, double stiffness)
        {
            var calc = new TestCalc(new());
            calc.Run([.. Chain(n), $"K.(1; 1) = {stiffness:F0}", $"K.({n}; {n}) = {stiffness:F0}",
                "a = eigenvals(K; 5)", "b = eigenvals(K; -7)"]);
            for (int k = 1; k <= 5; ++k)
            {
                AssertClose(ChainValue(k, n - 2), calc.Run($"a.{k}"));
                AssertClose(ChainValue(n - 1 - k, n - 2), calc.Run($"b.{k + 2}"));
            }
            AssertClose(stiffness, calc.Run("b.1"));
        }

        [Fact]
        [Trait("Category", "Eigen")]
        public void LargeConstantOnDiagonal()
        {
            const int n = 250;
            var calc = new TestCalc(new());
            calc.Run([.. Chain(n), "$Repeat{K.(i; i) = 10^6 + 2 @ i = 1 : n}", "a = eigenvals(K; 3)"]);
            for (int k = 1; k <= 3; ++k)
                Assert.Equal(ChainValue(k, n), calc.Run($"a.{k} - 10^6"), 8);
        }

        [Theory]
        [InlineData(20)]
        [InlineData(250)]
        [Trait("Category", "Eigen")]
        public void ZeroMatrix(int n)
        {
            var calc = new TestCalc(new());
            calc.Run([$"a = eigenvals(symmetric_hp({n}); 4)"]);
            Assert.Equal(4, calc.Run("len(a)"));
            Assert.Equal(0, calc.Run("max(abs(a))"));
        }

        // Without supports, the lowest eigenvalue is zero.
        [Fact]
        [Trait("Category", "Eigen")]
        public void UnsupportedChain()
        {
            const int n = 300;
            var calc = new TestCalc(new());
            calc.Run([.. Chain(n), "K.(1; 1) = 1", "K.(n; n) = 1", "a = eigenvals(K; 3)"]);
            Assert.Equal(0, calc.Run("a.1"), 12);
            AssertClose(4 * Math.Pow(Math.Sin(Math.PI / (2 * n)), 2), calc.Run("a.2"));
            AssertClose(4 * Math.Pow(Math.Sin(Math.PI / n), 2), calc.Run("a.3"));
        }

        [Theory]
        [InlineData("symmetric(3)")]
        [InlineData("symmetric_hp(3)")]
        [InlineData("diagonal(3; 0)")]
        [InlineData("diagonal_hp(3; 0)")]
        [Trait("Category", "Eigen")]
        public void ValuesMatchVectors(string matrix)
        {
            var calc = new TestCalc(new());
            calc.Run([$"M = {matrix}", "M.(1; 1) = 3", "M.(2; 2) = 1", "M.(3; 3) = 2"]);
            foreach (var (count, values) in new[] { (2, new[] { 1, 2 }), (-2, [3, 2]) })
            {
                calc.Run([$"E = eigen(M; {count})", $"V = eigenvecs(M; {count})"]);
                for (int i = 1; i <= 2; ++i)
                {
                    Assert.Equal(values[i - 1], calc.Run($"E.({i}; 1)"), 12);
                    Assert.Equal(0, calc.Run($"norm(M*row(V; {i}) - E.({i}; 1)*row(V; {i}))"), 12);
                    Assert.Equal(0, calc.Run($"norm(slice(row(E; {i}); 2; 4) - row(V; {i}))"), 12);
                }
            }
        }
    }
}
