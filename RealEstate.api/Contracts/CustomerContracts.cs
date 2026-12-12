namespace RealEstate.api.Contracts;

public sealed class CustomerResponse
{
    public required int CustomerId { get; init; }
    public required string CustomerCode { get; init; }
    public required int LeadId { get; init; }
    public required string CustomerType { get; init; }
    public required string FirstName { get; init; }
    public string? MiddleName { get; init; }
    public required string LastName { get; init; }
    public string? Email { get; init; }
    public string? PhoneNumber { get; init; }
    public string? Notes { get; init; }
    public required string AssignedAgentUserId { get; init; }
    public required string ConvertedByUserId { get; init; }
    public required DateTime ConvertedAt { get; init; }
    public required string Status { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }

    // Originating Lead metadata
    public required string LeadCode { get; init; }
    public required string LeadType { get; init; }
    public required string LeadStatus { get; init; }
    public string? LeadSource { get; init; }
    public required bool LeadIsActive { get; init; }
    public required DateTime LeadCreatedAt { get; init; }
}

public sealed class PaginatedCustomersResponse
{
    public required IReadOnlyList<CustomerResponse> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }
    public required int TotalPages { get; init; }
}
