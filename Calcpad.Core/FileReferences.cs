using System;
using System.Collections.Concurrent;
using System.IO;

namespace Calcpad.Core
{
    /// <summary>Supplies <c>{s3:bucket}</c> files by mirroring them into <see cref="CacheRoot"/>.</summary>
    public interface IRemoteFileProvider
    {
        /// <summary>Local folder mirroring the buckets as <c>{CacheRoot}/{bucket}/{key}</c>.</summary>
        string CacheRoot { get; }

        /// <summary>Downloads or refreshes the object behind a cache path; false when it doesn't exist.</summary>
        bool TryEnsureLocal(string localPath);

        /// <summary>The cache path of the file in <paramref name="folderPath"/> whose id (exact) or baseId (latest) matches.</summary>
        string ResolveId(string folderPath, Guid id);

        /// <summary>True for the cache path, or id reference, of a module that was changed directly in storage.</summary>
        bool IsAltered(string localPath);

        /// <summary>The cache path a path in a working folder reads from; null for any other path.</summary>
        string MirrorPath(string fullPath);

        /// <summary>True for a checked-out worksheet or a working copy record.</summary>
        bool IsProtected(string fullPath);

        /// <summary>True for a path whose writes are held for upload instead of made in place.</summary>
        bool IsOutput(string fullPath);

        /// <summary>Runs <paramref name="write"/> on the file behind an output path, and returns the file written.</summary>
        string WriteOutput(string fullPath, string worksheetPath, bool append, Action<string> write);

        /// <summary>What this worksheet wrote to the path and hasn't uploaded, or null.</summary>
        string OwnOutput(string fullPath, string worksheetPath);
    }

    /// <summary>
    /// Resolves a full path to the file it names: an extension-less GUID is looked up by id/baseId,
    /// and a path inside the S3 cache is fetched first.
    /// </summary>
    public static class FileReferences
    {
        public static IRemoteFileProvider RemoteProvider { get; set; }

        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private sealed record Entry(DateTime Modified, string BaseId, string Id, int Version);
        private static readonly ConcurrentDictionary<string, Entry> LocalEntries =
            new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        public static bool IsIdReference(string path, out Guid id)
        {
            id = default;
            var name = Path.GetFileName(path);
            return !string.IsNullOrEmpty(name) && !Path.HasExtension(name) && Guid.TryParse(name, out id);
        }

        public static bool IsRemote(string fullPath)
        {
            var root = RemoteProvider?.CacheRoot;
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(fullPath))
                return false;

            root = Path.TrimEndingDirectorySeparator(root);
            return fullPath.StartsWith(root, PathComparison)
                && (fullPath.Length == root.Length || fullPath[root.Length] is '/' or '\\');
        }

        /// <summary>Where a reference to <paramref name="fullPath"/> is read from: S3 working folders read the bucket.</summary>
        public static string Redirect(string fullPath) =>
            string.IsNullOrEmpty(fullPath) ? fullPath : RemoteProvider?.MirrorPath(fullPath) ?? fullPath;

        public static bool IsOutput(string fullPath) => RemoteProvider?.IsOutput(fullPath) == true;

        /// <summary>Why <paramref name="fullPath"/> can't be written to, or null when it can.</summary>
        public static string OutputError(string fullPath, string target) =>
            IsIdReference(fullPath, out _) || IsRemote(fullPath) && !IsOutput(fullPath)
                ? string.Format(Messages.Cannot_write_to_id_or_S3_path_0, target)
                : RemoteProvider?.IsProtected(fullPath) == true
                    ? string.Format(Messages.Cannot_write_to_checked_out_file_0, target)
                    : null;

        /// <summary>Why the file at a resolved path must not be used, or null when it may.</summary>
        public static string ReadError(string resolvedPath, string reference) =>
            IsRemote(resolvedPath) && RemoteProvider.IsAltered(resolvedPath)
                ? string.Format(Messages.Module_changed_in_storage_0, reference)
                : null;

        /// <summary><see cref="Resolve"/> for <c>#read</c>, which sees the worksheet's own pending output.</summary>
        public static string ResolveData(string fullPath, string worksheetPath) =>
            (string.IsNullOrEmpty(fullPath) ? null : RemoteProvider?.OwnOutput(fullPath, worksheetPath)) ?? Resolve(fullPath);

        public static string Resolve(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
                return fullPath;

            fullPath = Redirect(fullPath);
            var remote = IsRemote(fullPath);
            if (IsIdReference(fullPath, out var id))
            {
                var folder = Path.GetDirectoryName(fullPath);
                return (remote ? RemoteProvider.ResolveId(folder, id) : ResolveLocalId(folder, id)) ?? fullPath;
            }
            if (remote)
                RemoteProvider.TryEnsureLocal(fullPath);
            return fullPath;
        }

        /// <summary>Scans the worksheet footers in <paramref name="folder"/>; an id match wins over the newest baseId match.</summary>
        public static string ResolveLocalId(string folder, Guid id)
        {
            if (!Directory.Exists(folder))
                return null;

            var key = id.ToString();
            string best = null;
            (bool Exact, int Version) bestRank = default;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                if (!FileMetadata.IsWorksheet(file))
                    continue;

                var entry = GetLocalEntry(file);
                if (entry is null)
                    continue;
                var exact = string.Equals(entry.Id, key, StringComparison.OrdinalIgnoreCase);
                if (!exact && !string.Equals(entry.BaseId, key, StringComparison.OrdinalIgnoreCase))
                    continue;

                var rank = (exact, entry.Version);
                var order = best is null ? 1 : rank.CompareTo(bestRank);
                if (order > 0 || order == 0 && string.CompareOrdinal(file, best) < 0)
                    (best, bestRank) = (file, rank);
            }
            return best;
        }

        private static Entry GetLocalEntry(string file)
        {
            var modified = File.GetLastWriteTimeUtc(file);
            if (LocalEntries.TryGetValue(file, out var cached) && cached.Modified == modified)
                return cached;

            string text;
            try
            {
                text = FileMetadata.ReadText(file);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Not cached, so a locked file is retried.
                return null;
            }
            var info = FileMetadata.TryReadFileInfo(text);
            var entry = new Entry(modified,
                FileMetadata.GetString(info, FileMetadata.BaseIdKey),
                FileMetadata.GetString(info, FileMetadata.IdKey),
                FileMetadata.GetVersion(info));
            LocalEntries[file] = entry;
            return entry;
        }
    }
}
