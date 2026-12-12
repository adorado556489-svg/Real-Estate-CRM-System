namespace RealEstate.api.Contracts;

public sealed class ApproveCustomerDocumentRequest
{
    public int? ExpectedVersionNumber { get; set; }

    public string? ReviewNotes { get; set; }
}

public sealed class RejectCustomerDocumentRequest
{
    public int? ExpectedVersionNumber { get; set; }

    public string? Reason { get; set; }

    public string? ReviewNotes { get; set; }
}

public sealed class RequestDocumentReplacementRequest
{
    public int? ExpectedVersionNumber { get; set; }

    public string? Reason { get; set; }

    public string? ReviewNotes { get; set; }
}

/// <summary>
/// Safe representation of a Lead-scoped or Property-scoped customer verification document.
/// Deliberately excludes internal storage keys, local disk paths, and credentials.
/// </summary>
public sealed class CustomerDocumentSummaryDto
{
    public required int CustomerDocumentId { get; init; }

    public required string DocumentCode { get; init; }

    public required int LeadId { get; init; }

    public required string LeadCode { get; init; }

    public required string LeadType { get; init; }

    public int? CustomerId { get; init; }

    public string? CustomerCode { get; init; }

    public required string CustomerOrLeadName { get; init; }

    public int? PropertyId { get; init; }

    public string? PropertyCode { get; init; }

    public string? PropertyName { get; init; }

    public required string DocumentType { get; init; }

    public required string DocumentTypeLabel { get; init; }

    public required bool IsPropertyScoped { get; init; }

    public required string RequirementLevel { get; init; }

    public required string Status { get; init; }

    public required int CurrentVersionNumber { get; init; }

    public required string OriginalFileName { get; init; }

    public required string ContentType { get; init; }

    public required long FileSizeBytes { get; init; }

    public required string SecurityScanStatus { get; init; }

    public DateOnly? ExpirationDate { get; init; }

    public required bool IsExpired { get; init; }

    public string? SubmissionNotes { get; init; }

    public required string UploadedByUserId { get; init; }

    public required string UploadedByDisplayName { get; init; }

    public required DateTime UploadedAtUtc { get; init; }

    public string? ReviewedByUserId { get; init; }

    public string? ReviewedByDisplayName { get; init; }

    public DateTime? ReviewedAtUtc { get; init; }

    public string? ReviewReason { get; init; }

    public string? ReviewNotes { get; init; }

    public string? AssignedAgentUserId { get; init; }

    public string? AssignedAgentDisplayName { get; init; }

    public required DateTime RetentionExpiresAtUtc { get; init; }

    public required bool IsDisposed { get; init; }

    public DateTime? DisposedAtUtc { get; init; }
}

public sealed class CustomerDocumentChecklistItemDto
{
    public required string DocumentType { get; init; }

    public required string DocumentTypeLabel { get; init; }

    public required bool IsPropertyScoped { get; init; }

    public int? PropertyId { get; init; }

    public string? PropertyCode { get; init; }

    public string? PropertyName { get; init; }

    public required string RequirementLevel { get; init; }

    public required string RequirementReason { get; init; }

    public required bool SupportsExpiration { get; init; }

    public required bool HasSubmission { get; init; }

    public CustomerDocumentSummaryDto? Document { get; init; }
}

public sealed class PropertyVerificationReadinessDto
{
    public required int PropertyId { get; init; }

    public required string PropertyCode { get; init; }

    public required string PropertyName { get; init; }

    public required bool RequiresRepresentativeAuthorization { get; init; }

    public required bool IsReadyForListingApprovalAndPublication { get; init; }

    public required IReadOnlyList<string> MissingOrUnmetRequirements { get; init; }
}

public sealed class CustomerDocumentChecklistResponse
{
    public required int LeadId { get; init; }

    public required string LeadCode { get; init; }

    public required string LeadType { get; init; }

    public int? CustomerId { get; init; }

    public string? CustomerCode { get; init; }

    public required string CustomerOrLeadName { get; init; }

    public required int RequiredCount { get; init; }

    public required int ApprovedRequiredCount { get; init; }

    public required int PendingReviewCount { get; init; }

    public required int RejectedOrReplacementCount { get; init; }

    public required int ExpiredApprovedCount { get; init; }

    public required string VerificationSummary { get; init; }

    public IReadOnlyList<PropertyVerificationReadinessDto> SellerPropertyReadiness { get; init; }
        = Array.Empty<PropertyVerificationReadinessDto>();

    public required IReadOnlyList<CustomerDocumentChecklistItemDto> Items { get; init; }
}

public sealed class PropertyDocumentChecklistResponse
{
    public required int PropertyId { get; init; }

    public required string PropertyCode { get; init; }

    public required string PropertyName { get; init; }

    public int? SellerLeadId { get; init; }

    public string? SellerLeadCode { get; init; }

    public string? SellerName { get; init; }

    public required bool RequiresRepresentativeAuthorization { get; init; }

    public required bool IsReadyForListingApprovalAndPublication { get; init; }

    public required IReadOnlyList<string> MissingOrUnmetRequirements { get; init; }

    public required IReadOnlyList<CustomerDocumentChecklistItemDto> Items { get; init; }
}

public sealed class CustomerDocumentVersionDto
{
    public required int VersionNumber { get; init; }

    public required string OriginalFileName { get; init; }

    public required string ContentType { get; init; }

    public required long FileSizeBytes { get; init; }

    public required string SecurityScanStatus { get; init; }

    public DateOnly? ExpirationDate { get; init; }

    public string? SubmissionNotes { get; init; }

    public required string UploadedByUserId { get; init; }

    public required string UploadedByDisplayName { get; init; }

    public required DateTime UploadedAtUtc { get; init; }

    public required bool IsCurrent { get; init; }

    public DateTime? SupersededAtUtc { get; init; }

    public required DateTime RetentionExpiresAtUtc { get; init; }

    public required bool IsDisposed { get; init; }

    public DateTime? DisposedAtUtc { get; init; }
}

public sealed class CustomerDocumentReviewHistoryDto
{
    public required long HistoryId { get; init; }

    public required int VersionNumber { get; init; }

    public required string Action { get; init; }

    public string? FromStatus { get; init; }

    public required string ToStatus { get; init; }

    public required string ActorUserId { get; init; }

    public required string ActorDisplayName { get; init; }

    public required string ActorRole { get; init; }

    public string? Reason { get; init; }

    public string? Notes { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class CustomerDocumentDetailResponse
{
    public required CustomerDocumentSummaryDto Document { get; init; }

    public required IReadOnlyList<CustomerDocumentVersionDto> Versions { get; init; }

    public required IReadOnlyList<CustomerDocumentReviewHistoryDto> ReviewHistory { get; init; }
}

public sealed class DocumentReviewQueueResponse
{
    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }

    public required IReadOnlyList<CustomerDocumentSummaryDto> Items { get; init; }
}

public sealed class DocumentRetentionPurgeResponse
{
    public required int DisposedVersionCount { get; init; }

    public required int DisposedCurrentDocumentCount { get; init; }

    public required DateTime ExecutedAtUtc { get; init; }
}
