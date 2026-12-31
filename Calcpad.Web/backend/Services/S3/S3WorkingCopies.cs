using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Calcpad.Core;

namespace Calcpad.Server.Services.S3
{
    /// <summary>
    /// What is known about a working copy. <c>Sha256</c> is the server version it is based on,
    /// <c>Clean</c> the file hash that counts as unchanged, and <c>Sent</c> the hashes of check-ins.
    /// </summary>
    public sealed record WorkingRecord(string Bucket, string Key, string? Sha256, string? VersionId, int Version,
        string Clean, List<string> Sent)
    {
        /// <summary>A pending <c>#write</c>, with no lock; a null <c>Sha256</c> is a new or unknown base.</summary>
        public bool Output { get; init; }
        /// <summary>The worksheet that wrote the file, which alone reads it back.</summary>
        public string? WrittenBy { get; init; }
        public DateTimeOffset? WrittenAt { get; init; }
        /// <summary>An upload of this output took a lock that is not confirmed released.</summary>
        public bool TookLock { get; init; }
    }

    public sealed record WorkingCopy(string Path, string RecordPath);

    /// <summary>A record on disk; <c>Error</c> is set when it can't be read.</summary>
    public sealed record ListedCopy(WorkingCopy? Copy, WorkingRecord? Record, string? Error);

    /// <summary>
    /// Checked-out files and pending outputs under <c>{Root}/{server}/{user}/{bucket}/{key}</c>, with records in
    /// <c>{user}/.records</c>. They hold unsent work, so nothing sweeps this folder.
    /// </summary>
    public sealed class S3WorkingCopies
    {
        public const string FolderVariable = "CALCPAD_S3_WORKING_DIR";
        // The editors tell working copies by this name
        private const string FolderName = "s3-checkouts";
        private const string RecordsName = ".records";

        private static readonly bool FoldsCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

        public S3WorkingCopies(string? root = null) => Root = Path.GetFullPath(root ?? DefaultRoot());

        public string Root { get; }

        /// <summary>How long to wait for a copy another operation is using.</summary>
        public TimeSpan BusyAfter { get; init; } = TimeSpan.FromSeconds(10);

        private static string DefaultRoot()
        {
            if (Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder)
                return Path.Combine(folder, FolderName);

            // The base folder of the desktop app's settings
            var data = Environment.GetFolderPath(OperatingSystem.IsWindows()
                ? Environment.SpecialFolder.ApplicationData
                : Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            if (data.Length == 0)
                data = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(data, "CalcpadCE", FolderName);
        }

        private string FolderFor(S3Session.Connection connection)
        {
            var user = connection.User.TryGetProperty("id", out var id) ? id.ToString() : string.Empty;
            return Path.Combine(Root, Short(connection.ServerId.ToString()), Short(user));
        }

        private static string Short(string text) => S3ChangeList.Hash(Encoding.UTF8.GetBytes(text))[..16];

        private static string RecordName(string bucket, string key)
        {
            var name = $"{bucket}/{key}";
            return Short(FoldsCase ? name.ToLowerInvariant() : name) + ".json";
        }

        /// <summary>Null when the bucket or key can't be a file inside the folder.</summary>
        public WorkingCopy? Locate(S3Session.Connection connection, string bucket, string key) =>
            LocateIn(FolderFor(connection), bucket, key);

        private static WorkingCopy? LocateIn(string folder, string bucket, string key)
        {
            if (!PathRoots.IsValidBucketName(bucket) || key.Contains('\\') || key.Contains('\0')
                || key.Split('/').Any(s => s is "" or "." or ".."))
                return null;

            var bucketFolder = Path.Combine(folder, bucket);
            var path = Path.GetFullPath(Path.Combine(bucketFolder, key));
            return path.StartsWith(bucketFolder + Path.DirectorySeparatorChar, PathComparison)
                ? new(path, Path.Combine(folder, RecordsName, RecordName(bucket, key)))
                : null;
        }

        /// <summary>Null when there is no readable record.</summary>
        public WorkingRecord? Read(string recordPath)
        {
            try
            {
                return File.Exists(recordPath) ? Parse(recordPath) : null;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                FileLogger.LogWarning("S3 working copy record unreadable", $"{recordPath}: {ex.Message}");
                return null;
            }
        }

        private static WorkingRecord Parse(string recordPath) =>
            JsonSerializer.Deserialize<WorkingRecord>(File.ReadAllBytes(recordPath), JsonSerializerOptions.Web)
                is { Bucket: not null, Key: not null, Clean: not null, Sent: not null } record
                && (record.Output || record.Sha256 is not null)
                ? record
                : throw new InvalidDataException("The record is incomplete.");

        public void Save(string recordPath, WorkingRecord record) =>
            Write(recordPath, JsonSerializer.SerializeToUtf8Bytes(record, JsonSerializerOptions.Web));

        public IEnumerable<ListedCopy> List(S3Session.Connection connection)
        {
            var records = Path.Combine(FolderFor(connection), RecordsName);
            if (!Directory.Exists(records))
                yield break;
            foreach (var file in Directory.GetFiles(records, "*.json"))
            {
                ListedCopy listed;
                try
                {
                    var record = Parse(file);
                    listed = Locate(connection, record.Bucket, record.Key) is { } copy
                        ? new(copy, record, null)
                        : new(null, null, $"The record '{file}' names no valid file.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    listed = new(null, null, $"The record '{file}' can't be read: {ex.Message}");
                }
                yield return listed;
            }
        }

        /// <summary>
        /// Keeps other operations, in this process or another, off one copy. Null when it stays busy.
        /// </summary>
        public async Task<IDisposable?> LockAsync(WorkingCopy copy, TimeSpan? wait = null)
        {
            var limit = wait ?? BusyAfter;
            var waited = Stopwatch.StartNew();
            var gate = _locks.GetOrAdd(copy.RecordPath, _ => new SemaphoreSlim(1, 1));
            if (!await gate.WaitAsync(limit))
                return null;

            IDisposable? held = null;
            try
            {
                while ((held = TryHold(copy, gate)) is null && waited.Elapsed < limit)
                    await Task.Delay(50);
                return held;
            }
            finally
            {
                if (held is null)
                    gate.Release();
            }
        }

        /// <summary><see cref="LockAsync"/> for the engine, which can't await.</summary>
        public IDisposable? Lock(WorkingCopy copy, TimeSpan wait)
        {
            var waited = Stopwatch.StartNew();
            var gate = _locks.GetOrAdd(copy.RecordPath, _ => new SemaphoreSlim(1, 1));
            if (!gate.Wait(wait))
                return null;

            IDisposable? held = null;
            try
            {
                while ((held = TryHold(copy, gate)) is null && waited.Elapsed < wait)
                    Thread.Sleep(50);
                return held;
            }
            finally
            {
                if (held is null)
                    gate.Release();
            }
        }

        private static Releaser? TryHold(WorkingCopy copy, SemaphoreSlim gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy.RecordPath)!);
            try
            {
                // Never deleted, so both processes lock the same file
                return new(gate, new FileStream(Path.ChangeExtension(copy.RecordPath, ".lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException)
            {
                return null;
            }
        }

        private sealed class Releaser(SemaphoreSlim gate, FileStream file) : IDisposable
        {
            public void Dispose()
            {
                file.Dispose();
                gate.Release();
            }
        }

        public bool Contains(string fullPath) => Relative(Root, fullPath) is not null;

        /// <summary>
        /// Where a path in this user's folder is read from. A file that is there but not checked out,
        /// such as a worksheet's own output, is read where it is.
        /// </summary>
        public string? MirrorPath(S3Session.Connection connection, string mirrorRoot, string fullPath)
        {
            if (Relative(FolderFor(connection), fullPath) is not { } parts || !PathRoots.IsValidBucketName(parts[0]))
                return null;
            if (File.Exists(fullPath) && !IsWorkingCopy(fullPath))
                return null;
            return Path.Combine([mirrorRoot, .. parts]);
        }

        /// <summary>
        /// The copy behind a mirror or working-folder path. A working-folder path needs no sign-in.
        /// </summary>
        public (WorkingCopy Copy, string Bucket, string Key)? Find(S3Session.Connection? connection,
            string? mirrorRoot, string fullPath)
        {
            string folder;
            string[] parts;
            if (connection is not null && mirrorRoot is not null && Relative(mirrorRoot, fullPath) is { } mirrored)
                (folder, parts) = (FolderFor(connection), mirrored);
            else if (Relative(Root, fullPath) is { Length: > 3 } working && working[2] != RecordsName)
                (folder, parts) = (Path.Combine(Root, working[0], working[1]), working[2..]);
            else
                return null;

            if (parts.Length < 2 || S3ChangeList.IsVersionCopy(parts[^1], out _))
                return null;
            var key = string.Join('/', parts[1..]).Normalize();
            return LocateIn(folder, parts[0], key) is { } copy ? (copy, parts[0], key) : null;
        }

        /// <summary>Writes beside <paramref name="path"/>, starting from <paramref name="seed"/>.</summary>
        public static string Stage(string path, byte[]? seed, Action<string> write)
        {
            var folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.download{Path.GetExtension(path)}");
            try
            {
                if (seed is not null)
                    File.WriteAllBytes(temp, seed);
                write(temp);
                return temp;
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }

        /// <summary>
        /// True when two files hold the same output. Workbooks are compared by their parts, since
        /// each write gives them new ids and times.
        /// </summary>
        public static bool SameOutput(string key, byte[] a, byte[] b)
        {
            if (a.AsSpan().SequenceEqual(b))
                return true;
            if (!Path.GetExtension(key).StartsWith(".xls", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                return Parts(a).SequenceEqual(Parts(b));
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException)
            {
                return false;
            }
        }

        private static List<(string, string)> Parts(byte[] workbook)
        {
            using var zip = new ZipArchive(new MemoryStream(workbook));
            var parts = zip.Entries.ToDictionary(e => e.FullName, e =>
            {
                using var reader = new StreamReader(e.Open(), Encoding.Latin1);
                return reader.ReadToEnd();
            });

            // Relationship ids are random, so each is replaced by what it points at
            var ids = parts.Where(p => p.Key.EndsWith(".rels", StringComparison.Ordinal))
                .SelectMany(p => XDocument.Parse(p.Value.TrimStart('\u00EF', '\u00BB', '\u00BF')).Root!.Elements())
                .Select(r => (Id: (string?)r.Attribute("Id"), Target: (string?)r.Attribute("Target")))
                .Where(r => r.Id is not null)
                .ToList();
            foreach (var name in parts.Keys.ToList())
                foreach (var (id, target) in ids)
                    parts[name] = parts[name].Replace($"\"{id}\"", $"\"{target}\"");

            return parts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value)).ToList();
        }

        /// <summary>A checked-out worksheet, or anything among the records.</summary>
        public bool IsProtected(string fullPath)
        {
            if (Relative(Root, fullPath) is not { Length: > 2 } parts)
                return false;
            return parts[2] == RecordsName || FileMetadata.IsWorksheet(fullPath) && IsWorkingCopy(fullPath);
        }

        public bool IsWorkingCopy(string fullPath)
        {
            if (Relative(Root, fullPath) is not { Length: > 2 } parts)
                return false;
            if (parts[2] == RecordsName)
                return true;
            return parts.Length > 3
                && File.Exists(Path.Combine(Root, parts[0], parts[1], RecordsName, RecordName(parts[2], string.Join('/', parts[3..]))));
        }

        private static string[]? Relative(string folder, string fullPath)
        {
            var relative = Path.GetRelativePath(folder, Path.GetFullPath(fullPath));
            if (relative == "." || Path.IsPathRooted(relative))
                return null;
            var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return parts[0] == ".." ? null : parts;
        }

        /// <summary>Atomically replaces <paramref name="path"/>.</summary>
        public static void Write(string path, byte[] content, bool overwrite = true)
        {
            var folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.download");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    file.Write(content);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        /// <summary>
        /// Deletes the copy only if it holds what was sent; false when newer content is on disk.
        /// It is moved aside first, so a save in the meantime is never deleted.
        /// </summary>
        public static bool RemoveIfSent(WorkingCopy copy, string sent)
        {
            if (!File.Exists(copy.Path))
                return true;

            var aside = $"{Path.ChangeExtension(copy.RecordPath, null)}.{Guid.NewGuid():N}.aside";
            File.Move(copy.Path, aside);
            try
            {
                if (S3ChangeList.Hash(File.ReadAllBytes(aside)) != sent)
                    return false;
                File.Delete(aside);
                return !File.Exists(copy.Path);
            }
            finally
            {
                Recover(copy);
            }
        }

        /// <summary>Puts back what an interrupted removal left aside, never over a file at the path.</summary>
        public static void Recover(WorkingCopy copy)
        {
            var records = Path.GetDirectoryName(copy.RecordPath)!;
            if (!Directory.Exists(records))
                return;
            var left = Directory.GetFiles(records, Path.GetFileNameWithoutExtension(copy.RecordPath) + ".*.aside");
            foreach (var aside in left.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy.Path)!);
                File.Move(aside, File.Exists(copy.Path) ? FreeName(copy.Path) : copy.Path);
            }
        }

        /// <summary>An unused <c>name (local N).ext</c> beside <paramref name="path"/>.</summary>
        public static string FreeName(string path)
        {
            var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
            for (var i = 1; ; i++)
            {
                var free = $"{stem} (local {i}){Path.GetExtension(path)}";
                if (!File.Exists(free))
                    return free;
            }
        }

        public void Remove(WorkingCopy copy)
        {
            File.Delete(copy.RecordPath);
            // Folders the copy leaves empty, up to the user's folder
            var user = Path.GetDirectoryName(Path.GetDirectoryName(copy.RecordPath))!;
            for (var folder = Path.GetDirectoryName(copy.Path);
                 folder is not null && folder.Length > user.Length && Directory.Exists(folder)
                     && !Directory.EnumerateFileSystemEntries(folder).Any();
                 folder = Path.GetDirectoryName(folder))
                Directory.Delete(folder);
        }
    }
}
