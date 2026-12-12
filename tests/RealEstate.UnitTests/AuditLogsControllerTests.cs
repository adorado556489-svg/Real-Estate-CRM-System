using RealEstate.desktop.Controllers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public class AuditLogsControllerTests
{
    [Fact]
    public void BuildHeaderSubtitle_UsesCompanyAndTenantDatabaseNamesWithFallbacks()
    {
        var gateway = new FakeAuditLogsApiGateway
        {
            Company = new AuthenticatedCompanyDto { CompanyId = 1, CompanyCode = "ACME", CompanyName = "Acme Realty" },
            ActiveCompanyDatabaseId = 12,
            TenantDatabases =
            [
                new TenantDatabaseSummaryDto { CompanyDatabaseId = 12, CompanyCode = "ACME-N", CompanyName = "Acme North DB" },
            ],
        };
        var controller = new AuditLogsController(gateway);

        Assert.Equal("Acme Realty • Acme North DB — Admin-only audit log explorer", controller.BuildHeaderSubtitle());

        gateway.Company = new AuthenticatedCompanyDto { CompanyId = 1, CompanyName = "  " };
        gateway.TenantDatabases = [];
        Assert.Equal("Active Company • Database 12 — Admin-only audit log explorer", controller.BuildHeaderSubtitle());

        gateway.Company = null;
        gateway.ActiveCompanyDatabaseId = null;
        Assert.Equal("Active Company • Tenant Database — Admin-only audit log explorer", controller.BuildHeaderSubtitle());
    }

    [Fact]
    public async Task LoadAuditLogsPageAsync_GuardsInactiveSessionNonAdminAndInvalidDateRange()
    {
        var gateway = new FakeAuditLogsApiGateway
        {
            IsAuthenticated = false,
            IsAdmin = false,
            ActiveCompanyDatabaseId = null,
        };
        var controller = new AuditLogsController(gateway);

        Assert.False(controller.HasActiveSession);
        var inactive = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel());
        Assert.False(inactive.Succeeded);
        Assert.True(inactive.IsSessionInactive);
        Assert.Equal(0, gateway.GetAuditLogsCalls);

        gateway.IsAuthenticated = true;
        gateway.ActiveCompanyDatabaseId = 5;
        gateway.IsAdmin = false;
        Assert.True(controller.HasActiveSession);

        var nonAdmin = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel());
        Assert.False(nonAdmin.Succeeded);
        Assert.True(nonAdmin.IsUnauthorizedRole);
        Assert.False(nonAdmin.CanRetry);
        Assert.Equal("Audit Logs are restricted to company Administrators.", nonAdmin.ErrorMessage);
        Assert.Equal(0, gateway.GetAuditLogsCalls);

        gateway.IsAdmin = true;
        var invalidDateResult = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel
        {
            UseDateRange = true,
            DateFrom = new DateOnly(2026, 5, 10),
            DateTo = new DateOnly(2026, 5, 1),
        });
        Assert.False(invalidDateResult.Succeeded);
        Assert.False(invalidDateResult.CanRetry);
        Assert.Equal("The 'From' date cannot be later than the 'To' date.", invalidDateResult.ErrorMessage);
        Assert.Equal(0, gateway.GetAuditLogsCalls);
    }

    [Fact]
    public async Task LoadAuditLogsPageAsync_LoadsAndMapsPageAndClampsOutOfRangePage()
    {
        var gateway = new FakeAuditLogsApiGateway
        {
            IsAuthenticated = true,
            IsAdmin = true,
            ActiveCompanyDatabaseId = 5,
            OnGetAuditLogs = query =>
            {
                if (query.Page > 2)
                {
                    return new PaginatedAuditLogsDto
                    {
                        Page = query.Page,
                        PageSize = query.PageSize,
                        TotalCount = 30,
                        TotalPages = 2,
                        Items = [],
                    };
                }

                return new PaginatedAuditLogsDto
                {
                    Page = query.Page,
                    PageSize = query.PageSize,
                    TotalCount = 30,
                    TotalPages = 2,
                    Items =
                    [
                        new AuditLogListItemDto
                        {
                            AuditLogId = 42,
                            ActorUserId = "u-1",
                            ActorDisplayName = "Ada Admin",
                            ActorEmail = "ada@acme.test",
                            ActorRole = "Admin",
                            Action = "PROPERTY_UPDATED",
                            EntityType = "Property",
                            EntityId = "99",
                            EntityDisplayLabel = "PRP-0099",
                            Description = "Updated price",
                            HasFieldChanges = true,
                            CreatedAtUtc = new DateTime(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc),
                        },
                    ],
                    AvailableActors =
                    [
                        new AuditLogActorOptionDto { UserId = "u-1", DisplayName = "Ada Admin", Email = "ada@acme.test" },
                    ],
                };
            },
        };
        var controller = new AuditLogsController(gateway);

        var result = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel
        {
            Page = 5,
            PageSize = 15,
            ActorUserId = "  u-1  ",
            EntityType = "  Property ",
            Action = "  PROPERTY_UPDATED ",
            Search = "  PRP  ",
        });

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Page);
        Assert.Equal(2, gateway.GetAuditLogsCalls);
        Assert.Equal(2, result.Page.Page);
        Assert.Single(result.Page.Items);
        Assert.Equal(42, result.Page.Items[0].AuditLogId);
        Assert.Equal("PRP-0099", result.Page.Items[0].TargetDisplay);
        Assert.Single(result.Page.AvailableActors);
        Assert.Equal("u-1", gateway.LastQuery!.ActorUserId);
        Assert.Equal("Property", gateway.LastQuery.EntityType);
        Assert.Equal("PROPERTY_UPDATED", gateway.LastQuery.Action);
        Assert.Equal("PRP", gateway.LastQuery.Search);
    }

    [Fact]
    public async Task LoadAuditLogsPageAsync_HandlesApiErrorsSessionExpiryCancellationAndUnexpectedExceptions()
    {
        var gateway = new FakeAuditLogsApiGateway
        {
            IsAuthenticated = true,
            IsAdmin = true,
            ActiveCompanyDatabaseId = 5,
            GetAuditLogsException = new ApiClientException("Audit service unavailable", 503),
        };
        var controller = new AuditLogsController(gateway);

        var apiError = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel());
        Assert.False(apiError.Succeeded);
        Assert.True(apiError.CanRetry);
        Assert.Equal("Audit service unavailable", apiError.ErrorMessage);

        gateway.GetAuditLogsException = new ApiClientException("Unauthorized", 401);
        gateway.IsAuthenticated = true;
        var expired = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel());
        Assert.False(expired.Succeeded);
        Assert.True(expired.SessionExpired);

        gateway.IsAuthenticated = true;
        gateway.GetAuditLogsException = new InvalidOperationException("Corrupt JSON");
        var unexpected = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel());
        Assert.False(unexpected.Succeeded);
        Assert.True(unexpected.CanRetry);
        Assert.Contains("Corrupt JSON", unexpected.ErrorMessage);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.GetAuditLogsException = new OperationCanceledException(cts.Token);
        var canceled = await controller.LoadAuditLogsPageAsync(new AuditLogFilterModel(), cts.Token);
        Assert.False(canceled.Succeeded);
        Assert.True(canceled.WasCanceled);
    }

    [Fact]
    public async Task LoadAuditLogDetailAsync_CoversValidationSuccessErrorsAndLegacyMethods()
    {
        var gateway = new FakeAuditLogsApiGateway
        {
            IsAuthenticated = true,
            IsAdmin = true,
            ActiveCompanyDatabaseId = 5,
            DetailResponse = new AuditLogDetailDto
            {
                AuditLogId = 101,
                ActorUserId = "u-1",
                ActorDisplayName = "Ada Admin",
                ActorEmail = "ada@acme.test",
                ActorRole = "Admin",
                Action = "USER_UPDATED",
                EntityType = "User",
                EntityId = "u-2",
                EntityDisplayLabel = "Bob Agent",
                Description = "Activated user",
                OldValues = "{\"IsActive\":false}",
                NewValues = "{\"IsActive\":true}",
                CreatedAtUtc = new DateTime(2026, 4, 2, 12, 0, 0, DateTimeKind.Utc),
            },
        };
        var controller = new AuditLogsController(gateway);

        Assert.NotEmpty(controller.GetModuleOptions());
        Assert.NotEmpty(controller.GetActionOptions());

        var invalidId = await controller.LoadAuditLogDetailAsync(0);
        Assert.False(invalidId.Succeeded);
        Assert.False(invalidId.CanRetry);
        Assert.Equal(0, gateway.GetAuditLogByIdCalls);

        var ok = await controller.LoadAuditLogDetailAsync(101);
        Assert.True(ok.Succeeded);
        Assert.NotNull(ok.Detail);
        Assert.Equal(101, ok.Detail.AuditLogId);
        Assert.Single(ok.Detail.FieldChanges);

        var legacyDetail = await controller.LoadDetailAsync(101);
        Assert.Equal(101, legacyDetail.AuditLogId);

        gateway.GetAuditLogByIdException = new ApiClientException("Not found", 404);
        var apiError = await controller.LoadAuditLogDetailAsync(101);
        Assert.False(apiError.Succeeded);
        Assert.True(apiError.CanRetry);
        Assert.Equal("Not found", apiError.ErrorMessage);

        gateway.IsAuthenticated = true;
        gateway.GetAuditLogByIdException = new ApiClientException("Unauthorized", 401);
        var expired = await controller.LoadAuditLogDetailAsync(101);
        Assert.True(expired.SessionExpired);

        gateway.IsAuthenticated = true;
        gateway.GetAuditLogByIdException = new Exception("Timeout");
        var unexpected = await controller.LoadAuditLogDetailAsync(101);
        Assert.True(unexpected.CanRetry);
        Assert.Contains("Timeout", unexpected.ErrorMessage);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.GetAuditLogByIdException = new OperationCanceledException(cts.Token);
        var canceled = await controller.LoadAuditLogDetailAsync(101, cts.Token);
        Assert.True(canceled.WasCanceled);
    }

    private sealed class FakeAuditLogsApiGateway : IAuditLogsApiGateway
    {
        public bool IsAuthenticated { get; set; }
        public bool IsAdmin { get; set; }
        public AuthenticatedCompanyDto? Company { get; set; }
        public int? ActiveCompanyDatabaseId { get; set; }
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = [];

        public Func<AuditLogsQuery, PaginatedAuditLogsDto>? OnGetAuditLogs { get; set; }
        public PaginatedAuditLogsDto PageResponse { get; set; } = new();
        public Exception? GetAuditLogsException { get; set; }
        public AuditLogDetailDto DetailResponse { get; set; } = new();
        public Exception? GetAuditLogByIdException { get; set; }

        public int GetAuditLogsCalls { get; private set; }
        public int GetAuditLogByIdCalls { get; private set; }
        public AuditLogsQuery? LastQuery { get; private set; }

        public Task<PaginatedAuditLogsDto> GetAuditLogsAsync(
            AuditLogsQuery query,
            CancellationToken cancellationToken)
        {
            GetAuditLogsCalls++;
            LastQuery = query;

            if (GetAuditLogsException is not null)
            {
                if (GetAuditLogsException is ApiClientException apiEx && apiEx.IsUnauthorized)
                {
                    IsAuthenticated = false;
                }

                throw GetAuditLogsException;
            }

            return Task.FromResult(OnGetAuditLogs is not null ? OnGetAuditLogs(query) : PageResponse);
        }

        public Task<AuditLogDetailDto> GetAuditLogByIdAsync(
            long auditLogId,
            CancellationToken cancellationToken)
        {
            GetAuditLogByIdCalls++;

            if (GetAuditLogByIdException is not null)
            {
                if (GetAuditLogByIdException is ApiClientException apiEx && apiEx.IsUnauthorized)
                {
                    IsAuthenticated = false;
                }

                throw GetAuditLogByIdException;
            }

            return Task.FromResult(DetailResponse);
        }
    }
}
