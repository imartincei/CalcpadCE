using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Calcpad.S3Server.Services
{
    public class JwtOptions
    {
        public string Secret { get; set; } = string.Empty;
        public string Issuer { get; set; } = "CalcpadS3";
        public string Audience { get; set; } = "CalcpadS3Client";
        public int ExpiryHours { get; set; } = 24;

        public SymmetricSecurityKey SigningKey => new(Encoding.UTF8.GetBytes(Secret));
    }

    public enum UserChange
    {
        Ok,
        NotFound,
        LastAdmin
    }

    public class AuthService(S3ServerDbContext db, JwtOptions jwt)
    {
        public const string UserIdClaim = "userId";
        public const string RoleClaim = "role";

        // Keeps two admins from removing each other at once.
        private static readonly SemaphoreSlim UserChangeLock = new(1, 1);

        public static bool IsPlaceholder(string value) =>
            value.StartsWith("replace-", StringComparison.OrdinalIgnoreCase);

        /// <summary>Puts the stored role on the principal; false when the user may no longer sign in.</summary>
        public async Task<bool> RefreshRoleAsync(ClaimsPrincipal principal)
        {
            var userId = principal.FindFirst(UserIdClaim)?.Value;
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null || !user.IsActive || principal.Identity is not ClaimsIdentity identity)
                return false;

            foreach (var claim in identity.FindAll(RoleClaim).ToList())
                identity.RemoveClaim(claim);
            identity.AddClaim(new Claim(RoleClaim, ((int)user.Role).ToString()));
            return true;
        }

        public async Task<AuthResponse?> LoginAsync(LoginRequest request)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Username == request.Username);
            if (user == null || !user.IsActive || !BCrypt.Net.BCrypt.EnhancedVerify(request.Password, user.PasswordHash))
                return null;

            user.LastLoginAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return CreateAuthResponse(user, await db.ServerIdAsync());
        }

        public async Task<UserDto?> RegisterAsync(RegisterRequest request)
        {
            if (await db.Users.AnyAsync(u => u.Username == request.Username || u.Email == request.Email))
                return null;

            var user = new User
            {
                Username = request.Username,
                Email = request.Email,
                PasswordHash = HashPassword(request.Password),
                Role = request.Role ?? UserRole.Contributor,
                IsQa = request.IsQa
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return UserDto.FromUser(user);
        }

        /// <summary>Creates the first admin from config when the store is empty.</summary>
        public async Task SeedAdminAsync(string? username, string? password, ILogger logger)
        {
            if (await db.Users.AnyAsync())
                return;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                logger.LogWarning("No users exist and Admin__Username/Admin__Password are not set, so nobody can sign in.");
                return;
            }
            if (IsPlaceholder(password))
                throw new InvalidOperationException("Admin__Password is still the placeholder value.");
            db.Users.Add(new User
            {
                Username = username,
                Email = $"{username}@localhost",
                PasswordHash = HashPassword(password),
                Role = UserRole.Admin
            });
            await db.SaveChangesAsync();
            logger.LogInformation("Seeded admin user {Username}", username);
        }

        public async Task<UserDto?> GetUserByIdAsync(string id)
        {
            var user = await db.Users.FindAsync(id);
            return user == null ? null : UserDto.FromUser(user);
        }

        public async Task<List<UserDto>> GetAllUsersAsync() =>
            (await db.Users.OrderBy(u => u.Username).ToListAsync()).ConvertAll(UserDto.FromUser);

        public async Task<UserChange> UpdateUserAsync(string id, UpdateUserRequest request)
        {
            await UserChangeLock.WaitAsync();
            try
            {
                var user = await db.Users.FindAsync(id);
                if (user == null)
                    return UserChange.NotFound;

                var role = request.Role ?? user.Role;
                var isActive = request.IsActive ?? user.IsActive;
                if ((role != UserRole.Admin || !isActive) && await IsLastAdminAsync(user))
                    return UserChange.LastAdmin;

                user.Role = role;
                user.IsActive = isActive;
                user.IsQa = request.IsQa ?? user.IsQa;
                if (!string.IsNullOrEmpty(request.Password))
                    user.PasswordHash = HashPassword(request.Password);
                await db.SaveChangesAsync();
                await new BucketAccess(db).DropUnusableLocksAsync(id);
                return UserChange.Ok;
            }
            finally
            {
                UserChangeLock.Release();
            }
        }

        public async Task<UserChange> DeleteUserAsync(string id)
        {
            await UserChangeLock.WaitAsync();
            try
            {
                var user = await db.Users.FindAsync(id);
                if (user == null)
                    return UserChange.NotFound;
                if (await IsLastAdminAsync(user))
                    return UserChange.LastAdmin;

                db.Users.Remove(user);
                db.BucketGrants.RemoveRange(db.BucketGrants.Where(g => g.UserId == id));
                db.Locks.RemoveRange(db.Locks.Where(l => l.UserId == id));
                await db.SaveChangesAsync();
                return UserChange.Ok;
            }
            finally
            {
                UserChangeLock.Release();
            }
        }

        private async Task<bool> IsLastAdminAsync(User user) =>
            user.Role == UserRole.Admin && user.IsActive
            && !await db.Users.AnyAsync(u => u.Id != user.Id && u.Role == UserRole.Admin && u.IsActive);

        private static string HashPassword(string password) =>
            BCrypt.Net.BCrypt.EnhancedHashPassword(password, 12);

        private AuthResponse CreateAuthResponse(User user, string serverId)
        {
            var expiresAt = DateTime.UtcNow.AddHours(jwt.ExpiryHours);
            var token = new JwtSecurityToken(
                issuer: jwt.Issuer,
                audience: jwt.Audience,
                claims:
                [
                    new Claim(UserIdClaim, user.Id),
                    new Claim("username", user.Username),
                    new Claim(RoleClaim, ((int)user.Role).ToString())
                ],
                expires: expiresAt,
                signingCredentials: new SigningCredentials(jwt.SigningKey, SecurityAlgorithms.HmacSha256));

            return new AuthResponse
            {
                Token = new JwtSecurityTokenHandler().WriteToken(token),
                User = UserDto.FromUser(user),
                ExpiresAt = expiresAt.ToString("O"),
                ServerId = serverId
            };
        }
    }
}
