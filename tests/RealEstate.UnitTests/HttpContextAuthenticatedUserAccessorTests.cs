using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using RealEstate.api.Auth;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class HttpContextAuthenticatedUserAccessorTests
{
    private static List<Claim> CreateValidClaims(string role = AppRoles.Agent, int companyId = 7) =>
    [
        new Claim(AuthClaimTypes.UserId, "user-123"),
        new Claim(AuthClaimTypes.JwtId, Guid.NewGuid().ToString("D")),
        new Claim(AuthClaimTypes.Email, "agent@example.invalid"),
        new Claim(AuthClaimTypes.CompanyId, companyId.ToString()),
        new Claim(AuthClaimTypes.Role, role),
        new Claim(AuthClaimTypes.SecurityStamp, "stamp-abc")
    ];

    private static HttpContextAuthenticatedUserAccessor CreateAccessor(ClaimsPrincipal? principal)
    {
        var context = principal is null
            ? null
            : new DefaultHttpContext { User = principal };

        return new HttpContextAuthenticatedUserAccessor(new HttpContextAccessor { HttpContext = context });
    }

    private static ClaimsPrincipal CreatePrincipal(IEnumerable<Claim> claims, string? authenticationType = "Bearer") =>
        new(new ClaimsIdentity(claims, authenticationType));

    [Theory]
    [InlineData(AppRoles.Admin, true, false)]
    [InlineData(AppRoles.Agent, false, true)]
    public void ValidPrincipal_ExposesExpectedIdentityCompanyAndRole(
        string role,
        bool expectedIsAdmin,
        bool expectedIsAgent)
    {
        var accessor = CreateAccessor(CreatePrincipal(CreateValidClaims(role: role, companyId: 15)));

        Assert.True(accessor.IsAuthenticated);
        Assert.Equal("user-123", accessor.UserId);
        Assert.Equal(15, accessor.CompanyId);
        Assert.Equal(role, accessor.Role);
        Assert.Equal(expectedIsAdmin, accessor.IsAdmin);
        Assert.Equal(expectedIsAgent, accessor.IsAgent);
        Assert.False(accessor.IsSuperAdmin);
    }

    [Fact]
    public void NullHttpContextOrUnauthenticatedIdentity_IsRejected()
    {
        var nullContextAccessor = CreateAccessor(principal: null);
        var unauthAccessor = CreateAccessor(CreatePrincipal(CreateValidClaims(), authenticationType: null));

        Assert.False(nullContextAccessor.IsAuthenticated);
        Assert.Null(nullContextAccessor.UserId);
        Assert.Null(nullContextAccessor.CompanyId);
        Assert.Null(nullContextAccessor.Role);
        Assert.False(nullContextAccessor.IsAdmin);
        Assert.False(nullContextAccessor.IsAgent);

        Assert.False(unauthAccessor.IsAuthenticated);
        Assert.Null(unauthAccessor.UserId);
        Assert.Null(unauthAccessor.CompanyId);
    }

    [Theory]
    [InlineData(AuthClaimTypes.UserId)]
    [InlineData(AuthClaimTypes.JwtId)]
    [InlineData(AuthClaimTypes.Email)]
    [InlineData(AuthClaimTypes.CompanyId)]
    [InlineData(AuthClaimTypes.Role)]
    [InlineData(AuthClaimTypes.SecurityStamp)]
    public void MissingRequiredClaim_IsRejected(string missingClaimType)
    {
        var claims = CreateValidClaims().Where(c => c.Type != missingClaimType);
        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.UserId);
        Assert.Null(accessor.CompanyId);
        Assert.Null(accessor.Role);
    }

    [Fact]
    public void DuplicateCompanyClaims_AreRejected()
    {
        var claims = CreateValidClaims();
        claims.Add(new Claim(AuthClaimTypes.CompanyId, "7"));

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.CompanyId);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("+7")]
    [InlineData("")]
    public void NonPositiveOrMalformedCompanyId_IsRejected(string rawCompanyId)
    {
        var claims = CreateValidClaims().Where(c => c.Type != AuthClaimTypes.CompanyId).ToList();
        claims.Add(new Claim(AuthClaimTypes.CompanyId, rawCompanyId));

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.CompanyId);
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("Owner")]
    [InlineData("superadmin")]
    [InlineData("admin")]
    [InlineData("agent")]
    [InlineData("")]
    public void UnsupportedRole_IsRejected(string role)
    {
        var claims = CreateValidClaims().Where(c => c.Type != AuthClaimTypes.Role).ToList();
        claims.Add(new Claim(AuthClaimTypes.Role, role));

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.Role);
        Assert.False(accessor.IsAdmin);
        Assert.False(accessor.IsAgent);
        Assert.False(accessor.IsSuperAdmin);
    }

    [Fact]
    public void ValidSuperAdminPrincipal_WithoutCompanyId_ExposesPlatformIdentity()
    {
        var claims = CreateValidClaims(role: AppRoles.SuperAdmin)
            .Where(c => c.Type != AuthClaimTypes.CompanyId)
            .ToList();

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.True(accessor.IsAuthenticated);
        Assert.Equal("user-123", accessor.UserId);
        Assert.Null(accessor.CompanyId);
        Assert.Equal(AppRoles.SuperAdmin, accessor.Role);
        Assert.True(accessor.IsSuperAdmin);
        Assert.False(accessor.IsAdmin);
        Assert.False(accessor.IsAgent);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("")]
    public void SuperAdminPrincipal_WithCompanyIdClaim_IsRejected(string companyIdValue)
    {
        var claims = CreateValidClaims(role: AppRoles.SuperAdmin)
            .Where(c => c.Type != AuthClaimTypes.CompanyId)
            .ToList();
        claims.Add(new Claim(AuthClaimTypes.CompanyId, companyIdValue));

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.UserId);
        Assert.Null(accessor.CompanyId);
        Assert.Null(accessor.Role);
        Assert.False(accessor.IsSuperAdmin);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Agent)]
    public void CompanyRolePrincipal_MissingCompanyId_IsRejected(string role)
    {
        var claims = CreateValidClaims(role: role)
            .Where(c => c.Type != AuthClaimTypes.CompanyId)
            .ToList();

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.CompanyId);
        Assert.Null(accessor.Role);
        Assert.False(accessor.IsAdmin);
        Assert.False(accessor.IsAgent);
    }

    [Fact]
    public void MultipleRoles_AreRejected()
    {
        var claims = CreateValidClaims(AppRoles.Agent);
        claims.Add(new Claim(AuthClaimTypes.Role, AppRoles.Admin));

        var accessor = CreateAccessor(CreatePrincipal(claims));

        Assert.False(accessor.IsAuthenticated);
        Assert.Null(accessor.Role);
        Assert.False(accessor.IsAdmin);
        Assert.False(accessor.IsAgent);
    }

    [Fact]
    public void OverlongUserId_IsRejected_While450CharsIsAccepted()
    {
        var tooLongClaims = CreateValidClaims().Where(c => c.Type != AuthClaimTypes.UserId).ToList();
        tooLongClaims.Add(new Claim(AuthClaimTypes.UserId, new string('u', 451)));

        var okClaims = CreateValidClaims().Where(c => c.Type != AuthClaimTypes.UserId).ToList();
        okClaims.Add(new Claim(AuthClaimTypes.UserId, new string('u', 450)));

        Assert.False(CreateAccessor(CreatePrincipal(tooLongClaims)).IsAuthenticated);
        Assert.True(CreateAccessor(CreatePrincipal(okClaims)).IsAuthenticated);
    }
}
