using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.documents
{
    public sealed record DocumentSecurityScanResult(
        bool IsSafe,
        string? DetectedContentType,
        string? NormalizedExtension,
        string? RejectionReason);

    /// <summary>
    /// Synchronous upload screening seam for Customer Documents.
    /// Currently backed by <see cref="BasicDocumentSecurityScanner"/> (static validation and
    /// active-content screening); designed so an external antivirus/malware engine (such as
    /// Windows Defender or ClamAV) can be plugged in before preview or download is permitted.
    /// </summary>
    public interface IDocumentSecurityScanner
    {
        Task<DocumentSecurityScanResult> ScanAsync(
            string? fileName,
            string? declaredContentType,
            byte[] content,
            long maxFileSizeBytes,
            CancellationToken cancellationToken = default);
    }
}
