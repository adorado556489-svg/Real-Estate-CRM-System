using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerPaymentTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private static readonly DateTime UtcNow = new(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly TodayUtc = new(2026, 11, 27);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = CustomerPaymentTests.CompanyId;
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

    private static (Lead Lead, Customer Customer, SalesOpportunity Opportunity, Offer Offer) BuildEligibleDeal(
        string agentUserId = Agent1UserId,
        decimal offerAmount = 1_000_000m,
        string customerStatus = CustomerStatuses.Active,
        string customerType = CustomerTypes.Buyer,
        bool leadIsActive = true,
        string oppStage = SalesOpportunityStages.Won,
        bool oppIsActive = true,
        string offerStatus = OfferStatuses.Accepted,
        bool offerIsActive = true,
        int leadId = 10,
        int customerId = 20,
        int oppId = 30,
        int offerId = 40)
    {
        var lead = new Lead
        {
            LeadId = leadId,
            LeadCode = $"LEAD-{leadId:D3}",
            LeadType = customerType,
            FirstName = "Marco",
            LastName = "Reyes",
            Email = "marco@test.invalid",
            Status = LeadStatuses.Qualified,
            AssignedAgentUserId = agentUserId,
            IsActive = leadIsActive,
            CreatedAt = UtcNow.AddDays(-10)
        };

        var customer = new Customer
        {
            CustomerId = customerId,
            CustomerCode = $"CUST-{leadId:D5}",
            LeadId = leadId,
            Lead = lead,
            CustomerType = customerType,
            FirstName = lead.FirstName,
            LastName = lead.LastName,
            Email = lead.Email,
            AssignedAgentUserId = agentUserId,
            ConvertedByUserId = agentUserId,
            ConvertedAt = UtcNow.AddDays(-5),
            Status = customerStatus,
            CreatedAt = UtcNow.AddDays(-5)
        };

        var opp = new SalesOpportunity
        {
            SalesOpportunityId = oppId,
            OpportunityCode = $"OPP-{oppId:D3}",
            Title = "Unit 12B Purchase",
            LeadId = leadId,
            Lead = lead,
            PropertyId = 500,
            AssignedAgentUserId = agentUserId,
            AssignedAt = UtcNow.AddDays(-9),
            Stage = oppStage,
            StageChangedAt = UtcNow.AddDays(-2),
            ClosedAt = oppStage == SalesOpportunityStages.Won ? UtcNow.AddDays(-2) : null,
            ClosedAmount = oppStage == SalesOpportunityStages.Won ? offerAmount : null,
            IsActive = oppIsActive,
            CreatedAt = UtcNow.AddDays(-9)
        };

        var offer = new Offer
        {
            OfferId = offerId,
            SalesOpportunityId = oppId,
            SalesOpportunity = opp,
            OfferAmount = offerAmount,
            Status = offerStatus,
            SubmittedAt = UtcNow.AddDays(-3),
            RespondedAt = offerStatus == OfferStatuses.Accepted ? UtcNow.AddDays(-2) : null,
            IsActive = offerIsActive,
            CreatedAt = UtcNow.AddDays(-3)
        };

        return (lead, customer, opp, offer);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-500.50)]
    public void ValidateRecordInput_RejectsNonPositiveAmount(decimal badAmount)
    {
        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            1, 1, 1, badAmount, TodayUtc, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.BankTransfer,
            null, null, null, utcToday: TodayUtc);

        Assert.Null(input);
        Assert.True(errors.ContainsKey("Amount"));
    }

    [Fact]
    public void ValidateRecordInput_RejectsAmountWithMoreThanTwoDecimalPlaces()
    {
        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            1, 1, 1, 100.123m, TodayUtc, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.BankTransfer,
            null, null, null, utcToday: TodayUtc);

        Assert.Null(input);
        Assert.True(errors.ContainsKey("Amount"));
    }

    [Theory]
    [InlineData(null, "Cash")]
    [InlineData("UnknownType", "Cash")]
    [InlineData("DownPayment", null)]
    [InlineData("DownPayment", "Crypto")]
    [InlineData("DownPayment", "FinancingDisbursement")]
    public void ValidateRecordInput_RejectsInvalidPaymentTypeOrMethod(string? badType, string? badMethod)
    {
        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            1, 1, 1, 1000m, TodayUtc, badType, badMethod,
            null, null, null, utcToday: TodayUtc);

        Assert.Null(input);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void PaymentTypeAndMethodEnums_MatchApprovedDesignValues()
    {
        Assert.Equal(
            [
                "ReservationFee",
                "EarnestMoney",
                "DownPayment",
                "Installment",
                "ClosingBalance",
                "FullPayment",
                "FinancingDisbursement",
                "Other"
            ],
            CustomerPaymentTypes.All);

        Assert.Equal(
            [
                "Cash",
                "BankTransfer",
                "Check",
                "CreditCard",
                "OnlinePayment",
                "Other"
            ],
            CustomerPaymentMethods.All);

        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            10, 20, 30, 125_000m, TodayUtc,
            CustomerPaymentTypes.FinancingDisbursement,
            CustomerPaymentMethods.Other,
            "FIN-001", null, null, utcToday: TodayUtc);

        Assert.Empty(errors);
        Assert.NotNull(input);
        Assert.Equal(CustomerPaymentTypes.FinancingDisbursement, input!.PaymentType);
        Assert.Equal(CustomerPaymentMethods.Other, input.PaymentMethod);
    }

    [Fact]
    public void ValidateRecordInput_RejectsFuturePaymentDate()
    {
        var futureDate = TodayUtc.AddDays(1);
        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            1, 1, 1, 1000m, futureDate, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.Cash,
            null, null, null, utcToday: TodayUtc);

        Assert.Null(input);
        Assert.True(errors.ContainsKey("PaymentDate"));
    }

    [Fact]
    public void ValidateRecordInput_NormalizesCaseAndTrimsOptionalFields()
    {
        var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
            10, 20, 30, 50000m, TodayUtc, " downpayment ", " banktransfer ",
            " OR-12345 ", " idem-01 ", " Initial tranche ", utcToday: TodayUtc);

        Assert.Empty(errors);
        Assert.NotNull(input);
        Assert.Equal(CustomerPaymentTypes.DownPayment, input!.PaymentType);
        Assert.Equal(CustomerPaymentMethods.BankTransfer, input.PaymentMethod);
        Assert.Equal("OR-12345", input.ReferenceNumber);
        Assert.Equal("idem-01", input.IdempotencyKey);
        Assert.Equal("Initial tranche", input.Notes);
    }

    [Fact]
    public void EvaluateRecordingEligibility_AllowsAdminAndOwningAgentOnEligibleDeal()
    {
        var (lead, customer, opp, offer) = BuildEligibleDeal();

        var adminDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, customer, lead, opp, lead, true, offer, 0m, 250_000m);
        var agentDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AgentUser(Agent1UserId), CompanyId, customer, lead, opp, lead, true, offer, 0m, 250_000m);

        Assert.True(adminDecision.IsAllowed);
        Assert.True(agentDecision.IsAllowed);
    }

    [Fact]
    public void EvaluateRecordingEligibility_RejectsInactiveOrSellerCustomer()
    {
        var (inactiveLead, inactiveCustomer, opp1, offer1) = BuildEligibleDeal(customerStatus: CustomerStatuses.Inactive);
        var inactiveDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, inactiveCustomer, inactiveLead, opp1, inactiveLead, true, offer1, 0m, 1000m);

        Assert.False(inactiveDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, inactiveDecision.StatusCode);

        var (sellerLead, sellerCustomer, opp2, offer2) = BuildEligibleDeal(customerType: CustomerTypes.Seller);
        var sellerDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, sellerCustomer, sellerLead, opp2, sellerLead, true, offer2, 0m, 1000m);

        Assert.False(sellerDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, sellerDecision.StatusCode);
    }

    [Fact]
    public void EvaluateRecordingEligibility_RejectsUnconvertedLeadBeforeCustomerMissing404()
    {
        var (lead, _, opp, offer) = BuildEligibleDeal();

        var decision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AgentUser(Agent1UserId), CompanyId,
            customer: null, customerLead: null,
            opportunity: opp, opportunityLead: lead,
            opportunityLeadHasCustomer: false,
            offer: offer, currentCompletedTotal: 0m, requestedAmount: 1000m);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decision.StatusCode);
    }

    [Fact]
    public void EvaluateRecordingEligibility_RejectsNonWonOpportunityAndNonAcceptedOffer()
    {
        var (lead1, cust1, openOpp, offer1) = BuildEligibleDeal(oppStage: SalesOpportunityStages.Negotiation);
        var oppDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, cust1, lead1, openOpp, lead1, true, offer1, 0m, 1000m);

        Assert.False(oppDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, oppDecision.StatusCode);

        var (lead2, cust2, wonOpp, submittedOffer) = BuildEligibleDeal(offerStatus: OfferStatuses.Submitted);
        var offerDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, cust2, lead2, wonOpp, lead2, true, submittedOffer, 0m, 1000m);

        Assert.False(offerDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, offerDecision.StatusCode);
    }

    [Fact]
    public void EvaluateRecordingEligibility_RejectsMismatchedLeadOrOpportunityRelationships()
    {
        var (lead, customer, opp, offer) = BuildEligibleDeal();
        var otherLead = new Lead
        {
            LeadId = 999,
            LeadCode = "LEAD-999",
            LeadType = LeadTypes.Buyer,
            FirstName = "Other",
            LastName = "Lead",
            Status = LeadStatuses.Qualified,
            AssignedAgentUserId = Agent1UserId,
            IsActive = true
        };
        opp.LeadId = 999;
        opp.Lead = otherLead;

        var mismatchLeadDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, customer, lead, opp, otherLead, true, offer, 0m, 1000m);

        Assert.False(mismatchLeadDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, mismatchLeadDecision.StatusCode);

        opp.LeadId = lead.LeadId;
        opp.Lead = lead;
        offer.SalesOpportunityId = 888;

        var mismatchOfferDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, customer, lead, opp, lead, true, offer, 0m, 1000m);

        Assert.False(mismatchOfferDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, mismatchOfferDecision.StatusCode);
    }

    [Fact]
    public void EvaluateRecordingEligibility_EnforcesAgentOwnershipBeforeLifecycleOrExistenceChecks()
    {
        var (lead, customer, openOpp, offer) = BuildEligibleDeal(
            agentUserId: Agent1UserId,
            oppStage: SalesOpportunityStages.Prospecting);

        var decision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AgentUser(Agent2UserId), CompanyId, customer, lead, openOpp, lead, false, offer, 0m, 1000m);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
    }

    [Fact]
    public void BalanceCalculations_SupportPartialFullOverpaymentAndExcludeReversedPayments()
    {
        var (lead, customer, opp, offer) = BuildEligibleDeal(offerAmount: 1_000_000m);

        var unpaid = CustomerPaymentRules.CalculateBalanceSummary(offer.OfferAmount, []);
        Assert.Equal(DealPaymentProgressStatuses.Unpaid, unpaid.PaymentProgressStatus);
        Assert.Equal(0m, unpaid.TotalCompletedAmount);
        Assert.Equal(1_000_000m, unpaid.RemainingBalance);

        var payments = new List<CustomerPayment>
        {
            new() { Amount = 300_000m, Status = CustomerPaymentStatuses.Completed },
            new() { Amount = 250_000m, Status = CustomerPaymentStatuses.Voided },
            new() { Amount = 150_000m, Status = CustomerPaymentStatuses.Refunded },
            new() { Amount = 200_000m, Status = CustomerPaymentStatuses.Completed },
        };

        var partial = CustomerPaymentRules.CalculateBalanceSummary(offer.OfferAmount, payments);
        Assert.Equal(DealPaymentProgressStatuses.PartiallyPaid, partial.PaymentProgressStatus);
        Assert.Equal(500_000m, partial.TotalCompletedAmount);
        Assert.Equal(500_000m, partial.RemainingBalance);
        Assert.Equal(2, partial.CompletedPaymentCount);
        Assert.Equal(4, partial.TotalPaymentCount);

        var overpayDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, customer, lead, opp, lead, true, offer, partial.TotalCompletedAmount, 500_000.01m);
        Assert.False(overpayDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, overpayDecision.StatusCode);

        var exactFinalDecision = CustomerPaymentRules.EvaluateRecordingEligibility(
            AdminUser(), CompanyId, customer, lead, opp, lead, true, offer, partial.TotalCompletedAmount, 500_000m);
        Assert.True(exactFinalDecision.IsAllowed);

        payments.Add(new CustomerPayment { Amount = 500_000m, Status = CustomerPaymentStatuses.Completed });
        var full = CustomerPaymentRules.CalculateBalanceSummary(offer.OfferAmount, payments);
        Assert.Equal(DealPaymentProgressStatuses.PaidInFull, full.PaymentProgressStatus);
        Assert.Equal(1_000_000m, full.TotalCompletedAmount);
        Assert.Equal(0m, full.RemainingBalance);
    }

    [Fact]
    public void ClassifyUniqueConstraintConflict_DistinguishesCodeIdempotencyAndCompletedReference()
    {
        Assert.Equal(
            CustomerPaymentRules.UniqueConstraintConflictKind.DuplicatePaymentCode,
            CustomerPaymentRules.ClassifyUniqueConstraintConflict("Cannot insert duplicate key row in object 'dbo.CustomerPayments' with unique index 'UX_CustomerPayments_PaymentCode'."));

        Assert.Equal(
            CustomerPaymentRules.UniqueConstraintConflictKind.DuplicateIdempotencyKey,
            CustomerPaymentRules.ClassifyUniqueConstraintConflict("Cannot insert duplicate key row with unique index 'UX_CustomerPayments_IdempotencyKey'."));

        Assert.Equal(
            CustomerPaymentRules.UniqueConstraintConflictKind.DuplicateCompletedReference,
            CustomerPaymentRules.ClassifyUniqueConstraintConflict("Cannot insert duplicate key row with unique index 'UX_CustomerPayments_Method_Reference_Completed'."));
    }

    [Fact]
    public void PaymentCodeGeneration_FormatsBaseCodeAndHandlesCollisions()
    {
        Assert.Equal("PAY-00001", CustomerPaymentRules.BuildBasePaymentCode(1));
        Assert.Equal("PAY-00042", CustomerPaymentRules.BuildBasePaymentCode(42));

        var collisionFree = CustomerPaymentRules.GenerateUniquePaymentCode(
            1,
            code => string.Equals(code, "PAY-00001", StringComparison.Ordinal),
            () => "AB12CD");

        Assert.Equal("PAY-00001-AB12CD", collisionFree);
    }

    [Fact]
    public void ReversalValidation_AllowsAdminWithReason_BlocksAgentBlankReasonAndRepeatedReversal()
    {
        var payment = new CustomerPayment
        {
            CustomerPaymentId = 1,
            PaymentCode = "PAY-00001",
            Status = CustomerPaymentStatuses.Completed,
            AssignedAgentUserId = Agent1UserId,
            RecordedByUserId = Agent1UserId
        };

        var agentVoid = CustomerPaymentRules.EvaluateReversal(
            AgentUser(), CompanyId, payment, CustomerPaymentStatuses.Voided, "Mistake");
        Assert.False(agentVoid.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, agentVoid.StatusCode);

        var blankReason = CustomerPaymentRules.EvaluateReversal(
            AdminUser(), CompanyId, payment, CustomerPaymentStatuses.Voided, "   ");
        Assert.False(blankReason.IsAllowed);
        Assert.Equal(StatusCodes.Status400BadRequest, blankReason.StatusCode);

        var validVoid = CustomerPaymentRules.EvaluateReversal(
            AdminUser(), CompanyId, payment, CustomerPaymentStatuses.Voided, "Check bounced");
        Assert.True(validVoid.IsAllowed);

        CustomerPaymentRules.ApplyReversal(payment, CustomerPaymentStatuses.Voided, "Check bounced", AdminUserId, UtcNow);
        Assert.Equal(CustomerPaymentStatuses.Voided, payment.Status);
        Assert.Equal("Check bounced", payment.StatusReason);
        Assert.Equal(AdminUserId, payment.ReversedByUserId);
        Assert.Equal(UtcNow, payment.ReversedAt);

        var repeatRefund = CustomerPaymentRules.EvaluateReversal(
            AdminUser(), CompanyId, payment, CustomerPaymentStatuses.Refunded, "Second attempt");
        Assert.False(repeatRefund.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, repeatRefund.StatusCode);
    }

    [Fact]
    public void ReadAccessAndReassignmentSync_EnforceCanonicalLeadOwnership()
    {
        var (lead, customer, _, _) = BuildEligibleDeal(agentUserId: Agent2UserId);
        var payment = new CustomerPayment
        {
            CustomerPaymentId = 7,
            PaymentCode = "PAY-00007",
            Customer = customer,
            AssignedAgentUserId = Agent1UserId // Stale copy on payment must yield to Lead owner
        };

        var oldAgentDecision = CustomerPaymentRules.EvaluatePaymentReadAccess(
            AgentUser(Agent1UserId), CompanyId, payment, lead.AssignedAgentUserId);
        Assert.False(oldAgentDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, oldAgentDecision.StatusCode);

        var newAgentDecision = CustomerPaymentRules.EvaluatePaymentReadAccess(
            AgentUser(Agent2UserId), CompanyId, payment, lead.AssignedAgentUserId);
        Assert.True(newAgentDecision.IsAllowed);

        var crossCompanyDecision = CustomerPaymentRules.AuthorizeCompanyMember(
            AdminUser(OtherCompanyId), CompanyId);
        Assert.False(crossCompanyDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, crossCompanyDecision.StatusCode);
    }

    [Fact]
    public void EfModel_ConfiguresCustomerPaymentConstraintsForeignKeysAndIndexes()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelInspectionOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;
        var entity = designModel.FindEntityType(typeof(CustomerPayment));
        Assert.NotNull(entity);

        foreach (var fk in entity!.GetForeignKeys())
        {
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
        }

        var indexNames = entity.GetIndexes().Select(i => i.GetDatabaseName()).ToList();
        Assert.Contains("UX_CustomerPayments_PaymentCode", indexNames);
        Assert.Contains("UX_CustomerPayments_IdempotencyKey", indexNames);
        Assert.Contains("UX_CustomerPayments_Method_Reference_Completed", indexNames);
        Assert.Contains("IX_CustomerPayments_CustomerId_PaymentDate", indexNames);
        Assert.Contains("IX_CustomerPayments_SalesOpportunityId_Status", indexNames);
        Assert.Contains("IX_CustomerPayments_OfferId", indexNames);
        Assert.Contains("IX_CustomerPayments_AssignedAgentUserId_PaymentDate", indexNames);
        Assert.Contains("IX_CustomerPayments_Status_PaymentDate", indexNames);

        var checkConstraints = entity.GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql, StringComparer.Ordinal);
        Assert.Contains("CK_CustomerPayments_Amount", checkConstraints.Keys);
        Assert.Contains("CK_CustomerPayments_Status", checkConstraints.Keys);
        Assert.Contains("CK_CustomerPayments_PaymentType", checkConstraints.Keys);
        Assert.Contains("CK_CustomerPayments_PaymentMethod", checkConstraints.Keys);
        Assert.Contains("CK_CustomerPayments_ReversalAudit", checkConstraints.Keys);

        Assert.Equal(
            "[PaymentType] IN (N'ReservationFee', N'EarnestMoney', N'DownPayment', N'Installment', N'ClosingBalance', N'FullPayment', N'FinancingDisbursement', N'Other')",
            checkConstraints["CK_CustomerPayments_PaymentType"]);
        Assert.Equal(
            "[PaymentMethod] IN (N'Cash', N'BankTransfer', N'Check', N'CreditCard', N'OnlinePayment', N'Other')",
            checkConstraints["CK_CustomerPayments_PaymentMethod"]);

        var migrationsAssembly = db.GetService<IMigrationsAssembly>();
        var modelDiffer = db.GetService<IMigrationsModelDiffer>();
        var snapshotModel = migrationsAssembly.ModelSnapshot?.Model;
        Assert.NotNull(snapshotModel);

        var finalizedSnapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel!);
        var hasPendingDiffs = modelDiffer.HasDifferences(
            finalizedSnapshotModel.GetRelationalModel(),
            designModel.GetRelationalModel());
        Assert.False(hasPendingDiffs);
    }
}
