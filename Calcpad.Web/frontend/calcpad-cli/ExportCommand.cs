using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Calcpad.Cli
{
    /// <summary>The <c>cli input [output] [-s] [-b]</c> command line.</summary>
    internal sealed partial record ExportCommand(string Input, string Output, bool IsSilent, bool IsBodyOnly)
    {
        private static readonly string[] Formats = ["html", "htm", "docx", "pdf"];

        internal string Format => Path.GetExtension(Output).TrimStart('.').ToLowerInvariant();

        /// <exception cref="ArgumentException">The input or output is not usable.</exception>
        internal static ExportCommand Parse(string[] args)
        {
            var paths = args.Where(a => a is not ("-s" or "-b")).ToArray();

            var (inputPath, output) = SplitPaths(paths);
            var input = Path.GetFullPath(inputPath);
            if (!File.Exists(input))
                throw new ArgumentException($"{Messages.InputFileDoesNotExist} {input}");

            var command = new ExportCommand(input, ResolveOutput(input, output), args.Contains("-s"), args.Contains("-b"));
            return Formats.Contains(command.Format)
                ? command
                : throw new ArgumentException(Messages.InvalidOutputExtensionMustBeHtmlDocxOrPdf);
        }

        // An unquoted path with spaces arrives as several arguments.
        private static (string Input, string Output) SplitPaths(string[] paths)
        {
            var text = string.Join(' ', paths);
            var match = InputPath().Match(paths.Length > 0 ? paths[0] : text);
            if (match.Success && match.Length == paths[0].Length)
                return (paths[0], string.Join(' ', paths[1..]).Trim());

            match = InputPath().Match(text);
            return match.Success
                ? (match.Value, text[match.Length..].Trim())
                : throw new ArgumentException($"{Messages.InvalidInputFileExtensionMustBeCpdOrTxt} {text}");
        }

        private static string ResolveOutput(string input, string output)
        {
            if (output.Length == 0)
                return Path.ChangeExtension(input, ".html");

            if (Formats.Contains(output.ToLowerInvariant()))
                return Path.ChangeExtension(input, "." + output.ToLowerInvariant());

            return Path.GetFullPath(Directory.Exists(output)
                ? Path.Combine(output, Path.GetFileNameWithoutExtension(input) + ".html")
                : output);
        }

        [GeneratedRegex(@"^.+?\.(cpdz|cpd|txt)(?=\s|$)", RegexOptions.IgnoreCase)]
        private static partial Regex InputPath();
    }
}
