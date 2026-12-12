using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class CustomerDocument
    {
        public int CustomerDocumentId { get; set; }

        public string DocumentCode { get; set; } = string.Empty;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        // Null for Lead/Customer-level identity or buyer documents; non-null for property-specific Seller documents.
        public int? PropertyId { get; set; }

        public Property? Property { get; set; }

        public string DocumentType { get; set; } = string.Empty;

        public string Status { get; set; } = CustomerDocumentStatuses.PendingReview;

        public int CurrentVersionNumber { get; set; } = 1;

        public string OriginalFileName { get; set; } = string.Empty;

        // Opaque tenant-scoped storage key resolved on the server; never exposed in API responses.
        public string StoredFileKey { get; set; } = string.Empty;

        public string ContentType { get; set; } = string.Empty;

        public long FileSizeBytes { get; set; }

        public string Sha256Hash { get; set; } = string.Empty;

        public string SecurityScanStatus { get; set; } = DocumentSecurityScanStatuses.Passed;

        public DateTime SecurityScannedAtUtc { get; set; } = DateTime.UtcNow;

        public DateOnly? ExpirationDate { get; set; }

        public string? SubmissionNotes { get; set; }

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string UploadedByUserId { get; set; } = string.Empty;

        public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string? ReviewedByUserId { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }

        public string? ReviewReason { get; set; }

        public string? ReviewNotes { get; set; }

        public DateTime RetentionExpiresAtUtc { get; set; }

        public bool IsDisposed { get; set; }

        public DateTime? DisposedAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAtUtc { get; set; }

        public ICollection<CustomerDocumentVersion> Versions { get; set; } = new List<CustomerDocumentVersion>();

        public ICollection<CustomerDocumentReviewHistory> ReviewHistory { get; set; } = new List<CustomerDocumentReviewHistory>();
    }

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

        public static readonly string[] LeadScoped =
        {
            GovernmentId,
            ProofOfIncomeOrFunds,
            TaxIdentificationDocument,
            BuyerIntentForm
        };

        public static readonly string[] PropertyScoped =
        {
            ProofOfOwnershipTitle,
            AuthorityToSell,
            TaxDeclarationOrReceipt,
            SpaOrCorporateAuthorization
        };

        public static readonly string[] BuyerApplicable =
        {
            GovernmentId,
            ProofOfIncomeOrFunds,
            TaxIdentificationDocument,
            BuyerIntentForm
        };

        public static readonly string[] SellerApplicable =
        {
            GovernmentId,
            ProofOfOwnershipTitle,
            AuthorityToSell,
            TaxDeclarationOrReceipt,
            SpaOrCorporateAuthorization
        };

        public static readonly string[] All =
        {
            GovernmentId,
            ProofOfIncomeOrFunds,
            TaxIdentificationDocument,
            BuyerIntentForm,
            ProofOfOwnershipTitle,
            AuthorityToSell,
            TaxDeclarationOrReceipt,
            SpaOrCorporateAuthorization
        };

        public static bool IsPropertyScoped(string? documentType) =>
            !string.IsNullOrWhiteSpace(documentType) &&
            Array.Exists(PropertyScoped, x => string.Equals(x, documentType.Trim(), StringComparison.OrdinalIgnoreCase));

        public static bool IsValid(string? documentType) =>
            !string.IsNullOrWhiteSpace(documentType) &&
            Array.Exists(All, x => string.Equals(x, documentType.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static class CustomerDocumentStatuses
    {
        public const string PendingReview = "PendingReview";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string ReplacementRequired = "ReplacementRequired";

        public static readonly string[] All =
        {
            PendingReview,
            Approved,
            Rejected,
            ReplacementRequired
        };
    }

    public static class CustomerDocumentHistoryActions
    {
        public const string Submitted = "Submitted";
        public const string Replaced = "Replaced";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string ReplacementRequested = "ReplacementRequested";

        public static readonly string[] All =
        {
            Submitted,
            Replaced,
            Approved,
            Rejected,
            ReplacementRequested
        };
    }

    public static class DocumentSecurityScanStatuses
    {
        public const string Passed = "Passed";
        public const string Rejected = "Rejected";

        public static readonly string[] All =
        {
            Passed,
            Rejected
        };
    }
}
