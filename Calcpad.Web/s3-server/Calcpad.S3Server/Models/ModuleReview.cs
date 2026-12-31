namespace Calcpad.S3Server.Models
{
    public enum ReviewStage
    {
        Testing = 1,
        Vetting = 2
    }

    /// <summary>One user's result for one stage of a module version.</summary>
    public class ModuleReview
    {
        public string BucketName { get; set; } = string.Empty;
        public string VersionId { get; set; } = string.Empty;
        public ReviewStage Stage { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public DateTime ReviewedAt { get; set; }
        /// <summary>False when the user asks for changes.</summary>
        public bool Approved { get; set; }
        public string? Note { get; set; }
    }
}
