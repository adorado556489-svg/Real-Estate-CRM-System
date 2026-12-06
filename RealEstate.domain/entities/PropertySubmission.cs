using System;

namespace RealEstate.domain.entities
{
    public class PropertySubmission
    {
        public int PropertySubmissionId { get; set; }

        public string SubmissionCode { get; set; } = string.Empty;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        public string PropertyName { get; set; } = string.Empty;

        public string PropertyType { get; set; } = string.Empty;

        public string Address { get; set; } = string.Empty;

        public decimal AskingPrice { get; set; }

        public string? Description { get; set; }

        public string Status { get; set; } = PropertySubmissionStatuses.Pending;

        public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class PropertySubmissionStatuses
    {
        public const string Pending = "Pending";
        public const string Accepted = "Accepted";
        public const string Rejected = "Rejected";

        public static readonly string[] All = { Pending, Accepted, Rejected };
    }
}
