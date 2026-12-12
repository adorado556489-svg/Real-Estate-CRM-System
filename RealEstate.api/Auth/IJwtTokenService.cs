namespace RealEstate.api.Auth;

public sealed record JwtTokenRequest(
    string UserId,
    string Email,
    int? CompanyId,
    string Role,
    string SecurityStamp);

public sealed record IssuedJwtToken(
    string AccessToken,
    DateTime ExpiresAtUtc);

public interface IJwtTokenService
{
    IssuedJwtToken CreateAccessToken(JwtTokenRequest request);
}
