using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;

namespace RealEstate.infrastructure.services.documents
{
    public sealed class DocumentRetentionService : IDocumentRetentionService
    {
        private readonly ITenantDocumentStorageService _storageService;
        private readonly TimeProvider _timeProvider;

        public DocumentRetentionService(
            ITenantDocumentStorageService storageService,
            TimeProvider timeProvider)
        {
            _storageService = storageService ?? throw new ArgumentNullException(nameof(storageService));
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        }

        public async Task<DocumentRetentionPurgeResult> PurgeExpiredVersionsAsync(
            TenantCRMdbContext tenantDb,
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(tenantDb);

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            var expiredVersions = await tenantDb.CustomerDocumentVersions
                .Include(v => v.CustomerDocument)
                .Where(v => !v.IsDisposed && v.RetentionExpiresAtUtc <= utcNow)
                .OrderBy(v => v.CustomerDocumentVersionId)
                .ToListAsync(cancellationToken);

            if (expiredVersions.Count == 0)
            {
                return new DocumentRetentionPurgeResult(0, 0);
            }

            var result = await DisposeExpiredVersionsCoreAsync(
                expiredVersions,
                utcNow,
                companyId,
                companyDatabaseId,
                cancellationToken);

            await tenantDb.SaveChangesAsync(cancellationToken);
            return result;
        }

        public async Task<DocumentRetentionPurgeResult> DisposeExpiredVersionsCoreAsync(
            IEnumerable<CustomerDocumentVersion> candidateVersions,
            DateTime utcNow,
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(candidateVersions);

            int disposedVersions = 0;
            int disposedCurrentDocs = 0;

            foreach (var version in candidateVersions)
            {
                if (version.IsDisposed || version.RetentionExpiresAtUtc > utcNow)
                {
                    continue;
                }

                await _storageService.DeleteStoredFileAsync(
                    companyId,
                    companyDatabaseId,
                    version.StoredFileKey,
                    cancellationToken);

                // Clear the per-version wrapped DEK alongside removing the local file (cryptographic disposal).
                version.WrappedEncryptionKey = null;
                version.IsDisposed = true;
                version.DisposedAtUtc = utcNow;
                disposedVersions++;

                if (version.IsCurrent &&
                    version.CustomerDocument is not null &&
                    !version.CustomerDocument.IsDisposed)
                {
                    version.CustomerDocument.IsDisposed = true;
                    version.CustomerDocument.DisposedAtUtc = utcNow;
                    version.CustomerDocument.UpdatedAtUtc = utcNow;
                    disposedCurrentDocs++;
                }
            }

            return new DocumentRetentionPurgeResult(disposedVersions, disposedCurrentDocs);
        }
    }
}
