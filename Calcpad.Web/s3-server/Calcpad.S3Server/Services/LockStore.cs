using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;

namespace Calcpad.S3Server.Services
{
    public interface ILockStore
    {
        Task<ObjectLock?> FindAsync(string bucket, string key);
        Task<IReadOnlyList<ObjectLock>> ListAsync(string bucket);
        Task AddAsync(ObjectLock held);
        Task RemoveAsync(string bucket, string key);
    }

    public sealed class DbLockStore(IServiceScopeFactory scopes) : ILockStore
    {
        // EnsureCreated adds no tables to an existing database
        public const string CreateTable =
            """
            CREATE TABLE IF NOT EXISTS "Locks" (
                "BucketName" TEXT NOT NULL,
                "Key" TEXT NOT NULL,
                "UserId" TEXT NOT NULL,
                "Username" TEXT NOT NULL,
                "LockedAt" TEXT NOT NULL,
                CONSTRAINT "PK_Locks" PRIMARY KEY ("BucketName", "Key"))
            """;

        public Task<ObjectLock?> FindAsync(string bucket, string key) => With(db =>
            db.Locks.AsNoTracking().FirstOrDefaultAsync(l => l.BucketName == bucket && l.Key == key));

        public Task<IReadOnlyList<ObjectLock>> ListAsync(string bucket) => With<IReadOnlyList<ObjectLock>>(async db =>
            await db.Locks.AsNoTracking().Where(l => l.BucketName == bucket).ToListAsync());

        public Task AddAsync(ObjectLock held) => With(db =>
        {
            db.Locks.Add(held);
            return db.SaveChangesAsync();
        });

        public Task RemoveAsync(string bucket, string key) => With(db =>
            db.Locks.Where(l => l.BucketName == bucket && l.Key == key).ExecuteDeleteAsync());

        private async Task<T> With<T>(Func<S3ServerDbContext, Task<T>> action)
        {
            using var scope = scopes.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<S3ServerDbContext>());
        }
    }
}
