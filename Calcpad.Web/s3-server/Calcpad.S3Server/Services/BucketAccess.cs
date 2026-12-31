using System.Security.Claims;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;

namespace Calcpad.S3Server.Services
{
    /// <summary>
    /// A user's role on a bucket: global admins are always admins, otherwise a bucket grant
    /// overrides the global role. A personal bucket is only open to its owner unless granted.
    /// </summary>
    public class BucketAccess(S3ServerDbContext db)
    {
        public async Task<UserRole> GetRoleAsync(ClaimsPrincipal principal, string bucket)
        {
            var userId = principal.FindFirst(AuthService.UserIdClaim)?.Value;
            if (userId is null)
                return UserRole.None;

            var user = await db.Users.FindAsync(userId);
            if (user is null || !user.IsActive)
                return UserRole.None;

            return Resolve(user, await db.Buckets.FindAsync(bucket), await db.BucketGrants.FindAsync(userId, bucket));
        }

        /// <summary>Releases the locks a user can no longer check in.</summary>
        public async Task DropUnusableLocksAsync(string userId)
        {
            var user = await db.Users.FindAsync(userId);
            foreach (var held in await db.Locks.Where(l => l.UserId == userId).ToListAsync())
                if (user is null || !user.IsActive
                    || Resolve(user, await db.Buckets.FindAsync(held.BucketName),
                        await db.BucketGrants.FindAsync(userId, held.BucketName)) < UserRole.Contributor)
                    db.Locks.Remove(held);
            await db.SaveChangesAsync();
        }

        public static UserRole Resolve(User user, Bucket? bucket, BucketGrant? grant) =>
            user.Role == UserRole.Admin ? UserRole.Admin
            : grant?.Role ?? (bucket?.Kind != BucketKind.User ? user.Role
                : bucket.OwnerId == user.Id ? UserRole.Contributor : UserRole.None);

        public async Task<bool> CanAsync(ClaimsPrincipal principal, string bucket, UserRole required) =>
            await GetRoleAsync(principal, bucket) >= required;
    }
}
