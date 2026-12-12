namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Customer Payments & Payment History (matched to CustomerPaymentEndpoints.cs)
// ---------------------------------------------------------------------------
public static class CustomerPaymentStatuses
{
    public const string Completed = "Completed";
    public const string Voided = "Voided";
    public const string Refunded = "Refunded";

    public static readonly string[] All = [Completed, Voided, Refunded];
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
    [
        ReservationFee,
        EarnestMoney,
        DownPayment,
        Installment,
        ClosingBalance,
        FullPayment,
        FinancingDisbursement,
        Other,
    ];

    public static string ToDisplayLabel(string? type) => type?.Trim() switch
    {
        ReservationFee => "Reservation Fee",
        EarnestMoney => "Earnest Money",
        DownPayment => "Down Payment",
        Installment => "Installment",
        ClosingBalance => "Closing Balance",
        FullPayment => "Full Payment",
        FinancingDisbursement => "Financing Disbursement",
        Other => "Other",
        _ => type?.Trim() ?? string.Empty,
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
    [
        Cash,
        BankTransfer,
        Check,
        CreditCard,
        OnlinePayment,
        Other,
    ];

    public static string ToDisplayLabel(string? method) => method?.Trim() switch
    {
        Cash => "Cash",
        BankTransfer => "Bank Transfer",
        Check => "Check",
        CreditCard => "Credit Card",
        OnlinePayment => "Online Payment",
        Other => "Other",
        _ => method?.Trim() ?? string.Empty,
    };
}

public static class CustomerPaymentActorFormatter
{
    public static string FormatAssignedAgent(string? fullName, string fallback = "Assigned Agent")
    {
        var trimmedName = fullName?.Trim();
        return string.IsNullOrEmpty(trimmedName) ? fallback : trimmedName;
    }

    public static string FormatActorWithRole(string? fullName, string? role, string fallback)
    {
        var trimmedName = fullName?.Trim();
        var trimmedRole = role?.Trim();

        if (!string.IsNullOrEmpty(trimmedName) && !string.IsNullOrEmpty(trimmedRole))
        {
            return $"{trimmedName} ({trimmedRole})";
        }

        if (!string.IsNullOrEmpty(trimmedName))
        {
            return trimmedName;
        }

        if (!string.IsNullOrEmpty(trimmedRole))
        {
            return trimmedRole;
        }

        return fallback;
    }
}

public static class DealPaymentProgressStatuses
{
    public const string Unpaid = "Unpaid";
    public const string PartiallyPaid = "PartiallyPaid";
    public const string PaidInFull = "PaidInFull";

    public static string ToDisplayLabel(string? status) => status?.Trim() switch
    {
        Unpaid => "Unpaid",
        PartiallyPaid => "Partially Paid",
        PaidInFull => "Paid In Full",
        _ => status?.Trim() ?? string.Empty,
    };
}

public sealed class RecordCustomerPaymentDto
{
    public int CustomerId { get; set; }
    public int SalesOpportunityId { get; set; }
    public int OfferId { get; set; }
    public decimal Amount { get; set; }
    public string PaymentDate { get; set; } = string.Empty;
    public string PaymentType { get; set; } = CustomerPaymentTypes.DownPayment;
    public string PaymentMethod { get; set; } = CustomerPaymentMethods.BankTransfer;
    public string? ReferenceNumber { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? Notes { get; set; }
}

public sealed class ReverseCustomerPaymentDto
{
    public string Reason { get; set; } = string.Empty;
}

public sealed class CustomerPaymentDto
{
    public int CustomerPaymentId { get; set; }
    public string PaymentCode { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string CustomerFullName { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string OpportunityTitle { get; set; } = string.Empty;
    public string OpportunityStage { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int OfferId { get; set; }
    public decimal OfferAmount { get; set; }
    public decimal Amount { get; set; }
    public string PaymentDate { get; set; } = string.Empty;
    public string PaymentType { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public string? ReferenceNumber { get; set; }
    public string? IdempotencyKey { get; set; }
    public string Status { get; set; } = CustomerPaymentStatuses.Completed;
    public string? StatusReason { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public string? AssignedAgentFullName { get; set; }
    public string RecordedByUserId { get; set; } = string.Empty;
    public string? RecordedByFullName { get; set; }
    public string? RecordedByRole { get; set; }
    public string? ReversedByUserId { get; set; }
    public string? ReversedByFullName { get; set; }
    public string? ReversedByRole { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public decimal DealTotalCompletedAmount { get; set; }
    public decimal DealRemainingBalance { get; set; }
    public string DealPaymentProgressStatus { get; set; } = DealPaymentProgressStatuses.Unpaid;
}

public sealed class PaginatedCustomerPaymentsDto
{
    public IReadOnlyList<CustomerPaymentDto> Items { get; set; } = Array.Empty<CustomerPaymentDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public decimal TotalCompletedAmount { get; set; }
}

public sealed class CustomerPaymentHistoryDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string CustomerFullName { get; set; } = string.Empty;
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public string? AssignedAgentFullName { get; set; }
    public decimal TotalCompletedAmount { get; set; }
    public int CompletedPaymentCount { get; set; }
    public int TotalPaymentCount { get; set; }
    public IReadOnlyList<CustomerPaymentDto> Items { get; set; } = Array.Empty<CustomerPaymentDto>();
}

public sealed class OpportunityPaymentSummaryDto
{
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string OpportunityTitle { get; set; } = string.Empty;
    public string OpportunityStage { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public string? CustomerFullName { get; set; }
    public bool IsLeadConverted { get; set; }
    public int? AcceptedOfferId { get; set; }
    public decimal? AcceptedOfferAmount { get; set; }
    public decimal TotalCompletedAmount { get; set; }
    public decimal? RemainingBalance { get; set; }
    public string PaymentProgressStatus { get; set; } = DealPaymentProgressStatuses.Unpaid;
    public int CompletedPaymentCount { get; set; }
    public int TotalPaymentCount { get; set; }
    public IReadOnlyList<CustomerPaymentDto> Items { get; set; } = Array.Empty<CustomerPaymentDto>();
}

public sealed class CustomerPaymentsQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public string? Search { get; set; }
    public int? CustomerId { get; set; }
    public int? SalesOpportunityId { get; set; }
    public int? OfferId { get; set; }
    public string? PaymentType { get; set; }
    public string? PaymentMethod { get; set; }
    public string? Status { get; set; }
    public DateOnly? PaymentDateFrom { get; set; }
    public DateOnly? PaymentDateTo { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}
