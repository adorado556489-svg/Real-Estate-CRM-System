using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class Offer
    {
        public int OfferId { get; set; }

        public string OfferCode { get; set; } = string.Empty;

        public int SalesOpportunityId { get; set; }

        public SalesOpportunity SalesOpportunity { get; set; } = null!;

        public decimal OfferAmount { get; set; }

        public string Status { get; set; } = OfferStatuses.Draft;

        public string? FinancingType { get; set; }

        public bool RequiresSourceOfFundsVerification { get; set; }

        public string? RequiredAdditionalDocumentTypes { get; set; }

        public DateOnly? ProposedClosingDate { get; set; }

        public DateOnly? ExpirationDate { get; set; }

        public string? TermsAndConditions { get; set; }

        public DateTime? SubmittedAt { get; set; }

        public DateTime? RespondedAt { get; set; }

        public string? DecisionNotes { get; set; }

        public DateTime? WithdrawnAt { get; set; }

        public string? WithdrawalReason { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public ICollection<CustomerPayment> Payments { get; set; } = new List<CustomerPayment>();
    }

    public static class OfferStatuses
    {
        public const string Draft = "Draft";
        public const string Submitted = "Submitted";
        public const string Accepted = "Accepted";
        public const string Rejected = "Rejected";
        public const string Withdrawn = "Withdrawn";
        public const string Expired = "Expired";

        public static readonly string[] Terminal =
        {
            Accepted,
            Rejected,
            Withdrawn,
            Expired
        };

        public static readonly string[] All =
        {
            Draft,
            Submitted,
            Accepted,
            Rejected,
            Withdrawn,
            Expired
        };
    }
}
