using System;

namespace RealEstate.domain.entities
{
    public class AgentCommission
    {
        public int AgentCommissionId { get; set; }

        public string CommissionCode { get; set; } = string.Empty;

        public int SalesOpportunityId { get; set; }

        public SalesOpportunity SalesOpportunity { get; set; } = null!;

        public int OfferId { get; set; }

        public Offer Offer { get; set; } = null!;

        public int CommissionRuleId { get; set; }

        public CommissionRule CommissionRule { get; set; } = null!;

        // Permanent snapshot of SalesOpportunity.AssignedAgentUserId (MasterCRM AspNetUsers.Id).
        // No cross-database foreign key.
        public string CreditedAgentUserId { get; set; } = string.Empty;

        public string AppliedRuleCode { get; set; } = string.Empty;

        public string AppliedRuleName { get; set; } = string.Empty;

        public string AppliedCalculationType { get; set; } = CommissionCalculationTypes.Percentage;

        public decimal AppliedRatePercent { get; set; }

        public decimal BasisAmount { get; set; }

        public decimal CommissionAmount { get; set; }

        public string Status { get; set; } = AgentCommissionStatuses.Pending;

        public DateOnly EarnedDate { get; set; }

        public string? IdempotencyKey { get; set; }

        public string? Notes { get; set; }

        // MasterCRM AspNetUsers.Id references. No cross-database foreign keys.
        public string CreatedByUserId { get; set; } = string.Empty;

        public string? ApprovedByUserId { get; set; }

        public DateTime? ApprovedAt { get; set; }

        public string? PaidByUserId { get; set; }

        public DateTime? PaidAt { get; set; }

        public DateOnly? PayoutDate { get; set; }

        public string? PayoutMethod { get; set; }

        public string? PayoutReference { get; set; }

        public string? CancelledByUserId { get; set; }

        public DateTime? CancelledAt { get; set; }

        public string? CancellationReason { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public static class AgentCommissionStatuses
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Paid = "Paid";
        public const string Cancelled = "Cancelled";

        public static readonly string[] Active =
        {
            Pending,
            Approved,
            Paid
        };

        public static readonly string[] Terminal =
        {
            Paid,
            Cancelled
        };

        public static readonly string[] All =
        {
            Pending,
            Approved,
            Paid,
            Cancelled
        };
    }

    public static class CommissionPayoutMethods
    {
        public const string BankTransfer = "BankTransfer";
        public const string Check = "Check";
        public const string Cash = "Cash";
        public const string OnlinePayment = "OnlinePayment";
        public const string Other = "Other";

        public static readonly string[] All =
        {
            BankTransfer,
            Check,
            Cash,
            OnlinePayment,
            Other
        };
    }

    public static class CommissionDealPaymentProgressStatuses
    {
        public const string NotApplicable = "NotApplicable";
        public const string Unpaid = DealPaymentProgressStatuses.Unpaid;
        public const string PartiallyPaid = DealPaymentProgressStatuses.PartiallyPaid;
        public const string PaidInFull = DealPaymentProgressStatuses.PaidInFull;

        public static readonly string[] All =
        {
            NotApplicable,
            Unpaid,
            PartiallyPaid,
            PaidInFull
        };
    }
}
