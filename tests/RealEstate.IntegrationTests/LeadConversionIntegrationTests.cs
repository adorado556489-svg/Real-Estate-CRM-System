using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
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
/// End-to-end SQL Server and HTTP authorization integration tests for Lead-to-Customer conversion.
/// Executed only when the explicit integration DB gate environment variables are enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class LeadConversionIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public LeadConversionIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string LeadsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/leads";

    private string CustomersBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/customers";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    private async Task<Lead> InsertLeadAsync(
        string leadCode,
        string leadType,
        string status,
        string assignedAgentUserId,
        bool isActive = true)
    {
        await using var tenantDb = CreateTenantADbContext();
        var now = DateTime.UtcNow;

        var lead = new Lead
        {
            LeadCode = leadCode,
            LeadType = leadType,
            FirstName = "Integration",
            LastName = leadCode,
            Email = $"{leadCode.ToLowerInvariant()}@test.invalid",
            PhoneNumber = "+63-917-555-9000",
            Status = status,
            Source = "IntegrationTest",
            Notes = "Synthetic lead for conversion integration verification",
            AssignedAgentUserId = assignedAgentUserId,
            AssignedAt = now,
            IsActive = isActive,
            CreatedAt = now
        };

        tenantDb.Leads.Add(lead);
        await tenantDb.SaveChangesAsync();
        return lead;
    }

    private async Task<(int InquiryId, int InteractionId, int FollowUpId)> InsertBuyerLeadChildRecordsAsync(
        int leadId,
        string agentUserId)
    {
        await using var tenantDb = CreateTenantADbContext();
        var now = DateTime.UtcNow;

        var inquiry = new BuyerInquiry
        {
            InquiryCode = $"INQ-CNV-{Guid.NewGuid():N}"[..16],
            LeadId = leadId,
            PropertyId = null,
            PreferredPropertyType = "Condo",
            PreferredLocation = "Makati",
            Message = "Interested in 2BR unit",
            InquiryDate = now,
            CreatedAt = now
        };

        var interaction = new CustomerInteraction
        {
            LeadId = leadId,
            InteractionType = InteractionTypes.Call,
            InteractionDate = now,
            Subject = "Qualification",
            Notes = "Qualified buyer requirements",
            Outcome = "Qualified",
            RecordedByUserId = agentUserId,
            CreatedAt = now
        };

        var followUp = new FollowUpActivity
        {
            LeadId = leadId,
            Title = "Post-qualification follow-up",
            Description = "Review financing readiness",
            DueDate = now.AddDays(2),
            Status = FollowUpStatuses.Pending,
            AssignedAgentUserId = agentUserId,
            CreatedAt = now
        };

        tenantDb.BuyerInquiries.Add(inquiry);
        tenantDb.CustomerInteractions.Add(interaction);
        tenantDb.FollowUpActivities.Add(followUp);
        await tenantDb.SaveChangesAsync();

        return (inquiry.BuyerInquiryId, interaction.CustomerInteractionId, followUp.FollowUpActivityId);
    }

    private static void AssertCustomerMatchesLead(
        CustomerEndpoints.CustomerResponse customer,
        Lead sourceLead,
        string expectedAgentUserId,
        string expectedConvertedByUserId)
    {
        Assert.Equal(sourceLead.LeadId, customer.LeadId);
        Assert.False(string.IsNullOrWhiteSpace(customer.CustomerCode));
        Assert.Equal(sourceLead.LeadType, customer.CustomerType);
        Assert.Equal(CustomerStatuses.Active, customer.Status);
        Assert.Equal(sourceLead.FirstName, customer.FirstName);
        Assert.Equal(sourceLead.MiddleName, customer.MiddleName);
        Assert.Equal(sourceLead.LastName, customer.LastName);
        Assert.Equal(sourceLead.Email, customer.Email);
        Assert.Equal(sourceLead.PhoneNumber, customer.PhoneNumber);
        Assert.Equal(sourceLead.Notes, customer.Notes);
        Assert.Equal(expectedAgentUserId, customer.AssignedAgentUserId);
        Assert.Equal(expectedConvertedByUserId, customer.ConvertedByUserId);
        Assert.Equal(sourceLead.LeadCode, customer.LeadCode);
        Assert.Equal(sourceLead.LeadType, customer.LeadType);
        Assert.Equal(LeadStatuses.Qualified, customer.LeadStatus);
        Assert.True(customer.LeadIsActive);
    }

    private async Task<SeededTestUser> CreateSecondAgentInCompanyAAsync(string tag)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"agent.a2.{tag}.{Guid.NewGuid():N}"[..32] + "@test.invalid";

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Second",
            LastName = "Agent",
            CompanyId = _fixture.SeededData.CompanyAId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        var password = $"SynTest!9aB_{Guid.NewGuid():N}";
        var createResult = await userManager.CreateAsync(user, password);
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
    public async Task Agent_CanConvertOwnQualifiedBuyerAndSellerLeads_AndPreservesLeadStatus()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var buyerLead = await InsertLeadAsync($"INT-BUY-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agentA.UserId);
        var sellerLead = await InsertLeadAsync($"INT-SEL-{Guid.NewGuid():N}"[..16], LeadTypes.Seller, LeadStatuses.Qualified, agentA.UserId);
        var childIds = await InsertBuyerLeadChildRecordsAsync(buyerLead.LeadId, agentA.UserId);

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);

        var preConvertByLeadResponse = await agentClient.GetAsync($"{CustomersBasePath}/by-lead/{buyerLead.LeadId}");
        Assert.Equal(HttpStatusCode.NotFound, preConvertByLeadResponse.StatusCode);

        var buyerConvertResponse = await agentClient.PostAsync($"{LeadsBasePath}/{buyerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, buyerConvertResponse.StatusCode);

        var buyerCustomer = await buyerConvertResponse.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.NotNull(buyerCustomer);
        Assert.NotNull(buyerConvertResponse.Headers.Location);
        Assert.EndsWith(
            $"{CustomersBasePath}/{buyerCustomer!.CustomerId}",
            buyerConvertResponse.Headers.Location!.ToString(),
            StringComparison.OrdinalIgnoreCase);
        AssertCustomerMatchesLead(buyerCustomer, buyerLead, agentA.UserId, agentA.UserId);

        var sellerConvertResponse = await agentClient.PostAsync($"{LeadsBasePath}/{sellerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, sellerConvertResponse.StatusCode);

        var sellerCustomer = await sellerConvertResponse.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.NotNull(sellerCustomer);
        Assert.NotNull(sellerConvertResponse.Headers.Location);
        Assert.EndsWith(
            $"{CustomersBasePath}/{sellerCustomer!.CustomerId}",
            sellerConvertResponse.Headers.Location!.ToString(),
            StringComparison.OrdinalIgnoreCase);
        AssertCustomerMatchesLead(sellerCustomer, sellerLead, agentA.UserId, agentA.UserId);
        Assert.NotEqual(buyerCustomer.CustomerCode, sellerCustomer.CustomerCode);

        var fetchedLead = await adminClient.GetFromJsonAsync<LeadEndpoints.LeadResponse>($"{LeadsBasePath}/{buyerLead.LeadId}", JsonOptions);
        Assert.NotNull(fetchedLead);
        Assert.True(fetchedLead!.IsConverted);
        Assert.Equal(buyerCustomer.CustomerId, fetchedLead.CustomerId);
        Assert.Equal(buyerCustomer.CustomerCode, fetchedLead.CustomerCode);
        Assert.Equal(LeadStatuses.Qualified, fetchedLead.Status);

        await using (var tenantDb = CreateTenantADbContext())
        {
            Assert.True(await tenantDb.BuyerInquiries.AnyAsync(x => x.BuyerInquiryId == childIds.InquiryId && x.LeadId == buyerLead.LeadId));
            Assert.True(await tenantDb.CustomerInteractions.AnyAsync(x => x.CustomerInteractionId == childIds.InteractionId && x.LeadId == buyerLead.LeadId));
            Assert.True(await tenantDb.FollowUpActivities.AnyAsync(x => x.FollowUpActivityId == childIds.FollowUpId && x.LeadId == buyerLead.LeadId));
        }

        var duplicateResponse = await agentClient.PostAsync($"{LeadsBasePath}/{buyerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var archiveResponse = await agentClient.PatchAsync($"{LeadsBasePath}/{buyerLead.LeadId}/archive", content: null);
        Assert.Equal(HttpStatusCode.Conflict, archiveResponse.StatusCode);

        var changeTypePayload = new LeadEndpoints.UpdateLeadRequest
        {
            LeadCode = buyerLead.LeadCode,
            LeadType = LeadTypes.Seller,
            FirstName = buyerLead.FirstName,
            LastName = buyerLead.LastName,
            Email = buyerLead.Email,
            PhoneNumber = buyerLead.PhoneNumber,
            Status = LeadStatuses.Qualified
        };
        var changeTypeResponse = await agentClient.PutAsJsonAsync($"{LeadsBasePath}/{buyerLead.LeadId}", changeTypePayload);
        Assert.Equal(HttpStatusCode.Conflict, changeTypeResponse.StatusCode);
    }

    [Fact]
    public async Task Agent_CannotConvertNonQualifiedLeads_AndNoCustomerIsCreated()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var leads = new[]
        {
            await InsertLeadAsync($"INT-NEW-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.New, agentA.UserId),
            await InsertLeadAsync($"INT-CON-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Contacted, agentA.UserId),
            await InsertLeadAsync($"INT-CLO-{Guid.NewGuid():N}"[..16], LeadTypes.Seller, LeadStatuses.Closed, agentA.UserId),
            await InsertLeadAsync($"INT-LST-{Guid.NewGuid():N}"[..16], LeadTypes.Seller, LeadStatuses.Lost, agentA.UserId)
        };

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        await using var tenantDb = CreateTenantADbContext();

        foreach (var lead in leads)
        {
            var convertResponse = await agentClient.PostAsync($"{LeadsBasePath}/{lead.LeadId}/convert", content: null);
            Assert.Equal(HttpStatusCode.Conflict, convertResponse.StatusCode);

            var byLeadResponse = await agentClient.GetAsync($"{CustomersBasePath}/by-lead/{lead.LeadId}");
            Assert.Equal(HttpStatusCode.NotFound, byLeadResponse.StatusCode);

            Assert.False(await tenantDb.Customers.AnyAsync(c => c.LeadId == lead.LeadId));
        }
    }

    [Fact]
    public async Task Agent_CannotConvertInactiveLead_AndNoCustomerIsCreated()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var inactiveLead = await InsertLeadAsync(
            $"INT-INA-{Guid.NewGuid():N}"[..16],
            LeadTypes.Buyer,
            LeadStatuses.Qualified,
            agentA.UserId,
            isActive: false);

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        var convertResponse = await agentClient.PostAsync($"{LeadsBasePath}/{inactiveLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Conflict, convertResponse.StatusCode);

        await using var tenantDb = CreateTenantADbContext();
        Assert.False(await tenantDb.Customers.AnyAsync(c => c.LeadId == inactiveLead.LeadId));
    }

    [Fact]
    public async Task Authorization_Ownership_And_CrossCompanyIsolation_AreEnforcedForConversionAndCustomers()
    {
        var agent1 = _fixture.SeededData.CompanyAAgent;
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent2 = await CreateSecondAgentInCompanyAAsync("iso");

        var lead1 = await InsertLeadAsync($"INT-OWN-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agent1.UserId);
        var leadForAdminAttempt = await InsertLeadAsync($"INT-ADM-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agent1.UserId);

        using var anonymousClient = _fixture.Factory.CreateClient();
        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);
        using var companyBAdminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyBAdmin);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.PostAsync($"{LeadsBasePath}/{lead1.LeadId}/convert", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminAClient.PostAsync($"{LeadsBasePath}/{leadForAdminAttempt.LeadId}/convert", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.PostAsync($"{LeadsBasePath}/{lead1.LeadId}/convert", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBAdminClient.PostAsync($"{LeadsBasePath}/{lead1.LeadId}/convert", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await adminAClient.GetAsync($"{CustomersBasePath}/by-lead/{leadForAdminAttempt.LeadId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{CustomersBasePath}/by-lead/{leadForAdminAttempt.LeadId}")).StatusCode);

        var convertOk = await agent1Client.PostAsync($"{LeadsBasePath}/{lead1.LeadId}/convert", null);
        Assert.Equal(HttpStatusCode.Created, convertOk.StatusCode);
        var created = await convertOk.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.NotNull(created);

        Assert.Equal(HttpStatusCode.OK, (await adminAClient.GetAsync($"{CustomersBasePath}/{created!.CustomerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent1Client.GetAsync($"{CustomersBasePath}/by-lead/{lead1.LeadId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{CustomersBasePath}/{created.CustomerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent2Client.GetAsync($"{CustomersBasePath}/by-lead/{lead1.LeadId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await companyBAdminClient.GetAsync($"{CustomersBasePath}/{created.CustomerId}")).StatusCode);

        var agent2List = await agent2Client.GetFromJsonAsync<CustomerEndpoints.PaginatedCustomersResponse>(CustomersBasePath, JsonOptions);
        Assert.NotNull(agent2List);
        Assert.DoesNotContain(agent2List!.Items, c => c.CustomerId == created.CustomerId);
    }

    [Fact]
    public async Task AdminReassignment_SynchronizesCustomerOwnership_AndUpdatesAgentAccess()
    {
        var agent1 = _fixture.SeededData.CompanyAAgent;
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agent2 = await CreateSecondAgentInCompanyAAsync("sync");

        var lead = await InsertLeadAsync($"INT-SYN-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agent1.UserId);

        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agent1Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent1);
        using var agent2Client = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent2);

        var convertResponse = await agent1Client.PostAsync($"{LeadsBasePath}/{lead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, convertResponse.StatusCode);

        var created = await convertResponse.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal(agent1.UserId, created!.ConvertedByUserId);

        var assignResponse = await adminAClient.PatchAsJsonAsync(
            $"{LeadsBasePath}/{lead.LeadId}/assign",
            new LeadEndpoints.AssignLeadRequest { AssignedAgentUserId = agent2.UserId });

        Assert.Equal(HttpStatusCode.OK, assignResponse.StatusCode);
        var reassignedLead = await assignResponse.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.NotNull(reassignedLead);
        Assert.Equal(agent2.UserId, reassignedLead!.AssignedAgentUserId);

        await using (var tenantDb = CreateTenantADbContext())
        {
            var dbCustomer = await tenantDb.Customers
                .AsNoTracking()
                .SingleAsync(c => c.CustomerId == created.CustomerId);

            Assert.Equal(agent2.UserId, dbCustomer.AssignedAgentUserId);
            Assert.True(dbCustomer.UpdatedAt.HasValue);
            Assert.Equal(agent1.UserId, dbCustomer.ConvertedByUserId);
            Assert.Equal(created.ConvertedAt, DateTime.SpecifyKind(dbCustomer.ConvertedAt, DateTimeKind.Utc));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await agent1Client.GetAsync($"{CustomersBasePath}/{created.CustomerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent1Client.GetAsync($"{CustomersBasePath}/by-lead/{lead.LeadId}")).StatusCode);

        var agent1List = await agent1Client.GetFromJsonAsync<CustomerEndpoints.PaginatedCustomersResponse>(CustomersBasePath, JsonOptions);
        Assert.NotNull(agent1List);
        Assert.DoesNotContain(agent1List!.Items, c => c.CustomerId == created.CustomerId);

        var agent2GetResponse = await agent2Client.GetAsync($"{CustomersBasePath}/{created.CustomerId}");
        Assert.Equal(HttpStatusCode.OK, agent2GetResponse.StatusCode);
        var agent2Customer = await agent2GetResponse.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.NotNull(agent2Customer);
        Assert.Equal(agent2.UserId, agent2Customer!.AssignedAgentUserId);
        Assert.Equal(agent1.UserId, agent2Customer.ConvertedByUserId);
        Assert.Equal(created.ConvertedAt, agent2Customer.ConvertedAt);

        Assert.Equal(HttpStatusCode.OK, (await agent2Client.GetAsync($"{CustomersBasePath}/by-lead/{lead.LeadId}")).StatusCode);

        var agent2List = await agent2Client.GetFromJsonAsync<CustomerEndpoints.PaginatedCustomersResponse>(CustomersBasePath, JsonOptions);
        Assert.NotNull(agent2List);
        Assert.Contains(agent2List!.Items, c => c.CustomerId == created.CustomerId);
    }

    [Fact]
    public async Task DatabaseConstraint_EnforcesUniqueOneToOneCustomerPerLead()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var lead = await InsertLeadAsync($"INT-UNQ-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agentA.UserId);

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        var convertResponse = await agentClient.PostAsync($"{LeadsBasePath}/{lead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, convertResponse.StatusCode);

        await using (var tenantDb = CreateTenantADbContext())
        {
            Assert.Equal(1, await tenantDb.Customers.CountAsync(c => c.LeadId == lead.LeadId));

            var now = DateTime.UtcNow;
            tenantDb.Customers.Add(new Customer
            {
                CustomerCode = $"CUST-DUP-{Guid.NewGuid():N}"[..20],
                LeadId = lead.LeadId,
                CustomerType = CustomerTypes.Buyer,
                FirstName = "Duplicate",
                LastName = "Constraint",
                Email = "dup.constraint@test.invalid",
                AssignedAgentUserId = agentA.UserId,
                ConvertedByUserId = agentA.UserId,
                ConvertedAt = now,
                Status = CustomerStatuses.Active,
                CreatedAt = now
            });

            var dbException = await Assert.ThrowsAsync<DbUpdateException>(() => tenantDb.SaveChangesAsync());
            var sqlException = Assert.IsType<SqlException>(dbException.InnerException);
            Assert.Contains(sqlException.Number, new[] { 2601, 2627 });
        }

        await using (var verifyDb = CreateTenantADbContext())
        {
            Assert.Equal(1, await verifyDb.Customers.CountAsync(c => c.LeadId == lead.LeadId));
        }
    }

    [Fact]
    public async Task ConcurrentConversionRequests_AllowExactlyOneCustomerCreation()
    {
        var agentA = _fixture.SeededData.CompanyAAgent;
        var lead = await InsertLeadAsync($"INT-CONC-{Guid.NewGuid():N}"[..16], LeadTypes.Buyer, LeadStatuses.Qualified, agentA.UserId);

        using var client1 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var client2 = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        var task1 = client1.PostAsync($"{LeadsBasePath}/{lead.LeadId}/convert", null);
        var task2 = client2.PostAsync($"{LeadsBasePath}/{lead.LeadId}/convert", null);
        var responses = await Task.WhenAll(task1, task2);

        var codes = responses.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray();
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], codes);

        await using var tenantDb = CreateTenantADbContext();
        Assert.Equal(1, await tenantDb.Customers.CountAsync(c => c.LeadId == lead.LeadId));
    }
}
