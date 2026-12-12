using System.Reflection;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using Xunit;
using DesktopRoles = RealEstate.desktop.Services.AppRoles;

namespace RealEstate.UnitTests;

public sealed class SuperAdminBatch2DesktopTests
{
    private sealed class RecordingPlatformGateway : IPlatformCompaniesApiGateway
    {
        public bool IsAuthenticated { get; set; } = true;
        public bool IsSuperAdmin { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "sa-1",
            Email = "superadmin@example.invalid",
            FirstName = "Platform",
            LastName = "SuperAdmin",
            Role = DesktopRoles.SuperAdmin,
            IsActive = true
        };

        public PlatformCompaniesResponseDto NextCompaniesResponse { get; set; } = new();
        public PlatformCompanyDetailDto NextDetailResponse { get; set; } = new();
        public PlatformDatabaseConnectionTestResponseDto NextConnectionTestResponse { get; set; } = new();
        public PlatformAuditLogListResponseDto NextAuditLogsResponse { get; set; } = new();
        public Exception? NextException { get; set; }

        public int ConnectionTestCallCount { get; private set; }
        public RegisterCompanyDatabaseRequestDto? LastDatabaseRequest { get; private set; }
        public (int CompanyId, int DbId, bool IsActive)? LastDatabaseStatusUpdate { get; private set; }
        public PlatformAuditLogsQuery? LastAuditLogsQuery { get; private set; }

        public Task<PlatformCompaniesResponseDto> GetPlatformCompaniesAsync(
            string? status,
            string? search,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextCompaniesResponse);
        }

        public Task<PlatformCompanyDetailDto> GetPlatformCompanyDetailAsync(
            int companyId,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> RegisterCompanyAsync(
            RegisterCompanyRequestDto request,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> ActivateCompanyAsync(
            int companyId,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> DeactivateCompanyAsync(
            int companyId,
            CancellationToken cancellationToken)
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
            LastDatabaseRequest = request;
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformCompanyDetailDto> UpdateCompanyDatabaseStatusAsync(
            int companyId,
            int companyDatabaseId,
            bool isActive,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            LastDatabaseStatusUpdate = (companyId, companyDatabaseId, isActive);
            return Task.FromResult(NextDetailResponse);
        }

        public Task<PlatformDatabaseConnectionTestResponseDto> TestPlatformDatabaseConnectionAsync(
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken)
        {
            ConnectionTestCallCount++;
            if (NextException is not null) throw NextException;
            return Task.FromResult(NextConnectionTestResponse);
        }

        public Task<PlatformAuditLogListResponseDto> GetPlatformAuditLogsAsync(
            PlatformAuditLogsQuery query,
            CancellationToken cancellationToken)
        {
            if (NextException is not null) throw NextException;
            LastAuditLogsQuery = query;
            return Task.FromResult(NextAuditLogsResponse);
        }
    }

    // -----------------------------------------------------------------------
    // 1. Dashboard KPI Mapping & Recent Activity Mapping (Task 2)
    // -----------------------------------------------------------------------

    [Fact]
    public void BuildDashboardSummary_MapsAllEightMetricsAndPlaceholderSafely()
    {
        var loadingModel = PlatformCompaniesController.BuildDashboardSummary(null);
        Assert.Equal(4, loadingModel.Cards.Count);
        Assert.Equal(0, loadingModel.TotalCompanies);
        Assert.Equal("—", loadingModel.Cards[0].Value);

        var response = new PlatformCompaniesResponseDto
        {
            TotalCompanies = 6,
            ActiveCompanies = 4,
            InactiveCompanies = 2,
            CompaniesWithDatabases = 5,
            CompaniesReadyForActivation = 1,
            TotalDatabases = 7,
            TotalUsers = 18,
            ActiveUsers = 15,
            Items = []
        };

        var summary = PlatformCompaniesController.BuildDashboardSummary(response);
        Assert.Equal(6, summary.TotalCompanies);
        Assert.Equal(4, summary.ActiveCompanies);
        Assert.Equal(2, summary.InactiveCompanies);
        Assert.Equal(5, summary.CompaniesWithDatabases);
        Assert.Equal(1, summary.CompaniesReadyForActivation);
        Assert.Equal(7, summary.TotalDatabases);
        Assert.Equal(18, summary.TotalUsers);
        Assert.Equal(15, summary.ActiveUsers);

        Assert.Equal("6", summary.Cards[0].Value);
        Assert.Contains("4 active", summary.Cards[0].DeltaText, StringComparison.Ordinal);
        Assert.Contains("2 inactive", summary.Cards[0].DeltaText, StringComparison.Ordinal);
        Assert.Equal("5", summary.Cards[1].Value);
        Assert.Contains("7 total", summary.Cards[1].DeltaText, StringComparison.Ordinal);
        Assert.Equal("1", summary.Cards[2].Value);
        Assert.Equal("15 / 18", summary.Cards[3].Value);
    }

    [Fact]
    public void MapRecentActivity_OrdersDescendingAndFormatsLabelsAndActorDisplay()
    {
        var t1 = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 6, 2, 11, 30, 0, DateTimeKind.Utc);

        var mapped = PlatformCompaniesController.MapRecentActivity(
        [
            new PlatformCompanyAuditEntryDto
            {
                PlatformAuditLogId = 10,
                Action = PlatformAuditActionCodes.CompanyRegistered,
                TargetCompanyId = 1,
                EntityDisplayLabel = "ACME — Acme Realty",
                ActorDisplayName = "Jane Admin",
                ActorEmail = "jane@platform.local",
                Description = "Registered ACME.",
                CreatedAtUtc = t1
            },
            new PlatformCompanyAuditEntryDto
            {
                PlatformAuditLogId = 11,
                Action = PlatformAuditActionCodes.CompanyDatabaseRegistered,
                TargetCompanyId = 1,
                EntityDisplayLabel = null,
                ActorDisplayName = "Jane Admin",
                ActorEmail = null,
                Description = "Registered DB.",
                CreatedAtUtc = t2
            }
        ]);

        Assert.Equal(2, mapped.Count);
        Assert.Equal(11L, mapped[0].AuditLogId);
        Assert.Equal("Database Registered", mapped[0].ActionLabel);
        Assert.Equal("Company #1", mapped[0].TargetDisplay);
        Assert.Equal("Jane Admin", mapped[0].ActorDisplay);

        Assert.Equal(10L, mapped[1].AuditLogId);
        Assert.Equal("Company Registered", mapped[1].ActionLabel);
        Assert.Equal("ACME — Acme Realty", mapped[1].TargetDisplay);
        Assert.Equal("Jane Admin (jane@platform.local)", mapped[1].ActorDisplay);
    }

    // -----------------------------------------------------------------------
    // 2. SuperAdmin Navigation to Global Audit Logs Section (Tasks 4 & 5)
    // -----------------------------------------------------------------------

    [Fact]
    public void ControllerSelectSection_NavigatesBetweenOverviewAndAuditLogs()
    {
        var controller = new PlatformCompaniesController(new RecordingPlatformGateway());

        Assert.Equal(PlatformAdminSection.OverviewAndCompanies, controller.ActiveSection);
        var overviewHeader = PlatformCompaniesController.GetSectionHeader(PlatformAdminSection.OverviewAndCompanies);
        Assert.Contains("Companies", overviewHeader.Title, StringComparison.OrdinalIgnoreCase);

        var switched = controller.SelectSection(PlatformAdminSection.AuditLogs);
        Assert.Equal(PlatformAdminSection.AuditLogs, switched);
        Assert.Equal(PlatformAdminSection.AuditLogs, controller.ActiveSection);

        var auditHeader = PlatformCompaniesController.GetSectionHeader(PlatformAdminSection.AuditLogs);
        Assert.Contains("Audit Logs", auditHeader.Title, StringComparison.OrdinalIgnoreCase);
    }

    // -----------------------------------------------------------------------
    // 3. Database Registration, Status Toggle & Explicit Connection Test (Task 3)
    // -----------------------------------------------------------------------

    [Fact]
    public void RegisterCompanyDatabaseRequestDto_ExposesOnlySafeMetadataProperties()
    {
        var propNames = typeof(RegisterCompanyDatabaseRequestDto)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToArray();

        Assert.Equal(["ServerName", "DatabaseName", "CredentialKey"], propNames);
    }

    [Fact]
    public async Task RegisterCompanyDatabaseAsync_ValidatesSubmitsAndSurfacesApiErrors()
    {
        var gateway = new RecordingPlatformGateway
        {
            NextDetailResponse = new PlatformCompanyDetailDto
            {
                CompanyId = 5,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty"
            }
        };
        var controller = new PlatformCompaniesController(gateway);

        // Client validation failure
        var badResult = await controller.RegisterCompanyDatabaseAsync(5, "", "Db1;User=sa", "bad key!", CancellationToken.None);
        Assert.False(badResult.Succeeded);
        Assert.NotNull(badResult.FieldErrors);
        Assert.True(badResult.FieldErrors!.ContainsKey("ServerName"));
        Assert.True(badResult.FieldErrors.ContainsKey("DatabaseName"));
        Assert.True(badResult.FieldErrors.ContainsKey("CredentialKey"));
        Assert.Null(gateway.LastDatabaseRequest);

        // Valid request submits trimmed metadata
        var okResult = await controller.RegisterCompanyDatabaseAsync(
            5,
            "  sql-host-01 ",
            " RealEstate_ACME ",
            " Tenant_ACME ",
            CancellationToken.None);

        Assert.True(okResult.Succeeded);
        Assert.NotNull(gateway.LastDatabaseRequest);
        Assert.Equal("sql-host-01", gateway.LastDatabaseRequest!.ServerName);
        Assert.Equal("RealEstate_ACME", gateway.LastDatabaseRequest.DatabaseName);
        Assert.Equal("Tenant_ACME", gateway.LastDatabaseRequest.CredentialKey);
        Assert.Equal(0, gateway.ConnectionTestCallCount);

        // HTTP 409 conflict surfaced clearly
        gateway.NextException = new ApiClientException(
            "A tenant database registration using the specified CredentialKey already exists.",
            statusCode: 409);
        var conflictResult = await controller.RegisterCompanyDatabaseAsync(
            5, "sql-host-01", "RealEstate_ACME", "Tenant_ACME", CancellationToken.None);
        Assert.False(conflictResult.Succeeded);
        Assert.Contains("already exists", conflictResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateDatabaseActionsAndToggleStatus_PreservesLastActiveDatabaseGuard()
    {
        var gateway = new RecordingPlatformGateway();
        var controller = new PlatformCompaniesController(gateway);

        var db1 = new PlatformCompanyDetailDatabaseDto
        {
            CompanyDatabaseId = 10,
            ServerName = "sql1",
            DatabaseName = "Tenant_A",
            IsActive = true,
            IsValidForActivation = true,
            IsRuntimeConfigured = true
        };
        var db2 = new PlatformCompanyDetailDatabaseDto
        {
            CompanyDatabaseId = 11,
            ServerName = "sql2",
            DatabaseName = "Tenant_B",
            IsActive = true,
            IsValidForActivation = true,
            IsRuntimeConfigured = true
        };

        var activeSingleDbCompany = new PlatformCompanyDetailDto
        {
            CompanyId = 1,
            CompanyCode = "ACME",
            IsActive = true,
            ValidActiveDatabaseCount = 1,
            Databases = [db1]
        };

        var lastActiveState = controller.EvaluateDatabaseActions(activeSingleDbCompany, db1, isBusy: false);
        Assert.True(lastActiveState.WillBlockIfLastActiveOnActiveCompany);
        Assert.Equal("Disable Database", lastActiveState.ToggleButtonText);
        Assert.Contains("last active valid database", lastActiveState.ActionHint, StringComparison.OrdinalIgnoreCase);

        var activeTwoDbCompany = new PlatformCompanyDetailDto
        {
            CompanyId = 1,
            CompanyCode = "ACME",
            IsActive = true,
            ValidActiveDatabaseCount = 2,
            Databases = [db1, db2]
        };

        var safeDisableState = controller.EvaluateDatabaseActions(activeTwoDbCompany, db1, isBusy: false);
        Assert.False(safeDisableState.WillBlockIfLastActiveOnActiveCompany);
        Assert.True(safeDisableState.CanToggleStatus);
        Assert.True(safeDisableState.CanTestConnection);

        // Controller surfaces backend HTTP 409 clearly
        gateway.NextException = new ApiClientException(
            "Cannot disable the last active valid tenant database while the company is Active.",
            statusCode: 409);
        var blockedResult = await controller.UpdateCompanyDatabaseStatusAsync(1, 10, false, CancellationToken.None);
        Assert.False(blockedResult.Succeeded);
        Assert.Contains("last active valid tenant database", blockedResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        // Successful toggle updates gateway
        gateway.NextException = null;
        gateway.NextDetailResponse = activeSingleDbCompany;
        var okToggle = await controller.UpdateCompanyDatabaseStatusAsync(1, 10, true, CancellationToken.None);
        Assert.True(okToggle.Succeeded);
        Assert.Equal((1, 10, true), gateway.LastDatabaseStatusUpdate);
    }

    [Fact]
    public async Task TestDatabaseConnectionAsync_RunsOnlyWhenInvokedAndHandlesSanitizedResults()
    {
        var gateway = new RecordingPlatformGateway
        {
            NextCompaniesResponse = new PlatformCompaniesResponseDto(),
            NextDetailResponse = new PlatformCompanyDetailDto { CompanyId = 3, CompanyCode = "ACME" },
            NextConnectionTestResponse = new PlatformDatabaseConnectionTestResponseDto
            {
                CompanyDatabaseId = 12,
                ConfigurationValid = true,
                DatabaseConnected = true,
                Message = "Successfully connected to the target tenant database."
            }
        };
        var controller = new PlatformCompaniesController(gateway);

        // Loading companies or company detail must NEVER trigger connection tests automatically
        await controller.LoadCompaniesAsync(null, null, CancellationToken.None);
        await controller.GetCompanyDetailAsync(3, CancellationToken.None);
        Assert.Equal(0, gateway.ConnectionTestCallCount);

        // Explicit test invocation
        var connected = await controller.TestDatabaseConnectionAsync(3, 12, CancellationToken.None);
        Assert.Equal(1, gateway.ConnectionTestCallCount);
        Assert.True(connected.Succeeded);
        Assert.True(connected.Result!.ConfigurationValid);
        Assert.True(connected.Result.DatabaseConnected);

        // Failed connection / incomplete config
        gateway.NextConnectionTestResponse = new PlatformDatabaseConnectionTestResponseDto
        {
            CompanyDatabaseId = 12,
            ConfigurationValid = false,
            DatabaseConnected = false,
            Message = "Tenant database configuration or server-side runtime credentials are incomplete or invalid."
        };
        var failed = await controller.TestDatabaseConnectionAsync(3, 12, CancellationToken.None);
        Assert.True(failed.Succeeded);
        Assert.False(failed.Result!.ConfigurationValid);
        Assert.False(failed.Result.DatabaseConnected);

        // Transport / 401 expiration handling
        gateway.NextException = new ApiClientException("Session expired.", statusCode: 401);
        var unauthorized = await controller.TestDatabaseConnectionAsync(3, 12, CancellationToken.None);
        Assert.False(unauthorized.Succeeded);
        Assert.True(unauthorized.SessionExpired);
    }

    // -----------------------------------------------------------------------
    // 4. Platform Audit Logs Filtering, Pagination & Snapshot Formatting (Task 4)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LoadAuditLogsAsync_ValidatesFiltersRespectsMaxPageSize50AndForwardsQuery()
    {
        var gateway = new RecordingPlatformGateway
        {
            NextAuditLogsResponse = new PlatformAuditLogListResponseDto
            {
                Page = 2,
                PageSize = 50,
                TotalCount = 75,
                TotalPages = 2,
                Items = []
            }
        };
        var controller = new PlatformCompaniesController(gateway);

        // PageSize > 50 rejected
        var invalidPageSize = await controller.LoadAuditLogsAsync(
            new PlatformAuditFilterModel { Page = 1, PageSize = 51 },
            CancellationToken.None);
        Assert.False(invalidPageSize.Succeeded);
        Assert.Null(gateway.LastAuditLogsQuery);

        // Invalid date range rejected
        var invalidDates = await controller.LoadAuditLogsAsync(
            new PlatformAuditFilterModel
            {
                Page = 1,
                PageSize = 25,
                UseDateRange = true,
                DateFrom = new DateOnly(2026, 6, 10),
                DateTo = new DateOnly(2026, 6, 1)
            },
            CancellationToken.None);
        Assert.False(invalidDates.Succeeded);

        // Valid query forwarded cleanly
        var ok = await controller.LoadAuditLogsAsync(
            new PlatformAuditFilterModel
            {
                Page = 2,
                PageSize = 50,
                CompanyId = 4,
                Action = PlatformAuditActionCodes.CompanyDatabaseActivated,
                UseDateRange = true,
                DateFrom = new DateOnly(2026, 6, 1),
                DateTo = new DateOnly(2026, 6, 10),
                Search = "  admin  "
            },
            CancellationToken.None);

        Assert.True(ok.Succeeded);
        Assert.NotNull(gateway.LastAuditLogsQuery);
        Assert.Equal(2, gateway.LastAuditLogsQuery!.Page);
        Assert.Equal(50, gateway.LastAuditLogsQuery.PageSize);
        Assert.Equal(4, gateway.LastAuditLogsQuery.CompanyId);
        Assert.Equal(PlatformAuditActionCodes.CompanyDatabaseActivated, gateway.LastAuditLogsQuery.Action);
        Assert.Equal(new DateOnly(2026, 6, 1), gateway.LastAuditLogsQuery.DateFrom);
        Assert.Equal(new DateOnly(2026, 6, 10), gateway.LastAuditLogsQuery.DateTo);
        Assert.Equal("admin", gateway.LastAuditLogsQuery.Search);
    }

    [Fact]
    public void AuditSnapshotFormatting_FormatsJsonSafelyRedactsSecretsAndHandlesEmptyValues()
    {
        Assert.Equal("None", PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay(null));
        Assert.Equal("None", PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay("   "));
        Assert.Equal("Snapshot JSON could not be parsed.", PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay("{not-json"));

        const string oldJson = "{\"IsActive\":false,\"Password\":\"secret123\",\"CredentialKey\":\"HiddenKey\"}";
        const string newJson = "{\"IsActive\":true,\"DatabaseName\":\"TenantCRM_A\",\"ConnectionString\":\"Server=x\"}";

        string formattedOld = PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay(oldJson);
        string formattedNew = PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay(newJson);

        Assert.Contains("\"IsActive\": false", formattedOld, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", formattedOld, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CredentialKey", formattedOld, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret123", formattedOld, StringComparison.Ordinal);

        Assert.Contains("\"DatabaseName\": \"TenantCRM_A\"", formattedNew, StringComparison.Ordinal);
        Assert.DoesNotContain("ConnectionString", formattedNew, StringComparison.OrdinalIgnoreCase);

        var fieldChanges = PlatformCompaniesController.BuildAuditSnapshotFieldChanges(oldJson, newJson);
        Assert.Contains(fieldChanges, c => c.FieldLabel == "Active Status" && c.BeforeValue == "No" && c.AfterValue == "Yes");
        Assert.Contains(fieldChanges, c => c.FieldLabel == "Database Name" && c.BeforeValue == "—" && c.AfterValue == "TenantCRM_A");
        Assert.DoesNotContain(fieldChanges, c => c.FieldLabel.Contains("Password", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(fieldChanges, c => c.FieldLabel.Contains("Credential", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(fieldChanges, c => c.FieldLabel.Contains("Connection", StringComparison.OrdinalIgnoreCase));
    }

    // -----------------------------------------------------------------------
    // 5. CrmApiClient Non-SuperAdmin Guards for New Batch 1/2 Methods
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData(DesktopRoles.Admin)]
    [InlineData(DesktopRoles.Agent)]
    public async Task CrmApiClient_Batch2PlatformMethods_BlockNonSuperAdminSessions(string? role)
    {
        var session = new UserSession();
        if (role is not null)
        {
            session.SetFromLogin(new LoginResponseDto
            {
                AccessToken = "company-token",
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

        var regDbEx = await Assert.ThrowsAsync<ApiClientException>(() =>
            client.RegisterCompanyDatabaseAsync(1, new RegisterCompanyDatabaseRequestDto
            {
                ServerName = "sql1",
                DatabaseName = "db1",
                CredentialKey = "key1"
            }));
        var statusEx = await Assert.ThrowsAsync<ApiClientException>(() =>
            client.UpdateCompanyDatabaseStatusAsync(1, 2, true));
        var testEx = await Assert.ThrowsAsync<ApiClientException>(() =>
            client.TestPlatformDatabaseConnectionAsync(1, 2));
        var auditEx = await Assert.ThrowsAsync<ApiClientException>(() =>
            client.GetPlatformAuditLogsAsync());

        Assert.Equal(403, regDbEx.StatusCode);
        Assert.Equal(403, statusEx.StatusCode);
        Assert.Equal(403, testEx.StatusCode);
        Assert.Equal(403, auditEx.StatusCode);
    }
}
