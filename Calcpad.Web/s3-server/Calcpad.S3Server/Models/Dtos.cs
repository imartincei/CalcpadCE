namespace Calcpad.S3Server.Models
{
    public class LoginRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class RegisterRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public UserRole? Role { get; set; }
        public bool IsQa { get; set; }
    }

    public class UpdateUserRequest
    {
        public UserRole? Role { get; set; }
        public bool? IsQa { get; set; }
        public bool? IsActive { get; set; }
        public string? Password { get; set; }
    }

    public class AuthResponse
    {
        public string Token { get; set; } = string.Empty;
        public UserDto User { get; set; } = new();
        public string ExpiresAt { get; set; } = string.Empty;
        public string ServerId { get; set; } = string.Empty;
    }

    public class UserDto
    {
        public string Id { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public UserRole Role { get; set; }
        public bool IsQa { get; set; }
        public string CreatedAt { get; set; } = string.Empty;
        public string? LastLoginAt { get; set; }
        public bool IsActive { get; set; }

        public static UserDto FromUser(User user) => new()
        {
            Id = user.Id,
            Username = user.Username,
            Email = user.Email,
            Role = user.Role,
            IsQa = user.IsQa,
            CreatedAt = user.CreatedAt.ToString("O"),
            LastLoginAt = user.LastLoginAt?.ToString("O"),
            IsActive = user.IsActive
        };
    }

    public class CreateBucketRequest
    {
        public string Name { get; set; } = string.Empty;
        public BucketKind Kind { get; set; } = BucketKind.Library;
    }

    public record BucketDto(string Name, BucketKind Kind, string CreatedBy, string CreatedAt, UserRole Access);

    public class GrantRequest
    {
        public string UserId { get; set; } = string.Empty;
        public UserRole Role { get; set; }
    }

    /// <summary>
    /// One stored version. <see cref="Key"/> is the logical path; archived versions live at
    /// <see cref="StorageKey"/> under <c>.versions/</c>.
    /// </summary>
    public record ObjectInfo(
        string Key,
        string StorageKey,
        bool Latest,
        string? BaseId,
        string? Id,
        int Version,
        long Size,
        string? Sha256,
        string? Title,
        string? Author,
        string? UpdatedBy,
        string? UpdatedAt,
        string? UploadSha256 = null,
        string? Type = null,
        string? State = null,
        string? BasedOn = null,
        string? ApprovedBy = null,
        string? ApprovedAt = null,
        bool Altered = false) : Calcpad.Core.IS3Version;

    public class ReviewRequest
    {
        /// <summary>False to ask for changes, which needs a note.</summary>
        public bool Approved { get; set; }
        public string? Note { get; set; }
    }

    public record ReviewDto(string By, string At, bool Approved, string? Note);

    /// <summary>Approved once somebody has approved it and nobody asks for changes.</summary>
    public record StageDto(string Status, IReadOnlyList<ReviewDto> Reviews)
    {
        public const string Pending = "pending";
        public const string Approved = "approved";
        public const string ChangesRequested = "changes_requested";
    }

    /// <summary>A module version waiting for approval. Outdated when another version was approved since.</summary>
    public record SubmissionDto(ObjectInfo Info, bool Outdated, StageDto Testing, StageDto Vetting);

    public record LockDto(string Key, string LockedBy, string LockedAt, bool Own)
    {
        public static LockDto From(ObjectLock held, string userId) =>
            new(held.Key, held.Username, held.LockedAt.ToString("O"), held.UserId == userId);
    }
}
