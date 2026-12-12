namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Offers (matched to OfferEndpoints.cs)
// ---------------------------------------------------------------------------
public static class OfferStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
    public const string Expired = "Expired";

    public static readonly string[] Terminal = [Accepted, Rejected, Withdrawn, Expired];
    public static readonly string[] All = [Draft, Submitted, Accepted, Rejected, Withdrawn, Expired];

    public static bool IsDraft(string? status) => Matches(status, Draft);

    public static bool IsSubmitted(string? status) => Matches(status, Submitted);

    public static bool IsAccepted(string? status) => Matches(status, Accepted);

    public static bool IsRejected(string? status) => Matches(status, Rejected);

    public static bool IsWithdrawn(string? status) => Matches(status, Withdrawn);

    public static bool IsExpired(string? status) => Matches(status, Expired);

    public static bool IsTerminal(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        Terminal.Any(s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool CanWithdraw(string? status) =>
        IsDraft(status) || IsSubmitted(status);

    public static bool CanArchive(string? status) =>
        IsDraft(status) || IsRejected(status) || IsWithdrawn(status) || IsExpired(status);

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class OfferDto
{
    public int OfferId { get; set; }
    public string OfferCode { get; set; } = string.Empty;
    public int SalesOpportunityId { get; set; }
    public decimal OfferAmount { get; set; }
    public string Status { get; set; } = OfferStatuses.Draft;
    public string? FinancingType { get; set; }
    public DateOnly? ProposedClosingDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? TermsAndConditions { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public string? DecisionNotes { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public string? WithdrawalReason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveOfferDto
{
    public decimal? OfferAmount { get; set; }
    public string? FinancingType { get; set; }
    public DateOnly? ProposedClosingDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? TermsAndConditions { get; set; }
}

public sealed class AcceptOfferDto
{
    public string? DecisionNotes { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class RejectOfferDto
{
    public string? DecisionNotes { get; set; }
}

public sealed class WithdrawOfferDto
{
    public string? WithdrawalReason { get; set; }
}

public sealed class ExpireOfferDto
{
    public string? DecisionNotes { get; set; }
}

public sealed class OfferQuery
{
    public string? Status { get; set; }
    public bool? IsActive { get; set; }
}
