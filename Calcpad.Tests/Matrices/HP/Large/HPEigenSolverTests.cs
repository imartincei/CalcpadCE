namespace Calcpad.Tests
{
    public class HPEigenSolverTests
    {
        // The exact eigenvalues are 51, 53, ..., 549. A small count with n > 200 selects the Lanczos solver.
        private static TestCalc Setup(int count)
        {
            var calc = new TestCalc(new());
            calc.Run([
                "n = 250",
                "A = symmetric_hp(n)",
                "$Repeat{A.(i; i) = 300 @ i = 1 : n}",
                "$Repeat{A.(i; i + 1) = sqrt(i*(n - i)) @ i = 1 : n - 1}",
                "k = range_hp(1; 5; 1)",
                count > 0 ? "λ = 49 + 2*k" : "λ = 551 - 2*k"
            ]);
            return calc;
        }

        [Theory]
        [InlineData(5)]
        [InlineData(-5)]
        [Trait("Category", "HPEigenSolver")]
        public void EigenValues(int count) =>
            Assert.InRange(Setup(count).Run($"max(abs(eigenvals(A; {count})/λ - 1))"), 0d, 1e-10);

        [Theory]
        [InlineData(5)]
        [InlineData(-5)]
        [Trait("Category", "HPEigenSolver")]
        public void EigenVectors(int count)
        {
            var calc = Setup(count);
            calc.Run($"V = transp(eigenvecs(A; {count}))");
            AssertEigenVectors(calc);
        }

        [Theory]
        [InlineData(5)]
        [InlineData(-5)]
        [Trait("Category", "HPEigenSolver")]
        public void Eigen(int count)
        {
            var calc = Setup(count);
            calc.Run($"E = eigen(A; {count})");
            Assert.InRange(calc.Run("max(abs(col(E; 1)/λ - 1))"), 0d, 1e-10);
            calc.Run("V = transp(submatrix(E; 1; 5; 2; n + 1))");
            AssertEigenVectors(calc);
        }

        private static void AssertEigenVectors(TestCalc calc)
        {
            Assert.InRange(calc.Run("mnorm_e(A*V - V*vec2diag(λ))"), 0d, 1e-5);
            Assert.InRange(calc.Run("mnorm_e(transp(V)*V - identity(5))"), 0d, 1e-10);
        }
    }
}
