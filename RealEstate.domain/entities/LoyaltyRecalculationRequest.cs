using System;

namespace RealEstate.domain.entities
{
    public class LoyaltyRecalculationRequest
    {
        public long LoyaltyRecalculationRequestId { get; set; }

        public string Scope { get; set; } = LoyaltyRecalculationScopes.Customer;

        public int? CustomerId { get; set; }

        public Customer? Customer { get; set; }

        public int? LeadId { get; set; }

        public Lead? Lead { get; set; }

        public string DedupKey { get; set; } = string.Empty;

        public string Status { get; set; } = LoyaltyRecalculationRequestStatuses.Pending;

        public string TriggerSource { get; set; } = string.Empty;

        public string? TriggerReferenceId { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string? RequestedByUserId { get; set; }

        public string? Notes { get; set; }

        public int AttemptCount { get; set; }

        public string? LastError { get; set; }

        public Guid? ClaimToken { get; set; }

        public DateTime? LockedUntilUtc { get; set; }

        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

        public DateTime? LastAttemptedAt { get; set; }

        public DateTime? CompletedAt { get; set; }
    }

    public static class LoyaltyRecalculationScopes
    {
        public const string Customer = "Customer";
        public const string Lead = "Lead";
        public const string TenantAll = "TenantAll";

        public static readonly string[] All =
        {
            Customer,
            Lead,
            TenantAll
        };
    }

    public static class LoyaltyRecalculationRequestStatuses
    {
        public const string Pending = "Pending";
        public const string Processing = "Processing";
        public const string Failed = "Failed";
        public const string Completed = "Completed";
        public const string Superseded = "Superseded";

        public static readonly string[] All =
        {
            Pending,
            Processing,
            Failed,
            Completed,
            Superseded
        };

        public static readonly string[] Open =
        {
            Pending,
            Failed
        };

        public static readonly string[] ActiveQueue =
        {
            Pending,
            Processing,
            Failed
        };
    }
}
