using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Endpoints;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.IntegrationTests.Infrastructure;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end SQL Server and HTTP authorization integration tests for the Dashboard API &amp; filters.
/// Executes strictly against the isolated local dedicated named instance (localhost\CRMINTEGTEST)
/// when the four-variable integration DB gate is enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public DashboardIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string DashboardSummaryPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/dashboard/summary";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    private async Task<SeededTestUser> CreateIsolatedAgentInCompanyAAsync(string tag, string lastName)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"dsh.{tag}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Dashboard",
            LastName = lastName,
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, $"SynTest!9dB_{Guid.NewGuid():N}");
        Assert.True(createResult.Succeeded);

        var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Agent);
        Assert.True(roleResult.Succeeded);

        return new SeededTestUser(
            user.Id,
            email,
            _fixture.SeededData.CompanyAId,
            AppRoles.Agent,
            await userManager.GetSecurityStampAsync(user));
    }

    [Fact]
    public async Task DashboardSummary_EnforcesSecurityIsolationAccuracyAndFiltersAgainstRealSqlServer()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent1 = await CreateIsolatedAgentInCompanyAAsync("a1", "AgentOne");
        var agent2 = await CreateIsolatedAgentInCompanyAAsync("a2", "AgentTwo");
        var companyBAdmin = _fixture.SeededData.CompanyBAdmin;

        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        await using (var db = CreateTenantADbContext())
        {
            var propCondo = new Property
            {
                PropertyCode = $"DSH-CND-{tag}",
                PropertyName = "Dashboard Active Condo",
                PropertyType = "Condominium",
                Address = "100 Dashboard Ave",
                Price = 3_000_000m,
                AssignedAgentUserId = agent1.UserId,
                ListingStatus = PropertyListingStatuses.Published,
                PublishedAt = now.AddDays(-2),
                IsActive = true,
                CreatedAt = now.AddDays(-4)
            };
            var propArchived = new Property
            {
                PropertyCode = $"DSH-ARC-{tag}",
                PropertyName = "Dashboard Archived Condo",
                PropertyType = "Condominium",
                Address = "101 Dashboard Ave",
                Price = 2_500_000m,
                AssignedAgentUserId = agent1.UserId,
                ListingStatus = PropertyListingStatuses.Published,
                IsActive = false,
                CreatedAt = now.AddDays(-4)
            };
            var propHouse = new Property
            {
                PropertyCode = $"DSH-HSE-{tag}",
                PropertyName = "Dashboard House",
                PropertyType = "House & Lot",
                Address = "102 Dashboard Ave",
                Price = 5_000_000m,
                AssignedAgentUserId = agent2.UserId,
                ListingStatus = PropertyListingStatuses.PendingReview,
                IsActive = true,
                CreatedAt = now.AddDays(-4)
            };

            db.Properties.AddRange(propCondo, propArchived, propHouse);
            await db.SaveChangesAsync();

            var lead1 = new Lead
            {
                LeadCode = $"L-D1-{tag}",
                LeadType = LeadTypes.Buyer,
                FirstName = "Clara",
                LastName = "Vega",
                Email = $"clara.{tag}@test.invalid",
                Status = LeadStatuses.Qualified,
                Source = "Website",
                AssignedAgentUserId = agent1.UserId,
                AssignedAt = now.AddDays(-5),
                IsActive = true,
                CreatedAt = now.AddDays(-5)
            };
            var lead2 = new Lead
            {
                LeadCode = $"L-D2-{tag}",
                LeadType = LeadTypes.Buyer,
                FirstName = "Marco",
                LastName = "Silva",
                Email = $"marco.{tag}@test.invalid",
                Status = LeadStatuses.New,
                Source = "Referral",
                AssignedAgentUserId = agent2.UserId,
                AssignedAt = now.AddDays(-3),
                IsActive = true,
                CreatedAt = now.AddDays(-3)
            };
            var leadArchived = new Lead
            {
                LeadCode = $"L-DA-{tag}",
                LeadType = LeadTypes.Seller,
                FirstName = "Archived",
                LastName = "Lead",
                Email = $"arch.{tag}@test.invalid",
                Status = LeadStatuses.New,
                AssignedAgentUserId = agent2.UserId,
                IsActive = false,
                CreatedAt = now.AddDays(-3)
            };
            db.Leads.AddRange(lead1, lead2, leadArchived);
            await db.SaveChangesAsync();

            var wonOpp = new SalesOpportunity
            {
                OpportunityCode = $"OPP-D1-{tag}",
                Title = "Condo Won Deal",
                LeadId = lead1.LeadId,
                PropertyId = propCondo.PropertyId,
                AssignedAgentUserId = agent1.UserId,
                AssignedAt = now.AddDays(-4),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = now.AddDays(-1),
                EstimatedValue = 9_999_999m,
                ClosedAmount = 2_850_000m,
                ClosedAt = now.AddDays(-1),
                IsActive = true,
                CreatedAt = now.AddDays(-4)
            };
            var lostOpp = new SalesOpportunity
            {
                OpportunityCode = $"OPP-D2-{tag}",
                Title = "House Lost Deal",
                LeadId = lead2.LeadId,
                PropertyId = propHouse.PropertyId,
                AssignedAgentUserId = agent2.UserId,
                AssignedAt = now.AddDays(-3),
                Stage = SalesOpportunityStages.Lost,
                StageChangedAt = now.AddDays(-1),
                EstimatedValue = 4_500_000m,
                ClosedAmount = null,
                ClosedAt = now.AddDays(-1),
                LossReason = "Buyer selected another unit",
                IsActive = true,
                CreatedAt = now.AddDays(-3)
            };
            db.SalesOpportunities.AddRange(wonOpp, lostOpp);
            await db.SaveChangesAsync();

            db.Offers.AddRange(
                new Offer
                {
                    OfferCode = $"OFR-D1-{tag}",
                    SalesOpportunityId = wonOpp.SalesOpportunityId,
                    OfferAmount = 2_850_000m,
                    Status = OfferStatuses.Accepted,
                    SubmittedAt = now.AddDays(-2),
                    RespondedAt = now.AddDays(-1),
                    IsActive = true,
                    CreatedAt = now.AddDays(-2)
                },
                new Offer
                {
                    OfferCode = $"OFR-D2-{tag}",
                    SalesOpportunityId = wonOpp.SalesOpportunityId,
                    OfferAmount = 3_500_000m,
                    Status = OfferStatuses.Rejected,
                    SubmittedAt = now.AddDays(-3),
                    RespondedAt = now.AddDays(-2),
                    IsActive = true,
                    CreatedAt = now.AddDays(-3)
                });

            // Seed 6 upcoming viewings for agent2 on active house property (to test uncapped total > 5)
            // plus 1 viewing on the archived property (must be excluded).
            for (int i = 1; i <= 6; i++)
            {
                db.ViewingAppointments.Add(new ViewingAppointment
                {
                    AppointmentCode = $"VW-D{i}-{tag}",
                    PropertyId = propHouse.PropertyId,
                    LeadId = lead2.LeadId,
                    AssignedAgentUserId = agent2.UserId,
                    ScheduledStartAt = now.AddDays(i),
                    ScheduledEndAt = now.AddDays(i).AddHours(1),
                    Status = ViewingAppointmentStatuses.Confirmed,
                    CreatedAt = now
                });
            }

            db.ViewingAppointments.Add(new ViewingAppointment
            {
                AppointmentCode = $"VW-DA-{tag}",
                PropertyId = propArchived.PropertyId,
                LeadId = lead1.LeadId,
                AssignedAgentUserId = agent1.UserId,
                ScheduledStartAt = now.AddHours(4),
                ScheduledEndAt = now.AddHours(5),
                Status = ViewingAppointmentStatuses.Scheduled,
                CreatedAt = now
            });

            // Follow-ups due today: 1 Pending + 1 Completed + 1 Cancelled (DueTodayCount for agent2 must be 1, not 3)
            var dueToday = now.Date.AddHours(23);
            db.FollowUpActivities.AddRange(
                new FollowUpActivity
                {
                    LeadId = lead2.LeadId,
                    Title = "Pending today",
                    DueDate = dueToday,
                    Status = FollowUpStatuses.Pending,
                    AssignedAgentUserId = agent2.UserId,
                    CreatedAt = now
                },
                new FollowUpActivity
                {
                    LeadId = lead2.LeadId,
                    Title = "Completed today",
                    DueDate = dueToday,
                    Status = FollowUpStatuses.Completed,
                    CompletedAt = now,
                    AssignedAgentUserId = agent2.UserId,
                    CreatedAt = now
                },
                new FollowUpActivity
                {
                    LeadId = lead2.LeadId,
                    Title = "Cancelled today",
                    DueDate = dueToday,
                    Status = FollowUpStatuses.Cancelled,
                    AssignedAgentUserId = agent2.UserId,
                    CreatedAt = now
                });

            db.CustomerInteractions.Add(new CustomerInteraction
            {
                LeadId = lead1.LeadId,
                InteractionType = InteractionTypes.Call,
                InteractionDate = now.AddMinutes(-15),
                Subject = $"Call {tag}",
                Notes = "Dashboard qualification call",
                RecordedByUserId = agent1.UserId,
                CreatedAt = now.AddMinutes(-15)
            });

            await db.SaveChangesAsync();
        }

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);
        using var companyBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, companyBAdmin);

        // 1. Cross-company, bad date range, and agent parameter tampering security checks
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBClient.GetAsync(DashboardSummaryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.GetAsync($"{DashboardSummaryPath}?dateFrom=2026-11-20&dateTo=2026-11-01")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent1Client.GetAsync($"{DashboardSummaryPath}?assignedAgentUserId={agent2.UserId}")).StatusCode);

        // 2. Agent2 uncapped upcoming count (>5) + pending-only DueTodayCount
        var agent2Summary = await agent2Client.GetFromJsonAsync<DashboardEndpoints.DashboardSummaryResponse>(DashboardSummaryPath, JsonOptions);
        Assert.NotNull(agent2Summary);
        Assert.Equal(5, agent2Summary!.UpcomingAppointments.Count);
        Assert.Equal(6, agent2Summary.UpcomingAppointmentsTotalCount);
        Assert.Equal(1, agent2Summary.FollowUpSummary.PendingCount);
        Assert.Equal(1, agent2Summary.FollowUpSummary.DueTodayCount);
        Assert.Equal(0m, agent2Summary.SalesOpportunities.WonTotalValue); // Lost deal does NOT contribute to WonTotalValue

        // 3. Agent1: archived property viewing excluded, Won deal uses ClosedAmount/Accepted offer 2,850,000 (not EstimatedValue 9,999,999)
        var agent1Condo = await agent1Client.GetFromJsonAsync<DashboardEndpoints.DashboardSummaryResponse>(
            $"{DashboardSummaryPath}?propertyType=condominium&dateFrom={today.AddDays(-7):yyyy-MM-dd}&dateTo={today:yyyy-MM-dd}",
            JsonOptions);
        Assert.NotNull(agent1Condo);
        Assert.DoesNotContain(agent1Condo!.UpcomingAppointments, a => a.PropertyCode == $"DSH-ARC-{tag}");
        Assert.Equal(2_850_000m, agent1Condo.SalesOpportunities.WonTotalValue);

        // 4. Empty result filter returns zero cleanly without errors
        var emptyFiltered = await adminClient.GetFromJsonAsync<DashboardEndpoints.DashboardSummaryResponse>(
            $"{DashboardSummaryPath}?propertyType=NonExistentTypeXYZ&dateFrom=2020-01-01&dateTo=2020-01-02",
            JsonOptions);
        Assert.NotNull(emptyFiltered);
        Assert.Equal(0, emptyFiltered!.Properties.TotalActive);
        Assert.Equal(0, emptyFiltered.SalesOpportunities.TotalActive);
        Assert.Equal(0m, emptyFiltered.SalesOpportunities.WonTotalValue);
        Assert.Empty(emptyFiltered.UpcomingAppointments);
        Assert.Equal(0, emptyFiltered.UpcomingAppointmentsTotalCount);
    }
}
