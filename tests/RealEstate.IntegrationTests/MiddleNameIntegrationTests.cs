using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Endpoints;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end SQL Server and HTTP tests for optional MiddleName support across users, agents, leads, and customer conversions.
/// Executes strictly against the isolated local SQL Server test instance when enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class MiddleNameIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public MiddleNameIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string UsersBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/users";

    private string AgentsBasePath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/agents";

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

    [Fact]
    public async Task Admin_CanCreateAndEditUser_WithAndWithoutMiddleName_AndSearchAgentsAndAuthMeReflectIt()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        string tag = Guid.NewGuid().ToString("N")[..8];
        string agentEmail = $"mid.agent.{tag}@test.invalid";

        // 1. Create Agent WITH MiddleName
        var createWithMiddle = await adminClient.PostAsJsonAsync(UsersBasePath, new UserEndpoints.CreateUserRequest
        {
            FirstName = "Gabriel",
            MiddleName = "  Santos  ",
            LastName = "Mendoza",
            Email = agentEmail,
            PhoneNumber = "+63 917 555 0101",
            Password = $"MidTest!1_{tag}",
            Role = AppRoles.Agent,
        });
        Assert.Equal(HttpStatusCode.Created, createWithMiddle.StatusCode);

        var createdUser = await createWithMiddle.Content.ReadFromJsonAsync<UserEndpoints.UserResponse>(JsonOptions);
        Assert.NotNull(createdUser);
        Assert.Equal("Santos", createdUser!.MiddleName);

        var fetchedUser = await adminClient.GetFromJsonAsync<UserEndpoints.UserResponse>($"{UsersBasePath}/{createdUser.Id}", JsonOptions);
        Assert.NotNull(fetchedUser);
        Assert.Equal("Santos", fetchedUser!.MiddleName);

        // Verify /auth/login and /auth/me both return MiddleName for the newly created user.
        var anonymousClient = _fixture.Factory.CreateClient();
        var loginResp = await anonymousClient.PostAsJsonAsync("/auth/login", new AuthEndpoints.LoginRequest
        {
            Email = agentEmail,
            Password = $"MidTest!1_{tag}",
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var loginPayload = await loginResp.Content.ReadFromJsonAsync<AuthEndpoints.LoginResponse>(JsonOptions);
        Assert.NotNull(loginPayload);
        Assert.Equal("Santos", loginPayload!.User.MiddleName);

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/auth/me");
        meRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", loginPayload.AccessToken);
        var meResp = await anonymousClient.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

        var mePayload = await meResp.Content.ReadFromJsonAsync<AuthEndpoints.CurrentUserResponse>(JsonOptions);
        Assert.NotNull(mePayload);
        Assert.Equal("Santos", mePayload!.User.MiddleName);

        // 2. Verify /agents search & FullName formatting with MiddleName
        var agentsByMiddle = await adminClient.GetFromJsonAsync<List<UserEndpoints.AgentDirectoryItemResponse>>(
            $"{AgentsBasePath}?search=Santos",
            JsonOptions);
        Assert.NotNull(agentsByMiddle);
        var matchedAgent = agentsByMiddle!.FirstOrDefault(a => a.Id == createdUser.Id);
        Assert.NotNull(matchedAgent);
        Assert.Equal("Santos", matchedAgent!.MiddleName);
        Assert.Equal("Gabriel Santos Mendoza", matchedAgent.FullName);

        // Searching "First Last" still matches an agent who has a MiddleName.
        var agentsByFirstLast = await adminClient.GetFromJsonAsync<List<UserEndpoints.AgentDirectoryItemResponse>>(
            $"{AgentsBasePath}?search={Uri.EscapeDataString("Gabriel Mendoza")}",
            JsonOptions);
        Assert.Contains(agentsByFirstLast!, a => a.Id == createdUser.Id);

        // 3. Edit Agent to clear MiddleName (blank -> null) and verify FullName has no double space.
        var clearMiddleResp = await adminClient.PutAsJsonAsync($"{UsersBasePath}/{createdUser.Id}", new UserEndpoints.UpdateUserRequest
        {
            FirstName = "Gabriel",
            MiddleName = "   ",
            LastName = "Mendoza",
            Email = agentEmail,
            PhoneNumber = "+63 917 555 0101",
            Role = AppRoles.Agent,
        });
        Assert.Equal(HttpStatusCode.OK, clearMiddleResp.StatusCode);

        var updatedNoMiddle = await clearMiddleResp.Content.ReadFromJsonAsync<UserEndpoints.UserResponse>(JsonOptions);
        Assert.NotNull(updatedNoMiddle);
        Assert.Null(updatedNoMiddle!.MiddleName);

        var refreshedAgents = await adminClient.GetFromJsonAsync<List<UserEndpoints.AgentDirectoryItemResponse>>(
            $"{AgentsBasePath}?search={Uri.EscapeDataString(agentEmail)}",
            JsonOptions);
        var noMiddleAgent = refreshedAgents!.Single(a => a.Id == createdUser.Id);
        Assert.Null(noMiddleAgent.MiddleName);
        Assert.Equal("Gabriel Mendoza", noMiddleAgent.FullName);
    }

    [Fact]
    public async Task Agent_CanCreateEditAndConvertBuyerAndSellerLeads_WithAndWithoutMiddleName()
    {
        var agent = _fixture.SeededData.CompanyAAgent;
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agent);
        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        // 1. Create Buyer Lead WITH MiddleName
        var buyerCreateResp = await agentClient.PostAsJsonAsync(LeadsBasePath, new LeadEndpoints.CreateLeadRequest
        {
            LeadCode = $"MID-B-{tag}",
            LeadType = LeadTypes.Buyer,
            FirstName = "Clarissa",
            MiddleName = "  Villanueva ",
            LastName = "Reyes",
            Email = $"clarissa.{tag.ToLowerInvariant()}@test.invalid",
            Status = LeadStatuses.Qualified,
        });
        Assert.Equal(HttpStatusCode.Created, buyerCreateResp.StatusCode);
        var buyerLead = await buyerCreateResp.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.NotNull(buyerLead);
        Assert.Equal("Villanueva", buyerLead!.MiddleName);

        // 2. Create Seller Lead WITHOUT MiddleName, then edit it to add MiddleName
        var sellerCreateResp = await agentClient.PostAsJsonAsync(LeadsBasePath, new LeadEndpoints.CreateLeadRequest
        {
            LeadCode = $"MID-S-{tag}",
            LeadType = LeadTypes.Seller,
            FirstName = "Marco",
            MiddleName = null,
            LastName = "Tolentino",
            Email = $"marco.{tag.ToLowerInvariant()}@test.invalid",
            Status = LeadStatuses.Qualified,
        });
        Assert.Equal(HttpStatusCode.Created, sellerCreateResp.StatusCode);
        var sellerLead = await sellerCreateResp.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.NotNull(sellerLead);
        Assert.Null(sellerLead!.MiddleName);

        var sellerEditResp = await agentClient.PutAsJsonAsync($"{LeadsBasePath}/{sellerLead.LeadId}", new LeadEndpoints.UpdateLeadRequest
        {
            LeadCode = sellerLead.LeadCode,
            LeadType = LeadTypes.Seller,
            FirstName = "Marco",
            MiddleName = "Bautista",
            LastName = "Tolentino",
            Email = sellerLead.Email,
            Status = LeadStatuses.Qualified,
        });
        Assert.Equal(HttpStatusCode.OK, sellerEditResp.StatusCode);
        var updatedSeller = await sellerEditResp.Content.ReadFromJsonAsync<LeadEndpoints.LeadResponse>(JsonOptions);
        Assert.Equal("Bautista", updatedSeller!.MiddleName);

        // 3. Convert both Leads to Customers and verify MiddleName is preserved on Customer responses & DB
        var buyerConvert = await agentClient.PostAsync($"{LeadsBasePath}/{buyerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, buyerConvert.StatusCode);
        var buyerCustomer = await buyerConvert.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.Equal("Villanueva", buyerCustomer!.MiddleName);

        var sellerConvert = await agentClient.PostAsync($"{LeadsBasePath}/{sellerLead.LeadId}/convert", content: null);
        Assert.Equal(HttpStatusCode.Created, sellerConvert.StatusCode);
        var sellerCustomer = await sellerConvert.Content.ReadFromJsonAsync<CustomerEndpoints.CustomerResponse>(JsonOptions);
        Assert.Equal("Bautista", sellerCustomer!.MiddleName);

        // Search Customers by MiddleName and by "First Last"
        var custByMiddle = await agentClient.GetFromJsonAsync<CustomerEndpoints.PaginatedCustomersResponse>(
            $"{CustomersBasePath}?search=Villanueva",
            JsonOptions);
        Assert.Contains(custByMiddle!.Items, c => c.CustomerId == buyerCustomer.CustomerId);

        var custByFirstLast = await agentClient.GetFromJsonAsync<CustomerEndpoints.PaginatedCustomersResponse>(
            $"{CustomersBasePath}?search={Uri.EscapeDataString("Marco Tolentino")}",
            JsonOptions);
        Assert.Contains(custByFirstLast!.Items, c => c.CustomerId == sellerCustomer.CustomerId);

        // Verify null MiddleName legacy-style Lead still retrieves cleanly
        await using var tenantDb = CreateTenantADbContext();
        var legacyLead = new Lead
        {
            LeadCode = $"MID-N-{tag}",
            LeadType = LeadTypes.Buyer,
            FirstName = "Legacy",
            MiddleName = null,
            LastName = "Client",
            Email = $"legacy.{tag.ToLowerInvariant()}@test.invalid",
            Status = LeadStatuses.New,
            AssignedAgentUserId = agent.UserId,
            AssignedAt = DateTime.UtcNow,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        tenantDb.Leads.Add(legacyLead);
        await tenantDb.SaveChangesAsync();

        var fetchedLegacy = await agentClient.GetFromJsonAsync<LeadEndpoints.LeadResponse>($"{LeadsBasePath}/{legacyLead.LeadId}", JsonOptions);
        Assert.NotNull(fetchedLegacy);
        Assert.Null(fetchedLegacy!.MiddleName);
    }
}
