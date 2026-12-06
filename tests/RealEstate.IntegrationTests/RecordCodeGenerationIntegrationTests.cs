using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end SQL Server and HTTP integration tests for centralized automatic record code generation.
/// Executes strictly against the isolated local SQL Server instance (localhost\CRMINTEGTEST)
/// only when the four-variable integration DB gate is explicitly enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class RecordCodeGenerationIntegrationTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc.ToUniversalTime();

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow.ToUniversalTime();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public RecordCodeGenerationIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string CompanyBase(int companyId, int dbId) =>
        $"/companies/{companyId}/databases/{dbId}";

    private TenantCRMdbContext CreateTenantADbContext() => new(
        new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options);

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, SeededTestUser user)
    {
        var token = TestJwtHelper.CreateAccessToken(factory.Services, user);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task AllModules_GenerateFormattedSequentialCodes_IsolateCompanies_EnforceImmutability_AndRecordAuditLogs()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var adminB = _fixture.SeededData.CompanyBAdmin;
        var agentB = _fixture.SeededData.CompanyBAgent;

        int companyAId = _fixture.SeededData.CompanyAId;
        int dbAId = _fixture.SeededData.CompanyADatabaseId;
        int companyBId = _fixture.SeededData.CompanyBId;
        int dbBId = _fixture.SeededData.CompanyBDatabaseId;

        var fakeClock = new MutableTimeProvider(new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero));
        using var clockFactory = _fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(fakeClock);
            });
        });

        using var adminAClient = CreateClient(clockFactory, adminA);
        using var agentAClient = CreateClient(clockFactory, agentA);
        using var adminBClient = CreateClient(clockFactory, adminB);
        using var agentBClient = CreateClient(clockFactory, agentB);

        string baseA = CompanyBase(companyAId, dbAId);
        string baseB = CompanyBase(companyBId, dbBId);

        // 1. Pre-seed legacy custom codes directly in Tenant A to verify legacy codes remain untouched.
        int legacyPropId;
        await using (var db = CreateTenantADbContext())
        {
            var now = DateTime.UtcNow;
            var legacyProp = new Property
            {
                PropertyCode = $"DEV-PROP-LGCY-{Guid.NewGuid():N}"[..20],
                PropertyName = "Legacy Preserved Villa",
                PropertyType = "House & Lot",
                Address = "10 Heritage Lane",
                Price = 6_000_000m,
                ListingStatus = PropertyListingStatuses.Published,
                PublishedAt = now,
                IsActive = true,
                CreatedAt = now
            };
            db.Properties.Add(legacyProp);
            await db.SaveChangesAsync();
            legacyPropId = legacyProp.PropertyId;
        }

        // 2. Client-supplied fake code override must be safely ignored for Property, Lead, and SalesOpportunity.
        var propCreate1 = await adminAClient.PostAsJsonAsync($"{baseA}/properties", new
        {
            propertyCode = "HACK-9999",
            propertyName = "Skyline Tower Unit 1",
            propertyType = "Condominium",
            address = "100 Bonifacio High St",
            price = 5_000_000m,
            assignedAgentUserId = agentA.UserId
        });
        Assert.Equal(HttpStatusCode.Created, propCreate1.StatusCode);
        var prop1 = await propCreate1.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(prop1);
        Assert.NotEqual("HACK-9999", prop1!.PropertyCode);
        Assert.True(RecordCodeFormatter.TryParseSequence(prop1.PropertyCode, RecordCodePrefixes.Property, 2026, out int propSeq1));

        // 3. Sequential increment & non-reuse after archival (archive prop1 -> next gets propSeq1 + 1, then + 2).
        var archiveProp1 = await adminAClient.PatchAsync($"{baseA}/properties/{prop1.PropertyId}/archive", content: null);
        Assert.Equal(HttpStatusCode.OK, archiveProp1.StatusCode);

        var propCreate2 = await adminAClient.PostAsJsonAsync($"{baseA}/properties", new
        {
            propertyName = "Skyline Tower Unit 2",
            propertyType = "Condominium",
            address = "102 Bonifacio High St",
            price = 5_200_000m,
            assignedAgentUserId = agentA.UserId
        });
        Assert.Equal(HttpStatusCode.Created, propCreate2.StatusCode);
        var prop2 = await propCreate2.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.Equal(RecordCodeFormatter.Format(RecordCodePrefixes.Property, 2026, propSeq1 + 1), prop2!.PropertyCode);

        // Submit, approve, and publish prop2 so downstream modules (Inquiries, Viewings, Opportunities, Offers) can link it.
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{baseA}/properties/{prop2.PropertyId}/submit-for-review", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsJsonAsync($"{baseA}/properties/{prop2.PropertyId}/approve", new { reviewNotes = "OK" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{baseA}/properties/{prop2.PropertyId}/publish", null)).StatusCode);

        // Update immutability: sending another code on PUT preserves prop2's generated code.
        // Note: unpublish first to edit, then republish.
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{baseA}/properties/{prop2.PropertyId}/unpublish", null)).StatusCode);
        var propUpdate = await adminAClient.PutAsJsonAsync($"{baseA}/properties/{prop2.PropertyId}", new
        {
            propertyCode = "TAMPER-PROP-CODE",
            propertyName = "Skyline Tower Unit 2 Updated",
            propertyType = prop2.PropertyType,
            address = prop2.Address,
            price = prop2.Price,
            assignedAgentUserId = agentA.UserId
        });
        Assert.Equal(HttpStatusCode.OK, propUpdate.StatusCode);
        var updatedProp2 = await propUpdate.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.Equal(prop2.PropertyCode, updatedProp2!.PropertyCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{baseA}/properties/{prop2.PropertyId}/submit-for-review", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsJsonAsync($"{baseA}/properties/{prop2.PropertyId}/approve", new { reviewNotes = "OK" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{baseA}/properties/{prop2.PropertyId}/publish", null)).StatusCode);

        // Verify legacy PropertyCode was untouched
        await using (var db = CreateTenantADbContext())
        {
            var reloadedLegacy = await db.Properties.AsNoTracking().SingleAsync(p => p.PropertyId == legacyPropId);
            Assert.StartsWith("DEV-PROP-LGCY-", reloadedLegacy.PropertyCode, StringComparison.Ordinal);
        }

        // 4. Company B independence: creating a Property in Company B uses Company B's independent sequence starting from 000001.
        var propBResp = await adminBClient.PostAsJsonAsync($"{baseB}/properties", new
        {
            propertyName = "Company B Tower Unit",
            propertyType = "Condominium",
            address = "1 Ayala Ave",
            price = 4_000_000m,
            assignedAgentUserId = agentB.UserId
        });
        Assert.Equal(HttpStatusCode.Created, propBResp.StatusCode);
        var propB = await propBResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.TryParseSequence(propB!.PropertyCode, RecordCodePrefixes.Property, 2026, out int propBSeq));
        Assert.Equal(1, propBSeq);

        // 5. Module independence: Buyer Lead & Seller Lead in Company A generate LEAD-2026-* independently of PROP sequence.
        var buyerLeadResp = await agentAClient.PostAsJsonAsync($"{baseA}/leads", new
        {
            leadCode = "CLIENT-OVERRIDE-LEAD",
            leadType = LeadTypes.Buyer,
            firstName = "Gabriel",
            lastName = "Santos",
            email = $"gabriel.{Guid.NewGuid():N}@test.invalid",
            status = LeadStatuses.Qualified
        });
        Assert.Equal(HttpStatusCode.Created, buyerLeadResp.StatusCode);
        var buyerLead = await buyerLeadResp.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.TryParseSequence(buyerLead!.LeadCode, RecordCodePrefixes.Lead, 2026, out int leadSeq1));

        // Update Lead immutability check
        var leadPut = await agentAClient.PutAsJsonAsync($"{baseA}/leads/{buyerLead.LeadId}", new
        {
            leadCode = "TAMPER-LEAD",
            leadType = buyerLead.LeadType,
            firstName = buyerLead.FirstName,
            lastName = buyerLead.LastName,
            email = buyerLead.Email,
            status = LeadStatuses.Qualified,
            notes = "Updated notes"
        });
        Assert.Equal(HttpStatusCode.OK, leadPut.StatusCode);
        var updatedBuyerLead = await leadPut.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.Equal(buyerLead.LeadCode, updatedBuyerLead!.LeadCode);

        var sellerLeadResp = await agentAClient.PostAsJsonAsync($"{baseA}/leads", new
        {
            leadType = LeadTypes.Seller,
            firstName = "Elena",
            lastName = "Reyes",
            email = $"elena.{Guid.NewGuid():N}@test.invalid",
            status = LeadStatuses.Qualified
        });
        Assert.Equal(HttpStatusCode.Created, sellerLeadResp.StatusCode);
        var sellerLead = await sellerLeadResp.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.Equal(RecordCodeFormatter.Format(RecordCodePrefixes.Lead, 2026, leadSeq1 + 1), sellerLead!.LeadCode);

        // 6. Buyer Inquiry + deletion non-reuse check (INQ-2026-NNNNNN)
        var utcNow = DateTime.UtcNow;
        var todayUtc = DateOnly.FromDateTime(utcNow);

        var inqCreate1 = await agentAClient.PostAsJsonAsync($"{baseA}/leads/{buyerLead.LeadId}/inquiries", new
        {
            propertyId = prop2.PropertyId,
            preferredPropertyType = "Condominium",
            message = "Initial inquiry",
            inquiryDate = utcNow.AddMinutes(-10)
        });
        Assert.Equal(HttpStatusCode.Created, inqCreate1.StatusCode);
        var inq1 = await inqCreate1.Content.ReadFromJsonAsync<BuyerInquiryEndpoints.BuyerInquiryResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.TryParseSequence(inq1!.InquiryCode, RecordCodePrefixes.BuyerInquiry, 2026, out int inqSeq1));

        Assert.Equal(HttpStatusCode.NoContent, (await agentAClient.DeleteAsync($"{baseA}/leads/{buyerLead.LeadId}/inquiries/{inq1.BuyerInquiryId}")).StatusCode);

        var inqCreate2 = await agentAClient.PostAsJsonAsync($"{baseA}/leads/{buyerLead.LeadId}/inquiries", new
        {
            propertyId = prop2.PropertyId,
            preferredPropertyType = "Condominium",
            message = "Second inquiry after delete",
            inquiryDate = utcNow.AddMinutes(-5)
        });
        Assert.Equal(HttpStatusCode.Created, inqCreate2.StatusCode);
        var inq2 = await inqCreate2.Content.ReadFromJsonAsync<BuyerInquiryEndpoints.BuyerInquiryResponse>(JsonOptions);
        Assert.Equal(RecordCodeFormatter.Format(RecordCodePrefixes.BuyerInquiry, 2026, inqSeq1 + 1), inq2!.InquiryCode);

        // 7. Property Submission (SUB-2026-NNNNNN)
        var subCreate = await agentAClient.PostAsJsonAsync($"{baseA}/leads/{sellerLead.LeadId}/submissions", new
        {
            propertyName = "Seller House Packet",
            propertyType = "House & Lot",
            address = "55 Elm Road",
            askingPrice = 6_200_000m,
            submittedAt = utcNow.AddMinutes(-5)
        });
        Assert.Equal(HttpStatusCode.Created, subCreate.StatusCode);
        var sub = await subCreate.Content.ReadFromJsonAsync<PropertySubmissionEndpoints.PropertySubmissionResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(sub!.SubmissionCode, RecordCodePrefixes.PropertySubmission));

        // 8. Viewing Appointment (VIEW-2026-NNNNNN)
        var apptStart = utcNow.AddDays(3);
        var viewCreate = await agentAClient.PostAsJsonAsync($"{baseA}/viewing-appointments", new
        {
            propertyId = prop2.PropertyId,
            leadId = buyerLead.LeadId,
            scheduledStartAt = new DateTimeOffset(apptStart, TimeSpan.Zero),
            scheduledEndAt = new DateTimeOffset(apptStart.AddHours(1), TimeSpan.Zero),
            notes = "Initial tour"
        });
        Assert.Equal(HttpStatusCode.Created, viewCreate.StatusCode);
        var view = await viewCreate.Content.ReadFromJsonAsync<ViewingAppointmentEndpoints.ViewingAppointmentResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(view!.AppointmentCode, RecordCodePrefixes.ViewingAppointment));

        // 9. Sales Opportunity + Offer + Accept + Lead Convert + Payment + CommissionRule + Commission
        var oppCreate = await agentAClient.PostAsJsonAsync($"{baseA}/sales-opportunities", new
        {
            opportunityCode = "HACK-SALE-999",
            title = "Skyline Deal",
            leadId = buyerLead.LeadId,
            propertyId = prop2.PropertyId,
            estimatedValue = 5_200_000m
        });
        Assert.Equal(HttpStatusCode.Created, oppCreate.StatusCode);
        var opp = await oppCreate.Content.ReadFromJsonAsync<SalesOpportunityEndpoints.SalesOpportunityResponse>(JsonOptions);
        Assert.NotEqual("HACK-SALE-999", opp!.OpportunityCode);
        Assert.True(RecordCodeFormatter.IsFormattedCode(opp.OpportunityCode, RecordCodePrefixes.SalesOpportunity));

        var oppPut = await agentAClient.PutAsJsonAsync($"{baseA}/sales-opportunities/{opp.SalesOpportunityId}", new
        {
            opportunityCode = "TAMPER-SALE",
            title = "Skyline Deal Updated",
            estimatedValue = 5_200_000m
        });
        Assert.Equal(HttpStatusCode.OK, oppPut.StatusCode);
        var updatedOpp = await oppPut.Content.ReadFromJsonAsync<SalesOpportunityEndpoints.SalesOpportunityResponse>(JsonOptions);
        Assert.Equal(opp.OpportunityCode, updatedOpp!.OpportunityCode);

        var offerCreate = await agentAClient.PostAsJsonAsync($"{baseA}/sales-opportunities/{opp.SalesOpportunityId}/offers", new
        {
            offerAmount = 5_100_000m,
            financingType = "Bank Financing",
            expirationDate = todayUtc.AddDays(10).ToString("yyyy-MM-dd"),
            proposedClosingDate = todayUtc.AddDays(30).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, offerCreate.StatusCode);
        var offer = await offerCreate.Content.ReadFromJsonAsync<OfferEndpoints.OfferResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(offer!.OfferCode, RecordCodePrefixes.Offer));

        Assert.Equal(HttpStatusCode.OK, (await agentAClient.PatchAsync($"{baseA}/sales-opportunities/{opp.SalesOpportunityId}/offers/{offer.OfferId}/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agentAClient.PatchAsJsonAsync($"{baseA}/sales-opportunities/{opp.SalesOpportunityId}/offers/{offer.OfferId}/accept", new { decisionNotes = "Accepted" })).StatusCode);

        var convertResp = await agentAClient.PostAsync($"{baseA}/leads/{buyerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, convertResp.StatusCode);
        var customer = await convertResp.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(customer!.CustomerCode, RecordCodePrefixes.Customer));

        var payResp = await agentAClient.PostAsJsonAsync($"{baseA}/payments", new
        {
            customerId = customer.CustomerId,
            salesOpportunityId = opp.SalesOpportunityId,
            offerId = offer.OfferId,
            amount = 500_000m,
            paymentDate = todayUtc.ToString("yyyy-MM-dd"),
            paymentType = CustomerPaymentTypes.ReservationFee,
            paymentMethod = CustomerPaymentMethods.BankTransfer
        });
        Assert.Equal(HttpStatusCode.Created, payResp.StatusCode);
        var payment = await payResp.Content.ReadFromJsonAsync<CustomerPaymentEndpoints.CustomerPaymentResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(payment!.PaymentCode, RecordCodePrefixes.Payment));

        var ruleResp = await adminAClient.PostAsJsonAsync($"{baseA}/commission-rules", new
        {
            name = $"Standard 3% {Guid.NewGuid():N}"[..24],
            ratePercent = 3.0m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);
        var rule = await ruleResp.Content.ReadFromJsonAsync<CommissionEndpoints.CommissionRuleResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(rule!.RuleCode, RecordCodePrefixes.CommissionRule));

        var commResp = await adminAClient.PostAsJsonAsync($"{baseA}/commissions", new
        {
            salesOpportunityId = opp.SalesOpportunityId
        });
        Assert.Equal(HttpStatusCode.Created, commResp.StatusCode);
        var commission = await commResp.Content.ReadFromJsonAsync<CommissionEndpoints.AgentCommissionResponse>(JsonOptions);
        Assert.True(RecordCodeFormatter.IsFormattedCode(commission!.CommissionCode, RecordCodePrefixes.Commission));

        // 10. Audit log integration: generated OfferCode is recorded in AuditLogs without creating extra code-only audit rows.
        var auditResp = await adminAClient.GetFromJsonAsync<AuditLogEndpoints.PaginatedAuditLogsResponse>(
            $"{baseA}/audit-logs?entityType={AuditEntityTypes.Offer}&entityId={offer.OfferId}&action={AuditActions.OfferCreated}",
            JsonOptions);
        var offerAudit = Assert.Single(auditResp!.Items);
        Assert.Contains(offer.OfferCode, offerAudit.Description);
        Assert.Contains(offer.OfferCode, offerAudit.EntityDisplayLabel);

        // 11. Yearly Reset Test (2026-12-31T23:59:59Z -> 2027-01-01T00:00:00Z)
        fakeClock.SetUtcNow(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero));
        var propDec31Resp = await adminAClient.PostAsJsonAsync($"{baseA}/properties", new
        {
            propertyName = "Year End Listing",
            propertyType = "Condominium",
            address = "123 New Years Eve Blvd",
            price = 3_000_000m
        });
        Assert.Equal(HttpStatusCode.Created, propDec31Resp.StatusCode);
        var propDec31 = await propDec31Resp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.StartsWith("PROP-2026-", propDec31!.PropertyCode, StringComparison.Ordinal);

        fakeClock.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var propJan1Resp = await adminAClient.PostAsJsonAsync($"{baseA}/properties", new
        {
            propertyName = "New Year Listing",
            propertyType = "Condominium",
            address = "1 Jan First Way",
            price = 3_100_000m
        });
        Assert.Equal(HttpStatusCode.Created, propJan1Resp.StatusCode);
        var propJan1 = await propJan1Resp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.Equal("PROP-2027-000001", propJan1!.PropertyCode);

        // 12. Concurrency Safety Test: simultaneous creations allocate unique sequential codes with zero duplicates or failures.
        const int concurrentCount = 10;
        var concurrentTasks = Enumerable.Range(1, concurrentCount)
            .Select(i => adminAClient.PostAsJsonAsync($"{baseA}/properties", new
            {
                propertyName = $"Concurrent Listing {i}",
                propertyType = "Condominium",
                address = $"{i} Parallel Way",
                price = 2_500_000m + i * 10_000m
            }))
            .ToArray();

        var concurrentResponses = await Task.WhenAll(concurrentTasks);
        var allocatedCodes = new List<string>(concurrentCount);
        foreach (var resp in concurrentResponses)
        {
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var created = await resp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
            Assert.NotNull(created);
            allocatedCodes.Add(created!.PropertyCode);
        }

        Assert.Equal(concurrentCount, allocatedCodes.Distinct(StringComparer.Ordinal).Count());
        var parsedSequences = allocatedCodes
            .Select(c =>
            {
                Assert.True(RecordCodeFormatter.TryParseSequence(c, RecordCodePrefixes.Property, 2027, out int seq));
                return seq;
            })
            .OrderBy(s => s)
            .ToList();
        Assert.Equal(Enumerable.Range(2, concurrentCount), parsedSequences);
    }
}
