using Amazon.S3;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;

namespace Calcpad.S3Server.Services
{
    /// <summary>Gives each user a bucket of their own.</summary>
    public class PersonalBuckets(S3ServerDbContext db, IObjectStore store, ILogger<PersonalBuckets> logger)
    {
        private const int MaxNames = 20;
        private static readonly SemaphoreSlim Creating = new(1, 1);

        /// <summary>Creates the user's bucket if there is none. A failure is retried at the next call.</summary>
        public async Task EnsureAsync(string? userId, CancellationToken ct = default)
        {
            if (await db.Buckets.AnyAsync(b => b.OwnerId == userId, ct))
                return;
            await Creating.WaitAsync(ct);
            try
            {
                if (await db.Buckets.AnyAsync(b => b.OwnerId == userId, ct) || await db.Users.FindAsync([userId], ct) is not { } user)
                    return;
                var stem = NameFor(user);
                for (var i = 1; i <= MaxNames; ++i)
                {
                    var name = i == 1 ? stem : $"{stem}-{i}";
                    if (await db.Buckets.FindAsync([name], ct) is not null || !await TryCreateAsync(name, ct))
                        continue;
                    db.Buckets.Add(new Bucket { Name = name, Kind = BucketKind.User, CreatedBy = user.Username, OwnerId = user.Id });
                    await db.SaveChangesAsync(ct);
                    return;
                }
                logger.LogWarning("No free name for the personal bucket of {Username}.", user.Username);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not create a personal bucket.");
            }
            finally
            {
                Creating.Release();
            }
        }

        /// <summary>False for a bucket that has files, which may be someone else's.</summary>
        private async Task<bool> TryCreateAsync(string name, CancellationToken ct)
        {
            try
            {
                await store.CreateBucketAsync(name, ct);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "BucketAlreadyOwnedByYou")
            {
                // Left by an attempt that failed after creating it, or in use
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "BucketAlreadyExists")
            {
                return false;
            }
            return (await store.ListAsync(name, ct)).Count == 0;
        }

        private static string NameFor(User user)
        {
            var letters = user.Username.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
            var name = string.Join('-', new string(letters).Split('-', StringSplitOptions.RemoveEmptyEntries));
            return $"user-{(name.Length > 0 ? name : user.Id[..8])}";
        }
    }
}
