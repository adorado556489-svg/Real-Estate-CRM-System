namespace RealEstate.infrastructure.identity
{
    /// <summary>
    /// Provides read-only access to the authenticated caller's identity, company membership,
    /// and role claims without coupling infrastructure services to ASP.NET Core HTTP types.
    /// </summary>
    public interface IAuthenticatedUserAccessor
    {
        bool IsAuthenticated { get; }

        string? UserId { get; }

        int? CompanyId { get; }

        string? Role { get; }

        bool IsAdmin { get; }

        bool IsAgent { get; }

        bool IsSuperAdmin => false;
    }
}
