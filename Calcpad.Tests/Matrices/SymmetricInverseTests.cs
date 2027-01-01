namespace Calcpad.Tests
{
    public class SymmetricInverseTests
    {
        // The inverse of the chain is min(i; j)·(n + 1 - max(i; j))/(n + 1).
        [Theory]
        [InlineData("symmetric", 100)]
        [InlineData("symmetric", 101)]
        [InlineData("symmetric", 150)]
        [InlineData("symmetric_hp", 150)]
        [Trait("Category", "Matrices")]
        public void Inverse(string type, int n)
        {
            var calc = new TestCalc(new());
            calc.Run(
            [
                $"n = {n}",
                $"A = {type}(n)",
                "$Repeat{A.(i; i) = 2 @ i = 1 : n}",
                "$Repeat{A.(i; i + 1) = -1 @ i = 1 : n - 1}",
                "B = inverse(A)"
            ]);
            foreach (var (i, j) in new[] { (1, 1), (2, 2), (1, 5), (5, 1), (n / 2, n - 3), (n, n) })
                Assert.Equal(Math.Min(i, j) * (n + 1d - Math.Max(i, j)) / (n + 1), calc.Run($"B.({i}; {j})"), 9);

            Assert.Equal(4 * Math.Floor((n + 1) / 2d) * Math.Ceiling((n + 1) / 2d) / 2, calc.Run("cond_1(A)"), 6);
        }
    }
}
