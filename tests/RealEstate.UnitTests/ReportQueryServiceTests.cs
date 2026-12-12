using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public class ReportQueryServiceTests
{
    [Fact]
    public void ScopedRegistration_CreatesDistinctInstancePerScopeAndReusesWithinScope()
    {
        var services = new ServiceCollection();
        services.AddScoped<ReportQueryService>();

        using var provider = services.BuildServiceProvider();
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var firstInScope1 = scope1.ServiceProvider.GetRequiredService<ReportQueryService>();
        var secondInScope1 = scope1.ServiceProvider.GetRequiredService<ReportQueryService>();
        var fromScope2 = scope2.ServiceProvider.GetRequiredService<ReportQueryService>();

        Assert.Same(firstInScope1, secondInScope1);
        Assert.NotSame(firstInScope1, fromScope2);
    }

    [Fact]
    public async Task Guards_NullOrInvalidArguments_ThrowExpectedExceptions()
    {
        var service = new ReportQueryService();
        var tenantOptions = new DbContextOptionsBuilder<TenantCRMdbContext>().Options;
        var masterOptions = new DbContextOptionsBuilder<MasterCRMdbContext>().Options;
        await using var tenantDb = new TenantCRMdbContext(tenantOptions);
        await using var masterDb = new MasterCRMdbContext(masterOptions);
        var admin = CreateUser(AppRoles.Admin, "admin-1");
        var nowUtc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildPropertyInventoryAsync(null!, admin, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildPropertyInventoryAsync(tenantDb, null!, null, null, null, null, null, nowUtc, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildLeadsCustomersAsync(null!, admin, null, null, null, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildLeadsCustomersAsync(tenantDb, null!, null, null, null, null, null, null, null, null, nowUtc, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildCustomerRetentionAsync(null!, null, null, null, null, null, null, nowUtc, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildSalesPerformanceAsync(null!, admin, null, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildSalesPerformanceAsync(tenantDb, null!, null, null, null, null, null, null, nowUtc, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildAgentPerformanceAsync(null!, masterDb, 1, admin, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildAgentPerformanceAsync(tenantDb, null!, 1, admin, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.BuildAgentPerformanceAsync(tenantDb, masterDb, 0, admin, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildAgentPerformanceAsync(tenantDb, masterDb, 1, null!, null, null, null, null, null, nowUtc, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildActivityReportAsync(null!, admin, null, null, null, null, null, nowUtc, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.BuildActivityReportAsync(tenantDb, null!, null, null, null, null, null, nowUtc, CancellationToken.None));
    }

    [Fact]
    public async Task CancellationRequested_PropagatesOperationCanceledExceptionAcrossAllSixBuilders()
    {
        var service = new ReportQueryService();
        var tenantOptions = new DbContextOptionsBuilder<TenantCRMdbContext>().Options;
        var masterOptions = new DbContextOptionsBuilder<MasterCRMdbContext>().Options;
        await using var tenantDb = new TenantCRMdbContext(tenantOptions);
        await using var masterDb = new MasterCRMdbContext(masterOptions);
        var admin = CreateUser(AppRoles.Admin, "admin-1");
        var nowUtc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildPropertyInventoryAsync(tenantDb, admin, null, null, null, null, null, nowUtc, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildLeadsCustomersAsync(tenantDb, admin, null, null, null, null, null, null, null, null, nowUtc, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildCustomerRetentionAsync(tenantDb, null, null, null, null, null, null, nowUtc, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildSalesPerformanceAsync(tenantDb, admin, null, null, null, null, null, null, nowUtc, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildAgentPerformanceAsync(tenantDb, masterDb, 1, admin, null, null, null, null, null, nowUtc, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.BuildActivityReportAsync(tenantDb, admin, null, null, null, null, null, nowUtc, cts.Token));
    }

    [Fact]
    public void ScopeAndTimestampHelpers_ReturnExpectedValues()
    {
        var admin = CreateUser(AppRoles.Admin, "admin-1");
        var agent = CreateUser(AppRoles.Agent, "agent-1");

        Assert.Equal("Company", ReportQueryService.GetScopeLabel(admin));
        Assert.Equal("Agent", ReportQueryService.GetScopeLabel(agent));

        var unspecified = new DateTime(2026, 12, 8, 9, 30, 0, DateTimeKind.Unspecified);
        var specified = ReportQueryService.SpecifyUtc(unspecified);
        Assert.Equal(DateTimeKind.Utc, specified.Kind);
        Assert.Equal(unspecified, DateTime.SpecifyKind(specified, DateTimeKind.Unspecified));

        var utc = new DateTime(2026, 12, 8, 9, 30, 0, DateTimeKind.Utc);
        Assert.Equal(utc, ReportQueryService.SpecifyUtc(utc));
    }

    private static IAuthenticatedUserAccessor CreateUser(string role, string userId) => new StubUserAccessor
    {
        IsAuthenticated = true,
        UserId = userId,
        CompanyId = 1,
        Role = role
    };

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; }
        public string? UserId { get; init; }
        public int? CompanyId { get; init; }
        public string? Email => $"{UserId}@test.local";
        public string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.OrdinalIgnoreCase);
    }
}
