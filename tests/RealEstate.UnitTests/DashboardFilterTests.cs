using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.desktop.Common;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class DashboardFilterTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 77;
    private const int CompanyDbId = 2;
    private const string AdminUserId = "admin-1";
    private const string Agent1UserId = "agent-1";
    private const string Agent2UserId = "agent-2";

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = DashboardFilterTests.CompanyId;
        public string? Email { get; init; } = "user@crm.test";
        public string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }

    private static StubUserAccessor AdminUser(int companyId = CompanyId) => new()
    {
        UserId = AdminUserId,
        CompanyId = companyId,
        Role = AppRoles.Admin
    };

    private static StubUserAccessor AgentUser(string userId = Agent1UserId, int companyId = CompanyId) => new()
    {
        UserId = userId,
        CompanyId = companyId,
        Role = AppRoles.Agent
    };

    [Fact]
    public void DatePresets_ResolveExpectedInclusiveBoundariesIncludingRolloverAndLeapYear()
    {
        var today = new DateOnly(2026, 3, 15);

        Assert.Equal((null, null, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.AllTime, today)));
        Assert.Equal((today, today, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.Today, today)));
        Assert.Equal((new DateOnly(2026, 3, 9), today, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.Last7Days, today)));
        Assert.Equal((new DateOnly(2026, 2, 14), today, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.Last30Days, today)));
        Assert.Equal((new DateOnly(2026, 3, 1), today, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.ThisMonth, today)));
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.LastMonth, today)));
        Assert.Equal((new DateOnly(2026, 1, 1), today, true), AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.ThisYear, today)));

        // January rollover -> December of previous year, and leap year Feb 2024
        var janDay = new DateOnly(2026, 1, 5);
        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 31), true),
            AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.LastMonth, janDay)));

        var marchLeapYear = new DateOnly(2024, 3, 10);
        Assert.Equal((new DateOnly(2024, 2, 1), new DateOnly(2024, 2, 29), true),
            AsTuple(DashboardFilterState.ResolveDateRange(DashboardDatePreset.LastMonth, marchLeapYear)));
    }

    [Fact]
    public void CustomDateRange_RejectsStartLaterThanEndOnClientAndServer()
    {
        var clientRes = DashboardFilterState.ResolveDateRange(
            DashboardDatePreset.Custom,
            new DateOnly(2026, 11, 30),
            new DateOnly(2026, 11, 20),
            new DateOnly(2026, 11, 10));

        Assert.False(clientRes.IsValid);
        Assert.NotNull(clientRes.ValidationError);

        var serverRes = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(),
            CompanyId,
            CompanyDbId,
            new DateOnly(2026, 11, 20),
            new DateOnly(2026, 11, 10),
            null,
            null);

        Assert.False(serverRes.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, serverRes.StatusCode);
        Assert.True(serverRes.ValidationErrors?.ContainsKey("dateTo"));
    }

    [Fact]
    public void ValidateAndResolveFilters_EnforcesTenantAuthAndAgentSelfOnlySecurity()
    {
        // Unauthenticated -> 401
        var unauth = DashboardFilterRules.ValidateAndResolveFilters(
            new StubUserAccessor { IsAuthenticated = false },
            CompanyId,
            CompanyDbId,
            null, null, null, null);
        Assert.False(unauth.IsValid);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauth.StatusCode);

        // Wrong company -> 403
        var crossTenant = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(OtherCompanyId),
            CompanyId,
            CompanyDbId,
            null, null, null, null);
        Assert.False(crossTenant.IsValid);
        Assert.Equal(StatusCodes.Status403Forbidden, crossTenant.StatusCode);

        // Agent attempting to view another agent's records -> 403
        var agentTamper = DashboardFilterRules.ValidateAndResolveFilters(
            AgentUser(Agent1UserId),
            CompanyId,
            CompanyDbId,
            null, null, Agent2UserId, null);
        Assert.False(agentTamper.IsValid);
        Assert.Equal(StatusCodes.Status403Forbidden, agentTamper.StatusCode);

        // Agent sending null -> server enforces Agent's own UserId
        var agentDefault = DashboardFilterRules.ValidateAndResolveFilters(
            AgentUser(Agent1UserId),
            CompanyId,
            CompanyDbId,
            null, null, null, " Condominium ");
        Assert.True(agentDefault.IsValid);
        Assert.Equal(Agent1UserId, agentDefault.Criteria!.EffectiveAgentUserId);
        Assert.True(agentDefault.Criteria.IsAgentScoped);
        Assert.Equal("Condominium", agentDefault.Criteria.PropertyType);
        Assert.Equal("condominium", agentDefault.Criteria.NormalizedPropertyType);
    }

    [Fact]
    public void ValidateAndResolveFilters_RejectsInvalidLengthsAndControlCharacters()
    {
        var tooLongType = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(), CompanyId, CompanyDbId,
            null, null, null, new string('A', ReportRules.MaxFilterLength + 1));
        Assert.False(tooLongType.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, tooLongType.StatusCode);
        Assert.True(tooLongType.ValidationErrors?.ContainsKey("propertyType"));

        var controlCharType = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(), CompanyId, CompanyDbId,
            null, null, null, "Condo\r\nInjected");
        Assert.False(controlCharType.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, controlCharType.StatusCode);

        var tooLongAgent = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(), CompanyId, CompanyDbId,
            null, null, new string('u', DashboardFilterRules.MaxAgentIdLength + 1), null);
        Assert.False(tooLongAgent.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, tooLongAgent.StatusCode);
        Assert.True(tooLongAgent.ValidationErrors?.ContainsKey("assignedAgentUserId"));
    }

    [Fact]
    public void CombinedFilters_ApplyCorrectRelationshipsAcrossDashboardDatasets()
    {
        var nowUtc = new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);
        var condoPropA1 = new Property
        {
            PropertyId = 1,
            PropertyCode = "PROP-1",
            PropertyName = "Bayview Condo",
            PropertyType = "Condominium",
            ListingStatus = PropertyListingStatuses.Published,
            AssignedAgentUserId = Agent1UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc),
        };
        var housePropA1 = new Property
        {
            PropertyId = 2,
            PropertyCode = "PROP-2",
            PropertyName = "Hillcrest Home",
            PropertyType = "House & Lot",
            ListingStatus = PropertyListingStatuses.Published,
            AssignedAgentUserId = Agent1UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc),
        };
        var condoPropA2Draft = new Property
        {
            PropertyId = 3,
            PropertyCode = "PROP-3",
            PropertyName = "North Condo",
            PropertyType = "Condominium",
            ListingStatus = PropertyListingStatuses.PendingReview,
            AssignedAgentUserId = Agent2UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc),
        };
        var outOfDateCondo = new Property
        {
            PropertyId = 4,
            PropertyCode = "PROP-4",
            PropertyName = "Old Condo",
            PropertyType = "Condominium",
            ListingStatus = PropertyListingStatuses.Published,
            AssignedAgentUserId = Agent1UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
        };
        var lotProp = new Property
        {
            PropertyId = 5,
            PropertyCode = "PROP-5",
            PropertyName = "Corner Lot",
            PropertyType = "Lot Only",
            ListingStatus = PropertyListingStatuses.Published,
            AssignedAgentUserId = Agent1UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc),
        };

        var properties = new[] { condoPropA1, housePropA1, condoPropA2Draft, outOfDateCondo, lotProp }.AsQueryable();

        var leadA1 = new Lead
        {
            LeadId = 10,
            LeadCode = "LEAD-10",
            FirstName = "Ana",
            LastName = "Reyes",
            AssignedAgentUserId = Agent1UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 8, 9, 0, 0, DateTimeKind.Utc),
        };
        var leadA2 = new Lead
        {
            LeadId = 11,
            LeadCode = "LEAD-11",
            FirstName = "Ben",
            LastName = "Cruz",
            AssignedAgentUserId = Agent2UserId,
            IsActive = true,
            CreatedAt = new DateTime(2026, 11, 8, 9, 0, 0, DateTimeKind.Utc),
        };
        var leads = new[] { leadA1, leadA2 }.AsQueryable();

        var opportunities = new[]
        {
            new SalesOpportunity
            {
                SalesOpportunityId = 20,
                Lead = leadA1,
                Property = condoPropA1,
                AssignedAgentUserId = Agent1UserId,
                Stage = SalesOpportunityStages.Won,
                ClosedAmount = 5_000_000m,
                ClosedAt = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc),
                CreatedAt = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc),
                IsActive = true,
            },
            new SalesOpportunity
            {
                SalesOpportunityId = 21,
                Lead = leadA1,
                Property = housePropA1,
                AssignedAgentUserId = Agent1UserId,
                Stage = SalesOpportunityStages.Negotiation,
                CreatedAt = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc),
                IsActive = true,
            },
        }.AsQueryable();

        var appointments = new[]
        {
            new ViewingAppointment
            {
                ViewingAppointmentId = 30,
                Lead = leadA1,
                Property = condoPropA1,
                AssignedAgentUserId = Agent1UserId,
                Status = ViewingAppointmentStatuses.Confirmed,
                ScheduledStartAt = new DateTime(2026, 11, 18, 10, 0, 0, DateTimeKind.Utc),
            },
            new ViewingAppointment
            {
                ViewingAppointmentId = 31,
                Lead = leadA1,
                Property = housePropA1,
                AssignedAgentUserId = Agent1UserId,
                Status = ViewingAppointmentStatuses.Scheduled,
                ScheduledStartAt = new DateTime(2026, 11, 18, 14, 0, 0, DateTimeKind.Utc),
            },
        }.AsQueryable();

        var followUps = new[]
        {
            new FollowUpActivity
            {
                FollowUpActivityId = 40,
                Lead = leadA1,
                Status = FollowUpStatuses.Pending,
                DueDate = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc),
            },
            new FollowUpActivity
            {
                FollowUpActivityId = 41,
                Lead = leadA2,
                Status = FollowUpStatuses.Pending,
                DueDate = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc),
            },
        }.AsQueryable();

        var interactions = new[]
        {
            new CustomerInteraction
            {
                CustomerInteractionId = 50,
                Lead = leadA1,
                InteractionDate = new DateTime(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc),
            },
            new CustomerInteraction
            {
                CustomerInteractionId = 51,
                Lead = leadA2,
                InteractionDate = new DateTime(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc),
            },
        }.AsQueryable();

        // Admin filtering: Nov 1 - Nov 30, Agent 1, Condominium (case-insensitive)
        var adminRes = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(),
            CompanyId,
            CompanyDbId,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            Agent1UserId,
            "condominium");
        Assert.True(adminRes.IsValid);
        var adminCriteria = adminRes.Criteria!;

        var filteredProps = DashboardFilterRules.ApplyPropertyFilters(properties, isAgent: false, adminCriteria).ToList();
        var filteredLeads = DashboardFilterRules.ApplyLeadFilters(leads, adminCriteria).ToList();
        var filteredOpps = DashboardFilterRules.ApplyOpportunityFilters(opportunities, adminCriteria).ToList();
        var filteredAppts = DashboardFilterRules.ApplyUpcomingAppointmentFilters(appointments, adminCriteria, nowUtc).ToList();
        var filteredFollowUps = DashboardFilterRules.ApplyFollowUpFilters(followUps, adminCriteria).ToList();
        var filteredInteractions = DashboardFilterRules.ApplyInteractionFilters(interactions, adminCriteria).ToList();

        Assert.Single(filteredProps);
        Assert.Equal(1, filteredProps[0].PropertyId);

        Assert.Single(filteredLeads); // PropertyType NOT applied to leads, Agent 1 applied
        Assert.Equal(10, filteredLeads[0].LeadId);

        Assert.Single(filteredOpps); // Uses ClosedAt for Won (Nov 10) + Condominium
        Assert.Equal(20, filteredOpps[0].SalesOpportunityId);

        Assert.Single(filteredAppts);
        Assert.Equal(30, filteredAppts[0].ViewingAppointmentId);

        Assert.Single(filteredFollowUps); // PropertyType NOT applied, Agent 1 applied
        Assert.Equal(40, filteredFollowUps[0].FollowUpActivityId);

        Assert.Single(filteredInteractions);
        Assert.Equal(50, filteredInteractions[0].CustomerInteractionId);

        // Exact PropertyType check: "Lot" must NOT match "House & Lot" or "Lot Only"
        var exactTypeRes = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(), CompanyId, CompanyDbId, null, null, null, "Lot");
        Assert.Empty(DashboardFilterRules.ApplyPropertyFilters(properties, isAgent: false, exactTypeRes.Criteria!).ToList());

        // Agent visibility check: Agent sees company Approved/Published properties (excluding PendingReview), scoped Leads/Opps
        var agentRes = DashboardFilterRules.ValidateAndResolveFilters(
            AgentUser(Agent1UserId), CompanyId, CompanyDbId,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), null, "Condominium");
        var agentProps = DashboardFilterRules.ApplyPropertyFilters(properties, isAgent: true, agentRes.Criteria!).ToList();
        Assert.Single(agentProps);
        Assert.Equal(1, agentProps[0].PropertyId); // Excludes condoPropA2Draft (PendingReview) and outOfDateCondo
    }

    [Fact]
    public void DashboardDesktopHelpers_MergeTypesAndFormatSummaryAccurately()
    {
        var merged = DashboardFilterState.MergePropertyTypes(
            new[] { "Condominium", "House & Lot" },
            new[] { "condominium", "Warehouse", "  " });

        Assert.Equal(new[] { "Condominium", "House & Lot", "Warehouse" }, merged);

        string summary = DashboardFilterState.BuildActiveFilterSummary(
            DashboardDatePreset.ThisMonth,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            isAdmin: false,
            agentDisplayLabel: "Ignored Agent Label",
            propertyType: "Commercial");

        Assert.Contains("Date: This Month", summary);
        Assert.Contains("Scope: Assigned Records Only", summary);
        Assert.Contains("Property Type: Commercial", summary);
        Assert.DoesNotContain("Ignored Agent Label", summary);
    }

    [Fact]
    public async Task MapDashboardEndpoints_RegistersSummaryWithCompanyMemberAuthorization()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<IAuthenticatedUserAccessor>(AdminUser());
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        var app = builder.Build();
        try
        {
            app.MapDashboardEndpoints();

            var endpoint = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .FirstOrDefault(e => e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/dashboard/summary");

            Assert.NotNull(endpoint);
            var auth = endpoint!.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void UpcomingAppointmentsFilter_ExcludesInactivePropertiesAndNonScheduledStatuses()
    {
        var nowUtc = new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);
        var activeLead = new Lead { LeadId = 1, LeadCode = "L-1", IsActive = true, AssignedAgentUserId = Agent1UserId };
        var inactiveLead = new Lead { LeadId = 2, LeadCode = "L-2", IsActive = false, AssignedAgentUserId = Agent1UserId };
        var activeProp = new Property { PropertyId = 1, PropertyCode = "P-1", PropertyType = "Condominium", IsActive = true };
        var archivedProp = new Property { PropertyId = 2, PropertyCode = "P-2", PropertyType = "Condominium", IsActive = false };

        var appts = new[]
        {
            new ViewingAppointment { ViewingAppointmentId = 1, Lead = activeLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Scheduled, ScheduledStartAt = nowUtc.AddHours(2) },
            new ViewingAppointment { ViewingAppointmentId = 2, Lead = activeLead, Property = archivedProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Confirmed, ScheduledStartAt = nowUtc.AddHours(3) },
            new ViewingAppointment { ViewingAppointmentId = 3, Lead = inactiveLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Scheduled, ScheduledStartAt = nowUtc.AddHours(4) },
            new ViewingAppointment { ViewingAppointmentId = 4, Lead = activeLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Completed, ScheduledStartAt = nowUtc.AddHours(5) },
            new ViewingAppointment { ViewingAppointmentId = 5, Lead = activeLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Cancelled, ScheduledStartAt = nowUtc.AddHours(6) },
            new ViewingAppointment { ViewingAppointmentId = 6, Lead = activeLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.NoShow, ScheduledStartAt = nowUtc.AddHours(7) },
            new ViewingAppointment { ViewingAppointmentId = 7, Lead = activeLead, Property = activeProp, AssignedAgentUserId = Agent1UserId, Status = ViewingAppointmentStatuses.Scheduled, ScheduledStartAt = nowUtc.AddHours(-1) },
        }.AsQueryable();

        var criteria = DashboardFilterRules.ValidateAndResolveFilters(
            AdminUser(), CompanyId, CompanyDbId, null, null, null, null).Criteria!;

        var result = DashboardFilterRules.ApplyUpcomingAppointmentFilters(appts, criteria, nowUtc).ToList();
        Assert.Single(result);
        Assert.Equal(1, result[0].ViewingAppointmentId);
    }

    [Fact]
    public void ResolveWonOpportunityAmount_UsesClosedAmountOrAcceptedOffer_ExcludesLostAndOpen()
    {
        var wonWithClosed = new SalesOpportunity
        {
            SalesOpportunityId = 1,
            Stage = SalesOpportunityStages.Won,
            ClosedAmount = 4_250_000m,
            EstimatedValue = 4_000_000m,
            IsActive = true,
            Offers =
            [
                new Offer { OfferId = 10, Status = OfferStatuses.Accepted, OfferAmount = 4_250_000m, IsActive = true },
                new Offer { OfferId = 11, Status = OfferStatuses.Rejected, OfferAmount = 4_500_000m, IsActive = true },
            ]
        };

        var wonWithAcceptedOfferFallback = new SalesOpportunity
        {
            SalesOpportunityId = 2,
            Stage = SalesOpportunityStages.Won,
            ClosedAmount = null,
            EstimatedValue = 9_999_999m,
            IsActive = true,
            Offers =
            [
                new Offer { OfferId = 20, Status = OfferStatuses.Accepted, OfferAmount = 3_100_000m, IsActive = true },
                new Offer { OfferId = 21, Status = OfferStatuses.Draft, OfferAmount = 5_000_000m, IsActive = true },
            ]
        };

        var lostOpp = new SalesOpportunity
        {
            SalesOpportunityId = 3,
            Stage = SalesOpportunityStages.Lost,
            ClosedAmount = 2_000_000m,
            EstimatedValue = 2_000_000m,
            IsActive = true
        };

        var archivedWon = new SalesOpportunity
        {
            SalesOpportunityId = 4,
            Stage = SalesOpportunityStages.Won,
            ClosedAmount = 6_000_000m,
            IsActive = false
        };

        Assert.Equal(4_250_000m, DashboardFilterRules.ResolveWonOpportunityAmount(wonWithClosed));
        Assert.Equal(3_100_000m, DashboardFilterRules.ResolveWonOpportunityAmount(wonWithAcceptedOfferFallback));
        Assert.Equal(0m, DashboardFilterRules.ResolveWonOpportunityAmount(lostOpp));
        Assert.Equal(0m, DashboardFilterRules.ResolveWonOpportunityAmount(archivedWon));
    }

    [Fact]
    public void ComputeFollowUpCounts_CountsOnlyPendingForDueTodayAndOverdue()
    {
        var nowUtc = new DateTime(2026, 11, 15, 14, 0, 0, DateTimeKind.Utc);
        var items = new[]
        {
            new FollowUpActivity { FollowUpActivityId = 1, Status = FollowUpStatuses.Pending, DueDate = nowUtc.AddHours(-2) },   // pending + overdue + due today
            new FollowUpActivity { FollowUpActivityId = 2, Status = FollowUpStatuses.Pending, DueDate = nowUtc.AddHours(3) },    // pending + due today
            new FollowUpActivity { FollowUpActivityId = 3, Status = FollowUpStatuses.Pending, DueDate = nowUtc.AddDays(2) },     // pending future
            new FollowUpActivity { FollowUpActivityId = 4, Status = FollowUpStatuses.Completed, DueDate = nowUtc.AddHours(1) },  // completed today -> NOT pending/dueToday
            new FollowUpActivity { FollowUpActivityId = 5, Status = FollowUpStatuses.Cancelled, DueDate = nowUtc.AddHours(-1) }, // cancelled today -> NOT pending/dueToday/overdue
        };

        var (pending, overdue, dueToday) = DashboardFilterRules.ComputeFollowUpCounts(items, nowUtc);

        Assert.Equal(3, pending);
        Assert.Equal(1, overdue);
        Assert.Equal(2, dueToday);
    }

    [Fact]
    public void TenantDbModel_EnforcesCanonicalLeadTypeAndOutcomeCheckConstraints()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelInspectionOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var leadEntity = model.FindEntityType(typeof(Lead));
        Assert.NotNull(leadEntity);
        var leadTypeCheck = leadEntity!.GetCheckConstraints()
            .SingleOrDefault(c => c.Name == "CK_Leads_LeadType");
        Assert.NotNull(leadTypeCheck);
        foreach (var canonicalType in LeadTypes.All)
        {
            Assert.Contains($"N'{canonicalType}'", leadTypeCheck!.Sql, StringComparison.Ordinal);
        }

        var oppEntity = model.FindEntityType(typeof(SalesOpportunity));
        Assert.NotNull(oppEntity);
        var outcomeCheck = oppEntity!.GetCheckConstraints()
            .SingleOrDefault(c => c.Name == "CK_SalesOpportunities_ClosedOutcome");
        Assert.NotNull(outcomeCheck);
        Assert.Contains("[ClosedAmount] IS NOT NULL", outcomeCheck!.Sql, StringComparison.Ordinal);
        Assert.Contains("[LossReason] IS NOT NULL", outcomeCheck.Sql, StringComparison.Ordinal);

        var offerEntity = model.FindEntityType(typeof(Offer));
        Assert.NotNull(offerEntity);
        var decisionTsCheck = offerEntity!.GetCheckConstraints()
            .SingleOrDefault(c => c.Name == "CK_Offers_DecisionTimestamp");
        Assert.NotNull(decisionTsCheck);
        Assert.Contains("[RespondedAt] IS NOT NULL", decisionTsCheck!.Sql, StringComparison.Ordinal);
    }

    private static (DateOnly?, DateOnly?, bool) AsTuple(DashboardDateResolution r) =>
        (r.DateFrom, r.DateTo, r.IsValid);
}
