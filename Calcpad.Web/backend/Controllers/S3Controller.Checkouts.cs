using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.Server.Services.S3;
using Microsoft.AspNetCore.Mvc;

namespace Calcpad.Server.Controllers
{
    /// <summary>Check-out, check-in, and the working copies between them.</summary>
    public partial class S3Controller
    {
        private const string Kept = "The working copy was kept.";
        private const string KeepLockHeader = "X-Calcpad-Keep-Lock";

        public sealed record CheckoutRequest(string Bucket, string Key);
        public sealed record CheckinRequest(string Bucket, string Key, bool Keep = false);
        public sealed record ResolveRequest(string Bucket, string Key, string Choice, string ServerHash,
            string? KeepAs = null);
        public sealed record CopyRequest(string Bucket, string Key, Guid? Id, string Path);
        public sealed record DiscardRequest(string Bucket, string Key, string? KeepAs = null, bool Force = false);

        private sealed record CheckoutEntry(string? Kind, string? Bucket, string? Key, string? Path,
            string? BaseVersionId, int? BaseVersion, bool? Changed, bool? Missing, bool? LockHeld, string? LockedBy,
            string? LockedAt, string? WrittenBy, DateTimeOffset? WrittenAt, bool? Replaces, string? Error);
        private sealed record LockState(string Key, string LockedBy, string LockedAt, bool Own);
        private sealed record LockReply(LockState Lock, bool AlreadyHeld, RemoteObject Info);
        private sealed record BucketRole(string Name, string Access);
        private sealed record ServerVersion(string Hash, string? VersionId, int Version, string? UpdatedBy,
            string? UpdatedAt, string? Text);
        private sealed record Download(ServerVersion Version, byte[] Bytes);

        /// <summary>Ends an action with this result.</summary>
        private sealed class Stop(IActionResult result) : Exception
        {
            public IActionResult Result => result;
        }

        /// <summary>The hold on one working copy, which an upload of an output lets go of while sending.</summary>
        private sealed class Gate(S3WorkingCopies copies, WorkingCopy copy) : IDisposable
        {
            private IDisposable? _held;

            public async Task<bool> Acquire() => (_held ??= await copies.LockAsync(copy)) is not null;

            public void Dispose()
            {
                _held?.Dispose();
                _held = null;
            }
        }

        private sealed record Target(S3Session.Connection Connection, string Bucket, string Key, WorkingCopy Copy,
            Gate Gate)
        {
            public string Route(string area) =>
                $"buckets/{Uri.EscapeDataString(Bucket)}/{area}/{S3Session.EscapeKey(Key)}";
        }

        private S3WorkingCopies Copies => provider.WorkingCopies;

        [HttpPost("checkout")]
        public Task<IActionResult> Checkout([FromBody] CheckoutRequest request) =>
            WithCopy(request.Bucket, request.Key, async target =>
            {
                var record = Copies.Read(target.Copy.RecordPath);
                if (record is not null && record.Key != target.Key)
                    throw Refuse(409, "name_clash", $"'{record.Key}' is checked out, and differs from '{target.Key}' only in case.");
                if (record is { Output: true })
                    throw Refuse(409, "pending_output", $"'{target.Key}' has a pending output. Upload or discard it first.");

                var held = await TakeLock(target);
                try
                {
                    if (record is not null && System.IO.File.Exists(target.Copy.Path))
                    {
                        // An earlier check-in of this copy that reached the server
                        if (held.Info.Sha256 != record.Sha256
                            && record.Sent.LastOrDefault(s => IsContent(held.Info, s)) is { } sent)
                            Copies.Save(target.Copy.RecordPath, record = Rebase(record, held.Info, sent));
                        return CheckedOut(target, record, existing: true, outdated: held.Info.Sha256 != record.Sha256);
                    }

                    var server = await Fetch(target) ?? throw Gone(target);
                    if (System.IO.File.Exists(target.Copy.Path))
                        System.IO.File.Move(target.Copy.Path, S3WorkingCopies.FreeName(target.Copy.Path));
                    S3WorkingCopies.Write(target.Copy.Path, server.Bytes, overwrite: false);
                    record = new(target.Bucket, target.Key, server.Version.Hash, server.Version.VersionId,
                        server.Version.Version, server.Version.Hash, []);
                    Copies.Save(target.Copy.RecordPath, record);
                    return CheckedOut(target, record, existing: false, outdated: false);
                }
                catch when (!held.AlreadyHeld)
                {
                    await TryUnlock(target);
                    throw;
                }
            });

        private OkObjectResult CheckedOut(Target target, WorkingRecord record, bool existing, bool outdated) => Ok(new
        {
            target.Bucket,
            target.Key,
            target.Copy.Path,
            baseVersionId = record.VersionId,
            baseVersion = record.Version,
            existing,
            outdated
        });

        [HttpGet("checkouts")]
        public async Task<IActionResult> Checkouts()
        {
            if (session.Current is not { } connection)
                return NotSignedIn();

            var locks = new Dictionary<string, List<LockState>?>();
            var lists = new Dictionary<string, S3ChangeList?>();
            var reachable = true;
            var result = new List<CheckoutEntry>();
            try
            {
                foreach (var listed in Copies.List(connection).OrderBy(c => $"{c.Record?.Bucket}/{c.Record?.Key}", StringComparer.Ordinal))
                {
                    if (listed is not { Copy: { } copy, Record: { } record })
                    {
                        result.Add(new(null, null, null, null, null, null, null, null, null, null, null, null, null, null, listed.Error));
                        continue;
                    }

                    if (reachable && !locks.ContainsKey(record.Bucket))
                    {
                        try
                        {
                            locks[record.Bucket] = await Locks(connection, record.Bucket);
                        }
                        catch (Stop) when (session.Current == connection)
                        {
                            reachable = false;
                        }
                        catch (JsonException)
                        {
                            reachable = false;
                        }
                    }
                    if (record.Output && reachable && !lists.ContainsKey(record.Bucket))
                        lists[record.Bucket] = await Task.Run(() => provider.Refresh(record.Bucket));

                    var held = locks.GetValueOrDefault(record.Bucket)?.FirstOrDefault(l => l.Key == record.Key);
                    var server = lists.GetValueOrDefault(record.Bucket)?.Find(record.Key);
                    bool? changed = null, missing = null;
                    string? error = null;
                    try
                    {
                        // A busy copy is left to whoever is using it
                        using (var gate = await Copies.LockAsync(copy, TimeSpan.Zero))
                            if (gate is not null)
                            {
                                S3WorkingCopies.Recover(copy);
                                if (record.Output && server is not null && await DropIfUploaded(connection, copy, server))
                                    continue;
                            }
                        var bytes = ReadIfPresent(copy.Path);
                        missing = bytes is null;
                        changed = bytes is not null && (record.Output || IsChanged(record, S3ChangeList.Hash(bytes)));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        error = ex.Message;
                    }

                    result.Add(new(record.Output ? "output" : "checkout", record.Bucket, record.Key, copy.Path,
                        record.VersionId, record.Sha256 is null ? null : record.Version, changed, missing,
                        record.Output ? false : locks.ContainsKey(record.Bucket) ? held?.Own == true : null,
                        held is { Own: false } ? held.LockedBy : null,
                        held is { Own: false } ? held.LockedAt : null,
                        record.Output ? WorksheetName(record.WrittenBy) : null,
                        record.Output ? record.WrittenAt : null,
                        record.Output && lists.GetValueOrDefault(record.Bucket) is not null ? server is not null : null,
                        error));
                }
            }
            catch (Stop stop)
            {
                return stop.Result;
            }
            return Ok(new { checkouts = result });
        }

        /// <summary>Removes an output the server now matches. Call with the copy's lock held.</summary>
        private async Task<bool> DropIfUploaded(S3Session.Connection connection, WorkingCopy copy, S3Change server)
        {
            if (Copies.Read(copy.RecordPath) is not { Output: true, Sent.Count: 0, TookLock: false } record || ReadIfPresent(copy.Path) is not { } file)
                return false;
            var hash = S3ChangeList.Hash(file);
            if (hash != server.Sha256)
            {
                if (!Path.GetExtension(record.Key).StartsWith(".xls", StringComparison.OrdinalIgnoreCase))
                    return false;
                try
                {
                    var latest = await Fetch(new(connection, record.Bucket, record.Key, copy, new(Copies, copy)));
                    if (latest is null || !S3WorkingCopies.SameOutput(record.Key, file, latest.Bytes))
                        return false;
                }
                catch (Stop) when (session.Current == connection)
                {
                    return false;
                }
            }
            if (!S3WorkingCopies.RemoveIfSent(copy, hash))
                return false;
            Copies.Remove(copy);
            return true;
        }

        /// <summary><c>bucket/key</c> for a worksheet in the working folder, else its path.</summary>
        private string WorksheetName(string? path) =>
            string.IsNullOrEmpty(path) ? string.Empty
            : Copies.Contains(path) && Path.GetRelativePath(Copies.Root, path).Replace('\\', '/').Split('/', 3) is [_, _, var name]
                ? name
                : path;

        [HttpPost("checkin")]
        public Task<IActionResult> Checkin([FromBody] CheckinRequest request) =>
            WithCopy(request.Bucket, request.Key, async target =>
            {
                var record = RequireRecord(target);
                var body = ReadIfPresent(target.Copy.Path)
                    ?? throw Refuse(409, "missing", "The working copy file is missing. Discard it, then check out again.");
                if (body.LongLength > MaxObjectBytes)
                    return TooLarge();
                if (record.Output)
                    return await UploadOutput(target, record, body);

                var keep = request.Keep;
                var hash = S3ChangeList.Hash(body);
                var server = await Meta(target);

                // An earlier attempt was stored, though its reply was lost
                var stored = server is not null && record.Sent.Any(s => IsContent(server, s));

                // A retry of that attempt, or nothing to send
                if (server is not null && IsContent(server, hash) || hash == record.Clean && !stored)
                {
                    if (!keep)
                    {
                        await Unlock(target);
                        return await Finish(target, record, server, hash, uploaded: false);
                    }
                    if (server is not null && IsContent(server, hash) && server.Sha256 != record.Sha256)
                    {
                        var retaken = await TakeLock(target);
                        if (IsContent(retaken.Info, hash))
                            return await Synced(target, record, retaken.Info, hash, uploaded: false);
                        if (!retaken.AlreadyHeld)
                            await TryUnlock(target);
                    }
                    return await Refusal(target, record)
                        ?? Ok(new { info = server, uploaded = false, kept = true, lockHeld = true, replaced = false, changed = false });
                }

                // It released the lock, then the copy was edited or reverted
                if (stored)
                {
                    var held = await TakeLock(target);
                    // Someone else may have uploaded since
                    if (record.Sent.Any(s => IsContent(held.Info, s)))
                        Copies.Save(target.Copy.RecordPath, record = Rebase(record, held.Info, record.Clean));
                    else if (!held.AlreadyHeld)
                        await TryUnlock(target);
                }

                if (await Refusal(target, record) is { } refused)
                    return refused;

                if (!record.Sent.Contains(hash))
                    Copies.Save(target.Copy.RecordPath, record = record with { Sent = [.. record.Sent, hash] });

                using var upload = target.Connection.CreateRequest(HttpMethod.Put, target.Route("objects"));
                upload.Content = new ByteArrayContent(body);
                upload.Headers.TryAddWithoutValidation("If-Match", $"\"{record.Sha256}\"");
                if (keep)
                    upload.Headers.TryAddWithoutValidation(KeepLockHeader, "true");
                using var response = await Send(target.Connection, upload);
                if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Locked
                    && await Refusal(target, record) is { } raced)
                    return raced;
                if (!response.IsSuccessStatusCode)
                    return await RelayError(response);

                var info = await response.Content.ReadFromJsonAsync<RemoteObject>(JsonOptions);
                if (info?.Sha256 is null)
                    return BadGateway($"The S3 server returned no version info. {Kept}");

                return keep
                    ? await Synced(target, record, info, hash, uploaded: true)
                    : await Finish(target, record, info, hash, uploaded: true);
            });

        private async Task<IActionResult> Finish(Target target, WorkingRecord record, RemoteObject? server,
            string sent, bool uploaded)
        {
            var removed = false;
            try
            {
                removed = S3WorkingCopies.RemoveIfSent(target.Copy, sent);
                if (removed)
                {
                    Copies.Remove(target.Copy);
                    // A #write may have landed just before the record was removed
                    removed = !System.IO.File.Exists(target.Copy.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sent already, so a retry only has to delete it
                FileLogger.LogWarning("S3 working copy not deleted", ex.Message);
            }
            provider.Invalidate(target.Bucket);

            var lockHeld = false;
            if (!removed && server?.Sha256 is not null)
            {
                // Edited while it was being sent, so the check-out goes on
                Copies.Save(target.Copy.RecordPath, Rebase(record, server, sent) with { Sent = [] });
                try
                {
                    await TakeLock(target);
                    lockHeld = true;
                }
                catch (Stop)
                {
                }
            }
            return Ok(new { info = server, uploaded, kept = !removed, lockHeld, replaced = false, changed = !removed });
        }

        /// <summary>Moves the base to the uploaded version and brings the file's footer up to date.</summary>
        private async Task<IActionResult> Synced(Target target, WorkingRecord record, RemoteObject info, string sent,
            bool uploaded)
        {
            var replaced = false;
            var clean = sent;
            try
            {
                var latest = await Fetch(target);
                var current = ReadIfPresent(target.Copy.Path);
                if (latest is not null && latest.Version.Hash == info.Sha256 && current is not null)
                {
                    var currentHash = S3ChangeList.Hash(current);
                    if (currentHash == sent)
                    {
                        replaced = currentHash != info.Sha256 && ReplaceIfUnchanged(target.Copy, sent, latest.Bytes);
                        if (replaced || currentHash == info.Sha256)
                            clean = info.Sha256!;
                    }
                    else
                    {
                        // Saved again while sending, so only the footer is updated
                        clean = info.Sha256!;
                        replaced = FileMetadata.IsWorksheet(target.Key)
                            && ReplaceIfUnchanged(target.Copy, currentHash, WithFooterOf(target.Key, current, latest.Bytes));
                    }
                }
                else if (current is not null && S3ChangeList.Hash(current) != sent)
                    clean = info.Sha256!;
            }
            catch (Exception ex) when (ex is Stop or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Uploaded already; the old footer is still accepted as a base
                FileLogger.LogWarning("S3 sync did not update the file", $"{target.Bucket}/{target.Key}: {ex.Message}");
            }

            Copies.Save(target.Copy.RecordPath, Rebase(record, info, clean) with { Sent = [] });
            provider.Invalidate(target.Bucket);
            var file = ReadIfPresent(target.Copy.Path);
            return Ok(new
            {
                info,
                uploaded,
                kept = true,
                lockHeld = true,
                replaced,
                changed = file is not null && S3ChangeList.Hash(file) != clean
            });
        }

        private static byte[] WithFooterOf(string key, byte[] file, byte[] stamped)
        {
            var info = FileMetadata.TryReadFileInfo(FileMetadata.DecodeText(stamped, key));
            var patch = info?.Select(p => (p.Key, Value: FileMetadata.GetString(info, p.Key)))
                .Where(p => p.Value is not null)
                .ToDictionary(p => p.Key, p => p.Value!);
            if (patch is not { Count: > 0 })
                return file;
            return FileMetadata.EncodeText(FileMetadata.WithFileInfo(FileMetadata.DecodeText(file, key), patch), key, file);
        }

        /// <summary>Replaces the file only if it still holds <paramref name="expected"/>, so no save is lost.</summary>
        private static bool ReplaceIfUnchanged(WorkingCopy copy, string expected, byte[] content)
        {
            var temp = S3WorkingCopies.Stage(copy.Path, content, _ => { });
            var aside = $"{Path.ChangeExtension(copy.RecordPath, null)}.{Guid.NewGuid():N}.aside";
            try
            {
                if (S3ChangeList.Hash(System.IO.File.ReadAllBytes(copy.Path)) != expected)
                    return false;
                System.IO.File.Replace(temp, copy.Path, aside);
                if (S3ChangeList.Hash(System.IO.File.ReadAllBytes(aside)) != expected)
                {
                    System.IO.File.Move(aside, copy.Path, overwrite: true);
                    return false;
                }
                System.IO.File.Delete(aside);
                return true;
            }
            finally
            {
                System.IO.File.Delete(temp);
            }
        }

        /// <summary>Uploads a pending output. No lock or hold on the copy outlasts it.</summary>
        private async Task<IActionResult> UploadOutput(Target target, WorkingRecord record, byte[] body)
        {
            var hash = S3ChangeList.Hash(body);
            var server = await Meta(target);
            if (server is not null && (IsContent(server, hash)
                || Path.GetExtension(target.Key).StartsWith(".xls", StringComparison.OrdinalIgnoreCase)
                && await Fetch(target) is { } same && S3WorkingCopies.SameOutput(target.Key, body, same.Bytes)))
            {
                if (record.TookLock)
                    await Unlock(target);
                return await Uploaded(target, server, hash, uploaded: false);
            }

            if (server is null && record.Sha256 is not null)
                throw Deleted(target, await LockOf(target));
            if (server is not null)
            {
                // An earlier attempt was stored, then the output was rewritten
                if (server.Sha256 != record.Sha256 && record.Sent.Any(s => IsContent(server, s)))
                    Copies.Save(target.Copy.RecordPath, record = Rebase(record, server, string.Empty));
                if (server.Sha256 is null || server.Sha256 != record.Sha256)
                {
                    var latest = await Fetch(target) ?? throw Deleted(target, null);
                    if (latest.Version.Hash != record.Sha256)
                        throw Outdated(target, latest.Version, await LockOf(target));
                }
            }

            var (held, ours) = server is null ? (null, false) : await TakeOutputLock(target, record);
            record = Copies.Read(target.Copy.RecordPath) ?? record;
            var sent = false;
            RemoteObject info;
            try
            {
                if (held is not null && held.Info.Sha256 != record.Sha256)
                    throw Outdated(target, (await Fetch(target) ?? throw Deleted(target, null)).Version, null);
                Copies.Save(target.Copy.RecordPath, record = record with { Sent = [.. record.Sent, hash] });

                using var upload = target.Connection.CreateRequest(HttpMethod.Put, target.Route("objects"));
                upload.Content = new ByteArrayContent(body);
                if (held is null)
                    upload.Headers.TryAddWithoutValidation("If-None-Match", "*");
                else
                {
                    upload.Headers.TryAddWithoutValidation("If-Match", $"\"{record.Sha256}\"");
                    // A check-out elsewhere keeps its lock
                    if (!ours)
                        upload.Headers.TryAddWithoutValidation(KeepLockHeader, "true");
                }

                // Let go, so a recalculation can rewrite the output meanwhile
                target.Gate.Dispose();
                using var response = await Send(target.Connection, upload);
                if (response.StatusCode == HttpStatusCode.Conflict && await Fetch(target) is { } raced)
                    throw Outdated(target, raced.Version, await LockOf(target));
                if (response.StatusCode == HttpStatusCode.Locked && await LockOf(target) is { Own: false } holder)
                    throw Refuse(423, "locked", $"'{target.Key}' is checked out by {holder.LockedBy}. {Kept}", holder);
                if (!response.IsSuccessStatusCode)
                    return await RelayError(response);
                var reply = await response.Content.ReadFromJsonAsync<RemoteObject>(JsonOptions);
                if (reply?.Sha256 is null)
                    return BadGateway($"The S3 server returned no version info. {Kept}");
                (info, sent) = (reply, true);
            }
            finally
            {
                if (!sent && ours && await TryUnlock(target) && await target.Gate.Acquire())
                    SetTookLock(target, false);
            }

            if (!await target.Gate.Acquire())
                return Ok(new { info, uploaded = true, kept = true, lockHeld = false, replaced = false, changed = true });
            return await Uploaded(target, info, hash, uploaded: true);
        }

        /// <summary>
        /// Takes the lock for one upload. It is noted first, so a retry after a crash or a lost
        /// connection knows the lock is not a check-out elsewhere.
        /// </summary>
        private async Task<(LockReply Held, bool Ours)> TakeOutputLock(Target target, WorkingRecord record)
        {
            SetTookLock(target, true);
            LockReply held;
            try
            {
                held = await TakeLock(target);
            }
            catch (Stop stop) when (!record.TookLock && stop.Result is not ObjectResult { StatusCode: 502 })
            {
                SetTookLock(target, false);
                throw;
            }
            var ours = !held.AlreadyHeld || record.TookLock;
            if (!ours)
                SetTookLock(target, false);
            return (held, ours);
        }

        private void SetTookLock(Target target, bool value)
        {
            if (Copies.Read(target.Copy.RecordPath) is { Output: true } record && record.TookLock != value)
                Copies.Save(target.Copy.RecordPath, record with { TookLock = value });
        }

        private async Task<IActionResult> Uploaded(Target target, RemoteObject server, string sent, bool uploaded)
        {
            var kept = false;
            if (Copies.Read(target.Copy.RecordPath) is { Output: true } current)
            {
                if (S3WorkingCopies.RemoveIfSent(target.Copy, sent))
                    Copies.Remove(target.Copy);
                else
                {
                    Copies.Save(target.Copy.RecordPath, Rebase(current, server, string.Empty) with { Sent = [], TookLock = false });
                    kept = true;
                }
            }
            // So an identical recalculation is recognized
            await Task.Run(() => provider.Refresh(target.Bucket));
            return Ok(new { info = server, uploaded, kept, lockHeld = false, replaced = false, changed = kept });
        }

        [HttpPost("resolve")]
        public Task<IActionResult> Resolve([FromBody] ResolveRequest request) =>
            WithCopy(request.Bucket, request.Key, async target =>
            {
                if (request.Choice is not ("mine" or "theirs" or "both"))
                    return BadRequest(new { error = "choice is mine, theirs, or both." });
                var record = RequireRecord(target);

                var server = await Fetch(target) ?? throw Deleted(target, null);
                var holder = await LockOf(target);
                if (server.Version.Hash != request.ServerHash)
                    throw Outdated(target, server.Version, holder);

                var file = ReadIfPresent(target.Copy.Path);
                if (record is { Output: true, TookLock: true } && request.Choice != "mine")
                    await Unlock(target);
                if (record.Output)
                    return ResolveOutput(target, record, request, server, file);
                string? saved = null;
                var overwritten = false;
                try
                {
                    if (request.Choice == "both")
                    {
                        saved = SaveAs(target, request.KeepAs, file);
                        if (holder is { Own: false })
                            return Ok(new { path = target.Copy.Path, savedAs = saved, replaced = false, lockHeld = false, holder.LockedBy, holder.LockedAt });
                    }

                    var held = await TakeLock(target);
                    if (held.Info.Sha256 != request.ServerHash)
                    {
                        var latest = await Fetch(target) ?? throw Deleted(target, null);
                        if (!held.AlreadyHeld)
                            await TryUnlock(target);
                        throw Outdated(target, latest.Version, null);
                    }

                    var replaced = request.Choice != "mine";
                    if (replaced)
                    {
                        if (request.Choice == "both" && !SameContent(file, ReadIfPresent(target.Copy.Path)))
                            throw Refuse(409, "changed", "The working copy changed while it was being saved. Try again.");
                        S3WorkingCopies.Write(target.Copy.Path, server.Bytes);
                        overwritten = true;
                    }
                    record = record with
                    {
                        Sha256 = server.Version.Hash,
                        VersionId = server.Version.VersionId,
                        Version = server.Version.Version,
                        Clean = server.Version.Hash,
                        Sent = []
                    };
                    Copies.Save(target.Copy.RecordPath, record);
                    provider.Invalidate(target.Bucket);
                    return Ok(new
                    {
                        path = target.Copy.Path,
                        savedAs = saved,
                        replaced,
                        lockHeld = true,
                        baseVersionId = record.VersionId,
                        baseVersion = record.Version
                    });
                }
                catch when (saved is not null && !overwritten)
                {
                    // Written by this request, and the copy still holds the content
                    System.IO.File.Delete(saved);
                    throw;
                }
            });

        /// <summary>An output holds no lock: "mine" moves its base, and the others drop it.</summary>
        private IActionResult ResolveOutput(Target target, WorkingRecord record, ResolveRequest request,
            Download server, byte[]? file)
        {
            var saved = request.Choice == "both" ? SaveAs(target, request.KeepAs, file) : null;
            if (request.Choice == "mine")
            {
                Copies.Save(target.Copy.RecordPath, record with
                {
                    Sha256 = server.Version.Hash,
                    VersionId = server.Version.VersionId,
                    Version = server.Version.Version,
                    Sent = []
                });
                return Ok(new
                {
                    path = target.Copy.Path,
                    savedAs = saved,
                    replaced = false,
                    lockHeld = false,
                    baseVersionId = server.Version.VersionId,
                    baseVersion = server.Version.Version
                });
            }

            if (file is not null && !S3WorkingCopies.RemoveIfSent(target.Copy, S3ChangeList.Hash(file)))
                throw Refuse(409, "changed", "The output was rewritten meanwhile. Try again.");
            Copies.Remove(target.Copy);
            return Ok(new { path = target.Copy.Path, savedAs = saved, replaced = false, lockHeld = false });
        }

        /// <summary>
        /// Saves the latest version, or the one with this id, to a new local file. A worksheet keeps its ids,
        /// which show what a new module version is based on.
        /// </summary>
        [HttpPost("copy")]
        public async Task<IActionResult> Copy([FromBody] CopyRequest request)
        {
            if (session.Current is not { } connection)
                return NotSignedIn();
            var key = (request.Key ?? string.Empty).Replace('\\', '/').Trim('/').Normalize();
            if (!PathRoots.IsValidBucketName(request.Bucket) || key.Length == 0 || !S3Session.HasNoDotSegments(key))
                return BadRequest(new { error = "Invalid bucket or key." });

            try
            {
                var path = NewFilePath(request.Path, key);
                using var response = await Send(connection, HttpMethod.Get, $"buckets/{Uri.EscapeDataString(request.Bucket)}/"
                    + (request.Id is { } id ? $"ids/{id}/content" : $"objects/{S3Session.EscapeKey(key)}"));
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return Refuse(409, "deleted", $"'{key}' no longer exists on the server.").Result;
                if (!response.IsSuccessStatusCode)
                    return await RelayError(response);
                var bytes = await response.Content.ReadAsByteArrayAsync();
                if (!response.Headers.TryGetValues("X-Calcpad-Sha256", out var hash) || !S3ChangeList.Matches(hash.First(), bytes))
                    return Refuse(502, "unreachable", "The download was damaged.").Result;
                S3WorkingCopies.Write(path, bytes, overwrite: false);
                return Ok(new { path });
            }
            catch (Stop stop)
            {
                return stop.Result;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return StatusCode(500, new { error = ex.Message, code = "io" });
            }
        }

        [HttpPost("discard")]
        public Task<IActionResult> Discard([FromBody] DiscardRequest request) =>
            WithCopy(request.Bucket, request.Key, async target =>
            {
                var record = RequireRecord(target);
                var file = ReadIfPresent(target.Copy.Path);
                var fileHash = file is null ? null : S3ChangeList.Hash(file);
                var changed = file is not null && (record.Output || IsChanged(record, fileHash!));
                if (changed && request.KeepAs is null && !request.Force)
                    throw Refuse(409, "changed", "The working copy has changes. Save them elsewhere or force the discard.");

                var saved = request.KeepAs is null ? null : SaveAs(target, request.KeepAs, file);
                try
                {
                    if (!record.Output || record.TookLock)
                        await Unlock(target);
                }
                catch (Stop)
                {
                    if (saved is not null)
                        System.IO.File.Delete(saved);
                    if (session.Current != target.Connection)
                        throw;
                    throw Refuse(502, "unreachable", $"The lock could not be released, because the S3 server can't be reached. {Kept}");
                }

                var removed = true;
                if (file is not null && (!request.Force || saved is not null))
                    removed = S3WorkingCopies.RemoveIfSent(target.Copy, fileHash!);
                else if (file is not null)
                    System.IO.File.Delete(target.Copy.Path);
                if (removed)
                    Copies.Remove(target.Copy);
                provider.Invalidate(target.Bucket);
                return Ok(new { discarded = removed, savedAs = saved });
            });

        /// <summary>Why the copy can't be checked in as it stands, or null.</summary>
        private async Task<IActionResult?> Refusal(Target target, WorkingRecord record)
        {
            var holder = await LockOf(target);
            var server = await Meta(target);
            if (server is null)
                return Deleted(target, holder).Result;
            if (server.Sha256 != record.Sha256)
            {
                var latest = await Fetch(target);
                if (latest is null)
                    return Deleted(target, holder).Result;
                // Meta has no hash for an object still being hashed
                if (latest.Version.Hash != record.Sha256)
                    return Outdated(target, latest.Version, holder).Result;
            }
            if (holder is { Own: false })
                return Refuse(423, "locked", $"'{target.Key}' is checked out by {holder.LockedBy}. {Kept}", holder).Result;
            if (holder is not null)
                return null;
            return await CanWrite(target)
                ? Refuse(423, "not_checked_out", $"The lock on '{target.Key}' was released. Check it out again before checking in. {Kept}").Result
                : NoAccess(target).Result;
        }

        private async Task<bool> CanWrite(Target target)
        {
            using var response = await Send(target.Connection, HttpMethod.Get, "buckets");
            if (!response.IsSuccessStatusCode)
                throw new Stop(await RelayError(response));
            var buckets = await response.Content.ReadFromJsonAsync<List<BucketRole>>(JsonOptions);
            return buckets?.Any(b => b.Name == target.Bucket && b.Access is "Contributor" or "Admin") == true;
        }

        private Stop NoAccess(Target target) =>
            Refuse(403, "forbidden", $"You don't have write access to '{target.Bucket}'. {Kept}");

        private Stop Refuse(int status, string code, string error, LockState? holder = null, ServerVersion? server = null) =>
            new(StatusCode(status, new
            {
                error,
                code,
                lockedBy = holder is { Own: false } ? holder.LockedBy : null,
                lockedAt = holder is { Own: false } ? holder.LockedAt : null,
                server
            }));

        private Stop Outdated(Target target, ServerVersion server, LockState? holder) =>
            Refuse(409, "outdated", $"'{target.Key}' has a newer version on the server. {Kept}", holder, server);

        private Stop Gone(Target target) =>
            Refuse(409, "deleted", $"'{target.Key}' no longer exists on the server.");

        private Stop Deleted(Target target, LockState? holder) =>
            Refuse(409, "deleted", $"'{target.Key}' no longer exists on the server. {Kept}", holder);

        private async Task<IActionResult> WithCopy(string bucket, string key, Func<Target, Task<IActionResult>> action)
        {
            if (session.Current is not { } connection)
                return NotSignedIn();
            key = (key ?? string.Empty).Replace('\\', '/').Trim('/').Normalize();
            if (Copies.Locate(connection, bucket ?? string.Empty, key) is not { } copy)
                return BadRequest(new { error = "Invalid bucket or key." });

            try
            {
                using var gate = new Gate(Copies, copy);
                if (!await gate.Acquire())
                    return Refuse(409, "busy", "The working copy is in use by another window or app. Try again.").Result;
                S3WorkingCopies.Recover(copy);
                return await action(new(connection, bucket!, key, copy, gate));
            }
            catch (Stop stop)
            {
                return stop.Result;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                FileLogger.LogWarning("S3 working copy operation failed", $"{bucket}/{key}: {ex.Message}");
                return StatusCode(500, new { error = $"{ex.Message} {Kept}", code = "io" });
            }
        }

        private WorkingRecord RequireRecord(Target target) =>
            Copies.Read(target.Copy.RecordPath) is { } record && record.Key == target.Key
                ? record
                : throw Refuse(404, "no_copy", $"'{target.Key}' is not checked out here.");

        private static bool SameContent(byte[]? a, byte[]? b) =>
            a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

        private static byte[]? ReadIfPresent(string path) =>
            System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;

        private static bool IsContent(RemoteObject server, string hash) =>
            hash == server.Sha256 || hash == server.UploadSha256;

        /// <summary>After an unconfirmed send, even the original content may differ from the server.</summary>
        private static bool IsChanged(WorkingRecord record, string hash) =>
            hash != record.Clean || record.Sent.Count > 0;

        private static WorkingRecord Rebase(WorkingRecord record, RemoteObject server, string clean) =>
            record with { Sha256 = server.Sha256!, VersionId = server.Id, Version = server.Version, Clean = clean };

        /// <summary>Saves the user's version as a new local file, which worksheets get new ids for.</summary>
        private string SaveAs(Target target, string? keepAs, byte[]? file)
        {
            var path = NewFilePath(keepAs, target.Key);
            var bytes = file ?? throw Refuse(409, "missing", "The working copy file is missing.");
            if (FileMetadata.IsWorksheet(target.Key))
            {
                var stamped = FileMetadata.WithFileInfo(FileMetadata.DecodeText(file, target.Key), new Dictionary<string, string>
                {
                    [FileMetadata.BaseIdKey] = Guid.NewGuid().ToString(),
                    [FileMetadata.IdKey] = Guid.NewGuid().ToString(),
                    [FileMetadata.VersionKey] = "1"
                });
                bytes = FileMetadata.EncodeText(stamped, path, file);
            }

            S3WorkingCopies.Write(path, bytes, overwrite: false);
            if (!SameContent(bytes, ReadIfPresent(path)))
                throw new IOException($"'{path}' could not be verified.");
            return path;
        }

        /// <summary>A path outside the S3 folders where nothing exists yet, with the extension of <paramref name="key"/>.</summary>
        private string NewFilePath(string? keepAs, string key)
        {
            if (keepAs is null || !Path.IsPathFullyQualified(keepAs))
                throw Refuse(400, "bad_path", "The file needs a full path.");
            var path = Path.GetFullPath(keepAs);
            if (Copies.Contains(path)
                || path.StartsWith(provider.CacheBase + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw Refuse(400, "bad_path", "Choose a folder outside the S3 folders.");
            var extension = Path.GetExtension(key);
            if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw Refuse(400, "bad_path", $"The file name must end in '{extension}'.");
            if (System.IO.File.Exists(path) || Directory.Exists(path))
                throw Refuse(409, "exists", $"'{path}' already exists.");
            return path;
        }

        /// <summary>The S3 server's answer; an unreachable server ends the action.</summary>
        private async Task<HttpResponseMessage> Send(S3Session.Connection connection, HttpRequestMessage request)
        {
            HttpResponseMessage response;
            try
            {
                // An upload is answered only once it is stored
                var silence = request.Content is null ? S3Session.ActionAnswerWithin : S3Session.SlowAnswerWithin;
                response = await S3Session.SendAsync(request, silence, HttpCompletionOption.ResponseHeadersRead);
                await S3Session.BufferAsync(response);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                throw Refuse(502, "unreachable", $"Could not reach the S3 server: {ex.Message} {Kept}");
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                session.Expire(connection);
                response.Dispose();
                throw new Stop(NotSignedIn());
            }
            if ((int)response.StatusCode >= 500)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw Refuse(502, "unreachable", $"The S3 server failed with status {status}. {Kept}");
            }
            connection.Reached();
            return response;
        }

        private async Task<HttpResponseMessage> Send(S3Session.Connection connection, HttpMethod method, string path)
        {
            using var request = connection.CreateRequest(method, path);
            return await Send(connection, request);
        }

        private async Task<LockReply> TakeLock(Target target)
        {
            using var response = await Send(target.Connection, HttpMethod.Put, target.Route("locks"));
            if (response.StatusCode == HttpStatusCode.Locked)
            {
                var held = await response.Content.ReadFromJsonAsync<LockState>(JsonOptions);
                throw Refuse(423, "locked", $"'{target.Key}' is checked out by {held!.LockedBy}.", held with { Own = false });
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw Gone(target);
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw NoAccess(target);
            if (!response.IsSuccessStatusCode)
                throw new Stop(await RelayError(response));
            provider.Invalidate(target.Bucket);
            return await response.Content.ReadFromJsonAsync<LockReply>(JsonOptions)
                ?? throw new JsonException("The S3 server returned no lock.");
        }

        /// <summary>Releases this user's lock. A file or bucket that is gone or closed off has none to release.</summary>
        private async Task Unlock(Target target)
        {
            using var response = await Send(target.Connection, HttpMethod.Delete, target.Route("locks") + "?own=true");
            if (!response.IsSuccessStatusCode && response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Forbidden))
                throw new Stop(await RelayError(response));
        }

        private async Task<bool> TryUnlock(Target target)
        {
            try
            {
                await Unlock(target);
                return true;
            }
            catch (Stop)
            {
                return false;
            }
        }

        /// <summary>Null when the bucket can't be read.</summary>
        private async Task<List<LockState>?> Locks(S3Session.Connection connection, string bucket)
        {
            using var response = await Send(connection, HttpMethod.Get, $"buckets/{Uri.EscapeDataString(bucket)}/locks");
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<List<LockState>>(JsonOptions)
                : null;
        }

        private async Task<LockState?> LockOf(Target target) =>
            (await Locks(target.Connection, target.Bucket))?.FirstOrDefault(l => l.Key == target.Key);

        private async Task<RemoteObject?> Meta(Target target)
        {
            using var response = await Send(target.Connection, HttpMethod.Get, target.Route("meta"));
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw NoAccess(target);
            if (!response.IsSuccessStatusCode)
                throw new Stop(await RelayError(response));
            return await response.Content.ReadFromJsonAsync<RemoteObject>(JsonOptions);
        }

        /// <summary>The latest version and its content, or null when there is none.</summary>
        private async Task<Download?> Fetch(Target target)
        {
            using var response = await Send(target.Connection, HttpMethod.Get, target.Route("objects"));
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw NoAccess(target);
            if (!response.IsSuccessStatusCode)
                throw new Stop(await RelayError(response));

            var bytes = await response.Content.ReadAsByteArrayAsync();
            string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
            if (Header("X-Calcpad-Key") is null || !S3ChangeList.Matches(Header("X-Calcpad-Sha256")!, bytes))
                throw Refuse(502, "unreachable", $"The download was damaged. {Kept}");

            var id = Header("X-Calcpad-Id") is { Length: > 0 } value ? value : null;
            var meta = await Meta(target);
            var same = meta?.Id == id;
            _ = int.TryParse(Header("X-Calcpad-Version"), out var version);
            return new(new(S3ChangeList.Hash(bytes), id, version, same ? meta?.UpdatedBy : null,
                same ? meta?.UpdatedAt : null, TextOf(target.Key, bytes)), bytes);
        }

        /// <summary>Text for a diff; null for binary data files.</summary>
        private static string? TextOf(string key, byte[] bytes)
        {
            var extension = Path.GetExtension(key).ToLowerInvariant();
            if (!FileMetadata.IsWorksheet(key) && extension is not (".csv" or ".txt"))
                return null;
            try
            {
                // A byte order mark would show as a difference
                return FileMetadata.DecodeText(bytes, key).TrimStart('\uFEFF');
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
    }
}
