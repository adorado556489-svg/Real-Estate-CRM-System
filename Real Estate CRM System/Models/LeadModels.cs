namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Leads
// ---------------------------------------------------------------------------
public static class LeadTypes
{
    public const string Buyer = "Buyer";
    public const string Seller = "Seller";

    public static readonly string[] All = [Buyer, Seller];

    public static bool IsBuyer(string? type) =>
        !string.IsNullOrWhiteSpace(type) &&
        string.Equals(type.Trim(), Buyer, StringComparison.OrdinalIgnoreCase);

    public static bool IsSeller(string? type) =>
        !string.IsNullOrWhiteSpace(type) &&
        string.Equals(type.Trim(), Seller, StringComparison.OrdinalIgnoreCase);
}

public static class LeadStatuses
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string Qualified = "Qualified";
    public const string Closed = "Closed";
    public const string Lost = "Lost";

    public static readonly string[] All = [New, Contacted, Qualified, Closed, Lost];

    public static bool IsClosedOrLost(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        (string.Equals(status.Trim(), Closed, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(status.Trim(), Lost, StringComparison.OrdinalIgnoreCase));
}

public sealed class LeadDto
{
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = LeadTypes.Buyer;
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = LeadStatuses.New;
    public string? Source { get; set; }
    public string? Notes { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime? AssignedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool IsConverted { get; set; }
    public int? CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public DateTime? ConvertedAt { get; set; }
    public int? ReferredByCustomerId { get; set; }
    public string? ReferredByCustomerCode { get; set; }
    public string? ReferralNotes { get; set; }

    public string FullName => InputValidation.FormatFullName(FirstName, MiddleName, LastName);
}

public sealed class SaveLeadDto
{
    public string? LeadCode { get; set; }
    public string? LeadType { get; set; }
    public string? FirstName { get; set; }
    public string? MiddleName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Status { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
    public int? ReferredByCustomerId { get; set; }
    public string? ReferralNotes { get; set; }
    public bool ClearReferral { get; set; }
}

public sealed class UpdateLeadReferralDto
{
    public int? ReferredByCustomerId { get; set; }
    public string? ReferralNotes { get; set; }
}

public sealed class AssignLeadDto
{
    public string AssignedAgentUserId { get; set; } = string.Empty;
}
