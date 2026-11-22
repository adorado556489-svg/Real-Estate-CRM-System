using System;

namespace RealEstate.infrastructure.services.tenancy
{
    /// <summary>
    /// Thrown when an authenticated user attempts to resolve or connect to a tenant database
    /// belonging to a company other than their authenticated CompanyId claim (maps to HTTP 403 Forbidden).
    /// </summary>
    public sealed class TenantAccessForbiddenException : Exception
    {
        public int RequestedCompanyId { get; }

        public int AuthenticatedCompanyId { get; }

        public TenantAccessForbiddenException(int requestedCompanyId, int authenticatedCompanyId)
            : base($"Authenticated user for CompanyId {authenticatedCompanyId} is not permitted to access tenant resources for CompanyId {requestedCompanyId}.")
        {
            RequestedCompanyId = requestedCompanyId;
            AuthenticatedCompanyId = authenticatedCompanyId;
        }
    }
}
