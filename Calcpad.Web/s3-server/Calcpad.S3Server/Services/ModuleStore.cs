using System.Collections.Concurrent;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;

namespace Calcpad.S3Server.Services
{
    /// <summary>The registered module files of each bucket, by storage key.</summary>
    public interface IModuleStore
    {
        Task<IReadOnlyDictionary<string, ModuleVersion>> ListAsync(string bucket);
        Task SaveAsync(ModuleVersion version);
        Task RemoveAsync(string bucket, string storageKey);
        Task RemoveBucketAsync(string bucket);
    }

    /// <summary>Keeps what it has read in memory, since every listed object is looked up.</summary>
    public sealed class DbModuleStore(IServiceScopeFactory scopes) : IModuleStore
    {
        public const string CreateTables =
            """
            CREATE TABLE IF NOT EXISTS "ModuleReviews" (
                "BucketName" TEXT NOT NULL,
                "VersionId" TEXT NOT NULL,
                "Stage" INTEGER NOT NULL,
                "UserId" TEXT NOT NULL,
                "Username" TEXT NOT NULL,
                "ReviewedAt" TEXT NOT NULL,
                "Approved" INTEGER NOT NULL,
                "Note" TEXT NULL,
                CONSTRAINT "PK_ModuleReviews" PRIMARY KEY ("BucketName", "VersionId", "Stage", "UserId"));
            CREATE TABLE IF NOT EXISTS "ModuleVersions" (
                "BucketName" TEXT NOT NULL,
                "StorageKey" TEXT NOT NULL,
                "Id" TEXT NOT NULL,
                "BaseId" TEXT NOT NULL,
                "Version" INTEGER NOT NULL,
                "Sha256" TEXT NOT NULL,
                "ETag" TEXT NOT NULL,
                "State" INTEGER NOT NULL,
                "BasedOn" TEXT NULL,
                "Files" TEXT NULL,
                "SubmittedBy" TEXT NULL,
                "SubmittedAt" TEXT NULL,
                "ApprovedBy" TEXT NULL,
                "ApprovedAt" TEXT NULL,
                CONSTRAINT "PK_ModuleVersions" PRIMARY KEY ("BucketName", "StorageKey"));
            """;

        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ModuleVersion>> _known = new();
        private readonly SemaphoreSlim _writing = new(1, 1);

        public async Task<IReadOnlyDictionary<string, ModuleVersion>> ListAsync(string bucket)
        {
            if (_known.TryGetValue(bucket, out var known))
                return known;
            return await WithAsync(async db => _known.TryGetValue(bucket, out var read) ? read
                : _known[bucket] = new(await db.ModuleVersions.AsNoTracking().Where(m => m.BucketName == bucket)
                    .ToDictionaryAsync(m => m.StorageKey), StringComparer.Ordinal));
        }

        public Task SaveAsync(ModuleVersion version) => WithAsync(async db =>
        {
            var exists = await db.ModuleVersions.AnyAsync(m => m.BucketName == version.BucketName && m.StorageKey == version.StorageKey);
            db.Entry(version).State = exists ? EntityState.Modified : EntityState.Added;
            await db.SaveChangesAsync();
            if (_known.TryGetValue(version.BucketName, out var known))
                known[version.StorageKey] = version;
            return exists;
        });

        public Task RemoveAsync(string bucket, string storageKey) => WithAsync(async db =>
        {
            var removed = await db.ModuleVersions.Where(m => m.BucketName == bucket && m.StorageKey == storageKey).ExecuteDeleteAsync();
            if (_known.TryGetValue(bucket, out var known))
                known.TryRemove(storageKey, out _);
            return removed;
        });

        public Task RemoveBucketAsync(string bucket) => WithAsync(async db =>
        {
            _known.TryRemove(bucket, out _);
            return await db.ModuleVersions.Where(m => m.BucketName == bucket).ExecuteDeleteAsync();
        });

        private async Task<T> WithAsync<T>(Func<S3ServerDbContext, Task<T>> action)
        {
            await _writing.WaitAsync();
            try
            {
                using var scope = scopes.CreateScope();
                return await action(scope.ServiceProvider.GetRequiredService<S3ServerDbContext>());
            }
            finally
            {
                _writing.Release();
            }
        }
    }
}
