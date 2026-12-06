using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class SalesOpportunity
    {
        public int SalesOpportunityId { get; set; }

        public string OpportunityCode { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        public int PropertyId { get; set; }

        public Property Property { get; set; } = null!;

        // MasterCRM AspNetUsers.Id. Inherited from Lead or Property on creation and immutable thereafter.
        // No database-level foreign key across databases.
        public string AssignedAgentUserId { get; set; } = string.Empty;

        public DateTime AssignedAt { get; set; }

        public string Stage { get; set; } = SalesOpportunityStages.Prospecting;

        public DateTime StageChangedAt { get; set; }

        public decimal? EstimatedValue { get; set; }

        public DateOnly? ExpectedCloseDate { get; set; }

        public string? Notes { get; set; }

        public decimal? ClosedAmount { get; set; }

        public DateTime? ClosedAt { get; set; }

        public string? LossReason { get; set; }

        public string? OutcomeNotes { get; set; }

        public string? CancellationReason { get; set; }

        public DateTime? CancelledAt { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public ICollection<Offer> Offers { get; set; } = new List<Offer>();

        public ICollection<CustomerPayment> Payments { get; set; } = new List<CustomerPayment>();
    }

    public static class SalesOpportunityStages
    {
        public const string Prospecting = "Prospecting";
        public const string Qualified = "Qualified";
        public const string Viewing = "Viewing";
        public const string Negotiation = "Negotiation";
        public const string OnHold = "OnHold";
        public const string Won = "Won";
        public const string Lost = "Lost";
        public const string Cancelled = "Cancelled";

        public static readonly string[] Open =
        {
            Prospecting,
            Qualified,
            Viewing,
            Negotiation,
            OnHold
        };

        public static readonly string[] Terminal =
        {
            Won,
            Lost,
            Cancelled
        };

        public static readonly string[] All =
        {
            Prospecting,
            Qualified,
            Viewing,
            Negotiation,
            OnHold,
            Won,
            Lost,
            Cancelled
        };
    }
}
