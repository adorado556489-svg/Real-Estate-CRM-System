using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Auth;

/// <summary>
/// Defines authorization policy names, policy registration helpers, and the route-level
/// company isolation filter. Requires JwtBearerOptions.MapInboundClaims = false and
/// TokenValidationParameters.RoleClaimType = AuthClaimTypes.Role ("role") when wired in Step 6.
/// </summary>
public static class AuthPolicies
{
    public const string AdminOnly = "AdminOnly";

    public const string AgentOnly = "AgentOnly";

    public const string CompanyMember = "CompanyMember";

    public static void ConfigureAuthorization(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var authenticatedCompanyMemberPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => HasValidSingleSupportedRole(context.User, AppRoles.All))
            .Build();

        // Require authentication across all endpoints by default; only explicitly marked
        // endpoints (such as POST /auth/login) may opt into AllowAnonymous().
        options.FallbackPolicy = authenticatedCompanyMemberPolicy;
        options.DefaultPolicy = authenticatedCompanyMemberPolicy;

        options.AddPolicy(CompanyMember, authenticatedCompanyMemberPolicy);

        options.AddPolicy(AdminOnly, policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireRole(AppRoles.Admin);
            policy.RequireAssertion(context =>
                HasValidSingleSupportedRole(context.User, [AppRoles.Admin]));
        });

        options.AddPolicy(AgentOnly, policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireRole(AppRoles.Agent);
            policy.RequireAssertion(context =>
                HasValidSingleSupportedRole(context.User, [AppRoles.Agent]));
        });
    }

    public static TBuilder RequireCompanyRouteMatch<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<TBuilder, CompanyRouteAuthorizationFilter>();
    }

    private static bool HasValidSingleSupportedRole(
        ClaimsPrincipal principal,
        IReadOnlyList<string> allowedRoles)
    {
        if (!HttpContextAuthenticatedUserAccessor.TryValidatePrincipal(principal, out _, out _, out var role))
        {
            return false;
        }

        return allowedRoles.Any(r => string.Equals(r, role, StringComparison.Ordinal));
    }
}

/// <summary>
/// Endpoint filter enforcing route-level company isolation:
/// - Returns 401 Unauthorized when the caller is unauthenticated or lacks valid required claims.
/// - Returns 403 Forbidden when the route's {companyId} differs from the caller's company_id claim.
/// </summary>
public sealed class CompanyRouteAuthorizationFilter : IEndpointFilter
{
    private const string CompanyIdRouteKey = "companyId";

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var userAccessor = context.HttpContext.RequestServices.GetService<IAuthenticatedUserAccessor>();

        if (userAccessor is null || !userAccessor.IsAuthenticated || !userAccessor.CompanyId.HasValue)
        {
            return Results.Unauthorized();
        }

        if (!context.HttpContext.Request.RouteValues.TryGetValue(CompanyIdRouteKey, out var rawRouteValue) ||
            rawRouteValue is null)
        {
            return Results.BadRequest(new
            {
                message = "companyId route parameter is required."
            });
        }

        var routeCompanyString = Convert.ToString(rawRouteValue, CultureInfo.InvariantCulture)?.Trim();
        if (!int.TryParse(routeCompanyString, NumberStyles.Integer, CultureInfo.InvariantCulture, out var routeCompanyId) ||
            routeCompanyId <= 0)
        {
            return Results.BadRequest(new
            {
                message = "companyId must be a positive integer."
            });
        }

        if (routeCompanyId != userAccessor.CompanyId.Value)
        {
            return Results.Json(
                new
                {
                    message = "Forbidden: you do not have permission to access resources belonging to another company."
                },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
