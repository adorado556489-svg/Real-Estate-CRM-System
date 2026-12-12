using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Isolated SQL Server integration tests for Customer Loyalty Batch 2A:
/// concurrent promotion global/per-customer caps, filtered unique idempotency index,
/// RowVersion concurrency, DB check constraints, atomic rollback, void counter recovery,
/// and same-tenant Lead referral attribution.
/// Executes strictly against ephemeral databases on localhost\CRMINTEGTEST when the integration DB gate is enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class CustomerLoyaltyBenefitsPromotionsIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public CustomerLoyaltyBenefitsPromotionsIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string CompanyATenantPrefix =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    private async Task<int> SeedBuyerCustomerAsync(
        string tag,
        string? agentUserId = null,
        int? referredByCustomerId = null)
    {
        await using var db = CreateTenantADbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string effectiveAgent = agentUserId ?? _fixture.SeededData.CompanyAAgent.UserId;

        var lead = new Lead
        {
            LeadCode = $"LD-B2A-{tag}-{suffix}",
            FirstName = "Loyalty2A",
            LastName = $"Buyer{suffix}",
            Email = $"loyalty2a.{suffix}@test.invalid",
            LeadType = LeadTypes.Buyer,
            Status = LeadStatuses.Qualified,
            AssignedAgentUserId = effectiveAgent,
            AssignedAt = now,
            ReferredByCustomerId = referredByCustomerId,
            IsActive = true,
            CreatedAt = now
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();

        var customer = new Customer
        {
            LeadId = lead.LeadId,
            CustomerCode = $"CUST-B2A-{tag}-{suffix}",
            CustomerType = CustomerTypes.Buyer,
            FirstName = lead.FirstName,
            LastName = lead.LastName,
            Email = lead.Email,
            AssignedAgentUserId = effectiveAgent,
            ConvertedByUserId = effectiveAgent,
            ConvertedAt = now,
            Status = CustomerStatuses.Active,
            CreatedAt = now
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        return customer.CustomerId;
    }

    [Fact]
    public async Task ConcurrentPromotionRedemptions_EnforceGlobalCapAtomicallyWithoutOverCounting()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        var customerIds = new List<int>();
        for (int i = 0; i < 6; i++)
        {
            customerIds.Add(await SeedBuyerCustomerAsync($"GC{i}"));
        }

        var createPromoResponse = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"Global Cap Race {Guid.NewGuid():N}"[..32],
                Description = "Concurrent global limit verification.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active,
                GlobalRedemptionLimit = 2,
                PerCustomerRedemptionLimit = 1
            });

        Assert.Equal(HttpStatusCode.Created, createPromoResponse.StatusCode);
        var promo = await createPromoResponse.Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);
        Assert.NotNull(promo);

        var responses = await Task.WhenAll(customerIds.Select(async cid =>
        {
            return await agentClient.PostAsJsonAsync(
                $"{CompanyATenantPrefix}/customers/{cid}/redemptions",
                new RecordCustomerRedemptionRequest
                {
                    PromotionId = promo!.PromotionId,
                    IdempotencyKey = $"gc-{promo.PromotionId}-{cid}-{Guid.NewGuid():N}"
                });
        }));

        int createdCount = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        int conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(2, createdCount);
        Assert.Equal(4, conflictCount);

        await using var verifyDb = CreateTenantADbContext();
        var storedPromo = await verifyDb.Promotions
            .AsNoTracking()
            .SingleAsync(p => p.PromotionId == promo!.PromotionId);
        Assert.Equal(2, storedPromo.CurrentRedemptionCount);

        int rowCount = await verifyDb.CustomerBenefitRedemptions
            .CountAsync(r => r.PromotionId == promo!.PromotionId && r.Status != CustomerBenefitRedemptionStatuses.Voided);
        Assert.Equal(2, rowCount);
    }

    [Fact]
    public async Task ConcurrentPerCustomerRedemptions_EnforcePerCustomerLimitAtomically()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("PCC");

        var promoResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"PerCust Cap {Guid.NewGuid():N}"[..28],
                Description = "Per customer cap concurrency check.",
                Category = PromotionCategories.ReturnBuyerOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active,
                GlobalRedemptionLimit = 20,
                PerCustomerRedemptionLimit = 1
            });

        Assert.Equal(HttpStatusCode.Created, promoResp.StatusCode);
        var promo = await promoResp.Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            agentClient.PostAsJsonAsync(
                $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                new RecordCustomerRedemptionRequest
                {
                    PromotionId = promo!.PromotionId,
                    IdempotencyKey = $"pcc-{i}-{Guid.NewGuid():N}"
                })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        await using var verifyDb = CreateTenantADbContext();
        var storedPromo = await verifyDb.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == promo!.PromotionId);
        Assert.Equal(1, storedPromo.CurrentRedemptionCount);
    }

    [Fact]
    public async Task ConcurrentDuplicateIdempotencyRequests_CreateSingleRedemptionAndReplayCleanly()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("IDP");
        var promoResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"Idemp Promo {Guid.NewGuid():N}"[..28],
                Description = "Idempotent concurrency check.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active,
                GlobalRedemptionLimit = 10,
                PerCustomerRedemptionLimit = 5
            });
        Assert.Equal(HttpStatusCode.Created, promoResp.StatusCode);
        var promo = await promoResp.Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        string sharedKey = $"idemp-key-{Guid.NewGuid():N}";
        var parallelResponses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            agentClient.PostAsJsonAsync(
                $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                new RecordCustomerRedemptionRequest
                {
                    PromotionId = promo!.PromotionId,
                    IdempotencyKey = sharedKey
                })));

        Assert.All(parallelResponses, r => Assert.True(
            r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, parallelResponses.Count(r => r.StatusCode == HttpStatusCode.Created));

        await using var verifyDb = CreateTenantADbContext();
        int totalRows = await verifyDb.CustomerBenefitRedemptions
            .CountAsync(r => r.CustomerId == customerId && r.IdempotencyKey == sharedKey);
        Assert.Equal(1, totalRows);

        var storedPromo = await verifyDb.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == promo!.PromotionId);
        Assert.Equal(1, storedPromo.CurrentRedemptionCount);
    }

    [Fact]
    public async Task DatabaseConstraints_FilteredIdempotencyExactlyOneTargetRowVersionAndRollback_EnforcedBySqlServer()
    {
        int customerId = await SeedBuyerCustomerAsync("DBC");
        var now = DateTime.UtcNow;

        await using var db = CreateTenantADbContext();
        var promo = new Promotion
        {
            PromotionCode = $"PRM-2026-INT{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            Title = "SQL Constraint Test Promo",
            Description = "Testing SQL constraints and RowVersion.",
            Category = PromotionCategories.SeasonalOffer,
            TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
            StartAtUtc = now.AddDays(-1),
            EndAtUtc = now.AddDays(10),
            Status = PromotionStatuses.Active,
            GlobalRedemptionLimit = 5,
            PerCustomerRedemptionLimit = 5,
            CreatedAtUtc = now,
            CreatedByUserId = _fixture.SeededData.CompanyAAdmin.UserId
        };
        db.Promotions.Add(promo);
        await db.SaveChangesAsync();

        // 1. Multiple NULL IdempotencyKeys are allowed by the filtered unique index
        db.CustomerBenefitRedemptions.AddRange(
            new CustomerBenefitRedemption
            {
                RedemptionCode = $"RDM-2026-N1{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                CustomerId = customerId,
                PromotionId = promo.PromotionId,
                TierCodeSnapshot = LoyaltyTierCodes.Standard,
                BenefitOrPromotionTitleSnapshot = promo.Title,
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                IdempotencyKey = null,
                RecordedAtUtc = now,
                RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
            },
            new CustomerBenefitRedemption
            {
                RedemptionCode = $"RDM-2026-N2{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                CustomerId = customerId,
                PromotionId = promo.PromotionId,
                TierCodeSnapshot = LoyaltyTierCodes.Standard,
                BenefitOrPromotionTitleSnapshot = promo.Title,
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                IdempotencyKey = null,
                RecordedAtUtc = now,
                RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
            });
        await db.SaveChangesAsync();

        // 2. Duplicate non-null IdempotencyKey on SQL index rejected
        string dupKey = $"dup-{Guid.NewGuid():N}";
        db.CustomerBenefitRedemptions.Add(new CustomerBenefitRedemption
        {
            RedemptionCode = $"RDM-2026-D1{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            CustomerId = customerId,
            PromotionId = promo.PromotionId,
            TierCodeSnapshot = LoyaltyTierCodes.Standard,
            BenefitOrPromotionTitleSnapshot = promo.Title,
            Status = CustomerBenefitRedemptionStatuses.Recorded,
            IdempotencyKey = dupKey,
            RecordedAtUtc = now,
            RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
        });
        await db.SaveChangesAsync();

        db.CustomerBenefitRedemptions.Add(new CustomerBenefitRedemption
        {
            RedemptionCode = $"RDM-2026-D2{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            CustomerId = customerId,
            PromotionId = promo.PromotionId,
            TierCodeSnapshot = LoyaltyTierCodes.Standard,
            BenefitOrPromotionTitleSnapshot = promo.Title,
            Status = CustomerBenefitRedemptionStatuses.Recorded,
            IdempotencyKey = dupKey,
            RecordedAtUtc = now,
            RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
        });
        var dupEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("2601", dupEx.InnerException!.ToString(), StringComparison.Ordinal);
        db.ChangeTracker.Clear();

        // 3. CK_CustomerBenefitRedemptions_ExactlyOneTarget rejects neither benefit nor promo
        db.CustomerBenefitRedemptions.Add(new CustomerBenefitRedemption
        {
            RedemptionCode = $"RDM-2026-X1{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            CustomerId = customerId,
            PromotionId = null,
            LoyaltyTierBenefitId = null,
            TierCodeSnapshot = LoyaltyTierCodes.Standard,
            BenefitOrPromotionTitleSnapshot = "Invalid",
            Status = CustomerBenefitRedemptionStatuses.Recorded,
            RecordedAtUtc = now,
            RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // 4. Atomic counter rollback when transaction fails
        await using (var txDb = CreateTenantADbContext())
        await using (var tx = await txDb.Database.BeginTransactionAsync())
        {
            var trackedPromo = await txDb.Promotions.SingleAsync(p => p.PromotionId == promo.PromotionId);
            trackedPromo.CurrentRedemptionCount += 1;
            txDb.CustomerBenefitRedemptions.Add(new CustomerBenefitRedemption
            {
                RedemptionCode = $"RDM-2026-RB{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                CustomerId = customerId,
                PromotionId = null,
                LoyaltyTierBenefitId = null,
                TierCodeSnapshot = LoyaltyTierCodes.Standard,
                BenefitOrPromotionTitleSnapshot = "Should Rollback",
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                RecordedAtUtc = now,
                RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
            });

            await Assert.ThrowsAsync<DbUpdateException>(() => txDb.SaveChangesAsync());
            await tx.RollbackAsync();
        }

        await using var checkPromoDb = CreateTenantADbContext();
        var reloadedPromo = await checkPromoDb.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == promo.PromotionId);
        Assert.Equal(0, reloadedPromo.CurrentRedemptionCount);

        // 5. RowVersion optimistic concurrency conflict
        await using var db1 = CreateTenantADbContext();
        await using var db2 = CreateTenantADbContext();
        var p1 = await db1.Promotions.SingleAsync(p => p.PromotionId == promo.PromotionId);
        var p2 = await db2.Promotions.SingleAsync(p => p.PromotionId == promo.PromotionId);
        p1.Title = "Updated Title First";
        await db1.SaveChangesAsync();

        p2.Title = "Stale Title Update";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task AdminVoidAndFulfillLifecycle_RestoresPromoCountForRecordedAndRejectsFulfilledVoid()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("AVF");

        var promoResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"Void Lifecycle {Guid.NewGuid():N}"[..28],
                Description = "Testing void counter behavior.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active,
                GlobalRedemptionLimit = 2,
                PerCustomerRedemptionLimit = 2
            });
        var promo = await promoResp.Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        // Record redemption 1 and void it as Admin -> counter restores 1 -> 0
        var r1Resp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = promo!.PromotionId, IdempotencyKey = $"v1-{Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, r1Resp.StatusCode);
        var r1 = (await r1Resp.Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions))!.Redemption;
        Assert.False(string.IsNullOrWhiteSpace(r1.RecordedByFullName));

        // Agent cannot void (403)
        var agentVoidResp = await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{r1.CustomerBenefitRedemptionId}/void",
            new VoidRedemptionRequest { Reason = "Unauthorized attempt" });
        Assert.Equal(HttpStatusCode.Forbidden, agentVoidResp.StatusCode);

        // Admin void succeeds, preserves VoidedByFullName, resolves RecordedByFullName, and restores counter to 0
        var adminVoidResp = await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{r1.CustomerBenefitRedemptionId}/void",
            new VoidRedemptionRequest { Reason = "Entered under wrong customer", RowVersion = r1.RowVersion });
        Assert.Equal(HttpStatusCode.OK, adminVoidResp.StatusCode);
        var voidedDto = await adminVoidResp.Content.ReadFromJsonAsync<CustomerBenefitRedemptionDto>(JsonOptions);
        Assert.NotNull(voidedDto);
        Assert.Equal(CustomerBenefitRedemptionStatuses.Voided, voidedDto!.Status);
        Assert.Equal(r1.RecordedByUserId, voidedDto.RecordedByUserId);
        Assert.Equal(r1.RecordedByFullName, voidedDto.RecordedByFullName);
        Assert.False(string.IsNullOrWhiteSpace(voidedDto.VoidedByFullName));
        Assert.NotEqual(voidedDto.RecordedByFullName, voidedDto.VoidedByFullName);

        var promoAfterVoid = await (await adminClient.GetAsync($"{CompanyATenantPrefix}/promotions/{promo.PromotionId}"))
            .Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);
        Assert.Equal(0, promoAfterVoid!.CurrentRedemptionCount);

        // Record redemption 2, fulfill it, and verify Admin cannot void Fulfilled redemption
        var r2Resp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = promo.PromotionId, IdempotencyKey = $"v2-{Guid.NewGuid():N}" });
        var r2 = (await r2Resp.Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions))!.Redemption;

        var fulfillResp = await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{r2.CustomerBenefitRedemptionId}/fulfill",
            new FulfillRedemptionRequest { Notes = "Delivered voucher at office.", RowVersion = r2.RowVersion });
        Assert.Equal(HttpStatusCode.OK, fulfillResp.StatusCode);

        var voidFulfilledResp = await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{r2.CustomerBenefitRedemptionId}/void",
            new VoidRedemptionRequest { Reason = "Try voiding fulfilled item" });
        Assert.Equal(HttpStatusCode.Conflict, voidFulfilledResp.StatusCode);

        var promoFinal = await (await adminClient.GetAsync($"{CompanyATenantPrefix}/promotions/{promo.PromotionId}"))
            .Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);
        Assert.Equal(1, promoFinal!.CurrentRedemptionCount);
    }

    [Fact]
    public async Task ReferralAttribution_EnforcesSameTenantFkPreventsSelfReferralAndReturnsSummary()
    {
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);
        int referrerCustomerId = await SeedBuyerCustomerAsync("REF");

        // Create a referred lead via POST /leads
        var suffix = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var createLeadResp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/leads",
            new CreateLeadRequest
            {
                LeadType = LeadTypes.Buyer,
                FirstName = "Referred",
                LastName = $"Friend{suffix}",
                Email = $"ref.friend.{suffix}@test.invalid",
                Status = LeadStatuses.Qualified,
                Source = "Referral",
                ReferredByCustomerId = referrerCustomerId,
                ReferralNotes = "Referred at open house."
            });

        Assert.Equal(HttpStatusCode.Created, createLeadResp.StatusCode);
        var createdLead = await createLeadResp.Content.ReadFromJsonAsync<LeadResponse>(JsonOptions);
        Assert.Equal(referrerCustomerId, createdLead!.ReferredByCustomerId);

        // Attempting self-referral on the referrer's own Lead returns 409 Conflict
        await using var lookupDb = CreateTenantADbContext();
        int referrerLeadId = await lookupDb.Customers
            .AsNoTracking()
            .Where(c => c.CustomerId == referrerCustomerId)
            .Select(c => c.LeadId)
            .SingleAsync();

        var selfReferralResp = await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/leads/{referrerLeadId}/referral",
            new UpdateLeadReferralRequest
            {
                ReferredByCustomerId = referrerCustomerId,
                ReferralNotes = "Self referral attempt"
            });
        Assert.Equal(HttpStatusCode.Conflict, selfReferralResp.StatusCode);

        // Referrer summary endpoint returns referred lead without leaking PII
        var summaryResp = await agentClient.GetAsync($"{CompanyATenantPrefix}/customers/{referrerCustomerId}/referrals");
        Assert.Equal(HttpStatusCode.OK, summaryResp.StatusCode);
        var summary = await summaryResp.Content.ReadFromJsonAsync<CustomerReferralSummaryResponse>(JsonOptions);
        Assert.Equal(1, summary!.TotalReferredLeadsCount);
        Assert.Contains(summary.ReferredLeads, l => l.LeadId == createdLead.LeadId);

        // DB DeleteBehavior.Restrict prevents deleting referenced customer
        var customerToDelete = await lookupDb.Customers.SingleAsync(c => c.CustomerId == referrerCustomerId);
        lookupDb.Customers.Remove(customerToDelete);
        await Assert.ThrowsAsync<DbUpdateException>(() => lookupDb.SaveChangesAsync());
    }

    private async Task SeedLoyaltyProfileAsync(
        int customerId,
        string? tierCode,
        int completedPurchases,
        decimal verifiedValue)
    {
        await using var db = CreateTenantADbContext();
        int? tierId = null;
        if (!string.IsNullOrWhiteSpace(tierCode))
        {
            tierId = await db.LoyaltyTierConfigs
                .Where(t => t.TierCode == tierCode)
                .Select(t => (int?)t.LoyaltyTierConfigId)
                .SingleAsync();
        }

        var now = DateTime.UtcNow;
        db.CustomerLoyaltyProfiles.Add(new CustomerLoyaltyProfile
        {
            CustomerId = customerId,
            CurrentTierConfigId = tierId,
            CompletedPurchasesCount = completedPurchases,
            VerifiedTransactionValue = verifiedValue,
            QualifiedAt = tierId.HasValue ? now : null,
            LastEvaluatedAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> SeedTypedCustomerAsync(string tag, string type, bool isActive)
    {
        await using var db = CreateTenantADbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string agentId = _fixture.SeededData.CompanyAAgent.UserId;

        var lead = new Lead
        {
            LeadCode = $"LD-{tag}-{suffix}",
            FirstName = type,
            LastName = $"Ref{suffix}",
            Email = $"ref.{tag.ToLowerInvariant()}.{suffix}@test.invalid",
            LeadType = type,
            Status = LeadStatuses.Qualified,
            AssignedAgentUserId = agentId,
            AssignedAt = now,
            IsActive = isActive,
            CreatedAt = now
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();

        var customer = new Customer
        {
            LeadId = lead.LeadId,
            CustomerCode = $"CUST-{tag}-{suffix}",
            CustomerType = type,
            FirstName = lead.FirstName,
            LastName = lead.LastName,
            Email = lead.Email,
            AssignedAgentUserId = agentId,
            ConvertedByUserId = agentId,
            ConvertedAt = now,
            Status = isActive ? CustomerStatuses.Active : CustomerStatuses.Inactive,
            CreatedAt = now
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.CustomerId;
    }

    private async Task<int> SeedActiveOpportunityForCustomerAsync(int customerId, string tag)
    {
        await using var db = CreateTenantADbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        int leadId = await db.Customers
            .Where(c => c.CustomerId == customerId)
            .Select(c => c.LeadId)
            .SingleAsync();

        var prop = new Property
        {
            PropertyCode = $"PROP-B2A-{tag}-{suffix}",
            PropertyName = $"Test Residence {suffix}",
            PropertyType = "Condominium",
            Address = "100 Sample Blvd",
            Price = 12_000_000m,
            ListingStatus = PropertyListingStatuses.Published,
            AssignedAgentUserId = _fixture.SeededData.CompanyAAgent.UserId,
            IsActive = true,
            CreatedAt = now
        };
        db.Properties.Add(prop);
        await db.SaveChangesAsync();

        var opp = new SalesOpportunity
        {
            OpportunityCode = $"SALE-B2A-{tag}-{suffix}",
            Title = $"Deal {suffix}",
            LeadId = leadId,
            PropertyId = prop.PropertyId,
            AssignedAgentUserId = _fixture.SeededData.CompanyAAgent.UserId,
            AssignedAt = now,
            Stage = SalesOpportunityStages.Negotiation,
            StageChangedAt = now,
            IsActive = true,
            CreatedAt = now
        };
        db.SalesOpportunities.Add(opp);
        await db.SaveChangesAsync();
        return opp.SalesOpportunityId;
    }

    private async Task<SeededTestUser> CreateSecondaryCompanyAAgentAsync(string tag)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"b2a.{tag.ToLowerInvariant()}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Secondary",
            LastName = $"Agent{tag}",
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };
        var created = await userManager.CreateAsync(user, $"SynTest!9bC_{Guid.NewGuid():N}");
        Assert.True(created.Succeeded);
        var roleRes = await userManager.AddToRoleAsync(user, AppRoles.Agent);
        Assert.True(roleRes.Succeeded);

        return new SeededTestUser(
            user.Id,
            email,
            _fixture.SeededData.CompanyAId,
            AppRoles.Agent,
            (await userManager.GetSecurityStampAsync(user)) ?? string.Empty);
    }

    [Fact]
    public async Task PutBenefit_ReassigningSilverToGold_UpdatesForeignKeyWithoutDuplicatingTierConfig()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);

        var createResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Silver,
                Title = $"Lounge Pass {Guid.NewGuid():N}"[..28],
                Description = "Priority lounge consultation booking.",
                Category = LoyaltyBenefitCategories.ServicePrivilege,
                IncludeHigherTiers = false,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer,
                IsActive = true,
                DisplayOrder = 1
            });

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);
        Assert.Equal(LoyaltyTierCodes.Silver, created!.TierCode);

        var updateResp = await adminClient.PutAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits/{created.LoyaltyTierBenefitId}",
            new UpdateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Gold,
                Title = created.Title,
                Description = "Updated tier assignment to Gold.",
                Category = LoyaltyBenefitCategories.ConsultationAssistance,
                IncludeHigherTiers = true,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
                MaxRedemptionsPerCustomer = 3,
                DisplayOrder = 2,
                RowVersion = created.RowVersion
            });

        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);
        Assert.Equal(LoyaltyTierCodes.Gold, updated!.TierCode);
        Assert.True(updated.IncludeHigherTiers);
        Assert.Equal(3, updated.MaxRedemptionsPerCustomer);

        await using var verifyDb = CreateTenantADbContext();
        Assert.Equal(3, await verifyDb.LoyaltyTierConfigs.CountAsync());
    }

    [Fact]
    public async Task ConcurrentBenefitRedemptions_EnforceOncePerCustomerMaxPerCustomerAndOncePerYear_WithSqlGroupByTranslation()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("BENCON");
        await SeedLoyaltyProfileAsync(customerId, LoyaltyTierCodes.Gold, completedPurchases: 2, verifiedValue: 22_000_000m);

        // 1. Silver benefit with IncludeHigherTiers=true, OncePerCustomer
        var bOnceResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Silver,
                Title = $"Silver+ Benefit {Guid.NewGuid():N}"[..28],
                Description = "Cumulative Silver+ benefit once per customer.",
                Category = LoyaltyBenefitCategories.ServicePrivilege,
                IncludeHigherTiers = true,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer
            });
        Assert.Equal(HttpStatusCode.Created, bOnceResp.StatusCode);
        var bOnce = await bOnceResp.Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);

        // 2. Gold benefit, MaxPerCustomer = 2
        var bMaxResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Gold,
                Title = $"Gold Max2 {Guid.NewGuid():N}"[..24],
                Description = "Up to 2 uses per Gold customer.",
                Category = LoyaltyBenefitCategories.DocumentationAssistance,
                IncludeHigherTiers = false,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
                MaxRedemptionsPerCustomer = 2
            });
        Assert.Equal(HttpStatusCode.Created, bMaxResp.StatusCode);
        var bMax = await bMaxResp.Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);

        // 3. Gold benefit, OncePerYear
        var bYearResp = await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Gold,
                Title = $"Gold Annual {Guid.NewGuid():N}"[..24],
                Description = "Once per UTC calendar year.",
                Category = LoyaltyBenefitCategories.PartnerDiscount,
                IncludeHigherTiers = false,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.OncePerYear
            });
        Assert.Equal(HttpStatusCode.Created, bYearResp.StatusCode);
        var bYear = await bYearResp.Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);

        // Concurrent OncePerCustomer race -> exactly 1 succeeds
        var onceResults = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            agentClient.PostAsJsonAsync(
                $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                new RecordCustomerRedemptionRequest
                {
                    LoyaltyTierBenefitId = bOnce!.LoyaltyTierBenefitId,
                    IdempotencyKey = $"once-{i}-{Guid.NewGuid():N}"
                })));
        Assert.Equal(1, onceResults.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, onceResults.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // Concurrent MaxPerCustomer=2 race -> exactly 2 succeed
        var maxResults = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            agentClient.PostAsJsonAsync(
                $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                new RecordCustomerRedemptionRequest
                {
                    LoyaltyTierBenefitId = bMax!.LoyaltyTierBenefitId,
                    IdempotencyKey = $"max-{i}-{Guid.NewGuid():N}"
                })));
        var maxCreatedResponses = maxResults.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        Assert.Equal(2, maxCreatedResponses.Count);
        Assert.Equal(3, maxResults.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // Void one MaxPerCustomer redemption -> 1 slot opens again
        var firstMaxRedemption = (await maxCreatedResponses[0].Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions))!.Redemption;
        var voidMaxResp = await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{firstMaxRedemption.CustomerBenefitRedemptionId}/void",
            new VoidRedemptionRequest { Reason = "Voiding one slot to verify cap recovery", RowVersion = firstMaxRedemption.RowVersion });
        Assert.Equal(HttpStatusCode.OK, voidMaxResp.StatusCode);

        // Prior-year OncePerYear redemption should NOT block this year's redemption
        await using (var priorDb = CreateTenantADbContext())
        {
            priorDb.CustomerBenefitRedemptions.Add(new CustomerBenefitRedemption
            {
                RedemptionCode = $"RDM-2025-YR{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                CustomerId = customerId,
                LoyaltyTierBenefitId = bYear!.LoyaltyTierBenefitId,
                TierCodeSnapshot = LoyaltyTierCodes.Gold,
                BenefitOrPromotionTitleSnapshot = bYear.Title,
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                RecordedAtUtc = DateTime.UtcNow.AddYears(-1),
                RecordedByUserId = _fixture.SeededData.CompanyAAgent.UserId
            });
            await priorDb.SaveChangesAsync();
        }

        // GET /eligible-offers translates SQL Server GroupBy/Count(predicate) and shows exact remaining slots
        var offersResp = await agentClient.GetAsync($"{CompanyATenantPrefix}/customers/{customerId}/eligible-offers");
        Assert.Equal(HttpStatusCode.OK, offersResp.StatusCode);
        var offers = await offersResp.Content.ReadFromJsonAsync<CustomerEligibleOffersResponse>(JsonOptions);
        Assert.False(offers!.Benefits.Single(x => x.LoyaltyTierBenefitId == bOnce!.LoyaltyTierBenefitId).IsEligible);
        var maxOffer = offers.Benefits.Single(x => x.LoyaltyTierBenefitId == bMax!.LoyaltyTierBenefitId);
        Assert.True(maxOffer.IsEligible);
        Assert.Equal(1, maxOffer.RemainingCustomerRedemptions);
        var yearOffer = offers.Benefits.Single(x => x.LoyaltyTierBenefitId == bYear!.LoyaltyTierBenefitId);
        Assert.True(yearOffer.IsEligible);
        Assert.Equal(1, yearOffer.RemainingCustomerRedemptions);

        // Redeem OncePerYear once this year -> 201 Created, second fails -> 409 Conflict
        var yr1 = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { LoyaltyTierBenefitId = bYear.LoyaltyTierBenefitId });
        Assert.Equal(HttpStatusCode.Created, yr1.StatusCode);

        var yr2 = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { LoyaltyTierBenefitId = bYear.LoyaltyTierBenefitId });
        Assert.Equal(HttpStatusCode.Conflict, yr2.StatusCode);
    }

    [Fact]
    public async Task MissingLoyaltyProfileAndOpenRecalculationRequests_BlockProfileDependentOffers_WithoutWritingOnGet()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int referrerId = await SeedBuyerCustomerAsync("NOPRFREF");
        int customerId = await SeedBuyerCustomerAsync("NOPRF", referredByCustomerId: referrerId);
        int sellerCustomerId = await SeedTypedCustomerAsync("L1SEL", CustomerTypes.Seller, isActive: true);
        int inactiveBuyerId = await SeedTypedCustomerAsync("L1INA", CustomerTypes.Buyer, isActive: false);

        var firstTimePromo = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"First Buyer {Guid.NewGuid():N}"[..24],
                Description = "Requires evaluated profile with 0 completed purchases.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.FirstTimeBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active
            })).Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        var allBuyersPromo = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"All Active {Guid.NewGuid():N}"[..24],
                Description = "Available without loyalty profile.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active,
                PerCustomerRedemptionLimit = 10
            })).Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        var referredBuyersPromo = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"Referred {Guid.NewGuid():N}"[..24],
                Description = "Available to referred buyers without loyalty profile.",
                Category = PromotionCategories.ReferralCampaign,
                TargetAudience = PromotionTargetAudiences.ReferredBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active
            })).Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        var tierBenefit = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Silver,
                Title = $"Silver Benefit {Guid.NewGuid():N}"[..24],
                Description = "Requires evaluated Silver profile.",
                Category = LoyaltyBenefitCategories.ServicePrivilege,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer
            })).Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);

        // 1. Missing LoyaltyProfile -> ProfileNotEvaluated, zero GET writes, blocks FirstTimeBuyers + Benefit,
        //    while CanEvaluateOrRedeem reflects eligible profile-independent promotions and allows redeeming them
        var noProfileOffers = await (await agentClient.GetAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/eligible-offers"))
            .Content.ReadFromJsonAsync<CustomerEligibleOffersResponse>(JsonOptions);

        Assert.Equal(LoyaltyBenefitsPromotionsRules.OfferOverallStates.ProfileNotEvaluated, noProfileOffers!.OverallEligibilityState);
        Assert.False(noProfileOffers.HasLoyaltyProfile);
        Assert.True(noProfileOffers.CanEvaluateOrRedeem);
        Assert.False(noProfileOffers.Promotions.Single(p => p.PromotionId == firstTimePromo!.PromotionId).IsEligible);
        Assert.True(noProfileOffers.Promotions.Single(p => p.PromotionId == allBuyersPromo!.PromotionId).IsEligible);
        Assert.True(noProfileOffers.Promotions.Single(p => p.PromotionId == referredBuyersPromo!.PromotionId).IsEligible);
        Assert.False(noProfileOffers.Benefits.Single(b => b.LoyaltyTierBenefitId == tierBenefit!.LoyaltyTierBenefitId).IsEligible);

        await using (var checkDb = CreateTenantADbContext())
        {
            Assert.False(await checkDb.CustomerLoyaltyProfiles.AnyAsync(p => p.CustomerId == customerId));
        }

        Assert.Equal(HttpStatusCode.Created, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = allBuyersPromo!.PromotionId })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = referredBuyersPromo!.PromotionId })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = firstTimePromo!.PromotionId })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { LoyaltyTierBenefitId = tierBenefit!.LoyaltyTierBenefitId })).StatusCode);

        // Seller & Inactive Buyer always report CanEvaluateOrRedeem = false even when AllActiveBuyers promotions exist
        var sellerOffers = await (await agentClient.GetAsync(
            $"{CompanyATenantPrefix}/customers/{sellerCustomerId}/eligible-offers"))
            .Content.ReadFromJsonAsync<CustomerEligibleOffersResponse>(JsonOptions);
        Assert.Equal(LoyaltyBenefitsPromotionsRules.OfferOverallStates.NotApplicable, sellerOffers!.OverallEligibilityState);
        Assert.False(sellerOffers.CanEvaluateOrRedeem);

        var inactiveOffers = await (await agentClient.GetAsync(
            $"{CompanyATenantPrefix}/customers/{inactiveBuyerId}/eligible-offers"))
            .Content.ReadFromJsonAsync<CustomerEligibleOffersResponse>(JsonOptions);
        Assert.Equal(LoyaltyBenefitsPromotionsRules.OfferOverallStates.InactiveCustomer, inactiveOffers!.OverallEligibilityState);
        Assert.False(inactiveOffers.CanEvaluateOrRedeem);

        // 2. Seed evaluated Silver profile, then test Pending, Processing, and Failed recalculation blocking
        await SeedLoyaltyProfileAsync(customerId, LoyaltyTierCodes.Silver, completedPurchases: 1, verifiedValue: 11_000_000m);

        bool redeemedAllBuyersDuringPending = false;
        foreach (var openStatus in new[]
        {
            LoyaltyRecalculationRequestStatuses.Pending,
            LoyaltyRecalculationRequestStatuses.Processing,
            LoyaltyRecalculationRequestStatuses.Failed
        })
        {
            long reqId;
            await using (var rqDb = CreateTenantADbContext())
            {
                var req = new LoyaltyRecalculationRequest
                {
                    Scope = LoyaltyRecalculationScopes.Customer,
                    CustomerId = customerId,
                    DedupKey = $"B2A-{openStatus}-{customerId}-{Guid.NewGuid():N}",
                    Status = openStatus,
                    TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                    ClaimToken = openStatus == LoyaltyRecalculationRequestStatuses.Processing ? Guid.NewGuid() : null,
                    LockedUntilUtc = openStatus == LoyaltyRecalculationRequestStatuses.Processing ? DateTime.UtcNow.AddMinutes(2) : null,
                    RequestedAt = DateTime.UtcNow
                };
                rqDb.LoyaltyRecalculationRequests.Add(req);
                await rqDb.SaveChangesAsync();
                reqId = req.LoyaltyRecalculationRequestId;
            }

            try
            {
                var blockedOffers = await (await agentClient.GetAsync(
                    $"{CompanyATenantPrefix}/customers/{customerId}/eligible-offers"))
                    .Content.ReadFromJsonAsync<CustomerEligibleOffersResponse>(JsonOptions);
                Assert.True(blockedOffers!.IsLoyaltyRecalculationPending);
                Assert.Equal(LoyaltyBenefitsPromotionsRules.OfferOverallStates.PendingRecalculation, blockedOffers.OverallEligibilityState);
                Assert.True(blockedOffers.CanEvaluateOrRedeem);
                Assert.True(blockedOffers.Promotions.Single(p => p.PromotionId == allBuyersPromo!.PromotionId).IsEligible);
                Assert.False(blockedOffers.Benefits.Single(b => b.LoyaltyTierBenefitId == tierBenefit.LoyaltyTierBenefitId).IsEligible);

                if (!redeemedAllBuyersDuringPending)
                {
                    Assert.Equal(HttpStatusCode.Created, (await agentClient.PostAsJsonAsync(
                        $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                        new RecordCustomerRedemptionRequest { PromotionId = allBuyersPromo.PromotionId })).StatusCode);
                    redeemedAllBuyersDuringPending = true;
                }

                var blockedRedeem = await agentClient.PostAsJsonAsync(
                    $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
                    new RecordCustomerRedemptionRequest { LoyaltyTierBenefitId = tierBenefit.LoyaltyTierBenefitId });
                Assert.Equal(HttpStatusCode.Conflict, blockedRedeem.StatusCode);
            }
            finally
            {
                await using var cleanupDb = CreateTenantADbContext();
                await cleanupDb.LoyaltyRecalculationRequests
                    .Where(r => r.LoyaltyRecalculationRequestId == reqId)
                    .ExecuteDeleteAsync();
            }
        }
    }

    [Fact]
    public async Task StaleRowVersionAndFulfilledNotesModification_ReturnConflict()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("RVCHK");

        var benefit = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits",
            new CreateLoyaltyTierBenefitRequest
            {
                TierCode = LoyaltyTierCodes.Silver,
                Title = $"RV Benefit {Guid.NewGuid():N}"[..24],
                Description = "RowVersion test benefit.",
                Category = LoyaltyBenefitCategories.ServicePrivilege,
                RedemptionLimitType = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer
            })).Content.ReadFromJsonAsync<LoyaltyTierBenefitDto>(JsonOptions);

        // Mutate benefit status once so V1 is stale
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits/{benefit!.LoyaltyTierBenefitId}/status",
            new UpdateLoyaltyTierBenefitStatusRequest { IsActive = false, RowVersion = benefit.RowVersion })).StatusCode);

        // Same-status PATCH with stale RowVersion V1 must return 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/loyalty/benefits/{benefit.LoyaltyTierBenefitId}/status",
            new UpdateLoyaltyTierBenefitStatusRequest { IsActive = false, RowVersion = benefit.RowVersion })).StatusCode);

        var promo = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"RV Promo {Guid.NewGuid():N}"[..24],
                Description = "RowVersion test promo.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Draft
            })).Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        // Activate promo so Draft RowVersion is stale
        var activatedPromo = await (await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions/{promo!.PromotionId}/status",
            new UpdatePromotionStatusRequest { Status = PromotionStatuses.Active, RowVersion = promo.RowVersion }))
            .Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        // Same-status PATCH (Active -> Active) with stale Draft RowVersion must return 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions/{promo.PromotionId}/status",
            new UpdatePromotionStatusRequest { Status = PromotionStatuses.Active, RowVersion = promo.RowVersion })).StatusCode);

        var recorded = (await (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest { PromotionId = activatedPromo!.PromotionId }))
            .Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions))!.Redemption;

        var fulfilledResp = await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{recorded.CustomerBenefitRedemptionId}/fulfill",
            new FulfillRedemptionRequest { Notes = "Initial delivery note", RowVersion = recorded.RowVersion });
        Assert.Equal(HttpStatusCode.OK, fulfilledResp.StatusCode);
        var fulfilled = await fulfilledResp.Content.ReadFromJsonAsync<CustomerBenefitRedemptionDto>(JsonOptions);

        // Stale V1 fulfill replay -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{recorded.CustomerBenefitRedemptionId}/fulfill",
            new FulfillRedemptionRequest { Notes = null, RowVersion = recorded.RowVersion })).StatusCode);

        // Current V2 fulfill replay with modified Notes -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{recorded.CustomerBenefitRedemptionId}/fulfill",
            new FulfillRedemptionRequest { Notes = "Tampered note", RowVersion = fulfilled!.RowVersion })).StatusCode);

        // Current V2 fulfill replay without conflicting Notes -> 200 OK idempotent
        Assert.Equal(HttpStatusCode.OK, (await agentClient.PatchAsJsonAsync(
            $"{CompanyATenantPrefix}/redemptions/{recorded.CustomerBenefitRedemptionId}/fulfill",
            new FulfillRedemptionRequest { Notes = null, RowVersion = fulfilled.RowVersion })).StatusCode);
    }

    [Fact]
    public async Task IdempotencyReplay_RejectsSalesOpportunityMismatchAndPopulatesRecordedByFullName()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        int customerId = await SeedBuyerCustomerAsync("IDMOP");
        int oppId = await SeedActiveOpportunityForCustomerAsync(customerId, "IDM");

        var promo = await (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = $"Opp Idemp {Guid.NewGuid():N}"[..24],
                Description = "SalesOpportunity idempotency validation.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                Status = PromotionStatuses.Active
            })).Content.ReadFromJsonAsync<PromotionDto>(JsonOptions);

        string key = $"opp-idemp-{Guid.NewGuid():N}";
        var firstResp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest
            {
                PromotionId = promo!.PromotionId,
                SalesOpportunityId = oppId,
                IdempotencyKey = key
            });
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);
        var first = await firstResp.Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions);
        Assert.False(string.IsNullOrWhiteSpace(first!.Redemption.RecordedByFullName));

        // Same key + same SalesOpportunityId -> 200 OK replay with populated RecordedByFullName
        var replayResp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest
            {
                PromotionId = promo.PromotionId,
                SalesOpportunityId = oppId,
                IdempotencyKey = key
            });
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        var replay = await replayResp.Content.ReadFromJsonAsync<RecordCustomerRedemptionResponse>(JsonOptions);
        Assert.True(replay!.IsIdempotentReplay);
        Assert.Equal(first.Redemption.RecordedByFullName, replay.Redemption.RecordedByFullName);

        // Same key + different SalesOpportunityId -> 409 Conflict
        var mismatchResp = await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/customers/{customerId}/redemptions",
            new RecordCustomerRedemptionRequest
            {
                PromotionId = promo.PromotionId,
                SalesOpportunityId = null,
                IdempotencyKey = key
            });
        Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);
    }

    [Fact]
    public async Task Authorization_BlocksSuperAdminAndCrossTenantRequests_AndMasksCrossAgentReferrerName()
    {
        using var superAdminClient = TestJwtHelper.CreateSuperAdminClient(_fixture.Factory, _fixture.SeededData.SuperAdmin);
        using var companyBAdminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyBAdmin);
        using var companyAAdminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var companyAAgentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        var secondaryAgent = await CreateSecondaryCompanyAAgentAsync("MSK");
        using var secondaryAgentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, secondaryAgent);

        int otherAgentReferrerId = await SeedBuyerCustomerAsync("AG2R", secondaryAgent.UserId);
        int agent1ReferredId = await SeedBuyerCustomerAsync("AG1C", _fixture.SeededData.CompanyAAgent.UserId, otherAgentReferrerId);

        // SuperAdmin strictly blocked on tenant loyalty/promotion routes
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdminClient.GetAsync($"{CompanyATenantPrefix}/loyalty/benefits")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdminClient.GetAsync($"{CompanyATenantPrefix}/promotions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdminClient.GetAsync($"{CompanyATenantPrefix}/customers/{agent1ReferredId}/eligible-offers")).StatusCode);

        // Company B Admin strictly blocked from Company A tenant routes (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBAdminClient.GetAsync($"{CompanyATenantPrefix}/loyalty/benefits")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBAdminClient.GetAsync($"{CompanyATenantPrefix}/customers/{agent1ReferredId}/referrals")).StatusCode);

        // Secondary Agent cannot access Agent1's customer referrals (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await secondaryAgentClient.GetAsync($"{CompanyATenantPrefix}/customers/{agent1ReferredId}/referrals")).StatusCode);

        // Agent1 sees masked CustomerCode for referrer belonging to Secondary Agent
        var agentSummary = await (await companyAAgentClient.GetAsync($"{CompanyATenantPrefix}/customers/{agent1ReferredId}/referrals"))
            .Content.ReadFromJsonAsync<CustomerReferralSummaryResponse>(JsonOptions);
        Assert.NotNull(agentSummary!.ReferredBy);
        Assert.Equal(agentSummary.ReferredBy!.CustomerCode, agentSummary.ReferredBy.FullName);

        // Company A Admin sees full referrer name
        var adminSummary = await (await companyAAdminClient.GetAsync($"{CompanyATenantPrefix}/customers/{agent1ReferredId}/referrals"))
            .Content.ReadFromJsonAsync<CustomerReferralSummaryResponse>(JsonOptions);
        Assert.NotNull(adminSummary!.ReferredBy);
        Assert.NotEqual(adminSummary.ReferredBy!.CustomerCode, adminSummary.ReferredBy.FullName);
        Assert.Contains("Buyer", adminSummary.ReferredBy.FullName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PromotionLimitAndTierCodeValidation_EnforcedByApiAndSqlCheckConstraint()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);

        // F5 API: PerCustomerRedemptionLimit > GlobalRedemptionLimit rejected (400)
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = "Invalid Limits Promo",
                Description = "Per customer > global.",
                Category = PromotionCategories.SeasonalOffer,
                TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5),
                GlobalRedemptionLimit = 2,
                PerCustomerRedemptionLimit = 3
            })).StatusCode);

        // F11 API: duplicate & unknown AllowedTierCodes rejected (400)
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/promotions",
            new CreatePromotionRequest
            {
                Title = "Bad Tiers Promo",
                Description = "Duplicate tiers.",
                Category = PromotionCategories.LoyaltyExclusive,
                TargetAudience = PromotionTargetAudiences.SpecificLoyaltyTiers,
                AllowedTierCodes = ["Gold", "gold"],
                StartAtUtc = DateTime.UtcNow.AddHours(-1),
                EndAtUtc = DateTime.UtcNow.AddDays(5)
            })).StatusCode);

        // Seller & inactive buyer rejected as referrers
        int sellerCustomerId = await SeedTypedCustomerAsync("SEL", CustomerTypes.Seller, isActive: true);
        int inactiveBuyerId = await SeedTypedCustomerAsync("INA", CustomerTypes.Buyer, isActive: false);

        Assert.Equal(HttpStatusCode.BadRequest, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/leads",
            new CreateLeadRequest
            {
                LeadType = LeadTypes.Buyer,
                FirstName = "Invalid",
                LastName = "SellerRef",
                Email = $"sel.ref.{Guid.NewGuid():N}@test.invalid",
                Status = LeadStatuses.New,
                ReferredByCustomerId = sellerCustomerId
            })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await agentClient.PostAsJsonAsync(
            $"{CompanyATenantPrefix}/leads",
            new CreateLeadRequest
            {
                LeadType = LeadTypes.Buyer,
                FirstName = "Invalid",
                LastName = "InactiveRef",
                Email = $"ina.ref.{Guid.NewGuid():N}@test.invalid",
                Status = LeadStatuses.New,
                ReferredByCustomerId = inactiveBuyerId
            })).StatusCode);

        // F5 DB CHECK constraint: CK_Promotions_PerCustomerLimit_Leq_GlobalLimit
        await using var db = CreateTenantADbContext();
        db.Promotions.Add(new Promotion
        {
            PromotionCode = $"PRM-2026-CK{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            Title = "Direct SQL Check Violation",
            Description = "Should fail SQL check constraint.",
            Category = PromotionCategories.SeasonalOffer,
            TargetAudience = PromotionTargetAudiences.AllActiveBuyers,
            StartAtUtc = DateTime.UtcNow.AddHours(-1),
            EndAtUtc = DateTime.UtcNow.AddDays(5),
            Status = PromotionStatuses.Draft,
            GlobalRedemptionLimit = 2,
            PerCustomerRedemptionLimit = 5,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedByUserId = _fixture.SeededData.CompanyAAdmin.UserId
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
