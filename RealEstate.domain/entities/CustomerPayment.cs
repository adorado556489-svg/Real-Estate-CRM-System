using System;

namespace RealEstate.domain.entities
{
    public class CustomerPayment
    {
        public int CustomerPaymentId { get; set; }

        public string PaymentCode { get; set; } = string.Empty;

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        public int SalesOpportunityId { get; set; }

        public SalesOpportunity SalesOpportunity { get; set; } = null!;

        public int OfferId { get; set; }

        public Offer Offer { get; set; } = null!;

        public decimal Amount { get; set; }

        public DateOnly PaymentDate { get; set; }

        public string PaymentType { get; set; } = string.Empty;

        public string PaymentMethod { get; set; } = string.Empty;

        public string? ReferenceNumber { get; set; }

        public string? IdempotencyKey { get; set; }

        public string Status { get; set; } = CustomerPaymentStatuses.Completed;

        public string? StatusReason { get; set; }

        // MasterCRM AspNetUsers.Id synced with Customer ownership. No cross-database FK.
        public string AssignedAgentUserId { get; set; } = string.Empty;

        // MasterCRM AspNetUsers.Id of the Admin or Agent who recorded the payment. No cross-database FK.
        public string RecordedByUserId { get; set; } = string.Empty;

        // MasterCRM AspNetUsers.Id of the Admin who voided or refunded the payment. No cross-database FK.
        public string? ReversedByUserId { get; set; }

        public DateTime? ReversedAt { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public static class CustomerPaymentStatuses
    {
        public const string Completed = "Completed";
        public const string Voided = "Voided";
        public const string Refunded = "Refunded";

        public static readonly string[] Reversed =
        {
            Voided,
            Refunded
        };

        public static readonly string[] All =
        {
            Completed,
            Voided,
            Refunded
        };
    }

    public static class CustomerPaymentTypes
    {
        public const string ReservationFee = "ReservationFee";
        public const string EarnestMoney = "EarnestMoney";
        public const string DownPayment = "DownPayment";
        public const string Installment = "Installment";
        public const string ClosingBalance = "ClosingBalance";
        public const string FullPayment = "FullPayment";
        public const string FinancingDisbursement = "FinancingDisbursement";
        public const string Other = "Other";

        public static readonly string[] All =
        {
            ReservationFee,
            EarnestMoney,
            DownPayment,
            Installment,
            ClosingBalance,
            FullPayment,
            FinancingDisbursement,
            Other
        };
    }

    public static class CustomerPaymentMethods
    {
        public const string Cash = "Cash";
        public const string BankTransfer = "BankTransfer";
        public const string Check = "Check";
        public const string CreditCard = "CreditCard";
        public const string OnlinePayment = "OnlinePayment";
        public const string Other = "Other";

        public static readonly string[] All =
        {
            Cash,
            BankTransfer,
            Check,
            CreditCard,
            OnlinePayment,
            Other
        };
    }

    public static class DealPaymentProgressStatuses
    {
        public const string Unpaid = "Unpaid";
        public const string PartiallyPaid = "PartiallyPaid";
        public const string PaidInFull = "PaidInFull";

        public static readonly string[] All =
        {
            Unpaid,
            PartiallyPaid,
            PaidInFull
        };
    }
}
