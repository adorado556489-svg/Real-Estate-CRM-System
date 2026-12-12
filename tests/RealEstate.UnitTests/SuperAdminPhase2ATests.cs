using System.Reflection;
using Microsoft.Extensions.Configuration;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;
using ApiContracts = RealEstate.api.Contracts;
using DesktopRoles = RealEstate.desktop.Services.AppRoles;

namespace RealEstate.UnitTests;

public sealed class SuperAdminPhase2ATests
{
    private static IConfiguration BuildConfigurationWithCredentials(params string[] credentialKeys)
    {
        var entries = new Dictionary<string, string?>();
        foreach (var key in credentialKeys)
        {
            entries[$"TenantCredentials:{key}:UserId"] = "sql_user";
            entries[$"TenantCredentials:{key}:Password"] = "sql_secret_value";
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(entries)
            .Build();
    }

    // -----------------------------------------------------------------------
    // 1. ServerName Boundary & DTO Safety
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(ApiContracts.PlatformCompaniesResponse))]
    [InlineData(typeof(ApiContracts.PlatformCompanySummaryDto))]
    [InlineData(typeof(ApiContracts.PlatformCompanyDirectoryDatabaseSummaryDto))]
    [InlineData(typeof(PlatformCompaniesResponseDto))]
    [InlineData(typeof(PlatformCompanySummaryDto))]
    [InlineData(typeof(PlatformCompanyDirectoryDatabaseSummaryDto))]
    public void PlatformDirectoryDtos_DoNotExposeServerName(Type dtoType)
    {
        var properties = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.DoesNotContain(properties, p => string.Equals(p.Name, "ServerName", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(typeof(ApiContracts.PlatformCompanyDetailDatabaseDto))]
    [InlineData(typeof(PlatformCompanyDetailDatabaseDto))]
    public void PlatformDetailDatabaseDtos_ExposeServerNameOnlyInDetail(Type dtoType)
    {
        var properties = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.Contains(properties, p => string.Equals(p.Name, "ServerName", StringComparison.Ordinal));
    }

    [Fact]
    public void RegisterCompanyRequest_DoesNotAcceptIsActiveOrCompanyId()
    {
        var apiProps = typeof(ApiContracts.RegisterCompanyRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var desktopProps = typeof(RegisterCompanyRequestDto).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var props in new[] { apiProps, desktopProps })
        {
            Assert.DoesNotContain(props, p => string.Equals(p.Name, "IsActive", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(props, p => string.Equals(p.Name, "CompanyId", StringComparison.OrdinalIgnoreCase));
        }
    }

    // -----------------------------------------------------------------------
    // 2. PlatformCompanyRules Validation & Activation Readiness
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("  acme_realty  ", "Acme Realty Corp.", "ACME_REALTY", "Acme Realty Corp.")]
    [InlineData("comp-01", "Company 01", "COMP-01", "Company 01")]
    public void ValidateRegistrationInput_NormalizesValidCompanyCodeAndName(
        string rawCode,
        string rawName,
        string expectedCode,
        string expectedName)
    {
        var errors = PlatformCompanyRules.ValidateRegistrationInput(
            rawCode,
            rawName,
            out string normalizedCode,
            out string trimmedName);

        Assert.Empty(errors);
        Assert.Equal(expectedCode, normalizedCode);
        Assert.Equal(expectedName, trimmedName);
    }

    [Theory]
    [InlineData("", "Valid Name", "CompanyCode")]
    [InlineData("A", "Valid Name", "CompanyCode")]
    [InlineData("-BAD", "Valid Name", "CompanyCode")]
    [InlineData("BAD CODE", "Valid Name", "CompanyCode")]
    [InlineData("VALID_CODE", "", "CompanyName")]
    [InlineData("VALID_CODE", "X", "CompanyName")]
    public void ValidateRegistrationInput_RejectsInvalidCompanyCodeOrName(
        string rawCode,
        string rawName,
        string expectedErrorField)
    {
        var errors = PlatformCompanyRules.ValidateRegistrationInput(
            rawCode,
            rawName,
            out _,
            out _);

        Assert.True(errors.ContainsKey(expectedErrorField));
    }

    [Fact]
    public void EvaluateCompanyReadiness_CoversAllStatesAndNeverExposesCredentialKey()
    {
        var emptyConfig = BuildConfigurationWithCredentials();
        var configured = BuildConfigurationWithCredentials("SecretTenantKey_A", "SecretTenantKey_B");

        // 1. NotConfigured
        var notConfigured = PlatformCompanyRules.EvaluateCompanyReadiness([], companyIsActive: false);
        Assert.Equal(PlatformCompanyRules.DatabaseRegistrationStatuses.NotConfigured, notConfigured.DatabaseRegistrationStatus);
        Assert.False(notConfigured.CanActivate);
        Assert.NotNull(notConfigured.ActivationBlockedReason);

        // 2. InactiveOnly
        var inactiveDb = PlatformCompanyRules.EvaluateDatabaseRegistration("sql1", "db1", "SecretTenantKey_A", isActive: false, configured);
        var inactiveOnly = PlatformCompanyRules.EvaluateCompanyReadiness([inactiveDb], companyIsActive: false);
        Assert.Equal(PlatformCompanyRules.DatabaseRegistrationStatuses.InactiveOnly, inactiveOnly.DatabaseRegistrationStatus);
        Assert.False(inactiveOnly.CanActivate);

        // 3. IncompleteConfig (missing runtime credentials or missing ServerName/DatabaseName)
        var missingCreds = PlatformCompanyRules.EvaluateDatabaseRegistration("sql1", "db1", "SecretTenantKey_A", isActive: true, emptyConfig);
        Assert.False(missingCreds.HasRuntimeCredentials);
        Assert.False(missingCreds.IsValidForActivation);

        var incomplete = PlatformCompanyRules.EvaluateCompanyReadiness([missingCreds], companyIsActive: false);
        Assert.Equal(PlatformCompanyRules.DatabaseRegistrationStatuses.IncompleteConfig, incomplete.DatabaseRegistrationStatus);
        Assert.False(incomplete.CanActivate);
        Assert.DoesNotContain("SecretTenantKey_A", incomplete.ActivationBlockedReason!, StringComparison.OrdinalIgnoreCase);

        // 4. Ready (single active valid DB with runtime credentials)
        var readyDb1 = PlatformCompanyRules.EvaluateDatabaseRegistration("sql1", "db1", "SecretTenantKey_A", isActive: true, configured);
        var ready = PlatformCompanyRules.EvaluateCompanyReadiness([readyDb1], companyIsActive: false);
        Assert.Equal(PlatformCompanyRules.DatabaseRegistrationStatuses.Ready, ready.DatabaseRegistrationStatus);
        Assert.True(ready.CanActivate);
        Assert.Null(ready.ActivationBlockedReason);

        // 5. ReadyMultiple (>=2 active valid DBs)
        var readyDb2 = PlatformCompanyRules.EvaluateDatabaseRegistration("sql2", "db2", "SecretTenantKey_B", isActive: true, configured);
        var readyMulti = PlatformCompanyRules.EvaluateCompanyReadiness([readyDb1, readyDb2], companyIsActive: false);
        Assert.Equal(PlatformCompanyRules.DatabaseRegistrationStatuses.ReadyMultiple, readyMulti.DatabaseRegistrationStatus);
        Assert.True(readyMulti.CanActivate);

        // Already active company cannot be re-activated via CanActivate
        var alreadyActive = PlatformCompanyRules.EvaluateCompanyReadiness([readyDb1], companyIsActive: true);
        Assert.False(alreadyActive.CanActivate);
    }

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("all", true, null)]
    [InlineData("ACTIVE", true, true)]
    [InlineData("inactive", true, false)]
    [InlineData("invalid", false, null)]
    public void TryNormalizeStatusFilter_ValidatesExpectedValues(
        string? raw,
        bool expectedOk,
        bool? expectedFilter)
    {
        bool ok = PlatformCompanyRules.TryNormalizeStatusFilter(raw, out bool? filter, out string? error);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedFilter, filter);
        if (expectedOk)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotNull(error);
        }
    }

    // -----------------------------------------------------------------------
    // 3. Platform Audit Snapshot Redaction
    // -----------------------------------------------------------------------

    [Fact]
    public void AuditSnapshotBuilder_RedactsSecretsIfPassedInBeforeAfterDictionaries()
    {
        var (oldJson, newJson) = AuditLogRules.BuildChangedSnapshots(
            new Dictionary<string, object?>
            {
                ["IsActive"] = true,
                ["SecurityStamp"] = "secret-old-stamp",
                ["CredentialKey"] = "SecretKeyA"
            },
            new Dictionary<string, object?>
            {
                ["IsActive"] = false,
                ["SecurityStamp"] = "secret-new-stamp",
                ["ConnectionString"] = "Server=secret;Password=123",
                ["RotatedUserCount"] = 3
            });

        Assert.NotNull(oldJson);
        Assert.NotNull(newJson);
        Assert.Contains("IsActive", newJson, StringComparison.Ordinal);
        Assert.Contains("RotatedUserCount", newJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SecurityStamp", oldJson + newJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CredentialKey", oldJson + newJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConnectionString", oldJson + newJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-old-stamp", oldJson + newJson, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // 4. Desktop Controller & CrmApiClient Guards
    // -----------------------------------------------------------------------

    private sealed class FakePlatformGateway : IPlatformCompaniesApiGateway
    {
        public bool IsAuthenticated { get; set; } = true;
        public bool IsSuperAdmin { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "sa-1",
            Email = "sa@example.invalid",
            FirstName = "Platform",
            LastName = "Admin",
            Role = DesktopRoles.SuperAdmin,
            IsActive = true
        };

        public PlatformCompaniesResponseDto NextListResponse { get; set; } = new();
        public PlatformCompanyDetailDto NextDetailResponse { get; set; } = new();
        public Exception? NextException { get; set; }
        public string? LastStatusFilter { get; private set; }
        public string? LastSearch { get; private set; }

        public Task<PlatformCompaniesResponseDto> GetPlatformCompaniesAsync(
            string? status,
            string? search,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            LastStatusFilter = status;
            LastSearch = search;
            return Task.FromResult(NextListResponse);
        }

        public Task<PlatformCompanyDetailDto> GetPlatformCompanyDetailAsync(int companyId, CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> RegisterCompanyAsync(RegisterCompanyRequestDto request, CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> ActivateCompanyAsync(int companyId, CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> DeactivateCompanyAsync(int companyId, CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> RegisterCompanyDatabaseAsync(
            int companyId,
            RegisterCompanyDatabaseRequestDto request,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> UpdateCompanyDatabaseStatusAsync(
            int companyId,
            int companyDatabaseId,
            bool isActive,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformDatabaseConnectionTestResponseDto> TestPlatformDatabaseConnectionAsync(
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(new PlatformDatabaseConnectionTestResponseDto
            {
                CompanyDatabaseId = companyDatabaseId,
                ConfigurationValid = true,
                DatabaseConnected = true,
                Message = "Connected."
            });
        }

        public Task<PlatformAuditLogListResponseDto> GetPlatformAuditLogsAsync(
            PlatformAuditLogsQuery query,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(new PlatformAuditLogListResponseDto());
        }
    }

    [Fact]
    public async Task PlatformCompaniesController_EvaluatesActionsAndCoordinatesWorkflows()
    {
        var gateway = new FakePlatformGateway();
        var controller = new PlatformCompaniesController(gateway);

        var inactiveBlocked = new PlatformCompanySummaryDto
        {
            CompanyId = 1,
            CompanyCode = "NEW_CO",
            CompanyName = "New Co",
            IsActive = false,
            CanActivate = false,
            DatabaseRegistrationStatus = PlatformDatabaseRegistrationStatuses.NotConfigured,
            ActivationBlockedReason = "No tenant database configured."
        };
        var inactiveReady = new PlatformCompanySummaryDto
        {
            CompanyId = 2,
            CompanyCode = "READY_CO",
            CompanyName = "Ready Co",
            IsActive = false,
            CanActivate = true,
            DatabaseRegistrationStatus = PlatformDatabaseRegistrationStatuses.Ready
        };
        var activeCo = new PlatformCompanySummaryDto
        {
            CompanyId = 3,
            CompanyCode = "LIVE_CO",
            CompanyName = "Live Co",
            IsActive = true,
            CanActivate = false,
            DatabaseRegistrationStatus = PlatformDatabaseRegistrationStatuses.Ready
        };

        var stateNone = controller.EvaluateActions(null, isBusy: false);
        Assert.True(stateNone.CanRegister);
        Assert.False(stateNone.CanViewDetails);
        Assert.False(stateNone.CanActivate);
        Assert.False(stateNone.CanDeactivate);

        var stateBlocked = controller.EvaluateActions(inactiveBlocked, isBusy: false);
        Assert.True(stateBlocked.CanViewDetails);
        Assert.False(stateBlocked.CanActivate);
        Assert.False(stateBlocked.CanDeactivate);
        Assert.Contains("No tenant database configured.", stateBlocked.ActionHint);

        var stateReady = controller.EvaluateActions(inactiveReady, isBusy: false);
        Assert.True(stateReady.CanActivate);
        Assert.False(stateReady.CanDeactivate);

        var stateActive = controller.EvaluateActions(activeCo, isBusy: false);
        Assert.False(stateActive.CanActivate);
        Assert.True(stateActive.CanDeactivate);

        gateway.NextListResponse = new PlatformCompaniesResponseDto
        {
            TotalCompanies = 3,
            ActiveCompanies = 1,
            InactiveCompanies = 2,
            Items = [inactiveReady]
        };
        var loadResult = await controller.LoadCompaniesAsync("inactive", "READY", CancellationToken.None);
        Assert.True(loadResult.Succeeded);
        Assert.Equal("inactive", gateway.LastStatusFilter);
        Assert.Equal("READY", gateway.LastSearch);

        gateway.NextDetailResponse = new PlatformCompanyDetailDto
        {
            CompanyId = 4,
            CompanyCode = "NEW_TEST",
            CompanyName = "New Test Realty",
            IsActive = false
        };
        var registerResult = await controller.RegisterCompanyAsync("new_test", "New Test Realty", CancellationToken.None);
        Assert.True(registerResult.Succeeded);
        Assert.Equal("NEW_TEST", registerResult.Detail!.CompanyCode);

        var invalidRegister = await controller.RegisterCompanyAsync("!", "Valid", CancellationToken.None);
        Assert.False(invalidRegister.Succeeded);
        Assert.NotNull(invalidRegister.FieldErrors);

        gateway.IsSuperAdmin = false;
        var forbiddenState = controller.EvaluateActions(activeCo, isBusy: false);
        Assert.False(forbiddenState.CanRegister);
        Assert.False(forbiddenState.CanActivate);
        Assert.False(forbiddenState.CanDeactivate);

        var forbiddenActivate = await controller.ActivateCompanyAsync(2, CancellationToken.None);
        Assert.False(forbiddenActivate.Succeeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DesktopRoles.Admin)]
    [InlineData(DesktopRoles.Agent)]
    public async Task CrmApiClient_Phase2APlatformMethods_BlockNonSuperAdminSessions(string? role)
    {
        var session = new UserSession();
        if (role is not null)
        {
            session.SetFromLogin(new LoginResponseDto
            {
                AccessToken = "token-company",
                TokenType = "Bearer",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                User = new AuthenticatedUserDto
                {
                    Id = "u-1",
                    Email = "user@example.invalid",
                    FirstName = "Company",
                    LastName = "User",
                    Role = role,
                    IsActive = true
                },
                Company = new AuthenticatedCompanyDto
                {
                    CompanyId = 1,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty"
                }
            });
        }

        using var client = new CrmApiClient(new ApiConnectionSettings(), session);

        var detailEx = await Assert.ThrowsAsync<ApiClientException>(() => client.GetPlatformCompanyDetailAsync(1));
        var regEx = await Assert.ThrowsAsync<ApiClientException>(() =>
            client.RegisterCompanyAsync(new RegisterCompanyRequestDto { CompanyCode = "TEST", CompanyName = "Test Co" }));
        var actEx = await Assert.ThrowsAsync<ApiClientException>(() => client.ActivateCompanyAsync(1));
        var deactEx = await Assert.ThrowsAsync<ApiClientException>(() => client.DeactivateCompanyAsync(1));

        Assert.Equal(403, detailEx.StatusCode);
        Assert.Equal(403, regEx.StatusCode);
        Assert.Equal(403, actEx.StatusCode);
        Assert.Equal(403, deactEx.StatusCode);
    }
}
