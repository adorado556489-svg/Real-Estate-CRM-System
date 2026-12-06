using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.IntegrationTests.Infrastructure;

/// <summary>
/// In-process WebApplicationFactory for RealEstate.api running under Environment "Testing"
/// with all appsettings/User Secrets cleared and replaced by isolated synthetic test configuration.
/// </summary>
public sealed class CrmWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly SqlServerTestEnvironment _environment;
    private readonly string _syntheticJwtSigningKey;

    public CrmWebApplicationFactory(SqlServerTestEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (!environment.IsInitialized)
        {
            throw new InvalidOperationException(
                "SqlServerTestEnvironment must be initialized and migrated before starting CrmWebApplicationFactory.");
        }

        _environment = environment;
        _syntheticJwtSigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.Sources.Clear();
            config.AddInMemoryCollection(_environment.BuildIsolatedConfigurationEntries(_syntheticJwtSigningKey));
        });

        if (_environment.UseWindowsAuthentication)
        {
            // Keep production TenantDbContextFactory unchanged (IntegratedSecurity = false); swap only in test DI
            // when explicit REALESTATE_TEST_SQL_AUTH_MODE=Windows is enabled.
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ITenantDbContextFactory>();
                services.AddScoped<ITenantDbContextFactory>(sp => new WindowsAuthTestTenantDbContextFactory(
                    _environment,
                    sp.GetRequiredService<ITenantDatabaseResolver>(),
                    sp.GetRequiredService<IAuthenticatedUserAccessor>()));
            });
        }
    }

    internal sealed class WindowsAuthTestTenantDbContextFactory : ITenantDbContextFactory
    {
        private readonly SqlServerTestEnvironment _environment;
        private readonly ITenantDatabaseResolver _tenantDatabaseResolver;
        private readonly IAuthenticatedUserAccessor _authenticatedUserAccessor;

        public WindowsAuthTestTenantDbContextFactory(
            SqlServerTestEnvironment environment,
            ITenantDatabaseResolver tenantDatabaseResolver,
            IAuthenticatedUserAccessor authenticatedUserAccessor)
        {
            _environment = environment ?? throw new ArgumentNullException(nameof(environment));
            _tenantDatabaseResolver = tenantDatabaseResolver ?? throw new ArgumentNullException(nameof(tenantDatabaseResolver));
            _authenticatedUserAccessor = authenticatedUserAccessor ?? throw new ArgumentNullException(nameof(authenticatedUserAccessor));
        }

        public async Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default)
        {
            EnsureAuthenticatedCompanyAccess(companyId);

            var databaseInfo = await _tenantDatabaseResolver.ResolveAsync(companyId, companyDatabaseId, cancellationToken);
            if (!TenantCredentialKeyValidator.IsValid(databaseInfo.CredentialKey))
            {
                throw new TenantConfigurationException(
                    $"Invalid tenant credential key '{databaseInfo.CredentialKey}' for CompanyDatabaseId {databaseInfo.CompanyDatabaseId}.",
                    databaseInfo.CompanyDatabaseId);
            }

            if (!SqlServerTestEnvironment.IsAllowlistedLocalServer(databaseInfo.ServerName) ||
                !string.Equals(databaseInfo.ServerName.Trim(), _environment.ServerName, StringComparison.OrdinalIgnoreCase))
            {
                throw new TenantConfigurationException(
                    $"Resolved tenant server '{databaseInfo.ServerName}' does not match initialized allowlisted test server '{_environment.ServerName}'.",
                    databaseInfo.CompanyDatabaseId);
            }

            var connectionString = _environment.BuildConnectionStringForTestDatabase(databaseInfo.DatabaseName);
            var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer(connectionString)
                .Options;

            return new TenantCRMdbContext(options);
        }

        private void EnsureAuthenticatedCompanyAccess(int requestedCompanyId)
        {
            if (!_authenticatedUserAccessor.IsAuthenticated ||
                _authenticatedUserAccessor.CompanyId is null ||
                _authenticatedUserAccessor.UserId is null)
            {
                throw new TenantAuthenticationRequiredException();
            }

            if (_authenticatedUserAccessor.CompanyId.Value != requestedCompanyId)
            {
                throw new TenantAccessForbiddenException(requestedCompanyId, _authenticatedUserAccessor.CompanyId.Value);
            }
        }
    }
}
