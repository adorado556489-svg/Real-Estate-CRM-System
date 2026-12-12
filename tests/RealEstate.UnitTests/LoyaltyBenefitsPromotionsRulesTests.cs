using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class LoyaltyBenefitsPromotionsRulesTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";
    private static readonly DateTime UtcNow = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = LoyaltyBenefitsPromotionsRulesTests.CompanyId;
        public string? Email { get; init; } = "user@test.local";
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

    private static StubUserAccessor SuperAdminUser() => new()
    {
        UserId = "superadmin-01",
        CompanyId = null,
        Role = AppRoles.SuperAdmin
    };

    private static LoyaltyTierConfig Tier(string code, int rank, bool isActive = true) => new()
    {
        LoyaltyTierConfigId = rank,
        TierCode = code,
        TierName = code,
        TierRank = rank,
        MinimumCompletedPurchases = rank,
        MinimumVerifiedTransactionValue = rank * 10_000_000m,
        IsActive = isActive
    };

    private static (Customer Customer, Lead Lead) BuyerCustomer(
        int customerId = 10,
        int leadId = 100,
        string agentUserId = Agent1UserId,
        bool customerActive = true,
        bool leadActive = true,
        int? referredByCustomerId = null)
    {
        var lead = new Lead
        {
            LeadId = leadId,
            LeadCode = $"LEAD-2026-{leadId:D6}",
            LeadType = LeadTypes.Buyer,
            FirstName = "Buyer",
            LastName = "Sample",
            AssignedAgentUserId = agentUserId,
            IsActive = leadActive,
            ReferredByCustomerId = referredByCustomerId
        };

        var customer = new Customer
        {
            CustomerId = customerId,
            CustomerCode = $"CUST-2026-{customerId:D6}",
            LeadId = leadId,
            Lead = lead,
            CustomerType = CustomerTypes.Buyer,
            FirstName = "Buyer",
            LastName = "Sample",
            AssignedAgentUserId = agentUserId,
            ConvertedByUserId = agentUserId,
            Status = customerActive ? CustomerStatuses.Active : CustomerStatuses.Inactive
        };

        return (customer, lead);
    }

    private static (Customer Customer, Lead Lead) SellerCustomer(int customerId = 20, int leadId = 200)
    {
        var lead = new Lead
        {
            LeadId = leadId,
            LeadCode = $"LEAD-2026-{leadId:D6}",
            LeadType = LeadTypes.Seller,
            FirstName = "Seller",
            LastName = "Sample",
            AssignedAgentUserId = Agent1UserId,
            IsActive = true
        };

        var customer = new Customer
        {
            CustomerId = customerId,
            CustomerCode = $"CUST-2026-{customerId:D6}",
            LeadId = leadId,
            Lead = lead,
            CustomerType = CustomerTypes.Seller,
            FirstName = "Seller",
            LastName = "Sample",
            AssignedAgentUserId = Agent1UserId,
            ConvertedByUserId = Agent1UserId,
            Status = CustomerStatuses.Active
        };

        return (customer, lead);
    }

    private static LoyaltyTierBenefit Benefit(
        string tierCode = LoyaltyTierCodes.Silver,
        int tierRank = 1,
        bool includeHigherTiers = false,
        string limitType = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer,
        int? maxPerCustomer = null,
        DateTime? validFrom = null,
        DateTime? validUntil = null,
        bool isActive = true)
    {
        var tier = Tier(tierCode, tierRank);
        return new LoyaltyTierBenefit
        {
            LoyaltyTierBenefitId = 1,
            BenefitCode = "BEN-2026-000001",
            LoyaltyTierConfigId = tier.LoyaltyTierConfigId,
            LoyaltyTierConfig = tier,
            Title = "Priority Viewing Slot",
            Description = "Priority scheduling for private property viewings.",
            Category = LoyaltyBenefitCategories.ServicePrivilege,
            IncludeHigherTiers = includeHigherTiers,
            RedemptionLimitType = limitType,
            MaxRedemptionsPerCustomer = maxPerCustomer,
            ValidFromUtc = validFrom,
            ValidUntilUtc = validUntil,
            IsActive = isActive
        };
    }

    private static Promotion ActivePromotion(
        string audience = PromotionTargetAudiences.AllActiveBuyers,
        string? allowedTiersCsv = null,
        string status = PromotionStatuses.Active,
        int? globalLimit = null,
        int? perCustomerLimit = 1,
        int currentCount = 0,
        DateTime? start = null,
        DateTime? end = null) => new()
        {
            PromotionId = 1,
            PromotionCode = "PRM-2026-000001",
            Title = "Q4 Buyer Offer",
            Description = "Complimentary legal consultation for eligible buyers.",
            Category = PromotionCategories.ReturnBuyerOffer,
            TargetAudience = audience,
            AllowedTierCodes = allowedTiersCsv,
            StartAtUtc = start ?? UtcNow.AddDays(-1),
            EndAtUtc = end ?? UtcNow.AddDays(30),
            Status = status,
            GlobalRedemptionLimit = globalLimit,
            PerCustomerRedemptionLimit = perCustomerLimit,
            CurrentRedemptionCount = currentCount
        };

    [Fact]
    public void ValidateCreateBenefit_DefaultsIncludeHigherTiersFalse_AndEnforcesLimitAndDates()
    {
        var (okInput, okErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreateBenefit(
            "gold",
            "  Legal Review Assist ",
            " Complimentary documentation checklist review. ",
            "DocumentationAssistance",
            includeHigherTiers: null,
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
            maxRedemptionsPerCustomer: 3,
            validFromUtc: UtcNow,
            validUntilUtc: UtcNow.AddDays(30),
            isActive: null,
            displayOrder: null);

        Assert.Empty(okErrors);
        Assert.NotNull(okInput);
        Assert.Equal(LoyaltyTierCodes.Gold, okInput!.TierCode);
        Assert.False(okInput.IncludeHigherTiers);
        Assert.True(okInput.IsActive);
        Assert.Equal(3, okInput.MaxRedemptionsPerCustomer);

        // MaxPerCustomer requires positive max
        var (_, missingMaxErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreateBenefit(
            LoyaltyTierCodes.Silver,
            "Title",
            "Description",
            LoyaltyBenefitCategories.ServicePrivilege,
            false,
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
            maxRedemptionsPerCustomer: null,
            null,
            null,
            true,
            0);
        Assert.Contains("MaxRedemptionsPerCustomer", missingMaxErrors.Keys);

        // Contradictory max for Unlimited / OncePerCustomer / OncePerYear
        foreach (var limitType in new[]
        {
            LoyaltyBenefitRedemptionLimitTypes.Unlimited,
            LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer,
            LoyaltyBenefitRedemptionLimitTypes.OncePerYear
        })
        {
            var (_, contradictoryErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreateBenefit(
                LoyaltyTierCodes.Silver,
                "Title",
                "Description",
                LoyaltyBenefitCategories.ServicePrivilege,
                false,
                limitType,
                maxRedemptionsPerCustomer: 2,
                null,
                null,
                true,
                0);
            Assert.Contains("MaxRedemptionsPerCustomer", contradictoryErrors.Keys);
        }

        // Invalid validity window & unknown tier
        var (_, invalidWindowErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreateBenefit(
            "Bronze",
            "Title",
            "Description",
            LoyaltyBenefitCategories.ServicePrivilege,
            false,
            LoyaltyBenefitRedemptionLimitTypes.Unlimited,
            null,
            UtcNow.AddDays(5),
            UtcNow.AddDays(1),
            true,
            -1);
        Assert.Contains("TierCode", invalidWindowErrors.Keys);
        Assert.Contains("ValidityWindow", invalidWindowErrors.Keys);
        Assert.Contains("DisplayOrder", invalidWindowErrors.Keys);
    }

    [Theory]
    [InlineData(LoyaltyTierCodes.Silver, 1, false, LoyaltyTierCodes.Silver, 1, true)]
    [InlineData(LoyaltyTierCodes.Silver, 1, false, LoyaltyTierCodes.Gold, 2, false)]
    [InlineData(LoyaltyTierCodes.Silver, 1, false, LoyaltyTierCodes.Platinum, 3, false)]
    [InlineData(LoyaltyTierCodes.Silver, 1, true, LoyaltyTierCodes.Silver, 1, true)]
    [InlineData(LoyaltyTierCodes.Silver, 1, true, LoyaltyTierCodes.Gold, 2, true)]
    [InlineData(LoyaltyTierCodes.Silver, 1, true, LoyaltyTierCodes.Platinum, 3, true)]
    [InlineData(LoyaltyTierCodes.Gold, 2, true, LoyaltyTierCodes.Silver, 1, false)]
    [InlineData(LoyaltyTierCodes.Gold, 2, true, LoyaltyTierCodes.Platinum, 3, true)]
    [InlineData(LoyaltyTierCodes.Platinum, 3, true, LoyaltyTierCodes.Gold, 2, false)]
    public void EvaluateBenefitEligibility_CumulativeVsExactTierInheritance_FollowsApprovedSemantics(
        string benefitTierCode,
        int benefitTierRank,
        bool includeHigherTiers,
        string customerTierCode,
        int customerTierRank,
        bool expectedEligible)
    {
        var (customer, lead) = BuyerCustomer();
        var customerTier = Tier(customerTierCode, customerTierRank);
        var benefit = Benefit(benefitTierCode, benefitTierRank, includeHigherTiers);

        var outcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            customer,
            lead,
            customerTier,
            hasLoyaltyProfile: true,
            isLoyaltyRecalculationPending: false,
            benefit,
            benefit.LoyaltyTierConfig,
            customerTotalNonVoidedRedemptions: 0,
            customerCurrentYearNonVoidedRedemptions: 0,
            UtcNow);

        Assert.Equal(expectedEligible, outcome.IsEligible);
    }

    [Fact]
    public void EvaluateBenefitEligibility_EnforcesStandardTierBlockPendingRecalcLimitsAndActiveBuyer()
    {
        var (customer, lead) = BuyerCustomer();
        var benefit = Benefit(LoyaltyTierCodes.Silver, 1, includeHigherTiers: true, limitType: LoyaltyBenefitRedemptionLimitTypes.OncePerYear);

        // Standard (null tier) with evaluated profile cannot claim Silver+ benefit
        var standardOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            customer, lead, customerTier: null, hasLoyaltyProfile: true, false, benefit, benefit.LoyaltyTierConfig, 0, 0, UtcNow);
        Assert.False(standardOutcome.IsEligible);

        // Missing profile blocks tier-dependent benefit
        var noProfileOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            customer, lead, Tier(LoyaltyTierCodes.Gold, 2), hasLoyaltyProfile: false, false, benefit, benefit.LoyaltyTierConfig, 0, 0, UtcNow);
        Assert.False(noProfileOutcome.IsEligible);
        Assert.Contains("not been evaluated", noProfileOutcome.IneligibilityReason!, StringComparison.OrdinalIgnoreCase);

        // Pending recalculation blocks tier-dependent benefit
        var pendingOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            customer, lead, Tier(LoyaltyTierCodes.Gold, 2), hasLoyaltyProfile: true, isLoyaltyRecalculationPending: true, benefit, benefit.LoyaltyTierConfig, 0, 0, UtcNow);
        Assert.False(pendingOutcome.IsEligible);
        Assert.Contains("recalculation", pendingOutcome.IneligibilityReason!, StringComparison.OrdinalIgnoreCase);

        // OncePerYear exhausted after 1 current-year redemption
        var exhaustedOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            customer, lead, Tier(LoyaltyTierCodes.Gold, 2), hasLoyaltyProfile: true, false, benefit, benefit.LoyaltyTierConfig, 1, 1, UtcNow);
        Assert.False(exhaustedOutcome.IsEligible);
        Assert.Equal(0, exhaustedOutcome.RemainingCustomerRedemptions);

        // Seller customer blocked
        var (seller, sellerLead) = SellerCustomer();
        var sellerOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            seller, sellerLead, Tier(LoyaltyTierCodes.Gold, 2), hasLoyaltyProfile: true, false, benefit, benefit.LoyaltyTierConfig, 0, 0, UtcNow);
        Assert.False(sellerOutcome.IsEligible);

        // Inactive lead blocked
        var (inactiveLeadCustomer, inactiveLead) = BuyerCustomer(leadActive: false);
        var inactiveLeadOutcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
            inactiveLeadCustomer, inactiveLead, Tier(LoyaltyTierCodes.Gold, 2), hasLoyaltyProfile: true, false, benefit, benefit.LoyaltyTierConfig, 0, 0, UtcNow);
        Assert.False(inactiveLeadOutcome.IsEligible);
    }

    [Fact]
    public void ValidateCreatePromotion_RejectsInvalidAudiencesTierCodesDatesAndStatuses()
    {
        // SpecificLoyaltyTiers rejects empty, duplicate, and unknown tier codes
        var (_, duplicateTiers) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
            "VIP Promo",
            "Details",
            PromotionCategories.LoyaltyExclusive,
            PromotionTargetAudiences.SpecificLoyaltyTiers,
            ["Gold", "gold"],
            UtcNow,
            UtcNow.AddDays(10),
            PromotionStatuses.Draft,
            10,
            1,
            null);
        Assert.Contains("AllowedTierCodes", duplicateTiers.Keys);

        var (_, unknownTiers) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
            "VIP Promo",
            "Details",
            PromotionCategories.LoyaltyExclusive,
            PromotionTargetAudiences.SpecificLoyaltyTiers,
            ["Diamond"],
            UtcNow,
            UtcNow.AddDays(10),
            PromotionStatuses.Draft,
            10,
            1,
            null);
        Assert.Contains("AllowedTierCodes", unknownTiers.Keys);

        // Non-SpecificLoyaltyTiers rejects AllowedTierCodes
        var (_, unexpectedTiers) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
            "All Buyers Promo",
            "Details",
            PromotionCategories.SeasonalOffer,
            PromotionTargetAudiences.AllActiveBuyers,
            ["Silver"],
            UtcNow,
            UtcNow.AddDays(10),
            PromotionStatuses.Paused,
            0,
            -2,
            null);
        Assert.Contains("AllowedTierCodes", unexpectedTiers.Keys);
        Assert.Contains("Status", unexpectedTiers.Keys);
        Assert.Contains("GlobalRedemptionLimit", unexpectedTiers.Keys);
        Assert.Contains("PerCustomerRedemptionLimit", unexpectedTiers.Keys);

        // Valid SpecificLoyaltyTiers canonicalizes rank order
        var (validPromo, validErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
            "Gold & Platinum",
            "Details",
            PromotionCategories.LoyaltyExclusive,
            PromotionTargetAudiences.SpecificLoyaltyTiers,
            ["platinum", "gold"],
            UtcNow.AddDays(1),
            UtcNow.AddDays(15),
            null,
            50,
            2,
            "Terms");
        Assert.Empty(validErrors);
        Assert.Equal("Gold,Platinum", validPromo!.AllowedTierCodesCsv);
        Assert.Equal(PromotionStatuses.Draft, validPromo.Status);
    }

    [Fact]
    public void EvaluatePromotionEligibility_EnforcesAudienceWindowStatusAndLimits()
    {
        var (buyer0, lead0) = BuyerCustomer(referredByCustomerId: null);
        var (referredBuyer, referredLead) = BuyerCustomer(referredByCustomerId: 77);

        // Draft promo with active start/end dates is NOT automatically active
        var draftInWindow = ActivePromotion(status: PromotionStatuses.Draft);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, 0, true, false, draftInWindow, 0, UtcNow).IsEligible);

        // FirstTimeBuyers requires 0 completed purchases AND evaluated loyalty profile
        var firstTimePromo = ActivePromotion(audience: PromotionTargetAudiences.FirstTimeBuyers);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, completedPurchasesCount: 0, hasLoyaltyProfile: false, false, firstTimePromo, 0, UtcNow).IsEligible);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, completedPurchasesCount: 0, hasLoyaltyProfile: true, false, firstTimePromo, 0, UtcNow).IsEligible);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Silver, 1), completedPurchasesCount: 1, hasLoyaltyProfile: true, false, firstTimePromo, 0, UtcNow).IsEligible);

        // RepeatBuyers requires >= 1 completed purchase AND evaluated loyalty profile
        var repeatPromo = ActivePromotion(audience: PromotionTargetAudiences.RepeatBuyers);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Silver, 1), completedPurchasesCount: 1, hasLoyaltyProfile: false, false, repeatPromo, 0, UtcNow).IsEligible);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, completedPurchasesCount: 0, hasLoyaltyProfile: true, false, repeatPromo, 0, UtcNow).IsEligible);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Silver, 1), completedPurchasesCount: 1, hasLoyaltyProfile: true, false, repeatPromo, 0, UtcNow).IsEligible);

        // ReferredBuyers and AllActiveBuyers work even before loyalty profile evaluation
        var allBuyersPromo = ActivePromotion(audience: PromotionTargetAudiences.AllActiveBuyers);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, 0, hasLoyaltyProfile: false, false, allBuyersPromo, 0, UtcNow).IsEligible);

        var referralPromo = ActivePromotion(audience: PromotionTargetAudiences.ReferredBuyers);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, 0, true, false, referralPromo, 0, UtcNow).IsEligible);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            referredBuyer, referredLead, null, 0, hasLoyaltyProfile: false, false, referralPromo, 0, UtcNow).IsEligible);

        // SpecificLoyaltyTiers checks matching canonical tier & blocks during recalculation or missing profile
        var tierPromo = ActivePromotion(audience: PromotionTargetAudiences.SpecificLoyaltyTiers, allowedTiersCsv: "Gold,Platinum");
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Silver, 1), 1, true, false, tierPromo, 0, UtcNow).IsEligible);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Gold, 2), 2, hasLoyaltyProfile: false, false, tierPromo, 0, UtcNow).IsEligible);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Gold, 2), 2, true, false, tierPromo, 0, UtcNow).IsEligible);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, Tier(LoyaltyTierCodes.Gold, 2), 2, true, isLoyaltyRecalculationPending: true, tierPromo, 0, UtcNow).IsEligible);

        // Global & per-customer limits
        var cappedPromo = ActivePromotion(globalLimit: 5, perCustomerLimit: 2, currentCount: 5);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, 0, true, false, cappedPromo, customerNonVoidedRedemptions: 0, UtcNow).IsEligible);

        var perCustCapped = ActivePromotion(globalLimit: 5, perCustomerLimit: 1, currentCount: 2);
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
            buyer0, lead0, null, 0, true, false, perCustCapped, customerNonVoidedRedemptions: 1, UtcNow).IsEligible);
    }

    [Fact]
    public void RedemptionStatusAndVoidTransitions_PreventFulfilledOrDoubleVoiding()
    {
        // Recorded -> Fulfilled allowed
        var fulfillRecorded = LoyaltyBenefitsPromotionsRules.ValidateRedemptionFulfillTransition(
            CustomerBenefitRedemptionStatuses.Recorded,
            out bool replayFulfilled);
        Assert.True(fulfillRecorded.IsAllowed);
        Assert.False(replayFulfilled);

        // Fulfilled -> Fulfilled is idempotent
        var fulfillReplay = LoyaltyBenefitsPromotionsRules.ValidateRedemptionFulfillTransition(
            CustomerBenefitRedemptionStatuses.Fulfilled,
            out bool replay2);
        Assert.True(fulfillReplay.IsAllowed);
        Assert.True(replay2);

        // Voided -> Fulfilled rejected
        var fulfillVoided = LoyaltyBenefitsPromotionsRules.ValidateRedemptionFulfillTransition(
            CustomerBenefitRedemptionStatuses.Voided,
            out _);
        Assert.False(fulfillVoided.IsAllowed);
        Assert.Equal(409, fulfillVoided.StatusCode);

        // Recorded -> Voided allowed
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidateRedemptionVoidTransition(CustomerBenefitRedemptionStatuses.Recorded).IsAllowed);

        // Fulfilled -> Voided strictly rejected with explanation
        var voidFulfilled = LoyaltyBenefitsPromotionsRules.ValidateRedemptionVoidTransition(CustomerBenefitRedemptionStatuses.Fulfilled);
        Assert.False(voidFulfilled.IsAllowed);
        Assert.Equal(409, voidFulfilled.StatusCode);
        Assert.Contains("delivered", voidFulfilled.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        // Voided -> Voided rejected so counters are never decremented twice
        var doubleVoid = LoyaltyBenefitsPromotionsRules.ValidateRedemptionVoidTransition(CustomerBenefitRedemptionStatuses.Voided);
        Assert.False(doubleVoid.IsAllowed);
        Assert.Equal(409, doubleVoid.StatusCode);
    }

    [Fact]
    public void PromotionLifecycleAndGlobalLimitGuardrails_EnforceStateMachine()
    {
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Draft, PromotionStatuses.Active, out _).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Active, PromotionStatuses.Paused, out _).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Paused, PromotionStatuses.Active, out _).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Active, PromotionStatuses.Ended, out _).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Ended, PromotionStatuses.Archived, out _).IsAllowed);

        // Disallowed jumps
        Assert.False(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Draft, PromotionStatuses.Paused, out _).IsAllowed);
        Assert.False(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Archived, PromotionStatuses.Active, out _).IsAllowed);
        Assert.False(LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(PromotionStatuses.Ended, PromotionStatuses.Active, out _).IsAllowed);

        // Global limit update below CurrentRedemptionCount rejected
        var limitConflict = LoyaltyBenefitsPromotionsRules.ValidatePromotionGlobalLimitUpdate(currentRedemptionCount: 4, requestedGlobalLimit: 3);
        Assert.False(limitConflict.IsAllowed);
        Assert.Equal(409, limitConflict.StatusCode);
    }

    [Fact]
    public void AuthorizationAndTenantIsolation_BlockSuperAdminOtherCompanyOtherAgentAndAgentAdminActions()
    {
        var (customer, _) = BuyerCustomer(agentUserId: Agent1UserId);
        var lead = customer.Lead;

        // SuperAdmin blocked
        var superAdminAccess = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(SuperAdminUser(), CompanyId);
        Assert.False(superAdminAccess.IsAllowed);
        Assert.Equal(401, superAdminAccess.StatusCode);

        // Cross-tenant access blocked
        var crossTenant = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(AdminUser(OtherCompanyId), CompanyId);
        Assert.False(crossTenant.IsAllowed);
        Assert.Equal(403, crossTenant.StatusCode);

        // Agent cannot invoke Admin-only operations (benefits/promotions/void)
        var agentAdmin = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(AgentUser(Agent1UserId), CompanyId);
        Assert.False(agentAdmin.IsAllowed);
        Assert.Equal(403, agentAdmin.StatusCode);

        // Agent cannot access another Agent's customer
        var wrongAgentCustomer = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
            AgentUser(Agent2UserId), CompanyId, customer, lead.AssignedAgentUserId);
        Assert.False(wrongAgentCustomer.IsAllowed);
        Assert.Equal(403, wrongAgentCustomer.StatusCode);

        // Canonical owning agent & Admin allowed
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
            AgentUser(Agent1UserId), CompanyId, customer, lead.AssignedAgentUserId).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
            AdminUser(), CompanyId, customer, lead.AssignedAgentUserId).IsAllowed);

        // Agent cannot edit referral on another Agent's lead; Admin can
        Assert.False(LoyaltyBenefitsPromotionsRules.EvaluateLeadReferralAccess(AgentUser(Agent2UserId), CompanyId, lead).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluateLeadReferralAccess(AgentUser(Agent1UserId), CompanyId, lead).IsAllowed);
        Assert.True(LoyaltyBenefitsPromotionsRules.EvaluateLeadReferralAccess(AdminUser(), CompanyId, lead).IsAllowed);
    }

    [Fact]
    public void ReferralValidation_RejectsSelfReferralSellerInactiveReferrerAndOrphanNotes()
    {
        // Orphan notes without referrer ID rejected
        var (_, noteErrors) = LoyaltyBenefitsPromotionsRules.ValidateReferralInput(null, "Met at open house");
        Assert.Contains("ReferralNotes", noteErrors.Keys);

        var (buyerReferrer, _) = BuyerCustomer(customerId: 10, leadId: 100);
        var (sellerReferrer, _) = SellerCustomer(customerId: 20, leadId: 200);
        var (inactiveReferrer, _) = BuyerCustomer(customerId: 30, leadId: 300, customerActive: false);

        // Self-referral (target LeadId == referrer.LeadId) rejected with 409
        var selfRef = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(targetLeadId: 100, buyerReferrer);
        Assert.False(selfRef.IsAllowed);
        Assert.Equal(409, selfRef.StatusCode);

        // Seller customer rejected
        var sellerRef = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(targetLeadId: 999, sellerReferrer);
        Assert.False(sellerRef.IsAllowed);
        Assert.Equal(400, sellerRef.StatusCode);

        // Inactive buyer customer rejected
        var inactiveRef = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(targetLeadId: 999, inactiveReferrer);
        Assert.False(inactiveRef.IsAllowed);
        Assert.Equal(409, inactiveRef.StatusCode);

        // Distinct active Buyer Customer allowed
        Assert.True(LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(targetLeadId: 999, buyerReferrer).IsAllowed);
    }

    [Fact]
    public void AuditDefectFixes_OverallStateLimitOrderingAndHighContentionConfig_Verified()
    {
        var (buyer, lead) = BuyerCustomer();
        Assert.Equal(
            LoyaltyBenefitsPromotionsRules.OfferOverallStates.ProfileNotEvaluated,
            LoyaltyBenefitsPromotionsRules.ResolveOverallEligibilityState(buyer, lead, hasLoyaltyProfile: false, isRecalculationPending: false));
        Assert.Equal(
            LoyaltyBenefitsPromotionsRules.OfferOverallStates.PendingRecalculation,
            LoyaltyBenefitsPromotionsRules.ResolveOverallEligibilityState(buyer, lead, hasLoyaltyProfile: false, isRecalculationPending: true));
        Assert.Equal(
            LoyaltyBenefitsPromotionsRules.OfferOverallStates.Eligible,
            LoyaltyBenefitsPromotionsRules.ResolveOverallEligibilityState(buyer, lead, hasLoyaltyProfile: true, isRecalculationPending: false));

        // F5: PerCustomerRedemptionLimit cannot exceed GlobalRedemptionLimit
        var (_, limitErrors) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
            "Cap Check",
            "Details",
            PromotionCategories.SeasonalOffer,
            PromotionTargetAudiences.AllActiveBuyers,
            null,
            UtcNow,
            UtcNow.AddDays(5),
            PromotionStatuses.Draft,
            globalRedemptionLimit: 3,
            perCustomerRedemptionLimit: 4,
            null);
        Assert.Contains("PerCustomerRedemptionLimit", limitErrors.Keys);

        // F3: CatalogTransactionConfig must enable full high-contention retry and conflict handling
        var cfg = RealEstate.api.Endpoints.LoyaltyBenefitsAndPromotionsEndpoints.CatalogTransactionConfig;
        Assert.True(cfg.IncludeSqlLockTimeout);
        Assert.True(cfg.IncludeRecordCodeLockConflicts);
        Assert.True(cfg.WalkFullExceptionChainForDeadlock);
        Assert.True(cfg.CatchDbUpdateConcurrencyException);
        Assert.True(cfg.CatchConstraintConflict);
        Assert.True(cfg.WalkFullExceptionChainForConstraintConflict);
    }

    [Theory]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.Eligible, false, true)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.Eligible, true, true)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.ProfileNotEvaluated, true, true)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.ProfileNotEvaluated, false, false)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.PendingRecalculation, true, true)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.PendingRecalculation, false, false)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.InactiveCustomer, true, false)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.InactiveCustomer, false, false)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.NotApplicable, true, false)]
    [InlineData(LoyaltyBenefitsPromotionsRules.OfferOverallStates.NotApplicable, false, false)]
    public void ResolveCanEvaluateOrRedeem_AlignsWithActualOfferAvailability(
        string overallState,
        bool hasAnyEligibleOffer,
        bool expectedCanEvaluateOrRedeem)
    {
        Assert.Equal(
            expectedCanEvaluateOrRedeem,
            LoyaltyBenefitsPromotionsRules.ResolveCanEvaluateOrRedeem(overallState, hasAnyEligibleOffer));
    }
}
