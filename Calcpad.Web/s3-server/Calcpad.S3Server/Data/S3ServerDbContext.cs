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
        }
    }
}
