namespace Calcpad.Tests
{
    public class MapPlotConcurrencyTests
    {
        private static string Source(int palette) =>
            $"PlotSmooth = 0\nPlotPalette = {palette}\nPlotWidth = 600\nPlotHeight = 600\nPlotStep = 1\n" +
            "$Map{sin(x)*cos(y) @ x = -5 : 5 & y = -5 : 5}";

        private static string Render(string source)
        {
            var parser = new ExpressionParser { Settings = new Settings() };
            parser.Parse(source, true, false);
            return parser.HtmlResult;
        }

        [Fact]
        public async Task ConcurrentMaps_DoNotShareColorTable()
        {
            int[] palettes = [1, 5];
            var expected = palettes.ToDictionary(p => p, p => Render(Source(p)));
            Assert.NotEqual(expected[1], expected[5]);

            var tasks = Enumerable.Range(0, 32)
                .Select(i => palettes[i % 2])
                .Select(p => Task.Run(() => (p, html: Render(Source(p)))));

            foreach (var (p, html) in await Task.WhenAll(tasks))
                Assert.Equal(expected[p], html);
        }
    }
}
