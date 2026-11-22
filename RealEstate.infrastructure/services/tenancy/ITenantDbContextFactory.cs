using RealEstate.infrastructure.data;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.tenancy
{
    public interface ITenantDbContextFactory
    {
        Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default);
    }
}
