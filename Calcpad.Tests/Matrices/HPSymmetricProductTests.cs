namespace Calcpad.Tests
{
    public class HPSymmetricProductTests
    {
        private static readonly string[] Matrix =
            ["A = symmetric_hp(3)", "A.(1; 1) = 2", "A.(1; 2) = 1", "A.(1; 3) = 5", "A.(2; 2) = 2"];

        private static string Run(params string[] lines)
        {
            var calc = new TestCalc(new());
            calc.Run(lines);
            return calc.ToString().Replace('\u2002', ' ');
        }

        // Trailing zeros of vectors and empty rows of matrices are not stored.
        [Fact]
        [Trait("Category", "Matrices")]
        public void TrailingZerosAndEmptyRows()
        {
            string[] v = ["v = vector_hp(3)", "v.1 = 1"];
            Assert.Equal("[2 1 5]", Run([.. Matrix, .. v, "A*v"]));
            Assert.Equal("[2 1 5]", Run([.. Matrix, "A.(3; 3) = 2", .. v, "A*v"]));
            Assert.Equal("[8 3 5]", Run([.. Matrix, "A*hp([1; 1; 1])"]));
            Assert.Equal("[0 0 0]", Run([.. Matrix, "A*vector_hp(3)"]));
        }

        [Fact]
        [Trait("Category", "Matrices")]
        public void EmptyRowIsSingular() =>
            Assert.Throws<MathParserException>(() => Run([.. Matrix, "smsolve(A; hp([1; 1|1; 1|1; 1]))"]));
    }
}
