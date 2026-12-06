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
/// End-to-end SQL Server and HTTP authorization integration tests for Customer Payments.
/// Executes strictly against the isolated local dedicated named instance (localhost\CRMINTEGTEST)
/// when the four-variable integration DB gate is enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class CustomerPaymentIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly DateOnly TodayUtc = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IntegrationTestFixture _fixture;

    public CustomerPaymentIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string PaymentsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/payments";

    private string LeadsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/leads";

    private string CustomersBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/customers";

    private string OpportunitiesBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/sales-opportunities";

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
        var email = $"pay.a2.{tag}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Pay",
            LastName = "AgentTwo",
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, $"SynTest!9aB_{Guid.NewGuid():N}");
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

    private async Task<(Lead Lead, Customer? Customer, Property Property, SalesOpportunity Opportunity, Offer Offer)>
        SeedDealAsync(
            string tag,
            string agentUserId,
            decimal offerAmount = 1_000_000m,
            bool convertLead = true,
            string opportunityStage = SalesOpportunityStages.Won,
            string offerStatus = OfferStatuses.Accepted)
    {
        await using var tenantDb = CreateTenantADbContext();
        var now = DateTime.UtcNow;
        var uniq = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var property = new Property
        {
            PropertyCode = $"PRP-{tag}-{uniq}",
            PropertyName = $"Test Property {tag}",
            PropertyType = "Condo",
            Address = "100 Integration Ave",
            Price = offerAmount,
            AssignedAgentUserId = agentUserId,
            ListingStatus = PropertyListingStatuses.Published,
            PublishedAt = now,
            IsActive = true,
            CreatedAt = now
        };

        var lead = new Lead
        {
            LeadCode = $"LD-{tag}-{uniq}",
            LeadType = LeadTypes.Buyer,
            FirstName = "Payment",
            LastName = $"Client{uniq}",
            Email = $"pay.{tag.ToLowerInvariant()}.{uniq.ToLowerInvariant()}@test.invalid",
            PhoneNumber = "+63-917-555-0100",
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
                CustomerCode = $"CUST-{lead.LeadId:D5}",
                LeadId = lead.LeadId,
                CustomerType = CustomerTypes.Buyer,
                FirstName = lead.FirstName,
                LastName = lead.LastName,
                Email = lead.Email,
                PhoneNumber = lead.PhoneNumber,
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
            OpportunityCode = $"OPP-{tag}-{uniq}",
            Title = $"Deal {tag}",
            LeadId = lead.LeadId,
            PropertyId = property.PropertyId,
            AssignedAgentUserId = agentUserId,
            AssignedAt = now,
            Stage = opportunityStage,
            StageChangedAt = now,
            EstimatedValue = offerAmount,
            ClosedAt = opportunityStage == SalesOpportunityStages.Won ? now : null,
            ClosedAmount = opportunityStage == SalesOpportunityStages.Won ? offerAmount : null,
            IsActive = true,
            CreatedAt = now
        };
        tenantDb.SalesOpportunities.Add(opportunity);
        await tenantDb.SaveChangesAsync();

        var offer = new Offer
        {
            OfferCode = $"OFR-{tag}-{uniq}",
            SalesOpportunityId = opportunity.SalesOpportunityId,
            OfferAmount = offerAmount,
            Status = offerStatus,
            FinancingType = "Bank",
            SubmittedAt = offerStatus == OfferStatuses.Draft ? null : now,
            RespondedAt = offerStatus == OfferStatuses.Accepted ? now : null,
            IsActive = true,
            CreatedAt = now
        };
        tenantDb.Offers.Add(offer);
        await tenantDb.SaveChangesAsync();

        return (lead, customer, property, opportunity, offer);
    }

    [Fact]
    public async Task PartialAndFinalPayments_CalculateBalancesAndUpdateHistoryAccurately()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var deal = await SeedDealAsync("PART", agentA.UserId, offerAmount: 1_000_000m);

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var initialSummary = await agentClient.GetFromJsonAsync<CustomerPaymentEndpoints.OpportunityPaymentSummaryResponse>(
            $"{OpportunitiesBasePath}/{deal.Opportunity.SalesOpportunityId}/payments", JsonOptions);
        Assert.NotNull(initialSummary);
        Assert.Equal(DealPaymentProgressStatuses.Unpaid, initialSummary!.PaymentProgressStatus);
        Assert.Equal(0m, initialSummary.TotalCompletedAmount);
        Assert.Equal(1_000_000m, initialSummary.RemainingBalance);

        var partialResp = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer!.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 300_000.00m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.BankTransfer,
            referenceNumber = $"OR-PART-{deal.Offer.OfferId}"
        });

        Assert.Equal(HttpStatusCode.Created, partialResp.StatusCode);
        var partialDto = await partialResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(partialDto);
        Assert.NotNull(partialResp.Headers.Location);
        Assert.EndsWith($"{PaymentsBasePath}/{partialDto!.CustomerPaymentId}", partialResp.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("PAY-", partialDto.PaymentCode, StringComparison.Ordinal);
        Assert.Equal(DealPaymentProgressStatuses.PartiallyPaid, partialDto.DealPaymentProgressStatus);
        Assert.Equal(300_000m, partialDto.DealTotalCompletedAmount);
        Assert.Equal(700_000m, partialDto.DealRemainingBalance);

        var finalResp = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 700_000.00m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.FinancingDisbursement,
            paymentMethod = CustomerPaymentMethods.Other,
            referenceNumber = $"OR-FIN-{deal.Offer.OfferId}"
        });

        Assert.Equal(HttpStatusCode.Created, finalResp.StatusCode);
        var finalDto = await finalResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(finalDto);
        Assert.Equal(CustomerPaymentTypes.FinancingDisbursement, finalDto!.PaymentType);
        Assert.Equal(CustomerPaymentMethods.Other, finalDto.PaymentMethod);
        Assert.Equal(DealPaymentProgressStatuses.PaidInFull, finalDto.DealPaymentProgressStatus);
        Assert.Equal(1_000_000m, finalDto.DealTotalCompletedAmount);
        Assert.Equal(0m, finalDto.DealRemainingBalance);
        Assert.False(string.IsNullOrWhiteSpace(finalDto.AssignedAgentFullName));
        Assert.False(string.IsNullOrWhiteSpace(finalDto.RecordedByFullName));
        Assert.Equal(AppRoles.Agent, finalDto.RecordedByRole);
        Assert.Null(finalDto.ReversedByFullName);
        Assert.Null(finalDto.ReversedByRole);

        // Regression check: GET /payments with multiple payments belonging to the same SalesOpportunityId
        var listResp = await agentClient.GetAsync($"{PaymentsBasePath}?salesOpportunityId={deal.Opportunity.SalesOpportunityId}");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var listDto = await listResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.PaginatedCustomerPaymentsResponse>(JsonOptions);
        Assert.NotNull(listDto);
        Assert.Equal(2, listDto!.TotalCount);
        Assert.Equal(2, listDto.Items.Count);
        Assert.Equal(1_000_000m, listDto.TotalCompletedAmount);
        Assert.All(listDto.Items, item =>
        {
            Assert.Equal(1_000_000m, item.DealTotalCompletedAmount);
            Assert.Equal(0m, item.DealRemainingBalance);
            Assert.Equal(DealPaymentProgressStatuses.PaidInFull, item.DealPaymentProgressStatus);
            Assert.False(string.IsNullOrWhiteSpace(item.AssignedAgentFullName));
            Assert.False(string.IsNullOrWhiteSpace(item.RecordedByFullName));
            Assert.Equal(AppRoles.Agent, item.RecordedByRole);
        });

        var customerHistory = await agentClient.GetFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentHistoryResponse>(
            $"{CustomersBasePath}/{deal.Customer.CustomerId}/payments", JsonOptions);
        Assert.NotNull(customerHistory);
        Assert.False(string.IsNullOrWhiteSpace(customerHistory!.AssignedAgentFullName));
        Assert.Equal(2, customerHistory.CompletedPaymentCount);
        Assert.Equal(1_000_000m, customerHistory.TotalCompletedAmount);
    }

    [Fact]
    public async Task ConcurrentPayments_ExceedingRemainingBalance_AllowOnlyOne()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var deal = await SeedDealAsync("CONC", agentA.UserId, offerAmount: 500_000m);

        using var c1 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var c2 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var req1 = c1.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer!.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 350_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.Cash
        });

        var req2 = c2.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 350_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.Cash
        });

        var responses = await Task.WhenAll(req1, req2);
        var statuses = responses.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray();
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], statuses);

        await using var tenantDb = CreateTenantADbContext();
        var sum = await tenantDb.CustomerPayments
            .Where(p => p.SalesOpportunityId == deal.Opportunity.SalesOpportunityId && p.Status == CustomerPaymentStatuses.Completed)
            .SumAsync(p => p.Amount);
        Assert.Equal(350_000m, sum);
    }

    [Fact]
    public async Task InvalidDealAssociations_UnconvertedLeadAndNonEligibleStates_AreRejected()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var unconverted = await SeedDealAsync("UNCONV", agentA.UserId, convertLead: false);
        var respUnconv = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = 999999,
            salesOpportunityId = unconverted.Opportunity.SalesOpportunityId,
            offerId = unconverted.Offer.OfferId,
            amount = 10_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.ReservationFee,
            paymentMethod = CustomerPaymentMethods.Cash
        });
        Assert.Equal(HttpStatusCode.Conflict, respUnconv.StatusCode);

        var notWon = await SeedDealAsync("NOTWON", agentA.UserId, opportunityStage: SalesOpportunityStages.Negotiation, offerStatus: OfferStatuses.Submitted);
        var respNotWon = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = notWon.Customer!.CustomerId,
            salesOpportunityId = notWon.Opportunity.SalesOpportunityId,
            offerId = notWon.Offer.OfferId,
            amount = 10_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.ReservationFee,
            paymentMethod = CustomerPaymentMethods.Cash
        });
        Assert.Equal(HttpStatusCode.Conflict, respNotWon.StatusCode);

        var dealA = await SeedDealAsync("MISA", agentA.UserId);
        var dealB = await SeedDealAsync("MISB", agentA.UserId);
        var respMismatch = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = dealA.Customer!.CustomerId,
            salesOpportunityId = dealB.Opportunity.SalesOpportunityId,
            offerId = dealB.Offer.OfferId,
            amount = 10_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.Cash
        });
        Assert.Equal(HttpStatusCode.Conflict, respMismatch.StatusCode);
    }

    [Fact]
    public async Task DuplicateReferences_And_IdempotencyKeys_AreRejected_AndAdminReversalFreesBalance()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var deal = await SeedDealAsync("REV", agentA.UserId, offerAmount: 400_000m);

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var reference = $"REF-{deal.Offer.OfferId}-DUP";
        var idempotencyKey = $"IDEM-{Guid.NewGuid():N}";

        var firstResp = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer!.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 250_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.Check,
            referenceNumber = reference,
            idempotencyKey
        });
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);
        var firstDto = await firstResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(firstDto);

        // Duplicate IdempotencyKey blocked
        var dupIdem = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 50_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.Installment,
            paymentMethod = CustomerPaymentMethods.Cash,
            idempotencyKey
        });
        Assert.Equal(HttpStatusCode.Conflict, dupIdem.StatusCode);

        // Duplicate completed (Method + ReferenceNumber) blocked
        var dupRef = await agentClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 50_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.Installment,
            paymentMethod = CustomerPaymentMethods.Check,
            referenceNumber = reference
        });
        Assert.Equal(HttpStatusCode.Conflict, dupRef.StatusCode);

        // Agent cannot void or refund
        var agentVoid = await agentClient.PatchAsJsonAsync(
            $"{PaymentsBasePath}/{firstDto!.CustomerPaymentId}/void",
            new { reason = "Agent attempt" });
        Assert.Equal(HttpStatusCode.Forbidden, agentVoid.StatusCode);

        var agentRefund = await agentClient.PatchAsJsonAsync(
            $"{PaymentsBasePath}/{firstDto.CustomerPaymentId}/refund",
            new { reason = "Agent attempt" });
        Assert.Equal(HttpStatusCode.Forbidden, agentRefund.StatusCode);

        // Admin voids payment -> balance freed and history preserved
        var adminVoid = await adminClient.PatchAsJsonAsync(
            $"{PaymentsBasePath}/{firstDto.CustomerPaymentId}/void",
            new { reason = "Returned check NSF" });
        Assert.Equal(HttpStatusCode.OK, adminVoid.StatusCode);
        var voidedDto = await adminVoid.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(voidedDto);
        Assert.Equal(CustomerPaymentStatuses.Voided, voidedDto!.Status);
        Assert.Equal(adminA.UserId, voidedDto.ReversedByUserId);
        Assert.False(string.IsNullOrWhiteSpace(voidedDto.RecordedByFullName));
        Assert.Equal(AppRoles.Agent, voidedDto.RecordedByRole);
        Assert.False(string.IsNullOrWhiteSpace(voidedDto.ReversedByFullName));
        Assert.Equal(AppRoles.Admin, voidedDto.ReversedByRole);
        Assert.Equal(0m, voidedDto.DealTotalCompletedAmount);
        Assert.Equal(400_000m, voidedDto.DealRemainingBalance);
        Assert.Equal(DealPaymentProgressStatuses.Unpaid, voidedDto.DealPaymentProgressStatus);

        // Cannot reverse a second time
        var doubleReverse = await adminClient.PatchAsJsonAsync(
            $"{PaymentsBasePath}/{firstDto.CustomerPaymentId}/refund",
            new { reason = "Double attempt" });
        Assert.Equal(HttpStatusCode.Conflict, doubleReverse.StatusCode);

        // Replacement payment can reuse the same reference after voiding original & settle full amount, then Admin refunds it
        var replacementResp = await adminClient.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 400_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.FullPayment,
            paymentMethod = CustomerPaymentMethods.Check,
            referenceNumber = reference
        });
        Assert.Equal(HttpStatusCode.Created, replacementResp.StatusCode);
        var replacementDto = await replacementResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(replacementDto);
        Assert.False(string.IsNullOrWhiteSpace(replacementDto!.RecordedByFullName));
        Assert.Equal(AppRoles.Admin, replacementDto.RecordedByRole);

        var adminRefund = await adminClient.PatchAsJsonAsync(
            $"{PaymentsBasePath}/{replacementDto.CustomerPaymentId}/refund",
            new { reason = "Client escrow refund" });
        Assert.Equal(HttpStatusCode.OK, adminRefund.StatusCode);
        var refundedDto = await adminRefund.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.Equal(CustomerPaymentStatuses.Refunded, refundedDto!.Status);
        Assert.False(string.IsNullOrWhiteSpace(refundedDto.ReversedByFullName));
        Assert.Equal(AppRoles.Admin, refundedDto.ReversedByRole);
        Assert.Equal(0m, refundedDto.DealTotalCompletedAmount);
        Assert.Equal(400_000m, refundedDto.DealRemainingBalance);
    }

    [Fact]
    public async Task Authorization_ReassignmentSync_And_CrossCompanyIsolation_AreEnforced()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent1 = _fixture.SeededData.CompanyAAgent;
        var agent2 = await CreateSecondAgentInCompanyAAsync("pay");

        var deal = await SeedDealAsync("AUTH", agent1.UserId, offerAmount: 600_000m);

        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);
        using var companyBAdminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyBAdmin);

        var createResp = await agent1Client.PostAsJsonAsync(PaymentsBasePath, new
        {
            customerId = deal.Customer!.CustomerId,
            salesOpportunityId = deal.Opportunity.SalesOpportunityId,
            offerId = deal.Offer.OfferId,
            amount = 200_000m,
            paymentDate = TodayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.DownPayment,
            paymentMethod = CustomerPaymentMethods.OnlinePayment
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var paymentDto = await createResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.NotNull(paymentDto);

        // Cross-Agent and Cross-Company denials before reassignment
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{PaymentsBasePath}/{paymentDto!.CustomerPaymentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{CustomersBasePath}/{deal.Customer.CustomerId}/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{OpportunitiesBasePath}/{deal.Opportunity.SalesOpportunityId}/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{PaymentsBasePath}?assignedAgentUserId={agent1.UserId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBAdminClient.GetAsync($"{PaymentsBasePath}/{paymentDto.CustomerPaymentId}")).StatusCode);

        // Admin reassigns Lead from agent1 -> agent2
        var assignResp = await adminAClient.PatchAsJsonAsync(
            $"{LeadsBasePath}/{deal.Lead.LeadId}/assign",
            new LeadEndpoints.AssignLeadRequest { AssignedAgentUserId = agent2.UserId });
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);

        await using (var tenantDb = CreateTenantADbContext())
        {
            var dbPayment = await tenantDb.CustomerPayments
                .AsNoTracking()
                .SingleAsync(p => p.CustomerPaymentId == paymentDto.CustomerPaymentId);

            Assert.Equal(agent2.UserId, dbPayment.AssignedAgentUserId);
            Assert.Equal(agent1.UserId, dbPayment.RecordedByUserId);
            Assert.True(dbPayment.UpdatedAt.HasValue);
        }

        // Agent 1 loses access; Agent 2 gains access
        Assert.Equal(HttpStatusCode.Forbidden, (await agent1Client.GetAsync($"{PaymentsBasePath}/{paymentDto.CustomerPaymentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent2Client.GetAsync($"{PaymentsBasePath}/{paymentDto.CustomerPaymentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent2Client.GetAsync($"{CustomersBasePath}/{deal.Customer.CustomerId}/payments")).StatusCode);
    }
}
