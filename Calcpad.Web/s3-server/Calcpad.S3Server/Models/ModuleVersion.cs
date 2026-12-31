namespace Calcpad.S3Server.Models
{
    public enum ModuleState
    {
        Submitted = 1,
        Approved = 2,
        Rejected = 3
    }

    /// <summary>
    /// What a stored module file must contain. Garage can be written to directly, so its metadata can't be
    /// trusted for this.
    /// </summary>
    public sealed record ModuleVersion
    {
        public string BucketName { get; init; } = string.Empty;
        public string StorageKey { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public string BaseId { get; init; } = string.Empty;
        public int Version { get; init; }
        public string Sha256 { get; init; } = string.Empty;
        public string ETag { get; init; } = string.Empty;
        public ModuleState State { get; init; }
        /// <summary>The version that was the latest at submission.</summary>
        public string? BasedOn { get; init; }
        /// <summary>JSON: the storage key and SHA-256 of each image and data file at submission.</summary>
        public string? Files { get; init; }
        public string? SubmittedBy { get; init; }
        public string? SubmittedAt { get; init; }
        public string? ApprovedBy { get; init; }
        public string? ApprovedAt { get; init; }
    }
}
