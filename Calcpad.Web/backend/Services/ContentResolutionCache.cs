using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Server.Services.S3;
using Microsoft.Extensions.Caching.Memory;

namespace Calcpad.Server.Services
{
    /// <summary>
    /// Caches <see cref="ContentResolver.GetStagedContent"/>'s output so lint, highlight,
    /// definitions, and symbol-at-position — which each resolve the same document
    /// independently — don't redo the same include resolution and macro expansion when
    /// fired together for the same content.
    /// </summary>
    public partial class ContentResolutionCache
    {
        /// <summary>
        /// How long a cached entry is trusted before its <c>#include</c>s are re-checked. One
        /// keystroke fans out into four endpoints within a few hundred ms; re-validating on each
        /// buys nothing.
        /// </summary>
        private const int RevalidateIntervalMs = 500;

        // Local id and failed includes can change without any included file changing
        private static readonly TimeSpan VolatileExpiry = TimeSpan.FromSeconds(30);

        private readonly S3Session? _session;
        private readonly S3RemoteFileProvider? _s3;

        private readonly IMemoryCache _cache;
        private readonly RuntimeTraceCache _traces;
        private readonly ConcurrentDictionary<string, string> _activeKeyBySourceFile = new();

        /// <summary>
        /// Resolutions currently running. Without this the four endpoints one keystroke triggers
        /// all miss at once and each runs a full resolution, three of which are discarded.
        /// </summary>
        private readonly ConcurrentDictionary<string, Lazy<CacheEntry>> _inFlight = new();

        private readonly int _sizeLimit;

        /// <summary>
        /// Cache budget in flattened source lines, not entries: an entry costs ~2-3 KB per line,
        /// so an entry count says nothing about memory.
        /// </summary>
        public static int ResolveSizeLimit() =>
            int.TryParse(Environment.GetEnvironmentVariable("CALCPAD_CONTENT_CACHE_SIZE_LIMIT"), out var limit) && limit > 0
                ? limit : 50_000;

        private sealed class CacheEntry
        {
            public required StagedResolvedContent Staged { get; init; }
            public required ConcurrentDictionary<string, DateTime> IncludeWriteTimes { get; init; }
            public long LastValidatedTicks;

            /// <summary>The S3 buckets read, with their change list revisions.</summary>
            public required IReadOnlyDictionary<string, string?> Buckets { get; init; }

            /// <summary><see cref="Staged"/> with the runtime trace applied.</summary>
            public TracedContent? WithTrace;
        }

        private sealed record TracedContent(long Version, StagedResolvedContent Staged);

        private readonly MemoryCacheEntryOptions _baseOptions;

        public ContentResolutionCache(IMemoryCache cache, RuntimeTraceCache traces, S3Session? session = null,
            S3RemoteFileProvider? s3 = null)
        {
            _session = session;
            _s3 = s3;
            _cache = cache;
            _traces = traces;
            _sizeLimit = ResolveSizeLimit();
            var expirationSeconds = int.TryParse(
                Environment.GetEnvironmentVariable("CALCPAD_CONTENT_CACHE_EXPIRATION_SECONDS"), out var seconds)
                ? seconds : 120;
            _baseOptions = new MemoryCacheEntryOptions
            {
                SlidingExpiration = TimeSpan.FromSeconds(expirationSeconds),
            };
        }

        /// <param name="useTrace">Overlay the latest /convert trace for this content, if any.</param>
        public StagedResolvedContent GetOrResolve(string content, string? sourceFilePath, bool useTrace = false,
            MacroCallMode macroCalls = MacroCallMode.Auto)
        {
            var fileKey = sourceFilePath ?? string.Empty;
            var traceKey = ContentKey.For(sourceFilePath, content);
            // Signing in or out makes every earlier result unreachable
            var key = $"{traceKey}|{(int)macroCalls}|{_session?.Generation ?? 0}";

            if (_cache.TryGetValue(key, out CacheEntry? cached) && cached != null
                && _s3?.IsUnchanged(cached.Buckets) != false && IsIncludesFresh(cached))
                return useTrace ? ApplyTrace(cached, sourceFilePath, traceKey) : cached.Staged;

            // Concurrent callers for the same key share one resolution instead of racing.
            var lazy = _inFlight.GetOrAdd(key, _ => new Lazy<CacheEntry>(
                () => Resolve(content, sourceFilePath, macroCalls, fileKey, key),
                LazyThreadSafetyMode.ExecutionAndPublication));
            try
            {
                return useTrace ? ApplyTrace(lazy.Value, sourceFilePath, traceKey) : lazy.Value.Staged;
            }
            finally
            {
                _inFlight.TryRemove(new KeyValuePair<string, Lazy<CacheEntry>>(key, lazy));
            }
        }

        /// <summary>
        /// Overlays the latest /convert trace for this exact content. A trace recorded before an
        /// include last changed describes stale include content, so it is ignored.
        /// </summary>
        private StagedResolvedContent ApplyTrace(CacheEntry entry, string? sourceFilePath, string key)
        {
            var trace = _traces.Get(key);
            if (trace is null || entry.IncludeWriteTimes.Values.Any(t => t > trace.StoredUtc))
                return entry.Staged;

            if (entry.WithTrace is { } applied && applied.Version == trace.Version)
                return applied.Staged;

            var staged = ContentResolver.ApplyRuntimeTrace(entry.Staged, trace.Trace);
            entry.WithTrace = new(trace.Version, staged);
            return staged;
        }

        private CacheEntry Resolve(string content, string? sourceFilePath, MacroCallMode macroCalls, string fileKey, string key)
        {
            // New content for this file — drop its old entry now instead of waiting on the TTL.
            if (_activeKeyBySourceFile.TryGetValue(fileKey, out var oldKey) && oldKey != key)
                _cache.Remove(oldKey);

            StagedResolvedContent Stage() => new ContentResolver().GetStagedContent(content, sourceFilePath, macroCalls);
            IReadOnlyDictionary<string, string?> buckets = new Dictionary<string, string?>();
            var failed = false;
            var staged = _s3 is null ? Stage() : _s3.Track(Stage, out buckets, out failed);

            var writeTimes = new ConcurrentDictionary<string, DateTime>();
            foreach (var (path, _) in staged.Stage2.IncludedFileHashes)
                writeTimes[path] = SafeWriteTime(path);

            var entry = new CacheEntry
            {
                Staged = staged,
                IncludeWriteTimes = writeTimes,
                LastValidatedTicks = Environment.TickCount64,
                Buckets = buckets,
            };

            var options = new MemoryCacheEntryOptions
            {
                SlidingExpiration = _baseOptions.SlidingExpiration,
                AbsoluteExpirationRelativeToNow = failed || IsVolatile(content, staged) ? VolatileExpiry : null,
                Size = Math.Clamp(staged.Stage3.Lines?.Count ?? 1, 1, _sizeLimit),
            };
            // Without this the map keeps one entry per file path ever seen, outliving by far
            // the cache entries it points at.
            options.RegisterPostEvictionCallback((_, _, _, _) =>
                _activeKeyBySourceFile.TryRemove(new KeyValuePair<string, string>(fileKey, key)));
            _cache.Set(key, entry, options);
            _activeKeyBySourceFile[fileKey] = key;
            return entry;
        }

        /// <summary>Whether something local can change the result; S3 changes show in the change lists.</summary>
        private static bool IsVolatile(string content, StagedResolvedContent staged)
        {
            const string Failed = "' Error: Include file not provided: ";
            static bool Names(string text, string token) => text.Contains(token, StringComparison.OrdinalIgnoreCase);
            var roots = staged.Stage2.PathRoots;
            bool InS3(string text) => Names(text, "{s3:") || FileReferences.IsRemote(text)
                || Names(text, "{library}") && FileReferences.IsRemote(roots?.Library)
                || Names(text, "{project}") && FileReferences.IsRemote(roots?.Project);
            bool LocalId(string text) => IdDirective().Matches(text).Any(m => !InS3(m.Value));
            bool LocalFailure(string line) => line.StartsWith(Failed, StringComparison.Ordinal)
                && !Names(line, "{s3:") && !FileReferences.IsRemote(line[Failed.Length..]);

            var stage2 = staged.Stage2;
            return LocalId(content)
                || stage2.Lines.Any(l => LocalId(l) || LocalFailure(l))
                || stage2.IncludeMap.Values.Any(i => i.SourceFile is { } file && !InS3(file)
                    && FileReferences.IsIdReference(file, out _));
        }

        [GeneratedRegex(@"^[ \t]*#(include|read)\b[^\r\n]*?[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}(?![\w.-])",
            RegexOptions.IgnoreCase | RegexOptions.Multiline)]
        private static partial Regex IdDirective();

        /// <summary>
        /// Confirms the <c>#include</c>d files recorded on <paramref name="entry"/> are unchanged,
        /// so an edit to an included file (without touching the open document) still invalidates
        /// the cache promptly.
        /// </summary>
        /// <remarks>
        /// Checks last-write time before hashing. Includes commonly live in OneDrive folders,
        /// where a read is a round trip through the cloud filter driver and can stall on the sync
        /// engine — a timestamp query does not hydrate a placeholder, a read does.
        /// </remarks>
        private static bool IsIncludesFresh(CacheEntry entry)
        {
            if (Environment.TickCount64 - Interlocked.Read(ref entry.LastValidatedTicks) < RevalidateIntervalMs)
                return true;

            foreach (var (path, expectedHash) in entry.Staged.Stage2.IncludedFileHashes)
            {
                try
                {
                    var writeTime = SafeWriteTime(path);
                    if (writeTime == default) return false; // deleted or unreadable since it was cached
                    if (entry.IncludeWriteTimes.TryGetValue(path, out var known) && known == writeTime)
                        continue;

                    if (ContentKey.Sha256Hex(FileMetadata.ReadText(path)) != expectedHash) return false;
                    entry.IncludeWriteTimes[path] = writeTime;
                }
                catch
                {
                    return false;
                }
            }

            Interlocked.Exchange(ref entry.LastValidatedTicks, Environment.TickCount64);
            return true;
        }

        private static DateTime SafeWriteTime(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.LastWriteTimeUtc : default;
            }
            catch
            {
                return default;
            }
        }
    }
}
