using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Calcpad.S3Server.Services
{
    public class S3Options
    {
        public string ServiceURL { get; set; } = "http://localhost:3900";
        public string Region { get; set; } = "garage";
        public string AccessKey { get; set; } = string.Empty;
        public string SecretKey { get; set; } = string.Empty;
        public bool ForcePathStyle { get; set; } = true;
    }

    public sealed class S3ObjectStore : IObjectStore, IDisposable
    {
        private const string MetaPrefix = "x-amz-meta-";
        private readonly AmazonS3Client _s3;

        public S3ObjectStore(S3Options options)
        {
            _s3 = new AmazonS3Client(
                new BasicAWSCredentials(options.AccessKey, options.SecretKey),
                new AmazonS3Config
                {
                    ServiceURL = options.ServiceURL,
                    AuthenticationRegion = options.Region,
                    ForcePathStyle = options.ForcePathStyle,
                    // Only send checksums when an operation requires them.
                    RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                    ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
                });
        }

        public Task CreateBucketAsync(string bucket, CancellationToken ct = default) =>
            _s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket }, ct);

        public Task DeleteBucketAsync(string bucket, CancellationToken ct = default) =>
            _s3.DeleteBucketAsync(bucket, ct);

        public async Task<IReadOnlyList<ListedObject>> ListAsync(string bucket, CancellationToken ct = default)
        {
            var listed = new List<ListedObject>();
            var request = new ListObjectsV2Request { BucketName = bucket };
            ListObjectsV2Response response;
            do
            {
                response = await _s3.ListObjectsV2Async(request, ct);
                if (response.S3Objects is { } objects)
                    listed.AddRange(objects.Select(o => new ListedObject(
                        o.Key, o.Size, o.ETag ?? string.Empty, o.LastModified)));
                request.ContinuationToken = response.NextContinuationToken;
            } while (response.IsTruncated == true);
            return listed;
        }

        public async Task<StoredObject?> HeadAsync(string bucket, string key, CancellationToken ct = default)
        {
            try
            {
                var response = await _s3.GetObjectMetadataAsync(bucket, key, ct);
                return new StoredObject(key, response.ContentLength, ReadMetadata(response.Metadata), response.ETag ?? string.Empty);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        public async Task<ObjectStream?> OpenReadAsync(string bucket, string key, CancellationToken ct = default)
        {
            try
            {
                // Disposing the stream releases the response.
                var response = await _s3.GetObjectAsync(bucket, key, ct);
                return new ObjectStream(response.ResponseStream, response.ContentLength, response.ETag ?? string.Empty);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        public async Task<bool> AddMetadataAsync(string bucket, string key, IReadOnlyDictionary<string, string> add,
            string etag, CancellationToken ct = default)
        {
            try
            {
                var head = await _s3.GetObjectMetadataAsync(bucket, key, ct);
                if (head.ETag != etag)
                    return false;

                // Replacing metadata drops whatever is not sent again.
                var request = new CopyObjectRequest
                {
                    SourceBucket = bucket,
                    SourceKey = key,
                    DestinationBucket = bucket,
                    DestinationKey = key,
                    MetadataDirective = S3MetadataDirective.REPLACE,
                    ETagToMatch = etag,
                    ContentType = head.Headers.ContentType
                };
                request.Headers.CacheControl = head.Headers.CacheControl;
                request.Headers.ContentDisposition = head.Headers.ContentDisposition;
                request.Headers.ContentEncoding = head.Headers.ContentEncoding;
                if (head.ExpiresString is { Length: > 0 } expires)
                    request.Headers["Expires"] = expires;
                foreach (var (existing, current) in ReadMetadata(head.Metadata))
                    request.Metadata[existing] = current;
                foreach (var (name, value) in add)
                    request.Metadata[name] = value;
                await _s3.CopyObjectAsync(request, ct);
                return true;
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
            {
                return false;
            }
        }

        public async Task PutAsync(string bucket, string key, byte[] body, string contentType,
            IReadOnlyDictionary<string, string> metadata, CancellationToken ct = default)
        {
            var request = new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = new MemoryStream(body),
                ContentType = contentType
            };
            foreach (var (name, value) in metadata)
                request.Metadata[name] = value;
            await _s3.PutObjectAsync(request, ct);
        }

        public Task CopyAsync(string bucket, string sourceKey, string destinationKey, CancellationToken ct = default) =>
            _s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = sourceKey,
                DestinationBucket = bucket,
                DestinationKey = destinationKey,
                MetadataDirective = S3MetadataDirective.COPY
            }, ct);

        public Task DeleteAsync(string bucket, string key, CancellationToken ct = default) =>
            _s3.DeleteObjectAsync(bucket, key, ct);

        private static Dictionary<string, string> ReadMetadata(MetadataCollection metadata)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in metadata.Keys)
            {
                var key = name.StartsWith(MetaPrefix, StringComparison.OrdinalIgnoreCase) ? name[MetaPrefix.Length..] : name;
                result[key] = metadata[name];
            }
            return result;
        }

        public void Dispose() => _s3.Dispose();
    }
}
