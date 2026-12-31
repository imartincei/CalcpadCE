using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;

namespace Calcpad.Tests;

/// <summary>A single-bucket in-memory store.</summary>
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

    public int Lists;
    public int Heads;
    /// <summary>Content reads per key.</summary>
    public ConcurrentDictionary<string, int> Reads { get; } = new();
    /// <summary>Runs before a read or a listing answers.</summary>
    public Func<string, Task> BeforeRead { get; set; }
    public Func<Task> BeforeList { get; set; }

    /// <summary>As a client writing straight to Garage would.</summary>
    public void PutDirect(string key, string text, params (string Name, string Value)[] metadata) =>
        Objects[key] = new Entry(Encoding.UTF8.GetBytes(text), metadata.ToDictionary(m => m.Name, m => m.Value))
        { ContentType = "text/x-direct" };

    public Task CreateBucketAsync(string bucket, CancellationToken ct = default) => Task.CompletedTask;

    public Task DeleteBucketAsync(string bucket, CancellationToken ct = default) => Objects.IsEmpty
        ? Task.CompletedTask
        : Task.FromException(new AmazonS3Exception("not empty") { ErrorCode = "BucketNotEmpty" });

    public async Task<IReadOnlyList<ListedObject>> ListAsync(string bucket, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Lists);
        var listed = Objects.Select(o => new ListedObject(o.Key, o.Value.Body.Length, o.Value.ETag, o.Value.Modified)).ToList();
        if (BeforeList is { } wait)
            await wait();
        return listed;
    }

    public Task<StoredObject> HeadAsync(string bucket, string key, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Heads);
        return Task.FromResult(Objects.TryGetValue(key, out var e)
            ? new StoredObject(key, e.Body.Length, e.Meta, e.ETag) : null);
    }

    public async Task<ObjectStream> OpenReadAsync(string bucket, string key, CancellationToken ct = default)
    {
        Reads.AddOrUpdate(key, 1, (_, n) => n + 1);
        if (!Objects.TryGetValue(key, out var e))
            return null;
        if (BeforeRead is { } wait)
            await wait(key);
        return new ObjectStream(new MemoryStream(e.Body), e.Body.Length, e.ETag);
    }

    public Task PutAsync(string bucket, string key, byte[] body, string contentType, IReadOnlyDictionary<string, string> metadata, CancellationToken ct = default)
    {
        Objects[key] = new Entry(body, new Dictionary<string, string>(metadata)) { ContentType = contentType };
        return Task.CompletedTask;
    }

    public Task CopyAsync(string bucket, string sourceKey, string destinationKey, CancellationToken ct = default)
    {
        Objects[destinationKey] = Objects[sourceKey] with { Modified = Now() };
        return Task.CompletedTask;
    }

    public Task<bool> AddMetadataAsync(string bucket, string key, IReadOnlyDictionary<string, string> add, string etag, CancellationToken ct = default)
    {
        if (!Objects.TryGetValue(key, out var e) || e.ETag != etag)
            return Task.FromResult(false);
        var meta = new Dictionary<string, string>(e.Meta);
        foreach (var (name, value) in add)
            meta[name] = value;
        Objects[key] = e with { Meta = meta, Modified = Now() };
        return Task.FromResult(true);
    }

    public Task DeleteAsync(string bucket, string key, CancellationToken ct = default)
    {
        Objects.TryRemove(key, out _);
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
