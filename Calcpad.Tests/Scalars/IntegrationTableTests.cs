using System.Globalization;

namespace Calcpad.Tests
{
    public class IntegrationTableTests
    {
        public static TheoryData<int, string, string, double> Cases()
        {
            var data = new TheoryData<int, string, string, double>();
            var path = Path.Combine(AppContext.BaseDirectory, "Scalars", "Data", "integrals.txt");
            foreach (var line in File.ReadLines(path).Where(line => !line.StartsWith('#')))
            {
                var parts = line.Split(" | ");
                data.Add(int.Parse(parts[0]), parts[1], parts[2], parts.Length > 3 ? double.Parse(parts[3], CultureInfo.InvariantCulture) : 1e-12);
            }
            return data;
        }

        [Fact]
        [Trait("Category", "IntegrationTable")]
        public void AllCasesAreRead() => Assert.Equal(688, Cases().Count);

        [Theory]
        [MemberData(nameof(Cases))]
        [Trait("Category", "IntegrationTable")]
        public void Integral(int number, string expression, string expected, double tolerance)
        {
            var calc = new TestCalc(new() { Degrees = 1, ReturnAngleUnits = false });
            calc.Run([
                "Γ(x) = $Integral{ln(1/t)^(x - 1) @ t = 0 : 1}",
                "erf(x) = 2/sqrt(π)*$Integral{exp(-t^2) @ t = 0 : x}",
                "C = 0.915965594177219",
                "γ = 0.577215664901532"
            ]);
            var y = calc.Run(expected);
            var error = Math.Abs(calc.Run(expression) - y);
            if (y != 0d)
                error /= Math.Abs(y);
            Assert.True(error <= tolerance, $"Integral {number}: error {error} is over {tolerance}.");
        }
    }
}
