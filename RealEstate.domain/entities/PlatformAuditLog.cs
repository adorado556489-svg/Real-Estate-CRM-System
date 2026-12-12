using System;

namespace RealEstate.domain.entities
{
    public class PlatformAuditLog
    {
        public long PlatformAuditLogId { get; set; }

        public string ActorUserId { get; set; } = string.Empty;

        public string ActorDisplayName { get; set; } = string.Empty;

        public string? ActorEmail { get; set; }

        public string ActorRole { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public string EntityType { get; set; } = string.Empty;

        public string EntityId { get; set; } = string.Empty;

        public int? TargetCompanyId { get; set; }

        public string? EntityDisplayLabel { get; set; }

        public string Description { get; set; } = string.Empty;

        public string? OldValues { get; set; }

        public string? NewValues { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public static class PlatformAuditEntityTypes
    {
        public const string Company = "Company";
        public const string CompanyDatabase = "CompanyDatabase";

        public static readonly string[] All =
        {
            Company,
            CompanyDatabase
        };
    }

    public static class PlatformAuditActions
    {
        public const string CompanyRegistered = "CompanyRegistered";
        public const string CompanyActivated = "CompanyActivated";
        public const string CompanyDeactivated = "CompanyDeactivated";
        public const string CompanyDatabaseRegistered = "CompanyDatabaseRegistered";
        public const string CompanyDatabaseActivated = "CompanyDatabaseActivated";
        public const string CompanyDatabaseDeactivated = "CompanyDatabaseDeactivated";

        public static readonly string[] All =
        {
            CompanyRegistered,
            CompanyActivated,
            CompanyDeactivated,
            CompanyDatabaseRegistered,
            CompanyDatabaseActivated,
            CompanyDatabaseDeactivated
        };
    }
}
