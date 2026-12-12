using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerLoyaltyEndpointTests
{
    [Fact]
    public async Task MapCustomerLoyaltyEndpoints_EnforcesRoutesMethodsPoliciesAndNoDelete()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IAuthenticatedUserAccessor>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ICustomerLoyaltyEvaluationService>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IAuditLogRecorder>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        try
        {
            app.MapCustomerLoyaltyEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.Equal(10, endpoints.Count);

            foreach (var ep in endpoints)
            {
                var methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>();
                Assert.DoesNotContain("DELETE", methods);

                var auth = ep.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
                Assert.DoesNotContain(auth, a => string.Equals(a.Policy, AuthPolicies.SuperAdminOnly, StringComparison.Ordinal));
            }

            var expectedRoutes = new (string Route, string Method, bool RequireAdmin)[]
            {
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/tiers", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/tiers/initialize", "POST", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/tiers/{tierCode}", "PUT", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/summary", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/customers", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/loyalty", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/recalculate", "POST", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/loyalty/recalculate", "POST", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/recalculation-requests", "GET", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/recalculation-requests/retry", "POST", true)
            };

            foreach (var (route, method, requireAdmin) in expectedRoutes)
            {
                var matched = endpoints.Single(e =>
                    e.RoutePattern.RawText == route &&
                    (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false));

                var authPolicies = matched.Metadata
                    .GetOrderedMetadata<IAuthorizeData>()
                    .Select(a => a.Policy)
                    .ToList();

                if (requireAdmin)
                {
                    Assert.Contains(AuthPolicies.AdminOnly, authPolicies);
                }
                else
                {
                    Assert.DoesNotContain(AuthPolicies.AdminOnly, authPolicies);
                }
            }
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void LoyaltyReadAndTriggerEndpoints_FollowReadOnlyGetAndOutsideCallbackPostCommitArchitecture()
    {
        var repoRoot = LocateRepositoryRoot();
        var loyaltyEndpointsSource = File.ReadAllText(Path.Combine(repoRoot, "RealEstate.api", "Endpoints", "CustomerLoyaltyEndpoints.cs"));

        // H3: GET endpoints use read-only tier queries and never write via EnsureDefaultTiersInitializedAsync
        var tiersGetSection = ExtractSection(loyaltyEndpointsSource, "tenant.MapGet(\"/loyalty/tiers\"", "tenant.MapPost(\"/loyalty/tiers/initialize\"");
        var summaryGetSection = ExtractSection(loyaltyEndpointsSource, "tenant.MapGet(\"/loyalty/summary\"", "tenant.MapGet(\"/loyalty/customers\"");
        var directoryGetSection = ExtractSection(loyaltyEndpointsSource, "tenant.MapGet(\"/loyalty/customers\"", "tenant.MapGet(\"/customers/{customerId:int}/loyalty\"");
        var detailGetSection = ExtractSection(loyaltyEndpointsSource, "tenant.MapGet(\"/customers/{customerId:int}/loyalty\"", "tenant.MapPost(\"/loyalty/recalculate\"");
        var detailBuilderSection = ExtractSection(loyaltyEndpointsSource, "BuildCustomerDetailResponseAsync(", "private static string DetermineEligibility(");

        string[] readSections = [tiersGetSection, summaryGetSection, directoryGetSection, detailGetSection, detailBuilderSection];
        foreach (var section in readSections)
        {
            Assert.DoesNotContain("EnsureDefaultTiersInitializedAsync", section, StringComparison.Ordinal);
        }

        Assert.Contains("GetTierConfigsReadOnlyAsync", tiersGetSection, StringComparison.Ordinal);
        Assert.Contains("GetTierConfigsReadOnlyAsync", summaryGetSection, StringComparison.Ordinal);
        Assert.Contains("GetTierConfigsReadOnlyAsync", directoryGetSection, StringComparison.Ordinal);
        Assert.Contains("BuildCustomerDetailResponseAsync", detailGetSection, StringComparison.Ordinal);
        Assert.Contains("GetTierConfigsReadOnlyAsync", detailBuilderSection, StringComparison.Ordinal);

        // H1/M1: Every business trigger file enqueues inside transaction and processes post-commit AFTER ExecuteSerializableAsync
        string[] triggerFiles =
        [
            Path.Combine(repoRoot, "RealEstate.api", "Endpoints", "CustomerPaymentEndpoints.cs"),
            Path.Combine(repoRoot, "RealEstate.api", "Endpoints", "OfferEndpoints.cs"),
            Path.Combine(repoRoot, "RealEstate.api", "Endpoints", "SalesOpportunityEndpoints.cs"),
            Path.Combine(repoRoot, "RealEstate.api", "Endpoints", "LeadEndpoints.cs")
        ];

        foreach (var path in triggerFiles)
        {
            var source = File.ReadAllText(path);
            Assert.DoesNotContain("TryEvaluateCustomerPostCommitAsync", source, StringComparison.Ordinal);
            Assert.DoesNotContain("TryEvaluateLeadCustomerPostCommitAsync", source, StringComparison.Ordinal);
            Assert.Contains("TryProcessRecalculationRequestPostCommitAsync", source, StringComparison.Ordinal);
        }

        // C1-A & H1-C Option A: No timestamp-based subsuming or manual-recalc recovery claims
        var evalServiceSource = File.ReadAllText(Path.Combine(repoRoot, "RealEstate.api", "Services", "CustomerLoyaltyEvaluationService.cs"));
        Assert.DoesNotContain("CompleteSubsumedNonTenantRequestsAsync", loyaltyEndpointsSource, StringComparison.Ordinal);
        Assert.DoesNotContain("CompleteSubsumedNonTenantRequestsAsync", evalServiceSource, StringComparison.Ordinal);
        Assert.DoesNotContain("or POST /loyalty/recalculate", evalServiceSource, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(LoyaltyTierConfigDto))]
    [InlineData(typeof(InitializeLoyaltyTiersResponse))]
    [InlineData(typeof(LoyaltyRecalculationResponse))]
    [InlineData(typeof(UpdateLoyaltyTierConfigResponse))]
    [InlineData(typeof(LoyaltyRecalculationRequestDto))]
    [InlineData(typeof(LoyaltyRecalculationQueueResponse))]
    [InlineData(typeof(RetryLoyaltyRecalculationQueueResponse))]
    [InlineData(typeof(LoyaltyTierCountDto))]
    [InlineData(typeof(CustomerLoyaltySummaryResponse))]
    [InlineData(typeof(CustomerLoyaltyDirectoryItemDto))]
    [InlineData(typeof(PaginatedCustomerLoyaltyResponse))]
    [InlineData(typeof(NextTierProgressDto))]
    [InlineData(typeof(CustomerLoyaltyHistoryDto))]
    [InlineData(typeof(CustomerLoyaltyDetailResponse))]
    public void LoyaltyResponseDtos_NeverExposeSecretsOrConnectionDetails(Type dtoType)
    {
        var props = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var prop in props)
        {
            Assert.DoesNotContain("Password", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Secret", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Token", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ConnectionString", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Credential", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecurityStamp", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EncryptionKey", prop.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void EfModelAndMigration_ConfigureAllFourLoyaltyTablesIndexesForeignKeysAndConstraintsWithNoPendingDiffs()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelInspectionOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;

        var tierEntity = designModel.FindEntityType(typeof(LoyaltyTierConfig));
        var profileEntity = designModel.FindEntityType(typeof(CustomerLoyaltyProfile));
        var historyEntity = designModel.FindEntityType(typeof(CustomerLoyaltyHistory));
        var queueEntity = designModel.FindEntityType(typeof(LoyaltyRecalculationRequest));

        Assert.NotNull(tierEntity);
        Assert.NotNull(profileEntity);
        Assert.NotNull(historyEntity);
        Assert.NotNull(queueEntity);

        Assert.Equal("LoyaltyTierConfigs", tierEntity!.GetTableName());
        Assert.Equal("CustomerLoyaltyProfiles", profileEntity!.GetTableName());
        Assert.Equal("CustomerLoyaltyHistories", historyEntity!.GetTableName());
        Assert.Equal("LoyaltyRecalculationRequests", queueEntity!.GetTableName());

        foreach (var fk in profileEntity.GetForeignKeys()
                     .Concat(historyEntity.GetForeignKeys())
                     .Concat(queueEntity.GetForeignKeys()))
        {
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
        }

        Assert.Equal(18, tierEntity.FindProperty(nameof(LoyaltyTierConfig.MinimumVerifiedTransactionValue))!.GetPrecision());
        Assert.Equal(2, tierEntity.FindProperty(nameof(LoyaltyTierConfig.MinimumVerifiedTransactionValue))!.GetScale());
        Assert.Equal(18, profileEntity.FindProperty(nameof(CustomerLoyaltyProfile.VerifiedTransactionValue))!.GetPrecision());
        Assert.Equal(2, profileEntity.FindProperty(nameof(CustomerLoyaltyProfile.VerifiedTransactionValue))!.GetScale());
        Assert.Equal(18, historyEntity.FindProperty(nameof(CustomerLoyaltyHistory.VerifiedTransactionValue))!.GetPrecision());
        Assert.Equal(2, historyEntity.FindProperty(nameof(CustomerLoyaltyHistory.VerifiedTransactionValue))!.GetScale());

        var tierIndexes = tierEntity.GetIndexes().Select(i => i.GetDatabaseName()).ToList();
        Assert.Contains("UX_LoyaltyTierConfigs_TierCode", tierIndexes);
        Assert.Contains("UX_LoyaltyTierConfigs_TierRank", tierIndexes);

        var profileIndexes = profileEntity.GetIndexes().Select(i => i.GetDatabaseName()).ToList();
        Assert.Contains("UX_CustomerLoyaltyProfiles_CustomerId", profileIndexes);
        Assert.Contains("IX_CustomerLoyaltyProfiles_CurrentTierConfigId", profileIndexes);

        var historyIndexes = historyEntity.GetIndexes().Select(i => i.GetDatabaseName()).ToList();
        Assert.Contains("IX_CustomerLoyaltyHistories_CustomerId_ChangedAt", historyIndexes);

        var dedupIndex = queueEntity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_LoyaltyRecalculationRequests_ActiveDedupKey");
        Assert.True(dedupIndex.IsUnique);
        Assert.Equal("[Status] IN (N'Pending', N'Failed')", dedupIndex.GetFilter());
        var singleTenantIndex = queueEntity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll");
        Assert.True(singleTenantIndex.IsUnique);
        Assert.Equal("[Scope] = N'TenantAll' AND [Status] = N'Processing'", singleTenantIndex.GetFilter());
        Assert.Contains(queueEntity.GetIndexes(), i => i.GetDatabaseName() == "IX_LoyaltyRecalculationRequests_Status_RequestedAt");
        Assert.Contains(queueEntity.GetIndexes(), i => i.GetDatabaseName() == "IX_LoyaltyRecalculationRequests_Status_LockedUntilUtc");

        Assert.NotNull(queueEntity.FindProperty(nameof(LoyaltyRecalculationRequest.ClaimToken)));
        Assert.NotNull(queueEntity.FindProperty(nameof(LoyaltyRecalculationRequest.LockedUntilUtc)));
        var rowVersionProp = queueEntity.FindProperty(nameof(LoyaltyRecalculationRequest.RowVersion));
        Assert.NotNull(rowVersionProp);
        Assert.True(rowVersionProp!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersionProp.ValueGenerated);

        var tierChecks = tierEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_LoyaltyTierConfigs_TierCode", tierChecks);
        Assert.Contains("CK_LoyaltyTierConfigs_TierRank", tierChecks);
        Assert.Contains("CK_LoyaltyTierConfigs_MinPurchases", tierChecks);
        Assert.Contains("CK_LoyaltyTierConfigs_MinValue", tierChecks);
        Assert.Contains("CK_LoyaltyTierConfigs_TierName_NotBlank", tierChecks);

        var profileChecks = profileEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_CustomerLoyaltyProfiles_Purchases_NonNegative", profileChecks);
        Assert.Contains("CK_CustomerLoyaltyProfiles_Value_NonNegative", profileChecks);

        var historyChecks = historyEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_CustomerLoyaltyHistories_FromTierCode", historyChecks);
        Assert.Contains("CK_CustomerLoyaltyHistories_ToTierCode", historyChecks);
        Assert.Contains("CK_CustomerLoyaltyHistories_Purchases_NonNegative", historyChecks);
        Assert.Contains("CK_CustomerLoyaltyHistories_Value_NonNegative", historyChecks);
        Assert.Contains("CK_CustomerLoyaltyHistories_TriggerSource_NotBlank", historyChecks);

        var queueChecks = queueEntity.GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql, StringComparer.Ordinal);
        Assert.Contains("CK_LoyaltyRecalculationRequests_Scope", queueChecks.Keys);
        Assert.Contains("CK_LoyaltyRecalculationRequests_Status", queueChecks.Keys);
        Assert.Contains("N'Processing'", queueChecks["CK_LoyaltyRecalculationRequests_Status"]);
        Assert.Contains("N'Superseded'", queueChecks["CK_LoyaltyRecalculationRequests_Status"]);
        Assert.Contains("CK_LoyaltyRecalculationRequests_ProcessingLease", queueChecks.Keys);
        Assert.Contains("[ClaimToken] IS NULL AND [LockedUntilUtc] IS NULL", queueChecks["CK_LoyaltyRecalculationRequests_ProcessingLease"]);
        Assert.Contains("CK_LoyaltyRecalculationRequests_CompletedAt", queueChecks.Keys);
        Assert.Contains("[CompletedAt] IS NOT NULL", queueChecks["CK_LoyaltyRecalculationRequests_CompletedAt"]);
        Assert.Contains("CK_LoyaltyRecalculationRequests_AttemptCount", queueChecks.Keys);
        Assert.Contains("CK_LoyaltyRecalculationRequests_DedupKey_NotBlank", queueChecks.Keys);
        Assert.Contains("CK_LoyaltyRecalculationRequests_TriggerSource_NotBlank", queueChecks.Keys);
        Assert.Contains("CK_LoyaltyRecalculationRequests_Target", queueChecks.Keys);
        Assert.Contains("[CustomerId] IS NOT NULL AND [LeadId] IS NULL", queueChecks["CK_LoyaltyRecalculationRequests_Target"]);
        Assert.Contains("[LeadId] IS NOT NULL AND [CustomerId] IS NULL", queueChecks["CK_LoyaltyRecalculationRequests_Target"]);

        var migrationsAssembly = db.GetService<IMigrationsAssembly>();
        Assert.Contains("20261211150353_AddCustomerLoyaltyFoundation", migrationsAssembly.Migrations.Keys);

        var modelDiffer = db.GetService<IMigrationsModelDiffer>();
        var snapshotModel = migrationsAssembly.ModelSnapshot?.Model;
        Assert.NotNull(snapshotModel);

        var finalizedSnapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel!);
        var hasPendingDiffs = modelDiffer.HasDifferences(
            finalizedSnapshotModel.GetRelationalModel(),
            designModel.GetRelationalModel());
        Assert.False(hasPendingDiffs);
    }

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing marker '{startMarker}'.");
        int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(end > start, $"Missing end marker '{endMarker}'.");
        return source[start..end];
    }

    private static string LocateRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Real Estate CRM System.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate repository root.");
    }
}
