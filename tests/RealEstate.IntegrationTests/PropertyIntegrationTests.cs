using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RealEstate.api.Endpoints;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// End-to-end HTTP and SQL Server integration tests for the Properties module.
/// Executes strictly against isolated ephemeral databases on localhost\CRMINTEGTEST
/// via IntegrationTestFixture.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class PropertyIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public PropertyIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string CompanyAPropertiesPath =>
        $"/companies/{_fixture.SeededData.CompanyAId}/databases/{_fixture.SeededData.CompanyADatabaseId}/properties";

    private string CompanyBPropertiesPath =>
        $"/companies/{_fixture.SeededData.CompanyBId}/databases/{_fixture.SeededData.CompanyBDatabaseId}/properties";

    [Fact]
    public async Task AdminWorkflow_CreateUpdateReviewPublishUnpublishAndArchive_SucceedsWithExpectedTransitions()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var uniq = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);

        // 1. Create property -> starts as Draft and active
        var createResp = await adminClient.PostAsJsonAsync(CompanyAPropertiesPath, new
        {
            propertyName = $"Integration Villa {uniq}",
            propertyType = "House & Lot",
            address = "42 Integration Way, Makati City",
            price = 7_500_000m,
            description = "Initial draft listing",
            assignedAgentUserId = agentA.UserId
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal(PropertyListingStatuses.Draft, created!.ListingStatus);
        Assert.True(created.IsActive);
        Assert.StartsWith("PROP-", created.PropertyCode, StringComparison.OrdinalIgnoreCase);

        // 2. Retrieve list & details
        var listAfterCreate = await adminClient.GetFromJsonAsync<List<PropertyEndpoints.PropertyResponse>>(
            CompanyAPropertiesPath, JsonOptions);
        Assert.NotNull(listAfterCreate);
        Assert.Contains(listAfterCreate!, p => p.PropertyId == created.PropertyId);

        var detailResp = await adminClient.GetAsync($"{CompanyAPropertiesPath}/{created.PropertyId}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var details = await detailResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(details);
        Assert.Equal(created.PropertyCode, details!.PropertyCode);

        // 3. Update Draft property -> stays Draft
        var updateDraftResp = await adminClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}", new
        {
            propertyName = $"Integration Villa {uniq} Updated",
            propertyType = "House & Lot",
            address = "42 Integration Way, Makati City",
            price = 8_250_000m,
            description = "Updated draft details",
            assignedAgentUserId = agentA.UserId
        });
        Assert.Equal(HttpStatusCode.OK, updateDraftResp.StatusCode);
        var updatedDraft = await updateDraftResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(updatedDraft);
        Assert.Equal(PropertyListingStatuses.Draft, updatedDraft!.ListingStatus);
        Assert.Equal(8_250_000m, updatedDraft.Price);

        // 4. Submit for review -> PendingReview; editing is blocked (409 Conflict)
        var submitResp = await adminClient.PatchAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
        var pending = await submitResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(pending);
        Assert.Equal(PropertyListingStatuses.PendingReview, pending!.ListingStatus);

        var editWhilePendingResp = await adminClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}", new
        {
            propertyName = "Blocked During Review",
            propertyType = "House & Lot",
            address = "42 Integration Way",
            price = 9_000_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, editWhilePendingResp.StatusCode);

        // 5. Reject with reason -> Rejected, then resubmit -> PendingReview
        var rejectResp = await adminClient.PatchAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/reject", new
        {
            rejectionReason = "Missing floor plan attachment",
            reviewNotes = "Please upload revised specs"
        });
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);
        var rejected = await rejectResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(rejected);
        Assert.Equal(PropertyListingStatuses.Rejected, rejected!.ListingStatus);
        Assert.Equal("Missing floor plan attachment", rejected.RejectionReason);

        var resubmitResp = await adminClient.PatchAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.OK, resubmitResp.StatusCode);
        var resubmitted = await resubmitResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.Equal(PropertyListingStatuses.PendingReview, resubmitted!.ListingStatus);

        // 6. Approve -> Approved
        var approveResp = await adminClient.PatchAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/approve", new
        {
            reviewNotes = "Verified and approved"
        });
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var approved = await approveResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(approved);
        Assert.Equal(PropertyListingStatuses.Approved, approved!.ListingStatus);
        Assert.NotNull(approved.ReviewedAt);

        // 7. Publish -> Published; editing is blocked (409 Conflict)
        var publishResp = await adminClient.PatchAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/publish", null);
        Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
        var published = await publishResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(published);
        Assert.Equal(PropertyListingStatuses.Published, published!.ListingStatus);
        Assert.NotNull(published.PublishedAt);

        var editWhilePublishedResp = await adminClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}", new
        {
            propertyName = "Blocked While Published",
            propertyType = "House & Lot",
            address = "42 Integration Way",
            price = 9_100_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, editWhilePublishedResp.StatusCode);

        // 8. Unpublish -> Unpublished; editing resets to Draft
        var unpublishResp = await adminClient.PatchAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/unpublish", null);
        Assert.Equal(HttpStatusCode.OK, unpublishResp.StatusCode);
        var unpublished = await unpublishResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(unpublished);
        Assert.Equal(PropertyListingStatuses.Unpublished, unpublished!.ListingStatus);

        var updateUnpublishedResp = await adminClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{created.PropertyId}", new
        {
            propertyName = $"Integration Villa {uniq} Re-edited",
            propertyType = "House & Lot",
            address = "42 Integration Way, Makati City",
            price = 8_500_000m,
            description = "Edited after unpublish"
        });
        Assert.Equal(HttpStatusCode.OK, updateUnpublishedResp.StatusCode);
        var resetToDraft = await updateUnpublishedResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(resetToDraft);
        Assert.Equal(PropertyListingStatuses.Draft, resetToDraft!.ListingStatus);

        // 9. Archive -> IsActive == false and excluded from active GET /
        var archiveResp = await adminClient.PatchAsync($"{CompanyAPropertiesPath}/{created.PropertyId}/archive", null);
        Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
        var archived = await archiveResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(archived);
        Assert.False(archived!.IsActive);

        var listAfterArchive = await adminClient.GetFromJsonAsync<List<PropertyEndpoints.PropertyResponse>>(
            CompanyAPropertiesPath, JsonOptions);
        Assert.NotNull(listAfterArchive);
        Assert.DoesNotContain(listAfterArchive!, p => p.PropertyId == created.PropertyId);
    }

    [Fact]
    public async Task RolePermissions_AndTenantIsolation_AreEnforcedAcrossPropertyEndpoints()
    {
        var adminA = _fixture.SeededData.CompanyAAdmin;
        var agentA = _fixture.SeededData.CompanyAAgent;
        var adminB = _fixture.SeededData.CompanyBAdmin;
        var uniq = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        using var adminAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminA);
        using var agentAClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, agentA);
        using var adminBClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, adminB);

        // Create one Draft property and one Published property in Company A
        var draftCreateResp = await adminAClient.PostAsJsonAsync(CompanyAPropertiesPath, new
        {
            propertyName = $"Agent Hidden Draft {uniq}",
            propertyType = "Condominium",
            address = "100 Draft St",
            price = 3_000_000m
        });
        Assert.Equal(HttpStatusCode.Created, draftCreateResp.StatusCode);
        var draftProp = await draftCreateResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(draftProp);

        var pubCreateResp = await adminAClient.PostAsJsonAsync(CompanyAPropertiesPath, new
        {
            propertyName = $"Agent Visible Pub {uniq}",
            propertyType = "Condominium",
            address = "200 Published Ave",
            price = 6_000_000m
        });
        Assert.Equal(HttpStatusCode.Created, pubCreateResp.StatusCode);
        var pubProp = await pubCreateResp.Content.ReadFromJsonAsync<PropertyEndpoints.PropertyResponse>(JsonOptions);
        Assert.NotNull(pubProp);

        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{CompanyAPropertiesPath}/{pubProp!.PropertyId}/submit-for-review", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsJsonAsync($"{CompanyAPropertiesPath}/{pubProp.PropertyId}/approve", new { reviewNotes = "OK" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminAClient.PatchAsync($"{CompanyAPropertiesPath}/{pubProp.PropertyId}/publish", null)).StatusCode);

        // Agent list sees Published, excludes Draft
        var agentList = await agentAClient.GetFromJsonAsync<List<PropertyEndpoints.PropertyResponse>>(
            CompanyAPropertiesPath, JsonOptions);
        Assert.NotNull(agentList);
        Assert.Contains(agentList!, p => p.PropertyId == pubProp.PropertyId);
        Assert.DoesNotContain(agentList!, p => p.PropertyId == draftProp!.PropertyId);

        // Agent filtering by Draft -> 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.GetAsync($"{CompanyAPropertiesPath}?listingStatus={PropertyListingStatuses.Draft}")).StatusCode);

        // Agent GET details: 404 NotFound for Draft, 200 OK for Published
        Assert.Equal(HttpStatusCode.NotFound, (await agentAClient.GetAsync($"{CompanyAPropertiesPath}/{draftProp!.PropertyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agentAClient.GetAsync($"{CompanyAPropertiesPath}/{pubProp.PropertyId}")).StatusCode);

        // Agent mutation endpoints -> 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PostAsJsonAsync(CompanyAPropertiesPath, new
        {
            propertyName = "Agent Blocked Create",
            propertyType = "Condominium",
            address = "1 Blocked St",
            price = 1_000_000m
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PutAsJsonAsync($"{CompanyAPropertiesPath}/{draftProp.PropertyId}", new
        {
            propertyName = "Agent Blocked Update",
            propertyType = "Condominium",
            address = "1 Blocked St",
            price = 1_000_000m
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PatchAsync($"{CompanyAPropertiesPath}/{draftProp.PropertyId}/submit-for-review", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PatchAsJsonAsync($"{CompanyAPropertiesPath}/{draftProp.PropertyId}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PatchAsJsonAsync($"{CompanyAPropertiesPath}/{draftProp.PropertyId}/reject", new { rejectionReason = "No" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PatchAsync($"{CompanyAPropertiesPath}/{pubProp.PropertyId}/unpublish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentAClient.PatchAsync($"{CompanyAPropertiesPath}/{draftProp.PropertyId}/archive", null)).StatusCode);

        // Cross-tenant isolation: Company B Admin accessing Company A routes -> 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync(CompanyAPropertiesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminBClient.GetAsync($"{CompanyAPropertiesPath}/{pubProp.PropertyId}")).StatusCode);

        // Company B tenant isolation: Company B's own property list does not include Company A's published listing
        var companyBList = await adminBClient.GetFromJsonAsync<List<PropertyEndpoints.PropertyResponse>>(
            CompanyBPropertiesPath, JsonOptions);
        Assert.NotNull(companyBList);
        Assert.DoesNotContain(companyBList!, p => p.PropertyId == pubProp.PropertyId);
    }
}
