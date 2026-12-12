using System;

namespace RealEstate.domain.entities
{
    public class CustomerDocumentReviewHistory
    {
        public long CustomerDocumentReviewHistoryId { get; set; }

        public int CustomerDocumentId { get; set; }

        public CustomerDocument CustomerDocument { get; set; } = null!;

        public int VersionNumber { get; set; }

        public string Action { get; set; } = string.Empty;

        public string? FromStatus { get; set; }

        public string ToStatus { get; set; } = string.Empty;

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string ActorUserId { get; set; } = string.Empty;

        public string ActorDisplayName { get; set; } = string.Empty;

        public string ActorRole { get; set; } = string.Empty;

        public string? Reason { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
