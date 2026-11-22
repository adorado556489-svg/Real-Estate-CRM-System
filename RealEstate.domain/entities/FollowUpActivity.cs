using System;

namespace RealEstate.domain.entities
{
    public class FollowUpActivity
    {
        public int FollowUpActivityId { get; set; }

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        public string Title { get; set; } = string.Empty;

        public string? Description { get; set; }

        public DateTime DueDate { get; set; }

        public string Status { get; set; } = FollowUpStatuses.Pending;

        public DateTime? CompletedAt { get; set; }

        // MasterCRM AspNetUsers.Id. No database-level foreign key. Defaults to the lead's agent in the API.
        public string? AssignedAgentUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class FollowUpStatuses
    {
        public const string Pending = "Pending";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All = { Pending, Completed, Cancelled };
    }
}
