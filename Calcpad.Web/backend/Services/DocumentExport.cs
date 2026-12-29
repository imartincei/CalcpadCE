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
