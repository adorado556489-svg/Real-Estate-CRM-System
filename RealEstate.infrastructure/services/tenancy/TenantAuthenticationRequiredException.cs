using System;

namespace RealEstate.infrastructure.services.tenancy
{
    /// <summary>
    /// Thrown when a protected tenant database resolution or connection operation is invoked
    /// without a valid authenticated user context (maps to HTTP 401 Unauthorized).
    /// </summary>
    public sealed class TenantAuthenticationRequiredException : Exception
    {
        public TenantAuthenticationRequiredException(
            string message = "Authentication is required to access tenant database resources.")
            : base(message)
        {
        }
    }
}
