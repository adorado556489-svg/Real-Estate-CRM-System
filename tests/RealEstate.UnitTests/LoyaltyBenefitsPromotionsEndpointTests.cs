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

public sealed class LoyaltyBenefitsPromotionsEndpointTests
{
    [Fact]
    public async Task MapLoyaltyBenefitsAndPromotionsEndpoints_EnforcesExactRoutesPoliciesAndNoDelete()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IAuthenticatedUserAccessor>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IRecordCodeGenerator>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IAuditLogRecorder>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ICustomerBenefitRedemptionService>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        try
        {
            app.MapLoyaltyBenefitsAndPromotionsEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.Equal(16, endpoints.Count);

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
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/benefits", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/benefits", "POST", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/benefits/{benefitId:int}", "PUT", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/benefits/{benefitId:int}/status", "PATCH", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/promotions", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/promotions/{promotionId:int}", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/promotions", "POST", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/promotions/{promotionId:int}", "PUT", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/promotions/{promotionId:int}/status", "PATCH", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/eligible-offers", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/redemptions", "POST", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/redemptions", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/loyalty/redemptions", "GET", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/redemptions/{redemptionId:int}/fulfill", "PATCH", false),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/redemptions/{redemptionId:int}/void", "PATCH", true),
                ("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers/{customerId:int}/referrals", "GET", false)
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
    public void TenantCrmModel_ConfiguresBatch2AEntitiesIndexesForeignKeysAndConstraints()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        // 1. LoyaltyTierBenefit
        var benefitEntity = model.FindEntityType(typeof(LoyaltyTierBenefit));
        Assert.NotNull(benefitEntity);
        Assert.Equal(DeleteBehavior.Restrict, benefitEntity!.GetForeignKeys().Single().DeleteBehavior);
        Assert.True(benefitEntity.GetProperty(nameof(LoyaltyTierBenefit.RowVersion)).IsConcurrencyToken);
        Assert.Contains(benefitEntity.GetIndexes(), i =>
            i.IsUnique && i.GetDatabaseName() == "UX_LoyaltyTierBenefits_BenefitCode");
        Assert.Contains(benefitEntity.GetCheckConstraints(), c => c.Name == "CK_LoyaltyTierBenefits_MaxRedemptions");
        Assert.Contains(benefitEntity.GetCheckConstraints(), c => c.Name == "CK_LoyaltyTierBenefits_ValidityWindow");

        // 2. Promotion
        var promotionEntity = model.FindEntityType(typeof(Promotion));
        Assert.NotNull(promotionEntity);
        Assert.True(promotionEntity!.GetProperty(nameof(Promotion.RowVersion)).IsConcurrencyToken);
        Assert.Contains(promotionEntity.GetIndexes(), i =>
            i.IsUnique && i.GetDatabaseName() == "UX_Promotions_PromotionCode");
        Assert.Contains(promotionEntity.GetCheckConstraints(), c => c.Name == "CK_Promotions_AllowedTierCodes");
        Assert.Contains(promotionEntity.GetCheckConstraints(), c => c.Name == "CK_Promotions_CurrentRedemptionCount");
        Assert.Contains(promotionEntity.GetCheckConstraints(), c => c.Name == "CK_Promotions_DateWindow");
        Assert.Contains(promotionEntity.GetCheckConstraints(), c => c.Name == "CK_Promotions_PerCustomerLimit_Leq_GlobalLimit");

        // 3. CustomerBenefitRedemption
        var redemptionEntity = model.FindEntityType(typeof(CustomerBenefitRedemption));
        Assert.NotNull(redemptionEntity);
        Assert.True(redemptionEntity!.GetProperty(nameof(CustomerBenefitRedemption.RowVersion)).IsConcurrencyToken);
        Assert.All(redemptionEntity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));

        var idempIndex = redemptionEntity.GetIndexes()
            .SingleOrDefault(i => i.GetDatabaseName() == "UX_CustomerBenefitRedemptions_CustomerId_IdempotencyKey");
        Assert.NotNull(idempIndex);
        Assert.True(idempIndex!.IsUnique);
        Assert.Equal("[IdempotencyKey] IS NOT NULL", idempIndex.GetFilter());

        Assert.Contains(redemptionEntity.GetCheckConstraints(), c => c.Name == "CK_CustomerBenefitRedemptions_ExactlyOneTarget");
        Assert.Contains(redemptionEntity.GetCheckConstraints(), c => c.Name == "CK_CustomerBenefitRedemptions_StatusAudit");
        Assert.Contains(redemptionEntity.GetCheckConstraints(), c => c.Name == "CK_CustomerBenefitRedemptions_TierCodeSnapshot");

        // 4. Lead Referral FK & constraints
        var leadEntity = model.FindEntityType(typeof(Lead));
        Assert.NotNull(leadEntity);
        var referralFk = leadEntity!.GetForeignKeys()
            .SingleOrDefault(fk => fk.Properties.Any(p => p.Name == nameof(Lead.ReferredByCustomerId)));
        Assert.NotNull(referralFk);
        Assert.Equal(DeleteBehavior.Restrict, referralFk!.DeleteBehavior);
        Assert.Contains(leadEntity.GetCheckConstraints(), c => c.Name == "CK_Leads_ReferralNotes_NotBlankWhenPresent");
        Assert.Contains(leadEntity.GetCheckConstraints(), c => c.Name == "CK_Leads_ReferralNotes_RequiresReferrer");
    }
}
