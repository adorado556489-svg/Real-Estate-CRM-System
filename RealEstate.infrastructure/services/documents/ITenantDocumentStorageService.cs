using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.documents
{
    public sealed record StoredDocumentResult(
        string StoredFileKey,
        string? WrappedEncryptionKey,
        string Sha256Hash,
        long FileSizeBytes);

    /// <summary>
    /// Tenant-isolated, per-version encrypted storage service for customer verification documents.
    /// Never generates public URLs and never exposes filesystem paths or encryption keys to callers.
    /// </summary>
    public interface ITenantDocumentStorageService
    {
        Task<StoredDocumentResult> SaveAsync(
            int companyId,
            int companyDatabaseId,
            int leadId,
            int versionNumber,
            string normalizedExtension,
            byte[] validatedBytes,
            CancellationToken cancellationToken = default);

        Task<Stream> OpenReadAsync(
            int companyId,
            int companyDatabaseId,
            string storedFileKey,
            string? wrappedEncryptionKey,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes the local stored file for a document version inside the tenant storage boundary.
        /// Note: Physical block erasure on SSDs or retained database backups cannot be guaranteed by file deletion alone;
        /// cryptographic disposal relies on clearing the per-version wrapped encryption key alongside aligned backup retention.
        /// </summary>
        Task DeleteStoredFileAsync(
            int companyId,
            int companyDatabaseId,
            string storedFileKey,
            CancellationToken cancellationToken = default);
    }
}
