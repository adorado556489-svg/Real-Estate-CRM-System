namespace RealEstate.infrastructure.services.tenancy
{
    /// <summary>
    /// Safe outward summary of an active tenant database registration for login and user profile responses.
    /// Excludes ServerName, DatabaseName, and CredentialKey.
    /// </summary>
    public sealed class TenantDatabaseSummary
    {
        public int CompanyDatabaseId { get; init; }

        public string CompanyCode { get; init; } = string.Empty;

        public string CompanyName { get; init; } = string.Empty;
    }
}
