using System.Globalization;
using System.Security.Claims;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Auth;

/// <summary>
/// Safely extracts and validates the authenticated caller's claims from the current HttpContext.
/// Treats the caller as unauthenticated whenever any required claim (sub, jti, role, sstamp, and
/// company_id for company-scoped roles) is missing, duplicated, malformed, or violates role/company invariants.
/// </summary>
public sealed class HttpContextAuthenticatedUserAccessor : IAuthenticatedUserAccessor
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextAuthenticatedUserAccessor(IHttpContextAccessor httpContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out _, out _);

    public string? UserId =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out var userId, out _, out _)
            ? userId
            : null;

    public int? CompanyId =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out var companyId, out _)
            ? companyId
            : null;

    public string? Role =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out _, out var role)
            ? role
            : null;

    public bool IsAdmin =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out var companyId, out var role) &&
        companyId is > 0 &&
        string.Equals(role, AppRoles.Admin, StringComparison.Ordinal);

    public bool IsAgent =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out var companyId, out var role) &&
        companyId is > 0 &&
        string.Equals(role, AppRoles.Agent, StringComparison.Ordinal);

    public bool IsSuperAdmin =>
        TryValidatePrincipal(_httpContextAccessor.HttpContext?.User, out _, out var companyId, out var role) &&
        companyId is null &&
        string.Equals(role, AppRoles.SuperAdmin, StringComparison.Ordinal);

    internal static bool TryValidatePrincipal(
        ClaimsPrincipal? principal,
        out string userId,
        out int? companyId,
        out string role)
    {
        userId = string.Empty;
        companyId = null;
        role = string.Empty;

        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, AuthClaimTypes.UserId, out var resolvedUserId) ||
            resolvedUserId.Length > 450)
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, AuthClaimTypes.JwtId, out _))
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, AuthClaimTypes.Email, out _))
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, AuthClaimTypes.SecurityStamp, out _))
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, AuthClaimTypes.Role, out var rawRole))
        {
            return false;
        }

        var canonicalRole = AppRoles.All.FirstOrDefault(r =>
            string.Equals(r, rawRole, StringComparison.Ordinal));

        if (canonicalRole is null)
        {
            return false;
        }

        int? resolvedCompanyId;
        if (string.Equals(canonicalRole, AppRoles.SuperAdmin, StringComparison.Ordinal))
        {
            if (principal.Claims.Any(c => string.Equals(c.Type, AuthClaimTypes.CompanyId, StringComparison.Ordinal)))
            {
                return false;
            }

            resolvedCompanyId = null;
        }
        else
        {
            if (!TryGetSingleClaimValue(principal, AuthClaimTypes.CompanyId, out var rawCompanyId) ||
                !int.TryParse(rawCompanyId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCompanyId) ||
                parsedCompanyId <= 0)
            {
                return false;
            }

            resolvedCompanyId = parsedCompanyId;
        }

        userId = resolvedUserId;
        companyId = resolvedCompanyId;
        role = canonicalRole;
        return true;
    }

    private static bool TryGetSingleClaimValue(
        ClaimsPrincipal principal,
        string claimType,
        out string value)
    {
        value = string.Empty;
        string? found = null;

        foreach (var claim in principal.Claims)
        {
            if (!string.Equals(claim.Type, claimType, StringComparison.Ordinal))
            {
                continue;
            }

            if (found is not null)
            {
                // Duplicate claim of a single-valued security attribute is rejected.
                return false;
            }

            var trimmed = claim.Value?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return false;
            }

            found = trimmed;
        }

        if (found is null)
        {
            return false;
        }

        value = found;
        return true;
    }
}
