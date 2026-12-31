using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Calcpad.S3Server.Data
{
    public class S3ServerDbContext(DbContextOptions<S3ServerDbContext> options) : DbContext(options)
    {
        public DbSet<User> Users => Set<User>();
        public DbSet<Bucket> Buckets => Set<Bucket>();
        public DbSet<BucketGrant> BucketGrants => Set<BucketGrant>();
        public DbSet<ObjectLock> Locks => Set<ObjectLock>();
        public DbSet<ModuleReview> ModuleReviews => Set<ModuleReview>();
        public DbSet<ModuleVersion> ModuleVersions => Set<ModuleVersion>();

        /// <summary>Adds what a database from an older version lacks, since EnsureCreated changes no existing database.</summary>
        public void Upgrade()
        {
            Database.EnsureCreated();
            Database.ExecuteSqlRaw(Services.DbLockStore.CreateTable);
            Database.ExecuteSqlRaw(Services.DbModuleStore.CreateTables);
            Database.ExecuteSqlRaw("""CREATE TABLE IF NOT EXISTS "ServerInfo" ("Id" TEXT NOT NULL)""");
            Database.ExecuteSql($"""INSERT INTO "ServerInfo" ("Id") SELECT {Guid.NewGuid().ToString()} WHERE NOT EXISTS (SELECT 1 FROM "ServerInfo")""");
            if (!HasColumn("Users", "IsQa"))
                Database.ExecuteSqlRaw("""ALTER TABLE "Users" ADD COLUMN "IsQa" INTEGER NOT NULL DEFAULT 0""");
            if (!HasColumn("Buckets", "OwnerId"))
                Database.ExecuteSqlRaw("""ALTER TABLE "Buckets" ADD COLUMN "OwnerId" TEXT NULL""");
        }

        /// <summary>Tells clients that two addresses are the same server.</summary>
        public Task<string> ServerIdAsync() =>
            Database.SqlQuery<string>($"""SELECT "Id" AS "Value" FROM "ServerInfo" LIMIT 1""").SingleAsync();

        private bool HasColumn(string table, string column) =>
            Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM pragma_table_info({table}) WHERE name = {column}").Single() > 0;

        // SQLite returns an unspecified kind, which serializes without the Z.
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
            configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();

        private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<User>(entity =>
            {
                entity.ToTable("Users");
                entity.HasKey(u => u.Id);
                entity.HasIndex(u => u.Username).IsUnique();
                entity.HasIndex(u => u.Email).IsUnique();
            });

            modelBuilder.Entity<Bucket>(entity =>
            {
                entity.ToTable("Buckets");
                entity.HasKey(b => b.Name);
            });

            modelBuilder.Entity<BucketGrant>(entity =>
            {
                entity.ToTable("BucketGrants");
                entity.HasKey(g => new { g.UserId, g.BucketName });
            });

            modelBuilder.Entity<ObjectLock>(entity =>
            {
                entity.ToTable("Locks");
                entity.HasKey(l => new { l.BucketName, l.Key });
            });

            modelBuilder.Entity<ModuleReview>(entity =>
            {
                entity.ToTable("ModuleReviews");
                entity.HasKey(m => new { m.BucketName, m.VersionId, m.Stage, m.UserId });
            });

            modelBuilder.Entity<ModuleVersion>(entity =>
            {
                entity.ToTable("ModuleVersions");
                entity.HasKey(m => new { m.BucketName, m.StorageKey });
            });
        }
    }
}
