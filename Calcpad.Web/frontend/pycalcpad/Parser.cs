using System.IO;
using Calcpad.Core;
using Calcpad.Server.Services;

namespace PyCalcpad
{
    public class Parser
    {
        public Settings Settings = new();

        public string Parse(string code)
        {
            var parser = new ExpressionParser
            {
                Settings = ConvertSettings(Settings)
            };
            parser.Parse(code, true, false);
            return parser.HtmlResult;
        }

        /// <summary>Renders a worksheet to a file. Returns false if the output format is not supported.</summary>
        public bool Convert(string inputFileName, string outputFileName)
        {
            var input = Path.GetFullPath(inputFileName);
            var output = ResolveOutput(input, outputFileName);
            if (!DocumentExport.IsSupported(output))
                return false;

            CalcpadApiService.ConfigureInProcess();
            DocumentExport.ExportFileAsync(input, output, ConvertSettings(Settings)).GetAwaiter().GetResult();
            return true;
        }

        private static string ResolveOutput(string input, string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return Path.ChangeExtension(input, ".html");

            return !Path.HasExtension(output) && DocumentExport.IsSupported("." + output)
                ? Path.ChangeExtension(input, "." + output.ToLowerInvariant())
                : Path.GetFullPath(output);
        }

        private static Calcpad.Core.Settings ConvertSettings(Settings settings) =>
            new()
            {
                Math = Calculator.ConvertMathSettings(settings.Math),
                Plot = ConvertPlotSettings(settings.Plot),
            };

        private static Calcpad.Core.PlotSettings ConvertPlotSettings(PlotSettings settings) =>
            new()
            {
                IsAdaptive = settings.IsAdaptive,
                ScreenScaleFactor = settings.ScreenScaleFactor,
                ImagePath = settings.ImagePath,
                ImageUri = settings.ImageUri,
                VectorGraphics = settings.VectorGraphics,
                ColorScale = (Calcpad.Core.PlotSettings.ColorScales)settings.ColorScale,
                SmoothScale = settings.SmoothScale,
                Shadows = settings.Shadows,
                LightDirection = (Calcpad.Core.PlotSettings.LightDirections)settings.LightDirection
            };
    }
}
