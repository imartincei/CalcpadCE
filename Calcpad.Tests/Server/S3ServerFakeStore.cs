using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;

namespace Calcpad.Tests;

/// <summary>An in-memory store with one shared bucket, and personal ones.</summary>
internal sealed class FakeS3Store : IObjectStore
{
    public sealed record Entry(byte[] Body, Dictionary<string, string> Meta)
    {
        public string ContentType { get; init; } = "application/octet-stream";
        public DateTime Modified { get; init; } = Now();
        public string ETag => Convert.ToHexStringLower(MD5.HashData(Body));
    }

    private static long _ticks = DateTime.UtcNow.Ticks;
    private static DateTime Now() => new(Interlocked.Increment(ref _ticks), DateTimeKind.Utc);

    public ConcurrentDictionary<string, Entry> Objects { get; } = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Entry>> _personal = new();

    public ConcurrentDictionary<string, Entry> In(string bucket) =>
        bucket.StartsWith("user-", StringComparison.Ordinal) ? _personal.GetOrAdd(bucket, _ => new()) : Objects;

    public int Lists;
    public int Heads;
    /// <summary>Content reads per key.</summary>
    public ConcurrentDictionary<string, int> Reads { get; } = new();
    /// <summary>Runs before a read or a listing answers.</summary>
    public Func<string, Task> BeforeRead { get; set; }
    public Func<Task> BeforeList { get; set; }
    /// <summary>Uploads to fail.</summary>
    public Func<string, bool> FailPut { get; set; }

    /// <summary>As a client writing straight to Garage would.</summary>
    public void PutDirect(string key, string text, params (string Name, string Value)[] metadata) =>
        Objects[key] = new Entry(Encoding.UTF8.GetBytes(text), metadata.ToDictionary(m => m.Name, m => m.Value))
        { ContentType = "text/x-direct" };

    public Task CreateBucketAsync(string bucket, CancellationToken ct = default) => Task.CompletedTask;

    public Task DeleteBucketAsync(string bucket, CancellationToken ct = default) => In(bucket).IsEmpty
        ? Task.CompletedTask
        : Task.FromException(new AmazonS3Exception("not empty") { ErrorCode = "BucketNotEmpty" });

    public async Task<IReadOnlyList<ListedObject>> ListAsync(string bucket, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Lists);
        var listed = In(bucket).Select(o => new ListedObject(o.Key, o.Value.Body.Length, o.Value.ETag, o.Value.Modified)).ToList();
        if (BeforeList is { } wait)
            await wait();
        return listed;
    }

    public Task<StoredObject> HeadAsync(string bucket, string key, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Heads);
        return Task.FromResult(In(bucket).TryGetValue(key, out var e)
            ? new StoredObject(key, e.Body.Length, e.Meta, e.ETag) : null);
    }

    public async Task<ObjectStream> OpenReadAsync(string bucket, string key, CancellationToken ct = default)
    {
        Reads.AddOrUpdate(key, 1, (_, n) => n + 1);
        if (!In(bucket).TryGetValue(key, out var e))
            return null;
        if (BeforeRead is { } wait)
            await wait(key);
        return new ObjectStream(new MemoryStream(e.Body), e.Body.Length, e.ETag);
    }

    public Task PutAsync(string bucket, string key, byte[] body, string contentType, IReadOnlyDictionary<string, string> metadata, CancellationToken ct = default)
    {
        if (FailPut?.Invoke(key) == true)
            return Task.FromException(new IOException("The store failed."));
        In(bucket)[key] = new Entry(body, new Dictionary<string, string>(metadata)) { ContentType = contentType };
        return Task.CompletedTask;
    }

    public Task CopyAsync(string bucket, string sourceKey, string destinationKey, CancellationToken ct = default)
    {
        In(bucket)[destinationKey] = In(bucket)[sourceKey] with { Modified = Now() };
        return Task.CompletedTask;
    }

    public Task<bool> AddMetadataAsync(string bucket, string key, IReadOnlyDictionary<string, string> add, string etag, CancellationToken ct = default)
    {
        if (!In(bucket).TryGetValue(key, out var e) || e.ETag != etag)
            return Task.FromResult(false);
        var meta = new Dictionary<string, string>(e.Meta);
        foreach (var (name, value) in add)
            meta[name] = value;
        In(bucket)[key] = e with { Meta = meta, Modified = Now() };
        return Task.FromResult(true);
    }

    public Task DeleteAsync(string bucket, string key, CancellationToken ct = default)
    {
        In(bucket).TryRemove(key, out _);
        return Task.CompletedTask;
    }
}

internal sealed class FakeLockStore : ILockStore
{
    private readonly ConcurrentDictionary<(string, string), ObjectLock> _locks = new();

    public Task<ObjectLock> FindAsync(string bucket, string key) => Task.FromResult(_locks.GetValueOrDefault((bucket, key)));

    public Task<IReadOnlyList<ObjectLock>> ListAsync(string bucket) =>
        Task.FromResult<IReadOnlyList<ObjectLock>>([.. _locks.Values.Where(l => l.BucketName == bucket)]);

    public Task AddAsync(ObjectLock held) => _locks.TryAdd((held.BucketName, held.Key), held)
        ? Task.CompletedTask
        : Task.FromException(new InvalidOperationException("already locked"));

    public Task RemoveAsync(string bucket, string key)
    {
        _locks.TryRemove((bucket, key), out _);
        return Task.CompletedTask;
    }
}

internal sealed class FakeModuleStore : IModuleStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ModuleVersion>> _known = new();

    private ConcurrentDictionary<string, ModuleVersion> In(string bucket) => _known.GetOrAdd(bucket, _ => new());

    public Task<IReadOnlyDictionary<string, ModuleVersion>> ListAsync(string bucket) =>
        Task.FromResult<IReadOnlyDictionary<string, ModuleVersion>>(In(bucket));

    public Task SaveAsync(ModuleVersion version)
    {
        In(version.BucketName)[version.StorageKey] = version;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string bucket, string storageKey)
    {
        In(bucket).TryRemove(storageKey, out _);
        return Task.CompletedTask;
    }

    public Task RemoveBucketAsync(string bucket)
    {
        _known.TryRemove(bucket, out _);
        return Task.CompletedTask;
    }
}
