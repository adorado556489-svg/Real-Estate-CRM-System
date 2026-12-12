namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Customer Interactions (Buyer & Seller Leads)
// ---------------------------------------------------------------------------
public static class InteractionTypes
{
    public const string Call = "Call";
    public const string Email = "Email";
    public const string Meeting = "Meeting";
    public const string SiteVisit = "SiteVisit";
    public const string Message = "Message";

    public static readonly string[] All = [Call, Email, Meeting, SiteVisit, Message];

    public static string ToDisplayLabel(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return "Unknown";
        }

        string trimmed = type.Trim();
        if (string.Equals(trimmed, SiteVisit, StringComparison.OrdinalIgnoreCase)) return "Site Visit";
        if (string.Equals(trimmed, Call, StringComparison.OrdinalIgnoreCase)) return Call;
        if (string.Equals(trimmed, Email, StringComparison.OrdinalIgnoreCase)) return Email;
        if (string.Equals(trimmed, Meeting, StringComparison.OrdinalIgnoreCase)) return Meeting;
        if (string.Equals(trimmed, Message, StringComparison.OrdinalIgnoreCase)) return Message;
        return trimmed;
    }
}

public sealed class CustomerInteractionDto
{
    public int CustomerInteractionId { get; set; }
    public int LeadId { get; set; }
    public string InteractionType { get; set; } = InteractionTypes.Call;
    public DateTime InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string? Outcome { get; set; }
    public string? RecordedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CreateCustomerInteractionDto
{
    public string? InteractionType { get; set; }
    public DateTime? InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string? Notes { get; set; }
    public string? Outcome { get; set; }
}

public sealed class UpdateCustomerInteractionDto
{
    public string? InteractionType { get; set; }
    public DateTime? InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string? Notes { get; set; }
    public string? Outcome { get; set; }
}
