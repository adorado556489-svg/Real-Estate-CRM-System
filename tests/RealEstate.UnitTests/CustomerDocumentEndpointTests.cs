using System.Reflection;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.documents;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerDocumentEndpointTests
{
    [Fact]
    public async Task MapCustomerDocumentEndpoints_EnforcesPoliciesNoDeleteAndJwtFriendlyUpload()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IAuthenticatedUserAccessor>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton<IDocumentSecurityScanner>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton<ITenantDocumentStorageService>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IDocumentRetentionService>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton(Options.Create(new DocumentStorageOptions()));
        builder.Services.AddScoped<IRecordCodeGenerator>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IAuditLogRecorder>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        try
        {
            app.MapCustomerDocumentEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.Equal(12, endpoints.Count);

            foreach (var ep in endpoints)
            {
                var methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>();
                Assert.DoesNotContain("DELETE", methods);

                var auth = ep.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
                Assert.DoesNotContain(auth, a => string.Equals(a.Policy, AuthPolicies.SuperAdminOnly, StringComparison.Ordinal));
            }

            // Agent-only upload & replace routes disable cookie antiforgery (JWT Bearer auth)
            var uploadRoute = endpoints.Single(e =>
                e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/documents" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") ?? false));
            Assert.Contains(uploadRoute.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == AuthPolicies.AgentOnly);
            Assert.False(uploadRoute.Metadata.GetMetadata<IAntiforgeryMetadata>()?.RequiresValidation ?? true);

            var replaceRoute = endpoints.Single(e =>
                e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/documents/{documentId:int}/replace" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("PUT") ?? false));
            Assert.Contains(replaceRoute.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == AuthPolicies.AgentOnly);
            Assert.False(replaceRoute.Metadata.GetMetadata<IAntiforgeryMetadata>()?.RequiresValidation ?? true);

            // Admin-only review queue & decision routes
            string[] adminOnlyRoutes =
            [
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/review-queue",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/{documentId:int}/approve",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/{documentId:int}/reject",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/{documentId:int}/request-replacement",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/retention/purge-expired"
            ];

            foreach (var route in adminOnlyRoutes)
            {
                var matched = endpoints.Single(e => e.RoutePattern.RawText == route);
                Assert.Contains(matched.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == AuthPolicies.AdminOnly);
            }

            var purgeRoute = endpoints.Single(e =>
                e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/retention/purge-expired");
            Assert.Contains(purgeRoute.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>(), m => m == "POST");

            // Shared read routes (CompanyMember)
            Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/documents");
            Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/properties/{propertyId:int}/documents");
            Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/{documentId:int}");
            Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/companies/{companyId:int}/databases/{companyDatabaseId:int}/documents/{documentId:int}/content");
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(typeof(CustomerDocumentSummaryDto))]
    [InlineData(typeof(CustomerDocumentChecklistItemDto))]
    [InlineData(typeof(CustomerDocumentChecklistResponse))]
    [InlineData(typeof(PropertyDocumentChecklistResponse))]
    [InlineData(typeof(CustomerDocumentVersionDto))]
    [InlineData(typeof(CustomerDocumentReviewHistoryDto))]
    [InlineData(typeof(CustomerDocumentDetailResponse))]
    [InlineData(typeof(DocumentReviewQueueResponse))]
    [InlineData(typeof(DocumentRetentionPurgeResponse))]
    public void DocumentApiResponseDtos_NeverExposeStorageKeysPathsOrSecrets(Type dtoType)
    {
        var props = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var prop in props)
        {
            Assert.DoesNotContain("StoredFileKey", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("WrappedEncryptionKey", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EncryptionKey", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("RootPath", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Password", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Secret", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ConnectionString", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CredentialKey", prop.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecurityStamp", prop.Name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
