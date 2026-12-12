using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RealEstate.api.Auth;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class JwtTokenServiceTests
{
    private const string SyntheticSigningKey = "unit-test-only-synthetic-signing-key-with-sufficient-entropy-64b";
    private const string SyntheticIssuer = "RealEstate.UnitTests.Issuer";
    private const string SyntheticAudience = "RealEstate.UnitTests.Audience";

    private static JwtTokenService CreateService(int accessTokenMinutes = 45)
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = SyntheticIssuer,
            Audience = SyntheticAudience,
            SigningKey = SyntheticSigningKey,
            AccessTokenMinutes = accessTokenMinutes
        });

        return new JwtTokenService(options);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Agent)]
    public async Task CreateAccessToken_IssuesValidHs256Jwt_WithExpectedClaimsAndExpiry(string role)
    {
        var service = CreateService(accessTokenMinutes: 30);
        var beforeIssuedUtc = DateTime.UtcNow.AddSeconds(-5);

        var request = new JwtTokenRequest(
            UserId: "user-unit-100",
            Email: "test.user@example.invalid",
            CompanyId: 42,
            Role: role,
            SecurityStamp: "stamp-unit-xyz");

        var issued = service.CreateAccessToken(request);
        var afterIssuedUtc = DateTime.UtcNow.AddSeconds(5);

        Assert.False(string.IsNullOrWhiteSpace(issued.AccessToken));
        Assert.InRange(
            issued.ExpiresAtUtc,
            beforeIssuedUtc.AddMinutes(30),
            afterIssuedUtc.AddMinutes(30));

        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var parsedToken = handler.ReadJsonWebToken(issued.AccessToken);

        Assert.Equal(SecurityAlgorithms.HmacSha256, parsedToken.Alg);

        var validationResult = await handler.ValidateTokenAsync(
            issued.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = SyntheticIssuer,
                ValidateAudience = true,
                ValidAudience = SyntheticAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SyntheticSigningKey)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ClockSkew = TimeSpan.Zero
            });

        Assert.True(validationResult.IsValid);

        var claims = parsedToken.Claims.ToDictionary(c => c.Type, c => c.Value, StringComparer.Ordinal);
        Assert.Equal("user-unit-100", claims[AuthClaimTypes.UserId]);
        Assert.Equal("test.user@example.invalid", claims[AuthClaimTypes.Email]);
        Assert.Equal("42", claims[AuthClaimTypes.CompanyId]);
        Assert.Equal(role, claims[AuthClaimTypes.Role]);
        Assert.Equal("stamp-unit-xyz", claims[AuthClaimTypes.SecurityStamp]);
        Assert.True(Guid.TryParse(claims[AuthClaimTypes.JwtId], out var jti) && jti != Guid.Empty);
        Assert.True(Math.Abs((parsedToken.ValidTo - issued.ExpiresAtUtc).TotalSeconds) <= 1);
    }

    [Fact]
    public void CreateAccessToken_GeneratesDistinctJwtIdsPerCall()
    {
        var service = CreateService();
        var request = new JwtTokenRequest("u1", "a@example.invalid", 1, AppRoles.Agent, "stamp-1");
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };

        var token1 = handler.ReadJsonWebToken(service.CreateAccessToken(request).AccessToken);
        var token2 = handler.ReadJsonWebToken(service.CreateAccessToken(request).AccessToken);

        var jti1 = token1.GetClaim(AuthClaimTypes.JwtId).Value;
        var jti2 = token2.GetClaim(AuthClaimTypes.JwtId).Value;

        Assert.NotEqual(jti1, jti2);
    }

    [Fact]
    public void Constructor_ThrowsInvalidOperationException_WhenSigningKeyBelow32Bytes()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = SyntheticIssuer,
            Audience = SyntheticAudience,
            SigningKey = "too-short-key",
            AccessTokenMinutes = 60
        });

        Assert.Throws<InvalidOperationException>(() => new JwtTokenService(options));
    }

    [Fact]
    public void CreateAccessToken_ThrowsArgumentNullException_WhenRequestIsNull()
    {
        var service = CreateService();

        Assert.Throws<ArgumentNullException>(() => service.CreateAccessToken(null!));
    }

    [Theory]
    [InlineData("", "a@example.invalid", 1, AppRoles.Agent, "stamp")]
    [InlineData("   ", "a@example.invalid", 1, AppRoles.Agent, "stamp")]
    [InlineData("u1", "", 1, AppRoles.Agent, "stamp")]
    [InlineData("u1", "   ", 1, AppRoles.Agent, "stamp")]
    [InlineData("u1", "a@example.invalid", 0, AppRoles.Agent, "stamp")]
    [InlineData("u1", "a@example.invalid", -3, AppRoles.Agent, "stamp")]
    [InlineData("u1", "a@example.invalid", 1, "", "stamp")]
    [InlineData("u1", "a@example.invalid", 1, "agent", "stamp")]
    [InlineData("u1", "a@example.invalid", 1, "SuperAdmin", "stamp")]
    [InlineData("u1", "a@example.invalid", 1, AppRoles.Admin, "")]
    [InlineData("u1", "a@example.invalid", 1, AppRoles.Admin, "   ")]
    public void CreateAccessToken_ThrowsArgumentException_ForInvalidRequestFields(
        string userId,
        string email,
        int companyId,
        string role,
        string securityStamp)
    {
        var service = CreateService();
        var request = new JwtTokenRequest(userId, email, companyId, role, securityStamp);

        Assert.Throws<ArgumentException>(() => service.CreateAccessToken(request));
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Agent)]
    public void CreateAccessToken_ThrowsArgumentException_WhenCompanyRoleHasNullCompanyId(string role)
    {
        var service = CreateService();
        var request = new JwtTokenRequest("u1", "a@example.invalid", null, role, "stamp");

        Assert.Throws<ArgumentException>(() => service.CreateAccessToken(request));
    }

    [Fact]
    public async Task CreateAccessToken_IssuesValidHs256Jwt_ForSuperAdmin_WithoutCompanyIdClaim()
    {
        var service = CreateService(accessTokenMinutes: 30);
        var request = new JwtTokenRequest(
            UserId: "superadmin-1",
            Email: "superadmin@example.invalid",
            CompanyId: null,
            Role: AppRoles.SuperAdmin,
            SecurityStamp: "stamp-sa-xyz");

        var issued = service.CreateAccessToken(request);
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var parsedToken = handler.ReadJsonWebToken(issued.AccessToken);

        var validationResult = await handler.ValidateTokenAsync(
            issued.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = SyntheticIssuer,
                ValidateAudience = true,
                ValidAudience = SyntheticAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SyntheticSigningKey)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ClockSkew = TimeSpan.Zero
            });

        Assert.True(validationResult.IsValid);
        Assert.DoesNotContain(parsedToken.Claims, c => c.Type == AuthClaimTypes.CompanyId);

        var claims = parsedToken.Claims.ToDictionary(c => c.Type, c => c.Value, StringComparer.Ordinal);
        Assert.Equal("superadmin-1", claims[AuthClaimTypes.UserId]);
        Assert.Equal("superadmin@example.invalid", claims[AuthClaimTypes.Email]);
        Assert.Equal(AppRoles.SuperAdmin, claims[AuthClaimTypes.Role]);
        Assert.Equal("stamp-sa-xyz", claims[AuthClaimTypes.SecurityStamp]);
        Assert.True(Guid.TryParse(claims[AuthClaimTypes.JwtId], out var jti) && jti != Guid.Empty);
    }
}
