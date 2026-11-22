namespace RealEstate.api.Auth;

/// <summary>
/// Canonical JWT claim names used when issuing and validating tokens with MapInboundClaims = false.
/// </summary>
public static class AuthClaimTypes
{
    public const string UserId = "sub";

    public const string JwtId = "jti";

    public const string Email = "email";

    public const string CompanyId = "company_id";

    public const string Role = "role";

    public const string SecurityStamp = "sstamp";
}
