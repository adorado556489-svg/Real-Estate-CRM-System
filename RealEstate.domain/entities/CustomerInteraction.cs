using System;

namespace RealEstate.domain.entities
{
    public class CustomerInteraction
    {
        public int CustomerInteractionId { get; set; }

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        public string InteractionType { get; set; } = string.Empty;

        public DateTime InteractionDate { get; set; } = DateTime.UtcNow;

        public string? Subject { get; set; }

        public string Notes { get; set; } = string.Empty;

        public string? Outcome { get; set; }

        // MasterCRM AspNetUsers.Id of the agent who recorded the interaction. No database-level foreign key.
        public string? RecordedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class InteractionTypes
    {
        public const string Call = "Call";
        public const string Email = "Email";
        public const string Meeting = "Meeting";
        public const string SiteVisit = "SiteVisit";
        public const string Message = "Message";

        public static readonly string[] All = { Call, Email, Meeting, SiteVisit, Message };
    }
}
