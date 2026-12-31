using System.Collections.Concurrent;
using System.Net;
using Calcpad.Core;

namespace Calcpad.Server.Services.S3
{
    /// <summary>
    /// Mirrors S3 server objects into <c>s3cache/{process}/{sign-in}/{bucket}/{key}</c> next to the logs
    /// folder, so the engine reads them as ordinary files. Archived versions are written beside the
    /// latest as <c>{id}.s3version{ext}</c>, keeping their relative includes pointed at the same folder.
    /// A process holds its folder's lock file open; an unlocked folder is abandoned.
    /// </summary>
    public sealed class S3RemoteFileProvider : IRemoteFileProvider, IDisposable
    {
        private const string LockName = ".lock";
        // Held while a folder is claimed or checked, so a half-made one is never seen
        private const string GuardName = ".guard";

        private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(2);
        // How long a change list can show that an output matches the server
        private static readonly TimeSpan TrustFor = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan OutputWait = TimeSpan.FromSeconds(3);
        private static readonly StringComparer PathComparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly S3Session _session;
        private readonly string _cacheBase;
        private readonly string _folder;
        // Serializes writes against deletion, so a late download can't recreate a folder
        private readonly object _disk = new();
        private FileStream? _held;
        private bool _disposed;
        private readonly ConcurrentDictionary<string, object> _locks = new(PathComparer);
        // Denied copies that couldn't be deleted
        private readonly ConcurrentDictionary<string, byte> _revoked = new(PathComparer);
        private volatile Cache? _cache;
        private readonly TimeProvider _time;
        // What the resolution running in this context has read
        private readonly AsyncLocal<Tracked?> _used = new();

        public S3RemoteFileProvider(S3Session session, string? cacheBase = null, TimeProvider? time = null,
            S3WorkingCopies? workingCopies = null)
        {
            _session = session;
            WorkingCopies = workingCopies ?? new S3WorkingCopies();
            _time = time ?? TimeProvider.System;
            _cacheBase = Path.GetFullPath(cacheBase ?? Path.Combine(
                Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(FileLogger.LogsDirectory)) ?? AppContext.BaseDirectory,
                "s3cache"));
            _folder = Path.Combine(_cacheBase, Guid.NewGuid().ToString("N")[..16]);
            session.Ended += Drop;
        }

        /// <summary>One bucket's change list, as last fetched during a sign-in.</summary>
        private sealed class Listing
        {
            public object Gate { get; } = new();
            public S3ChangeList? List;
            public Reply Reply;
            public long? At;
            public int Invalidated, Seen;
        }

        /// <summary>What has been confirmed with the server during one sign-in.</summary>
        private sealed class Cache(S3Session.Connection connection, string root)
        {
            public S3Session.Connection Connection => connection;
            public string Root => root;
            public ConcurrentDictionary<string, Listing> Buckets { get; } = new(StringComparer.Ordinal);
            /// <summary>Hashes of the mirrored copies.</summary>
            public ConcurrentDictionary<string, string> Copies { get; } = new(PathComparer);
            /// <summary>Recent direct requests for keys that are not listed.</summary>
            public ConcurrentDictionary<string, (long At, int Invalidated, bool Failed)> Direct { get; } = new(PathComparer);
        }

        private sealed class Tracked
        {
            /// <summary>Buckets read, with their list revisions.</summary>
            public ConcurrentDictionary<string, string?> Buckets { get; } = new(StringComparer.Ordinal);
            public volatile bool Failed;
        }

        /// <summary>Unavailable may use a cached copy; Denied may not.</summary>
        private enum Reply { Ok, NotModified, Denied, Unavailable }

        private sealed record Answer(Reply Reply, byte[] Body, bool FromS3 = false, string? Sha256 = null);

        public string? CacheRoot => CurrentCache()?.Root;

        public S3WorkingCopies WorkingCopies { get; }

        /// <summary>The folder holding every mirror.</summary>
        public string CacheBase => _cacheBase;

        public string? MirrorPath(string fullPath) =>
            CurrentCache() is { } cache ? WorkingCopies.MirrorPath(cache.Connection, cache.Root, fullPath) : null;

        public bool IsProtected(string fullPath)
        {
            if (WorkingCopies.IsProtected(fullPath))
                return true;
            // The mirror path of a checked-out worksheet
            return Find(fullPath) is { } target && FileMetadata.IsWorksheet(target.Key)
                && WorkingCopies.Read(target.Copy.RecordPath) is { Output: false };
        }

        public bool IsOutput(string fullPath) => Find(fullPath) is not null;

        public string? OwnOutput(string fullPath, string? worksheetPath)
        {
            if (Find(fullPath) is not { } target
                || WorkingCopies.Read(target.Copy.RecordPath) is not { WrittenBy: { } writer } record
                || record.Key != target.Key || !File.Exists(target.Copy.Path))
                return null;
            return string.Equals(writer, Writer(worksheetPath), PathComparison) ? target.Copy.Path : null;
        }

        /// <summary>
        /// Writes into the working folder. Nothing is sent; the server is asked only for a first
        /// change list, or the content to append to.
        /// </summary>
        public string WriteOutput(string fullPath, string? worksheetPath, bool append, Action<string> write)
        {
            var (copy, bucket, key) = Find(fullPath)
                ?? throw new IOException($"'{fullPath}' is not an S3 output path.");
            var copies = WorkingCopies;
            var writer = Writer(worksheetPath);
            for (; ; )
            {
                // A checked-out data file is written like a local one, even while it is being sent
                if (ReadRecord(copy, key) is { Output: false })
                {
                    if (WriteToCheckout(copy, writer, append, write))
                        return copy.Path;
                    continue;
                }

                using var held = copies.Lock(copy, OutputWait)
                    ?? throw new IOException($"'{key}' is in use by another window or app.");
                S3WorkingCopies.Recover(copy);
                var record = ReadRecord(copy, key);
                // Checked out while waiting
                if (record is { Output: false })
                    continue;
                return WritePending(copy, bucket, key, record, writer, append, write) ? copy.Path : fullPath;
            }
        }

        private WorkingRecord? ReadRecord(WorkingCopy copy, string key)
        {
            var record = WorkingCopies.Read(copy.RecordPath);
            return record is null || record.Key == key
                ? record
                : throw new IOException($"'{record.Key}' is checked out or pending, and differs from '{key}' only in case.");
        }

        /// <summary>False when the check-out ended meanwhile, so the output has to be written as a pending one.</summary>
        private bool WriteToCheckout(WorkingCopy copy, string writer, bool append, Action<string> write)
        {
            var copies = WorkingCopies;
            var seed = append && File.Exists(copy.Path) ? File.ReadAllBytes(copy.Path) : null;
            var staged = S3WorkingCopies.Stage(copy.Path, seed, write);
            string written;
            try
            {
                written = S3ChangeList.Hash(File.ReadAllBytes(staged));
                File.Move(staged, copy.Path, overwrite: true);
            }
            finally
            {
                File.Delete(staged);
            }

            if (copies.Read(copy.RecordPath) is null)
            {
                using var ended = copies.Lock(copy, OutputWait)
                    ?? throw new IOException($"'{copy.Path}' is in use by another window or app.");
                if (copies.Read(copy.RecordPath) is null)
                {
                    S3WorkingCopies.RemoveIfSent(copy, written);
                    return false;
                }
            }

            // Skipped while busy, so no other change to the record is lost
            using var gate = copies.Lock(copy, TimeSpan.Zero);
            if (gate is not null && copies.Read(copy.RecordPath) is { Output: false } current && current.WrittenBy != writer)
                copies.Save(copy.RecordPath, current with { WrittenBy = writer });
            return true;
        }

        /// <summary>False when the output matches the server, so nothing is pending. Call with the copy's lock held.</summary>
        private bool WritePending(WorkingCopy copy, string bucket, string key, WorkingRecord? record, string writer,
            bool append, Action<string> write)
        {
            var copies = WorkingCopies;
            if (record is null)
                EnsureListed(bucket);
            var (listed, fresh) = Listed(bucket, key);
            var (sha, id, version) = record is not null
                ? (record.Sha256, record.VersionId, record.Version)
                : (listed?.Sha256, listed?.Id, listed?.Version ?? 0);

            byte[]? content = null;
            if (append)
            {
                if (File.Exists(copy.Path))
                    content = File.ReadAllBytes(copy.Path);
                else if ((content = ServerContent(bucket, key)) is not null)
                {
                    (listed, fresh) = Listed(bucket, key);
                    sha = S3ChangeList.Hash(content);
                    (id, version) = listed?.Sha256 == sha ? (listed.Id, listed.Version) : (null, 0);
                }
            }

            var temp = S3WorkingCopies.Stage(copy.Path, content, write);
            try
            {
                // Kept while an upload is unconfirmed, and while the list is too old to trust
                if (fresh && record is null or { Sent.Count: 0, TookLock: false } && listed?.Sha256 is { } latest
                    && IsSame(bucket, key, File.ReadAllBytes(temp), latest))
                {
                    File.Delete(temp);
                    File.Delete(copy.Path);
                    copies.Remove(copy);
                    return false;
                }

                File.Move(temp, copy.Path, overwrite: true);
            }
            finally
            {
                // The folder may be gone with the copy
                if (File.Exists(temp))
                    File.Delete(temp);
            }

            copies.Save(copy.RecordPath, new WorkingRecord(bucket, key, sha, id, version, string.Empty, record?.Sent ?? [])
            {
                Output = true,
                WrittenBy = writer,
                WrittenAt = _time.GetUtcNow(),
                TookLock = record?.TookLock == true
            });
            return true;
        }

        private static string Writer(string? worksheetPath) =>
            string.IsNullOrEmpty(worksheetPath) ? string.Empty : Path.GetFullPath(worksheetPath);

        private (WorkingCopy Copy, string Bucket, string Key)? Find(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
                return null;
            var cache = CurrentCache();
            return WorkingCopies.Find(cache?.Connection, cache?.Root, fullPath);
        }

        /// <summary>Fetches a change list if there is none, so a new output gets a base.</summary>
        private void EnsureListed(string bucket)
        {
            if (CurrentCache() is { } cache && !(cache.Buckets.TryGetValue(bucket, out var listing) && listing.List is not null))
                List(cache, bucket);
        }

        /// <summary>The key's entry in the last change list fetched, and whether that list is recent.</summary>
        private (S3Change?, bool) Listed(string bucket, string key)
        {
            if (CurrentCache() is not { } cache || !cache.Buckets.TryGetValue(bucket, out var listing)
                || listing.List is not { } list)
                return (null, false);
            var fresh = listing.Reply == Reply.Ok && listing.At is { } at && _time.GetElapsedTime(at) < TrustFor
                && listing.Seen == Volatile.Read(ref listing.Invalidated);
            return (list.Find(key), fresh);
        }

        private bool IsSame(string bucket, string key, byte[] output, string latest)
        {
            if (S3ChangeList.Hash(output) == latest)
                return true;
            if (CurrentCache() is not { } cache)
                return false;
            var mirror = Path.Combine(cache.Root, bucket, key);
            if (!File.Exists(mirror))
                return false;
            var copy = File.ReadAllBytes(mirror);
            return S3ChangeList.Hash(copy) == latest && S3WorkingCopies.SameOutput(key, output, copy);
        }

        /// <summary>The server's latest content, or null when there is none to start from.</summary>
        private byte[]? ServerContent(string bucket, string key)
        {
            if (CurrentCache() is not { } cache)
                return null;
            var mirror = Path.GetFullPath(Path.Combine(cache.Root, bucket, key));
            var found = Track(() => TryEnsureLocal(mirror), out _, out var failed);
            if (found)
                return File.ReadAllBytes(mirror);
            // Appending to nothing would later replace what the server has
            return failed
                ? throw new IOException($"'{key}' can't be appended to while the S3 server can't be reached.")
                : null;
        }

        /// <summary>Fetches the bucket's change list again; null when it can't be read.</summary>
        public S3ChangeList? Refresh(string bucket)
        {
            if (CurrentCache() is not { } cache || !PathRoots.IsValidBucketName(bucket))
                return null;
            Invalidate(bucket);
            var (reply, list) = List(cache, bucket);
            return reply == Reply.Ok ? list : null;
        }

        public bool TryEnsureLocal(string localPath)
        {
            if (CurrentCache() is not { } cache
                || !TrySplit(cache, localPath, out var path, out var bucket, out var key) || key.Length == 0)
                return false;

            lock (LockFor(path))
            {
                if (_session.Current != cache.Connection)
                    return false;

                try
                {
                    var (reply, list) = List(cache, bucket);
                    if (reply == Reply.Unavailable && !Available(path))
                        Fail();
                    if (reply != Reply.Ok)
                        return Available(path);

                    if (!S3ChangeList.IsVersionCopy(Path.GetFileName(path), out var id))
                        return Sync(cache, path, bucket, list!, l => l.Find(key),
                            $"buckets/{bucket}/objects/{S3Session.EscapeKey(key)}");

                    var slash = key.LastIndexOf('/');
                    var prefix = slash < 0 ? string.Empty : key[..slash];
                    S3Change? Exact(S3ChangeList l) =>
                        l.FindById(id, prefix) is { } found && Guid.TryParse(found.Id, out var g) && g == id ? found : null;
                    if (Exact(list!) is null)
                    {
                        Revoke(path);
                        return false;
                    }
                    return Sync(cache, path, bucket, list!, Exact,
                        $"buckets/{bucket}/ids/{id}/content?prefix={Uri.EscapeDataString(prefix)}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    FileLogger.LogWarning("S3 fetch failed", $"{bucket}/{key}: {ex.Message}");
                    Fail();
                    return Available(path);
                }
            }
        }

        public bool IsAltered(string localPath)
        {
            if (CurrentCache() is not { } cache
                || !TrySplit(cache, localPath, out var path, out var bucket, out var key) || key.Length == 0)
                return false;
            var prefix = key[..(key.LastIndexOf('/') + 1)];
            var list = List(cache, bucket).Item2;
            return (FileReferences.IsIdReference(path, out var id) || S3ChangeList.IsVersionCopy(Path.GetFileName(path), out id)
                ? list?.FindById(id, prefix)
                : list?.Find(key))?.Altered == true;
        }

        public string? ResolveId(string folderPath, Guid id)
        {
            if (CurrentCache() is not { } cache
                || !TrySplit(cache, folderPath, out _, out var bucket, out var prefix))
                return null;

            // Offline or denied, the last list still says which copy the id meant
            var (reply, list) = List(cache, bucket);
            if (list?.FindById(id, prefix) is not { } found)
            {
                if (reply == Reply.Unavailable)
                    Fail();
                return null;
            }
            if (Contain(Path.Combine(cache.Root, bucket), S3ChangeList.MirrorName(found)) is not { } path)
            {
                FileLogger.LogWarning("S3 id lookup rejected", $"{bucket}/{prefix}/{id}: invalid key or id");
                return null;
            }

            if (reply == Reply.Denied)
                return null;
            return (reply == Reply.Ok ? TryEnsureLocal(path) : Available(path)) ? path : null;
        }

        /// <summary>Makes the next read in <paramref name="bucket"/> fetch its change list again.</summary>
        public void Invalidate(string bucket)
        {
            if (CurrentCache()?.Buckets.TryGetValue(bucket, out var listing) == true)
                Interlocked.Increment(ref listing.Invalidated);
        }

        /// <summary>For a denial seen outside the provider, such as by the explorer.</summary>
        public void Deny(S3Session.Connection connection, string bucket)
        {
            if (!PathRoots.IsValidBucketName(bucket) || CurrentCache() is not { } cache || cache.Connection != connection)
                return;
            Invalidate(bucket);
            RevokeBucket(cache, bucket);
        }

        /// <summary>Runs <paramref name="resolve"/>, noting the buckets it reads and whether a fetch failed.</summary>
        public T Track<T>(Func<T> resolve, out IReadOnlyDictionary<string, string?> used, out bool failed)
        {
            var seen = new Tracked();
            var outer = _used.Value;
            _used.Value = seen;
            try
            {
                return resolve();
            }
            finally
            {
                _used.Value = outer;
                used = seen.Buckets;
                failed = seen.Failed;
            }
        }

        private void Fail()
        {
            if (_used.Value is { } tracked)
                tracked.Failed = true;
        }

        /// <summary>False once a change list differs from the one noted; an unreachable server changes nothing.</summary>
        public bool IsUnchanged(IReadOnlyDictionary<string, string?> used)
        {
            if (used.Count == 0 || CurrentCache() is not { } cache)
                return true;

            foreach (var (bucket, revision) in used)
            {
                var (reply, list) = List(cache, bucket);
                if (reply != Reply.Unavailable && (reply == Reply.Ok ? list!.Revision : null) != revision)
                    return false;
            }
            return true;
        }

        /// <summary>The bucket's change list, fetched again once stale. Concurrent readers share the request.</summary>
        private (Reply, S3ChangeList?) List(Cache cache, string bucket)
        {
            var listing = cache.Buckets.GetOrAdd(bucket, _ => new Listing());
            lock (listing.Gate)
            {
                var invalidated = Volatile.Read(ref listing.Invalidated);
                if (listing.At is not { } at || listing.Seen != invalidated || _time.GetElapsedTime(at) >= RefreshAfter)
                {
                    var answer = Get(cache, $"buckets/{bucket}/changes", listing.List?.Revision);
                    var reply = answer.Reply;
                    if (reply == Reply.Ok)
                    {
                        // Anything else, such as a captive portal, is not the S3 server
                        if (S3ChangeList.Parse(answer.Body) is { } list)
                            listing.List = list;
                        else
                            reply = Reply.Unavailable;
                    }
                    else if (reply == Reply.NotModified)
                        reply = listing.List is null ? Reply.Unavailable : Reply.Ok;

                    listing.Reply = reply;
                    if (reply == Reply.Denied)
                        RevokeBucket(cache, bucket);
                    listing.At = _time.GetTimestamp();
                    listing.Seen = invalidated;
                }

                _used.Value?.Buckets.TryAdd(bucket, listing.Reply == Reply.Ok ? listing.List!.Revision : null);
                return (listing.Reply, listing.List);
            }
        }

        /// <summary>Brings the copy at <paramref name="path"/> in line with its entry, downloading only on a difference.</summary>
        private bool Sync(Cache cache, string path, string bucket, S3ChangeList list, Func<S3ChangeList, S3Change?> find, string query)
        {
            for (var retried = false; ; retried = true)
            {
                var listed = find(list);
                if (listed?.Altered == true)
                {
                    Revoke(path);
                    return false;
                }
                var copy = File.Exists(path) ? cache.Copies.GetValueOrDefault(path) : null;
                var step = S3ChangeList.Plan(listed, copy);
                if (step == S3Step.UseCopy)
                {
                    _revoked.TryRemove(path, out _);
                    return true;
                }

                var invalidated = Volatile.Read(ref cache.Buckets[bucket].Invalidated);
                if (step == S3Step.Request && cache.Direct.TryGetValue(path, out var last)
                    && last.Invalidated == invalidated && _time.GetElapsedTime(last.At) < RefreshAfter)
                {
                    if (last.Failed)
                        Fail();
                    return Available(path);
                }

                var answer = Get(cache, query, null);
                var failed = answer.Reply == Reply.Unavailable || answer.Reply == Reply.Ok && !answer.FromS3;
                if (failed)
                    Fail();
                if (step == S3Step.Request)
                    cache.Direct[path] = (_time.GetTimestamp(), invalidated, failed);
                if (answer.Reply == Reply.Denied)
                {
                    Revoke(path);
                    // The next list says why
                    Invalidate(bucket);
                }
                if (answer.Reply != Reply.Ok || !answer.FromS3)
                    return Available(path);

                var expected = listed?.Sha256 ?? answer.Sha256;
                if (S3ChangeList.Matches(expected, answer.Body))
                {
                    if (!Write(cache, bucket, path, answer.Body))
                        return false;
                    cache.Copies[path] = S3ChangeList.Hash(answer.Body);
                    return true;
                }

                if (retried)
                {
                    FileLogger.LogWarning("S3 download rejected", $"{path}: hash mismatch");
                    Fail();
                    Revoke(path);
                    return false;
                }

                // It may have changed since the list was fetched
                Invalidate(bucket);
                var (reply, fresh) = List(cache, bucket);
                if (reply == Reply.Unavailable)
                    Fail();
                if (reply != Reply.Ok)
                    return Available(path);
                list = fresh!;
            }
        }

        /// <summary>Deletes folders whose owning process is gone.</summary>
        public void Sweep()
        {
            try
            {
                if (!Directory.Exists(_cacheBase))
                    return;
                foreach (var folder in Directory.GetDirectories(_cacheBase))
                    if (IsAbandoned(folder))
                        DeleteFolder(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileLogger.LogWarning("S3 cache cleanup failed", ex.Message);
            }
        }

        public void Dispose()
        {
            lock (_disk)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _session.Ended -= Drop;
                if (_held is null)
                    return;
                _held.Dispose();
                DeleteFolder(_folder);
            }
        }

        private void Drop(S3Session.Connection connection)
        {
            lock (_disk)
                DeleteFolder(RootFor(connection));
        }

        private void Claim()
        {
            if (_held is not null)
                return;

            Directory.CreateDirectory(_cacheBase);
            using var guard = LockCacheBase();
            Directory.CreateDirectory(_folder);
            _held = OpenLocked(Path.Combine(_folder, LockName), FileMode.OpenOrCreate);
        }

        private bool IsAbandoned(string folder)
        {
            try
            {
                using var guard = LockCacheBase();
                var info = new DirectoryInfo(folder);
                if (!info.Exists || info.LinkTarget is not null)
                    return false;

                var path = Path.Combine(folder, LockName);
                if (File.Exists(path))
                    OpenLocked(path, FileMode.Open).Dispose();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private FileStream LockCacheBase()
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return OpenLocked(Path.Combine(_cacheBase, GuardName), FileMode.OpenOrCreate);
                }
                catch (IOException) when (attempt < 100)
                {
                    Thread.Sleep(20);
                }
            }
        }

        // FileShare.None is a sharing mode on Windows and an flock elsewhere; the OS drops both on a kill
        private static FileStream OpenLocked(string path, FileMode mode) =>
            new(path, mode, FileAccess.ReadWrite, FileShare.None);

        // A recursive delete removes links without following them
        private static void DeleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileLogger.LogWarning("S3 cache cleanup failed", $"{folder}: {ex.Message}");
            }
        }

        private Cache? CurrentCache()
        {
            if (_session.Current is not { } connection)
                return null;

            var cache = _cache;
            if (cache?.Connection != connection)
                _cache = cache = new Cache(connection, RootFor(connection));
            return cache;
        }

        private string RootFor(S3Session.Connection connection) => Path.Combine(_folder, connection.Id);

        private object LockFor(string path) => _locks.GetOrAdd(path, _ => new object());

        private Answer Get(Cache cache, string query, string? revision)
        {
            var connection = cache.Connection;
            if (connection.IsBackingOff)
                return new(Reply.Unavailable, []);

            try
            {
                using var request = connection.CreateRequest(HttpMethod.Get, query);
                if (revision is not null)
                    request.Headers.TryAddWithoutValidation("If-None-Match", $"\"{revision}\"");
                using var response = S3Session.SendAsync(request, S3Session.AnswerWithin, HttpCompletionOption.ResponseHeadersRead)
                    .GetAwaiter().GetResult();

                var status = response.StatusCode;
                if (status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
                    connection.BackOff();
                else
                    connection.Reached();

                if (status == HttpStatusCode.NotModified)
                    return new(Reply.NotModified, []);
                if (response.IsSuccessStatusCode)
                    return new(Reply.Ok, S3Session.ReadBytesAsync(response).GetAwaiter().GetResult(),
                        response.Headers.Contains("X-Calcpad-Key"),
                        response.Headers.TryGetValues("X-Calcpad-Sha256", out var hash) ? hash.FirstOrDefault() : null);
                if ((int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
                    return new(Reply.Unavailable, []);
                if (status == HttpStatusCode.Unauthorized)
                    _session.Expire(connection);
                return new(Reply.Denied, []);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                connection.BackOff();
                FileLogger.LogWarning("S3 server unreachable", ex.Message);
                return new(Reply.Unavailable, []);
            }
        }

        private static bool TrySplit(Cache cache, string localPath, out string path, out string bucket, out string key)
        {
            bucket = key = string.Empty;
            path = Path.GetFullPath(localPath);
            var relative = Path.GetRelativePath(cache.Root, path);
            if (Path.IsPathRooted(relative))
                return false;

            var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bucket = parts[0];
            key = string.Join('/', parts.Skip(1));
            // Also rejects ".." and "."
            return PathRoots.IsValidBucketName(bucket);
        }

        /// <summary>The path of <paramref name="key"/> under <paramref name="folder"/>, or null when it could leave it.</summary>
        private static string? Contain(string folder, string? key)
        {
            if (key is null || key.Contains('\\') || key.Contains('\0') || key.Split('/').Any(s => s is "" or "." or ".."))
                return null;

            var path = Path.GetFullPath(Path.Combine(folder, key));
            return path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, PathComparison) ? path : null;
        }

        private void RevokeBucket(Cache cache, string bucket)
        {
            lock (_disk)
            {
                var folder = Path.Combine(cache.Root, bucket);
                try
                {
                    if (Directory.Exists(folder))
                        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                            Revoke(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    FileLogger.LogWarning("S3 cached copy not deleted", ex.Message);
                }
            }
        }

        private bool Available(string path) => File.Exists(path) && !_revoked.ContainsKey(path);

        private void Revoke(string? path)
        {
            if (path is null)
                return;
            if (TryDelete(path))
                _revoked.TryRemove(path, out _);
            else
                _revoked[path] = 0;
        }

        private static bool TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileLogger.LogWarning("S3 cached copy not deleted", ex.Message);
                return false;
            }
        }

        /// <summary>False when the sign-in ended while the file was downloading.</summary>
        private bool Write(Cache cache, string bucket, string path, byte[] content)
        {
            lock (_disk)
            {
                // A download may finish after its bucket was denied
                if (_disposed || _session.Current != cache.Connection
                    || cache.Buckets.TryGetValue(bucket, out var listing) && listing.Reply == Reply.Denied)
                    return false;

                Claim();
                RemoveBlockingFiles(Path.Combine(cache.Root, bucket), path);
                // Left from when the name was a folder
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                WriteAtomically(path, temp => File.WriteAllBytes(temp, content));
                _revoked.TryRemove(path, out _);
                return true;
            }
        }

        /// <summary>Removes stale mirrored files where <paramref name="path"/> now needs folders.</summary>
        private static void RemoveBlockingFiles(string bucketDir, string path)
        {
            var inside = bucketDir + Path.DirectorySeparatorChar;
            for (var dir = Path.GetDirectoryName(path); dir?.StartsWith(inside, PathComparison) == true; dir = Path.GetDirectoryName(dir))
                if (File.Exists(dir))
                    File.Delete(dir);
        }

        private static void WriteAtomically(string path, Action<string> write)
        {
            // Not derived from the target name, which may already be near the length limit
            var temp = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.download");
            try
            {
                write(temp);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                TryDelete(temp);
            }
        }
    }
}
