using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Endpoints;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Isolated SQL Server integration tests for Super Admin Phase 2A Company Management.
/// Uses ephemeral MasterCRM databases under localhost\CRMINTEGTEST when enabled and
/// never touches Tenant A, Tenant B, or production/dev databases.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class PlatformCompanyManagementIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IntegrationTestFixture _fixture;

    public PlatformCompanyManagementIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RegisterCompany_StartsInactive_RejectsDuplicates_AndRecordsAuditLog()
    {
        using var superAdminClient = TestJwtHelper.CreateSuperAdminClient(
            _fixture.Factory,
            _fixture.SeededData.SuperAdmin);

        string code = $"REG_{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        string companyName = $"Integration Co {code}";

        using var createResponse = await superAdminClient.PostAsJsonAsync(
            "/platform/companies",
            new RegisterCompanyRequest
            {
                CompanyCode = $"  {code.ToLowerInvariant()}  ",
                CompanyName = $"  {companyName}  "
            });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var detail = await createResponse.Content.ReadFromJsonAsync<PlatformCompanyDetailDto>(JsonOptions);
        Assert.NotNull(detail);
        Assert.True(detail!.CompanyId > 0);
        Assert.Equal(code, detail.CompanyCode);
        Assert.Equal(companyName, detail.CompanyName);
        Assert.False(detail.IsActive);
        Assert.False(detail.CanActivate);
        Assert.Equal("NotConfigured", detail.DatabaseRegistrationStatus);
        Assert.Contains(detail.RecentAuditEvents, e => e.Action == PlatformAuditActions.CompanyRegistered);

        // Duplicate code (different casing) returns 409 Conflict
        using var dupResponse = await superAdminClient.PostAsJsonAsync(
            "/platform/companies",
            new RegisterCompanyRequest
            {
                CompanyCode = code.ToLowerInvariant(),
                CompanyName = "Duplicate Realty"
            });

        Assert.Equal(HttpStatusCode.Conflict, dupResponse.StatusCode);

        // Activation without any configured tenant DB fails cleanly with 409 Conflict
        using var activateBlockedResponse = await superAdminClient.PatchAsync(
            $"/platform/companies/{detail.CompanyId}/activate",
            content: null);

        Assert.Equal(HttpStatusCode.Conflict, activateBlockedResponse.StatusCode);

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var dbCompany = await masterDb.Companies.AsNoTracking().SingleAsync(c => c.CompanyId == detail.CompanyId);
        Assert.False(dbCompany.isActive);

        var auditRows = await masterDb.PlatformAuditLogs
            .AsNoTracking()
            .Where(a => a.TargetCompanyId == detail.CompanyId)
            .ToListAsync();
        var audit = Assert.Single(auditRows);
        Assert.Equal(PlatformAuditActions.CompanyRegistered, audit.Action);
        Assert.Equal(_fixture.SeededData.SuperAdmin.UserId, audit.ActorUserId);
    }

    [Fact]
    public async Task Directory_ExcludesServerName_WhileDetail_IncludesServerNameAndNoSecrets()
    {
        using var superAdminClient = TestJwtHelper.CreateSuperAdminClient(
            _fixture.Factory,
            _fixture.SeededData.SuperAdmin);

        using var listResponse = await superAdminClient.GetAsync("/platform/companies");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        string listJson = await listResponse.Content.ReadAsStringAsync();

        Assert.DoesNotContain("serverName", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("credentialKey", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", listJson, StringComparison.OrdinalIgnoreCase);

        using var detailResponse = await superAdminClient.GetAsync($"/platform/companies/{_fixture.SeededData.CompanyAId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        string detailJson = await detailResponse.Content.ReadAsStringAsync();

        Assert.Contains("serverName", detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("credentialKey", detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_fixture.Environment.TenantACredentialKey, detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", detailJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deactivate_RotatesUserSecurityStamps_PreservesUserIsActive_AndReactivationKeepsOldTokensInvalid()
    {
        string uniqueSuffix = Guid.NewGuid().ToString("N")[..10];
        string credentialKey = $"SynLifecycleKey_{uniqueSuffix}";
        string companyCode = $"LIFE_{uniqueSuffix.ToUpperInvariant()}";

        using var isolatedFactory = _fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"TenantCredentials:{credentialKey}:UserId"] = "synthetic_lifecycle_sql_user",
                    [$"TenantCredentials:{credentialKey}:Password"] = "synthetic_lifecycle_sql_pass"
                });
            });
        });

        using var superAdminClient = TestJwtHelper.CreateSuperAdminClient(
            isolatedFactory,
            _fixture.SeededData.SuperAdmin);

        // 1. Register synthetic company (initially inactive)
        using var regResp = await superAdminClient.PostAsJsonAsync(
            "/platform/companies",
            new RegisterCompanyRequest
            {
                CompanyCode = companyCode,
                CompanyName = $"Lifecycle Co {uniqueSuffix}"
            });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var created = await regResp.Content.ReadFromJsonAsync<PlatformCompanyDetailDto>(JsonOptions);
        Assert.NotNull(created);
        int companyId = created!.CompanyId;

        // 2. Attach synthetic active CompanyDatabase + active Admin user inside isolated test MasterCRM DB
        string userEmail = $"life.admin.{uniqueSuffix}@test.invalid";
        string userId;
        string initialStamp;

        await using (var scope = isolatedFactory.Services.CreateAsyncScope())
        {
            var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            masterDb.CompanyDatabases.Add(new CompanyDatabase
            {
                CompanyId = companyId,
                CompanyCode = companyCode,
                CompanyName = $"Lifecycle Co {uniqueSuffix}",
                ServerName = _fixture.Environment.ServerName,
                DatabaseName = _fixture.Environment.TenantADatabaseName,
                CredentialKey = credentialKey,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await masterDb.SaveChangesAsync();

            var syntheticAdmin = new ApplicationUser
            {
                UserName = userEmail,
                Email = userEmail,
                FirstName = "Lifecycle",
                LastName = "Admin",
                CompanyId = companyId,
                IsActive = true,
                EmailConfirmed = true,
                LockoutEnabled = true,
                CreatedAt = DateTime.UtcNow
            };

            var createUserResult = await userManager.CreateAsync(syntheticAdmin, $"SynTest!9aB_{uniqueSuffix}");
            Assert.True(createUserResult.Succeeded);
            var addRoleResult = await userManager.AddToRoleAsync(syntheticAdmin, AppRoles.Admin);
            Assert.True(addRoleResult.Succeeded);

            userId = syntheticAdmin.Id;
            initialStamp = (await userManager.GetSecurityStampAsync(syntheticAdmin))!;
            Assert.False(string.IsNullOrWhiteSpace(initialStamp));
        }

        // 3. Activate the company
        using var activateResp = await superAdminClient.PatchAsync($"/platform/companies/{companyId}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResp.StatusCode);
        var activated = await activateResp.Content.ReadFromJsonAsync<PlatformCompanyDetailDto>(JsonOptions);
        Assert.True(activated!.IsActive);

        // 4. Issue pre-deactivation token for the synthetic Admin and verify it works against /auth/me
        string oldToken = isolatedFactory.Services.GetRequiredService<IJwtTokenService>()
            .CreateAccessToken(new JwtTokenRequest(userId, userEmail, companyId, AppRoles.Admin, initialStamp))
            .AccessToken;

        using var companyAdminClient = isolatedFactory.CreateClient();
        companyAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);

        using var meBeforeDeactivate = await companyAdminClient.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.OK, meBeforeDeactivate.StatusCode);

        // 5. Deactivate the company
        using var deactivateResp = await superAdminClient.PatchAsync($"/platform/companies/{companyId}/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);
        var deactivated = await deactivateResp.Content.ReadFromJsonAsync<PlatformCompanyDetailDto>(JsonOptions);
        Assert.False(deactivated!.IsActive);

        // Verify user.IsActive stayed true AND SecurityStamp rotated in MasterCRM
        string rotatedStamp;
        await using (var scope = isolatedFactory.Services.CreateAsyncScope())
        {
            var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
            var dbCompany = await masterDb.Companies.AsNoTracking().SingleAsync(c => c.CompanyId == companyId);
            var dbUser = await masterDb.Users.AsNoTracking().SingleAsync(u => u.Id == userId);

            Assert.False(dbCompany.isActive);
            Assert.True(dbUser.IsActive);
            Assert.False(string.IsNullOrWhiteSpace(dbUser.SecurityStamp));
            Assert.NotEqual(initialStamp, dbUser.SecurityStamp);
            rotatedStamp = dbUser.SecurityStamp!;
        }

        // Old token rejected while company is inactive
        using var meWhileInactive = await companyAdminClient.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meWhileInactive.StatusCode);

        // 6. Reactivate company -> old token STILL rejected because SecurityStamp rotated!
        using var reactivateResp = await superAdminClient.PatchAsync($"/platform/companies/{companyId}/activate", null);
        Assert.Equal(HttpStatusCode.OK, reactivateResp.StatusCode);
        var reactivated = await reactivateResp.Content.ReadFromJsonAsync<PlatformCompanyDetailDto>(JsonOptions);
        Assert.True(reactivated!.IsActive);

        using var meAfterReactivateWithOldToken = await companyAdminClient.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfterReactivateWithOldToken.StatusCode);

        // Fresh token with new SecurityStamp works cleanly
        string freshToken = isolatedFactory.Services.GetRequiredService<IJwtTokenService>()
            .CreateAccessToken(new JwtTokenRequest(userId, userEmail, companyId, AppRoles.Admin, rotatedStamp))
            .AccessToken;
        companyAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshToken);

        using var meAfterReauth = await companyAdminClient.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.OK, meAfterReauth.StatusCode);
    }

    [Fact]
    public async Task CompanyAdminAndAgent_AreForbiddenOnAllPlatformRoutes_WhileCompanyWorkflowsRemainIntact()
    {
        using var adminClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAdmin);
        using var agentClient = TestJwtHelper.CreateAuthenticatedClient(_fixture.Factory, _fixture.SeededData.CompanyAAgent);
        using var superAdminClient = TestJwtHelper.CreateSuperAdminClient(_fixture.Factory, _fixture.SeededData.SuperAdmin);

        foreach (var client in new[] { adminClient, agentClient })
        {
            using var getList = await client.GetAsync("/platform/companies");
            using var getDetail = await client.GetAsync($"/platform/companies/{_fixture.SeededData.CompanyAId}");
            using var postReg = await client.PostAsJsonAsync(
                "/platform/companies",
                new RegisterCompanyRequest { CompanyCode = "FORBID", CompanyName = "Forbidden Co" });
            using var patchAct = await client.PatchAsync($"/platform/companies/{_fixture.SeededData.CompanyAId}/activate", null);
            using var patchDeact = await client.PatchAsync($"/platform/companies/{_fixture.SeededData.CompanyAId}/deactivate", null);

            Assert.Equal(HttpStatusCode.Forbidden, getList.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, getDetail.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, postReg.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, patchAct.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, patchDeact.StatusCode);
        }

        // SuperAdmin remains blocked from company routes
        using var saCompanyCall = await superAdminClient.GetAsync($"/companies/{_fixture.SeededData.CompanyAId}/users");
        Assert.Equal(HttpStatusCode.Forbidden, saCompanyCall.StatusCode);

        // Existing Company A Admin and Agent workflows remain unaffected
        using var adminMe = await adminClient.GetAsync("/auth/me");
        using var adminUsers = await adminClient.GetAsync($"/companies/{_fixture.SeededData.CompanyAId}/users");
        using var agentMe = await agentClient.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.OK, adminMe.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminUsers.StatusCode);
        Assert.Equal(HttpStatusCode.OK, agentMe.StatusCode);
    }
}
