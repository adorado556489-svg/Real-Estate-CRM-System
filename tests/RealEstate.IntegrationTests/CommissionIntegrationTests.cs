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
/// End-to-end SQL Server and HTTP authorization integration tests for Commission Management (v2).
/// Executes strictly against the isolated local dedicated named instance (localhost\CRMINTEGTEST)
/// only when the four-variable integration DB gate is explicitly enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class CommissionIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly DateOnly TodayUtc = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IntegrationTestFixture _fixture;

    public CommissionIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string CommissionRulesBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/commission-rules";

    private string CommissionsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/commissions";

    private string LeadsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/leads";

    private string PaymentsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/payments";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    private async Task<SeededTestUser> CreateAgentInCompanyAAsync(
        string tag,
        bool isActive = true,
        DateTimeOffset? lockoutEnd = null)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"com.{tag.ToLowerInvariant()}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Commission",
            LastName = $"Agent{tag}",
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = isActive,
            LockoutEnabled = true,
            LockoutEnd = lockoutEnd,
            CreatedAt = DateTime.UtcNow
        };

        var created = await userManager.CreateAsync(user, $"SynTest!9aB_{Guid.NewGuid():N}");
        Assert.True(created.Succeeded);

        var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Agent);
        Assert.True(roleResult.Succeeded);

        return new SeededTestUser(
            user.Id,
            email,
            _fixture.SeededData.CompanyAId,
            AppRoles.Agent,
            await userManager.GetSecurityStampAsync(user));
    }

    private async Task<(Lead Lead, Customer? Customer, Property Property, SalesOpportunity Opportunity, Offer Offer)>
        SeedWonDealAsync(
            string tag,
            string agentUserId,
            string leadType = LeadTypes.Buyer,
            bool convertLead = false,
            decimal offerAmount = 1_500_000m,
            DateTime? closedAtUtc = null)
    {
        await using var tenantDb = CreateTenantADbContext();
        var now = closedAtUtc ?? DateTime.UtcNow;
        var uniq = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var property = new Property
        {
            PropertyCode = $"PRP-COM-{tag}-{uniq}",
            PropertyName = $"Commission Property {tag}",
            PropertyType = "Condominium",
            Address = "200 Integration Blvd",
            Price = offerAmount,
            AssignedAgentUserId = agentUserId,
            ListingStatus = PropertyListingStatuses.Published,
            PublishedAt = now,
            IsActive = true,
            CreatedAt = now
        };

        var lead = new Lead
        {
            LeadCode = $"LD-COM-{tag}-{uniq}",
            LeadType = leadType,
            FirstName = leadType,
            LastName = $"Client{uniq}",
            Email = $"com.{tag.ToLowerInvariant()}.{uniq.ToLowerInvariant()}@test.invalid",
            Status = LeadStatuses.Qualified,
            Source = "IntegrationTest",
            AssignedAgentUserId = agentUserId,
            AssignedAt = now,
            IsActive = true,
            CreatedAt = now
        };

        tenantDb.Properties.Add(property);
        tenantDb.Leads.Add(lead);
        await tenantDb.SaveChangesAsync();

        Customer? customer = null;
        if (convertLead)
        {
            customer = new Customer
            {
                CustomerCode = $"CUST-COM-{lead.LeadId}",
                LeadId = lead.LeadId,
                CustomerType = leadType,
                FirstName = lead.FirstName,
                LastName = lead.LastName,
                Email = lead.Email,
                AssignedAgentUserId = agentUserId,
                ConvertedByUserId = agentUserId,
                ConvertedAt = now,
                Status = CustomerStatuses.Active,
                CreatedAt = now
            };
            tenantDb.Customers.Add(customer);
            await tenantDb.SaveChangesAsync();
        }

        var opportunity = new SalesOpportunity
        {
            OpportunityCode = $"OPP-COM-{tag}-{uniq}",
            Title = $"Commission Deal {tag}",
            LeadId = lead.LeadId,
            PropertyId = property.PropertyId,
            AssignedAgentUserId = agentUserId,
            AssignedAt = now,
            Stage = SalesOpportunityStages.Won,
            StageChangedAt = now,
            EstimatedValue = offerAmount,
            ClosedAt = now,
            ClosedAmount = offerAmount,
            IsActive = true,
            CreatedAt = now
        };
        tenantDb.SalesOpportunities.Add(opportunity);
        await tenantDb.SaveChangesAsync();

        var offer = new Offer
        {
            OfferCode = $"OFR-COM-{tag}-{uniq}",
            SalesOpportunityId = opportunity.SalesOpportunityId,
            OfferAmount = offerAmount,
            Status = OfferStatuses.Accepted,
            SubmittedAt = now,
            RespondedAt = now,
            IsActive = true,
            CreatedAt = now
        };
        tenantDb.Offers.Add(offer);
        await tenantDb.SaveChangesAsync();

        return (lead, customer, property, opportunity, offer);
    }

    [Fact]
    public async Task CrossCompanyIsolation_AndAgentRuleVisibility_AreStrictlyEnforced()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var adminB = _fixture.SeededData.CompanyBAdmin;

        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var adminBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminB);

        var r1 = await adminAClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Rule Hist Inactive",
            ratePercent = 2.0m,
            activateImmediately = false
        });
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);

        var r2 = await adminAClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Rule Active Current",
            ratePercent = 3.25m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, r2.StatusCode);
        var activeRuleDto = await r2.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.NotNull(activeRuleDto);

        // Agent sees ONLY active rule on GET /commission-rules and gets 403 on isActive=false or mutations
        var agentRulesResp = await agentAClient.GetFromJsonAsync<List<CommissionEndpoints.CommissionRuleResponse>>(
            CommissionRulesBasePath, JsonOptions);
        Assert.NotNull(agentRulesResp);
        var singleRule = Assert.Single(agentRulesResp!);
        Assert.True(singleRule.IsActive);
        Assert.Equal(activeRuleDto!.CommissionRuleId, singleRule.CommissionRuleId);

        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.GetAsync($"{CommissionRulesBasePath}?isActive=false")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.GetAsync($"{CommissionRulesBasePath}/{activeRuleDto.CommissionRuleId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PostAsJsonAsync(CommissionRulesBasePath, new { name = "Blocked", ratePercent = 1m })).StatusCode);

        // Cross-company access is blocked with 403
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync(CommissionRulesBasePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync(CommissionsBasePath)).StatusCode);
    }

    [Fact]
    public async Task HybridCalculation_SnapshotImmutability_DuplicatePrevention_AndLifecycle_WorkEndToEnd()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent1 = _fixture.SeededData.CompanyAAgent;
        var agent2 = await CreateAgentInCompanyAAsync("TWO");
        var lockedActiveAgent = await CreateAgentInCompanyAAsync(
            "LOCK", isActive: true, lockoutEnd: DateTimeOffset.UtcNow.AddHours(2));
        var inactiveAgent = await CreateAgentInCompanyAAsync("INACT", isActive: false);

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);

        // Create Rule A (3.125%)
        var ruleAResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Initial Default Rate",
            ratePercent = 3.125m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleAResp.StatusCode);
        var ruleA = await ruleAResp.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.NotNull(ruleA);

        // Seed Unconverted Buyer, Seller, Locked-Out Active Agent, and Inactive Agent deals
        var buyerDeal = await SeedWonDealAsync("BUY", agent1.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 1_000_005m);
        var sellerDeal = await SeedWonDealAsync("SELL", agent2.UserId, LeadTypes.Seller, convertLead: false, offerAmount: 2_000_000m);
        var lockedDeal = await SeedWonDealAsync("LCK", lockedActiveAgent.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 500_000m);
        var inactiveDeal = await SeedWonDealAsync("INA", inactiveAgent.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 500_000m);

        // Temporarily locked-out active agent succeeds; inactive agent fails 409
        var lockedPreview = await adminClient.PostAsJsonAsync($"{CommissionsBasePath}/preview", new
        {
            salesOpportunityId = lockedDeal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.OK, lockedPreview.StatusCode);

        var inactivePreview = await adminClient.PostAsJsonAsync($"{CommissionsBasePath}/preview", new
        {
            salesOpportunityId = inactiveDeal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Conflict, inactivePreview.StatusCode);

        // Preview and create Buyer Won commission with zero payments (1,000,005 * 3.125% = 31,250.15625 -> 31,250.16)
        var createBuyerResp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = buyerDeal.Opportunity.SalesOpportunityId,
            expectedCommissionRuleId = ruleA!.CommissionRuleId,
            expectedRatePercent = 3.125m
        });
        Assert.Equal(HttpStatusCode.Created, createBuyerResp.StatusCode);
        var buyerComm = await createBuyerResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.NotNull(buyerComm);
        Assert.Equal(31_250.16m, buyerComm!.CommissionAmount);
        Assert.Equal("N/A (Unconverted)", buyerComm.DealPaymentProgressDisplay);
        Assert.Equal(AgentCommissionStatuses.Pending, buyerComm.Status);

        // Duplicate creation for same Won opportunity returns 409 Conflict
        var dupResp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = buyerDeal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

        // Referenced rule rate is now immutable (PUT changing rate returns 409; name-only edit returns 200)
        var editRateResp = await adminClient.PutAsJsonAsync($"{CommissionRulesBasePath}/{ruleA.CommissionRuleId}", new
        {
            name = "Updated Name",
            ratePercent = 5.0m
        });
        Assert.Equal(HttpStatusCode.Conflict, editRateResp.StatusCode);

        // Activate new Rule B (4.5%) and confirm existing buyerComm keeps Rule A snapshot (3.125%, 31,250.16)
        var ruleBResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Updated Rate Rule B",
            ratePercent = 4.5m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleBResp.StatusCode);

        var createSellerResp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = sellerDeal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, createSellerResp.StatusCode);
        var sellerComm = await createSellerResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(4.5m, sellerComm!.AppliedRatePercent);
        Assert.Equal(90_000.00m, sellerComm.CommissionAmount);
        Assert.Equal("N/A (Seller)", sellerComm.DealPaymentProgressDisplay);

        // Agent ownership isolation & permanence after lead reassignment
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await agent2Client.GetAsync($"{CommissionsBasePath}/{buyerComm.AgentCommissionId}")).StatusCode);

        var reassignResp = await adminClient.PatchAsJsonAsync(
            $"{LeadsBasePath}/{buyerDeal.Lead.LeadId}/assign",
            new { assignedAgentUserId = agent2.UserId });
        Assert.Equal(HttpStatusCode.OK, reassignResp.StatusCode);

        var refreshedBuyerComm = await agent1Client.GetFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(
            $"{CommissionsBasePath}/{buyerComm.AgentCommissionId}", JsonOptions);
        Assert.Equal(agent1.UserId, refreshedBuyerComm!.CreditedAgentUserId);
        Assert.Equal(3.125m, refreshedBuyerComm.AppliedRatePercent);
        Assert.Equal(31_250.16m, refreshedBuyerComm.CommissionAmount);

        // Lifecycle: Pending -> Paid directly is blocked (409); Pending -> Approved -> Paid succeeds; Paid is immutable
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{buyerComm.AgentCommissionId}/mark-paid", new
            {
                payoutMethod = CommissionPayoutMethods.BankTransfer
            })).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await adminClient.PatchAsync($"{CommissionsBasePath}/{buyerComm.AgentCommissionId}/approve", null)).StatusCode);

        var paidResp = await adminClient.PatchAsJsonAsync(
            $"{CommissionsBasePath}/{buyerComm.AgentCommissionId}/mark-paid",
            new
            {
                payoutDate = TodayUtc.ToString("yyyy-MM-dd"),
                payoutMethod = CommissionPayoutMethods.BankTransfer,
                payoutReference = "TRF-2026-001"
            });
        Assert.Equal(HttpStatusCode.OK, paidResp.StatusCode);
        var paidDto = await paidResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(AgentCommissionStatuses.Paid, paidDto!.Status);

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{buyerComm.AgentCommissionId}/cancel", new
            {
                reason = "Attempt cancel Paid"
            })).StatusCode);
    }

    [Fact]
    public async Task ConcurrentCommissionCreation_AllowsOnlyOneActiveRecord_AndPreservesDbUniqueness()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;

        using var c1 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var c2 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);

        var ruleResp = await c1.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Concurrency Test Rate",
            ratePercent = 2.50m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        var deal = await SeedWonDealAsync("CONC", agentA.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 1_200_000m);

        var task1 = c1.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            idempotencyKey = $"conc-1-{Guid.NewGuid():N}"
        });
        var task2 = c2.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            idempotencyKey = $"conc-2-{Guid.NewGuid():N}"
        });

        var responses = await Task.WhenAll(task1, task2);
        var statusCodes = responses.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray();

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], statusCodes);

        await using var tenantDb = CreateTenantADbContext();
        var activeCount = await tenantDb.AgentCommissions
            .AsNoTracking()
            .CountAsync(c => c.SalesOpportunityId == deal.Opportunity.SalesOpportunityId &&
                             c.Status != AgentCommissionStatuses.Cancelled);
        Assert.Equal(1, activeCount);
    }

    [Fact]
    public async Task CommissionRuleEditing_AllowsUnreferencedRateChange_LocksReferencedRate_AndExposesActiveRule()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var createResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Editable Rule V1",
            description = "Initial rule",
            ratePercent = 2.75m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var rule = await createResp.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.NotNull(rule);

        // GET /commission-rules/active returns correct rule for both Admin and Agent
        var adminActive = await adminClient.GetFromJsonAsync<CommissionEndpoints.ActiveCommissionRuleResponse>(
            $"{CommissionRulesBasePath}/active", JsonOptions);
        Assert.True(adminActive!.HasActiveRule);
        Assert.Equal(rule!.CommissionRuleId, adminActive.ActiveRule!.CommissionRuleId);
        Assert.Equal(2.75m, adminActive.ActiveRule.RatePercent);

        var agentActive = await agentClient.GetFromJsonAsync<CommissionEndpoints.ActiveCommissionRuleResponse>(
            $"{CommissionRulesBasePath}/active", JsonOptions);
        Assert.True(agentActive!.HasActiveRule);
        Assert.Equal(rule.CommissionRuleId, agentActive.ActiveRule!.CommissionRuleId);
        Assert.Equal(2.75m, agentActive.ActiveRule.RatePercent);
        Assert.Null(agentActive.ActiveRule.ReferencedCommissionCount);

        // Unreferenced rule allows RatePercent edit
        var unrefEditResp = await adminClient.PutAsJsonAsync($"{CommissionRulesBasePath}/{rule.CommissionRuleId}", new
        {
            name = "Editable Rule Unref Updated",
            description = "Adjusted while unreferenced",
            ratePercent = 3.00m
        });
        Assert.Equal(HttpStatusCode.OK, unrefEditResp.StatusCode);
        var unrefUpdated = await unrefEditResp.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.Equal(3.00m, unrefUpdated!.RatePercent);
        Assert.False(unrefUpdated.IsReferencedByCommissions);

        // Reference the rule with a new commission
        var deal = await SeedWonDealAsync("REDIT", agentA.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 1_000_000m);
        var createCommResp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            expectedCommissionRuleId = rule.CommissionRuleId,
            expectedRatePercent = 3.00m
        });
        Assert.Equal(HttpStatusCode.Created, createCommResp.StatusCode);
        var createdComm = await createCommResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(3.00m, createdComm!.AppliedRatePercent);

        // Once referenced, RatePercent change is rejected (409)
        var lockedRateResp = await adminClient.PutAsJsonAsync($"{CommissionRulesBasePath}/{rule.CommissionRuleId}", new
        {
            name = "Attempt Rate Change",
            description = "Should fail",
            ratePercent = 4.25m
        });
        Assert.Equal(HttpStatusCode.Conflict, lockedRateResp.StatusCode);

        // Name and Description remain editable (with omitted RatePercent)
        var metadataOnlyResp = await adminClient.PutAsJsonAsync($"{CommissionRulesBasePath}/{rule.CommissionRuleId}", new
        {
            name = "Referenced Rule Renamed",
            description = "Updated description only"
        });
        Assert.Equal(HttpStatusCode.OK, metadataOnlyResp.StatusCode);
        var metadataUpdated = await metadataOnlyResp.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.Equal("Referenced Rule Renamed", metadataUpdated!.Name);
        Assert.Equal("Updated description only", metadataUpdated.Description);
        Assert.Equal(3.00m, metadataUpdated.RatePercent);
        Assert.True(metadataUpdated.IsReferencedByCommissions);
        Assert.Equal(1, metadataUpdated.ReferencedCommissionCount);

        // GET /commission-rules/active reflects updated Name and preserved 3.00%
        var activeAfter = await adminClient.GetFromJsonAsync<CommissionEndpoints.ActiveCommissionRuleResponse>(
            $"{CommissionRulesBasePath}/active", JsonOptions);
        Assert.True(activeAfter!.HasActiveRule);
        Assert.Equal("Referenced Rule Renamed", activeAfter.ActiveRule!.Name);
        Assert.Equal(3.00m, activeAfter.ActiveRule.RatePercent);
    }

    [Fact]
    public async Task CancellationLifecycle_ValidatesReason_AllowsPendingAndApprovedCancel_AllowsRecreation_AndLocksCancelled()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);

        var ruleResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Cancel Lifecycle Rate",
            ratePercent = 3.00m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        var deal = await SeedWonDealAsync("CANC", agentA.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 900_000m);

        // Commission #1 (Pending)
        var c1Resp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, c1Resp.StatusCode);
        var c1 = await c1Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);

        // Blank / empty cancellation reason returns 400
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1!.AgentCommissionId}/cancel", new { reason = "   " })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await adminClient.PatchAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/cancel", null)).StatusCode);

        // Valid cancellation from Pending succeeds and locks record
        var cancel1Resp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/cancel", new
        {
            reason = "Cancelled during Pending review"
        });
        Assert.Equal(HttpStatusCode.OK, cancel1Resp.StatusCode);
        var cancel1 = await cancel1Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(AgentCommissionStatuses.Cancelled, cancel1!.Status);
        Assert.Null(cancel1.ApprovedAt);
        Assert.NotNull(cancel1.CancelledAt);

        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/mark-paid", new
        {
            payoutMethod = CommissionPayoutMethods.BankTransfer
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/cancel", new
        {
            reason = "Duplicate cancel"
        })).StatusCode);

        // Recreate commission #2 on previously Cancelled deal, approve it, then cancel from Approved
        var c2Resp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, c2Resp.StatusCode);
        var c2 = await c2Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsync($"{CommissionsBasePath}/{c2!.AgentCommissionId}/approve", null)).StatusCode);

        var cancel2Resp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c2.AgentCommissionId}/cancel", new
        {
            reason = "Deal rescinded after approval"
        });
        Assert.Equal(HttpStatusCode.OK, cancel2Resp.StatusCode);
        var cancel2 = await cancel2Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(AgentCommissionStatuses.Cancelled, cancel2!.Status);
        Assert.NotNull(cancel2.ApprovedAt);
        Assert.NotNull(cancel2.CancelledAt);

        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsync($"{CommissionsBasePath}/{c2.AgentCommissionId}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c2.AgentCommissionId}/mark-paid", new
        {
            payoutMethod = CommissionPayoutMethods.BankTransfer
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c2.AgentCommissionId}/cancel", new
        {
            reason = "Second cancel"
        })).StatusCode);

        // Commission #3 can still be created after #2 was Cancelled
        var c3Resp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, c3Resp.StatusCode);
    }

    [Fact]
    public async Task ConvertedBuyerPaymentProgress_ReflectsPaymentsInformationally_WithoutAlteringCommission()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);

        var ruleResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Payment Progress Info Rate",
            ratePercent = 3.00m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        var deal = await SeedWonDealAsync("PAYPROG", agentA.UserId, LeadTypes.Buyer, convertLead: true, offerAmount: 1_000_000m);

        var createResp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new
        {
            salesOpportunityId = deal.Opportunity.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(DealPaymentProgressStatuses.Unpaid, created!.DealPaymentProgressStatus);
        Assert.Equal("Unpaid", created.DealPaymentProgressDisplay);
        Assert.Equal(0m, created.DealTotalCompletedAmount);
        Assert.Equal(1_000_000m, created.DealRemainingBalance);
        Assert.Equal(30_000.00m, created.CommissionAmount);

        // Partial payment -> PartiallyPaid, commission unchanged
        var pay1Resp = await adminClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer!.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 400_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.BankTransfer,
            referenceNumber = $"OR-COM-P1-{deal.Offer.OfferId}"
        });
        Assert.Equal(HttpStatusCode.Created, pay1Resp.StatusCode);

        var afterPartial = await adminClient.GetFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(
            $"{CommissionsBasePath}/{created.AgentCommissionId}", JsonOptions);
        Assert.Equal(DealPaymentProgressStatuses.PartiallyPaid, afterPartial!.DealPaymentProgressStatus);
        Assert.Equal("Partially Paid", afterPartial.DealPaymentProgressDisplay);
        Assert.Equal(400_000m, afterPartial.DealTotalCompletedAmount);
        Assert.Equal(600_000m, afterPartial.DealRemainingBalance);
        Assert.Equal(30_000.00m, afterPartial.CommissionAmount);

        // Final payment -> PaidInFull, commission unchanged
        var pay2Resp = await adminClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 600_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.ClosingBalance,
            paymentMethod = CustomerPaymentMethods.BankTransfer,
            referenceNumber = $"OR-COM-P2-{deal.Offer.OfferId}"
        });
        Assert.Equal(HttpStatusCode.Created, pay2Resp.StatusCode);

        var afterFull = await adminClient.GetFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(
            $"{CommissionsBasePath}/{created.AgentCommissionId}", JsonOptions);
        Assert.Equal(DealPaymentProgressStatuses.PaidInFull, afterFull!.DealPaymentProgressStatus);
        Assert.Equal("Paid in Full", afterFull.DealPaymentProgressDisplay);
        Assert.Equal(1_000_000m, afterFull.DealTotalCompletedAmount);
        Assert.Equal(0m, afterFull.DealRemainingBalance);
        Assert.Equal(30_000.00m, afterFull.CommissionAmount);
    }

    [Fact]
    public async Task PayoutDateValidation_DefaultsToTodayUtc_AndRejectsBeforeEarnedOrFutureDates()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);

        var ruleResp = await adminClient.PostAsJsonAsync(CommissionRulesBasePath, new
        {
            name = "Payout Date Validation Rate",
            ratePercent = 2.00m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        var closedTwoDaysAgoUtc = DateTime.UtcNow.AddDays(-2);
        var expectedEarnedDate = DateOnly.FromDateTime(closedTwoDaysAgoUtc);

        var deal1 = await SeedWonDealAsync("PAYDT1", agentA.UserId, LeadTypes.Buyer, convertLead: false, offerAmount: 1_000_000m, closedAtUtc: closedTwoDaysAgoUtc);
        var c1Resp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new { salesOpportunityId = deal1.Opportunity.SalesOpportunityId });
        Assert.Equal(HttpStatusCode.Created, c1Resp.StatusCode);
        var c1 = await c1Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(expectedEarnedDate, c1!.EarnedDate);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/approve", null)).StatusCode);

        // PayoutDate earlier than EarnedDate -> 400 BadRequest
        var beforeEarnedResp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/mark-paid", new
        {
            payoutDate = expectedEarnedDate.AddDays(-1).ToString("yyyy-MM-dd"),
            payoutMethod = CommissionPayoutMethods.Check
        });
        Assert.Equal(HttpStatusCode.BadRequest, beforeEarnedResp.StatusCode);

        // Future PayoutDate -> 400 BadRequest
        var futureDateResp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/mark-paid", new
        {
            payoutDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2).ToString("yyyy-MM-dd"),
            payoutMethod = CommissionPayoutMethods.Check
        });
        Assert.Equal(HttpStatusCode.BadRequest, futureDateResp.StatusCode);

        // Omitted PayoutDate defaults to current UTC calendar date
        var utcBefore = DateOnly.FromDateTime(DateTime.UtcNow);
        var defaultDateResp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c1.AgentCommissionId}/mark-paid", new
        {
            payoutMethod = CommissionPayoutMethods.Check,
            payoutReference = "CHK-1001"
        });
        var utcAfter = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.OK, defaultDateResp.StatusCode);
        var paid1 = await defaultDateResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(AgentCommissionStatuses.Paid, paid1!.Status);
        Assert.NotNull(paid1.PayoutDate);
        Assert.InRange(paid1.PayoutDate!.Value, utcBefore, utcAfter);

        // Explicit PayoutDate equal to EarnedDate succeeds
        var deal2 = await SeedWonDealAsync("PAYDT2", agentA.UserId, LeadTypes.Seller, convertLead: false, offerAmount: 800_000m, closedAtUtc: closedTwoDaysAgoUtc);
        var c2Resp = await adminClient.PostAsJsonAsync(CommissionsBasePath, new { salesOpportunityId = deal2.Opportunity.SalesOpportunityId });
        Assert.Equal(HttpStatusCode.Created, c2Resp.StatusCode);
        var c2 = await c2Resp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsync($"{CommissionsBasePath}/{c2!.AgentCommissionId}/approve", null)).StatusCode);

        var exactEarnedResp = await adminClient.PatchAsJsonAsync($"{CommissionsBasePath}/{c2.AgentCommissionId}/mark-paid", new
        {
            payoutDate = expectedEarnedDate.ToString("yyyy-MM-dd"),
            payoutMethod = CommissionPayoutMethods.Cash
        });
        Assert.Equal(HttpStatusCode.OK, exactEarnedResp.StatusCode);
        var paid2 = await exactEarnedResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.Equal(expectedEarnedDate, paid2!.PayoutDate);
    }
}
