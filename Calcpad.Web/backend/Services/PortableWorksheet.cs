using System.Text;
using Calcpad.Core;

namespace Calcpad.Server.Services
{
    /// <summary>
    /// Rewrites a worksheet into the self-contained form a compiled <c>.cpdz</c> needs, since it
    /// is handed out to be filled in and nothing it depends on can be left behind: macros and
    /// <c>#include</c>d files are expanded in place, every <c>#read</c> carries the data it
    /// imports, and a <c>&lt;project&gt;</c>/<c>&lt;library&gt;</c> reference is resolved to the
    /// author's local path, which a recipient of locked source could never supply.
    ///
    /// Images are the exception to "expanded in place" — they stay as <c>src</c> paths for the
    /// host to embed, which is why an included file's relative paths are made absolute on the
    /// way through. All three token forms resolve the same way as a <c>#write</c>/<c>#append</c>
    /// target and are then collapsed to a bare filename (see <see cref="OutputTargets"/>).
    /// </summary>
    internal static class PortableWorksheet
    {
        internal sealed record Result(string Content, IReadOnlyList<string> Errors);

        /// <summary>
        /// Bundles <paramref name="content"/>, whose <c>#include</c> and <c>#read</c> paths
        /// resolve against the folder of <paramref name="sourceFilePath"/> — an unsaved
        /// worksheet therefore only resolves absolute ones. Anything standing in the way is
        /// reported rather than skipped: a worksheet that still reads a file beside it is not
        /// portable, so it is better not to write one at all.
        /// </summary>
        public static Result Build(string content, string? sourceFilePath, MacroCallMode macroCalls = MacroCallMode.Auto)
        {
            var errors = new List<string>();
            var macroParser = new MacroParser
            {
                Include = ReadIncludeWithAbsoluteImages,
                SourceFilePath = sourceFilePath,
                DefaultMacroCalls = macroCalls,
            };
            macroParser.Parse(content, out var expanded, null, 0, false);
            foreach (var error in macroParser.Errors)
                errors.Add($"Line {error.SourceLine}: {error.Message}");

            if (errors.Count > 0)
                return new Result(content, errors);

            var rootDirectory = string.IsNullOrEmpty(sourceFilePath)
                ? string.Empty : Path.GetDirectoryName(sourceFilePath) ?? string.Empty;
            // The macro parser's own roots, not a fresh set declared from the flattened text: it
            // resolved a relative #ProjectPath/#LibraryPath against the folder of the file that
            // wrote it, which the flattened text no longer identifies. ExpressionParser inherits
            // them the same way, so a bundle resolves an image token exactly as a render does.
            var pathRoots = macroParser.PathRoots;
            var outputs = new OutputTargets(rootDirectory, errors, pathRoots);
            outputs.Prepare(EnumerateOutputReferences(expanded), pathRoots);
            var rewritten = RewriteDirectives(expanded, sourceFilePath, outputs, pathRoots, errors);
            return new Result(rewritten, errors);
        }

        /// <summary>
        /// Every <c>#write</c>/<c>#append</c> reference in <paramref name="text"/>, with the line
        /// number <see cref="RewriteDirectives"/>'s own <c>Target</c> will later look each one up
        /// by.
        /// </summary>
        private static IEnumerable<(WorksheetReferences.Reference Reference, string Owner, int Line)>
            EnumerateOutputReferences(string text)
        {
            var lineNumber = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                ++lineNumber;
                var code = rawLine.TrimEnd('\r').TrimStart();
                if (PathRoots.IsDeclaration(code.AsSpan(), out _, out _, out _))
                    continue;

                foreach (var reference in WorksheetReferences.Scan(code))
                    if (reference.IsOutput)
                        yield return (reference, "the worksheet", lineNumber);
            }
        }

        /// <summary>
        /// Gives every <c>#read</c> the data it imports to carry, rewrites every
        /// <c>#write</c>/<c>#append</c> target <paramref name="outputs"/> asks for, and resolves
        /// any <c>&lt;project&gt;</c>/<c>&lt;library&gt;</c> image reference left unresolved by
        /// <see cref="AbsoluteImagePaths"/>. A read stays a read on its own line, and what the
        /// reads carry is capped in total rather than only per file, since it all has to be held
        /// in memory to be run.
        /// </summary>
        /// <remarks>
        /// <paramref name="pathRoots"/> arrives already declared, by the macro parser that
        /// flattened <paramref name="text"/> — the only pass that still knew which file each
        /// declaration was written in. The declarations left standing in the text are skipped here
        /// rather than re-read, and a malformed one never reaches this point: <see cref="Build"/>
        /// returns on the macro parser's errors first.
        /// </remarks>
        private static string RewriteDirectives(
            string text, string? sourceFilePath, OutputTargets outputs, PathRoots pathRoots, List<string> errors)
        {
            var rootDirectory = Path.GetDirectoryName(sourceFilePath) ?? string.Empty;
            var sb = new StringBuilder(text.Length);
            var lineNumber = 0;
            var embedded = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                ++lineNumber;
                var line = rawLine.TrimEnd('\r');
                var code = line.TrimStart();

                if (PathRoots.IsDeclaration(code.AsSpan(), out _, out _, out _))
                    continue;

                if (code.StartsWith("#read", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        // Nothing more is read once the budget is gone: the export fails either way.
                        if (embedded > ExpressionParser.MaxEmbeddedDataSize)
                            continue;

                        var directive = ExpressionParser.EmbedReadDirective(code, sourceFilePath, pathRoots, out var size);
                        if (directive is null)
                            continue;

                        embedded += size;
                        if (embedded > ExpressionParser.MaxEmbeddedDataSize)
                            errors.Add($"Line {lineNumber}: the worksheet reads more than " +
                                $"{ExpressionParser.MaxEmbeddedDataSize / (1024 * 1024)} MB in total, " +
                                "which is more than a compiled worksheet can carry.");
                        else
                            sb.Append(line[..(line.Length - code.Length)]).Append(directive).Append('\n');
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Line {lineNumber}: {ex.Message}");
                    }
                    continue;
                }

                var references = WorksheetReferences.Scan(line);
                var needsRewrite = references.Exists(r => r.IsOutput
                    || r.Kind == WorksheetReferences.ReferenceKind.Image
                        && (PathRoots.IsRootToken(r.Raw) || IsIdImage(r.Raw) || IsBucketImage(r.Raw)));
                sb.Append(needsRewrite ? WorksheetReferences.Rewrite(line, references, Target) : line)
                  .Append('\n');
            }
            return sb.ToString();

            static bool IsIdImage(string src) =>
                (!WorksheetReferences.IsExternalSource(src) || Path.IsPathRooted(src))
                && FileReferences.IsIdReference(src, out _);

            // A working copy's relative images are in the bucket
            bool IsBucketImage(string src) =>
                rootDirectory.Length > 0 && !WorksheetReferences.IsExternalSource(src)
                && FileReferences.Redirect(rootDirectory) != rootDirectory;

            string? Target(WorksheetReferences.Reference r)
            {
                if (r.IsOutput)
                    return outputs.Rewrite(r, "the worksheet", lineNumber);
                var isToken = PathRoots.IsRootToken(r.Raw);
                if (r.Kind != WorksheetReferences.ReferenceKind.Image || !isToken && !IsIdImage(r.Raw) && !IsBucketImage(r.Raw))
                    return null;

                if (!pathRoots.TryExpand(r.Raw, out var expandedSrc, out var tokenError))
                {
                    errors.Add($"Line {lineNumber}: <img src> {r.Raw} — {tokenError}");
                    return null;
                }
                try
                {
                    var expanded = Environment.ExpandEnvironmentVariables(expandedSrc);
                    var full = isToken || rootDirectory.Length == 0
                        ? Path.GetFullPath(expanded)
                        : Path.GetFullPath(expanded, rootDirectory);
                    var resolved = FileReferences.Resolve(full);
                    // An id that matches nothing stays as written.
                    return isToken || resolved != full ? resolved.Replace('\\', '/') : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        private static readonly Func<string, Queue<string>, string> ReadInclude =
            CalcpadService.CreateIncludeDelegate();

        private static string ReadIncludeWithAbsoluteImages(string fileName, Queue<string> fields) =>
            AbsoluteImagePaths(ReadInclude(fileName, fields), Path.GetDirectoryName(fileName)!);

        /// <summary>
        /// Makes a relative image path absolute against <paramref name="directory"/>, with
        /// environment variables expanded first — the same rule any other reference resolves by.
        /// A <c>&lt;project&gt;</c>/<c>&lt;library&gt;</c> reference is left exactly as written:
        /// it names a document-wide root, not one relative to whichever included file happens to
        /// hold the line, so it is resolved once, later, by <see cref="RewriteDirectives"/> once
        /// every declaration in the document is known.
        /// </summary>
        private static string AbsoluteImagePaths(string content, string directory) =>
            WorksheetReferences.ImageSource.Replace(content, match =>
            {
                var src = match.Groups[2].Value;
                if (WorksheetReferences.IsExternalSource(src) || PathRoots.IsRootToken(src))
                    return match.Value;

                try
                {
                    var full = FileReferences.Resolve(
                            Path.GetFullPath(Environment.ExpandEnvironmentVariables(src), directory))
                        .Replace('\\', '/');
                    return $"{match.Groups[1].Value}{full}{match.Groups[3].Value}";
                }
                catch
                {
                    return match.Value;
                }
            });
    }
}
