using System;

namespace RealEstate.infrastructure.services.tenancy;

/// <summary>
/// Raised when a tenant database registration or its local credential configuration is invalid or incomplete.
/// Messages omit CredentialKey values, configuration section paths, connection strings, and secrets.
/// </summary>
public sealed class TenantConfigurationException : InvalidOperationException
{
    public int? CompanyDatabaseId { get; }

    public TenantConfigurationException(string message, int? companyDatabaseId = null)
        : base(message)
    {
        CompanyDatabaseId = companyDatabaseId;
    }
}
