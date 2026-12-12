using System.Threading;
using System.Threading.Tasks;
using RealEstate.infrastructure.data;

namespace RealEstate.infrastructure.services.documents
{
    public sealed record DocumentRetentionPurgeResult(
        int DisposedVersionCount,
        int DisposedCurrentDocumentCount);

    /// <summary>
    /// Enforces retention schedules by securely disposing expired document files on disk
    /// while preserving immutable review history and audit log metadata.
    /// </summary>
    public interface IDocumentRetentionService
    {
        Task<DocumentRetentionPurgeResult> PurgeExpiredVersionsAsync(
            TenantCRMdbContext tenantDb,
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken = default);
    }
}
