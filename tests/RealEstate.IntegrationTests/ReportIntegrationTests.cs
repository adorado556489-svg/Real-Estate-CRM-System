using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Endpoints;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end SQL Server and HTTP authorization integration tests for the Reports &amp; BI API.
/// Executes strictly against the isolated local dedicated named instance (localhost\CRMINTEGTEST)
/// when the four-variable integration DB gate is enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class ReportIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public ReportIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string ReportsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/reports";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    private async Task<SeededTestUser> CreateSecondAgentInCompanyAAsync(string tag)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"rpt.a2.{tag}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Report",
            LastName = "AgentTwo",
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, $"SynTest!9rP_{Guid.NewGuid():N}");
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
    public async Task ReportsEndpoints_EnforceAuthorizationCompanyIsolationAndAggregateRealData()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent1 = _fixture.SeededData.CompanyAAgent;
        var agent2 = await CreateSecondAgentInCompanyAAsync("bi");
        var companyBAdmin = _fixture.SeededData.CompanyBAdmin;

        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        await using (var db = CreateTenantADbContext())
        {
            var propPub = new Property
            {
                PropertyCode = $"RPT-PUB-{tag}",
                PropertyName = "Report Published Condo",
                PropertyType = "Condo",
                Address = "10 BI Blvd",
                Price = 2_000_000m,
                AssignedAgentUserId = agent1.UserId,
                ListingStatus = PropertyListingStatuses.Published,
                PublishedAt = now.AddDays(-5),
                IsActive = true,
                CreatedAt = now.AddDays(-10)
            };
            var propDraft = new Property
            {
                PropertyCode = $"RPT-DRF-{tag}",
                PropertyName = "Report Draft Villa",
                PropertyType = "House",
                Address = "20 BI Blvd",
                Price = 4_000_000m,
                AssignedAgentUserId = agent2.UserId,
                ListingStatus = PropertyListingStatuses.Draft,
                IsActive = true,
                CreatedAt = now.AddDays(-8)
            };
            var propPending = new Property
            {
                PropertyCode = $"RPT-PND-{tag}",
                PropertyName = "Report Pending Lot",
                PropertyType = "Lot",
                Address = "30 BI Blvd",
                Price = 1_500_000m,
                AssignedAgentUserId = agent2.UserId,
                ListingStatus = PropertyListingStatuses.PendingReview,
                SubmittedForReviewAt = now.AddDays(-2),
                IsActive = true,
                CreatedAt = now.AddDays(-6)
            };
            var propArchived = new Property
            {
                PropertyCode = $"RPT-ARC-{tag}",
                PropertyName = "Report Archived Loft",
                PropertyType = "Condo",
                Address = "40 BI Blvd",
                Price = 900_000m,
                AssignedAgentUserId = agent1.UserId,
                ListingStatus = PropertyListingStatuses.Unpublished,
                IsActive = false,
                CreatedAt = now.AddDays(-12)
            };

            db.Properties.AddRange(propPub, propDraft, propPending, propArchived);

            var lead1Won = new Lead
            {
                LeadCode = $"RPT-L1-{tag}",
                LeadType = LeadTypes.Buyer,
                FirstName = "Elena",
                LastName = "Gomez",
                Email = $"elena.{tag}@test.invalid",
                Status = LeadStatuses.Qualified,
                Source = "Website",
                AssignedAgentUserId = agent1.UserId,
                AssignedAt = now.AddDays(-15),
                IsActive = true,
                CreatedAt = now.AddDays(-15)
            };
            var lead1Open = new Lead
            {
                LeadCode = $"RPT-L2-{tag}",
                LeadType = LeadTypes.Buyer,
                FirstName = "Rafael",
                LastName = "Santos",
                Email = $"rafael.{tag}@test.invalid",
                Status = LeadStatuses.Contacted,
                Source = "Referral",
                AssignedAgentUserId = agent1.UserId,
                AssignedAt = now.AddDays(-4),
                IsActive = true,
                CreatedAt = now.AddDays(-4)
            };
            var lead2Lost = new Lead
            {
                LeadCode = $"RPT-L3-{tag}",
                LeadType = LeadTypes.Seller,
                FirstName = "Nadia",
                LastName = "Diaz",
                Email = $"nadia.{tag}@test.invalid",
                Status = LeadStatuses.Lost,
                Source = "Website",
                AssignedAgentUserId = agent2.UserId,
                AssignedAt = now.AddDays(-9),
                IsActive = true,
                CreatedAt = now.AddDays(-9)
            };

            db.Leads.AddRange(lead1Won, lead1Open, lead2Lost);
            await db.SaveChangesAsync();

            var customer1 = new Customer
            {
                CustomerCode = $"CUST-RPT-{lead1Won.LeadId:D5}",
                LeadId = lead1Won.LeadId,
                CustomerType = CustomerTypes.Buyer,
                FirstName = lead1Won.FirstName,
                LastName = lead1Won.LastName,
                Email = lead1Won.Email,
                AssignedAgentUserId = agent1.UserId,
                ConvertedByUserId = agent1.UserId,
                ConvertedAt = now.AddDays(-10),
                Status = CustomerStatuses.Active,
                CreatedAt = now.AddDays(-10)
            };
            db.Customers.Add(customer1);
            await db.SaveChangesAsync();

            var oppWon = new SalesOpportunity
            {
                OpportunityCode = $"OPP-R1-{tag}",
                Title = "Report Won Deal",
                LeadId = lead1Won.LeadId,
                PropertyId = propPub.PropertyId,
                AssignedAgentUserId = agent1.UserId,
                AssignedAt = now.AddDays(-14),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = now.AddDays(-5),
                EstimatedValue = 2_000_000m,
                ClosedAmount = 1_900_000m,
                ClosedAt = now.AddDays(-5),
                IsActive = true,
                CreatedAt = now.AddDays(-14)
            };
            var oppLost = new SalesOpportunity
            {
                OpportunityCode = $"OPP-R2-{tag}",
                Title = "Report Lost Deal",
                LeadId = lead2Lost.LeadId,
                PropertyId = propPub.PropertyId,
                AssignedAgentUserId = agent2.UserId,
                AssignedAt = now.AddDays(-8),
                Stage = SalesOpportunityStages.Lost,
                StageChangedAt = now.AddDays(-3),
                EstimatedValue = 1_500_000m,
                ClosedAmount = null,
                ClosedAt = now.AddDays(-3),
                LossReason = "Buyer withdrew after viewing",
                IsActive = true,
                CreatedAt = now.AddDays(-8)
            };
            db.SalesOpportunities.AddRange(oppWon, oppLost);
            await db.SaveChangesAsync();

            var offerAccepted = new Offer
            {
                OfferCode = $"OFR-RPT-{tag}",
                SalesOpportunityId = oppWon.SalesOpportunityId,
                OfferAmount = 1_900_000m,
                Status = OfferStatuses.Accepted,
                SubmittedAt = now.AddDays(-6),
                RespondedAt = now.AddDays(-5),
                IsActive = true,
                CreatedAt = now.AddDays(-6)
            };
            db.Offers.Add(offerAccepted);
            await db.SaveChangesAsync();

            db.CustomerPayments.AddRange(
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RPT1-{tag}",
                    CustomerId = customer1.CustomerId,
                    SalesOpportunityId = oppWon.SalesOpportunityId,
                    OfferId = offerAccepted.OfferId,
                    Amount = 500_000m,
                    PaymentDate = today.AddDays(-4),
                    PaymentType = CustomerPaymentTypes.DownPayment,
                    PaymentMethod = CustomerPaymentMethods.BankTransfer,
                    Status = CustomerPaymentStatuses.Completed,
                    AssignedAgentUserId = agent1.UserId,
                    RecordedByUserId = agent1.UserId,
                    CreatedAt = now.AddDays(-4)
                },
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RPT2-{tag}",
                    CustomerId = customer1.CustomerId,
                    SalesOpportunityId = oppWon.SalesOpportunityId,
                    OfferId = offerAccepted.OfferId,
                    Amount = 250_000m,
                    PaymentDate = today.AddDays(-3),
                    PaymentType = CustomerPaymentTypes.Installment,
                    PaymentMethod = CustomerPaymentMethods.Cash,
                    Status = CustomerPaymentStatuses.Voided,
                    StatusReason = "Test void excluded from revenue",
                    AssignedAgentUserId = agent1.UserId,
                    RecordedByUserId = agent1.UserId,
                    ReversedByUserId = adminA.UserId,
                    ReversedAt = now.AddDays(-2),
                    CreatedAt = now.AddDays(-3)
                });

            db.FollowUpActivities.AddRange(
                new FollowUpActivity
                {
                    LeadId = lead1Won.LeadId,
                    Title = "Completed check-in",
                    DueDate = now.AddDays(-4),
                    Status = FollowUpStatuses.Completed,
                    CompletedAt = now.AddDays(-4),
                    AssignedAgentUserId = agent1.UserId,
                    CreatedAt = now.AddDays(-6)
                },
                new FollowUpActivity
                {
                    LeadId = lead1Open.LeadId,
                    Title = "Overdue callback",
                    DueDate = now.AddDays(-2),
                    Status = FollowUpStatuses.Pending,
                    AssignedAgentUserId = agent1.UserId,
                    CreatedAt = now.AddDays(-3)
                });

            db.ViewingAppointments.AddRange(
                new ViewingAppointment
                {
                    AppointmentCode = $"VW-RPT1-{tag}",
                    PropertyId = propPub.PropertyId,
                    LeadId = lead1Won.LeadId,
                    AssignedAgentUserId = agent1.UserId,
                    ScheduledStartAt = now.AddDays(-6),
                    ScheduledEndAt = now.AddDays(-6).AddHours(1),
                    Status = ViewingAppointmentStatuses.Completed,
                    CompletedAt = now.AddDays(-6).AddHours(1),
                    CreatedAt = now.AddDays(-7)
                },
                new ViewingAppointment
                {
                    AppointmentCode = $"VW-RPT2-{tag}",
                    PropertyId = propPub.PropertyId,
                    LeadId = lead2Lost.LeadId,
                    AssignedAgentUserId = agent2.UserId,
                    ScheduledStartAt = now.AddDays(-5),
                    ScheduledEndAt = now.AddDays(-5).AddHours(1),
                    Status = ViewingAppointmentStatuses.NoShow,
                    CreatedAt = now.AddDays(-6)
                });

            db.CustomerInteractions.Add(new CustomerInteraction
            {
                LeadId = lead1Won.LeadId,
                InteractionType = InteractionTypes.Call,
                InteractionDate = now.AddDays(-5),
                Notes = "Initial qualification call",
                RecordedByUserId = agent1.UserId,
                CreatedAt = now.AddDays(-5)
            });

            await db.SaveChangesAsync();
        }

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);
        using var companyBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, companyBAdmin);

        // 1. Cross-company isolation and inverted date range validation
        var crossCompanyResp = await companyBClient.GetAsync($"{ReportsBasePath}/overview");
        Assert.Equal(HttpStatusCode.Forbidden, crossCompanyResp.StatusCode);

        var badDatesResp = await adminClient.GetAsync($"{ReportsBasePath}/overview?dateFrom=2026-11-27&dateTo=2026-11-01");
        Assert.Equal(HttpStatusCode.BadRequest, badDatesResp.StatusCode);

        // 2. Admin company-wide overview + detailed reports
        var overviewResp = await adminClient.GetAsync($"{ReportsBasePath}/overview");
        Assert.Equal(HttpStatusCode.OK, overviewResp.StatusCode);
        var overview = await overviewResp.Content.ReadFromJsonAsync<ReportEndpoints.ReportsOverviewResponse>(JsonOptions);
        Assert.NotNull(overview);
        Assert.Equal("Company", overview!.Scope);
        Assert.True(overview.PropertyInventory.TotalActiveProperties >= 3);
        Assert.NotNull(overview.PropertyInventory.PendingReviewCount);
        Assert.NotNull(overview.PropertyInventory.ArchivedPropertiesCount);
        Assert.True(overview.SalesPerformance.TotalCompletedPaymentsCollected >= 500_000m);
        Assert.True(overview.LeadsAndCustomers.ConvertedLeadsCount >= 1);
        Assert.True(overview.AgentPerformance.AgentCount >= 2);

        // Admin filtering by agent2 shows only agent2's leads/deals
        var adminFilteredSales = await adminClient.GetFromJsonAsync<ReportEndpoints.SalesPerformanceReportResponse>(
            $"{ReportsBasePath}/sales?assignedAgentUserId={agent2.UserId}", JsonOptions);
        Assert.NotNull(adminFilteredSales);
        Assert.Equal(0, adminFilteredSales!.WonOpportunitiesCount);
        Assert.True(adminFilteredSales.LostOpportunitiesCount >= 1);
        Assert.Equal(0m, adminFilteredSales.TotalCompletedPaymentsCollected);

        // 3. Agent security scoping
        var agentCrossFilterResp = await agent1Client.GetAsync($"{ReportsBasePath}/sales?assignedAgentUserId={agent2.UserId}");
        Assert.Equal(HttpStatusCode.Forbidden, agentCrossFilterResp.StatusCode);

        var agentDraftPropResp = await agent1Client.GetAsync($"{ReportsBasePath}/properties?listingStatus={PropertyListingStatuses.Draft}");
        Assert.Equal(HttpStatusCode.Forbidden, agentDraftPropResp.StatusCode);

        var agentProps = await agent1Client.GetFromJsonAsync<ReportEndpoints.PropertyInventoryReportResponse>(
            $"{ReportsBasePath}/properties", JsonOptions);
        Assert.NotNull(agentProps);
        Assert.Equal("Agent", agentProps!.Scope);
        Assert.Null(agentProps.PendingReviewCount);
        Assert.Null(agentProps.ArchivedPropertiesCount);
        Assert.All(agentProps.ByListingStatus, item =>
            Assert.True(item.Key is PropertyListingStatuses.Approved or PropertyListingStatuses.Published));

        var agentPerfResp = await agent1Client.GetFromJsonAsync<ReportEndpoints.AgentPerformanceReportResponse>(
            $"{ReportsBasePath}/agent-performance", JsonOptions);
        Assert.NotNull(agentPerfResp);
        Assert.Single(agentPerfResp!.Agents);
        Assert.Equal(agent1.UserId, agentPerfResp.Agents[0].AgentUserId);
        Assert.True(agentPerfResp.Agents[0].TotalWonValue >= 1_900_000m);
        Assert.True(agentPerfResp.Agents[0].TotalCompletedPaymentsCollected >= 500_000m);

        var agent2Activity = await agent2Client.GetFromJsonAsync<ReportEndpoints.ActivityReportResponse>(
            $"{ReportsBasePath}/activity", JsonOptions);
        Assert.NotNull(agent2Activity);
        Assert.Equal("Agent", agent2Activity!.Scope);
        Assert.True(agent2Activity.NoShowViewingsCount >= 1);
    }

    [Fact]
    public async Task CustomerRetention_ComputesCohortRetention_ExcludesNewAndUnsuccessful_AndEnforcesTenantIsolation()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var retentionAgent = await CreateSecondAgentInCompanyAAsync("ret");
        var companyBAdmin = _fixture.SeededData.CompanyBAdmin;
        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var periodStart = new DateOnly(2024, 4, 1);
        var periodEnd = new DateOnly(2024, 6, 30);

        await using (var db = CreateTenantADbContext())
        {
            Property MakeProperty(string codeSuffix) => new()
            {
                PropertyCode = $"RET-P-{codeSuffix}-{tag}",
                PropertyName = $"Retention Property {codeSuffix}",
                PropertyType = "Condo",
                Address = $"{codeSuffix} Retention Ave",
                Price = 2_000_000m,
                AssignedAgentUserId = retentionAgent.UserId,
                ListingStatus = PropertyListingStatuses.Published,
                PublishedAt = new DateTime(2024, 1, 5, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 1, 5, 0, 0, 0, DateTimeKind.Utc)
            };

            var propC1A = MakeProperty("1A");
            var propC1B = MakeProperty("1B");
            var propC2 = MakeProperty("2");
            var propC4Won = MakeProperty("4W");
            var propC4Open = MakeProperty("4O");
            var propC5 = MakeProperty("5");
            db.Properties.AddRange(propC1A, propC1B, propC2, propC4Won, propC4Open, propC5);

            Lead MakeLead(string codeSuffix, string leadType, string first, DateTime createdAtUtc) => new()
            {
                LeadCode = $"RET-L-{codeSuffix}-{tag}",
                LeadType = leadType,
                FirstName = first,
                LastName = "Retention",
                Email = $"ret.{codeSuffix}.{tag}@test.invalid",
                Status = LeadStatuses.Qualified,
                Source = "Referral",
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = createdAtUtc,
                IsActive = true,
                CreatedAt = createdAtUtc
            };

            var lead1 = MakeLead("1", LeadTypes.Buyer, "Clara", new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            var lead2 = MakeLead("2", LeadTypes.Buyer, "Marco", new DateTime(2024, 1, 20, 0, 0, 0, DateTimeKind.Utc));
            var lead3 = MakeLead("3", LeadTypes.Seller, "Sofia", new DateTime(2024, 3, 25, 0, 0, 0, DateTimeKind.Utc));
            var lead4 = MakeLead("4", LeadTypes.Buyer, "Victor", new DateTime(2024, 1, 10, 0, 0, 0, DateTimeKind.Utc));
            var lead5 = MakeLead("5", LeadTypes.Buyer, "Nora", new DateTime(2024, 3, 28, 0, 0, 0, DateTimeKind.Utc));
            db.Leads.AddRange(lead1, lead2, lead3, lead4, lead5);
            await db.SaveChangesAsync();

            Customer MakeCustomer(Lead lead, DateTime convertedAtUtc) => new()
            {
                CustomerCode = $"CUST-RET-{lead.LeadId:D5}",
                LeadId = lead.LeadId,
                CustomerType = lead.LeadType,
                FirstName = lead.FirstName,
                LastName = lead.LastName,
                Email = lead.Email,
                AssignedAgentUserId = retentionAgent.UserId,
                ConvertedByUserId = retentionAgent.UserId,
                ConvertedAt = convertedAtUtc,
                Status = CustomerStatuses.Active,
                CreatedAt = convertedAtUtc
            };

            // C1, C2, C3, C4 are pre-period cohort (< 2024-03-31T16:00:00Z / 2024-04-01 00:00 PHT); C5 is new (>= 2024-03-31T16:00:00Z)
            var cust1 = MakeCustomer(lead1, new DateTime(2024, 3, 10, 0, 0, 0, DateTimeKind.Utc));
            var cust2 = MakeCustomer(lead2, new DateTime(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            var cust3 = MakeCustomer(lead3, new DateTime(2024, 3, 31, 15, 59, 59, DateTimeKind.Utc));
            var cust4 = MakeCustomer(lead4, new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc));
            var cust5 = MakeCustomer(lead5, new DateTime(2024, 3, 31, 16, 0, 0, DateTimeKind.Utc));
            db.Customers.AddRange(cust1, cust2, cust3, cust4, cust5);
            await db.SaveChangesAsync();

            // C1: 2 Won deals in period -> counted ONCE in RetainedCustomersCount and ONCE in RepeatCustomersCount
            var oppC1A = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET1A-{tag}",
                Title = "C1 Q2 Deal 1",
                LeadId = lead1.LeadId,
                PropertyId = propC1A.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 4, 2, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = new DateTime(2024, 4, 15, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 2_000_000m,
                ClosedAmount = 1_950_000m,
                ClosedAt = new DateTime(2024, 4, 15, 10, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 4, 2, 0, 0, 0, DateTimeKind.Utc)
            };
            var oppC1B = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET1B-{tag}",
                Title = "C1 Q2 Deal 2",
                LeadId = lead1.LeadId,
                PropertyId = propC1B.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = new DateTime(2024, 5, 20, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 2_200_000m,
                ClosedAmount = 2_150_000m,
                ClosedAt = new DateTime(2024, 5, 20, 14, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc)
            };

            // C2: Pre-period Won deal (2024-03-15), retained via Completed payment on exact period end date (2024-06-30)
            var oppC2PreWon = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET2-{tag}",
                Title = "C2 Q1 Won Deal",
                LeadId = lead2.LeadId,
                PropertyId = propC2.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = new DateTime(2024, 3, 15, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 2_000_000m,
                ClosedAmount = 2_000_000m,
                ClosedAt = new DateTime(2024, 3, 15, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc)
            };

            // C4: Lost, Cancelled, Open Negotiation, and post-period Won (2024-06-30T16:00:00Z / 2024-07-01 00:00 PHT exclusive bound) -> NOT retained in Q2
            var oppC4Lost = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET4L-{tag}",
                Title = "C4 Lost Deal",
                LeadId = lead4.LeadId,
                PropertyId = propC4Open.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Lost,
                StageChangedAt = new DateTime(2024, 4, 20, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 1_500_000m,
                ClosedAt = new DateTime(2024, 4, 20, 0, 0, 0, DateTimeKind.Utc),
                LossReason = "Backed out",
                IsActive = true,
                CreatedAt = new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc)
            };
            var oppC4Cancelled = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET4C-{tag}",
                Title = "C4 Cancelled Deal",
                LeadId = lead4.LeadId,
                PropertyId = propC4Open.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Cancelled,
                StageChangedAt = new DateTime(2024, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 1_500_000m,
                CancelledAt = new DateTime(2024, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                CancellationReason = "Cancelled by prospect",
                IsActive = true,
                CreatedAt = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var oppC4Open = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET4O-{tag}",
                Title = "C4 Open Deal",
                LeadId = lead4.LeadId,
                PropertyId = propC4Open.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 5, 15, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Negotiation,
                StageChangedAt = new DateTime(2024, 5, 15, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 1_600_000m,
                IsActive = true,
                CreatedAt = new DateTime(2024, 5, 15, 0, 0, 0, DateTimeKind.Utc)
            };
            var oppC4PostPeriodWon = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET4PW-{tag}",
                Title = "C4 Post-Period Won Deal",
                LeadId = lead4.LeadId,
                PropertyId = propC4Won.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 6, 20, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = new DateTime(2024, 6, 30, 16, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 1_800_000m,
                ClosedAmount = 1_800_000m,
                ClosedAt = new DateTime(2024, 6, 30, 16, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 6, 20, 0, 0, 0, DateTimeKind.Utc)
            };

            // C5: New customer in period with Q2 Won deal -> excluded from retained numerator and starting cohort
            var oppC5NewWon = new SalesOpportunity
            {
                OpportunityCode = $"OPP-RET5-{tag}",
                Title = "C5 New Customer Won Deal",
                LeadId = lead5.LeadId,
                PropertyId = propC5.PropertyId,
                AssignedAgentUserId = retentionAgent.UserId,
                AssignedAt = new DateTime(2024, 4, 2, 0, 0, 0, DateTimeKind.Utc),
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                EstimatedValue = 2_100_000m,
                ClosedAmount = 2_100_000m,
                ClosedAt = new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 4, 2, 0, 0, 0, DateTimeKind.Utc)
            };

            db.SalesOpportunities.AddRange(
                oppC1A, oppC1B, oppC2PreWon, oppC4Lost, oppC4Cancelled, oppC4Open, oppC4PostPeriodWon, oppC5NewWon);
            await db.SaveChangesAsync();

            var offerC2 = new Offer
            {
                OfferCode = $"OFR-RET2-{tag}",
                SalesOpportunityId = oppC2PreWon.SalesOpportunityId,
                OfferAmount = 2_000_000m,
                Status = OfferStatuses.Accepted,
                SubmittedAt = new DateTime(2024, 3, 14, 0, 0, 0, DateTimeKind.Utc),
                RespondedAt = new DateTime(2024, 3, 15, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 3, 14, 0, 0, 0, DateTimeKind.Utc)
            };
            var offerC4Won = new Offer
            {
                OfferCode = $"OFR-RET4W-{tag}",
                SalesOpportunityId = oppC4PostPeriodWon.SalesOpportunityId,
                OfferAmount = 1_800_000m,
                Status = OfferStatuses.Accepted,
                SubmittedAt = new DateTime(2024, 6, 25, 0, 0, 0, DateTimeKind.Utc),
                RespondedAt = new DateTime(2024, 7, 1, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 6, 25, 0, 0, 0, DateTimeKind.Utc)
            };
            var offerC4Rejected = new Offer
            {
                OfferCode = $"OFR-RET4R-{tag}",
                SalesOpportunityId = oppC4Open.SalesOpportunityId,
                OfferAmount = 1_550_000m,
                Status = OfferStatuses.Rejected,
                SubmittedAt = new DateTime(2024, 5, 18, 0, 0, 0, DateTimeKind.Utc),
                RespondedAt = new DateTime(2024, 5, 20, 0, 0, 0, DateTimeKind.Utc),
                DecisionNotes = "Offer below seller floor",
                IsActive = true,
                CreatedAt = new DateTime(2024, 5, 18, 0, 0, 0, DateTimeKind.Utc)
            };
            var offerC5 = new Offer
            {
                OfferCode = $"OFR-RET5-{tag}",
                SalesOpportunityId = oppC5NewWon.SalesOpportunityId,
                OfferAmount = 2_100_000m,
                Status = OfferStatuses.Accepted,
                SubmittedAt = new DateTime(2024, 4, 8, 0, 0, 0, DateTimeKind.Utc),
                RespondedAt = new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                IsActive = true,
                CreatedAt = new DateTime(2024, 4, 8, 0, 0, 0, DateTimeKind.Utc)
            };
            db.Offers.AddRange(offerC2, offerC4Won, offerC4Rejected, offerC5);
            await db.SaveChangesAsync();

            db.CustomerPayments.AddRange(
                // C2 completed payment on exact period end date
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RET2-{tag}",
                    CustomerId = cust2.CustomerId,
                    SalesOpportunityId = oppC2PreWon.SalesOpportunityId,
                    OfferId = offerC2.OfferId,
                    Amount = 250_000m,
                    PaymentDate = periodEnd,
                    PaymentType = CustomerPaymentTypes.Installment,
                    PaymentMethod = CustomerPaymentMethods.BankTransfer,
                    Status = CustomerPaymentStatuses.Completed,
                    AssignedAgentUserId = retentionAgent.UserId,
                    RecordedByUserId = retentionAgent.UserId,
                    CreatedAt = new DateTime(2024, 6, 30, 12, 0, 0, DateTimeKind.Utc)
                },
                // C4 voided payment in Q2 + completed payment AFTER period end -> must NOT retain C4 in Q2
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RET4V-{tag}",
                    CustomerId = cust4.CustomerId,
                    SalesOpportunityId = oppC4PostPeriodWon.SalesOpportunityId,
                    OfferId = offerC4Won.OfferId,
                    Amount = 100_000m,
                    PaymentDate = new DateOnly(2024, 5, 25),
                    PaymentType = CustomerPaymentTypes.ReservationFee,
                    PaymentMethod = CustomerPaymentMethods.Cash,
                    Status = CustomerPaymentStatuses.Voided,
                    StatusReason = "Reversed entry",
                    AssignedAgentUserId = retentionAgent.UserId,
                    RecordedByUserId = retentionAgent.UserId,
                    ReversedByUserId = adminA.UserId,
                    ReversedAt = new DateTime(2024, 5, 26, 0, 0, 0, DateTimeKind.Utc),
                    CreatedAt = new DateTime(2024, 5, 25, 0, 0, 0, DateTimeKind.Utc)
                },
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RET4A-{tag}",
                    CustomerId = cust4.CustomerId,
                    SalesOpportunityId = oppC4PostPeriodWon.SalesOpportunityId,
                    OfferId = offerC4Won.OfferId,
                    Amount = 300_000m,
                    PaymentDate = new DateOnly(2024, 7, 2),
                    PaymentType = CustomerPaymentTypes.DownPayment,
                    PaymentMethod = CustomerPaymentMethods.BankTransfer,
                    Status = CustomerPaymentStatuses.Completed,
                    AssignedAgentUserId = retentionAgent.UserId,
                    RecordedByUserId = retentionAgent.UserId,
                    CreatedAt = new DateTime(2024, 7, 2, 0, 0, 0, DateTimeKind.Utc)
                },
                // C5 (new customer) completed payment -> excluded from retained numerator
                new CustomerPayment
                {
                    PaymentCode = $"PAY-RET5-{tag}",
                    CustomerId = cust5.CustomerId,
                    SalesOpportunityId = oppC5NewWon.SalesOpportunityId,
                    OfferId = offerC5.OfferId,
                    Amount = 400_000m,
                    PaymentDate = new DateOnly(2024, 4, 12),
                    PaymentType = CustomerPaymentTypes.DownPayment,
                    PaymentMethod = CustomerPaymentMethods.BankTransfer,
                    Status = CustomerPaymentStatuses.Completed,
                    AssignedAgentUserId = retentionAgent.UserId,
                    RecordedByUserId = retentionAgent.UserId,
                    CreatedAt = new DateTime(2024, 4, 12, 0, 0, 0, DateTimeKind.Utc)
                });

            // C3 (Seller): Accepted submission on exact period start boundary (2024-03-31T16:00:00Z / 2024-04-01 00:00 PHT)
            db.PropertySubmissions.AddRange(
                new PropertySubmission
                {
                    SubmissionCode = $"SUB-RET3-{tag}",
                    LeadId = lead3.LeadId,
                    PropertyName = "Sofia Townhouse",
                    PropertyType = "Townhouse",
                    Address = "3 Seller Row",
                    AskingPrice = 3_000_000m,
                    Status = PropertySubmissionStatuses.Accepted,
                    SubmittedAt = new DateTime(2024, 3, 31, 16, 0, 0, DateTimeKind.Utc),
                    CreatedAt = new DateTime(2024, 3, 31, 16, 0, 0, DateTimeKind.Utc)
                },
                // Buyer lead accepted/pending submissions & non-business noise for C4 must NOT count
                new PropertySubmission
                {
                    SubmissionCode = $"SUB-RET4P-{tag}",
                    LeadId = lead4.LeadId,
                    PropertyName = "Victor Pending Submission",
                    PropertyType = "Condo",
                    Address = "4 Buyer Row",
                    AskingPrice = 1_500_000m,
                    Status = PropertySubmissionStatuses.Pending,
                    SubmittedAt = new DateTime(2024, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    CreatedAt = new DateTime(2024, 5, 10, 0, 0, 0, DateTimeKind.Utc)
                });

            db.CustomerInteractions.Add(new CustomerInteraction
            {
                LeadId = lead4.LeadId,
                InteractionType = InteractionTypes.Call,
                InteractionDate = new DateTime(2024, 5, 12, 0, 0, 0, DateTimeKind.Utc),
                Notes = "Check-in call only - must not count as retention",
                RecordedByUserId = retentionAgent.UserId,
                CreatedAt = new DateTime(2024, 5, 12, 0, 0, 0, DateTimeKind.Utc)
            });

            db.FollowUpActivities.Add(new FollowUpActivity
            {
                LeadId = lead4.LeadId,
                Title = "Pending follow-up only - must not count as retention",
                DueDate = new DateTime(2024, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Status = FollowUpStatuses.Pending,
                AssignedAgentUserId = retentionAgent.UserId,
                CreatedAt = new DateTime(2024, 5, 12, 0, 0, 0, DateTimeKind.Utc)
            });

            await db.SaveChangesAsync();
        }

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var retentionAgentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, retentionAgent);
        using var companyBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, companyBAdmin);

        // 1. Q2 2024 Retention calculation via both /leads-customers and /overview
        var q2LeadsResp = await adminClient.GetFromJsonAsync<ReportEndpoints.LeadsCustomersReportResponse>(
            $"{ReportsBasePath}/leads-customers?dateFrom=2024-04-01&dateTo=2024-06-30&assignedAgentUserId={retentionAgent.UserId}",
            JsonOptions);
        Assert.NotNull(q2LeadsResp);
        var r = q2LeadsResp!.CustomerRetention;
        Assert.Equal(new DateOnly(2024, 4, 1), r.PeriodStart);
        Assert.Equal(new DateOnly(2024, 6, 30), r.PeriodEnd);
        Assert.False(r.IsDefaultPeriod);
        Assert.Equal(4, r.CustomersAtPeriodStart); // C1, C2, C3, C4
        Assert.Equal(1, r.NewCustomersInPeriod);   // C5 excluded from cohort & retained numerator
        Assert.Equal(3, r.RetainedCustomersCount); // C1 (counted once), C2, C3; C4 excluded
        Assert.Equal(75.00m, r.RetentionRatePercent);
        Assert.True(r.HasSufficientBaseline);
        Assert.Equal(4, r.CustomersWithCompletedBusinessCount); // C1 (2 deals), C2 (1 Q1 deal), C3 (1 submission), C5 (1 Q2 deal)
        Assert.Equal(1, r.RepeatCustomersCount);                // C1 only
        Assert.Equal(25.00m, r.RepeatCustomerRatePercent);

        // Agent self-scoped /overview returns the exact same retention result
        var agentOverview = await retentionAgentClient.GetFromJsonAsync<ReportEndpoints.ReportsOverviewResponse>(
            $"{ReportsBasePath}/overview?dateFrom=2024-04-01&dateTo=2024-06-30",
            JsonOptions);
        Assert.NotNull(agentOverview);
        Assert.Equal(4, agentOverview!.LeadsAndCustomers.CustomerRetention.CustomersAtPeriodStart);
        Assert.Equal(3, agentOverview.LeadsAndCustomers.CustomerRetention.RetainedCustomersCount);
        Assert.Equal(75.00m, agentOverview.LeadsAndCustomers.CustomerRetention.RetentionRatePercent);

        // 2. Zero customers at period start (period has 1 new customer C4, 0 pre-period customers)
        var zeroCohortResp = await retentionAgentClient.GetFromJsonAsync<ReportEndpoints.LeadsCustomersReportResponse>(
            $"{ReportsBasePath}/leads-customers?dateFrom=2024-01-01&dateTo=2024-01-31",
            JsonOptions);
        Assert.NotNull(zeroCohortResp);
        Assert.Equal(0, zeroCohortResp!.CustomerRetention.CustomersAtPeriodStart);
        Assert.Equal(1, zeroCohortResp.CustomerRetention.NewCustomersInPeriod);
        Assert.Equal(0, zeroCohortResp.CustomerRetention.RetainedCustomersCount);
        Assert.Equal(0m, zeroCohortResp.CustomerRetention.RetentionRatePercent);
        Assert.False(zeroCohortResp.CustomerRetention.HasSufficientBaseline);

        // 3. Empty data window
        var emptyWindowResp = await retentionAgentClient.GetFromJsonAsync<ReportEndpoints.LeadsCustomersReportResponse>(
            $"{ReportsBasePath}/leads-customers?dateFrom=2020-01-01&dateTo=2020-03-31",
            JsonOptions);
        Assert.NotNull(emptyWindowResp);
        Assert.Equal(0, emptyWindowResp!.CustomerRetention.CustomersAtPeriodStart);
        Assert.Equal(0, emptyWindowResp.CustomerRetention.NewCustomersInPeriod);
        Assert.Equal(0, emptyWindowResp.CustomerRetention.RetainedCustomersCount);
        Assert.Equal(0m, emptyWindowResp.CustomerRetention.RetentionRatePercent);
        Assert.False(emptyWindowResp.CustomerRetention.HasSufficientBaseline);

        // 4. Tenant isolation (Company B cannot see Company A cohort or query Company A endpoint)
        var companyBPath = $"/companies/{_fixture.SeededData.CompanyBId}/databases/{_fixture.SeededData.CompanyBDatabaseId}/reports";
        var companyBResp = await companyBClient.GetFromJsonAsync<ReportEndpoints.LeadsCustomersReportResponse>(
            $"{companyBPath}/leads-customers?dateFrom=2024-04-01&dateTo=2024-06-30",
            JsonOptions);
        Assert.NotNull(companyBResp);
        Assert.Equal(0, companyBResp!.CustomerRetention.CustomersAtPeriodStart);
        Assert.Equal(0, companyBResp.CustomerRetention.RetainedCustomersCount);
        Assert.Equal(0m, companyBResp.CustomerRetention.RetentionRatePercent);

        var forbiddenCrossTenant = await companyBClient.GetAsync(
            $"{ReportsBasePath}/leads-customers?dateFrom=2024-04-01&dateTo=2024-06-30");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCrossTenant.StatusCode);
    }
}
