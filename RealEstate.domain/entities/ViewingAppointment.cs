using System;

namespace RealEstate.domain.entities
{
    public class ViewingAppointment
    {
        public int ViewingAppointmentId { get; set; }

        public string AppointmentCode { get; set; } = string.Empty;

        public int PropertyId { get; set; }

        public Property Property { get; set; } = null!;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        // MasterCRM AspNetUsers.Id. No database-level foreign key across databases.
        public string AssignedAgentUserId { get; set; } = string.Empty;

        public DateTime ScheduledStartAt { get; set; }

        public DateTime ScheduledEndAt { get; set; }

        public string Status { get; set; } = ViewingAppointmentStatuses.Scheduled;

        public string? Notes { get; set; }

        public string? OutcomeNotes { get; set; }

        public string? CancellationReason { get; set; }

        public DateTime? CompletedAt { get; set; }

        public DateTime? CancelledAt { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public static class ViewingAppointmentStatuses
    {
        public const string Scheduled = "Scheduled";
        public const string Confirmed = "Confirmed";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";
        public const string NoShow = "NoShow";

        public static readonly string[] All =
        {
            Scheduled,
            Confirmed,
            Completed,
            Cancelled,
            NoShow
        };
    }
}
