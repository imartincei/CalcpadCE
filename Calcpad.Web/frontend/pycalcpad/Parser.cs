using System;
using System.IO;
using System.Linq;
using Calcpad.Core;
using Calcpad.Server.Services;

namespace PyCalcpad
{
    public class Parser
    {
        private static readonly string[] _formats = [".html", ".htm", ".docx", ".pdf"];

        public Settings Settings = new();

        public string Parse(string code)
        {
            var parser = new ExpressionParser
            {
                Settings = Settings.Clone()
            };
            parser.Parse(code, true, false);
            return parser.HtmlResult;
        }

        /// <summary>Renders a worksheet to a file. Returns false if the variant does not support the output format.</summary>
        public bool Convert(string inputFileName, string outputFileName, ExportVariant variant = ExportVariant.Report)
        {
            var input = Path.GetFullPath(inputFileName);
            var output = ResolveOutput(input, outputFileName);
            if (!IsSupported(output) || !IsAvailable(variant, output))
                return false;

            SetBaseDirectory();
            CalcpadApiService.ConfigureInProcess();
            DocumentExport.ExportFileAsync(input, output, Settings.Clone(), variant).GetAwaiter().GetResult();
            return true;
        }

        private static bool IsSupported(string path) =>
            _formats.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        // Word has no input form or code listing.
        private static bool IsAvailable(ExportVariant variant, string path) =>
            variant is ExportVariant.Report or ExportVariant.Preview ||
            !Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase);

        // Python.NET leaves this empty.
        private static void SetBaseDirectory()
        {
            if (string.IsNullOrEmpty(AppContext.BaseDirectory))
                AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",
                    Path.GetDirectoryName(typeof(Parser).Assembly.Location) + Path.DirectorySeparatorChar);
        }

        private static string ResolveOutput(string input, string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return Path.ChangeExtension(input, ".html");

            return !Path.HasExtension(output) && IsSupported("." + output)
                ? Path.ChangeExtension(input, "." + output.ToLowerInvariant())
                : Path.GetFullPath(output);
        }
    }
}
