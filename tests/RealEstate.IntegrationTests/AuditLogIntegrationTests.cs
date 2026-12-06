using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end SQL Server and HTTP integration tests for the append-only Audit Logs module.
/// Executes strictly against the isolated local named SQL Server instance (localhost\CRMINTEGTEST)
/// only when the four-variable integration DB gate is explicitly enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class AuditLogIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public AuditLogIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string CompanyAAuditLogsPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/audit-logs";

    private string CompanyBAuditLogsPath =>
        $"/companies/{_fixture.SeededData.CompanyBId}/databases/{_fixture.SeededData.CompanyBDatabaseId}/audit-logs";

    private string CompanyAUsersPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/users";

    private string CompanyAPropertiesPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/properties";

    private string CompanyALeadsPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/leads";

    private string CompanyACommissionRulesPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/commission-rules";

    private string CompanyACommissionsPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/commissions";

    private TenantCRMdbContext CreateTenantADbContext()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString())
            .Options;

        return new TenantCRMdbContext(options);
    }

    [Fact]
    public async Task Mutations_RecordAccurateAuditLogs_WithoutExposingSensitiveFields()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var uniq = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        adminClient.DefaultRequestHeaders.TryAddWithoutValidation(
            AuditLogRecorder.CompanyDatabaseHeaderName,
            _fixture.SeededData.CompanyADatabaseId.ToString());

        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        // 1. Admin creates a new user and resets its password — never persist password/token secrets
        string secretCreatePw = $"SecretPw!9a_{uniq}";
        string secretResetPw = $"ResetPw!9b_{uniq}";
        var createUserResp = await adminClient.PostAsJsonAsync(CompanyAUsersPath, new
        {
            firstName = "Audit",
            lastName = $"Agent{uniq}",
            email = $"audit.user.{uniq.ToLowerInvariant()}@test.invalid",
            phoneNumber = "+639171234567",
            password = secretCreatePw,
            role = AppRoles.Agent
        });
        Assert.Equal(HttpStatusCode.Created, createUserResp.StatusCode);
        var createdUser = await createUserResp.Content.ReadFromJsonAsync<UserEndpoints.UserResponse>(JsonOptions);
        Assert.NotNull(createdUser);

        var resetResp = await adminClient.PostAsJsonAsync($"{CompanyAUsersPath}/{createdUser!.Id}/reset-password", new
        {
            newPassword = secretResetPw
        });
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        // 2. Admin creates and updates a property — verifies actor identity + changed-fields diff
        var createPropResp = await adminClient.PostAsJsonAsync(CompanyAPropertiesPath, new
        {
            propertyCode = $"PRP-AUD-{uniq}",
            propertyName = $"Audit Villa {uniq}",
            propertyType = "House",
            address = "101 Audit Trail Ave",
            price = 4_500_000m,
            description = "Initial audit listing"
        });
        Assert.Equal(HttpStatusCode.Created, createPropResp.StatusCode);
        var createdProp = await createPropResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(createdProp);

        var updatePropResp = await adminClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{createdProp!.PropertyId}", new
        {
            propertyCode = createdProp.PropertyCode,
            propertyName = $"Audit Villa {uniq} Renovated",
            propertyType = createdProp.PropertyType,
            address = createdProp.Address,
            price = 4_950_000m,
            description = createdProp.Description,
            assignedAgentUserId = createdProp.AssignedAgentUserId
        });
        Assert.Equal(HttpStatusCode.OK, updatePropResp.StatusCode);

        // 3. Agent creates and updates a lead — verifies Agent actor identity + changed-fields diff
        var createLeadResp = await agentClient.PostAsJsonAsync(CompanyALeadsPath, new
        {
            leadCode = $"LD-AUD-{uniq}",
            leadType = LeadTypes.Buyer,
            firstName = "Audit",
            lastName = $"Lead{uniq}",
            email = $"audit.lead.{uniq.ToLowerInvariant()}@test.invalid",
            status = LeadStatuses.New,
            notes = "Initial lead note"
        });
        Assert.Equal(HttpStatusCode.Created, createLeadResp.StatusCode);
        using var createdLeadDoc = JsonDocument.Parse(await createLeadResp.Content.ReadAsStringAsync());
        int createdLeadId = createdLeadDoc.RootElement.GetProperty("leadId").GetInt32();

        var updateLeadResp = await agentClient.PutAsJsonAsync($"{CompanyALeadsPath}/{createdLeadId}", new
        {
            leadCode = $"LD-AUD-{uniq}",
            leadType = LeadTypes.Buyer,
            firstName = "Audit",
            lastName = $"Lead{uniq}",
            email = $"audit.lead.{uniq.ToLowerInvariant()}@test.invalid",
            status = LeadStatuses.Contacted,
            notes = "Followed up with buyer"
        });
        Assert.Equal(HttpStatusCode.OK, updateLeadResp.StatusCode);

        // 4. Query audit logs as Company A Admin and inspect recorded rows
        var listResp = await adminClient.GetAsync($"{CompanyAAuditLogsPath}?page=1&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var list = await listResp.Content.ReadFromJsonAsync<AuditLogEndpoints.PaginatedAuditLogsResponse>(JsonOptions);
        Assert.NotNull(list);

        var userCreateItem = Assert.Single(list!.Items, i =>
            i.Action == AuditActions.UserCreated &&
            i.EntityType == AuditEntityTypes.User &&
            i.EntityId == createdUser.Id);
        Assert.Equal(adminA.UserId, userCreateItem.ActorUserId);
        Assert.Equal(AppRoles.Admin, userCreateItem.ActorRole);

        var userResetItem = Assert.Single(list.Items, i =>
            i.Action == AuditActions.UserPasswordReset &&
            i.EntityType == AuditEntityTypes.User &&
            i.EntityId == createdUser.Id);

        var propUpdateItem = Assert.Single(list.Items, i =>
            i.Action == AuditActions.PropertyUpdated &&
            i.EntityType == AuditEntityTypes.Property &&
            i.EntityId == createdProp.PropertyId.ToString());
        Assert.Equal(adminA.UserId, propUpdateItem.ActorUserId);
        Assert.Equal(AppRoles.Admin, propUpdateItem.ActorRole);
        Assert.True(propUpdateItem.HasFieldChanges);

        var leadUpdateItem = Assert.Single(list.Items, i =>
            i.Action == AuditActions.LeadUpdated &&
            i.EntityType == AuditEntityTypes.Lead &&
            i.EntityId == createdLeadId.ToString());
        Assert.Equal(agentA.UserId, leadUpdateItem.ActorUserId);
        Assert.Equal(AppRoles.Agent, leadUpdateItem.ActorRole);
        Assert.True(leadUpdateItem.HasFieldChanges);

        var leadUpdateDetail = await adminClient.GetFromJsonAsync<AuditLogEndpoints.AuditLogDetailResponse>(
            $"{CompanyAAuditLogsPath}/{leadUpdateItem.AuditLogId}", JsonOptions);
        Assert.NotNull(leadUpdateDetail);
        Assert.Contains("\"Status\":\"New\"", leadUpdateDetail!.OldValues);
        Assert.Contains("\"Status\":\"Contacted\"", leadUpdateDetail.NewValues);
        Assert.DoesNotContain("Email", leadUpdateDetail.OldValues);

        var userCreateDetail = await adminClient.GetFromJsonAsync<AuditLogEndpoints.AuditLogDetailResponse>(
            $"{CompanyAAuditLogsPath}/{userCreateItem.AuditLogId}", JsonOptions);
        Assert.NotNull(userCreateDetail);
        Assert.DoesNotContain(secretCreatePw, userCreateDetail!.NewValues ?? string.Empty);
        Assert.DoesNotContain("Password", userCreateDetail.NewValues ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var userResetDetail = await adminClient.GetFromJsonAsync<AuditLogEndpoints.AuditLogDetailResponse>(
            $"{CompanyAAuditLogsPath}/{userResetItem.AuditLogId}", JsonOptions);
        Assert.NotNull(userResetDetail);
        Assert.DoesNotContain(secretResetPw, userResetDetail!.Description);
        Assert.Null(userResetDetail.NewValues);

        var propUpdateDetail = await adminClient.GetFromJsonAsync<AuditLogEndpoints.AuditLogDetailResponse>(
            $"{CompanyAAuditLogsPath}/{propUpdateItem.AuditLogId}", JsonOptions);
        Assert.NotNull(propUpdateDetail);
        Assert.Contains("\"PropertyName\"", propUpdateDetail!.OldValues);
        Assert.Contains("\"Price\"", propUpdateDetail.OldValues);
        Assert.Contains("4950000", propUpdateDetail.NewValues);
        Assert.DoesNotContain("Address", propUpdateDetail.OldValues);
        Assert.Equal(DateTimeKind.Utc, propUpdateDetail.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task ReadOnlyGetRequestsAndCommissionPreview_DoNotCreateAuditLogs()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var uniq = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);

        // Seed an active CommissionRule + Won SalesOpportunity so /commissions/preview returns 200 OK
        var ruleResp = await adminClient.PostAsJsonAsync(CompanyACommissionRulesPath, new
        {
            name = $"Audit Preview Rule {uniq}",
            ratePercent = 3.0m,
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        int opportunityId;
        await using (var tenantDb = CreateTenantADbContext())
        {
            var now = DateTime.UtcNow;
            var property = new Property
            {
                PropertyCode = $"PRP-PRV-{uniq}",
                PropertyName = $"Preview Property {uniq}",
                PropertyType = "Condominium",
                Address = "500 Preview St",
                Price = 2_000_000m,
                AssignedAgentUserId = agentA.UserId,
                ListingStatus = PropertyListingStatuses.Published,
                PublishedAt = now,
                IsActive = true,
                CreatedAt = now
            };
            var lead = new Lead
            {
                LeadCode = $"LD-PRV-{uniq}",
                LeadType = LeadTypes.Buyer,
                FirstName = "Preview",
                LastName = $"Buyer{uniq}",
                Email = $"preview.{uniq.ToLowerInvariant()}@test.invalid",
                Status = LeadStatuses.Qualified,
                Source = "IntegrationTest",
                AssignedAgentUserId = agentA.UserId,
                AssignedAt = now,
                IsActive = true,
                CreatedAt = now
            };
            tenantDb.Properties.Add(property);
            tenantDb.Leads.Add(lead);
            await tenantDb.SaveChangesAsync();

            var opp = new SalesOpportunity
            {
                OpportunityCode = $"OPP-PRV-{uniq}",
                Title = $"Preview Opp {uniq}",
                LeadId = lead.LeadId,
                PropertyId = property.PropertyId,
                AssignedAgentUserId = agentA.UserId,
                AssignedAt = now,
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = now,
                EstimatedValue = 2_000_000m,
                ClosedAt = now,
                ClosedAmount = 2_000_000m,
                IsActive = true,
                CreatedAt = now
            };
            tenantDb.SalesOpportunities.Add(opp);
            await tenantDb.SaveChangesAsync();

            tenantDb.Offers.Add(new Offer
            {
                OfferCode = $"OFR-PRV-{uniq}",
                SalesOpportunityId = opp.SalesOpportunityId,
                OfferAmount = 2_000_000m,
                Status = OfferStatuses.Accepted,
                SubmittedAt = now,
                RespondedAt = now,
                IsActive = true,
                CreatedAt = now
            });
            await tenantDb.SaveChangesAsync();
            opportunityId = opp.SalesOpportunityId;
        }

        int countBefore;
        await using (var tenantDb = CreateTenantADbContext())
        {
            countBefore = await tenantDb.AuditLogs.CountAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync(CompanyAPropertiesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync(CompanyALeadsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync(CompanyAAuditLogsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync(
            $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/dashboard/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"{CompanyACommissionsPath}/preview",
            new { salesOpportunityId = opportunityId })).StatusCode);

        await using (var tenantDb = CreateTenantADbContext())
        {
            int countAfter = await tenantDb.AuditLogs.CountAsync();
            Assert.Equal(countBefore, countAfter);
        }
    }

    [Fact]
    public async Task Endpoints_EnforceAdminOnly_CompanyAndTenantIsolation_Filtering_AndAppendOnly()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var adminB = _fixture.SeededData.CompanyBAdmin;
        var uniq = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var adminBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminB);

        // Agent creates a Lead in Company A to generate a searchable audit log entry
        var leadResp = await agentAClient.PostAsJsonAsync(CompanyALeadsPath, new
        {
            leadType = LeadTypes.Buyer,
            firstName = "Iso",
            lastName = $"Lead{uniq}",
            email = $"iso.lead.{uniq.ToLowerInvariant()}@test.invalid",
            status = LeadStatuses.New
        });
        Assert.Equal(HttpStatusCode.Created, leadResp.StatusCode);
        using var leadDoc = JsonDocument.Parse(await leadResp.Content.ReadAsStringAsync());
        string generatedLeadCode = leadDoc.RootElement.GetProperty("leadCode").GetString()!;

        var filteredResp = await adminAClient.GetFromJsonAsync<AuditLogEndpoints.PaginatedAuditLogsResponse>(
            $"{CompanyAAuditLogsPath}?entityType={AuditEntityTypes.Lead}&action={AuditActions.LeadCreated}&actorUserId={Uri.EscapeDataString(agentA.UserId)}&search={Uri.EscapeDataString(generatedLeadCode)}",
            JsonOptions);
        Assert.NotNull(filteredResp);
        var entry = Assert.Single(filteredResp!.Items);
        Assert.Contains(filteredResp.AvailableActors, a => a.UserId == agentA.UserId);

        // Agent gets 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.GetAsync(CompanyAAuditLogsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.GetAsync($"{CompanyAAuditLogsPath}/{entry.AuditLogId}")).StatusCode);

        // Cross-company Admin gets 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync(CompanyAAuditLogsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync($"{CompanyAAuditLogsPath}/{entry.AuditLogId}")).StatusCode);

        // Cross-company database ID tampering under Company A returns 404 Not Found
        string tamperedDbPath = $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyBDatabaseId}/audit-logs";
        Assert.Equal(HttpStatusCode.NotFound, (await adminAClient.GetAsync(tamperedDbPath)).StatusCode);

        // Tenant DB B isolation: Company B does not see Company A audit log items
        var companyBLogs = await adminBClient.GetFromJsonAsync<AuditLogEndpoints.PaginatedAuditLogsResponse>(
            $"{CompanyBAuditLogsPath}?search={Uri.EscapeDataString(generatedLeadCode)}",
            JsonOptions);
        Assert.NotNull(companyBLogs);
        Assert.Empty(companyBLogs!.Items);

        // Append-only enforcement: write verbs are not exposed
        var postResp = await adminAClient.PostAsJsonAsync(CompanyAAuditLogsPath, new { action = "Fake" });
        var putResp = await adminAClient.PutAsJsonAsync($"{CompanyAAuditLogsPath}/{entry.AuditLogId}", new { description = "Tamper" });
        var patchResp = await adminAClient.PatchAsync($"{CompanyAAuditLogsPath}/{entry.AuditLogId}", JsonContent.Create(new { description = "Tamper" }));
        var deleteResp = await adminAClient.DeleteAsync($"{CompanyAAuditLogsPath}/{entry.AuditLogId}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, postResp.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, putResp.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, patchResp.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteResp.StatusCode);
    }
}
