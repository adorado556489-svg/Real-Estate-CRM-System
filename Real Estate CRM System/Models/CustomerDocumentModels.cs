using System.Globalization;

namespace RealEstate.desktop.Models;

/// <summary>
/// Document verification workflow status values returned by RealEstate.api.
/// </summary>
public static class CustomerDocumentStatuses
{
    public const string PendingReview = "PendingReview";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string ReplacementRequired = "ReplacementRequired";
    public const string Expired = "Expired";
    public const string Disposed = "Disposed";
    public const string NotUploaded = "NotUploaded";

    public static readonly IReadOnlyList<string> QueueFilterValues =
    [
        PendingReview,
        Approved,
        Rejected,
        ReplacementRequired,
        Expired,
    ];

    public static string ToDisplayLabel(string? status) =>
        (status ?? string.Empty).Trim() switch
        {
            "" or NotUploaded => "Not Uploaded",
            PendingReview => "Pending Review",
            Approved => "Approved",
            Rejected => "Rejected",
            ReplacementRequired => "Replacement Required",
            Expired => "Expired",
            Disposed => "Disposed",
            var other => other,
        };

    public static string ResolveEffectiveStatus(CustomerDocumentSummaryDto? document)
    {
        if (document is null)
        {
            return NotUploaded;
        }

        if (document.IsDisposed)
        {
            return Disposed;
        }

        if (string.Equals(document.Status, Approved, StringComparison.OrdinalIgnoreCase) && document.IsExpired)
        {
            return Expired;
        }

        return document.Status;
    }

    public static string ResolveEffectiveDisplayLabel(CustomerDocumentSummaryDto? document) =>
        ToDisplayLabel(ResolveEffectiveStatus(document));

    public static bool CanAgentReplace(CustomerDocumentSummaryDto? document) =>
        document is not null &&
        !document.IsDisposed &&
        (string.Equals(document.Status, Rejected, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(document.Status, ReplacementRequired, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Supported customer and seller-property verification document types.
/// </summary>
public static class CustomerDocumentTypes
{
    public const string GovernmentId = "GovernmentId";
    public const string ProofOfIncomeOrFunds = "ProofOfIncomeOrFunds";
    public const string TaxIdentificationDocument = "TaxIdentificationDocument";
    public const string BuyerIntentForm = "BuyerIntentForm";

    public const string ProofOfOwnershipTitle = "ProofOfOwnershipTitle";
    public const string AuthorityToSell = "AuthorityToSell";
    public const string TaxDeclarationOrReceipt = "TaxDeclarationOrReceipt";
    public const string SpaOrCorporateAuthorization = "SpaOrCorporateAuthorization";

    public static readonly IReadOnlyList<string> All =
    [
        GovernmentId,
        ProofOfIncomeOrFunds,
        TaxIdentificationDocument,
        BuyerIntentForm,
        ProofOfOwnershipTitle,
        AuthorityToSell,
        TaxDeclarationOrReceipt,
        SpaOrCorporateAuthorization,
    ];

    public static string ToDisplayLabel(string? documentType) =>
        (documentType ?? string.Empty).Trim() switch
        {
            GovernmentId => "Government-Issued ID",
            ProofOfIncomeOrFunds => "Proof of Income / Source of Funds",
            TaxIdentificationDocument => "TIN / Tax Identification",
            BuyerIntentForm => "Buyer Intent / Reservation Form",
            ProofOfOwnershipTitle => "Proof of Ownership (TCT / CCT)",
            AuthorityToSell => "Authority to Sell / Listing Agreement",
            TaxDeclarationOrReceipt => "Tax Declaration / RPT Receipt",
            SpaOrCorporateAuthorization => "SPA / Corporate Authorization",
            var other when !string.IsNullOrWhiteSpace(other) => other,
            _ => "Document",
        };
}

/// <summary>
/// Checklist requirement classifications for Buyer and Seller documents.
/// </summary>
public static class CustomerDocumentRequirementLevels
{
    public const string Required = "Required";
    public const string Conditional = "Conditional";
    public const string Optional = "Optional";

    public static string ToDisplayLabel(string? level) =>
        (level ?? string.Empty).Trim() switch
        {
            Required => "Required",
            Conditional => "Conditional",
            Optional => "Optional",
            var other when !string.IsNullOrWhiteSpace(other) => other,
            _ => "Optional",
        };
}

/// <summary>
/// Safe display metadata for a Lead-scoped or Property-scoped customer verification document.
/// </summary>
public sealed class CustomerDocumentSummaryDto
{
    public int CustomerDocumentId { get; init; }
    public string DocumentCode { get; init; } = string.Empty;
    public int LeadId { get; init; }
    public string LeadCode { get; init; } = string.Empty;
    public string LeadType { get; init; } = string.Empty;
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public string CustomerOrLeadName { get; init; } = string.Empty;
    public int? PropertyId { get; init; }
    public string? PropertyCode { get; init; }
    public string? PropertyName { get; init; }
    public string DocumentType { get; init; } = string.Empty;
    public string DocumentTypeLabel { get; init; } = string.Empty;
    public bool IsPropertyScoped { get; init; }
    public string RequirementLevel { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int CurrentVersionNumber { get; init; }
    public string OriginalFileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public string SecurityScanStatus { get; init; } = string.Empty;
    public DateOnly? ExpirationDate { get; init; }
    public bool IsExpired { get; init; }
    public string? SubmissionNotes { get; init; }
    public string UploadedByUserId { get; init; } = string.Empty;
    public string UploadedByDisplayName { get; init; } = string.Empty;
    public DateTime UploadedAtUtc { get; init; }
    public string? ReviewedByUserId { get; init; }
    public string? ReviewedByDisplayName { get; init; }
    public DateTime? ReviewedAtUtc { get; init; }
    public string? ReviewReason { get; init; }
    public string? ReviewNotes { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public string? AssignedAgentDisplayName { get; init; }
    public DateTime RetentionExpiresAtUtc { get; init; }
    public bool IsDisposed { get; init; }
    public DateTime? DisposedAtUtc { get; init; }
}

public sealed class CustomerDocumentChecklistItemDto
{
    public string DocumentType { get; init; } = string.Empty;
    public string DocumentTypeLabel { get; init; } = string.Empty;
    public bool IsPropertyScoped { get; init; }
    public int? PropertyId { get; init; }
    public string? PropertyCode { get; init; }
    public string? PropertyName { get; init; }
    public string RequirementLevel { get; init; } = string.Empty;
    public string RequirementReason { get; init; } = string.Empty;
    public bool SupportsExpiration { get; init; }
    public bool HasSubmission { get; init; }
    public CustomerDocumentSummaryDto? Document { get; init; }
}

public sealed class PropertyVerificationReadinessDto
{
    public int PropertyId { get; init; }
    public string PropertyCode { get; init; } = string.Empty;
    public string PropertyName { get; init; } = string.Empty;
    public bool RequiresRepresentativeAuthorization { get; init; }
    public bool IsReadyForListingApprovalAndPublication { get; init; }
    public IReadOnlyList<string> MissingOrUnmetRequirements { get; init; } = [];
}

public sealed class CustomerDocumentChecklistResponseDto
{
    public int LeadId { get; init; }
    public string LeadCode { get; init; } = string.Empty;
    public string LeadType { get; init; } = string.Empty;
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public string CustomerOrLeadName { get; init; } = string.Empty;
    public int RequiredCount { get; init; }
    public int ApprovedRequiredCount { get; init; }
    public int PendingReviewCount { get; init; }
    public int RejectedOrReplacementCount { get; init; }
    public int ExpiredApprovedCount { get; init; }
    public string VerificationSummary { get; init; } = string.Empty;
    public IReadOnlyList<PropertyVerificationReadinessDto> SellerPropertyReadiness { get; init; } = [];
    public IReadOnlyList<CustomerDocumentChecklistItemDto> Items { get; init; } = [];
}

public sealed class PropertyDocumentChecklistResponseDto
{
    public int PropertyId { get; init; }
    public string PropertyCode { get; init; } = string.Empty;
    public string PropertyName { get; init; } = string.Empty;
    public int? SellerLeadId { get; init; }
    public string? SellerLeadCode { get; init; }
    public string? SellerName { get; init; }
    public bool RequiresRepresentativeAuthorization { get; init; }
    public bool IsReadyForListingApprovalAndPublication { get; init; }
    public IReadOnlyList<string> MissingOrUnmetRequirements { get; init; } = [];
    public IReadOnlyList<CustomerDocumentChecklistItemDto> Items { get; init; } = [];
}

public sealed class CustomerDocumentVersionDto
{
    public int VersionNumber { get; init; }
    public string OriginalFileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public string SecurityScanStatus { get; init; } = string.Empty;
    public DateOnly? ExpirationDate { get; init; }
    public string? SubmissionNotes { get; init; }
    public string UploadedByUserId { get; init; } = string.Empty;
    public string UploadedByDisplayName { get; init; } = string.Empty;
    public DateTime UploadedAtUtc { get; init; }
    public bool IsCurrent { get; init; }
    public DateTime? SupersededAtUtc { get; init; }
    public DateTime RetentionExpiresAtUtc { get; init; }
    public bool IsDisposed { get; init; }
    public DateTime? DisposedAtUtc { get; init; }
}

public sealed class CustomerDocumentReviewHistoryDto
{
    public long HistoryId { get; init; }
    public int VersionNumber { get; init; }
    public string Action { get; init; } = string.Empty;
    public string? FromStatus { get; init; }
    public string ToStatus { get; init; } = string.Empty;
    public string ActorUserId { get; init; } = string.Empty;
    public string ActorDisplayName { get; init; } = string.Empty;
    public string ActorRole { get; init; } = string.Empty;
    public string? Reason { get; init; }
    public string? Notes { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}

public sealed class CustomerDocumentDetailResponseDto
{
    public CustomerDocumentSummaryDto Document { get; init; } = new();
    public IReadOnlyList<CustomerDocumentVersionDto> Versions { get; init; } = [];
    public IReadOnlyList<CustomerDocumentReviewHistoryDto> ReviewHistory { get; init; } = [];
}

public sealed class DocumentReviewQueueResponseDto
{
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyList<CustomerDocumentSummaryDto> Items { get; init; } = [];
}

public sealed class ApproveCustomerDocumentRequestDto
{
    public int ExpectedVersionNumber { get; set; }
    public string? ReviewNotes { get; set; }
}

public sealed class RejectCustomerDocumentRequestDto
{
    public int ExpectedVersionNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? ReviewNotes { get; set; }
}

public sealed class RequestDocumentReplacementRequestDto
{
    public int ExpectedVersionNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? ReviewNotes { get; set; }
}

public sealed class DocumentReviewQueueQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 50;

    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
    public string? Status { get; set; } = CustomerDocumentStatuses.PendingReview;
    public string? LeadType { get; set; }
    public string? DocumentType { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string? Search { get; set; }

    public int NormalizedPage => Page < 1 ? DefaultPage : Page;

    public int NormalizedPageSize => Math.Clamp(PageSize, 1, MaxPageSize);
}

public sealed record DocumentContentDownloadResult(
    byte[] Content,
    string ContentType,
    string FileName);

public sealed record CustomerDocumentUploadInput(
    string FilePath,
    string DocumentType,
    int? PropertyId,
    DateOnly? ExpirationDate,
    string? SubmissionNotes);

public sealed record CustomerDocumentReplaceInput(
    string FilePath,
    DateOnly? ExpirationDate,
    string? SubmissionNotes);

/// <summary>
/// Shared display formatting helpers for customer verification documents.
/// </summary>
public static class CustomerDocumentDisplayFormatter
{
    public static string FormatFileSize(long sizeBytes)
    {
        if (sizeBytes < 1024)
        {
            return $"{sizeBytes} B";
        }

        double kb = sizeBytes / 1024d;
        if (kb < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{kb:0.#} KB");
        }

        double mb = kb / 1024d;
        return string.Create(CultureInfo.InvariantCulture, $"{mb:0.##} MB");
    }

    public static string FormatPropertyScope(
        bool isPropertyScoped,
        int? propertyId,
        string? propertyCode,
        string? propertyName)
    {
        if (!isPropertyScoped && !propertyId.HasValue)
        {
            return "Lead-level";
        }

        bool hasCode = !string.IsNullOrWhiteSpace(propertyCode);
        bool hasName = !string.IsNullOrWhiteSpace(propertyName);
        if (hasCode && hasName)
        {
            return $"{propertyCode} — {propertyName}";
        }

        if (hasCode)
        {
            return propertyCode!;
        }

        if (hasName)
        {
            return propertyName!;
        }

        return propertyId.HasValue ? $"Property #{propertyId.Value}" : "Property-specific";
    }

    public static string FormatFeedback(CustomerDocumentSummaryDto? document)
    {
        if (document is null)
        {
            return "—";
        }

        if (!string.IsNullOrWhiteSpace(document.ReviewReason) &&
            !string.IsNullOrWhiteSpace(document.ReviewNotes))
        {
            return $"{document.ReviewReason} ({document.ReviewNotes})";
        }

        if (!string.IsNullOrWhiteSpace(document.ReviewReason))
        {
            return document.ReviewReason!;
        }

        if (!string.IsNullOrWhiteSpace(document.ReviewNotes))
        {
            return document.ReviewNotes!;
        }

        return "—";
    }

    public static string FormatHistoryAction(string? action) =>
        (action ?? string.Empty).Trim() switch
        {
            "Submitted" => "Submitted",
            "Replaced" => "Replaced & Resubmitted",
            "Approved" => "Approved",
            "Rejected" => "Rejected",
            "ReplacementRequested" => "Replacement Requested",
            "Disposed" => "Retention Disposed",
            var other when !string.IsNullOrWhiteSpace(other) => other,
            _ => "Event",
        };

    public static string FormatExpirationDate(DateOnly? expirationDate, bool isExpired)
    {
        if (!expirationDate.HasValue)
        {
            return "—";
        }

        string formatted = expirationDate.Value.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
        return isExpired ? $"{formatted} (Expired)" : formatted;
    }
}
