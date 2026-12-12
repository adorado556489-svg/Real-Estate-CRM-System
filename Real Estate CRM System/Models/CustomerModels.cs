namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Customers & Lead Conversion (matched to CustomerEndpoints.cs / LeadEndpoints.cs)
// ---------------------------------------------------------------------------
public static class CustomerStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public sealed class CustomerDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string CustomerType { get; set; } = LeadTypes.Buyer;
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Notes { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public string ConvertedByUserId { get; set; } = string.Empty;
    public DateTime ConvertedAt { get; set; }
    public string Status { get; set; } = CustomerStatuses.Active;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = LeadTypes.Buyer;
    public string LeadStatus { get; set; } = LeadStatuses.Qualified;
    public string? LeadSource { get; set; }
    public bool LeadIsActive { get; set; } = true;
    public DateTime LeadCreatedAt { get; set; }

    public string FullName => InputValidation.FormatFullName(FirstName, MiddleName, LastName);
}

public sealed class PaginatedCustomersDto
{
    public IReadOnlyList<CustomerDto> Items { get; set; } = Array.Empty<CustomerDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class CustomerQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public string? Search { get; set; }
    public string? CustomerType { get; set; }
    public string? Status { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}
