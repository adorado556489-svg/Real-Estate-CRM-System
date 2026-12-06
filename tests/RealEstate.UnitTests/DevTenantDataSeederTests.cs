using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RealEstate.api.Seeding;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class DevTenantDataSeederTests
{
    private const string AdminId = "admin-user-id-001";

    private static readonly IReadOnlyList<string> AgentIds =
    [
        "agent-user-id-001",
        "agent-user-id-002",
        "agent-user-id-003",
        "agent-user-id-004",
        "agent-user-id-005"
    ];

    private static readonly DateTime FixedUtc = new(2026, 11, 23, 8, 30, 0, DateTimeKind.Utc);

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "RealEstate.api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

    private static DevTenantSeedDatasetBuilder.ExistingSeedSnapshot CreateCompleteSnapshot() => new()
    {
        PropertyCodes = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.PropertyCodeFor).ToList(),
        LeadCodes = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.LeadCodeFor).ToList(),
        BuyerInquiryMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.BuyerInquiryMarkerFor).ToList(),
        PropertySubmissionMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.PropertySubmissionMarkerFor).ToList(),
        CustomerInteractionMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.CustomerInteractionMarkerFor).ToList(),
        FollowUpMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.FollowUpMarkerFor).ToList(),
        ViewingAppointmentMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.ViewingAppointmentMarkerFor).ToList(),
        OpportunityCodes = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.OpportunityCodeFor).ToList(),
        OfferMarkers = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.OfferMarkerFor).ToList()
    };

    private static DevTenantSeedDatasetBuilder.ExistingSeedSnapshot CreateEmptySnapshot() => new()
    {
        PropertyCodes = [],
        LeadCodes = [],
        BuyerInquiryMarkers = [],
        PropertySubmissionMarkers = [],
        CustomerInteractionMarkers = [],
        FollowUpMarkers = [],
        ViewingAppointmentMarkers = [],
        OpportunityCodes = [],
        OfferMarkers = []
    };

    // =======================================================================
    // 1. CLI Argument Validation
    // =======================================================================

    [Theory]
    [InlineData(new[] { "--seed-dev-tenant" }, true)]
    [InlineData(new[] { "--SEED-DEV-TENANT", "--dry-run" }, true)]
    [InlineData(new[] { "--bootstrap-company" }, false)]
    [InlineData(new string[0], false)]
    public void IsSeedInvocation_DetectsExplicitFlagOnly(string[] args, bool expected)
    {
        Assert.Equal(expected, DevTenantDataSeederCli.IsSeedInvocation(args));
        Assert.False(DevTenantDataSeederCli.IsSeedInvocation(null));
    }

    [Fact]
    public void TryParseAndValidateArguments_Succeeds_ForValidSpaceAndEqualsSyntax()
    {
        var args1 = new[]
        {
            "--seed-dev-tenant",
            "--company-code", "COMP-TEST-002",
            "--database-name", "TenantCRM_A"
        };

        Assert.True(DevTenantDataSeederCli.TryParseAndValidateArguments(args1, out var opt1, out var err1));
        Assert.Empty(err1);
        Assert.NotNull(opt1);
        Assert.Equal("COMP-TEST-002", opt1!.CompanyCode);
        Assert.Equal("TenantCRM_A", opt1.DatabaseName);
        Assert.False(opt1.DryRun);

        var args2 = new[]
        {
            "--seed-dev-tenant",
            "--company-code=COMP-TEST-002",
            "--database-name=TenantCRM_A",
            "--dry-run"
        };

        Assert.True(DevTenantDataSeederCli.TryParseAndValidateArguments(args2, out var opt2, out var err2));
        Assert.Empty(err2);
        Assert.NotNull(opt2);
        Assert.True(opt2!.DryRun);
    }

    [Theory]
    [InlineData("--seed-dev-tenant")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-001 --database-name TenantCRM_A")]
    [InlineData("--seed-dev-tenant --company-code comp-test-002 --database-name TenantCRM_A")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-002 --database-name MasterCRM")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-002 --database-name tenantcrm_a")]
    [InlineData("--seed-dev-tenant --company-code --dry-run --database-name TenantCRM_A")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-002 --database-name TenantCRM_A --dry-run --dry-run")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-002 --database-name TenantCRM_A --dry-run=true")]
    [InlineData("--seed-dev-tenant --company-code COMP-TEST-002 --database-name TenantCRM_A --unknown-flag foo")]
    [InlineData("--seed-dev-tenant COMP-TEST-002 TenantCRM_A")]
    public void TryParseAndValidateArguments_Fails_OnMissingMismatchedOrInvalidOptions(string rawCommandLine)
    {
        var args = rawCommandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var ok = DevTenantDataSeederCli.TryParseAndValidateArguments(args, out var options, out var errors);

        Assert.False(ok);
        Assert.Null(options);
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData("--password", "abc")]
    [InlineData("--admin-password=abc")]
    [InlineData("--connection-string", "Server=.")]
    [InlineData("--secret=xyz")]
    [InlineData("--jwt-token=xyz")]
    [InlineData("--credential=xyz")]
    [InlineData("-p", "abc")]
    public void ContainsForbiddenSecretArgument_RejectsAllSecretFlags(params string[] extraArgs)
    {
        var args = new[] { "--seed-dev-tenant" }.Concat(extraArgs).ToArray();
        Assert.True(DevTenantDataSeederCli.ContainsForbiddenSecretArgument(args));
    }

    [Fact]
    public async Task RunAsync_WithHelpFlag_PrintsUsageAndReturnsZero()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await DevTenantDataSeederCli.RunAsync(
            ["--seed-dev-tenant", "--help"],
            provider,
            new FakeHostEnvironment(Environments.Development),
            stdout,
            stderr);

        Assert.Equal(0, exitCode);
        Assert.Contains("--seed-dev-tenant", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("--dry-run", stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, stderr.ToString());
    }

    // =======================================================================
    // 2. Environment & Database-Target Safety Guards
    // =======================================================================

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task RunAsync_RejectsNonDevelopmentEnvironmentsBeforeTouchingDatabase(string envName)
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await DevTenantDataSeederCli.RunAsync(
            ["--seed-dev-tenant", "--company-code", "COMP-TEST-002", "--database-name", "TenantCRM_A", "--dry-run"],
            provider,
            new FakeHostEnvironment(envName),
            stdout,
            stderr);

        Assert.Equal(1, exitCode);
        Assert.Contains("Development", stderr.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    [Theory]
    [InlineData(".", true)]
    [InlineData(@".\SQLEXPRESS", true)]
    [InlineData("localhost", true)]
    [InlineData("localhost,1433", true)]
    [InlineData(@"localhost\SQLEXPRESS", true)]
    [InlineData("(local)", true)]
    [InlineData(@"(local)\MSSQLSERVER", true)]
    [InlineData(@"(localdb)\MSSQLLocalDB", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.1,1433", true)]
    [InlineData("::1", true)]
    [InlineData("[::1]", true)]
    [InlineData("[::1],1433", true)]
    [InlineData("tcp:localhost,1433", true)]
    [InlineData("lpc:DESKTOP-R93GCKP", true)]
    [InlineData(@"np:\\.\pipe\MSSQL$SQLEXPRESS\sql\query", true)]
    [InlineData("DESKTOP-R93GCKP", true)]
    [InlineData(@"DESKTOP-R93GCKP\SQLEXPRESS", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("(localdb)", false)]
    [InlineData("DESKTOP-OTHER", false)]
    [InlineData("DESKTOP-R93GCKP.corp.example.com", false)]
    [InlineData("myserver.database.windows.net", false)]
    [InlineData("192.168.1.50", false)]
    [InlineData("10.0.0.5,1433", false)]
    [InlineData("127.0.0.2", false)]
    [InlineData("localhost.attacker.invalid", false)]
    [InlineData("localhost,99999", false)]
    [InlineData(@"np:\\remote-host\pipe\sql\query", false)]
    [InlineData(@"np:\\.\pipe\", false)]
    [InlineData(@"localhost\SQLEXPRESS;Initial Catalog=OtherDb", false)]
    [InlineData(@"(localdb)\MSSQLLocalDB;Initial Catalog=OtherDb", false)]
    public void IsLocalSqlServerTarget_EnforcesStrictLocalAllowlist(string? serverName, bool expected)
    {
        var actual = DevTenantDataSeederCli.IsLocalSqlServerTarget(serverName, localMachineName: "DESKTOP-R93GCKP");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ValidateMasterConnectionString_RejectsMissingMalformedAndRemoteTargetsWithoutLeaking()
    {
        var emptyConfig = BuildConfig([]);
        Assert.NotNull(DevTenantDataSeederCli.ValidateMasterConnectionString(emptyConfig));

        var remoteConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                "Server=tcp:prod-sql.database.windows.net,1433;Initial Catalog=MasterCRM;User ID=secret_user;Password=secret_pass;"
        });

        var remoteErr = DevTenantDataSeederCli.ValidateMasterConnectionString(remoteConfig, "DESKTOP-R93GCKP");
        Assert.NotNull(remoteErr);
        Assert.Contains("remote", remoteErr!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prod-sql.database.windows.net", remoteErr, StringComparison.Ordinal);
        Assert.DoesNotContain("secret_user", remoteErr, StringComparison.Ordinal);
        Assert.DoesNotContain("secret_pass", remoteErr, StringComparison.Ordinal);

        var wrongCatalogConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                "Server=DESKTOP-R93GCKP;Database=MasterCRM_Other;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;"
        });

        var wrongCatalogErr = DevTenantDataSeederCli.ValidateMasterConnectionString(wrongCatalogConfig, "DESKTOP-R93GCKP");
        Assert.NotNull(wrongCatalogErr);
        Assert.Contains("MasterCRM", wrongCatalogErr!, StringComparison.Ordinal);
        Assert.DoesNotContain("MasterCRM_Other", wrongCatalogErr, StringComparison.Ordinal);

        var tenantCatalogConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                "Server=DESKTOP-R93GCKP;Database=TenantCRM_A;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;"
        });
        Assert.NotNull(DevTenantDataSeederCli.ValidateMasterConnectionString(tenantCatalogConfig, "DESKTOP-R93GCKP"));

        var failoverConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                "Server=DESKTOP-R93GCKP;Database=MasterCRM;Failover Partner=backup.database.windows.net;Integrated Security=True;"
        });
        var failoverErr = DevTenantDataSeederCli.ValidateMasterConnectionString(failoverConfig, "DESKTOP-R93GCKP");
        Assert.NotNull(failoverErr);
        Assert.Contains("FailoverPartner", failoverErr!, StringComparison.Ordinal);
        Assert.DoesNotContain("backup.database.windows.net", failoverErr, StringComparison.Ordinal);

        var attachDbConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                @"Server=(localdb)\MSSQLLocalDB;Database=MasterCRM;AttachDbFilename=C:\temp\rogue.mdf;Integrated Security=True;"
        });
        var attachErr = DevTenantDataSeederCli.ValidateMasterConnectionString(attachDbConfig, "DESKTOP-R93GCKP");
        Assert.NotNull(attachErr);
        Assert.Contains("AttachDbFilename", attachErr!, StringComparison.Ordinal);
        Assert.DoesNotContain("rogue.mdf", attachErr, StringComparison.Ordinal);

        var validConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MasterCRM"] =
                "Server=DESKTOP-R93GCKP;Database=MasterCRM;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;"
        });

        Assert.True(DevTenantDataSeederCli.TryValidateMasterConnectionString(
            validConfig,
            out var masterDataSource,
            out var validErr,
            "DESKTOP-R93GCKP"));
        Assert.Null(validErr);
        Assert.Equal("DESKTOP-R93GCKP", masterDataSource);
    }

    [Theory]
    [InlineData("DESKTOP-R93GCKP", "localhost", true)]
    [InlineData("DESKTOP-R93GCKP", ".", true)]
    [InlineData("DESKTOP-R93GCKP", "127.0.0.1", true)]
    [InlineData("DESKTOP-R93GCKP", "tcp:localhost,1433", true)]
    [InlineData("DESKTOP-R93GCKP", "[::1],1433", true)]
    [InlineData(@".\SQLEXPRESS", @"DESKTOP-R93GCKP\SQLEXPRESS", true)]
    [InlineData(@"(localdb)\MSSQLLocalDB", @"(localdb)\MSSQLLocalDB", true)]
    [InlineData("DESKTOP-R93GCKP", @".\SQLEXPRESS", false)]
    [InlineData("DESKTOP-R93GCKP", @"(localdb)\MSSQLLocalDB", false)]
    [InlineData("DESKTOP-R93GCKP", "localhost,1434", false)]
    [InlineData(@".\SQLEXPRESS", @".\MSSQLSERVER01", false)]
    [InlineData("DESKTOP-R93GCKP", @"np:\\.\pipe\sql\query", false)]
    public void AreMatchingLocalSqlServerInstances_EnforcesCanonicalLocalInstanceMatch(
        string masterServer,
        string tenantServer,
        bool expectedMatch)
    {
        var actual = DevTenantDataSeederCli.AreMatchingLocalSqlServerInstances(
            masterServer,
            tenantServer,
            localMachineName: "DESKTOP-R93GCKP");

        Assert.Equal(expectedMatch, actual);
    }

    [Fact]
    public void BuildValidatedTenantConnectionString_EnforcesGuardsAndNeverLeaksSecrets()
    {
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["TenantCredentials:localtenant:UserId"] = "synthetic_tenant_login",
            ["TenantCredentials:localtenant:Password"] = "SyntheticSecret!123",
            ["TenantCredentials:localtenant:TrustServerCertificate"] = "true"
        });

        // Remote target rejected without exposing server name or secrets
        Assert.False(DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
            config,
            "remote.database.windows.net",
            "TenantCRM_A",
            "localtenant",
            out _,
            out var remoteErr,
            "DESKTOP-R93GCKP"));
        Assert.DoesNotContain("remote.database.windows.net", remoteErr!, StringComparison.Ordinal);
        Assert.DoesNotContain("SyntheticSecret", remoteErr, StringComparison.Ordinal);

        // Wrong database rejected
        Assert.False(DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
            config,
            "DESKTOP-R93GCKP",
            "MasterCRM",
            "localtenant",
            out _,
            out _,
            "DESKTOP-R93GCKP"));

        // Mismatched local SQL Server instance rejected
        Assert.False(DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
            config,
            "DESKTOP-R93GCKP",
            "TenantCRM_A",
            "localtenant",
            out _,
            out var mismatchErr,
            "DESKTOP-R93GCKP",
            expectedMasterDataSource: @".\SQLEXPRESS"));
        Assert.Contains("does not match", mismatchErr!, StringComparison.Ordinal);

        // Invalid credential key rejected without leaking key
        Assert.False(DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
            config,
            "DESKTOP-R93GCKP",
            "TenantCRM_A",
            "Invalid:Key",
            out _,
            out var keyErr,
            "DESKTOP-R93GCKP"));
        Assert.DoesNotContain("Invalid:Key", keyErr!, StringComparison.Ordinal);

        // Valid matching local target succeeds with SQL auth and safe defaults
        Assert.True(DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
            config,
            "localhost",
            "TenantCRM_A",
            "localtenant",
            out var connStr,
            out var okErr,
            "DESKTOP-R93GCKP",
            expectedMasterDataSource: "DESKTOP-R93GCKP"));
        Assert.Null(okErr);

        var csb = new SqlConnectionStringBuilder(connStr);
        Assert.Equal("localhost", csb.DataSource);
        Assert.Equal("TenantCRM_A", csb.InitialCatalog);
        Assert.False(csb.IntegratedSecurity);
        Assert.True(csb.Encrypt);
        Assert.True(csb.TrustServerCertificate);
    }

    // =======================================================================
    // 3. Required Admin / Agent Count Validation
    // =======================================================================

    [Fact]
    public void ValidateCompanyUsers_SucceedsForExact1AdminAnd5Agents_WithDeterministicEmailOrder()
    {
        var users = new List<DevTenantDataSeederCli.MasterUserRoleRecord>
        {
            new("agent-id-5", "agent5@gmail.com", [AppRoles.Agent]),
            new("agent-id-2", "agent2@gmail.com", [AppRoles.Agent]),
            new("admin-id-1", "admin@gmail.com", [AppRoles.Admin]),
            new("agent-id-1", "agent1@gmail.com", [AppRoles.Agent]),
            new("agent-id-4", "agent4@gmail.com", [AppRoles.Agent]),
            new("agent-id-3", "agent3@gmail.com", [AppRoles.Agent])
        };

        var ok = DevTenantDataSeederCli.ValidateCompanyUsers(users, out var resolved, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(resolved);
        Assert.Equal("admin-id-1", resolved!.AdminUserId);
        Assert.Equal(
            ["agent-id-1", "agent-id-2", "agent-id-3", "agent-id-4", "agent-id-5"],
            resolved.AgentUserIds);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(2, 5)]
    [InlineData(1, 4)]
    [InlineData(1, 6)]
    public void ValidateCompanyUsers_RejectsWrongAdminOrAgentCounts(int adminCount, int agentCount)
    {
        var users = new List<DevTenantDataSeederCli.MasterUserRoleRecord>();
        for (var i = 1; i <= adminCount; i++)
            users.Add(new($"admin-{i}", $"admin{i}@gmail.com", [AppRoles.Admin]));
        for (var i = 1; i <= agentCount; i++)
            users.Add(new($"agent-{i}", $"agent{i}@gmail.com", [AppRoles.Agent]));

        var ok = DevTenantDataSeederCli.ValidateCompanyUsers(users, out var resolved, out var error);

        Assert.False(ok);
        Assert.Null(resolved);
        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateCompanyUsers_RejectsMultiRoleAndUnsupportedRoleUsers()
    {
        var dualRoleUsers = new List<DevTenantDataSeederCli.MasterUserRoleRecord>
        {
            new("admin-1", "admin@gmail.com", [AppRoles.Admin]),
            new("agent-1", "agent1@gmail.com", [AppRoles.Agent, AppRoles.Admin]),
            new("agent-2", "agent2@gmail.com", [AppRoles.Agent]),
            new("agent-3", "agent3@gmail.com", [AppRoles.Agent]),
            new("agent-4", "agent4@gmail.com", [AppRoles.Agent]),
            new("agent-5", "agent5@gmail.com", [AppRoles.Agent])
        };

        Assert.False(DevTenantDataSeederCli.ValidateCompanyUsers(dualRoleUsers, out _, out var err1));
        Assert.Contains("exactly one assigned role", err1!, StringComparison.OrdinalIgnoreCase);

        var unsupportedUsers = new List<DevTenantDataSeederCli.MasterUserRoleRecord>
        {
            new("admin-1", "admin@gmail.com", [AppRoles.Admin]),
            new("agent-1", "agent1@gmail.com", ["Manager"]),
            new("agent-2", "agent2@gmail.com", [AppRoles.Agent]),
            new("agent-3", "agent3@gmail.com", [AppRoles.Agent]),
            new("agent-4", "agent4@gmail.com", [AppRoles.Agent]),
            new("agent-5", "agent5@gmail.com", [AppRoles.Agent])
        };

        Assert.False(DevTenantDataSeederCli.ValidateCompanyUsers(unsupportedUsers, out _, out var err2));
        Assert.Contains("unsupported role", err2!, StringComparison.OrdinalIgnoreCase);
    }

    // =======================================================================
    // 4. Deterministic Record Identifiers
    // =======================================================================

    [Fact]
    public void BuildAndValidate_ProducesDeterministicIdentifiersWithoutCollidingWithManualCode101()
    {
        var datasetA = DevTenantSeedDatasetBuilder.BuildAndValidate(AdminId, AgentIds, FixedUtc);
        var datasetB = DevTenantSeedDatasetBuilder.BuildAndValidate(AdminId, AgentIds, FixedUtc);

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-PROP-{i:00}"),
            datasetA.Properties.Select(p => p.PropertyCode));
        Assert.DoesNotContain(datasetA.Properties, p => p.PropertyCode == "101");

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-LEAD-{i:00}"),
            datasetA.Leads.Select(l => l.LeadCode));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-OPP-{i:00}"),
            datasetA.SalesOpportunities.Select(o => o.OpportunityCode));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-INQ-{i:00}"),
            datasetA.BuyerInquiries.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.Message, DevTenantSeedDatasetBuilder.BuyerInquiryMarkerPrefix)));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-SUB-{i:00}"),
            datasetA.PropertySubmissions.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.Description, DevTenantSeedDatasetBuilder.PropertySubmissionMarkerPrefix)));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-INT-{i:00}"),
            datasetA.CustomerInteractions.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.Notes, DevTenantSeedDatasetBuilder.CustomerInteractionMarkerPrefix)));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-FUP-{i:00}"),
            datasetA.FollowUpActivities.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.Description, DevTenantSeedDatasetBuilder.FollowUpMarkerPrefix)));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-APT-{i:00}"),
            datasetA.ViewingAppointments.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.Notes, DevTenantSeedDatasetBuilder.ViewingAppointmentMarkerPrefix)));

        Assert.Equal(
            Enumerable.Range(1, 30).Select(i => $"DEV-OFR-{i:00}"),
            datasetA.Offers.Select(x =>
                DevTenantSeedDatasetBuilder.ExtractBracketMarker(x.TermsAndConditions, DevTenantSeedDatasetBuilder.OfferMarkerPrefix)));

        Assert.Equal(datasetA.Properties.Select(p => p.PropertyCode), datasetB.Properties.Select(p => p.PropertyCode));
        Assert.Equal(datasetA.Properties.Select(p => p.Price), datasetB.Properties.Select(p => p.Price));
        Assert.Equal(datasetA.Offers.Select(o => o.OfferAmount), datasetB.Offers.Select(o => o.OfferAmount));
    }

    // =======================================================================
    // 5. Dataset Relationship & Lifecycle Consistency
    // =======================================================================

    [Theory]
    [InlineData("2026-11-23T00:01:00Z")]
    [InlineData("2026-11-23T12:30:00Z")]
    [InlineData("2026-11-23T23:55:00Z")]
    public void BuildAndValidate_SatisfiesAll270CountsAgentDistributionAndLifecycleRules(string isoUtc)
    {
        var refUtc = DateTime.Parse(isoUtc, null, System.Globalization.DateTimeStyles.RoundtripKind);
        var dataset = DevTenantSeedDatasetBuilder.BuildAndValidate(AdminId, AgentIds, refUtc);

        Assert.Equal(30, dataset.Properties.Count);
        Assert.Equal(30, dataset.Leads.Count);
        Assert.Equal(30, dataset.BuyerInquiries.Count);
        Assert.Equal(30, dataset.PropertySubmissions.Count);
        Assert.Equal(30, dataset.CustomerInteractions.Count);
        Assert.Equal(30, dataset.FollowUpActivities.Count);
        Assert.Equal(30, dataset.ViewingAppointments.Count);
        Assert.Equal(30, dataset.SalesOpportunities.Count);
        Assert.Equal(30, dataset.Offers.Count);
        Assert.Equal(270, dataset.TotalCount);

        var errors = DevTenantSeedDatasetBuilder.ValidateDataset(dataset, AdminId, AgentIds, dataset.ReferenceUtc);
        Assert.Empty(errors);

        // Verify expected module distributions across statuses/stages/types
        Assert.Equal(18, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.Published));
        Assert.Equal(4, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.Approved));
        Assert.Equal(3, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.PendingReview));
        Assert.Equal(2, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.Draft));
        Assert.Equal(2, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.Rejected));
        Assert.Equal(1, dataset.Properties.Count(p => p.ListingStatus == PropertyListingStatuses.Unpublished));

        Assert.Equal(20, dataset.Leads.Count(l => l.LeadType == LeadTypes.Buyer));
        Assert.Equal(10, dataset.Leads.Count(l => l.LeadType == LeadTypes.Seller));

        Assert.Equal(15, dataset.FollowUpActivities.Count(f => f.Status == FollowUpStatuses.Pending));
        Assert.Equal(10, dataset.FollowUpActivities.Count(f => f.Status == FollowUpStatuses.Completed));
        Assert.Equal(5, dataset.FollowUpActivities.Count(f => f.Status == FollowUpStatuses.Cancelled));

        Assert.Equal(8, dataset.ViewingAppointments.Count(v => v.Status == ViewingAppointmentStatuses.Scheduled));
        Assert.Equal(7, dataset.ViewingAppointments.Count(v => v.Status == ViewingAppointmentStatuses.Confirmed));
        Assert.Equal(8, dataset.ViewingAppointments.Count(v => v.Status == ViewingAppointmentStatuses.Completed));
        Assert.Equal(4, dataset.ViewingAppointments.Count(v => v.Status == ViewingAppointmentStatuses.Cancelled));
        Assert.Equal(3, dataset.ViewingAppointments.Count(v => v.Status == ViewingAppointmentStatuses.NoShow));

        Assert.Equal(5, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Won));
        Assert.Equal(5, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Negotiation));
        Assert.Equal(5, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Viewing));
        Assert.Equal(3, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Qualified));
        Assert.Equal(2, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Prospecting));
        Assert.Equal(5, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Lost));
        Assert.Equal(2, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.OnHold));
        Assert.Equal(3, dataset.SalesOpportunities.Count(o => o.Stage == SalesOpportunityStages.Cancelled));

        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Accepted));
        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Submitted));
        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Draft));
        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Rejected));
        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Expired));
        Assert.Equal(5, dataset.Offers.Count(o => o.Status == OfferStatuses.Withdrawn));

        Assert.Equal(25, dataset.BuyerInquiries.Count(bi => bi.Property is not null));
        Assert.Equal(5, dataset.BuyerInquiries.Count(bi => bi.Property is null));

        foreach (var acceptedOffer in dataset.Offers.Where(o => o.Status == OfferStatuses.Accepted))
        {
            Assert.NotNull(acceptedOffer.SubmittedAt);
            Assert.NotNull(acceptedOffer.RespondedAt);
            Assert.True(acceptedOffer.RespondedAt > acceptedOffer.SubmittedAt);
            Assert.Equal(acceptedOffer.SalesOpportunity.ClosedAt, acceptedOffer.RespondedAt);
            Assert.Equal(acceptedOffer.SalesOpportunity.ClosedAmount, acceptedOffer.OfferAmount);
        }

        // Verify even distribution (6 per Agent) across all 5 Agents in every module
        foreach (var agentId in AgentIds)
        {
            Assert.Equal(6, dataset.Properties.Count(x => x.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.Leads.Count(x => x.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.BuyerInquiries.Count(x => x.Lead.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.PropertySubmissions.Count(x => x.Lead.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.CustomerInteractions.Count(x => x.RecordedByUserId == agentId));
            Assert.Equal(6, dataset.FollowUpActivities.Count(x => x.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.ViewingAppointments.Count(x => x.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.SalesOpportunities.Count(x => x.AssignedAgentUserId == agentId));
            Assert.Equal(6, dataset.Offers.Count(x => x.SalesOpportunity.AssignedAgentUserId == agentId));
        }
    }

    [Fact]
    public void ValidateDataset_DetectsInjectedLifecycleAndConstraintViolations()
    {
        // 1. Overlapping active viewing appointments
        var overlapDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        var activeAppts = overlapDataset.ViewingAppointments
            .Where(v => v.Status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed)
            .ToList();
        activeAppts[5].ScheduledStartAt = activeAppts[0].ScheduledStartAt;
        activeAppts[5].ScheduledEndAt = activeAppts[0].ScheduledEndAt;
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(overlapDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("Overlapping active ViewingAppointments", StringComparison.Ordinal));

        // 2. Won opportunity ClosedAmount mismatch with Accepted Offer
        var wonMismatchDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        wonMismatchDataset.SalesOpportunities.First(o => o.Stage == SalesOpportunityStages.Won).ClosedAmount += 100m;
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(wonMismatchDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("ClosedAmount", StringComparison.Ordinal));

        // 3. Cancelled opportunity with non-null SubmittedAt on Offer
        var cancelledSubmittedDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        var cancelledOffer = cancelledSubmittedDataset.Offers.First(o => o.SalesOpportunity.Stage == SalesOpportunityStages.Cancelled);
        cancelledOffer.SubmittedAt = FixedUtc.AddDays(-5);
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(cancelledSubmittedDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("Cancelled opportunity", StringComparison.Ordinal));

        // 4. Completed follow-up missing CompletedAt
        var followUpDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        followUpDataset.FollowUpActivities.First(f => f.Status == FollowUpStatuses.Completed).CompletedAt = null;
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(followUpDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("CompletedAt", StringComparison.Ordinal));

        // 5. Expired offer with non-past ExpirationDate
        var expiredOfferDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        expiredOfferDataset.Offers.First(o => o.Status == OfferStatuses.Expired).ExpirationDate = DateOnly.FromDateTime(FixedUtc);
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(expiredOfferDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("Expired Offer", StringComparison.Ordinal));

        // 6. Accepted offer RespondedAt mismatch with Won opportunity ClosedAt
        var closedAtMismatchDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        var acceptedOffer = closedAtMismatchDataset.Offers.First(o => o.Status == OfferStatuses.Accepted);
        acceptedOffer.RespondedAt = acceptedOffer.RespondedAt!.Value.AddMinutes(5);
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(closedAtMismatchDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("RespondedAt", StringComparison.Ordinal) && e.Contains("ClosedAt", StringComparison.Ordinal));

        // 7. Accepted/Rejected offer with RespondedAt not strictly later than SubmittedAt
        var respondedOrderDataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        var rejectedOffer = respondedOrderDataset.Offers.First(o => o.Status == OfferStatuses.Rejected);
        rejectedOffer.RespondedAt = rejectedOffer.SubmittedAt!.Value;
        Assert.Contains(
            DevTenantSeedDatasetBuilder.ValidateDataset(respondedOrderDataset, AdminId, AgentIds, FixedUtc),
            e => e.Contains("RespondedAt later than SubmittedAt", StringComparison.Ordinal));
    }

    // =======================================================================
    // 6. Idempotency & Incomplete-Seed Detection
    // =======================================================================

    [Fact]
    public void EvaluateSeedState_IdentifiesNotSeededAndAlreadySeeded()
    {
        var emptyEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(CreateEmptySnapshot());
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.NotSeeded, emptyEval.State);
        Assert.Empty(emptyEval.DiagnosticMessages);

        var completeEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(CreateCompleteSnapshot());
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.AlreadySeeded, completeEval.State);
        Assert.Empty(completeEval.DiagnosticMessages);
    }

    [Fact]
    public void EvaluateSeedState_DetectsPartialMissingDuplicateAndUnexpectedSeeds()
    {
        // Partial seed (only Properties populated)
        var partial = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = Enumerable.Range(1, 30).Select(DevTenantSeedDatasetBuilder.PropertyCodeFor).ToList(),
            LeadCodes = [],
            BuyerInquiryMarkers = [],
            PropertySubmissionMarkers = [],
            CustomerInteractionMarkers = [],
            FollowUpMarkers = [],
            ViewingAppointmentMarkers = [],
            OpportunityCodes = [],
            OfferMarkers = []
        };
        var partialEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(partial);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, partialEval.State);
        Assert.Equal(8, partialEval.DiagnosticMessages.Count);

        // Missing marker (29/30 Leads)
        var complete = CreateCompleteSnapshot();
        var missingLead = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = complete.PropertyCodes,
            LeadCodes = complete.LeadCodes.Take(29).ToList(),
            BuyerInquiryMarkers = complete.BuyerInquiryMarkers,
            PropertySubmissionMarkers = complete.PropertySubmissionMarkers,
            CustomerInteractionMarkers = complete.CustomerInteractionMarkers,
            FollowUpMarkers = complete.FollowUpMarkers,
            ViewingAppointmentMarkers = complete.ViewingAppointmentMarkers,
            OpportunityCodes = complete.OpportunityCodes,
            OfferMarkers = complete.OfferMarkers
        };
        var missingEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(missingLead);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, missingEval.State);
        Assert.Single(missingEval.DiagnosticMessages);
        Assert.Contains("Leads: found 29/30", missingEval.DiagnosticMessages[0], StringComparison.Ordinal);

        // Duplicate marker (30 items where 01 replaces 30)
        var duplicateInq = complete.BuyerInquiryMarkers.Take(29).Append("DEV-INQ-01").ToList();
        var dupSnapshot = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = complete.PropertyCodes,
            LeadCodes = complete.LeadCodes,
            BuyerInquiryMarkers = duplicateInq,
            PropertySubmissionMarkers = complete.PropertySubmissionMarkers,
            CustomerInteractionMarkers = complete.CustomerInteractionMarkers,
            FollowUpMarkers = complete.FollowUpMarkers,
            ViewingAppointmentMarkers = complete.ViewingAppointmentMarkers,
            OpportunityCodes = complete.OpportunityCodes,
            OfferMarkers = complete.OfferMarkers
        };
        var dupEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(dupSnapshot);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, dupEval.State);
        Assert.Contains("duplicates=1", dupEval.DiagnosticMessages[0], StringComparison.Ordinal);

        // Extra unexpected marker (31st property code)
        var extraProps = complete.PropertyCodes.Append("DEV-PROP-31").ToList();
        var extraSnapshot = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = extraProps,
            LeadCodes = complete.LeadCodes,
            BuyerInquiryMarkers = complete.BuyerInquiryMarkers,
            PropertySubmissionMarkers = complete.PropertySubmissionMarkers,
            CustomerInteractionMarkers = complete.CustomerInteractionMarkers,
            FollowUpMarkers = complete.FollowUpMarkers,
            ViewingAppointmentMarkers = complete.ViewingAppointmentMarkers,
            OpportunityCodes = complete.OpportunityCodes,
            OfferMarkers = complete.OfferMarkers
        };
        var extraEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(extraSnapshot);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, extraEval.State);
        Assert.Contains("unexpected=1", extraEval.DiagnosticMessages[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ExtractBracketMarker_IgnoresManualTextAndParsesValidOrMalformedSeedPrefixes()
    {
        Assert.Null(DevTenantSeedDatasetBuilder.ExtractBracketMarker(null, "[DEV-INQ-"));
        Assert.Null(DevTenantSeedDatasetBuilder.ExtractBracketMarker("101", "[DEV-INQ-"));
        Assert.Null(DevTenantSeedDatasetBuilder.ExtractBracketMarker("Test123sdasdsa", "[DEV-INQ-"));
        Assert.Null(DevTenantSeedDatasetBuilder.ExtractBracketMarker("[dev-inq-01] lowercase", "[DEV-INQ-"));
        Assert.Equal("DEV-INQ-01", DevTenantSeedDatasetBuilder.ExtractBracketMarker("[DEV-INQ-01] Looking for condo", "[DEV-INQ-"));
        Assert.Equal("[DEV-INQ-999] bad", DevTenantSeedDatasetBuilder.ExtractBracketMarker("[DEV-INQ-999] bad", "[DEV-INQ-"));
    }

    [Fact]
    public void ExtractMarkers_RecognizesLowercaseAndMixedCaseMarkersAndTriggersIncompleteState()
    {
        var extracted = DevTenantDataSeederCli.ExtractMarkers(
            [
                "101",
                "Test123sdasdsa",
                "[DEV-INQ-01] canonical",
                "[dev-inq-02] lower",
                "[Dev-Inq-03] mixed",
                "[dev-inq-999] bad"
            ],
            DevTenantSeedDatasetBuilder.BuyerInquiryMarkerPrefix);

        Assert.Equal(
            ["DEV-INQ-01", "dev-inq-02", "Dev-Inq-03", "[dev-inq-999] bad"],
            extracted);

        // Single lowercase marker must trigger IncompleteOrInconsistent (not NotSeeded).
        var emptyWithLower = CreateEmptySnapshot();
        var lowerPartial = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = emptyWithLower.PropertyCodes,
            LeadCodes = emptyWithLower.LeadCodes,
            BuyerInquiryMarkers = ["dev-inq-01"],
            PropertySubmissionMarkers = emptyWithLower.PropertySubmissionMarkers,
            CustomerInteractionMarkers = emptyWithLower.CustomerInteractionMarkers,
            FollowUpMarkers = emptyWithLower.FollowUpMarkers,
            ViewingAppointmentMarkers = emptyWithLower.ViewingAppointmentMarkers,
            OpportunityCodes = emptyWithLower.OpportunityCodes,
            OfferMarkers = emptyWithLower.OfferMarkers
        };
        var partialEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(lowerPartial);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, partialEval.State);
        Assert.Contains(
            partialEval.DiagnosticMessages,
            msg => msg.Contains("BuyerInquiries", StringComparison.Ordinal) &&
                   msg.Contains("unexpected=1", StringComparison.Ordinal));

        // Canonical 30 markers plus an extra lowercase marker must trigger IncompleteOrInconsistent (not AlreadySeeded).
        var complete = CreateCompleteSnapshot();
        var extraLowerSnapshot = new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = complete.PropertyCodes,
            LeadCodes = complete.LeadCodes,
            BuyerInquiryMarkers = complete.BuyerInquiryMarkers.Append("dev-inq-01").ToList(),
            PropertySubmissionMarkers = complete.PropertySubmissionMarkers,
            CustomerInteractionMarkers = complete.CustomerInteractionMarkers,
            FollowUpMarkers = complete.FollowUpMarkers,
            ViewingAppointmentMarkers = complete.ViewingAppointmentMarkers,
            OpportunityCodes = complete.OpportunityCodes,
            OfferMarkers = complete.OfferMarkers
        };
        var extraEval = DevTenantSeedDatasetBuilder.EvaluateSeedState(extraLowerSnapshot);
        Assert.Equal(DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent, extraEval.State);
        Assert.Contains("unexpected=1", extraEval.DiagnosticMessages[0], StringComparison.Ordinal);
    }

    [Fact]
    public void FindManualAppointmentConflict_DetectsOverlappingSameAgentSlotAndIgnoresDisjointOrOtherAgent()
    {
        var dataset = DevTenantSeedDatasetBuilder.Build(AdminId, AgentIds, FixedUtc);
        var activeSlot = dataset.ViewingAppointments.First(va =>
            va.Status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed);

        var conflictingManual = new DevTenantDataSeederCli.ExistingAppointmentSlot(
            ViewingAppointmentId: 42,
            AssignedAgentUserId: activeSlot.AssignedAgentUserId,
            ScheduledStartAt: activeSlot.ScheduledStartAt.AddMinutes(15),
            ScheduledEndAt: activeSlot.ScheduledEndAt.AddMinutes(15));

        var conflict = DevTenantDataSeederCli.FindManualAppointmentConflict(
            dataset.ViewingAppointments,
            [conflictingManual]);

        Assert.NotNull(conflict);
        Assert.Contains("ViewingAppointment ID 42", conflict!, StringComparison.Ordinal);

        var otherAgentId = AgentIds.First(id => !string.Equals(id, activeSlot.AssignedAgentUserId, StringComparison.Ordinal));
        var nonConflictingManual = new DevTenantDataSeederCli.ExistingAppointmentSlot(
            ViewingAppointmentId: 43,
            AssignedAgentUserId: otherAgentId,
            ScheduledStartAt: activeSlot.ScheduledStartAt,
            ScheduledEndAt: activeSlot.ScheduledEndAt);
        var disjointManual = new DevTenantDataSeederCli.ExistingAppointmentSlot(
            ViewingAppointmentId: 44,
            AssignedAgentUserId: activeSlot.AssignedAgentUserId,
            ScheduledStartAt: activeSlot.ScheduledEndAt,
            ScheduledEndAt: activeSlot.ScheduledEndAt.AddHours(1));

        Assert.Null(DevTenantDataSeederCli.FindManualAppointmentConflict(
            dataset.ViewingAppointments,
            [nonConflictingManual, disjointManual]));
    }
}
