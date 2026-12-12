using System;

namespace RealEstate.domain.entities
{
    public class CustomerDocumentVersion
    {
        public int CustomerDocumentVersionId { get; set; }

        public int CustomerDocumentId { get; set; }

        public CustomerDocument CustomerDocument { get; set; } = null!;

        public int VersionNumber { get; set; }

        public string OriginalFileName { get; set; } = string.Empty;

        // Opaque tenant-scoped storage key resolved on the server; never exposed in API responses.
        public string StoredFileKey { get; set; } = string.Empty;

        // Data-Protection-wrapped per-version 256-bit AES-GCM key; cleared to null on disposal and never exposed in DTOs.
        public string? WrappedEncryptionKey { get; set; }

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

        public bool IsCurrent { get; set; }

        public DateTime? SupersededAtUtc { get; set; }

        public DateTime RetentionExpiresAtUtc { get; set; }

        public bool IsDisposed { get; set; }

        public DateTime? DisposedAtUtc { get; set; }
    }
}
