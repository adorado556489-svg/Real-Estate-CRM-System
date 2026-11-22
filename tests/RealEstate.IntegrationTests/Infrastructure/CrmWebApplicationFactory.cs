using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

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
    }
}
