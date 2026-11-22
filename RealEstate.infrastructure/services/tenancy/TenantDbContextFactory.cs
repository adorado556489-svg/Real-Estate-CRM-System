using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.tenancy
{
    public class TenantDbContextFactory : ITenantDbContextFactory
    {
        private readonly ITenantDatabaseResolver _tenantDatabaseResolver;
        private readonly IConfiguration _configuration;
        private readonly IAuthenticatedUserAccessor? _authenticatedUserAccessor;

        public TenantDbContextFactory(
            ITenantDatabaseResolver tenantDatabaseResolver,
            IConfiguration configuration,
            IAuthenticatedUserAccessor? authenticatedUserAccessor = null)
        {
            ArgumentNullException.ThrowIfNull(tenantDatabaseResolver);
            ArgumentNullException.ThrowIfNull(configuration);
            _tenantDatabaseResolver = tenantDatabaseResolver;
            _configuration = configuration;
            _authenticatedUserAccessor = authenticatedUserAccessor;
        }

        public async Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default)
        {
            EnsureAuthenticatedCompanyAccess(companyId);

            var databaseInfo = await _tenantDatabaseResolver
                .ResolveAsync(companyId, companyDatabaseId, cancellationToken);

            if (!TenantCredentialKeyValidator.IsValid(databaseInfo.CredentialKey))
            {
                throw new TenantConfigurationException(
                    $"Valid CredentialKey is missing on tenant database registration {databaseInfo.CompanyDatabaseId} for CompanyId {companyId}.",
                    databaseInfo.CompanyDatabaseId);
            }

            var credentialSectionPath = $"TenantCredentials:{databaseInfo.CredentialKey}";
            var userId = _configuration[$"{credentialSectionPath}:UserId"];
            var password = _configuration[$"{credentialSectionPath}:Password"];

            if (string.IsNullOrWhiteSpace(userId))
            {
                throw new TenantConfigurationException(
                    $"Tenant database UserId is missing on tenant database registration {databaseInfo.CompanyDatabaseId} for CompanyId {companyId}.",
                    databaseInfo.CompanyDatabaseId);
            }

            if (string.IsNullOrWhiteSpace(password))
            {
                throw new TenantConfigurationException(
                    $"Tenant database Password is missing on tenant database registration {databaseInfo.CompanyDatabaseId} for CompanyId {companyId}.",
                    databaseInfo.CompanyDatabaseId);
            }

            var encrypt = !bool.TryParse(_configuration[$"{credentialSectionPath}:Encrypt"], out var parsedEncrypt)
                || parsedEncrypt;
            var trustServerCertificate =
                bool.TryParse(
                    _configuration[$"{credentialSectionPath}:TrustServerCertificate"],
                    out var parsedTrustCert)
                && parsedTrustCert;

            var connectionStringBuilder = new SqlConnectionStringBuilder
            {
                DataSource = databaseInfo.ServerName,
                InitialCatalog = databaseInfo.DatabaseName,
                UserID = userId,
                Password = password,
                IntegratedSecurity = false,
                Encrypt = encrypt,
                TrustServerCertificate = trustServerCertificate
            };

            var optionsBuilder = new DbContextOptionsBuilder<TenantCRMdbContext>();
            optionsBuilder.UseSqlServer(connectionStringBuilder.ConnectionString);

            return new TenantCRMdbContext(optionsBuilder.Options);
        }

        private void EnsureAuthenticatedCompanyAccess(int requestedCompanyId)
        {
            if (_authenticatedUserAccessor is null
                || !_authenticatedUserAccessor.IsAuthenticated
                || string.IsNullOrWhiteSpace(_authenticatedUserAccessor.UserId)
                || !_authenticatedUserAccessor.CompanyId.HasValue)
            {
                throw new TenantAuthenticationRequiredException();
            }

            if (_authenticatedUserAccessor.CompanyId.Value != requestedCompanyId)
            {
                throw new TenantAccessForbiddenException(
                    requestedCompanyId,
                    _authenticatedUserAccessor.CompanyId.Value);
            }
        }
    }
}
