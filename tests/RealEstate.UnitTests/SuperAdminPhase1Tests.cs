using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.desktop.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;
using ApiContracts = RealEstate.api.Contracts;
using ApiRoles = RealEstate.infrastructure.identity.AppRoles;
using DesktopRoles = RealEstate.desktop.Services.AppRoles;

namespace RealEstate.UnitTests;

public sealed class SuperAdminPhase1Tests
{
    private static ClaimsPrincipal CreatePrincipal(
        string role,
        int? companyId,
        bool includeCompanyIdClaim = false,
        string rawCompanyIdOverride = "")
    {
        var claims = new List<Claim>
        {
            new(AuthClaimTypes.UserId, "user-123"),
            new(AuthClaimTypes.JwtId, Guid.NewGuid().ToString("D")),
            new(AuthClaimTypes.Email, "user@example.invalid"),
            new(AuthClaimTypes.Role, role),
            new(AuthClaimTypes.SecurityStamp, "stamp-abc")
        };

        if (companyId.HasValue)
        {
            claims.Add(new Claim(AuthClaimTypes.CompanyId, companyId.Value.ToString()));
        }
        else if (includeCompanyIdClaim)
        {
            claims.Add(new Claim(AuthClaimTypes.CompanyId, rawCompanyIdOverride));
        }

        return new ClaimsPrincipal(
            new ClaimsIdentity(claims, "Bearer", AuthClaimTypes.UserId, AuthClaimTypes.Role));
    }

    private static (IAuthorizationService AuthService, AuthorizationOptions Options) CreateAuthorization()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.ConfigureAuthorization);
        var provider = services.BuildServiceProvider();

        return (
            provider.GetRequiredService<IAuthorizationService>(),
            provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value);
    }

    // -----------------------------------------------------------------------
    // 1. Authorization Policies & Isolation Guards
    // -----------------------------------------------------------------------

    [Fact]
    public async Task SuperAdminOnlyPolicy_AllowsValidSuperAdmin_AndRejectsAllOthers()
    {
        var (authService, _) = CreateAuthorization();

        var validSuperAdmin = CreatePrincipal(ApiRoles.SuperAdmin, companyId: null);
        var forgedSuperAdminWithCompany = CreatePrincipal(ApiRoles.SuperAdmin, companyId: 1);
        var forgedSuperAdminWithEmptyCompany = CreatePrincipal(
            ApiRoles.SuperAdmin,
            companyId: null,
            includeCompanyIdClaim: true,
            rawCompanyIdOverride: string.Empty);
        var admin = CreatePrincipal(ApiRoles.Admin, companyId: 1);
        var agent = CreatePrincipal(ApiRoles.Agent, companyId: 1);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.True((await authService.AuthorizeAsync(validSuperAdmin, null, AuthPolicies.SuperAdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(forgedSuperAdminWithCompany, null, AuthPolicies.SuperAdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(forgedSuperAdminWithEmptyCompany, null, AuthPolicies.SuperAdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(admin, null, AuthPolicies.SuperAdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(agent, null, AuthPolicies.SuperAdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(anonymous, null, AuthPolicies.SuperAdminOnly)).Succeeded);
    }

    [Fact]
    public async Task CompanyScopedAndDefaultPolicies_RejectSuperAdmin_AndEnforceCompanyMembership()
    {
        var (authService, options) = CreateAuthorization();

        var superAdmin = CreatePrincipal(ApiRoles.SuperAdmin, companyId: null);
        var admin = CreatePrincipal(ApiRoles.Admin, companyId: 5);
        var agent = CreatePrincipal(ApiRoles.Agent, companyId: 5);
        var adminWithoutCompany = CreatePrincipal(ApiRoles.Admin, companyId: null);

        Assert.False((await authService.AuthorizeAsync(superAdmin, null, AuthPolicies.CompanyMember)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(superAdmin, null, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(superAdmin, null, AuthPolicies.AgentOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(superAdmin, null, options.DefaultPolicy)).Succeeded);
        Assert.NotNull(options.FallbackPolicy);
        Assert.False((await authService.AuthorizeAsync(superAdmin, null, options.FallbackPolicy!)).Succeeded);

        Assert.True((await authService.AuthorizeAsync(admin, null, AuthPolicies.CompanyMember)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(admin, null, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(admin, null, AuthPolicies.AgentOnly)).Succeeded);

        Assert.True((await authService.AuthorizeAsync(agent, null, AuthPolicies.CompanyMember)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(agent, null, AuthPolicies.AgentOnly)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(agent, null, AuthPolicies.AdminOnly)).Succeeded);

        Assert.False((await authService.AuthorizeAsync(adminWithoutCompany, null, AuthPolicies.CompanyMember)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(adminWithoutCompany, null, AuthPolicies.AdminOnly)).Succeeded);
    }

    [Fact]
    public async Task AnyAuthenticatedUserPolicy_AllowsValidSuperAdminAndCompanyMembers_Only()
    {
        var (authService, _) = CreateAuthorization();

        var superAdmin = CreatePrincipal(ApiRoles.SuperAdmin, companyId: null);
        var admin = CreatePrincipal(ApiRoles.Admin, companyId: 3);
        var agent = CreatePrincipal(ApiRoles.Agent, companyId: 3);
        var invalidSuperAdmin = CreatePrincipal(ApiRoles.SuperAdmin, companyId: 3);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.True((await authService.AuthorizeAsync(superAdmin, null, AuthPolicies.AnyAuthenticatedUser)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(admin, null, AuthPolicies.AnyAuthenticatedUser)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(agent, null, AuthPolicies.AnyAuthenticatedUser)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(invalidSuperAdmin, null, AuthPolicies.AnyAuthenticatedUser)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(anonymous, null, AuthPolicies.AnyAuthenticatedUser)).Succeeded);
    }

    // -----------------------------------------------------------------------
    // 2. Privilege Escalation Prevention (AppRoles & UserEndpoints)
    // -----------------------------------------------------------------------

    [Fact]
    public void CompanyRoles_ExcludeSuperAdmin_WhileAllIncludesSuperAdmin()
    {
        Assert.Equal([ApiRoles.Admin, ApiRoles.Agent], ApiRoles.CompanyRoles);
        Assert.DoesNotContain(ApiRoles.SuperAdmin, ApiRoles.CompanyRoles);

        Assert.Equal([ApiRoles.SuperAdmin, ApiRoles.Admin, ApiRoles.Agent], ApiRoles.All);
        Assert.Equal([DesktopRoles.Admin, DesktopRoles.Agent], DesktopRoles.CompanyRoles);
        Assert.DoesNotContain(DesktopRoles.SuperAdmin, DesktopRoles.CompanyRoles);
    }

    [Theory]
    [InlineData("SuperAdmin")]
    [InlineData("superadmin")]
    [InlineData("SUPERADMIN")]
    [InlineData("  SuperAdmin  ")]
    [InlineData("Manager")]
    [InlineData("")]
    [InlineData(null)]
    public void UserEndpoints_MatchCompanyRole_RejectsSuperAdminAndUnsupportedRoles(string? candidateRole)
    {
        Assert.Null(UserEndpoints.MatchCompanyRole(candidateRole));
    }

    [Theory]
    [InlineData("Admin", ApiRoles.Admin)]
    [InlineData("admin", ApiRoles.Admin)]
    [InlineData("Agent", ApiRoles.Agent)]
    [InlineData("agent", ApiRoles.Agent)]
    public void UserEndpoints_MatchCompanyRole_AcceptsCompanyRoles(string rawRole, string expected)
    {
        Assert.Equal(expected, UserEndpoints.MatchCompanyRole(rawRole));
    }

    // -----------------------------------------------------------------------
    // 3. Endpoint Metadata Inspection (Platform & Auth Routes)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task MapPlatformEndpoints_ExposesPhase2ACompanyRoutes_ProtectedBySuperAdminOnly()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IAuthenticatedUserAccessor>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IPlatformAuditLogRecorder>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IPlatformDatabaseConnectionTester>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<UserManager<ApplicationUser>>(_ => throw new NotSupportedException("Metadata inspection only."));
        var app = builder.Build();
        try
        {
            app.MapPlatformEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.Equal(9, endpoints.Count);

            foreach (var endpoint in endpoints)
            {
                var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>();
                Assert.DoesNotContain("DELETE", methods);

                var auth = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(auth, a => string.Equals(a.Policy, AuthPolicies.SuperAdminOnly, StringComparison.Ordinal));
                Assert.DoesNotContain(auth, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
            }

            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["GET"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["GET"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["POST"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}/activate" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["PATCH"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}/deactivate" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["PATCH"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}/databases" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["POST"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}/databases/{companyDatabaseId:int}/status" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["PATCH"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/companies/{companyId:int}/databases/{companyDatabaseId:int}/test-connection" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["POST"]) ?? false));
            Assert.Contains(endpoints, e =>
                e.RoutePattern.RawText == "/platform/audit-logs" &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.SequenceEqual(["GET"]) ?? false));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task MapAuthEndpoints_ProtectsMeAndChangePasswordWithAnyAuthenticatedUser()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IAuthenticatedUserAccessor>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<UserManager<ApplicationUser>>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<SignInManager<ApplicationUser>>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDatabaseResolver>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<IJwtTokenService>(_ => throw new NotSupportedException("Metadata inspection only."));
        var app = builder.Build();
        try
        {
            app.MapAuthEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            var login = Assert.Single(endpoints, e => e.RoutePattern.RawText == "/auth/login");
            var me = Assert.Single(endpoints, e => e.RoutePattern.RawText == "/auth/me");
            var changePassword = Assert.Single(endpoints, e => e.RoutePattern.RawText == "/auth/change-password");

            Assert.Contains(login.Metadata.OfType<IAllowAnonymous>(), _ => true);

            var meAuth = me.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(meAuth, a => string.Equals(a.Policy, AuthPolicies.AnyAuthenticatedUser, StringComparison.Ordinal));

            var cpAuth = changePassword.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(cpAuth, a => string.Equals(a.Policy, AuthPolicies.AnyAuthenticatedUser, StringComparison.Ordinal));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    // -----------------------------------------------------------------------
    // 4. Safe Metadata Reflection Guard (No Secret Properties on Platform DTOs)
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(ApiContracts.PlatformCompaniesResponse))]
    [InlineData(typeof(ApiContracts.PlatformCompanySummaryDto))]
    [InlineData(typeof(ApiContracts.PlatformCompanyDirectoryDatabaseSummaryDto))]
    [InlineData(typeof(ApiContracts.PlatformCompanyDetailDatabaseDto))]
    [InlineData(typeof(ApiContracts.PlatformCompanyDetailDto))]
    [InlineData(typeof(ApiContracts.PlatformCompanyAuditEntryDto))]
    [InlineData(typeof(ApiContracts.PlatformDatabaseConnectionTestResponse))]
    [InlineData(typeof(ApiContracts.PlatformAuditLogListItemDto))]
    [InlineData(typeof(ApiContracts.PlatformAuditLogListResponse))]
    [InlineData(typeof(ApiContracts.RegisterCompanyRequest))]
    [InlineData(typeof(PlatformCompaniesResponseDto))]
    [InlineData(typeof(PlatformCompanySummaryDto))]
    [InlineData(typeof(PlatformCompanyDirectoryDatabaseSummaryDto))]
    [InlineData(typeof(PlatformCompanyDetailDatabaseDto))]
    [InlineData(typeof(PlatformCompanyDetailDto))]
    [InlineData(typeof(PlatformCompanyAuditEntryDto))]
    [InlineData(typeof(PlatformDatabaseConnectionTestResponseDto))]
    [InlineData(typeof(PlatformAuditLogListItemDto))]
    [InlineData(typeof(PlatformAuditLogListResponseDto))]
    [InlineData(typeof(RegisterCompanyRequestDto))]
    public void PlatformCompanyDtos_ExposeNoCredentialOrSecretProperties(Type dtoType)
    {
        string[] forbiddenSubstrings =
        [
            "Credential",
            "ConnectionString",
            "Password",
            "SecurityStamp",
            "ConcurrencyStamp",
            "Hash",
            "Secret",
            "Token"
        ];

        var properties = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(properties);

        foreach (var property in properties)
        {
            foreach (var forbidden in forbiddenSubstrings)
            {
                Assert.DoesNotContain(forbidden, property.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // -----------------------------------------------------------------------
    // 5. Offline SuperAdmin Bootstrap CLI Validation
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(new[] { "--bootstrap-superadmin" }, true)]
    [InlineData(new[] { "--BOOTSTRAP-SUPERADMIN", "--email", "sa@example.com" }, true)]
    [InlineData(new[] { "--bootstrap-company" }, false)]
    [InlineData(new string[0], false)]
    public void SuperAdminBootstrapCli_IsBootstrapInvocation_MatchesOnlySuperAdminFlag(
        string[] args,
        bool expected)
    {
        Assert.Equal(expected, SuperAdminBootstrapCli.IsBootstrapInvocation(args));
    }

    [Theory]
    [InlineData(new[] { "--bootstrap-superadmin", "--password", "Secret123!" }, true)]
    [InlineData(new[] { "--bootstrap-superadmin", "--superadmin-password=Secret123!" }, true)]
    [InlineData(new[] { "--bootstrap-superadmin", "--admin-password", "Secret123!" }, true)]
    [InlineData(new[] { "--bootstrap-superadmin", "-p", "Secret123!" }, true)]
    [InlineData(new[] { "--bootstrap-superadmin", "--email", "sa@example.com" }, false)]
    public void SuperAdminBootstrapCli_ContainsForbiddenPasswordArgument_DetectsCliPasswords(
        string[] args,
        bool expected)
    {
        Assert.Equal(expected, SuperAdminBootstrapCli.ContainsForbiddenPasswordArgument(args));
    }

    [Fact]
    public void SuperAdminBootstrapCli_TryParseAndValidateArguments_AcceptsValidInput_AndRejectsInvalidInput()
    {
        var validArgs = new[]
        {
            "--bootstrap-superadmin",
            "--email", "platform.superadmin@example.invalid",
            "--first-name", "Platform",
            "--middle-name", "Core",
            "--last-name", "Operator",
            "--phone", "+639171234567"
        };

        var valid = SuperAdminBootstrapCli.TryParseAndValidateArguments(validArgs, out var parsed, out var errors);

        Assert.True(valid);
        Assert.Empty(errors);
        Assert.NotNull(parsed);
        Assert.Equal("platform.superadmin@example.invalid", parsed!.Email);
        Assert.Equal("Platform", parsed.FirstName);
        Assert.Equal("Core", parsed.MiddleName);
        Assert.Equal("Operator", parsed.LastName);
        Assert.Equal("+639171234567", parsed.Phone);

        var invalidArgs = new[]
        {
            "--bootstrap-superadmin",
            "--email", "not-an-email",
            "--first-name", "   ",
            "--company-code", "ACME"
        };

        var invalid = SuperAdminBootstrapCli.TryParseAndValidateArguments(invalidArgs, out var nullInput, out var invalidErrors);

        Assert.False(invalid);
        Assert.Null(nullInput);
        Assert.NotEmpty(invalidErrors);
    }

    [Fact]
    public void SuperAdminBootstrapCli_ResolvePassword_UsesEnvVarAndRejectsInvalidValues()
    {
        var (okPassword, okError) = SuperAdminBootstrapCli.ResolvePassword(key =>
            key == SuperAdminBootstrapCli.SuperAdminPasswordEnvVar ? "StrongPass#2026" : null);

        Assert.Equal("StrongPass#2026", okPassword);
        Assert.Null(okError);

        var (emptyPassword, emptyError) = SuperAdminBootstrapCli.ResolvePassword(key =>
            key == SuperAdminBootstrapCli.SuperAdminPasswordEnvVar ? "   " : null);

        Assert.Null(emptyPassword);
        Assert.NotNull(emptyError);

        var (longPassword, longError) = SuperAdminBootstrapCli.ResolvePassword(key =>
            key == SuperAdminBootstrapCli.SuperAdminPasswordEnvVar ? new string('x', 257) : null);

        Assert.Null(longPassword);
        Assert.NotNull(longError);
    }

    // -----------------------------------------------------------------------
    // 6. Desktop UserSession & Post-Login Routing
    // -----------------------------------------------------------------------

    [Fact]
    public void UserSession_SuperAdminLoginWithoutCompany_AuthenticatesAndTargetsSuperAdminShell()
    {
        var session = new UserSession();
        session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "token-sa",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "sa-1",
                Email = "sa@example.invalid",
                FirstName = "Platform",
                LastName = "SuperAdmin",
                Role = DesktopRoles.SuperAdmin,
                IsActive = true
            },
            Company = null,
            DefaultCompanyDatabaseId = null,
            RequiresDatabaseSelection = false,
            TenantDatabases = Array.Empty<TenantDatabaseSummaryDto>()
        });

        Assert.True(session.IsAuthenticated);
        Assert.True(session.IsSuperAdmin);
        Assert.False(session.IsAdmin);
        Assert.False(session.IsAgent);
        Assert.Null(session.Company);
        Assert.Empty(session.TenantDatabases);
        Assert.Equal(DesktopShellTarget.SuperAdmin, UserSession.DeterminePostLoginTarget(session));
    }

    [Fact]
    public void UserSession_SuperAdminLoginWithNonNullCompany_ThrowsArgumentException()
    {
        var session = new UserSession();

        Assert.Throws<ArgumentException>(() => session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "token-sa",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "sa-1",
                Email = "sa@example.invalid",
                FirstName = "Platform",
                LastName = "SuperAdmin",
                Role = DesktopRoles.SuperAdmin,
                IsActive = true
            },
            Company = new AuthenticatedCompanyDto
            {
                CompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty"
            }
        }));
    }

    [Theory]
    [InlineData(DesktopRoles.Admin)]
    [InlineData(DesktopRoles.Agent)]
    public void UserSession_CompanyRoleLoginWithCompany_TargetsCompanyCrmShell_AndMissingCompanyThrows(string role)
    {
        var session = new UserSession();
        session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "token-company",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "u-1",
                Email = "user@example.invalid",
                FirstName = "Test",
                LastName = "User",
                Role = role,
                IsActive = true
            },
            Company = new AuthenticatedCompanyDto
            {
                CompanyId = 10,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty"
            },
            DefaultCompanyDatabaseId = 5,
            RequiresDatabaseSelection = false,
            TenantDatabases =
            [
                new TenantDatabaseSummaryDto
                {
                    CompanyDatabaseId = 5,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty"
                }
            ]
        });

        Assert.True(session.IsAuthenticated);
        Assert.False(session.IsSuperAdmin);
        Assert.Equal(DesktopShellTarget.CompanyCrm, UserSession.DeterminePostLoginTarget(session));

        Assert.Throws<ArgumentException>(() => new UserSession().SetFromLogin(new LoginResponseDto
        {
            AccessToken = "token-company",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "u-1",
                Email = "user@example.invalid",
                FirstName = "Test",
                LastName = "User",
                Role = role,
                IsActive = true
            },
            Company = null
        }));
    }

    [Fact]
    public void UserSession_UpdateFromCurrentUser_AndDeterminePostLoginTarget_HandleSuperAdminAndUnauthenticated()
    {
        var session = new UserSession();
        Assert.Equal(DesktopShellTarget.Login, UserSession.DeterminePostLoginTarget(session));

        session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "token-sa",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "sa-1",
                Email = "sa@example.invalid",
                FirstName = "Old",
                LastName = "Name",
                Role = DesktopRoles.SuperAdmin,
                IsActive = true
            },
            Company = null
        });

        session.UpdateFromCurrentUser(new CurrentUserResponseDto
        {
            User = new AuthenticatedUserDto
            {
                Id = "sa-1",
                Email = "sa@example.invalid",
                FirstName = "Updated",
                LastName = "SuperAdmin",
                Role = DesktopRoles.SuperAdmin,
                IsActive = true
            },
            Company = null
        });

        Assert.Equal("Updated", session.User?.FirstName);
        Assert.Null(session.Company);
        Assert.Equal(DesktopShellTarget.SuperAdmin, UserSession.DeterminePostLoginTarget(session));

        // Corrupt SuperAdmin response with Company must be ignored
        session.UpdateFromCurrentUser(new CurrentUserResponseDto
        {
            User = new AuthenticatedUserDto
            {
                Id = "sa-1",
                Email = "sa@example.invalid",
                FirstName = "Tampered",
                LastName = "SuperAdmin",
                Role = DesktopRoles.SuperAdmin,
                IsActive = true
            },
            Company = new AuthenticatedCompanyDto { CompanyId = 99, CompanyCode = "BAD", CompanyName = "Bad" }
        });

        Assert.Equal("Updated", session.User?.FirstName);
        Assert.Null(session.Company);

        session.Clear();
        Assert.Equal(DesktopShellTarget.Login, UserSession.DeterminePostLoginTarget(session));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DesktopRoles.Admin)]
    [InlineData(DesktopRoles.Agent)]
    public async Task CrmApiClient_GetPlatformCompaniesAsync_BlocksNonSuperAdminAndUnauthenticatedSessions(string? role)
    {
        var session = new UserSession();
        if (role is not null)
        {
            session.SetFromLogin(new LoginResponseDto
            {
                AccessToken = "token-company",
                TokenType = "Bearer",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                User = new AuthenticatedUserDto
                {
                    Id = "u-1",
                    Email = "user@example.invalid",
                    FirstName = "Company",
                    LastName = "User",
                    Role = role,
                    IsActive = true
                },
                Company = new AuthenticatedCompanyDto
                {
                    CompanyId = 1,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty"
                }
            });
        }

        using var client = new CrmApiClient(new ApiConnectionSettings(), session);
        var ex = await Assert.ThrowsAsync<ApiClientException>(() => client.GetPlatformCompaniesAsync());
        Assert.Equal(403, ex.StatusCode);
    }
}
