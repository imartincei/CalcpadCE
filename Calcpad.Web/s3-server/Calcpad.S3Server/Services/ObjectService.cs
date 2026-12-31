using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Calcpad.Core;
using Calcpad.S3Server.Models;

namespace Calcpad.S3Server.Services
{
    public sealed class UploadConflictException(string message, string? code = null, ObjectInfo? current = null) : Exception(message)
    {
        public string? Code => code;
        public ObjectInfo? Current => current;
    }

    public sealed class LockedException(string message, ObjectLock? held) : Exception(message)
    {
        public ObjectLock? Held => held;
    }

    public sealed record Caller(string Id, string Name);

    public sealed record LockResult(ObjectLock Lock, ObjectInfo Info, bool AlreadyHeld);

    public record UploadResult(ObjectInfo Info, byte[] Content);

    /// <summary>
    /// Versioned objects. The latest version lives at its key and earlier ones are archived under
    /// <c>.versions/{key}/{id}{ext}</c>, since Garage has no bucket versioning. A worksheet's
    /// fileInfo footer and its S3 metadata carry the same baseId/id/version.
    /// </summary>
    public partial class ObjectService(IObjectStore store, ILockStore locks, IModuleStore modules, ILogger<ObjectService>? logger = null, TimeProvider? time = null)
    {
        public const string VersionsPrefix = ".versions/";

        private const string MetaBaseId = "base-id";
        private const string MetaId = "id";
        private const string MetaVersion = "version";
        private const string MetaSha256 = "sha256";
        // The body as received, before the footer was stamped
        private const string MetaUploadSha256 = "upload-sha256";
        // The ETag of the content that sha256 was computed from
        private const string MetaSha256ETag = "sha256-etag";
        private const string MetaTitle = "title";
        private const string MetaAuthor = "author";
        private const string MetaUpdatedBy = "updated-by";
        private const string MetaUpdatedAt = "updated-at";

        // Uploads and deletes update the index at once; direct Garage changes are picked up from the listing.
        private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);
        private const int HashParallelism = 2;

        private sealed record Indexed(ObjectInfo Info, string? Stamp);

        private sealed class BucketIndex
        {
            public ConcurrentDictionary<string, Indexed> Objects { get; } = new(StringComparer.Ordinal);
            public SemaphoreSlim Refreshing { get; } = new(1, 1);
            // Guarded by locking Written: what changed since a running refresh listed the bucket.
            public Dictionary<string, long> Written { get; } = new(StringComparer.Ordinal);
            public long Sequence;
            public int Staleness;
            public (long At, int Staleness)? Refreshed;
            public bool Built;
        }

        private readonly ConcurrentDictionary<string, BucketIndex> _indexes = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyLocks = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<(string Bucket, string StorageKey), Task> _hashing = new();
        private readonly SemaphoreSlim _hashSlots = new(HashParallelism, HashParallelism);
        private readonly TimeProvider _time = time ?? TimeProvider.System;

        /// <summary>Completes when the hashes now being computed are done.</summary>
        public Task PendingHashes => Task.WhenAll(_hashing.Values);

        public static string NormalizeKey(string key)
        {
            key = key.Replace('\\', '/').Trim('/').Normalize();
            var segments = key.Split('/');
            if (segments[0].Equals(VersionsPrefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                || !segments.All(IsPortableName))
                throw new ArgumentException($"Invalid object key '{key}'.");

            // Id references, and the mirror's version copies and partial files.
            var name = segments[^1];
            var parts = name.Split('.');
            var isVersionCopy = parts.Length is 2 or 3 && parts[1].Equals("s3version", StringComparison.OrdinalIgnoreCase);
            if (Guid.TryParse(parts[0], out _) && (parts.Length == 1 || isVersionCopy)
                || name.EndsWith(".download", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"'{name}' is a reserved file name.");
            return key;
        }

        // Clients mirror keys to local files, so each segment must be a file name on every OS.
        private static bool IsPortableName(string s) =>
            s.Length > 0
            && s[^1] is not ('.' or ' ')
            && Encoding.UTF8.GetByteCount(s) <= 255
            && !s.Any(c => char.IsControl(c) || c is ':' or '*' or '?' or '"' or '<' or '>' or '|')
            && !IsReservedName(s);

        public static bool IsReservedName(string name)
        {
            var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            return stem is "CON" or "PRN" or "AUX" or "NUL"
                || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]));
        }

        public static string ArchiveKey(string key, string id) =>
            $"{VersionsPrefix}{key}/{id}{Path.GetExtension(key)}";

        public async Task<IReadOnlyList<ObjectInfo>> ListAsync(string bucket, string? prefix, bool includeVersions, CancellationToken ct = default)
        {
            var normalized = S3ChangeList.NormalizePrefix(prefix);
            var index = await GetIndexAsync(bucket, ct);
            return index.Objects.Values
                .Select(o => o.Info)
                .Where(o => (includeVersions || o.Latest) && o.Key.StartsWith(normalized, StringComparison.Ordinal))
                .OrderBy(o => o.Key, StringComparer.Ordinal)
                .ThenByDescending(o => o.Version)
                .ToList();
        }

        /// <summary>Every version whose hash is known, with who has each file checked out.</summary>
        public async Task<IReadOnlyList<S3Change>> ChangesAsync(string bucket, CancellationToken ct = default)
        {
            var index = await GetIndexAsync(bucket, ct);
            var held = (await locks.ListAsync(bucket)).ToDictionary(l => l.Key, StringComparer.Ordinal);
            return index.Objects
                .Select(o => (StorageKey: o.Key, o.Value.Info))
                .Where(o => o.Info.Sha256 is not null && o.Info.State != RejectedState)
                .OrderBy(o => o.Info.Key, StringComparer.Ordinal)
                .ThenByDescending(o => o.Info.Version)
                .ThenBy(o => o.StorageKey, StringComparer.Ordinal)
                .Select(o =>
                {
                    var by = o.Info.Latest ? held.GetValueOrDefault(o.Info.Key) : null;
                    return new S3Change(o.Info.Key, o.Info.Sha256!, o.Info.Id!, o.Info.BaseId!, o.Info.Version, o.Info.Latest,
                        by?.Username, by?.LockedAt.ToString("O", CultureInfo.InvariantCulture),
                        o.Info.Type, o.Info.State, o.Info.Altered);
                })
                .ToList();
        }

        public Task<IReadOnlyList<ObjectLock>> ListLocksAsync(string bucket) => locks.ListAsync(bucket);

        /// <summary>Checks out an existing file; null when there is none at <paramref name="key"/>.</summary>
        public async Task<LockResult?> LockAsync(string bucket, string key, Caller caller, CancellationToken ct = default)
        {
            key = NormalizeKey(key);
            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync(ct);
            try
            {
                if (await store.HeadAsync(bucket, key, ct) is not { } head)
                    return null;

                var held = await locks.FindAsync(bucket, key);
                if (held is not null && held.UserId != caller.Id)
                    throw CheckedOutBy(key, held);

                var info = await InfoAsync(bucket, head, ct);
                ThrowIfModule(info);
                if (info.Sha256 is null)
                    info = info with { Sha256 = await HashContentAsync(bucket, info.StorageKey, ct) };
                var alreadyHeld = held is not null;
                if (held is null)
                {
                    held = new ObjectLock { BucketName = bucket, Key = key, UserId = caller.Id, Username = caller.Name, LockedAt = DateTime.UtcNow };
                    await locks.AddAsync(held);
                }
                return new LockResult(held, info, alreadyHeld);
            }
            finally
            {
                keyLock.Release();
            }
        }

        /// <summary>Releases the caller's lock, or with <paramref name="others"/> anyone's.</summary>
        public async Task ReleaseAsync(string bucket, string key, Caller caller, bool others, bool ownOnly, CancellationToken ct = default)
        {
            key = NormalizeKey(key);
            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync(ct);
            try
            {
                if (await locks.FindAsync(bucket, key) is not { } held)
                    return;
                if (held.UserId != caller.Id)
                {
                    if (ownOnly)
                        return;
                    if (!others)
                        throw CheckedOutBy(key, held);
                }
                await locks.RemoveAsync(bucket, key);
            }
            finally
            {
                keyLock.Release();
            }
        }

        private static LockedException CheckedOutBy(string key, ObjectLock held) =>
            new($"'{key}' is checked out by {held.Username} since {held.LockedAt:u}.", held);

        private async Task<string?> HashContentAsync(string bucket, string storageKey, CancellationToken ct)
        {
            using var read = await store.OpenReadAsync(bucket, storageKey, ct);
            return read is null ? null : Convert.ToHexStringLower(await SHA256.HashDataAsync(read.Content, ct));
        }

        public async Task<ObjectInfo?> FindByIdAsync(string bucket, Guid id, string? prefix, CancellationToken ct = default) =>
            S3ChangeList.FindById((await ListAsync(bucket, null, includeVersions: true, ct)).Where(o => o.State != RejectedState), id, prefix);

        public async Task<IReadOnlyList<ObjectInfo>> ListVersionsAsync(string bucket, Guid baseId, CancellationToken ct = default) =>
            (await ListAsync(bucket, null, includeVersions: true, ct))
                .Where(o => Guid.TryParse(o.BaseId, out var g) && g == baseId)
                .OrderByDescending(o => o.Version)
                .ToList();

        /// <summary>Refuses a module whose content is not what was submitted or approved.</summary>
        public async Task<ObjectStream?> OpenContentAsync(string bucket, ObjectInfo info, CancellationToken ct = default)
        {
            if (await store.OpenReadAsync(bucket, info.StorageKey, ct) is not { } read)
                return null;
            var altered = info.Altered;
            try
            {
                if (await RegisteredAsync(bucket, info.StorageKey) is { } module)
                    altered = await IsAlteredAsync(module, read.ETag, ct);
            }
            catch
            {
                read.Dispose();
                throw;
            }
            if (!altered)
                return read;
            read.Dispose();
            if (!info.Altered && _indexes.TryGetValue(bucket, out var index))
                Interlocked.Increment(ref index.Staleness);
            throw ChangedInStorage(info.Key);
        }

        public async Task<ObjectInfo?> HeadAsync(string bucket, string key, CancellationToken ct = default)
        {
            key = NormalizeKey(key);
            var head = await store.HeadAsync(bucket, key, ct);
            var info = head is null ? null : await InfoAsync(bucket, head, ct);
            // A direct change was noticed, so the next listing must not wait for the refresh.
            if (_indexes.TryGetValue(bucket, out var index))
            {
                var known = index.Objects.GetValueOrDefault(key)?.Info;
                if ((known is null) != (info is null) || known?.Sha256 != info?.Sha256 || known?.Id != info?.Id || known?.Altered != info?.Altered)
                    Interlocked.Increment(ref index.Staleness);
            }
            return info;
        }

        /// <summary>
        /// Stores a new version of <paramref name="key"/> and releases the caller's lock, which an
        /// existing file requires. <paramref name="expected"/> is the id or hash the client's copy came
        /// from; when null the id in the file's own footer is used. Content that is already the latest
        /// version is not stored again, so a retry after a lost reply succeeds. With
        /// <paramref name="createOnly"/>, an existing key is otherwise refused. <paramref name="keepLock"/>
        /// leaves the lock in place. <paramref name="replace"/> needs no check-out, but only works on a
        /// file nobody has checked out.
        /// </summary>
        public async Task<UploadResult> UploadAsync(string bucket, string key, byte[] body, string? expected,
            Caller caller, CancellationToken ct = default, bool createOnly = false, bool keepLock = false,
            bool replace = false)
        {
            key = NormalizeKey(key);
            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync(ct);
            try
            {
                var updatedBy = caller.Name;
                var uploadHash = S3ChangeList.Hash(body);
                var head = await store.HeadAsync(bucket, key, ct);
                var current = head is null ? null : await InfoAsync(bucket, head, ct);
                if (current is null && await RegisteredAsync(bucket, key) is not null)
                    throw RemovedFromStorage(key);
                var held = await locks.FindAsync(bucket, key);
                var same = current is not null && (uploadHash == current.Sha256 || uploadHash == current.UploadSha256);
                if (createOnly && !same)
                    ThrowIfModule(current);
                if (createOnly && current is not null && !(same && held?.UserId != caller.Id))
                    throw new UploadConflictException($"'{key}' already exists.", "exists", current);
                if (same)
                {
                    if (held?.UserId == caller.Id && !keepLock)
                        await locks.RemoveAsync(bucket, key);
                    return new UploadResult(current!, body);
                }
                ThrowIfModule(current);
                // A lock on a key removed straight from storage holds nothing
                if (current is not null && held is null && !replace)
                    throw new LockedException($"'{key}' is not checked out by you. Check it out before uploading.", null);
                if (current is not null && held is not null && (replace || held.UserId != caller.Id))
                    throw CheckedOutBy(key, held);
                if (current is null && expected is not null)
                    throw new UploadConflictException($"'{key}' no longer exists on the server.");

                if (body.Length == 0 && FileMetadata.IsCompiled(key))
                    throw new InvalidDataException($"'{key}' is empty.");
                var isWorksheet = FileMetadata.IsWorksheet(key);
                var text = isWorksheet ? FileMetadata.DecodeText(body, key) : null;
                var footer = text is null ? null : FileMetadata.TryReadFileInfo(text);
                expected ??= FileMetadata.GetString(footer, FileMetadata.IdKey);

                if (current is not null && !await IsBasedOnAsync(bucket, current, expected, ct))
                    throw new UploadConflictException(
                        $"'{key}' is at version {current.Version} (id {current.Id ?? "none"}); upload was based on {expected ?? "none"}.", replace ? "exists" : null, replace ? current : null);

                var lastVersion = current?.Version ?? 0;
                if (current is null)
                {
                    var existing = (await GetIndexAsync(bucket, ct)).Objects.Values.Select(o => o.Info).ToList();
                    ThrowIfPathCollides(existing, key);
                    // Continue the numbering of a deleted file.
                    lastVersion = existing.Where(o => o.Key == key).Select(o => o.Version).DefaultIfEmpty().Max();
                }
                var archived = current is null ? null : await ArchiveAsync(bucket, current, ct);

                var baseId = current?.BaseId
                    ?? (Guid.TryParse(FileMetadata.GetString(footer, FileMetadata.BaseIdKey), out var footerBaseId)
                        ? footerBaseId
                        : Guid.NewGuid()).ToString();
                var version = lastVersion + 1;
                var id = Guid.NewGuid().ToString();
                var updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

                if (text is not null)
                {
                    text = FileMetadata.WithFileInfo(text, FileInfoPatch(baseId, id, version, updatedBy, updatedAt));
                    body = FileMetadata.EncodeText(text, key, body);
                }

                var info = await StoreAsync(bucket, key, body,
                    Metadata(body, footer, baseId, id, version, uploadHash, updatedBy, updatedAt), ct);
                if (archived is not null)
                    Set(bucket, archived.StorageKey, archived);
                Set(bucket, key, info);
                if (held is not null && !keepLock)
                    await locks.RemoveAsync(bucket, key);
                return new UploadResult(info, body);
            }
            finally
            {
                keyLock.Release();
            }
        }

        private static Dictionary<string, string> Metadata(byte[] body, JsonObject? footer, string baseId, string id, int version,
            string uploadHash, string updatedBy, string updatedAt)
        {
            var metadata = new Dictionary<string, string>
            {
                [MetaBaseId] = baseId,
                [MetaId] = id,
                [MetaVersion] = version.ToString(CultureInfo.InvariantCulture),
                [MetaSha256] = S3ChangeList.Hash(body),
                [MetaUploadSha256] = uploadHash,
                // The ETag of a single-part upload
                [MetaSha256ETag] = Convert.ToHexStringLower(MD5.HashData(body)),
                [MetaUpdatedBy] = Uri.EscapeDataString(updatedBy),
                [MetaUpdatedAt] = updatedAt
            };
            if (FileMetadata.GetString(footer, "title") is { Length: > 0 } title)
                metadata[MetaTitle] = Uri.EscapeDataString(title);
            if (FileMetadata.GetString(footer, "author") is { Length: > 0 } author)
                metadata[MetaAuthor] = Uri.EscapeDataString(author);
            return metadata;
        }

        private async Task<ObjectInfo> StoreAsync(string bucket, string storageKey, byte[] body,
            Dictionary<string, string> metadata, CancellationToken ct)
        {
            await store.PutAsync(bucket, storageKey, body, ContentType(storageKey), metadata, ct);
            return await InfoAsync(bucket, new StoredObject(storageKey, body.LongLength, metadata, metadata[MetaSha256ETag]), ct);
        }

        private async Task<bool> IsBasedOnAsync(string bucket, ObjectInfo current, string? expected, CancellationToken ct) =>
            expected is not null
            && (string.Equals(expected, current.Id, StringComparison.OrdinalIgnoreCase)
                || string.Equals(expected, current.Sha256 ?? await HashContentAsync(bucket, current.StorageKey, ct),
                    StringComparison.OrdinalIgnoreCase));

        /// <summary>Archives then removes the latest version; archived versions stay addressable by id.</summary>
        public async Task<bool> DeleteAsync(string bucket, string key, Caller caller, CancellationToken ct = default,
            bool admin = false)
        {
            key = NormalizeKey(key);
            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync(ct);
            try
            {
                if (await store.HeadAsync(bucket, key, ct) is not { } head)
                {
                    if (await RegisteredAsync(bucket, key) is null)
                        return false;
                    if (!admin)
                        throw OnlyAdmins(key);
                    await modules.RemoveAsync(bucket, key);
                    return true;
                }
                if (await locks.FindAsync(bucket, key) is { } held && held.UserId != caller.Id)
                    throw CheckedOutBy(key, held);
                var info = await InfoAsync(bucket, head, ct);
                if (!admin && info.Type == ModuleType)
                    throw OnlyAdmins(key);

                var archived = await ArchiveAsync(bucket, info, ct);
                await store.DeleteAsync(bucket, key, ct);
                await modules.RemoveAsync(bucket, key);
                Set(bucket, archived.StorageKey, archived);
                Set(bucket, key, null);
                await locks.RemoveAsync(bucket, key);
                return true;
            }
            finally
            {
                keyLock.Release();
            }
        }

        private async Task<ObjectInfo> ArchiveAsync(string bucket, ObjectInfo current, CancellationToken ct)
        {
            // Objects put straight into Garage have no id.
            var archiveKey = ArchiveKey(current.Key, current.Id ?? Guid.NewGuid().ToString());
            await store.CopyAsync(bucket, current.Key, archiveKey, ct);
            if (await RegisteredAsync(bucket, current.Key) is { } module)
                await modules.SaveAsync(module with { StorageKey = archiveKey });
            return current with { Latest = false, StorageKey = archiveKey };
        }

        // "A.cpd" and "a.cpd", or a file and a folder of one name, cannot both be mirrored.
        private static void ThrowIfPathCollides(IEnumerable<ObjectInfo> objects, string key)
        {
            var clash = objects.FirstOrDefault(o => o.Latest && o.Key != key
                && (o.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                    || o.Key.StartsWith(key + "/", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith(o.Key + "/", StringComparison.OrdinalIgnoreCase)));
            if (clash is not null)
                throw new ArgumentException($"'{key}' collides with the existing '{clash.Key}'.");
        }

        public static Dictionary<string, string> FileInfoPatch(string baseId, string id, int version, string updatedBy, string updatedAt) => new()
        {
            [FileMetadata.BaseIdKey] = baseId,
            [FileMetadata.IdKey] = id,
            [FileMetadata.VersionKey] = version.ToString(CultureInfo.InvariantCulture),
            ["lastUpdatedBy"] = updatedBy,
            ["lastUpdatedAt"] = updatedAt
        };

        public async Task ForgetAsync(string bucket)
        {
            _indexes.TryRemove(bucket, out _);
            await modules.RemoveBucketAsync(bucket);
        }

        private SemaphoreSlim KeyLock(string bucket, string key) =>
            _keyLocks.GetOrAdd($"{bucket}/{key}", _ => new SemaphoreSlim(1, 1));

        /// <summary>Records an upload, delete, or saved hash, which a running refresh must not undo.</summary>
        private void Set(string bucket, string storageKey, ObjectInfo? info)
        {
            if (!_indexes.TryGetValue(bucket, out var index))
                return;
            lock (index.Written)
            {
                index.Written[storageKey] = ++index.Sequence;
                if (info is null)
                    index.Objects.TryRemove(storageKey, out _);
                else
                    index.Objects[storageKey] = new(info, null);
            }
        }

        private static void Apply(BucketIndex index, long since, string storageKey, Indexed? entry)
        {
            lock (index.Written)
            {
                if (index.Written.TryGetValue(storageKey, out var written) && written > since)
                    return;
                if (entry is null)
                    index.Objects.TryRemove(storageKey, out _);
                else
                    index.Objects[storageKey] = entry;
            }
        }

        private bool IsFresh(BucketIndex index) =>
            index.Refreshed is { } last && last.Staleness == Volatile.Read(ref index.Staleness)
            && _time.GetElapsedTime(last.At) < RefreshAfter;

        private async Task<BucketIndex> GetIndexAsync(string bucket, CancellationToken ct)
        {
            var index = _indexes.GetOrAdd(bucket, _ => new BucketIndex());
            if (IsFresh(index))
                return index;

            await index.Refreshing.WaitAsync(ct);
            try
            {
                if (IsFresh(index))
                    return index;
                var started = (_time.GetTimestamp(), Volatile.Read(ref index.Staleness));
                try
                {
                    await RefreshAsync(bucket, index, ct);
                    index.Built = true;
                }
                catch (Exception ex) when (index.Built && ex is not OperationCanceledException)
                {
                    logger?.LogWarning(ex, "Could not list bucket {Bucket}; using the last listing.", bucket);
                }
                index.Refreshed = started;
                ScheduleHashes(bucket, index);
                return index;
            }
            finally
            {
                index.Refreshing.Release();
            }
        }

        private async Task RefreshAsync(string bucket, BucketIndex index, CancellationToken ct)
        {
            long since;
            lock (index.Written)
                since = index.Sequence;
            var listed = (await store.ListAsync(bucket, ct))
                .Where(o => IsIndexable(o.Key))
                .ToDictionary(o => o.Key, o => $"{o.ETag}|{o.Size}|{o.LastModified.Ticks}", StringComparer.Ordinal);

            var changed = listed.Where(o => index.Objects.GetValueOrDefault(o.Key)?.Stamp != o.Value);
            await Parallel.ForEachAsync(changed, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (o, token) =>
            {
                var head = await store.HeadAsync(bucket, o.Key, token);
                Apply(index, since, o.Key, head is null ? null : new(await InfoAsync(bucket, head, token), o.Value));
            });
            foreach (var key in index.Objects.Keys)
                if (!listed.ContainsKey(key))
                    Apply(index, since, key, null);

            lock (index.Written)
                foreach (var (key, _) in index.Written.Where(w => w.Value <= since).ToList())
                    index.Written.Remove(key);
        }

        // An archived key is ".versions/{key}/{id}{ext}".
        private static bool IsIndexable(string storageKey) =>
            !storageKey.StartsWith(VersionsPrefix, StringComparison.Ordinal)
            || storageKey.LastIndexOf('/') > VersionsPrefix.Length;

        /// <summary>Hashes objects put straight into Garage. A failure is retried at the next refresh.</summary>
        private void ScheduleHashes(string bucket, BucketIndex index)
        {
            foreach (var (storageKey, entry) in index.Objects)
            {
                if (entry.Info.Sha256 is not null)
                    continue;
                var done = new TaskCompletionSource();
                if (!_hashing.TryAdd((bucket, storageKey), done.Task))
                    continue;
                _ = Task.Run(async () =>
                {
                    await _hashSlots.WaitAsync();
                    try
                    {
                        await HashAsync(bucket, entry.Info.Key, storageKey);
                    }
                    catch (Exception ex)
                    {
                        logger?.LogWarning(ex, "Could not hash {Bucket}/{Key}.", bucket, storageKey);
                    }
                    finally
                    {
                        _hashSlots.Release();
                        _hashing.TryRemove((bucket, storageKey), out _);
                        done.SetResult();
                    }
                });
            }
        }

        private async Task HashAsync(string bucket, string key, string storageKey)
        {
            string hash, etag;
            using (var read = await store.OpenReadAsync(bucket, storageKey))
            {
                if (read is null)
                    return;
                etag = read.ETag;
                hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(read.Content));
            }

            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync();
            try
            {
                // False when it changed meanwhile; the next refresh sees the new object.
                var add = new Dictionary<string, string>
                {
                    [MetaSha256] = hash,
                    [MetaUploadSha256] = hash,
                    [MetaSha256ETag] = Unquoted(etag)
                };
                if (await store.AddMetadataAsync(bucket, storageKey, add, etag)
                    && await store.HeadAsync(bucket, storageKey) is { } head)
                    Set(bucket, storageKey, await InfoAsync(bucket, head, default));
            }
            finally
            {
                keyLock.Release();
            }
        }

        private static ObjectInfo ToInfo(StoredObject head)
        {
            var archived = head.Key.StartsWith(VersionsPrefix, StringComparison.Ordinal);
            var logicalKey = archived
                ? head.Key[VersionsPrefix.Length..head.Key.LastIndexOf('/')]
                : head.Key;
            string? Meta(string name) => head.Metadata.TryGetValue(name, out var v) ? v : null;
            string? Decoded(string name) => Meta(name) is { } v ? Uri.UnescapeDataString(v) : null;

            return new ObjectInfo(
                logicalKey,
                head.Key,
                !archived,
                Meta(MetaBaseId),
                Meta(MetaId),
                int.TryParse(Meta(MetaVersion), out var version) ? version : 0,
                head.Size,
                // A hash of other content counts as missing
                Meta(MetaSha256ETag) == Unquoted(head.ETag) ? Meta(MetaSha256) : null,
                Decoded(MetaTitle),
                Decoded(MetaAuthor),
                Decoded(MetaUpdatedBy),
                Meta(MetaUpdatedAt),
                Meta(MetaSha256ETag) == Unquoted(head.ETag) ? Meta(MetaUploadSha256) : null,
                Meta(MetaType));
        }

        private static string Unquoted(string etag) => etag.Trim('"');

        private static string ContentType(string key) => Path.GetExtension(key).ToLowerInvariant() switch
        {
            ".cpd" or ".txt" => "text/plain; charset=utf-8",
            ".csv" => "text/csv",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".xlsm" => "application/vnd.ms-excel.sheet.macroEnabled.12",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
    }
}
