using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.desktop.Models;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class AuditLogTests
{
    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; } = "admin-01";
        public int? CompanyId { get; init; } = 1;
        public string? Email { get; init; } = "admin@company.local";
        public string? Role { get; init; } = AppRoles.Admin;
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StubTenantDatabaseResolver : ITenantDatabaseResolver
    {
        public Task<TenantDatabaseInfo> ResolveAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Stub resolver is not expected to resolve tenant databases in unit tests.");

        public Task<IReadOnlyList<TenantDatabaseSummary>> GetActiveTenantDatabasesAsync(
            int companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TenantDatabaseSummary>>(Array.Empty<TenantDatabaseSummary>());
    }

    private sealed class StubTenantDbContextFactory : ITenantDbContextFactory
    {
        public Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Stub factory is not expected to open SQL connections in unit tests.");
    }

    [Fact]
    public void AuthorizeAdminOnly_EnforcesAuthenticationCompanyAndRole()
    {
        var unauth = new StubUserAccessor { IsAuthenticated = false, UserId = null, CompanyId = null, Role = null };
        Assert.False(AuditLogRules.AuthorizeAdminOnly(unauth, 1).IsAllowed);
        Assert.Equal(StatusCodes.Status401Unauthorized, AuditLogRules.AuthorizeAdminOnly(unauth, 1).StatusCode);

        var agent = new StubUserAccessor { UserId = "agent-01", CompanyId = 1, Role = AppRoles.Agent };
        var agentDecision = AuditLogRules.AuthorizeAdminOnly(agent, 1);
        Assert.False(agentDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, agentDecision.StatusCode);

        var crossCompanyAdmin = new StubUserAccessor { UserId = "admin-02", CompanyId = 2, Role = AppRoles.Admin };
        var crossDecision = AuditLogRules.AuthorizeAdminOnly(crossCompanyAdmin, 1);
        Assert.False(crossDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, crossDecision.StatusCode);

        var sameCompanyAdmin = new StubUserAccessor { UserId = "admin-01", CompanyId = 1, Role = AppRoles.Admin };
        Assert.True(AuditLogRules.AuthorizeAdminOnly(sameCompanyAdmin, 1).IsAllowed);
    }

    [Fact]
    public void ValidateQuery_RejectsInvalidInputsAndNormalizesValidFilters()
    {
        var (defaults, defaultErrors) = AuditLogRules.ValidateQuery(null, null, null, null, null, null, null, null);
        Assert.Empty(defaultErrors);
        Assert.NotNull(defaults);
        Assert.Equal(AuditLogRules.DefaultPage, defaults!.Page);
        Assert.Equal(AuditLogRules.DefaultPageSize, defaults.PageSize);

        var (normalized, normErrors) = AuditLogRules.ValidateQuery(
            2,
            50,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 5),
            " user-1 ",
            " property ",
            " propertyupdated ",
            " Villa ");
        Assert.Empty(normErrors);
        Assert.NotNull(normalized);
        Assert.Equal(2, normalized!.Page);
        Assert.Equal(50, normalized.PageSize);
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), normalized.UtcStart);
        Assert.Equal(new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc), normalized.UtcEndExclusive);
        Assert.Equal("user-1", normalized.ActorUserId);
        Assert.Equal(AuditEntityTypes.Property, normalized.EntityType);
        Assert.Equal(AuditActions.PropertyUpdated, normalized.Action);
        Assert.Equal("Villa", normalized.Search);

        var (invalid, errors) = AuditLogRules.ValidateQuery(
            0,
            AuditLogRules.MaxPageSize + 1,
            new DateOnly(2026, 11, 10),
            new DateOnly(2026, 11, 1),
            new string('a', 451),
            "UnknownModule",
            "UnknownAction",
            new string('s', AuditLogRules.MaxSearchLength + 1));

        Assert.Null(invalid);
        Assert.True(errors.ContainsKey("page"));
        Assert.True(errors.ContainsKey("pageSize"));
        Assert.True(errors.ContainsKey("dateRange"));
        Assert.True(errors.ContainsKey("actorUserId"));
        Assert.True(errors.ContainsKey("entityType"));
        Assert.True(errors.ContainsKey("action"));
        Assert.True(errors.ContainsKey("search"));
    }

    [Theory]
    [InlineData("Password", true)]
    [InlineData("PasswordHash", true)]
    [InlineData("TemporaryPassword", true)]
    [InlineData("SecurityStamp", true)]
    [InlineData("ConcurrencyStamp", true)]
    [InlineData("RefreshToken", true)]
    [InlineData("ClientSecret", true)]
    [InlineData("CredentialKey", true)]
    [InlineData("ApiKey", true)]
    [InlineData("Email", false)]
    [InlineData("ListingPrice", false)]
    [InlineData("Status", false)]
    public void IsSensitiveFieldName_IdentifiesSecretsAndAllowsNormalFields(string fieldName, bool expectedSensitive)
    {
        Assert.Equal(expectedSensitive, AuditLogRules.IsSensitiveFieldName(fieldName));
    }

    [Fact]
    public void BuildChangedSnapshots_CapturesOnlyChangedNonSensitiveFieldsAndTruncates()
    {
        string longBefore = new('A', 650);
        string longAfter = new('B', 650);

        var before = new Dictionary<string, object?>
        {
            ["Title"] = "Old House",
            ["Status"] = "Available",
            ["Password"] = "old-secret-123",
            ["PasswordHash"] = "AQAAAA...",
            ["SecurityStamp"] = "stamp-1",
            ["ApiKey"] = "key-1",
            ["Notes"] = longBefore,
        };

        var after = new Dictionary<string, object?>
        {
            ["Title"] = "New House",
            ["Status"] = "Available",
            ["Password"] = "new-secret-456",
            ["PasswordHash"] = "AQBBBB...",
            ["SecurityStamp"] = "stamp-2",
            ["ApiKey"] = "key-2",
            ["Notes"] = longAfter,
        };

        var (oldJson, newJson) = AuditLogRules.BuildChangedSnapshots(before, after);
        Assert.NotNull(oldJson);
        Assert.NotNull(newJson);

        Assert.Contains("\"Title\":\"Old House\"", oldJson);
        Assert.Contains("\"Title\":\"New House\"", newJson);
        Assert.DoesNotContain("Status", oldJson);
        Assert.DoesNotContain("Password", oldJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", oldJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ApiKey", oldJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("old-secret-123", oldJson);
        Assert.DoesNotContain("new-secret-456", newJson);

        var parsed = AuditLogPresentationFormatter.ParseFieldChanges(oldJson, newJson);
        var notesChange = Assert.Single(parsed, c => c.FieldLabel == "Notes");
        Assert.Equal(AuditLogRules.MaxFieldValueLength, notesChange.BeforeValue.Length);
        Assert.Equal(AuditLogRules.MaxFieldValueLength, notesChange.AfterValue.Length);
    }

    [Fact]
    public void ResolveActorFallbackName_HandlesPresentEmailAndDeletedUsers()
    {
        Assert.Equal("Alice Admin", AuditLogRules.ResolveActorFallbackName("Alice Admin", "alice@test.local", "u-123456789"));
        Assert.Equal("alice@test.local", AuditLogRules.ResolveActorFallbackName("   ", "alice@test.local", "u-123456789"));
        Assert.Equal("Former User (u-123456)", AuditLogRules.ResolveActorFallbackName(null, null, "u-123456789"));
    }

    [Fact]
    public async Task AuditLogRecorder_RejectsMissingActorClaimsAndParsesDatabaseHeader()
    {
        using var scope = CreateMinimalRecorder(out var recorder);
        var unauthenticated = new StubUserAccessor { IsAuthenticated = false, UserId = null };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            recorder.ResolveActorAsync(unauthenticated));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            recorder.RecordForMasterUserChangeAsync(
                companyId: 0,
                preferredCompanyDatabaseId: 1,
                new StubUserAccessor(),
                new AuditLogEntry(AuditActions.UserCreated, AuditEntityTypes.User, "u1", "User 1", "Created user.")));

        var ctx = new DefaultHttpContext();
        Assert.Null(AuditLogRecorder.TryReadPreferredDatabaseId(null));
        Assert.Null(AuditLogRecorder.TryReadPreferredDatabaseId(ctx));

        ctx.Request.Headers[AuditLogRecorder.CompanyDatabaseHeaderName] = "abc";
        Assert.Null(AuditLogRecorder.TryReadPreferredDatabaseId(ctx));

        ctx.Request.Headers[AuditLogRecorder.CompanyDatabaseHeaderName] = "0";
        Assert.Null(AuditLogRecorder.TryReadPreferredDatabaseId(ctx));

        ctx.Request.Headers[AuditLogRecorder.CompanyDatabaseHeaderName] = " 14 ";
        Assert.Equal(14, AuditLogRecorder.TryReadPreferredDatabaseId(ctx));
    }

    [Fact]
    public void PresentationFormatter_FormatsLabelsModulesAndBeforeAfterRowsCleanly()
    {
        Assert.Equal("User Created", AuditLogPresentationFormatter.FormatActionLabel(AuditActions.UserCreated));
        Assert.Equal("Property Updated", AuditLogPresentationFormatter.FormatActionLabel(AuditActions.PropertyUpdated));
        Assert.Equal("Lead Reassigned", AuditLogPresentationFormatter.FormatActionLabel(AuditActions.LeadReassigned));
        Assert.Equal("Appointment Rescheduled", AuditLogPresentationFormatter.FormatActionLabel(AuditActions.AppointmentRescheduled));
        Assert.Equal("Commission Approved", AuditLogPresentationFormatter.FormatActionLabel(AuditActions.CommissionApproved));
        Assert.Equal("Custom Future Action", AuditLogPresentationFormatter.FormatActionLabel("CustomFutureAction"));

        Assert.Equal("Users & Agents", AuditLogPresentationFormatter.FormatModuleLabel(AuditEntityTypes.User));
        Assert.Equal("Sales Opportunities", AuditLogPresentationFormatter.FormatModuleLabel(AuditEntityTypes.SalesOpportunity));
        Assert.Equal("Viewing Appointments", AuditLogPresentationFormatter.FormatModuleLabel(AuditEntityTypes.ViewingAppointment));
        Assert.Equal("Commission Rules", AuditLogPresentationFormatter.FormatModuleLabel(AuditEntityTypes.CommissionRule));

        var commissionActions = AuditLogPresentationFormatter.GetActionOptions(AuditEntityTypes.Commission);
        Assert.Contains(commissionActions, o => o.Code == AuditActions.CommissionApproved && o.Label == "Commission Approved");
        Assert.DoesNotContain(commissionActions, o => o.Code == AuditActions.PropertyCreated);

        var rows = AuditLogPresentationFormatter.ParseFieldChanges(
            "{\"IsActive\":\"false\",\"EstimatedValue\":\"1250000\",\"Notes\":null}",
            "{\"IsActive\":\"true\",\"EstimatedValue\":\"1500000\",\"Notes\":\"Verified\"}");

        Assert.Collection(
            rows,
            r =>
            {
                Assert.Equal("Active Status", r.FieldLabel);
                Assert.Equal("No", r.BeforeValue);
                Assert.Equal("Yes", r.AfterValue);
            },
            r =>
            {
                Assert.Equal("Estimated Value", r.FieldLabel);
                Assert.Equal("1250000", r.BeforeValue);
                Assert.Equal("1500000", r.AfterValue);
            },
            r =>
            {
                Assert.Equal("Notes", r.FieldLabel);
                Assert.Equal("—", r.BeforeValue);
                Assert.Equal("Verified", r.AfterValue);
            });

        Assert.Empty(AuditLogPresentationFormatter.ParseFieldChanges("not-valid-json", null));

        var moduleCodes = AuditLogPresentationFormatter.GetModuleOptions()
            .Where(o => o.Code is not null)
            .Select(o => o.Code!)
            .ToArray();
        Assert.Equal(AuditEntityTypes.All.OrderBy(x => x), moduleCodes.OrderBy(x => x));

        var actionCodes = AuditLogPresentationFormatter.GetActionOptions()
            .Where(o => o.Code is not null)
            .Select(o => o.Code!)
            .ToArray();
        Assert.Equal(AuditActions.All.OrderBy(x => x), actionCodes.OrderBy(x => x));
    }

    [Fact]
    public async Task MapAuditLogEndpoints_RegistersAppendOnlyAdminGetRoutesOnly()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<IAuthenticatedUserAccessor>(new StubUserAccessor());
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        var app = builder.Build();
        try
        {
            app.MapAuditLogEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.Equal(2, endpoints.Count);
            foreach (var endpoint in endpoints)
            {
                var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>();
                Assert.Equal(["GET"], methods.ToArray());

                var auth = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.AdminOnly, StringComparison.Ordinal));
            }
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void AddWithActor_StagesAuditEntryWithoutQueryingMasterDb()
    {
        using var scope = CreateMinimalRecorder(out var recorder);
        var tenantOpts = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=localhost;Database=UnusedUnitTestTenantDb;User Id=u;Password=p;Encrypt=True;TrustServerCertificate=True;")
            .Options;
        using var tenantDb = new TenantCRMdbContext(tenantOpts);

        var actor = new AuditActorInfo("agent-99", "Pre-Resolved Agent", "agent99@test.local", AppRoles.Agent);
        recorder.AddWithActor(
            tenantDb,
            actor,
            new AuditLogEntry(
                AuditActions.LeadConverted,
                AuditEntityTypes.Lead,
                "42",
                "LD-0042 -> CUST-00042",
                "Converted lead 'LD-0042' to customer 'CUST-00042'."));

        var staged = Assert.Single(tenantDb.ChangeTracker.Entries<AuditLog>()).Entity;
        Assert.Equal("agent-99", staged.ActorUserId);
        Assert.Equal("Pre-Resolved Agent", staged.ActorDisplayName);
        Assert.Equal(AuditActions.LeadConverted, staged.Action);
        Assert.Equal(AuditEntityTypes.Lead, staged.EntityType);
        Assert.Equal("42", staged.EntityId);
    }

    private static IDisposable CreateMinimalRecorder(out AuditLogRecorder recorder)
    {
        var services = new ServiceCollection();
        services.AddDbContext<MasterCRMdbContext>(opts =>
            opts.UseSqlServer("Server=localhost;Database=UnusedUnitTestDb;User Id=u;Password=p;Encrypt=True;TrustServerCertificate=True;"));
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        recorder = new AuditLogRecorder(masterDb, new StubTenantDatabaseResolver(), new StubTenantDbContextFactory());
        return new CompositeDisposable(scope, provider);
    }

    private sealed class CompositeDisposable(params IDisposable[] items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items)
            {
                item.Dispose();
            }
        }
    }
}
