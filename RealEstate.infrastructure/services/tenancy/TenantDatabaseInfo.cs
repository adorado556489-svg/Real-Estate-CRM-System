namespace RealEstate.infrastructure.services.tenancy
{
    public sealed class TenantDatabaseInfo
    {
        public int CompanyDatabaseId { get; init; }

        public int CompanyId { get; init; }

        public string ServerName { get; init; } = string.Empty;

        public string DatabaseName { get; init; } = string.Empty;

        public string CredentialKey { get; init; } = string.Empty;
    }
}
