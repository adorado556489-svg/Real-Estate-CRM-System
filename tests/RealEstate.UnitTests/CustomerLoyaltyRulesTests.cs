using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerLoyaltyRulesTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private static readonly DateTime UtcNow = new(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly PaidDate = new(2026, 12, 10);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = CustomerLoyaltyRulesTests.CompanyId;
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

    private static IReadOnlyList<LoyaltyTierConfig> CreateDefaultTiers(
        decimal silverMin = 10_000_000m,
        int silverCount = 1,
        decimal goldMin = 20_000_000m,
        int goldCount = 2,
        decimal platinumMin = 30_000_000m,
        int platinumCount = 3,
        bool silverActive = true,
        bool goldActive = true,
        bool platinumActive = true) =>
    [
        new LoyaltyTierConfig
        {
            LoyaltyTierConfigId = 1,
            TierCode = LoyaltyTierCodes.Silver,
            TierName = "Silver",
            TierRank = 1,
            MinimumCompletedPurchases = silverCount,
            MinimumVerifiedTransactionValue = silverMin,
            IsActive = silverActive,
            CreatedAt = UtcNow
        },
        new LoyaltyTierConfig
        {
            LoyaltyTierConfigId = 2,
            TierCode = LoyaltyTierCodes.Gold,
            TierName = "Gold",
            TierRank = 2,
            MinimumCompletedPurchases = goldCount,
            MinimumVerifiedTransactionValue = goldMin,
            IsActive = goldActive,
            CreatedAt = UtcNow
        },
        new LoyaltyTierConfig
        {
            LoyaltyTierConfigId = 3,
            TierCode = LoyaltyTierCodes.Platinum,
            TierName = "Platinum",
            TierRank = 3,
            MinimumCompletedPurchases = platinumCount,
            MinimumVerifiedTransactionValue = platinumMin,
            IsActive = platinumActive,
            CreatedAt = UtcNow
        }
    ];

    private static (Lead Lead, Customer Customer) CreateCustomer(
        int customerId = 10,
        int leadId = 100,
        string customerType = CustomerTypes.Buyer,
        string leadType = LeadTypes.Buyer,
        string customerStatus = CustomerStatuses.Active,
        bool leadIsActive = true,
        string assignedAgentUserId = Agent1UserId)
    {
        var lead = new Lead
        {
            LeadId = leadId,
            LeadCode = $"LD-{leadId:D4}",
            LeadType = leadType,
            IsActive = leadIsActive,
            AssignedAgentUserId = assignedAgentUserId
        };

        var customer = new Customer
        {
            CustomerId = customerId,
            LeadId = leadId,
            CustomerCode = $"CUST-{customerId:D4}",
            CustomerType = customerType,
            Status = customerStatus,
            FirstName = "Test",
            LastName = "Buyer",
            AssignedAgentUserId = assignedAgentUserId,
            Lead = lead
        };

        return (lead, customer);
    }

    private static CustomerLoyaltyRules.QualifyingDealCandidate WonDeal(
        int opportunityId,
        int leadId = 100,
        int offerId = 1,
        decimal offerAmount = 10_000_000m,
        decimal? closedAmount = null,
        bool opportunityActive = true,
        string stage = SalesOpportunityStages.Won,
        DateTime? closedAt = null,
        bool offerActive = true,
        string offerStatus = OfferStatuses.Accepted) =>
        new(
            SalesOpportunityId: opportunityId,
            LeadId: leadId,
            OpportunityIsActive: opportunityActive,
            OpportunityStage: stage,
            ClosedAt: closedAt ?? UtcNow,
            ClosedAmount: closedAmount ?? offerAmount,
            AcceptedOfferId: offerId,
            OfferIsActive: offerActive,
            OfferStatus: offerStatus,
            OfferAmount: offerAmount);

    private static CustomerPayment CompletedPayment(
        int paymentId,
        int customerId,
        int opportunityId,
        int offerId,
        decimal amount,
        string status = CustomerPaymentStatuses.Completed,
        string paymentType = CustomerPaymentTypes.Installment) =>
        new()
        {
            CustomerPaymentId = paymentId,
            PaymentCode = $"PAY-{paymentId:D5}",
            CustomerId = customerId,
            SalesOpportunityId = opportunityId,
            OfferId = offerId,
            Amount = amount,
            Status = status,
            PaymentType = paymentType,
            PaymentDate = PaidDate,
            PaymentMethod = CustomerPaymentMethods.BankTransfer
        };

    [Fact]
    public void DefaultTierSpecs_MatchApprovedCalibratedThresholds()
    {
        Assert.Equal(3, CustomerLoyaltyRules.DefaultTierSpecs.Count);

        var silver = CustomerLoyaltyRules.DefaultTierSpecs[0];
        Assert.Equal(LoyaltyTierCodes.Silver, silver.TierCode);
        Assert.Equal(1, silver.TierRank);
        Assert.Equal(1, silver.MinimumCompletedPurchases);
        Assert.Equal(10_000_000m, silver.MinimumVerifiedTransactionValue);

        var gold = CustomerLoyaltyRules.DefaultTierSpecs[1];
        Assert.Equal(LoyaltyTierCodes.Gold, gold.TierCode);
        Assert.Equal(2, gold.TierRank);
        Assert.Equal(2, gold.MinimumCompletedPurchases);
        Assert.Equal(20_000_000m, gold.MinimumVerifiedTransactionValue);

        var platinum = CustomerLoyaltyRules.DefaultTierSpecs[2];
        Assert.Equal(LoyaltyTierCodes.Platinum, platinum.TierCode);
        Assert.Equal(3, platinum.TierRank);
        Assert.Equal(3, platinum.MinimumCompletedPurchases);
        Assert.Equal(30_000_000m, platinum.MinimumVerifiedTransactionValue);
    }

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(1, 9_999_999.99, null)]
    [InlineData(1, 10_000_000, LoyaltyTierCodes.Silver)]
    [InlineData(1, 35_000_000, LoyaltyTierCodes.Silver)] // High value alone with 1 deal stays Silver (AND logic)
    [InlineData(2, 19_999_999.99, LoyaltyTierCodes.Silver)]
    [InlineData(3, 18_000_000, LoyaltyTierCodes.Silver)] // Count alone without PHP 20M stays Silver (AND logic)
    [InlineData(2, 20_000_000, LoyaltyTierCodes.Gold)]
    [InlineData(2, 50_000_000, LoyaltyTierCodes.Gold)] // Count=2 cannot reach Platinum even at PHP 50M
    [InlineData(3, 29_999_999.99, LoyaltyTierCodes.Gold)]
    [InlineData(3, 30_000_000, LoyaltyTierCodes.Platinum)]
    public void ResolveHighestQualifyingTier_EnforcesStrictAndLogicAcrossBoundaries(
        int purchaseCount,
        decimal cumulativeValue,
        string? expectedTierCode)
    {
        var tiers = CreateDefaultTiers();
        var tier = CustomerLoyaltyRules.ResolveHighestQualifyingTier(purchaseCount, cumulativeValue, tiers);
        Assert.Equal(expectedTierCode, tier?.TierCode);
    }

    [Fact]
    public void EvaluateCustomerPurchaseMetrics_ExcludesPartialAndDownpaymentOnlyDeals()
    {
        var (lead, customer) = CreateCustomer();
        var deals = new[]
        {
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 15_000_000m),
            WonDeal(opportunityId: 2, offerId: 12, offerAmount: 12_000_000m)
        };
        var payments = new[]
        {
            // Deal 1 has only a large downpayment (14M of 15M) -> NOT PaidInFull
            CompletedPayment(1, customer.CustomerId, 1, 11, 14_000_000m, paymentType: CustomerPaymentTypes.DownPayment),
            // Deal 2 has only reservation fee -> NOT PaidInFull
            CompletedPayment(2, customer.CustomerId, 2, 12, 250_000m, paymentType: CustomerPaymentTypes.ReservationFee)
        };

        var metrics = CustomerLoyaltyRules.EvaluateCustomerPurchaseMetrics(customer, lead, deals, payments);

        Assert.Equal(LoyaltyEligibilityStatuses.Eligible, metrics.EligibilityStatus);
        Assert.True(metrics.CanRedeemBenefits);
        Assert.Equal(0, metrics.CompletedPurchasesCount);
        Assert.Equal(0m, metrics.VerifiedTransactionValue);
        Assert.Empty(metrics.QualifyingOpportunityIds);
    }

    [Fact]
    public void EvaluateCustomerPurchaseMetrics_CountsMultiPaymentSingleOpportunityOnceAndAccumulatesMultipleDeals()
    {
        var (lead, customer) = CreateCustomer();
        var deals = new[]
        {
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 12_000_000m),
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 12_000_000m), // Duplicate candidate guard
            WonDeal(opportunityId: 2, offerId: 12, offerAmount: 10_000_000m),
            WonDeal(opportunityId: 3, offerId: 13, offerAmount: 9_000_000m)
        };
        var payments = new[]
        {
            // 3 installment payments for opportunity 1 totaling exactly 12,000,000 -> ONE purchase
            CompletedPayment(1, customer.CustomerId, 1, 11, 2_000_000m, paymentType: CustomerPaymentTypes.ReservationFee),
            CompletedPayment(2, customer.CustomerId, 1, 11, 4_000_000m, paymentType: CustomerPaymentTypes.DownPayment),
            CompletedPayment(3, customer.CustomerId, 1, 11, 6_000_000m, paymentType: CustomerPaymentTypes.ClosingBalance),
            // Voided duplicate attempt on opp 1 must not distort total
            CompletedPayment(4, customer.CustomerId, 1, 11, 6_000_000m, status: CustomerPaymentStatuses.Voided),
            // 2 payments for opportunity 2 totaling 10,000,000 -> SECOND purchase
            CompletedPayment(5, customer.CustomerId, 2, 12, 3_000_000m),
            CompletedPayment(6, customer.CustomerId, 2, 12, 7_000_000m),
            // 1 full payment for opportunity 3 totaling 9,000,000 -> THIRD purchase
            CompletedPayment(7, customer.CustomerId, 3, 13, 9_000_000m, paymentType: CustomerPaymentTypes.FullPayment)
        };

        var tiers = CreateDefaultTiers();
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);
        var transition = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer,
            lead,
            existingProfile: null,
            tiers,
            tiersById,
            deals,
            payments,
            UtcNow);

        Assert.Equal(LoyaltyEligibilityStatuses.Eligible, transition.EligibilityStatus);
        Assert.True(transition.CanRedeemBenefits);
        Assert.Equal(3, transition.CompletedPurchasesCount);
        Assert.Equal(31_000_000m, transition.VerifiedTransactionValue);
        Assert.Equal(LoyaltyTierCodes.Standard, transition.FromTierCode);
        Assert.Equal(LoyaltyTierCodes.Platinum, transition.ToTierCode);
        Assert.Equal(3, transition.TargetTierConfigId);
        Assert.True(transition.ShouldRecordHistory);
        Assert.True(transition.ProfileChanged);
        Assert.Equal(UtcNow, transition.QualifiedAt);
    }

    [Fact]
    public void EvaluateCustomerPurchaseMetrics_ExcludesCancelledLostArchivedMismatchedAndUnacceptedDeals()
    {
        var (lead, customer) = CreateCustomer();
        var deals = new[]
        {
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 10_000_000m, stage: SalesOpportunityStages.Cancelled),
            WonDeal(opportunityId: 2, offerId: 12, offerAmount: 10_000_000m, stage: SalesOpportunityStages.Lost),
            WonDeal(opportunityId: 3, offerId: 13, offerAmount: 10_000_000m, opportunityActive: false),
            WonDeal(opportunityId: 4, offerId: 14, offerAmount: 10_000_000m, closedAmount: 9_500_000m), // Mismatch
            WonDeal(opportunityId: 5, offerId: 15, offerAmount: 10_000_000m, offerActive: false),
            WonDeal(opportunityId: 6, offerId: 16, offerAmount: 10_000_000m, offerStatus: OfferStatuses.Submitted),
            WonDeal(opportunityId: 7, offerId: 17, offerAmount: 0m, closedAmount: 0m)
        };
        var payments = Enumerable.Range(1, 7)
            .Select(i => CompletedPayment(i, customer.CustomerId, i, 10 + i, 10_000_000m))
            .ToArray();

        var metrics = CustomerLoyaltyRules.EvaluateCustomerPurchaseMetrics(customer, lead, deals, payments);

        Assert.Equal(0, metrics.CompletedPurchasesCount);
        Assert.Equal(0m, metrics.VerifiedTransactionValue);
    }

    [Fact]
    public void EvaluateProfileTransition_DowngradesAutomaticallyAndRecordsHistoryAfterRefundOrVoid()
    {
        var (lead, customer) = CreateCustomer();
        var tiers = CreateDefaultTiers();
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);
        var goldTier = tiers[1];

        var existingProfile = new CustomerLoyaltyProfile
        {
            CustomerLoyaltyProfileId = 5,
            CustomerId = customer.CustomerId,
            CurrentTierConfigId = goldTier.LoyaltyTierConfigId,
            CurrentTierConfig = goldTier,
            CompletedPurchasesCount = 2,
            VerifiedTransactionValue = 22_000_000m,
            QualifiedAt = UtcNow.AddDays(-10),
            LastEvaluatedAt = UtcNow.AddDays(-10),
            CreatedAt = UtcNow.AddDays(-10)
        };

        var deals = new[]
        {
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 12_000_000m),
            WonDeal(opportunityId: 2, offerId: 12, offerAmount: 10_000_000m)
        };
        var refundPayments = new[]
        {
            CompletedPayment(1, customer.CustomerId, 1, 11, 12_000_000m),
            // Deal 2 was refunded -> no longer PaidInFull
            CompletedPayment(2, customer.CustomerId, 2, 12, 10_000_000m, status: CustomerPaymentStatuses.Refunded)
        };

        var downgradeToSilver = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, existingProfile, tiers, tiersById, deals, refundPayments, UtcNow);

        Assert.Equal(LoyaltyTierCodes.Gold, downgradeToSilver.FromTierCode);
        Assert.Equal(LoyaltyTierCodes.Silver, downgradeToSilver.ToTierCode);
        Assert.Equal(1, downgradeToSilver.TargetTierConfigId);
        Assert.Equal(1, downgradeToSilver.CompletedPurchasesCount);
        Assert.Equal(12_000_000m, downgradeToSilver.VerifiedTransactionValue);
        Assert.True(downgradeToSilver.ShouldRecordHistory);
        Assert.True(downgradeToSilver.ProfileChanged);
        Assert.Equal(UtcNow, downgradeToSilver.QualifiedAt);

        // Voiding deal 1 as well downgrades Silver -> Standard
        var silverProfile = new CustomerLoyaltyProfile
        {
            CustomerLoyaltyProfileId = 5,
            CustomerId = customer.CustomerId,
            CurrentTierConfigId = tiers[0].LoyaltyTierConfigId,
            CurrentTierConfig = tiers[0],
            CompletedPurchasesCount = 1,
            VerifiedTransactionValue = 12_000_000m,
            QualifiedAt = UtcNow,
            LastEvaluatedAt = UtcNow,
            CreatedAt = UtcNow
        };
        var voidAllPayments = new[]
        {
            CompletedPayment(1, customer.CustomerId, 1, 11, 12_000_000m, status: CustomerPaymentStatuses.Voided)
        };

        var downgradeToStandard = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, silverProfile, tiers, tiersById, deals, voidAllPayments, UtcNow.AddHours(1));

        Assert.Equal(LoyaltyTierCodes.Silver, downgradeToStandard.FromTierCode);
        Assert.Equal(LoyaltyTierCodes.Standard, downgradeToStandard.ToTierCode);
        Assert.Null(downgradeToStandard.TargetTierConfigId);
        Assert.Null(downgradeToStandard.QualifiedAt);
        Assert.Equal(0, downgradeToStandard.CompletedPurchasesCount);
        Assert.Equal(0m, downgradeToStandard.VerifiedTransactionValue);
        Assert.True(downgradeToStandard.ShouldRecordHistory);
        Assert.True(downgradeToStandard.ProfileChanged);
    }

    [Fact]
    public void EvaluateProfileTransition_IsIdempotentAndSkipsUnchangedWritesAndSellerDummyRows()
    {
        var (lead, customer) = CreateCustomer();
        var tiers = CreateDefaultTiers();
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);
        var silverTier = tiers[0];
        var priorQualified = UtcNow.AddDays(-5);

        var existingProfile = new CustomerLoyaltyProfile
        {
            CustomerLoyaltyProfileId = 1,
            CustomerId = customer.CustomerId,
            CurrentTierConfigId = silverTier.LoyaltyTierConfigId,
            CurrentTierConfig = silverTier,
            CompletedPurchasesCount = 1,
            VerifiedTransactionValue = 12_000_000m,
            QualifiedAt = priorQualified,
            LastEvaluatedAt = priorQualified,
            CreatedAt = priorQualified
        };

        var deals = new[] { WonDeal(opportunityId: 1, offerId: 11, offerAmount: 12_000_000m) };
        var payments = new[] { CompletedPayment(1, customer.CustomerId, 1, 11, 12_000_000m) };

        var repeat = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, existingProfile, tiers, tiersById, deals, payments, UtcNow);

        Assert.Equal(LoyaltyTierCodes.Silver, repeat.FromTierCode);
        Assert.Equal(LoyaltyTierCodes.Silver, repeat.ToTierCode);
        Assert.Equal(priorQualified, repeat.QualifiedAt);
        Assert.False(repeat.ShouldRecordHistory);
        Assert.False(repeat.ProfileChanged); // M2: no unnecessary write on unchanged active profile

        // Initial 0-purchase Buyer creates profile as Standard without spurious Standard -> Standard history
        var zeroDealsTransition = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, existingProfile: null, tiers, tiersById,
            Array.Empty<CustomerLoyaltyRules.QualifyingDealCandidate>(),
            Array.Empty<CustomerPayment>(),
            UtcNow);
        Assert.Equal(LoyaltyTierCodes.Standard, zeroDealsTransition.ToTierCode);
        Assert.False(zeroDealsTransition.ShouldRecordHistory);
        Assert.True(zeroDealsTransition.ProfileChanged);

        // Seller with no existing profile produces ProfileChanged = false so no dummy Seller row is persisted
        var (sellerLead, sellerCustomer) = CreateCustomer(customerId: 99, leadId: 999, customerType: CustomerTypes.Seller, leadType: LeadTypes.Seller);
        var sellerNoProfile = CustomerLoyaltyRules.EvaluateProfileTransition(
            sellerCustomer, sellerLead, existingProfile: null, tiers, tiersById, deals, payments, UtcNow);
        Assert.Equal(LoyaltyEligibilityStatuses.NotApplicable, sellerNoProfile.EligibilityStatus);
        Assert.False(sellerNoProfile.ProfileChanged);
        Assert.False(sellerNoProfile.ShouldRecordHistory);
    }

    [Fact]
    public void EvaluateProfileTransition_InactiveCustomerRetainsHistoryComputesMissingProfileAndReactivatesCleanly()
    {
        var (lead, customer) = CreateCustomer(customerStatus: CustomerStatuses.Inactive);
        var tiers = CreateDefaultTiers();
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);
        var goldTier = tiers[1];
        var qualifiedAt = UtcNow.AddDays(-20);

        var existingProfile = new CustomerLoyaltyProfile
        {
            CustomerLoyaltyProfileId = 2,
            CustomerId = customer.CustomerId,
            CurrentTierConfigId = goldTier.LoyaltyTierConfigId,
            CurrentTierConfig = goldTier,
            CompletedPurchasesCount = 2,
            VerifiedTransactionValue = 25_000_000m,
            QualifiedAt = qualifiedAt,
            LastEvaluatedAt = qualifiedAt,
            CreatedAt = qualifiedAt
        };

        var result = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer,
            lead,
            existingProfile,
            tiers,
            tiersById,
            Array.Empty<CustomerLoyaltyRules.QualifyingDealCandidate>(),
            Array.Empty<CustomerPayment>(),
            UtcNow);

        Assert.Equal(LoyaltyEligibilityStatuses.Inactive, result.EligibilityStatus);
        Assert.False(result.CanRedeemBenefits);
        Assert.Equal(goldTier.LoyaltyTierConfigId, result.TargetTierConfigId);
        Assert.Equal(LoyaltyTierCodes.Gold, result.ToTierCode);
        Assert.Equal(2, result.CompletedPurchasesCount);
        Assert.Equal(25_000_000m, result.VerifiedTransactionValue);
        Assert.Equal(qualifiedAt, result.QualifiedAt);
        Assert.False(result.ShouldRecordHistory);
        Assert.False(result.ProfileChanged);

        // Inactive buyer WITHOUT a pre-existing profile still initializes historical verified metrics accurately
        var (archivedLead, inactiveCustomerNoProfile) = CreateCustomer(leadIsActive: false);
        var deals = new[] { WonDeal(opportunityId: 1, offerId: 11, offerAmount: 12_000_000m) };
        var payments = new[] { CompletedPayment(1, inactiveCustomerNoProfile.CustomerId, 1, 11, 12_000_000m) };

        var inactiveInitial = CustomerLoyaltyRules.EvaluateProfileTransition(
            inactiveCustomerNoProfile, archivedLead, existingProfile: null, tiers, tiersById, deals, payments, UtcNow);
        Assert.Equal(LoyaltyEligibilityStatuses.Inactive, inactiveInitial.EligibilityStatus);
        Assert.False(inactiveInitial.CanRedeemBenefits);
        Assert.Equal(LoyaltyTierCodes.Silver, inactiveInitial.ToTierCode);
        Assert.Equal(1, inactiveInitial.CompletedPurchasesCount);
        Assert.Equal(12_000_000m, inactiveInitial.VerifiedTransactionValue);
        Assert.True(inactiveInitial.ProfileChanged);

        // Reactivating the lead restores full Eligible status and benefit redemption
        archivedLead.IsActive = true;
        var reactivatedProfile = new CustomerLoyaltyProfile
        {
            CustomerLoyaltyProfileId = 3,
            CustomerId = inactiveCustomerNoProfile.CustomerId,
            CurrentTierConfigId = tiers[0].LoyaltyTierConfigId,
            CurrentTierConfig = tiers[0],
            CompletedPurchasesCount = 1,
            VerifiedTransactionValue = 12_000_000m,
            QualifiedAt = UtcNow,
            LastEvaluatedAt = UtcNow,
            CreatedAt = UtcNow
        };
        var reactivated = CustomerLoyaltyRules.EvaluateProfileTransition(
            inactiveCustomerNoProfile, archivedLead, reactivatedProfile, tiers, tiersById, deals, payments, UtcNow.AddHours(2));
        Assert.Equal(LoyaltyEligibilityStatuses.Eligible, reactivated.EligibilityStatus);
        Assert.True(reactivated.CanRedeemBenefits);
        Assert.Equal(LoyaltyTierCodes.Silver, reactivated.ToTierCode);
        Assert.False(reactivated.ShouldRecordHistory);
    }

    [Fact]
    public void EvaluateProfileTransition_SellerCustomerReturnsNotApplicable()
    {
        var (sellerLead, sellerCustomer) = CreateCustomer(
            customerType: CustomerTypes.Seller,
            leadType: LeadTypes.Seller);
        var tiers = CreateDefaultTiers();
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);

        var deals = new[] { WonDeal(opportunityId: 1, offerId: 11, offerAmount: 50_000_000m) };
        var payments = new[] { CompletedPayment(1, sellerCustomer.CustomerId, 1, 11, 50_000_000m) };

        var result = CustomerLoyaltyRules.EvaluateProfileTransition(
            sellerCustomer, sellerLead, existingProfile: null, tiers, tiersById, deals, payments, UtcNow);

        Assert.Equal(LoyaltyEligibilityStatuses.NotApplicable, result.EligibilityStatus);
        Assert.False(result.CanRedeemBenefits);
        Assert.Null(result.TargetTierConfigId);
        Assert.Equal(LoyaltyTierCodes.NotApplicable, result.ToTierCode);
        Assert.Equal(0, result.CompletedPurchasesCount);
        Assert.Equal(0m, result.VerifiedTransactionValue);
        Assert.Null(result.QualifiedAt);
        Assert.False(result.ShouldRecordHistory);
        Assert.False(result.ProfileChanged);
    }

    [Fact]
    public void TenantSpecificTierConfigurations_EvaluateIndependentlyAndSkipInactiveTiers()
    {
        var (lead, customer) = CreateCustomer();
        var deals = new[]
        {
            WonDeal(opportunityId: 1, offerId: 11, offerAmount: 10_000_000m),
            WonDeal(opportunityId: 2, offerId: 12, offerAmount: 15_000_000m)
        };
        var payments = new[]
        {
            CompletedPayment(1, customer.CustomerId, 1, 11, 10_000_000m),
            CompletedPayment(2, customer.CustomerId, 2, 12, 15_000_000m)
        };

        var tenantATiers = CreateDefaultTiers(silverMin: 8_000_000m, goldMin: 20_000_000m, platinumMin: 30_000_000m);
        var tenantBTiers = CreateDefaultTiers(silverMin: 15_000_000m, goldMin: 30_000_000m, platinumMin: 45_000_000m);

        var tenantATier = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, null, tenantATiers, tenantATiers.ToDictionary(t => t.LoyaltyTierConfigId), deals, payments, UtcNow);
        var tenantBTier = CustomerLoyaltyRules.EvaluateProfileTransition(
            customer, lead, null, tenantBTiers, tenantBTiers.ToDictionary(t => t.LoyaltyTierConfigId), deals, payments, UtcNow);

        Assert.Equal(LoyaltyTierCodes.Gold, tenantATier.ToTierCode);
        Assert.Equal(LoyaltyTierCodes.Silver, tenantBTier.ToTierCode);

        // Inactive Gold tier should fall back cleanly to Silver
        var inactiveGoldTiers = CreateDefaultTiers(goldActive: false);
        var fallbackTier = CustomerLoyaltyRules.ResolveHighestQualifyingTier(2, 25_000_000m, inactiveGoldTiers);
        Assert.Equal(LoyaltyTierCodes.Silver, fallbackTier?.TierCode);
    }

    [Fact]
    public void ValidateTierUpdate_EnforcesValidationAndMonotonicProgression()
    {
        var tiers = CreateDefaultTiers();

        var (valid, errors, conflict) = CustomerLoyaltyRules.ValidateTierUpdate(
            "gold", "Gold Preferred", 2, 25_000_000m, true, tiers);
        Assert.NotNull(valid);
        Assert.Empty(errors);
        Assert.Null(conflict);
        Assert.Equal(LoyaltyTierCodes.Gold, valid!.TierCode);

        // Non-configurable / invalid tier code
        var (_, _, badCode) = CustomerLoyaltyRules.ValidateTierUpdate(
            LoyaltyTierCodes.Standard, "Standard", 1, 0m, true, tiers);
        Assert.Equal(StatusCodes.Status400BadRequest, badCode?.StatusCode);

        // Field validation errors
        var (_, fieldErrors, _) = CustomerLoyaltyRules.ValidateTierUpdate(
            LoyaltyTierCodes.Silver, " ", 0, 10.123m, true, tiers);
        Assert.Contains("TierName", fieldErrors.Keys);
        Assert.Contains("MinimumCompletedPurchases", fieldErrors.Keys);
        Assert.Contains("MinimumVerifiedTransactionValue", fieldErrors.Keys);

        // Non-monotonic conflict: Gold equal to Silver or exceeding Platinum
        var (_, _, equalToLower) = CustomerLoyaltyRules.ValidateTierUpdate(
            LoyaltyTierCodes.Gold, "Gold", 1, 10_000_000m, true, tiers);
        Assert.Equal(StatusCodes.Status409Conflict, equalToLower?.StatusCode);

        var (_, _, aboveUpper) = CustomerLoyaltyRules.ValidateTierUpdate(
            LoyaltyTierCodes.Gold, "Gold", 4, 35_000_000m, true, tiers);
        Assert.Equal(StatusCodes.Status409Conflict, aboveUpper?.StatusCode);
    }

    [Fact]
    public void CanonicalAgentOwnership_UsesLeadAssignmentAfterReassignmentEvenWithStaleCustomerField()
    {
        var (lead, customer) = CreateCustomer(assignedAgentUserId: Agent1UserId);
        // Lead is reassigned to Agent2, leaving stale Agent1 on Customer.AssignedAgentUserId
        lead.AssignedAgentUserId = Agent2UserId;

        Assert.Equal(Agent2UserId, CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(customer, lead));
        Assert.False(CustomerLoyaltyRules.MatchesCanonicalAgentFilter(customer, lead, Agent1UserId));
        Assert.True(CustomerLoyaltyRules.MatchesCanonicalAgentFilter(customer, lead, Agent2UserId));

        // Falls back to Customer.AssignedAgentUserId only when Lead assignment is absent
        lead.AssignedAgentUserId = " ";
        Assert.Equal(Agent1UserId, CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(customer, lead));
        Assert.True(CustomerLoyaltyRules.MatchesCanonicalAgentFilter(customer, lead, Agent1UserId));
    }

    [Fact]
    public void DurableOutboxCoalescing_AndErrorSanitization_PreventDuplicatesAndSecretLeaks()
    {
        Assert.Equal("Customer:42", CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, 42, null));
        Assert.Equal("Lead:17", CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Lead, null, 17));
        Assert.Equal("TenantAll", CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.TenantAll, null, null));

        var (first, isNewFirst) = CustomerLoyaltyRules.ApplyEnqueuedRequest(
            existingOpen: null,
            LoyaltyRecalculationScopes.Customer,
            customerId: 42,
            leadId: null,
            LoyaltyTriggerSources.PaymentCompleted,
            "PAY-00001",
            Agent1UserId,
            "First payment",
            UtcNow);

        Assert.True(isNewFirst);
        Assert.Equal("Customer:42", first.DedupKey);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, first.Status);
        Assert.Equal(0, first.AttemptCount);

        // Simulate failure then repeated enqueue event -> coalesces into single open record
        first.Status = LoyaltyRecalculationRequestStatuses.Failed;
        first.AttemptCount = 1;
        first.LastError = "Transient SQL error";

        var (coalesced, isNewSecond) = CustomerLoyaltyRules.ApplyEnqueuedRequest(
            existingOpen: first,
            LoyaltyRecalculationScopes.Customer,
            customerId: 42,
            leadId: null,
            LoyaltyTriggerSources.OfferAccepted,
            "OFF-00009",
            Agent1UserId,
            "Follow-up event",
            UtcNow.AddMinutes(5));

        Assert.False(isNewSecond);
        Assert.Same(first, coalesced);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, coalesced.Status);
        Assert.Equal(LoyaltyTriggerSources.OfferAccepted, coalesced.TriggerSource);
        Assert.Null(coalesced.LastError);
        Assert.Equal(1, coalesced.AttemptCount);

        // Sensitive exception messages and emails are sanitized before persisting LastError
        string[] secretPayloads =
        [
            "Server=localhost;User ID=sa;Password=SuperSecret!;ConnectionString",
            "Server=db.example;UID=admin;Pwd=MyPass123!;Data Source=db.example",
            "Authorization failed: Bearer eyJhbGciOi.token.sig",
            "Blob error AccountKey=abc== SharedAccessSignature=sv=2022 Secret=xyz Token=tok",
            "Failure processing customer john.doe@example.com record"
        ];

        foreach (var payload in secretPayloads)
        {
            var sanitized = CustomerLoyaltyRules.SanitizeRecalculationError(new InvalidOperationException(payload));
            Assert.Contains("protected system or connection error", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SuperSecret", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("MyPass123", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("eyJhbGciOi", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("john.doe@example.com", sanitized, StringComparison.OrdinalIgnoreCase);
        }

        var longEx = new InvalidOperationException(new string('X', 700));
        Assert.True(CustomerLoyaltyRules.SanitizeRecalculationError(longEx).Length <= 500);
    }

    [Fact]
    public async Task PostCommitWrappers_HandleExceptionsAndCancellationWithoutFailingCommittedTransactions()
    {
        // Post-commit business safety wrapper must not throw on failure or client cancellation;
        // production ExecuteTierUpdatePostCommitAsync paths are covered in CustomerLoyaltyOutboxConcurrencyTests.
        bool canceledSafely = await CustomerLoyaltyEvaluationService.ProcessPostCommitSafelyAsync(
            () => throw new OperationCanceledException("Simulated client disconnect"),
            "Customer",
            requestId: 88,
            CompanyId,
            companyDatabaseId: 1,
            NullLogger.Instance);
        Assert.False(canceledSafely);

        bool succeededSafely = await CustomerLoyaltyEvaluationService.ProcessPostCommitSafelyAsync(
            () => Task.FromResult(true),
            "Customer",
            requestId: 89,
            CompanyId,
            companyDatabaseId: 1,
            NullLogger.Instance);
        Assert.True(succeededSafely);
    }

    [Fact]
    public void FindNextHigherTier_AndDirectoryQueryValidation_WorkAsExpected()
    {
        var tiers = CreateDefaultTiers();

        Assert.Equal(LoyaltyTierCodes.Silver, CustomerLoyaltyRules.FindNextHigherTier(null, tiers, true)?.TierCode);
        Assert.Equal(LoyaltyTierCodes.Gold, CustomerLoyaltyRules.FindNextHigherTier(tiers[0], tiers, true)?.TierCode);
        Assert.Equal(LoyaltyTierCodes.Platinum, CustomerLoyaltyRules.FindNextHigherTier(tiers[1], tiers, true)?.TierCode);
        Assert.Null(CustomerLoyaltyRules.FindNextHigherTier(tiers[2], tiers, true));
        Assert.Null(CustomerLoyaltyRules.FindNextHigherTier(tiers[0], tiers, canRedeemBenefits: false));

        var (okQuery, okErrors) = CustomerLoyaltyRules.ValidateDirectoryQuery(null, null, " santos ", "gold", "eligible", null);
        Assert.Empty(okErrors);
        Assert.NotNull(okQuery);
        Assert.Equal(1, okQuery!.Page);
        Assert.Equal(25, okQuery.PageSize);
        Assert.Equal("santos", okQuery.Search);
        Assert.Equal(LoyaltyTierCodes.Gold, okQuery.TierCode);
        Assert.Equal(LoyaltyEligibilityStatuses.Eligible, okQuery.EligibilityStatus);

        var (badQuery, badErrors) = CustomerLoyaltyRules.ValidateDirectoryQuery(0, 500, null, "Diamond", "Unknown", null);
        Assert.Null(badQuery);
        Assert.Contains("page", badErrors.Keys);
        Assert.Contains("pageSize", badErrors.Keys);
        Assert.Contains("tierCode", badErrors.Keys);
        Assert.Contains("eligibilityStatus", badErrors.Keys);
    }

    [Fact]
    public void AuthorizationAndCompanyIsolationGuards_EnforceRoleAndOwnershipRules()
    {
        Assert.Equal(StatusCodes.Status401Unauthorized, CustomerLoyaltyRules.AuthorizeCompanyMember(null, CompanyId).StatusCode);

        var superAdmin = new StubUserAccessor { UserId = "sa-1", CompanyId = null, Role = AppRoles.SuperAdmin };
        Assert.Equal(StatusCodes.Status401Unauthorized, CustomerLoyaltyRules.AuthorizeCompanyMember(superAdmin, CompanyId).StatusCode);

        Assert.Equal(StatusCodes.Status403Forbidden, CustomerLoyaltyRules.AuthorizeCompanyMember(AdminUser(OtherCompanyId), CompanyId).StatusCode);
        Assert.True(CustomerLoyaltyRules.AuthorizeCompanyMember(AgentUser(), CompanyId).IsAllowed);

        Assert.Equal(StatusCodes.Status403Forbidden, CustomerLoyaltyRules.AuthorizeAdminOnly(AgentUser(), CompanyId).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, CustomerLoyaltyRules.AuthorizeAdminOnly(AdminUser(OtherCompanyId), CompanyId).StatusCode);
        Assert.True(CustomerLoyaltyRules.AuthorizeAdminOnly(AdminUser(), CompanyId).IsAllowed);

        Assert.Equal(StatusCodes.Status403Forbidden, CustomerLoyaltyRules.EvaluateDirectoryAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent2UserId).StatusCode);
        Assert.True(CustomerLoyaltyRules.EvaluateDirectoryAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent1UserId).IsAllowed);
        Assert.True(CustomerLoyaltyRules.EvaluateDirectoryAgentFilter(AdminUser(), CompanyId, Agent2UserId).IsAllowed);

        var (lead, customer) = CreateCustomer(assignedAgentUserId: Agent2UserId);
        Assert.Equal(StatusCodes.Status404NotFound, CustomerLoyaltyRules.EvaluateCustomerLoyaltyReadAccess(AdminUser(), CompanyId, null).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, CustomerLoyaltyRules.EvaluateCustomerLoyaltyReadAccess(AgentUser(Agent1UserId), CompanyId, customer, lead.AssignedAgentUserId).StatusCode);
        Assert.True(CustomerLoyaltyRules.EvaluateCustomerLoyaltyReadAccess(AgentUser(Agent2UserId), CompanyId, customer, lead.AssignedAgentUserId).IsAllowed);
        Assert.True(CustomerLoyaltyRules.EvaluateCustomerLoyaltyReadAccess(AdminUser(), CompanyId, customer, lead.AssignedAgentUserId).IsAllowed);
    }

    [Fact]
    public void LoyaltyTransactionConfig_UsesSerializableIsolationAndWalksFullChainForUniqueConflicts()
    {
        var config = CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig;
        Assert.Equal(IsolationLevel.Serializable, config.IsolationLevel);
        Assert.True(config.MaxRetries >= 3);
        Assert.NotNull(config.CustomTransientConflictPredicate);

        Assert.True(config.CustomTransientConflictPredicate!(
            new DbUpdateException("conflict", new Exception("Cannot insert duplicate key row in object 'dbo.CustomerLoyaltyProfiles' with unique index 'UX_CustomerLoyaltyProfiles_CustomerId'."))));
        Assert.True(config.CustomTransientConflictPredicate!(
            new DbUpdateException("conflict", new Exception("Violation of UNIQUE KEY constraint 'UX_LoyaltyTierConfigs_TierCode'."))));
        Assert.True(config.CustomTransientConflictPredicate!(
            new DbUpdateException("conflict", new Exception("Violation of UNIQUE KEY constraint 'UX_LoyaltyTierConfigs_TierRank'."))));
        Assert.True(config.CustomTransientConflictPredicate!(
            new InvalidOperationException("Outer wrapper",
                new DbUpdateException("Middle",
                    new Exception("Cannot insert duplicate key row with unique index 'UX_LoyaltyRecalculationRequests_ActiveDedupKey'.")))));
        Assert.False(config.CustomTransientConflictPredicate!(
            new DbUpdateException("other", new Exception("Foreign key violation"))));
    }
}
