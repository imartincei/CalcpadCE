namespace Calcpad.S3Server.Models
{
    /// <summary>A check-out of one key, held until an upload, a release, or a delete.</summary>
    public class ObjectLock
    {
        public string BucketName { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public DateTime LockedAt { get; set; }
    }
}
