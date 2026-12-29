using System.IO;
using System.Threading.Tasks;
using Calcpad.Core;
using Calcpad.Server.Services;

namespace Calcpad.Cli
{
    /// <summary>Renders a worksheet to a file with the Calcpad.Server services, in this process.</summary>
    internal static class Exporter
    {
        internal static async Task ExportAsync(ExportCommand command, Settings settings)
        {
            var isCompiled = Path.GetExtension(command.Input).Equals(".cpdz", System.StringComparison.OrdinalIgnoreCase);
            var source = isCompiled
                ? CpdzCodec.Decode(await File.ReadAllBytesAsync(command.Input)).Text
                : await File.ReadAllTextAsync(command.Input);
            var content = WorksheetReader.Read(source);
            var directory = Path.GetDirectoryName(command.Input)!;
            Directory.SetCurrentDirectory(directory);

            var service = new CalcpadService();
            if (command.Format == "docx")
            {
                await File.WriteAllBytesAsync(command.Output, service.ConvertToDocx(
                    content, settings, sourceFilePath: command.Input, forPrint: true, write: true, throwOnFailure: true));
                return;
            }

            // A fragment is embedded in another page, so it keeps the #pre content.
            var isFragment = command.IsBodyOnly && command.Format != "pdf";
            var html = service.Convert(
                content, settings, sourceFilePath: command.Input, forPrint: !isFragment, debug: false,
                write: true, fragment: isFragment, throwOnFailure: true).Html;

            if (isFragment)
            {
                await File.WriteAllTextAsync(command.Output, $"<div class=\"calcpad-output\">{html}</div>");
                return;
            }

            html = DocumentExport.EmbedImages(html, directory);
            if (command.Format != "pdf")
            {
                await File.WriteAllTextAsync(command.Output, html);
                return;
            }

            await using var pdf = new PdfGeneratorService(CalcpadApiService.LoadConfiguration());
            var options = DocumentExport.GetPdfSettings(source, Path.GetFileNameWithoutExtension(command.Input));
            await File.WriteAllBytesAsync(command.Output, await pdf.GeneratePdfAsync(html, options));
        }
    }
}
