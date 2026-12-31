using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.S3Server.Models;

namespace Calcpad.S3Server.Services
{
    /// <summary>
    /// Modules can't be changed in place. A new version is submitted, and stored like an archived one, so
    /// only its own id finds it. Approval writes the same bytes to the module's key. The hash of each is
    /// registered in the database, so a change made straight in Garage is noticed.
    /// </summary>
    public partial class ObjectService
    {
        public const string ModuleType = S3ChangeList.ModuleType;
        public const string SubmittedState = "submitted";
        public const string RejectedState = "rejected";

        private const string MetaType = "type";

        // Approvals lock the files a module uses too, so only one may run
        private readonly SemaphoreSlim _approving = new(1, 1);

        private readonly ConcurrentDictionary<(string Bucket, string StorageKey, string ETag), string> _rewritten = new();

        private async Task<ModuleVersion?> RegisteredAsync(string bucket, string storageKey) =>
            (await modules.ListAsync(bucket)).GetValueOrDefault(storageKey);

        /// <summary>Takes what a module is from the database, whatever Garage says.</summary>
        private async Task<ObjectInfo> InfoAsync(string bucket, StoredObject head, CancellationToken ct)
        {
            var info = ToInfo(head);
            if (await RegisteredAsync(bucket, head.Key) is not { } module)
                return info with { Altered = info.Type == ModuleType };

            return info with
            {
                Id = module.Id,
                BaseId = module.BaseId,
                Version = module.Version,
                Sha256 = module.Sha256,
                UpdatedBy = module.SubmittedBy ?? info.UpdatedBy,
                UpdatedAt = module.SubmittedAt ?? info.UpdatedAt,
                Type = ModuleType,
                State = module.State switch
                {
                    ModuleState.Submitted => SubmittedState,
                    ModuleState.Rejected => RejectedState,
                    _ => null
                },
                BasedOn = module.BasedOn,
                ApprovedBy = module.ApprovedBy,
                ApprovedAt = module.ApprovedAt,
                Altered = await IsAlteredAsync(module, head.ETag, ct)
            };
        }

        /// <summary>A rewrite with the same bytes is no change, but can have another ETag.</summary>
        private async Task<bool> IsAlteredAsync(ModuleVersion module, string etag, CancellationToken ct)
        {
            etag = Unquoted(etag);
            if (etag == module.ETag)
                return false;
            var key = (module.BucketName, module.StorageKey, etag);
            if (!_rewritten.TryGetValue(key, out var hash))
            {
                var (body, read) = await ReadAsync(module.BucketName, module.StorageKey, ct);
                hash = S3ChangeList.Hash(body);
                _rewritten[key with { etag = read }] = hash;
            }
            if (hash == module.Sha256)
                return false;
            logger?.LogWarning("The module {Bucket}/{Key} was changed directly in storage.", module.BucketName, module.StorageKey);
            return true;
        }

        private async Task<(byte[] Body, string ETag)> ReadAsync(string bucket, string storageKey, CancellationToken ct)
        {
            using var read = await store.OpenReadAsync(bucket, storageKey, ct)
                ?? throw new UploadConflictException($"'{storageKey}' no longer exists on the server.");
            using var buffer = new MemoryStream();
            await read.Content.CopyToAsync(buffer, ct);
            return (buffer.ToArray(), Unquoted(read.ETag));
        }

        private static UploadConflictException ChangedInStorage(string key) =>
            new($"'{key}' is a vetted module that was changed directly in storage, so it can't be used.", "module_changed");

        private static UploadConflictException RemovedFromStorage(string key) =>
            new($"'{key}' is a module that was removed directly from storage. Restore it, or have an admin delete it.", "module_changed");

        private static UploadConflictException OnlyAdmins(string key) =>
            new($"'{key}' is a module, so only an admin can delete it.", "module");

        private static string? VersionOf(ObjectInfo? info) => info?.Id ?? info?.Sha256;

        private static void ThrowIfModule(ObjectInfo? current)
        {
            if (current?.Type == ModuleType)
                throw new UploadConflictException(
                    $"'{current.Key}' is a module, so it can't be changed in place. Submit a new version of it.", "module");
        }

        /// <summary>
        /// Stores a version of the module at <paramref name="key"/> for approval. A new version of an existing
        /// file has to be based on its latest version, or on an earlier submission that was.
        /// </summary>
        public async Task<UploadResult> SubmitAsync(string bucket, string key, byte[] body, string? expected, Caller caller,
            CancellationToken ct = default)
        {
            key = NormalizeKey(key);
            var keyLock = KeyLock(bucket, key);
            await keyLock.WaitAsync(ct);
            try
            {
                if (body.Length == 0)
                    throw new InvalidDataException($"'{key}' is empty.");
                var uploadHash = S3ChangeList.Hash(body);
                var head = await store.HeadAsync(bucket, key, ct);
                var current = head is null ? null : await InfoAsync(bucket, head, ct);
                if (current is null && await RegisteredAsync(bucket, key) is not null)
                    throw RemovedFromStorage(key);
                var known = await ListAsync(bucket, null, includeVersions: true, ct);
                var versions = known.Where(o => o.Key == key).ToList();
                if (versions.Find(o => o.State == SubmittedState && !o.Altered && o.UpdatedBy == caller.Name
                    && (uploadHash == o.UploadSha256 || uploadHash == o.Sha256)) is { } same)
                    return new UploadResult(same, body);

                var text = FileMetadata.IsWorksheet(key) ? FileMetadata.DecodeText(body, key) : null;
                var footer = text is null ? null : FileMetadata.TryReadFileInfo(text);
                expected ??= FileMetadata.GetString(footer, FileMetadata.IdKey);
                if (current is null)
                    ThrowIfPathCollides(known, key);
                else if (!await IsBasedOnAsync(bucket, current, expected, ct)
                    && !versions.Exists(o => o.State is not null && o.BasedOn == VersionOf(current)
                        && string.Equals(o.Id, expected, StringComparison.OrdinalIgnoreCase)))
                    throw new UploadConflictException(
                        $"'{key}' is at version {current.Version}. Copy that version, and make your changes in the copy.", "outdated",
                        expected is null ? current : null);

                var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
                if (text is not null)
                    foreach (var file in ModuleFiles(bucket, known, key, text))
                        files[file.StorageKey] = S3ChangeList.Hash((await ReadAsync(bucket, file.StorageKey, ct)).Body);

                var baseId = current?.BaseId
                    ?? versions.Find(o => o.State == SubmittedState)?.BaseId
                    ?? OwnBaseId(known, key, FileMetadata.GetString(footer, FileMetadata.BaseIdKey));
                var id = Guid.NewGuid().ToString();
                var version = versions.Append(current).Max(o => o?.Version ?? 0) + 1;
                var submittedAt = Now();
                if (text is not null)
                    body = FileMetadata.EncodeText(
                        FileMetadata.WithFileInfo(text, FileInfoPatch(baseId, id, version, caller.Name, submittedAt)), key, body);

                var metadata = Metadata(body, footer, baseId, id, version, uploadHash, caller.Name, submittedAt);
                metadata[MetaType] = ModuleType;
                var storageKey = ArchiveKey(key, id);
                await modules.SaveAsync(new ModuleVersion
                {
                    BucketName = bucket,
                    StorageKey = storageKey,
                    Id = id,
                    BaseId = baseId,
                    Version = version,
                    Sha256 = metadata[MetaSha256],
                    ETag = metadata[MetaSha256ETag],
                    State = ModuleState.Submitted,
                    BasedOn = VersionOf(current),
                    Files = files.Count == 0 ? null : JsonSerializer.Serialize(files),
                    SubmittedBy = caller.Name,
                    SubmittedAt = submittedAt
                });
                var info = await StoreAsync(bucket, storageKey, body, metadata, ct);
                Set(bucket, storageKey, info);
                return new UploadResult(info, body);
            }
            finally
            {
                keyLock.Release();
            }
        }

        // A copy under another name would otherwise be found by the original's baseId
        private static string OwnBaseId(IReadOnlyList<ObjectInfo> known, string key, string? baseId) =>
            (Guid.TryParse(baseId, out var id)
                && !known.Any(o => o.Key != key && Guid.TryParse(o.BaseId, out var other) && other == id) ? id : Guid.NewGuid()).ToString();

        private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        /// <summary>The versions waiting for approval, and whether each is based on an older version.</summary>
        public async Task<IReadOnlyList<(ObjectInfo Info, bool Outdated)>> SubmissionsAsync(string bucket, CancellationToken ct = default)
        {
            var known = await ListAsync(bucket, null, includeVersions: true, ct);
            var latest = known.Where(o => o.Latest).ToDictionary(o => o.Key, StringComparer.Ordinal);
            return known.Where(o => o.State == SubmittedState)
                .Select(o => (o, o.BasedOn != VersionOf(latest.GetValueOrDefault(o.Key))))
                .ToList();
        }

        /// <summary>The version with this id that waits for approval.</summary>
        public async Task<ObjectInfo?> FindSubmissionAsync(string bucket, Guid id, CancellationToken ct = default) =>
            (await ListAsync(bucket, null, includeVersions: true, ct))
                .FirstOrDefault(o => o.State == SubmittedState && Guid.TryParse(o.Id, out var g) && g == id);

        /// <summary>
        /// Makes a submission the latest version, and protects the files it uses. Null when there is none.
        /// Each step can be repeated, so an approval that was cut short is finished by the next one.
        /// </summary>
        public async Task<ObjectInfo?> ApproveAsync(string bucket, Guid id, Caller caller, CancellationToken ct = default)
        {
            await _approving.WaitAsync(ct);
            try
            {
                if (await FindSubmissionAsync(bucket, id, ct) is not { } found)
                    return null;
                var key = found.Key;
                var keyLock = KeyLock(bucket, key);
                await keyLock.WaitAsync(ct);
                try
                {
                    if (await RegisteredAsync(bucket, found.StorageKey) is not { State: ModuleState.Submitted } module
                        || await store.HeadAsync(bucket, found.StorageKey, ct) is not { } submitted)
                        return null;
                    var (body, _) = await ReadAsync(bucket, found.StorageKey, ct);
                    if (S3ChangeList.Hash(body) != module.Sha256)
                        throw ChangedInStorage(key);

                    var registered = await RegisteredAsync(bucket, key);
                    if (registered?.Id != module.Id)
                    {
                        var head = await store.HeadAsync(bucket, key, ct);
                        var current = head is null ? null : await InfoAsync(bucket, head, ct);
                        if (current is null && registered is not null)
                            throw RemovedFromStorage(key);
                        if (module.BasedOn != VersionOf(current))
                            throw new UploadConflictException($"'{key}' has another version now, so this one can't be approved.", "outdated");
                        if (current is not null && await locks.FindAsync(bucket, key) is { } held)
                            throw CheckedOutBy(key, held);
                        var known = await ListAsync(bucket, null, includeVersions: true, ct);
                        if (current is null)
                            ThrowIfPathCollides(known, key);
                        if (FileMetadata.IsWorksheet(key))
                            await ProtectAsync(bucket, ModuleFiles(bucket, known, key, FileMetadata.DecodeText(body, key)), module, ct);

                        if (current is not null)
                        {
                            var archived = await ArchiveAsync(bucket, current, ct);
                            Set(bucket, archived.StorageKey, archived);
                        }
                        registered = module with
                        {
                            StorageKey = key,
                            State = ModuleState.Approved,
                            ApprovedBy = caller.Name,
                            ApprovedAt = Now()
                        };
                        await modules.SaveAsync(registered);
                    }

                    // From here on, a cancelled request must not leave the new hash with the old content
                    var metadata = new Dictionary<string, string>(submitted.Metadata)
                    {
                        [MetaSha256ETag] = module.ETag
                    };
                    await store.PutAsync(bucket, key, body, ContentType(key), metadata, CancellationToken.None);
                    var info = await InfoAsync(bucket, new StoredObject(key, body.LongLength, metadata, module.ETag), CancellationToken.None);
                    Set(bucket, key, info);
                    await store.DeleteAsync(bucket, found.StorageKey, CancellationToken.None);
                    await modules.RemoveAsync(bucket, found.StorageKey);
                    Set(bucket, found.StorageKey, null);
                    return info;
                }
                finally
                {
                    keyLock.Release();
                }
            }
            finally
            {
                _approving.Release();
            }
        }

        /// <summary>Keeps the version for the history, but nothing finds it by id any more.</summary>
        public async Task<bool> RejectAsync(string bucket, Guid id, CancellationToken ct = default)
        {
            if (await FindSubmissionAsync(bucket, id, ct) is not { } found)
                return false;
            var keyLock = KeyLock(bucket, found.Key);
            await keyLock.WaitAsync(ct);
            try
            {
                if (await RegisteredAsync(bucket, found.StorageKey) is not { State: ModuleState.Submitted } module)
                    return false;
                await modules.SaveAsync(module with { State = ModuleState.Rejected });
                Set(bucket, found.StorageKey, found with { State = RejectedState });
                return true;
            }
            finally
            {
                keyLock.Release();
            }
        }

        /// <summary>
        /// The images and data files a module uses by path. Anything that could change without approval, or
        /// that others can't read, is refused.
        /// </summary>
        private static List<ObjectInfo> ModuleFiles(string bucket, IReadOnlyList<ObjectInfo> known, string key, string text)
        {
            var errors = new List<string>();
            var files = new Dictionary<string, ObjectInfo>(StringComparer.Ordinal);
            foreach (var (line, path, isWorksheet) in ModuleReferences.Scan(text))
            {
                var found = ModuleReferences.Resolve(bucket, key, path) is { } target ? Find(target) : null;
                if (found is null)
                    errors.Add($"Line {line}: '{path}' is not a file in this bucket.");
                // The engine looks for these beside the worksheet that includes the module
                else if (!isWorksheet && ModuleReferences.IsRelative(path))
                    errors.Add($"Line {line}: write '{path}' as '{{s3:{bucket}}}/{found.Key}'. A relative path is looked up beside the worksheet that includes the module.");
                else if (found.Altered)
                    errors.Add($"Line {line}: '{path}' was changed directly in storage.");
                else if (found.State is not null || isWorksheet && found.Type != ModuleType)
                    errors.Add($"Line {line}: '{path}' is not an approved module.");
                else if (!isWorksheet && !found.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                    files[found.StorageKey] = found;
            }
            return errors.Count == 0 ? [.. files.Values] : throw new ArgumentException(string.Join("\n", errors));

            ObjectInfo? Find(string target)
            {
                var name = target[(target.LastIndexOf('/') + 1)..];
                return Guid.TryParse(name, out var id)
                    ? S3ChangeList.FindById(known, id, target[..^name.Length])
                    : known.FirstOrDefault(o => o.Latest && o.Key == target);
            }
        }

        /// <summary>Registers the files a module uses as modules too, if they are still the ones it was tested with.</summary>
        private async Task ProtectAsync(string bucket, List<ObjectInfo> files, ModuleVersion module, CancellationToken ct)
        {
            var tested = module.Files is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(module.Files)!;
            foreach (var file in files)
            {
                var fileLock = KeyLock(bucket, file.Key);
                await fileLock.WaitAsync(ct);
                try
                {
                    var (body, etag) = await ReadAsync(bucket, file.StorageKey, ct);
                    var hash = S3ChangeList.Hash(body);
                    if (tested.GetValueOrDefault(file.StorageKey) != hash)
                        throw new UploadConflictException(
                            $"'{file.Key}', which the module uses, was changed after the module was submitted. Submit it again.", "files_changed");
                    if (await RegisteredAsync(bucket, file.StorageKey) is not null)
                        continue;
                    if (file.Latest && await locks.FindAsync(bucket, file.Key) is { } held)
                        throw CheckedOutBy(file.Key, held);

                    var registered = new ModuleVersion
                    {
                        BucketName = bucket,
                        StorageKey = file.StorageKey,
                        // One put straight into Garage has no ids
                        Id = file.Id ?? Guid.NewGuid().ToString(),
                        BaseId = file.BaseId ?? Guid.NewGuid().ToString(),
                        Version = Math.Max(file.Version, 1),
                        Sha256 = hash,
                        ETag = etag,
                        State = ModuleState.Approved
                    };
                    await modules.SaveAsync(registered);
                    Set(bucket, file.StorageKey, file with
                    {
                        Id = registered.Id,
                        BaseId = registered.BaseId,
                        Version = registered.Version,
                        Sha256 = hash,
                        Type = ModuleType
                    });
                }
                finally
                {
                    fileLock.Release();
                }
            }
        }
    }
}
