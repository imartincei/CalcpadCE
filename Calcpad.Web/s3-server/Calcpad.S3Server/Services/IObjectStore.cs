namespace Calcpad.S3Server.Services
{
    public record StoredObject(string Key, long Size, IReadOnlyDictionary<string, string> Metadata, string ETag = "");

    public record ListedObject(string Key, long Size, string ETag, DateTime LastModified);

    public sealed record ObjectStream(Stream Content, long Length, string ETag) : IDisposable
    {
        public void Dispose() => Content.Dispose();
    }

    /// <summary>The S3 calls the server makes, so the versioning logic can be tested without Garage.</summary>
    public interface IObjectStore
    {
        Task CreateBucketAsync(string bucket, CancellationToken ct = default);
        Task DeleteBucketAsync(string bucket, CancellationToken ct = default);
        Task<IReadOnlyList<ListedObject>> ListAsync(string bucket, CancellationToken ct = default);
        Task<StoredObject?> HeadAsync(string bucket, string key, CancellationToken ct = default);
        Task<ObjectStream?> OpenReadAsync(string bucket, string key, CancellationToken ct = default);
        Task PutAsync(string bucket, string key, byte[] body, string contentType, IReadOnlyDictionary<string, string> metadata, CancellationToken ct = default);
        Task CopyAsync(string bucket, string sourceKey, string destinationKey, CancellationToken ct = default);
        /// <summary>Adds metadata without touching the content; false when the object no longer has <paramref name="etag"/>.</summary>
        Task<bool> AddMetadataAsync(string bucket, string key, IReadOnlyDictionary<string, string> add, string etag, CancellationToken ct = default);
        Task DeleteAsync(string bucket, string key, CancellationToken ct = default);
    }
}
