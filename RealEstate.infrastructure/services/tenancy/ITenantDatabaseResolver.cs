using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.tenancy
{
    public interface ITenantDatabaseResolver
    {
        Task<TenantDatabaseInfo> ResolveAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<TenantDatabaseSummary>> GetActiveTenantDatabasesAsync(
            int companyId,
            CancellationToken cancellationToken = default);
    }
}
