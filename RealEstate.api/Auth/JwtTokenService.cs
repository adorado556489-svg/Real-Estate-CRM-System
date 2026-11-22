using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Auth;

/// <summary>
/// Issues short-lived HMAC-SHA256 JWT access tokens using JsonWebTokenHandler.
/// Never logs raw tokens or signing key material.
/// </summary>
public sealed class JwtTokenService : IJwtTokenService
{
    private static readonly JsonWebTokenHandler TokenHandler = new()
    {
        MapInboundClaims = false,
        SetDefaultTimesOnTokenCreation = false
    };

    private readonly JwtOptions _options;
    private readonly SigningCredentials _signingCredentials;

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value ?? throw new ArgumentNullException(nameof(options));

        var keyBytes = Encoding.UTF8.GetBytes(_options.SigningKey ?? string.Empty);
        if (keyBytes.Length < JwtOptions.MinimumSigningKeyBytes)
        {
            throw new InvalidOperationException(
                $"Jwt:SigningKey must contain at least {JwtOptions.MinimumSigningKeyBytes} UTF-8 bytes.");
        }

        var securityKey = new SymmetricSecurityKey(keyBytes);
        _signingCredentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
    }

    public IssuedJwtToken CreateAccessToken(JwtTokenRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userId = request.UserId?.Trim();
        if (string.IsNullOrEmpty(userId))
        {
            throw new ArgumentException("UserId is required to issue a JWT.", nameof(request));
        }

        var email = request.Email?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            throw new ArgumentException("Email is required to issue a JWT.", nameof(request));
        }

        if (request.CompanyId <= 0)
        {
            throw new ArgumentException("CompanyId must be a positive integer.", nameof(request));
        }

        var canonicalRole = AppRoles.All.FirstOrDefault(r =>
            string.Equals(r, request.Role?.Trim(), StringComparison.Ordinal));

        if (canonicalRole is null)
        {
            throw new ArgumentException(
                $"Role must match one of the supported roles ({string.Join(", ", AppRoles.All)}).",
                nameof(request));
        }

        var securityStamp = request.SecurityStamp?.Trim();
        if (string.IsNullOrEmpty(securityStamp))
        {
            throw new ArgumentException("SecurityStamp is required to issue a JWT.", nameof(request));
        }

        var nowUtc = DateTime.UtcNow;
        var expiresAtUtc = nowUtc.AddMinutes(_options.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = nowUtc,
            NotBefore = nowUtc,
            Expires = expiresAtUtc,
            SigningCredentials = _signingCredentials,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [AuthClaimTypes.UserId] = userId,
                [AuthClaimTypes.JwtId] = Guid.NewGuid().ToString("D"),
                [AuthClaimTypes.Email] = email,
                [AuthClaimTypes.CompanyId] = request.CompanyId.ToString(CultureInfo.InvariantCulture),
                [AuthClaimTypes.Role] = canonicalRole,
                [AuthClaimTypes.SecurityStamp] = securityStamp
            }
        };

        var accessToken = TokenHandler.CreateToken(descriptor);
        return new IssuedJwtToken(accessToken, expiresAtUtc);
    }
}
