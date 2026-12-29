using System.Text.Json;
using Calcpad.Core;
using Calcpad.Highlighter.HtmlComment;
using Calcpad.Highlighter.Tokenizer;
using Microsoft.AspNetCore.StaticFiles;

namespace Calcpad.Server.Services
{
    /// <summary>Export steps the editors do client-side, for callers without a frontend.</summary>
    public static class DocumentExport
    {
        private static readonly FileExtensionContentTypeProvider _contentTypes = new();
        private static readonly string[] _extensions = [".html", ".htm", ".docx", ".pdf"];

        /// <summary>Whether <see cref="ExportFileAsync"/> can write to the path, by its extension.</summary>
        public static bool IsSupported(string path) =>
            _extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        /// <summary>Renders a worksheet to a file, in this process. Both paths must be absolute.</summary>
        /// <param name="bodyOnly">Write only the report body, for HTML output.</param>
        public static async Task ExportFileAsync(string input, string output, Settings settings, bool bodyOnly = false)
        {
            var source = Path.GetExtension(input).Equals(".cpdz", StringComparison.OrdinalIgnoreCase)
                ? CpdzCodec.Decode(await File.ReadAllBytesAsync(input)).Text
                : await File.ReadAllTextAsync(input);
            var directory = Path.GetDirectoryName(input)!;
            var previousDirectory = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(directory);
            try
            {
                await RenderFileAsync(source, input, output, directory, settings, bodyOnly);
            }
            finally
            {
                Directory.SetCurrentDirectory(previousDirectory);
            }
        }

        private static async Task RenderFileAsync(
            string source, string input, string output, string directory, Settings settings, bool bodyOnly)
        {
            var content = WorksheetReader.Read(source);
            var format = Path.GetExtension(output).ToLowerInvariant();
            var service = new CalcpadService();
            if (format == ".docx")
            {
                await File.WriteAllBytesAsync(output, service.ConvertToDocx(
                    content, settings, sourceFilePath: input, forPrint: true, write: true, throwOnFailure: true));
                return;
            }

            // A fragment is embedded in another page, so it keeps the #pre content.
            var isFragment = bodyOnly && format != ".pdf";
            var html = service.Convert(
                content, settings, sourceFilePath: input, forPrint: !isFragment, debug: false,
                write: true, fragment: isFragment, throwOnFailure: true).Html;

            if (isFragment)
            {
                await File.WriteAllTextAsync(output, $"<div class=\"calcpad-output\">{html}</div>");
                return;
            }

            html = EmbedImages(html, directory);
            if (format != ".pdf")
            {
                await File.WriteAllTextAsync(output, html);
                return;
            }

            await using var pdf = new PdfGeneratorService(CalcpadApiService.LoadConfiguration());
            var options = GetPdfSettings(source, Path.GetFileNameWithoutExtension(input));
            await File.WriteAllBytesAsync(output, await pdf.GeneratePdfAsync(html, options));
        }

        /// <summary>
        /// PDF options the document sets in its <c>pdf</c> metadata comments, merged key by key.
        /// The header title is the file info's, or <paramref name="fallbackTitle"/>.
        /// </summary>
        public static PdfSettingsDto GetPdfSettings(string content, string fallbackTitle)
        {
            var merged = new Dictionary<string, JsonElement>();
            string? title = null;
            foreach (var block in new HtmlCommentParser().Parse(new CalcpadTokenizer().Tokenize(content)))
            {
                if (block.Data is not { ValueKind: JsonValueKind.Object } data)
                    continue;

                if (data.TryGetProperty("pdf", out var pdf) && pdf.ValueKind == JsonValueKind.Object)
                    foreach (var property in pdf.EnumerateObject())
                        merged[property.Name] = property.Value;

                if (data.TryGetProperty("fileInfo", out var info) && info.ValueKind == JsonValueKind.Object
                    && info.TryGetProperty("title", out var value) && value.ValueKind == JsonValueKind.String)
                    title = value.GetString();
            }
            var settings = PdfSettingsDto.Parse(JsonSerializer.Serialize(merged));
            settings.DocumentTitle = string.IsNullOrEmpty(title) ? fallbackTitle : title;
            return settings;
        }

        /// <summary>
        /// Embeds local images as data URIs, since the page's CSP blocks file sources.
        /// Unreadable ones keep their source.
        /// </summary>
        public static string EmbedImages(string html, string baseDirectory) =>
            ImageReferences.Source.Replace(html, match =>
            {
                var source = match.Groups[2].Value;
                if (ImageReferences.IsExternal(source) && !Path.IsPathRooted(source)
                    && !source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                    return match.Value;

                try
                {
                    var path = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                        ? new Uri(source).LocalPath
                        : Path.GetFullPath(source, baseDirectory);
                    if (!File.Exists(path))
                        path = Uri.UnescapeDataString(path);
                    if (!_contentTypes.TryGetContentType(path, out var type) || !type.StartsWith("image/"))
                        return match.Value;

                    var data = Convert.ToBase64String(File.ReadAllBytes(path));
                    return $"{match.Groups[1].Value}data:{type};base64,{data}{match.Groups[3].Value}";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UriFormatException or ArgumentException)
                {
                    FileLogger.LogWarning($"Could not embed image: {source}", ex.Message);
                    return match.Value;
                }
            });
    }
}
