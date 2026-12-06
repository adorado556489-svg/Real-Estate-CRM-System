using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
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
    [InlineData("localhost")]
    [InlineData(".")]
    [InlineData("(local)")]
    [InlineData("127.0.0.1")]
    [InlineData("DESKTOP-GRIM7L7")]
    [InlineData("DESKTOP-R93GCKP")]
    [InlineData("prod-sql.monsterasp.net")]
    [InlineData("some-other-host.database.windows.net")]
    [InlineData("OTHERMACHINE\\SQLEXPRESS")]
    [InlineData("localhost\\SQLEXPRESS")]
    [InlineData(".\\MSSQLSERVER")]
    [InlineData("localhost\\CRMINTEGTEST,1433")]
    [InlineData("OTHERHOST\\CRMINTEGTEST")]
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

    [Theory]
    [InlineData("localhost\\CRMINTEGTEST")]
    [InlineData(".\\CRMINTEGTEST")]
    [InlineData("localhost\\crmintegtest")]
    public void TryValidateEnvironmentGate_AcceptsOnlyDedicatedLocalNamedInstance(string serverName)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => serverName,
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.True(env.TryValidateEnvironmentGate(out var resolvedServer, out _, out _, out var reason));
        Assert.Equal(serverName, resolvedServer);
        Assert.Equal(string.Empty, reason);
    }

    [Theory]
    [InlineData("DESKTOP-R93GCKP", "DESKTOP-R93GCKP", true)]
    [InlineData("desktop-r93gckp", "DESKTOP-R93GCKP", true)]
    [InlineData(" DESKTOP-R93GCKP ", "DESKTOP-R93GCKP", true)]
    [InlineData("OTHER-HOST", "DESKTOP-R93GCKP", false)]
    [InlineData(null, "DESKTOP-R93GCKP", false)]
    [InlineData("", "DESKTOP-R93GCKP", false)]
    [InlineData("DESKTOP-R93GCKP", null, false)]
    public void TryValidateSqlServerMachineIdentity_RequiresMatchingLocalMachineName(
        string? sqlServerMachineName,
        string? localMachineName,
        bool expectedValid)
    {
        var isValid = SqlServerTestEnvironment.TryValidateSqlServerMachineIdentity(
            sqlServerMachineName,
            localMachineName,
            out var error);

        Assert.Equal(expectedValid, isValid);
        if (expectedValid)
        {
            Assert.Equal(string.Empty, error);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    [Theory]
    [InlineData("DESKTOP-R93GCKP", "CRMINTEGTEST", "DESKTOP-R93GCKP", true)]
    [InlineData("desktop-r93gckp", "crmintegtest", "DESKTOP-R93GCKP", true)]
    [InlineData(" DESKTOP-R93GCKP ", " CRMINTEGTEST ", "DESKTOP-R93GCKP", true)]
    [InlineData("DESKTOP-R93GCKP", null, "DESKTOP-R93GCKP", false)]
    [InlineData("DESKTOP-R93GCKP", "", "DESKTOP-R93GCKP", false)]
    [InlineData("DESKTOP-R93GCKP", "SQLEXPRESS", "DESKTOP-R93GCKP", false)]
    [InlineData("OTHER-HOST", "CRMINTEGTEST", "DESKTOP-R93GCKP", false)]
    public void TryValidateDedicatedTestInstanceIdentity_RequiresMatchingMachineAndDedicatedInstanceName(
        string? sqlServerMachineName,
        string? sqlServerInstanceName,
        string? localMachineName,
        bool expectedValid)
    {
        var isValid = SqlServerTestEnvironment.TryValidateDedicatedTestInstanceIdentity(
            sqlServerMachineName,
            sqlServerInstanceName,
            localMachineName,
            out var error);

        Assert.Equal(expectedValid, isValid);
        if (expectedValid)
        {
            Assert.Equal(string.Empty, error);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, true, false)]
    public void TryValidateNoProtectedDatabasesPresent_RejectsProtectedDatabasesOrMissingVisibility(
        bool hasViewAnyDatabasePermission,
        bool masterCrmExists,
        bool tenantCrmAExists,
        bool expectedValid)
    {
        var isValid = SqlServerTestEnvironment.TryValidateNoProtectedDatabasesPresent(
            hasViewAnyDatabasePermission,
            masterCrmExists,
            tenantCrmAExists,
            out var error);

        Assert.Equal(expectedValid, isValid);
        if (expectedValid)
        {
            Assert.Equal(string.Empty, error);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    [Fact]
    public void TryValidateEnvironmentGate_RequiresExplicitOptInFlag()
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => null,
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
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
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.False(env.IsAuthorizedForCleanup("MasterCRM"));
        Assert.False(env.IsAuthorizedForCleanup("TenantCRM_A"));
        Assert.False(env.IsAuthorizedForCleanup("RealEstateCRM_Test_Master_NotCreatedByThisRun"));
        Assert.False(env.IsAuthorizedForCleanup(env.MasterDatabaseName));
    }

    [Fact]
    public async Task CreateDisposableEmptyTestDatabaseAsync_EnforcesGateAndValidatesPurposeTag()
    {
        var disabledEnv = new SqlServerTestEnvironment(_ => null);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            disabledEnv.CreateDisposableEmptyTestDatabaseAsync("MigCodeGen"));
        Assert.Empty(disabledEnv.CreatedDatabases);

        var enabledEnv = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlUserEnvVar => "test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            enabledEnv.CreateDisposableEmptyTestDatabaseAsync("bad;name"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            enabledEnv.CreateDisposableEmptyTestDatabaseAsync("   "));
        Assert.Empty(enabledEnv.CreatedDatabases);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Sql")]
    [InlineData("sql")]
    public void TryValidateEnvironmentGate_DefaultsToSqlAuthAndRequiresCredentials(string? authMode)
    {
        var envWithoutCreds = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => authMode,
            _ => null
        });

        Assert.False(envWithoutCreds.TryValidateEnvironmentGate(out _, out _, out _, out var useWindowsWhenMissing, out var reason));
        Assert.False(useWindowsWhenMissing);
        Assert.Contains(SqlServerTestEnvironment.SqlUserEnvVar, reason, StringComparison.Ordinal);

        var envWithCreds = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => authMode,
            SqlServerTestEnvironment.SqlUserEnvVar => "crm_test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.True(envWithCreds.TryValidateEnvironmentGate(
            out var serverName,
            out var sqlUser,
            out var sqlPassword,
            out var useWindowsAuth,
            out var okReason), okReason);
        Assert.Equal("localhost\\CRMINTEGTEST", serverName);
        Assert.Equal("crm_test_user", sqlUser);
        Assert.Equal("synthetic-only", sqlPassword);
        Assert.False(useWindowsAuth);
        Assert.False(envWithCreds.UseWindowsAuthentication);

        var masterBuilder = new SqlConnectionStringBuilder(envWithCreds.BuildMasterConnectionString());
        Assert.False(masterBuilder.IntegratedSecurity);
        Assert.Equal("crm_test_user", masterBuilder.UserID);
        Assert.Equal("synthetic-only", masterBuilder.Password);
        Assert.True(masterBuilder.Encrypt);
        Assert.True(masterBuilder.TrustServerCertificate);

        var entries = envWithCreds.BuildIsolatedConfigurationEntries("synthetic-jwt-key-0123456789abcdef0123456789abcdef");
        Assert.Equal("crm_test_user", entries[$"TenantCredentials:{envWithCreds.TenantACredentialKey}:UserId"]);
        Assert.Equal("synthetic-only", entries[$"TenantCredentials:{envWithCreds.TenantACredentialKey}:Password"]);
    }

    [Theory]
    [InlineData("Windows", "localhost\\CRMINTEGTEST")]
    [InlineData("windows", ".\\CRMINTEGTEST")]
    public void TryValidateEnvironmentGate_AllowsExplicitWindowsAuthWithoutSqlPasswordAndUsesIntegratedSecurity(
        string authMode,
        string serverName)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => serverName,
            SqlServerTestEnvironment.SqlAuthModeEnvVar => authMode,
            _ => null
        });

        Assert.True(env.TryValidateEnvironmentGate(
            out var resolvedServer,
            out var sqlUser,
            out var sqlPassword,
            out var useWindowsAuth,
            out var failureReason), failureReason);
        Assert.Equal(serverName, resolvedServer);
        Assert.Null(sqlUser);
        Assert.Null(sqlPassword);
        Assert.True(useWindowsAuth);
        Assert.True(env.UseWindowsAuthentication);

        foreach (var connectionString in new[]
                 {
                     env.BuildMasterConnectionString(),
                     env.BuildTenantAConnectionString(),
                     env.BuildTenantBConnectionString(),
                     env.BuildConnectionStringForTestDatabase($"{SqlServerTestEnvironment.RequiredTestDatabasePrefix}Custom_01")
                 })
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            Assert.Equal(serverName, builder.DataSource);
            Assert.True(builder.IntegratedSecurity);
            Assert.True(string.IsNullOrEmpty(builder.UserID));
            Assert.True(string.IsNullOrEmpty(builder.Password));
            Assert.True(builder.Encrypt);
            Assert.True(builder.TrustServerCertificate);
        }

        var entries = env.BuildIsolatedConfigurationEntries("synthetic-jwt-key-0123456789abcdef0123456789abcdef");
        Assert.Contains("ConnectionStrings:MasterCRM", entries.Keys);
        Assert.False(entries.ContainsKey($"TenantCredentials:{env.TenantACredentialKey}:UserId"));
        Assert.False(entries.ContainsKey($"TenantCredentials:{env.TenantACredentialKey}:Password"));
        Assert.False(entries.ContainsKey($"TenantCredentials:{env.TenantBCredentialKey}:UserId"));
        Assert.False(entries.ContainsKey($"TenantCredentials:{env.TenantBCredentialKey}:Password"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    public void TryValidateEnvironmentGate_RejectsWindowsAuthWithoutExplicitOptIn(string? allowFlag)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => allowFlag,
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => "Windows",
            _ => null
        });

        Assert.False(env.TryValidateEnvironmentGate(out _, out _, out _, out var useWindowsAuth, out _));
        Assert.False(useWindowsAuth);
        Assert.Throws<InvalidOperationException>(() => env.BuildMasterConnectionString());
    }

    [Theory]
    [InlineData("DESKTOP-R93GCKP\\CRMINTEGTEST")]
    [InlineData("DESKTOP-R93GCKP")]
    [InlineData("localhost")]
    [InlineData(".")]
    [InlineData("localhost\\SQLEXPRESS")]
    [InlineData("prod-sql.monsterasp.net")]
    public void TryValidateEnvironmentGate_RejectsNonAllowlistedServersEvenInWindowsAuthMode(string serverName)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => serverName,
            SqlServerTestEnvironment.SqlAuthModeEnvVar => "Windows",
            _ => null
        });

        Assert.False(env.TryValidateEnvironmentGate(out _, out _, out _, out var useWindowsAuth, out _));
        Assert.False(useWindowsAuth);
        Assert.Throws<InvalidOperationException>(() => env.BuildMasterConnectionString());
    }

    [Theory]
    [InlineData("Integrated")]
    [InlineData("IntegratedSecurity")]
    [InlineData("Trusted")]
    [InlineData("Entra")]
    [InlineData("InvalidMode")]
    public void TryValidateEnvironmentGate_RejectsInvalidSqlAuthModesFailClosed(string invalidAuthMode)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => invalidAuthMode,
            SqlServerTestEnvironment.SqlUserEnvVar => "crm_test_user",
            SqlServerTestEnvironment.SqlPasswordEnvVar => "synthetic-only",
            _ => null
        });

        Assert.False(env.TryValidateEnvironmentGate(out _, out _, out _, out _, out var failureReason));
        Assert.Contains(SqlServerTestEnvironment.SqlAuthModeEnvVar, failureReason, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => env.BuildMasterConnectionString());
    }

    [Theory]
    [InlineData("MasterCRM")]
    [InlineData("TenantCRM_A")]
    [InlineData("master")]
    [InlineData("OtherDb_123")]
    public void BuildConnectionStringForTestDatabase_AndCleanup_RejectProtectedDatabasesInWindowsAuthMode(string databaseName)
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => "Windows",
            _ => null
        });

        Assert.Throws<InvalidOperationException>(() => env.BuildConnectionStringForTestDatabase(databaseName));
        Assert.False(env.IsAuthorizedForCleanup(databaseName));
        Assert.False(env.IsAuthorizedForCleanup(env.MasterDatabaseName));
    }

    [Fact]
    public async Task WindowsAuthTestTenantDbContextFactory_EnforcesAuthIsolationAndTestDatabaseGuardrails()
    {
        var env = new SqlServerTestEnvironment(key => key switch
        {
            SqlServerTestEnvironment.AllowIntegrationTestsEnvVar => "true",
            SqlServerTestEnvironment.SqlServerEnvVar => "localhost\\CRMINTEGTEST",
            SqlServerTestEnvironment.SqlAuthModeEnvVar => "Windows",
            _ => null
        });
        _ = env.BuildMasterConnectionString();

        var unauthenticatedFactory = new CrmWebApplicationFactory.WindowsAuthTestTenantDbContextFactory(
            env,
            new StubTenantDatabaseResolver(new TenantDatabaseInfo
            {
                CompanyDatabaseId = 1,
                CompanyId = 1,
                ServerName = "localhost\\CRMINTEGTEST",
                DatabaseName = env.TenantADatabaseName,
                CredentialKey = env.TenantACredentialKey
            }),
            new StubAuthenticatedUserAccessor(isAuthenticated: false, userId: null, companyId: null));

        await Assert.ThrowsAsync<TenantAuthenticationRequiredException>(() =>
            unauthenticatedFactory.CreateDbContextAsync(1));

        var crossTenantFactory = new CrmWebApplicationFactory.WindowsAuthTestTenantDbContextFactory(
            env,
            new StubTenantDatabaseResolver(new TenantDatabaseInfo
            {
                CompanyDatabaseId = 2,
                CompanyId = 2,
                ServerName = "localhost\\CRMINTEGTEST",
                DatabaseName = env.TenantBDatabaseName,
                CredentialKey = env.TenantBCredentialKey
            }),
            new StubAuthenticatedUserAccessor(isAuthenticated: true, userId: "user-1", companyId: 1));

        await Assert.ThrowsAsync<TenantAccessForbiddenException>(() =>
            crossTenantFactory.CreateDbContextAsync(2));

        var wrongServerFactory = new CrmWebApplicationFactory.WindowsAuthTestTenantDbContextFactory(
            env,
            new StubTenantDatabaseResolver(new TenantDatabaseInfo
            {
                CompanyDatabaseId = 1,
                CompanyId = 1,
                ServerName = "DESKTOP-R93GCKP\\CRMINTEGTEST",
                DatabaseName = env.TenantADatabaseName,
                CredentialKey = env.TenantACredentialKey
            }),
            new StubAuthenticatedUserAccessor(isAuthenticated: true, userId: "user-1", companyId: 1));

        await Assert.ThrowsAsync<TenantConfigurationException>(() =>
            wrongServerFactory.CreateDbContextAsync(1));

        var protectedDbFactory = new CrmWebApplicationFactory.WindowsAuthTestTenantDbContextFactory(
            env,
            new StubTenantDatabaseResolver(new TenantDatabaseInfo
            {
                CompanyDatabaseId = 1,
                CompanyId = 1,
                ServerName = "localhost\\CRMINTEGTEST",
                DatabaseName = "TenantCRM_A",
                CredentialKey = env.TenantACredentialKey
            }),
            new StubAuthenticatedUserAccessor(isAuthenticated: true, userId: "user-1", companyId: 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protectedDbFactory.CreateDbContextAsync(1));

        var validFactory = new CrmWebApplicationFactory.WindowsAuthTestTenantDbContextFactory(
            env,
            new StubTenantDatabaseResolver(new TenantDatabaseInfo
            {
                CompanyDatabaseId = 1,
                CompanyId = 1,
                ServerName = "localhost\\CRMINTEGTEST",
                DatabaseName = env.TenantADatabaseName,
                CredentialKey = env.TenantACredentialKey
            }),
            new StubAuthenticatedUserAccessor(isAuthenticated: true, userId: "user-1", companyId: 1));

        await using var tenantDb = await validFactory.CreateDbContextAsync(1);
        var tenantBuilder = new SqlConnectionStringBuilder(tenantDb.Database.GetConnectionString()!);
        Assert.Equal("localhost\\CRMINTEGTEST", tenantBuilder.DataSource);
        Assert.Equal(env.TenantADatabaseName, tenantBuilder.InitialCatalog);
        Assert.True(tenantBuilder.IntegratedSecurity);
        Assert.True(string.IsNullOrEmpty(tenantBuilder.UserID));
        Assert.True(string.IsNullOrEmpty(tenantBuilder.Password));
    }

    private sealed class StubTenantDatabaseResolver : ITenantDatabaseResolver
    {
        private readonly TenantDatabaseInfo _databaseInfo;

        public StubTenantDatabaseResolver(TenantDatabaseInfo databaseInfo)
        {
            _databaseInfo = databaseInfo;
        }

        public Task<TenantDatabaseInfo> ResolveAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_databaseInfo);
        }

        public Task<IReadOnlyList<TenantDatabaseSummary>> GetActiveTenantDatabasesAsync(
            int companyId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<TenantDatabaseSummary>>(Array.Empty<TenantDatabaseSummary>());
        }
    }

    private sealed class StubAuthenticatedUserAccessor : IAuthenticatedUserAccessor
    {
        public StubAuthenticatedUserAccessor(bool isAuthenticated, string? userId, int? companyId)
        {
            IsAuthenticated = isAuthenticated;
            UserId = userId;
            CompanyId = companyId;
        }

        public bool IsAuthenticated { get; }

        public string? UserId { get; }

        public int? CompanyId { get; }

        public string? Role => IsAuthenticated ? "Admin" : null;

        public bool IsAdmin => IsAuthenticated;

        public bool IsAgent => false;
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
