using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CommissionTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private static readonly DateTime UtcClosedAt = new(2026, 11, 25, 14, 30, 0, DateTimeKind.Utc);
    private static readonly DateOnly EarnedDate = new(2026, 11, 25);
    private static readonly DateOnly TodayUtc = new(2026, 11, 28);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = CommissionTests.CompanyId;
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

    private static CommissionRule SampleRule(decimal ratePercent = 3.25m, bool isActive = true) => new()
    {
        CommissionRuleId = 10,
        RuleCode = "CMR-00010",
        Name = "Standard Rate",
        CalculationType = CommissionCalculationTypes.Percentage,
        RatePercent = ratePercent,
        IsActive = isActive,
        CreatedByUserId = AdminUserId,
        CreatedAt = UtcClosedAt
    };

    private static SalesOpportunity WonOpportunity(
        decimal amount = 2_500_000m,
        DateTime? closedAt = null,
        string stage = SalesOpportunityStages.Won,
        bool isActive = true) => new()
    {
        SalesOpportunityId = 50,
        OpportunityCode = "OPP-00050",
        Title = "Won Deal",
        LeadId = 20,
        PropertyId = 30,
        AssignedAgentUserId = Agent1UserId,
        Stage = stage,
        ClosedAt = closedAt ?? UtcClosedAt,
        ClosedAmount = amount,
        IsActive = isActive
    };

    private static Offer AcceptedOffer(decimal amount = 2_500_000m, string status = OfferStatuses.Accepted) => new()
    {
        OfferId = 60,
        SalesOpportunityId = 50,
        OfferAmount = amount,
        Status = status,
        IsActive = true
    };

    [Theory]
    [InlineData(1_000_000, 3.0, 30_000.00)]
    [InlineData(100, 0.005, 0.01)]
    [InlineData(100, 0.015, 0.02)]
    [InlineData(1000, 0.505, 5.05)]
    [InlineData(2_543_210.50, 2.3755, 60_413.97)]
    public void CalculatePercentageCommission_UsesExactDecimalAndAwayFromZeroRounding(
        decimal basis,
        decimal ratePercent,
        decimal expected)
    {
        var actual = CommissionWorkflowRules.CalculatePercentageCommission(basis, ratePercent);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CalculatePercentageCommission_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CommissionWorkflowRules.CalculatePercentageCommission(0m, 2m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CommissionWorkflowRules.CalculatePercentageCommission(100_000m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CommissionWorkflowRules.CalculatePercentageCommission(100_000m, 100.0001m));
    }

    [Fact]
    public void DeriveEarnedDate_PreservesUtcSemanticsWithoutMislabelingLocal()
    {
        var utc = new DateTime(2026, 11, 25, 23, 30, 0, DateTimeKind.Utc);
        Assert.Equal(new DateOnly(2026, 11, 25), CommissionWorkflowRules.DeriveEarnedDate(utc));

        var sqlUnspecifiedUtc = new DateTime(2026, 11, 25, 23, 30, 0, DateTimeKind.Unspecified);
        Assert.Equal(new DateOnly(2026, 11, 25), CommissionWorkflowRules.DeriveEarnedDate(sqlUnspecifiedUtc));

        var localTime = DateTime.SpecifyKind(new DateTime(2026, 11, 26, 2, 0, 0), DateTimeKind.Local);
        Assert.Equal(
            DateOnly.FromDateTime(localTime.ToUniversalTime()),
            CommissionWorkflowRules.DeriveEarnedDate(localTime));
    }

    [Fact]
    public void ValidateCreateRuleInput_EnforcesFourDecimalPrecisionAndBounds()
    {
        var (valid, validErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(
            "Default Brokerage Rate", 3.1234m, "Description", true);
        Assert.NotNull(valid);
        Assert.Empty(validErrors);
        Assert.Equal(3.1234m, valid!.RatePercent);

        var (tooManyDecimals, decErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(
            "Bad Precision", 3.12345m, null, true);
        Assert.Null(tooManyDecimals);
        Assert.True(decErrors.ContainsKey("RatePercent"));

        var (overMax, maxErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(
            "Too High", 101m, null, true);
        Assert.Null(overMax);
        Assert.True(maxErrors.ContainsKey("RatePercent"));

        var (zeroRate, zeroErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(
            "Zero", 0m, null, true);
        Assert.Null(zeroRate);
        Assert.True(zeroErrors.ContainsKey("RatePercent"));
    }

    [Fact]
    public void EvaluateRuleUpdate_LocksRatePercentOnceReferenced_AllowsNameAndDescription()
    {
        var rule = SampleRule(ratePercent: 4.5m);

        var unrefChange = CommissionWorkflowRules.EvaluateRuleUpdate(rule, isReferencedByCommissions: false, 5.0m);
        Assert.True(unrefChange.IsAllowed);

        var refSameRate = CommissionWorkflowRules.EvaluateRuleUpdate(rule, isReferencedByCommissions: true, 4.5m);
        Assert.True(refSameRate.IsAllowed);

        var refOmittedRate = CommissionWorkflowRules.EvaluateRuleUpdate(rule, isReferencedByCommissions: true, null);
        Assert.True(refOmittedRate.IsAllowed);

        var refRateChange = CommissionWorkflowRules.EvaluateRuleUpdate(rule, isReferencedByCommissions: true, 5.0m);
        Assert.False(refRateChange.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, refRateChange.StatusCode);
    }

    [Fact]
    public void EvaluateDealEligibility_ValidatesWonAcceptedOfferActiveRuleAndDuplicates()
    {
        var ok = CommissionWorkflowRules.EvaluateDealEligibility(
            WonOpportunity(), AcceptedOffer(), SampleRule(), hasActiveExistingCommission: false);
        Assert.True(ok.IsAllowed);

        var noRule = CommissionWorkflowRules.EvaluateDealEligibility(
            WonOpportunity(), AcceptedOffer(), null, hasActiveExistingCommission: false);
        Assert.Equal(StatusCodes.Status409Conflict, noRule.StatusCode);

        var dup = CommissionWorkflowRules.EvaluateDealEligibility(
            WonOpportunity(), AcceptedOffer(), SampleRule(), hasActiveExistingCommission: true);
        Assert.Equal(StatusCodes.Status409Conflict, dup.StatusCode);

        var nonWon = CommissionWorkflowRules.EvaluateDealEligibility(
            WonOpportunity(stage: SalesOpportunityStages.Negotiation),
            AcceptedOffer(),
            SampleRule(),
            hasActiveExistingCommission: false);
        Assert.Equal(StatusCodes.Status409Conflict, nonWon.StatusCode);

        var mismatchAmount = CommissionWorkflowRules.EvaluateDealEligibility(
            WonOpportunity(amount: 2_500_000m),
            AcceptedOffer(amount: 2_400_000m),
            SampleRule(),
            hasActiveExistingCommission: false);
        Assert.Equal(StatusCodes.Status409Conflict, mismatchAmount.StatusCode);
    }

    [Fact]
    public void CalculateReadOnlyPaymentContext_HandlesSellerUnconvertedAndBuyerProgressCorrectly()
    {
        var seller = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            LeadTypes.Seller, hasConvertedCustomer: false, acceptedOfferAmount: 1_000_000m, completedPaymentsTotal: 0m);
        Assert.Equal(CommissionDealPaymentProgressStatuses.NotApplicable, seller.ProgressStatus);
        Assert.Equal("N/A (Seller)", seller.DisplayLabel);
        Assert.Null(seller.RemainingBalance);

        var unconvertedBuyer = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            LeadTypes.Buyer, hasConvertedCustomer: false, acceptedOfferAmount: 1_000_000m, completedPaymentsTotal: 0m);
        Assert.Equal(CommissionDealPaymentProgressStatuses.NotApplicable, unconvertedBuyer.ProgressStatus);
        Assert.Equal("N/A (Unconverted)", unconvertedBuyer.DisplayLabel);
        Assert.Null(unconvertedBuyer.RemainingBalance);

        var unpaid = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            LeadTypes.Buyer, hasConvertedCustomer: true, acceptedOfferAmount: 1_000_000m, completedPaymentsTotal: 0m);
        Assert.Equal(CommissionDealPaymentProgressStatuses.Unpaid, unpaid.ProgressStatus);
        Assert.Equal(1_000_000m, unpaid.RemainingBalance);

        var partial = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            LeadTypes.Buyer, hasConvertedCustomer: true, acceptedOfferAmount: 1_000_000m, completedPaymentsTotal: 400_000m);
        Assert.Equal(CommissionDealPaymentProgressStatuses.PartiallyPaid, partial.ProgressStatus);
        Assert.Equal(600_000m, partial.RemainingBalance);

        var paidInFull = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            LeadTypes.Buyer, hasConvertedCustomer: true, acceptedOfferAmount: 1_000_000m, completedPaymentsTotal: 1_000_000m);
        Assert.Equal(CommissionDealPaymentProgressStatuses.PaidInFull, paidInFull.ProgressStatus);
        Assert.Equal(0m, paidInFull.RemainingBalance);
    }

    [Fact]
    public void LifecycleRules_EnforceApproveMarkPaidCancelAndPaidImmutability()
    {
        var pending = new AgentCommission
        {
            AgentCommissionId = 1,
            CommissionCode = "COM-00001",
            CreditedAgentUserId = Agent1UserId,
            Status = AgentCommissionStatuses.Pending,
            EarnedDate = EarnedDate
        };

        // Cannot Mark Paid directly from Pending
        var (_, _, pendingPaidConflict) = CommissionWorkflowRules.EvaluateMarkPaid(
            pending, TodayUtc, CommissionPayoutMethods.BankTransfer, null, utcToday: TodayUtc);
        Assert.NotNull(pendingPaidConflict);
        Assert.Equal(StatusCodes.Status409Conflict, pendingPaidConflict!.StatusCode);

        // Approve Pending -> Approved
        Assert.True(CommissionWorkflowRules.EvaluateApprove(pending).IsAllowed);

        var approved = new AgentCommission
        {
            AgentCommissionId = 1,
            CommissionCode = "COM-00001",
            CreditedAgentUserId = Agent1UserId,
            Status = AgentCommissionStatuses.Approved,
            EarnedDate = EarnedDate
        };

        // Mark Paid requires valid PayoutMethod & defaults PayoutDate to utcToday
        var (_, badMethodErrors, _) = CommissionWorkflowRules.EvaluateMarkPaid(
            approved, null, "Crypto", null, utcToday: TodayUtc);
        Assert.True(badMethodErrors.ContainsKey("PayoutMethod"));

        var (validPayout, payoutErrors, payoutConflict) = CommissionWorkflowRules.EvaluateMarkPaid(
            approved, null, CommissionPayoutMethods.BankTransfer, "TRF-100", utcToday: TodayUtc);
        Assert.Null(payoutConflict);
        Assert.Empty(payoutErrors);
        Assert.Equal(TodayUtc, validPayout!.PayoutDate);
        Assert.Equal(CommissionPayoutMethods.BankTransfer, validPayout.PayoutMethod);

        // Paid is strictly terminal and immutable
        var paid = new AgentCommission
        {
            AgentCommissionId = 1,
            CommissionCode = "COM-00001",
            CreditedAgentUserId = Agent1UserId,
            Status = AgentCommissionStatuses.Paid,
            EarnedDate = EarnedDate
        };
        Assert.Equal(StatusCodes.Status409Conflict, CommissionWorkflowRules.EvaluateApprove(paid).StatusCode);
        var (_, cancelPaidError) = CommissionWorkflowRules.EvaluateCancel(paid, "Mistake");
        Assert.Equal(StatusCodes.Status409Conflict, cancelPaidError!.StatusCode);

        // Cancellation requires mandatory reason on Pending / Approved
        var (_, blankReasonErr) = CommissionWorkflowRules.EvaluateCancel(pending, "   ");
        Assert.Equal(StatusCodes.Status400BadRequest, blankReasonErr!.StatusCode);

        var (cancelReason, okCancelErr) = CommissionWorkflowRules.EvaluateCancel(approved, "Client backed out");
        Assert.Null(okCancelErr);
        Assert.Equal("Client backed out", cancelReason);
    }

    [Fact]
    public void AuthorizationRules_EnforceCompanyIsolationAdminMutationsAndAgentOwnScope()
    {
        var unauth = CommissionWorkflowRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = false }, CompanyId);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauth.StatusCode);

        var crossCompany = CommissionWorkflowRules.AuthorizeCompanyMember(
            AdminUser(OtherCompanyId), CompanyId);
        Assert.Equal(StatusCodes.Status403Forbidden, crossCompany.StatusCode);

        var agentAdminAction = CommissionWorkflowRules.AuthorizeAdminOnly(AgentUser(), CompanyId);
        Assert.Equal(StatusCodes.Status403Forbidden, agentAdminAction.StatusCode);

        // Agent can read active rules but not inactive filter
        Assert.True(CommissionWorkflowRules.EvaluateRuleListAccess(AgentUser(), CompanyId, null).IsAllowed);
        Assert.True(CommissionWorkflowRules.EvaluateRuleListAccess(AgentUser(), CompanyId, true).IsAllowed);
        Assert.Equal(
            StatusCodes.Status403Forbidden,
            CommissionWorkflowRules.EvaluateRuleListAccess(AgentUser(), CompanyId, false).StatusCode);

        // Agent ownership enforcement
        Assert.Equal(
            StatusCodes.Status403Forbidden,
            CommissionWorkflowRules.EvaluateCommissionListAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent2UserId).StatusCode);
        Assert.True(
            CommissionWorkflowRules.EvaluateCommissionListAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent1UserId).IsAllowed);

        var agent2Commission = new AgentCommission { CreditedAgentUserId = Agent2UserId };
        Assert.Equal(
            StatusCodes.Status403Forbidden,
            CommissionWorkflowRules.EvaluateCommissionReadAccess(AgentUser(Agent1UserId), CompanyId, agent2Commission).StatusCode);
        Assert.True(
            CommissionWorkflowRules.EvaluateCommissionReadAccess(AgentUser(Agent1UserId), CompanyId, new AgentCommission { CreditedAgentUserId = Agent1UserId }).IsAllowed);
    }

    [Fact]
    public void TenantDbModel_ConfiguresPrecisionsRestrictFksUniqueIndexesAndCheckConstraints()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelInspectionOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;

        var ruleEntity = designModel.FindEntityType(typeof(CommissionRule));
        Assert.NotNull(ruleEntity);
        Assert.Equal(7, ruleEntity!.FindProperty(nameof(CommissionRule.RatePercent))!.GetPrecision());
        Assert.Equal(4, ruleEntity.FindProperty(nameof(CommissionRule.RatePercent))!.GetScale());
        Assert.Contains(ruleEntity.GetIndexes(), i => i.GetDatabaseName() == "UX_CommissionRules_RuleCode" && i.IsUnique);
        Assert.Contains(ruleEntity.GetIndexes(), i => i.GetDatabaseName() == "UX_CommissionRules_SingleActive" && i.IsUnique);

        var commEntity = designModel.FindEntityType(typeof(AgentCommission));
        Assert.NotNull(commEntity);
        Assert.Equal(7, commEntity!.FindProperty(nameof(AgentCommission.AppliedRatePercent))!.GetPrecision());
        Assert.Equal(4, commEntity.FindProperty(nameof(AgentCommission.AppliedRatePercent))!.GetScale());
        Assert.Equal(18, commEntity.FindProperty(nameof(AgentCommission.BasisAmount))!.GetPrecision());
        Assert.Equal(2, commEntity.FindProperty(nameof(AgentCommission.BasisAmount))!.GetScale());
        Assert.Equal(18, commEntity.FindProperty(nameof(AgentCommission.CommissionAmount))!.GetPrecision());
        Assert.Equal(2, commEntity.FindProperty(nameof(AgentCommission.CommissionAmount))!.GetScale());

        Assert.All(commEntity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        Assert.Contains(commEntity.GetIndexes(), i => i.GetDatabaseName() == "UX_AgentCommissions_CommissionCode" && i.IsUnique);
        Assert.Contains(commEntity.GetIndexes(), i => i.GetDatabaseName() == "UX_AgentCommissions_SalesOpportunity_Active" && i.IsUnique);
        Assert.Contains(commEntity.GetIndexes(), i => i.GetDatabaseName() == "UX_AgentCommissions_IdempotencyKey" && i.IsUnique);
        Assert.Contains(commEntity.GetCheckConstraints(), c => c.Name == "CK_AgentCommissions_StatusAudit");
    }

    [Fact]
    public async Task MapCommissionEndpoints_RegistersAllFourteenRoutesWithCompanyMemberAuth()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<IAuthenticatedUserAccessor>(AdminUser());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IRecordCodeGenerator, RecordCodeGenerator>();
        builder.Services.AddScoped<IAuditLogRecorder>(_ => throw new NotSupportedException("Metadata inspection only."));
        var app = builder.Build();
        try
        {
            app.MapCommissionEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            (string Method, string Route)[] expected =
            [
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules"),
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules/active"),
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules/{ruleId:int}"),
                ("POST", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules"),
                ("PUT", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules/{ruleId:int}"),
                ("PATCH", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commission-rules/{ruleId:int}/status"),
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/eligible-deals"),
                ("POST", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/preview"),
                ("POST", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions"),
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions"),
                ("GET", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/{commissionId:int}"),
                ("PATCH", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/{commissionId:int}/approve"),
                ("PATCH", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/{commissionId:int}/mark-paid"),
                ("PATCH", "/companies/{companyId:int}/databases/{companyDatabaseId:int}/commissions/{commissionId:int}/cancel"),
            ];

            foreach (var (method, route) in expected)
            {
                var endpoint = endpoints.SingleOrDefault(e =>
                    string.Equals(e.RoutePattern.RawText, route, StringComparison.Ordinal) &&
                    (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false));

                Assert.NotNull(endpoint);
                var auth = endpoint!.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
            }
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void EvaluatePreviewConcurrency_RejectsRuleIdOrRatePercentMismatch()
    {
        var active = SampleRule(ratePercent: 3.25m, isActive: true);

        Assert.True(CommissionWorkflowRules.EvaluatePreviewConcurrency(active, null, null).IsAllowed);
        Assert.True(CommissionWorkflowRules.EvaluatePreviewConcurrency(active, active.CommissionRuleId, 3.25m).IsAllowed);

        var wrongRuleId = CommissionWorkflowRules.EvaluatePreviewConcurrency(active, active.CommissionRuleId + 1, 3.25m);
        Assert.False(wrongRuleId.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, wrongRuleId.StatusCode);

        var wrongRate = CommissionWorkflowRules.EvaluatePreviewConcurrency(active, active.CommissionRuleId, 3.50m);
        Assert.False(wrongRate.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, wrongRate.StatusCode);
    }
}
