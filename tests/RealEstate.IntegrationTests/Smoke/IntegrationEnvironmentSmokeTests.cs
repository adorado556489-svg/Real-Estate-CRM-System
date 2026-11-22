using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using Xunit;

namespace RealEstate.IntegrationTests.Smoke;

public sealed class IntegrationEnvironmentSafetyGuardrailTests
{
    [Fact]
    public void GeneratedDatabaseNames_AreUniqueAndStrictlyPrefixed()
    {
        var env1 = new SqlServerTestEnvironment(_ => null);
        var env2 = new SqlServerTestEnvironment(_ => null);

        Assert.StartsWith(SqlServerTestEnvironment.MasterDatabasePrefix, env1.MasterDatabaseName, StringComparison.Ordinal);
        Assert.StartsWith(SqlServerTestEnvironment.TenantADatabasePrefix, env1.TenantADatabaseName, StringComparison.Ordinal);
        Assert.StartsWith(SqlServerTestEnvironment.TenantBDatabasePrefix, env1.TenantBDatabaseName, StringComparison.Ordinal);

        Assert.NotEqual(env1.MasterDatabaseName, env2.MasterDatabaseName);
        Assert.NotEqual(env1.TenantADatabaseName, env2.TenantADatabaseName);
        Assert.NotEqual(env1.TenantBDatabaseName, env2.TenantBDatabaseName);
    }

    [Theory]
    [InlineData("MasterCRM")]
    [InlineData("mastercrm")]
    [InlineData("TenantCRM_A")]
    [InlineData("master")]
    [InlineData("model")]
    [InlineData("msdb")]
    [InlineData("tempdb")]
    [InlineData("OtherDb_123")]
    [InlineData("RealEstateCRM_Test_Bad;Drop")]
    public void ValidateTestDatabaseName_RejectsProtectedOrImproperlyNamedDatabases(string databaseName)
    {
        Assert.False(SqlServerTestEnvironment.ValidateTestDatabaseName(databaseName, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("prod-sql.monsterasp.net")]
    [InlineData("some-other-host.database.windows.net")]
    [InlineData("OTHERMACHINE\\SQLEXPRESS")]
    public void TryValidateEnvironmentGate_RejectsMissingOrRemoteSqlServers(string? serverName)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => serverName,
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.False(env.TryValidateEnvironmentGate(out _, out _, out _, out _));
    }

    [Fact]
    public void TryValidateEnvironmentGate_RequiresExplicitOptInFlag()
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => null,
            SqlServerTestEnvironment.SqlServerEnvVar => "DESKTOP-GRIM7L7",
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.False(env.TryValidateEnvironmentGate(out _, out _, out _, out _));
    }

    [Fact]
    public void IsAuthorizedForCleanup_RejectsProtectedAndUntrackedDatabases()
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "DESKTOP-GRIM7L7",
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.False(env.IsAuthorizedForCleanup("MasterCRM"));
        Assert.False(env.IsAuthorizedForCleanup("TenantCRM_A"));
        Assert.False(env.IsAuthorizedForCleanup("RealEstateCRM_Test_Master_NotCreatedByThisRun"));
        Assert.False(env.IsAuthorizedForCleanup(env.MasterDatabaseName));
    }
}

[Collection(IntegrationTestCollection.Name)]
public sealed class IntegrationEnvironmentSmokeTests
{
    private readonly IntegrationTestFixture _fixture;

    public IntegrationEnvironmentSmokeTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void TestHost_StartsInTestingEnvironment_WithIsolatedInMemoryConfiguration()
    {
        var hostEnvironment = _fixture.Factory.Services.GetRequiredService<IHostEnvironment>();
        var configuration = _fixture.Factory.Services.GetRequiredService<IConfiguration>() as IConfigurationRoot;

        Assert.Equal("Testing", hostEnvironment.EnvironmentName);
        Assert.NotNull(configuration);

        var providerNames = configuration!.Providers
            .Select(p => p.GetType().Name)
            .ToList();

        Assert.Contains(providerNames, name => name.Contains("MemoryConfigurationProvider", StringComparison.Ordinal));
        Assert.DoesNotContain(providerNames, name => name.Contains("JsonConfigurationProvider", StringComparison.Ordinal));
        Assert.DoesNotContain(providerNames, name => name.Contains("EnvironmentVariablesConfigurationProvider", StringComparison.Ordinal));
        Assert.Equal("RealEstate.IntegrationTests", configuration["Jwt:Issuer"]);
        Assert.Equal("RealEstate.Desktop.IntegrationTests", configuration["Jwt:Audience"]);
        Assert.False(string.IsNullOrWhiteSpace(configuration["Jwt:SigningKey"]));
        Assert.Contains(_fixture.Environment.MasterDatabaseName, configuration.GetConnectionString("MasterCRM"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IsolatedMasterDatabase_CanConnect_AndContainsUniqueSeededRegistrations()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();

        Assert.True(await masterDb.Database.CanConnectAsync());
        Assert.Equal(_fixture.Environment.MasterDatabaseName, masterDb.Database.GetDbConnection().Database);

        var pending = await masterDb.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);

        var registeredDbNames = await masterDb.CompanyDatabases
            .AsNoTracking()
            .Select(cd => cd.DatabaseName)
            .ToListAsync();

        Assert.Contains(_fixture.Environment.TenantADatabaseName, registeredDbNames);
        Assert.Contains(_fixture.Environment.TenantBDatabaseName, registeredDbNames);
        Assert.DoesNotContain("MasterCRM", registeredDbNames);
        Assert.DoesNotContain("TenantCRM_A", registeredDbNames);
    }

    [Fact]
    public async Task IsolatedTenantDatabases_CanBothConnect_AndHaveAllMigrationsApplied()
    {
        var tenantAOptions = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        await using var tenantADb = new TenantCRMdbContext(tenantAOptions);
        Assert.True(await tenantADb.Database.CanConnectAsync());
        Assert.Equal(_fixture.Environment.TenantADatabaseName, tenantADb.Database.GetDbConnection().Database);
        Assert.Empty(await tenantADb.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await tenantADb.Database.GetAppliedMigrationsAsync());

        var tenantBOptions = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantBConnectionString())
            .Options;

        await using var tenantBDb = new TenantCRMdbContext(tenantBOptions);
        Assert.True(await tenantBDb.Database.CanConnectAsync());
        Assert.Equal(_fixture.Environment.TenantBDatabaseName, tenantBDb.Database.GetDbConnection().Database);
        Assert.Empty(await tenantBDb.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await tenantBDb.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public void CleanupTracking_IncludesOnlyDatabasesCreatedByCurrentRun()
    {
        var created = _fixture.Environment.CreatedDatabases;

        Assert.Equal(3, created.Count);
        Assert.Contains(_fixture.Environment.MasterDatabaseName, created);
        Assert.Contains(_fixture.Environment.TenantADatabaseName, created);
        Assert.Contains(_fixture.Environment.TenantBDatabaseName, created);

        Assert.True(_fixture.Environment.IsAuthorizedForCleanup(_fixture.Environment.MasterDatabaseName));
        Assert.True(_fixture.Environment.IsAuthorizedForCleanup(_fixture.Environment.TenantADatabaseName));
        Assert.True(_fixture.Environment.IsAuthorizedForCleanup(_fixture.Environment.TenantBDatabaseName));

        Assert.False(_fixture.Environment.IsAuthorizedForCleanup("MasterCRM"));
        Assert.False(_fixture.Environment.IsAuthorizedForCleanup("TenantCRM_A"));
        Assert.False(_fixture.Environment.IsAuthorizedForCleanup("RealEstateCRM_Test_TenantA_OtherRun"));
    }
}
