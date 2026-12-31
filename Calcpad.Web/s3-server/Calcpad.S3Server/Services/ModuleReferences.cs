using Calcpad.Core;

namespace Calcpad.S3Server.Services
{
    /// <summary>The files a worksheet reads, as the engine finds them.</summary>
    internal static class ModuleReferences
    {
        /// <summary>Skips embedded data and what the worksheet writes.</summary>
        public static IEnumerable<(int Line, string Path, bool IsWorksheet)> Scan(string text)
        {
            var number = 0;
            foreach (var raw in text.Split('\n'))
            {
                ++number;
                var line = raw.Trim();
                if (line.StartsWith('#'))
                {
                    if (MacroParser.TryGetIncludePath(line, out var start, out var length))
                        yield return (number, line.Substring(start, length), true);
                    else if (line.StartsWith("#read", StringComparison.OrdinalIgnoreCase)
                        && ExpressionParser.TryGetDataPath(line, out start, out length))
                        yield return (number, line.Substring(start, length), false);
                    continue;
                }
                foreach (var src in ImageReferences.Source.Matches(line).Select(m => m.Groups[2].Value))
                    if (!src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                        yield return (number, src, false);
            }
        }

        public static bool IsRelative(string path) =>
            !path.StartsWith('/') && !path.StartsWith('\\') && !path.StartsWith('{') && !path.Contains(':');

        /// <summary>The key a relative or <c>{s3:bucket}</c> path names; null for any other path, or one that leaves the bucket.</summary>
        public static string? Resolve(string bucket, string key, string path)
        {
            path = path.Replace('\\', '/');
            var root = $"{{s3:{bucket}}}/";
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                (key, path) = (string.Empty, path[root.Length..].TrimStart('/'));
            if (path.StartsWith('/') || path.StartsWith('{') || path.Contains(':'))
                return null;
            var parts = key.Split('/')[..^1].ToList();
            foreach (var part in path.Split('/'))
            {
                if (part == ".." && parts.Count == 0)
                    return null;
                if (part == "..")
                    parts.RemoveAt(parts.Count - 1);
                else if (part is not ("." or ""))
                    parts.Add(part);
            }
            return string.Join('/', parts).Normalize();
        }
    }
}
