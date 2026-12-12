using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;

namespace RealEstate.IntegrationTests.Infrastructure;

/// <summary>
/// Issues valid test JWTs using the test host's IJwtTokenService without exhausting login rate limits.
/// </summary>
public static class TestJwtHelper
{
    public static string CreateAccessToken(IServiceProvider services, SeededTestUser user)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(user);

        var jwtService = services.GetRequiredService<IJwtTokenService>();
        var issued = jwtService.CreateAccessToken(new JwtTokenRequest(
            user.UserId,
            user.Email,
            user.CompanyId,
            user.Role,
            user.SecurityStamp));

        return issued.AccessToken;
    }

    public static HttpClient CreateAuthenticatedClient(
        CrmWebApplicationFactory factory,
        SeededTestUser user)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(user);

        var token = CreateAccessToken(factory.Services, user);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static string CreateSuperAdminAccessToken(IServiceProvider services, SeededPlatformSuperAdmin superAdmin)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(superAdmin);

        var jwtService = services.GetRequiredService<IJwtTokenService>();
        var issued = jwtService.CreateAccessToken(new JwtTokenRequest(
            superAdmin.UserId,
            superAdmin.Email,
            CompanyId: null,
            superAdmin.Role,
            superAdmin.SecurityStamp));

        return issued.AccessToken;
    }

    public static HttpClient CreateSuperAdminClient(
        WebApplicationFactory<Program> factory,
        SeededPlatformSuperAdmin superAdmin)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(superAdmin);

        var token = CreateSuperAdminAccessToken(factory.Services, superAdmin);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
