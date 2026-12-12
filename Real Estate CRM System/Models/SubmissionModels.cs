namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Property Submissions (Seller Leads only)
// ---------------------------------------------------------------------------
public static class PropertySubmissionStatuses
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";

    public static readonly string[] All = [Pending, Accepted, Rejected];

    public static bool IsPending(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Pending, StringComparison.OrdinalIgnoreCase);

    public static bool IsTerminal(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        (string.Equals(status.Trim(), Accepted, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(status.Trim(), Rejected, StringComparison.OrdinalIgnoreCase));
}

public sealed class PropertySubmissionDto
{
    public int PropertySubmissionId { get; set; }
    public string SubmissionCode { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal AskingPrice { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = PropertySubmissionStatuses.Pending;
    public DateTime SubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SavePropertySubmissionDto
{
    public string? PropertyName { get; set; }
    public string? PropertyType { get; set; }
    public string? Address { get; set; }
    public decimal? AskingPrice { get; set; }
    public string? Description { get; set; }
    public string? Status { get; set; }
    public DateTime? SubmittedAt { get; set; }
}
