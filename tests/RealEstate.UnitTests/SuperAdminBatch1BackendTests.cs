using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class SuperAdminBatch1BackendTests
{
    private static IConfiguration BuildConfiguration(params (string Key, string UserId, string Password, string? Encrypt, string? TrustCert)[] entries)
    {
        var dict = new Dictionary<string, string?>();
        foreach (var (key, userId, password, encrypt, trustCert) in entries)
        {
            dict[$"TenantCredentials:{key}:UserId"] = userId;
            dict[$"TenantCredentials:{key}:Password"] = password;
            if (encrypt is not null)
            {
                dict[$"TenantCredentials:{key}:Encrypt"] = encrypt;
            }

            if (trustCert is not null)
            {
                dict[$"TenantCredentials:{key}:TrustServerCertificate"] = trustCert;
            }
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();
    }

    // -----------------------------------------------------------------------
    // 1. Platform Audit Constants & Snapshot Safety
    // -----------------------------------------------------------------------

    [Fact]
    public void PlatformAuditConstants_PreserveExistingAndExposeCompanyDatabaseValues()
    {
        Assert.Contains(PlatformAuditEntityTypes.Company, PlatformAuditEntityTypes.All);
        Assert.Contains(PlatformAuditEntityTypes.CompanyDatabase, PlatformAuditEntityTypes.All);

        Assert.Contains(PlatformAuditActions.CompanyRegistered, PlatformAuditActions.All);
        Assert.Contains(PlatformAuditActions.CompanyActivated, PlatformAuditActions.All);
        Assert.Contains(PlatformAuditActions.CompanyDeactivated, PlatformAuditActions.All);
        Assert.Contains(PlatformAuditActions.CompanyDatabaseRegistered, PlatformAuditActions.All);
        Assert.Contains(PlatformAuditActions.CompanyDatabaseActivated, PlatformAuditActions.All);
        Assert.Contains(PlatformAuditActions.CompanyDatabaseDeactivated, PlatformAuditActions.All);
        Assert.Equal(6, PlatformAuditActions.All.Length);
    }

    // -----------------------------------------------------------------------
    // 2. Dashboard Aggregate Calculations & Recent Events Ordering (A1)
    // -----------------------------------------------------------------------

    [Fact]
    public void ComputeDashboardAggregates_CalculatesAccurateCountsAcrossAllCompanies()
    {
        var summaries = new List<PlatformCompanySummaryDto>
        {
            new()
            {
                CompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty",
                IsActive = true,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                UserCount = 5,
                ActiveUserCount = 4,
                TotalDatabaseCount = 2,
                ActiveDatabaseCount = 2,
                ValidActiveDatabaseCount = 2,
                DatabaseRegistrationStatus = PlatformCompanyRules.DatabaseRegistrationStatuses.ReadyMultiple,
                CanActivate = false,
                Databases = []
            },
            new()
            {
                CompanyId = 2,
                CompanyCode = "BETA",
                CompanyName = "Beta Homes",
                IsActive = false,
                CreatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
                UserCount = 2,
                ActiveUserCount = 1,
                TotalDatabaseCount = 1,
                ActiveDatabaseCount = 1,
                ValidActiveDatabaseCount = 1,
                DatabaseRegistrationStatus = PlatformCompanyRules.DatabaseRegistrationStatuses.Ready,
                CanActivate = true,
                Databases = []
            },
            new()
            {
                CompanyId = 3,
                CompanyCode = "GAMMA",
                CompanyName = "Gamma Estates",
                IsActive = false,
                CreatedAt = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc),
                UserCount = 0,
                ActiveUserCount = 0,
                TotalDatabaseCount = 0,
                ActiveDatabaseCount = 0,
                ValidActiveDatabaseCount = 0,
                DatabaseRegistrationStatus = PlatformCompanyRules.DatabaseRegistrationStatuses.NotConfigured,
                CanActivate = false,
                Databases = []
            }
        };

        var aggregates = PlatformCompanyRules.ComputeDashboardAggregates(summaries);

        Assert.Equal(3, aggregates.TotalCompanies);
        Assert.Equal(1, aggregates.ActiveCompanies);
        Assert.Equal(2, aggregates.InactiveCompanies);
        Assert.Equal(2, aggregates.CompaniesWithDatabases);
        Assert.Equal(1, aggregates.CompaniesReadyForActivation);
        Assert.Equal(3, aggregates.TotalDatabases);
        Assert.Equal(7, aggregates.TotalUsers);
        Assert.Equal(5, aggregates.ActiveUsers);
    }

    // -----------------------------------------------------------------------
    // 3. Tenant Database Registration Validation & Duplicate Rejection (A2.1)
    // -----------------------------------------------------------------------

    [Fact]
    public void RegisterCompanyDatabaseRequest_DoesNotAcceptRawSecretsOrStatusFields()
    {
        var props = typeof(RegisterCompanyDatabaseRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        string[] propertyNames = props.Select(p => p.Name).ToArray();

        Assert.Equal(["ServerName", "DatabaseName", "CredentialKey"], propertyNames);
        Assert.DoesNotContain(props, p => p.Name.Contains("Password", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(props, p => p.Name.Contains("UserId", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(props, p => p.Name.Contains("ConnectionString", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(props, p => p.Name.Contains("IsActive", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(props, p => p.Name.Contains("CompanyId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateDatabaseRegistrationInput_AcceptsValidConfiguredMetadata()
    {
        var config = BuildConfiguration(("Tenant_Alpha_Key", "tenant_user", "P@ssw0rd!", "true", "false"));

        var errors = PlatformCompanyRules.ValidateDatabaseRegistrationInput(
            "  localhost\\SQLEXPRESS  ",
            "  TenantCRM_Alpha ",
            " Tenant_Alpha_Key ",
            config,
            out string server,
            out string database,
            out string key);

        Assert.Empty(errors);
        Assert.Equal("localhost\\SQLEXPRESS", server);
        Assert.Equal("TenantCRM_Alpha", database);
        Assert.Equal("Tenant_Alpha_Key", key);
    }

    [Theory]
    [InlineData("", "TenantDb", "TenantKeyA", "ServerName")]
    [InlineData("server;Injected=1", "TenantDb", "TenantKeyA", "ServerName")]
    [InlineData("localhost", "", "TenantKeyA", "DatabaseName")]
    [InlineData("localhost", "TenantDb;User=sa", "TenantKeyA", "DatabaseName")]
    [InlineData("localhost", "TenantDb", "", "CredentialKey")]
    [InlineData("localhost", "TenantDb", "bad key!", "CredentialKey")]
    [InlineData("localhost", "TenantDb", "MissingConfigKey", "CredentialKey")]
    public void ValidateDatabaseRegistrationInput_RejectsInvalidOrUnconfiguredInput_WithoutEchoingKey(
        string server,
        string database,
        string credentialKey,
        string expectedField)
    {
        var config = BuildConfiguration(("TenantKeyA", "tenant_user", "secret_val", null, null));

        var errors = PlatformCompanyRules.ValidateDatabaseRegistrationInput(
            server,
            database,
            credentialKey,
            config,
            out _,
            out _,
            out _);

        Assert.True(errors.ContainsKey(expectedField));
        if (!string.IsNullOrWhiteSpace(credentialKey))
        {
            Assert.DoesNotContain(credentialKey.Trim(), string.Join(" ", errors.Values), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EvaluateDatabaseUniquenessConflict_RejectsDuplicateCredentialKeyAndServerDatabasePair()
    {
        var existing = new (string? ServerName, string? DatabaseName, string? CredentialKey)[]
        {
            ("sql-host-01", "TenantCRM_A", "SecretKey_Alpha")
        };

        var keyConflict = PlatformCompanyRules.EvaluateDatabaseUniquenessConflict(
            "sql-host-02",
            "TenantCRM_B",
            "secretkey_alpha",
            existing);

        Assert.Equal("CredentialKey", keyConflict.ConflictField);
        Assert.NotNull(keyConflict.ConflictMessage);
        Assert.DoesNotContain("SecretKey_Alpha", keyConflict.ConflictMessage!, StringComparison.OrdinalIgnoreCase);

        var pairConflict = PlatformCompanyRules.EvaluateDatabaseUniquenessConflict(
            "SQL-HOST-01",
            "tenantcrm_a",
            "SecretKey_Beta",
            existing);

        Assert.Equal("DatabaseName", pairConflict.ConflictField);
        Assert.NotNull(pairConflict.ConflictMessage);

        var noConflict = PlatformCompanyRules.EvaluateDatabaseUniquenessConflict(
            "sql-host-01",
            "TenantCRM_B",
            "SecretKey_Beta",
            existing);

        Assert.Null(noConflict.ConflictField);
        Assert.Null(noConflict.ConflictMessage);
    }

    // -----------------------------------------------------------------------
    // 4. Company/Database Ownership & Last-Active-Database Guard (A2.2)
    // -----------------------------------------------------------------------

    [Fact]
    public void EvaluateDatabaseStatusChange_EnforcesOwnershipNoOpAndLastActiveValidGuard()
    {
        var validActive = new PlatformCompanyRules.DatabaseReadinessResult(true, true, true, true, true);
        var validInactive = new PlatformCompanyRules.DatabaseReadinessResult(false, true, true, true, false);

        // Missing ownership (target DB ID not in company's DBs)
        var notOwned = PlatformCompanyRules.EvaluateDatabaseStatusChange(
            companyIsActive: true,
            targetDatabaseId: 999,
            requestedIsActive: false,
            companyDatabases: [(10, validActive)]);
        Assert.False(notOwned.Found);

        // Idempotent no-op
        var noOp = PlatformCompanyRules.EvaluateDatabaseStatusChange(
            companyIsActive: true,
            targetDatabaseId: 10,
            requestedIsActive: true,
            companyDatabases: [(10, validActive)]);
        Assert.True(noOp.Found);
        Assert.True(noOp.IsNoOp);

        // Last active valid database on Active company -> blocked (409)
        var blocked = PlatformCompanyRules.EvaluateDatabaseStatusChange(
            companyIsActive: true,
            targetDatabaseId: 10,
            requestedIsActive: false,
            companyDatabases: [(10, validActive), (11, validInactive)]);
        Assert.True(blocked.Found);
        Assert.True(blocked.IsBlocked);
        Assert.NotNull(blocked.BlockedReason);

        // Active company with a second active valid database -> allowed
        var allowedWithSibling = PlatformCompanyRules.EvaluateDatabaseStatusChange(
            companyIsActive: true,
            targetDatabaseId: 10,
            requestedIsActive: false,
            companyDatabases: [(10, validActive), (12, validActive)]);
        Assert.True(allowedWithSibling.Found);
        Assert.True(allowedWithSibling.IsAllowed);
        Assert.False(allowedWithSibling.IsBlocked);

        // Inactive company -> disabling its only active database is allowed
        var allowedWhenCompanyInactive = PlatformCompanyRules.EvaluateDatabaseStatusChange(
            companyIsActive: false,
            targetDatabaseId: 10,
            requestedIsActive: false,
            companyDatabases: [(10, validActive)]);
        Assert.True(allowedWhenCompanyInactive.Found);
        Assert.True(allowedWhenCompanyInactive.IsAllowed);
    }

    // -----------------------------------------------------------------------
    // 5. Sanitized Connectivity Test Responses & Error Handling (A2.3)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task PlatformDatabaseConnectionTester_HandlesValidFailureAndIncompleteConfigSafely()
    {
        var config = BuildConfiguration(("Tenant_Alpha", "hidden_sql_user", "SuperSecretPassword123!", "true", "true"));

        // 1. Incomplete configuration short-circuits before probing
        bool probeCalled = false;
        var invalidTester = new PlatformDatabaseConnectionTester(
            config,
            NullLogger<PlatformDatabaseConnectionTester>.Instance,
            (_, _) =>
            {
                probeCalled = true;
                return Task.FromResult(true);
            });

        var invalidResult = await invalidTester.TestConnectionAsync(
            companyDatabaseId: 42,
            serverName: "localhost",
            databaseName: "TenantCRM_A",
            credentialKey: "UnconfiguredKey");

        Assert.False(probeCalled);
        Assert.Equal(42, invalidResult.CompanyDatabaseId);
        Assert.False(invalidResult.ConfigurationValid);
        Assert.False(invalidResult.DatabaseConnected);
        Assert.DoesNotContain("UnconfiguredKey", invalidResult.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Valid configuration builds safe connection string with ConnectTimeout=5, Pooling=false, IntegratedSecurity=false
        string? capturedConnString = null;
        var successTester = new PlatformDatabaseConnectionTester(
            config,
            NullLogger<PlatformDatabaseConnectionTester>.Instance,
            (connStr, _) =>
            {
                capturedConnString = connStr;
                return Task.FromResult(true);
            });

        var okResult = await successTester.TestConnectionAsync(
            companyDatabaseId: 7,
            serverName: "sql-prod-01",
            databaseName: "TenantCRM_A",
            credentialKey: "Tenant_Alpha");

        Assert.NotNull(capturedConnString);
        var parsed = new SqlConnectionStringBuilder(capturedConnString);
        Assert.Equal(PlatformDatabaseConnectionTester.ConnectionTimeoutSeconds, parsed.ConnectTimeout);
        Assert.False(parsed.Pooling);
        Assert.False(parsed.IntegratedSecurity);
        Assert.True(parsed.Encrypt);
        Assert.True(parsed.TrustServerCertificate);

        Assert.Equal(7, okResult.CompanyDatabaseId);
        Assert.True(okResult.ConfigurationValid);
        Assert.True(okResult.DatabaseConnected);

        // 3. Probe exception returns sanitized failure without leaking credentials, key, or raw exception details
        var failTester = new PlatformDatabaseConnectionTester(
            config,
            NullLogger<PlatformDatabaseConnectionTester>.Instance,
            (_, _) => throw new InvalidOperationException("Login failed for user 'hidden_sql_user' with password 'SuperSecretPassword123!'"));

        var failResult = await failTester.TestConnectionAsync(
            companyDatabaseId: 7,
            serverName: "sql-prod-01",
            databaseName: "TenantCRM_A",
            credentialKey: "Tenant_Alpha");

        Assert.Equal(7, failResult.CompanyDatabaseId);
        Assert.True(failResult.ConfigurationValid);
        Assert.False(failResult.DatabaseConnected);
        Assert.DoesNotContain("hidden_sql_user", failResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SuperSecretPassword123!", failResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tenant_Alpha", failResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Login failed", failResult.Message, StringComparison.OrdinalIgnoreCase);

        // 4. Request cancellation propagates cleanly
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelTester = new PlatformDatabaseConnectionTester(
            config,
            NullLogger<PlatformDatabaseConnectionTester>.Instance,
            (_, ct) => Task.FromCanceled<bool>(ct));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelTester.TestConnectionAsync(7, "sql-prod-01", "TenantCRM_A", "Tenant_Alpha", cts.Token));
    }

    // -----------------------------------------------------------------------
    // 6. Platform Audit Log Query Validation, Filtering & Pagination (A3)
    // -----------------------------------------------------------------------

    [Fact]
    public void ValidateAuditLogQuery_EnforcesPageSizeLimitDatesAndSupportedActions()
    {
        var (valid, validErrors) = PlatformCompanyRules.ValidateAuditLogQuery(
            page: 2,
            pageSize: 50,
            companyId: 3,
            action: "companydatabaseregistered",
            dateFrom: new DateOnly(2026, 2, 1),
            dateTo: new DateOnly(2026, 2, 10),
            search: "  acme  ");

        Assert.Empty(validErrors);
        Assert.NotNull(valid);
        Assert.Equal(2, valid!.Page);
        Assert.Equal(50, valid.PageSize);
        Assert.Equal(3, valid.CompanyId);
        Assert.Equal(PlatformAuditActions.CompanyDatabaseRegistered, valid.Action);
        Assert.Equal("acme", valid.Search);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), valid.UtcStart);
        Assert.Equal(new DateTime(2026, 2, 11, 0, 0, 0, DateTimeKind.Utc), valid.UtcEndExclusive);

        var (invalid, invalidErrors) = PlatformCompanyRules.ValidateAuditLogQuery(
            page: 0,
            pageSize: 51,
            companyId: -1,
            action: "UnsupportedAction",
            dateFrom: new DateOnly(2026, 3, 10),
            dateTo: new DateOnly(2026, 3, 1),
            search: new string('x', 201));

        Assert.Null(invalid);
        Assert.True(invalidErrors.ContainsKey("page"));
        Assert.True(invalidErrors.ContainsKey("pageSize"));
        Assert.True(invalidErrors.ContainsKey("companyId"));
        Assert.True(invalidErrors.ContainsKey("action"));
        Assert.True(invalidErrors.ContainsKey("dateRange"));
        Assert.True(invalidErrors.ContainsKey("search"));
    }

    [Fact]
    public void FilterAndPageAuditLogs_OrdersDeterministicallyFiltersAndPreservesSnapshots()
    {
        var t1 = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 5, 2, 10, 0, 0, DateTimeKind.Utc);

        var rows = new List<PlatformAuditLogListItemDto>
        {
            new()
            {
                PlatformAuditLogId = 1,
                Action = PlatformAuditActions.CompanyRegistered,
                EntityType = PlatformAuditEntityTypes.Company,
                EntityId = "1",
                TargetCompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty",
                EntityDisplayLabel = "ACME — Acme Realty",
                ActorUserId = "sa-1",
                ActorDisplayName = "Super Admin",
                ActorEmail = "sa@platform.local",
                ActorRole = "SuperAdmin",
                Description = "Registered ACME.",
                OldValues = null,
                NewValues = "{\"IsActive\":false}",
                CreatedAtUtc = t1
            },
            new()
            {
                PlatformAuditLogId = 2,
                Action = PlatformAuditActions.CompanyDatabaseRegistered,
                EntityType = PlatformAuditEntityTypes.CompanyDatabase,
                EntityId = "10",
                TargetCompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty",
                EntityDisplayLabel = "ACME — TenantCRM_ACME",
                ActorUserId = "sa-1",
                ActorDisplayName = "Super Admin",
                ActorEmail = "sa@platform.local",
                ActorRole = "SuperAdmin",
                Description = "Registered tenant database.",
                OldValues = null,
                NewValues = "{\"IsActive\":true}",
                CreatedAtUtc = t2
            },
            new()
            {
                PlatformAuditLogId = 3,
                Action = PlatformAuditActions.CompanyDatabaseActivated,
                EntityType = PlatformAuditEntityTypes.CompanyDatabase,
                EntityId = "10",
                TargetCompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty",
                EntityDisplayLabel = "ACME — TenantCRM_ACME",
                ActorUserId = "sa-1",
                ActorDisplayName = "Super Admin",
                ActorEmail = "sa@platform.local",
                ActorRole = "SuperAdmin",
                Description = "Activated tenant database.",
                OldValues = "{\"IsActive\":false}",
                NewValues = "{\"IsActive\":true}",
                CreatedAtUtc = t2
            },
            new()
            {
                PlatformAuditLogId = 4,
                Action = PlatformAuditActions.CompanyRegistered,
                EntityType = PlatformAuditEntityTypes.Company,
                EntityId = "2",
                TargetCompanyId = 2,
                CompanyCode = "BETA",
                CompanyName = "Beta Homes",
                EntityDisplayLabel = "BETA — Beta Homes",
                ActorUserId = "sa-2",
                ActorDisplayName = "Other Admin",
                ActorEmail = "other@platform.local",
                ActorRole = "SuperAdmin",
                Description = "Registered BETA.",
                CreatedAtUtc = t2
            }
        };

        // Filter by companyId = 1 and pageSize = 2 -> returns IDs 3, 2 on page 1; ID 1 on page 2
        var (query1, errors1) = PlatformCompanyRules.ValidateAuditLogQuery(
            page: 1,
            pageSize: 2,
            companyId: 1,
            action: null,
            dateFrom: new DateOnly(2026, 5, 1),
            dateTo: new DateOnly(2026, 5, 2),
            search: "sa@platform.local");
        Assert.Empty(errors1);

        var page1 = PlatformCompanyRules.FilterAndPageAuditLogs(rows, query1!);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal([3L, 2L], page1.Items.Select(i => i.PlatformAuditLogId).ToArray());
        Assert.Equal("{\"IsActive\":false}", page1.Items[0].OldValues);
        Assert.Equal("{\"IsActive\":true}", page1.Items[0].NewValues);

        var (query2, errors2) = PlatformCompanyRules.ValidateAuditLogQuery(
            page: 2,
            pageSize: 2,
            companyId: 1,
            action: null,
            dateFrom: new DateOnly(2026, 5, 1),
            dateTo: new DateOnly(2026, 5, 2),
            search: "sa@platform.local");
        Assert.Empty(errors2);

        var page2 = PlatformCompanyRules.FilterAndPageAuditLogs(rows, query2!);
        Assert.Single(page2.Items);
        Assert.Equal(1L, page2.Items[0].PlatformAuditLogId);
    }
}
