using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace RealEstate.infrastructure.services.documents
{
    /// <summary>
    /// Stores validated tenant customer documents inside an isolated non-public local vault directory,
    /// encrypted with unique per-version 256-bit AES-GCM keys wrapped by the tenant-scoped
    /// <see cref="IDocumentPayloadProtector"/>.
    /// Note: Deletion of local files does not erase historical blocks on SSDs or off-host backups;
    /// database/vault backup retention schedules must align with document retention periods.
    /// </summary>
    public sealed class LocalTenantDocumentStorageService : ITenantDocumentStorageService
    {
        private const int AesKeySizeBytes = 32;
        private const int NonceSizeBytes = 12;
        private const int TagSizeBytes = 16;
        private static readonly byte[] EnvelopeMagic = [(byte)'R', (byte)'E', (byte)'D', (byte)'1'];

        private readonly string _rootPath;
        private readonly bool _encryptAtRest;
        private readonly IDocumentPayloadProtector? _payloadProtector;

        public LocalTenantDocumentStorageService(
            IOptions<DocumentStorageOptions> options,
            IDocumentPayloadProtector? payloadProtector = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            _encryptAtRest = options.Value.EncryptAtRest;
            _payloadProtector = payloadProtector;

            if (_encryptAtRest && _payloadProtector is null)
            {
                throw new InvalidOperationException(
                    "An IDocumentPayloadProtector must be registered when DocumentStorageOptions.EncryptAtRest is enabled.");
            }

            var configuredRoot = string.IsNullOrWhiteSpace(options.Value.RootPath)
                ? new DocumentStorageOptions().RootPath
                : options.Value.RootPath.Trim();

            _rootPath = Path.GetFullPath(configuredRoot);
        }

        public async Task<StoredDocumentResult> SaveAsync(
            int companyId,
            int companyDatabaseId,
            int leadId,
            int versionNumber,
            string normalizedExtension,
            byte[] validatedBytes,
            CancellationToken cancellationToken = default)
        {
            ValidateTenantScope(companyId, companyDatabaseId);
            if (leadId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be positive.");
            }

            if (versionNumber <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(versionNumber), "VersionNumber must be positive.");
            }

            ArgumentNullException.ThrowIfNull(validatedBytes);
            if (validatedBytes.Length == 0)
            {
                throw new ArgumentException("Document content cannot be empty.", nameof(validatedBytes));
            }

            var safeExt = NormalizeSafeExtension(normalizedExtension);
            var sha256Hash = Convert.ToHexString(SHA256.HashData(validatedBytes)).ToLowerInvariant();

            var fileSuffix = _encryptAtRest ? ".enc" : safeExt;
            var fileName = $"v{versionNumber}-{Guid.NewGuid():N}{fileSuffix}";
            var relativeKey = Path.Combine(
                $"company-{companyId}",
                $"db-{companyDatabaseId}",
                $"lead-{leadId}",
                fileName).Replace('\\', '/');

            var fullPath = ResolveSafePath(companyId, companyDatabaseId, relativeKey);
            var directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);

            byte[] payloadToWrite;
            string? wrappedEncryptionKey = null;

            if (_encryptAtRest)
            {
                var dek = RandomNumberGenerator.GetBytes(AesKeySizeBytes);
                try
                {
                    var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
                    var ciphertext = new byte[validatedBytes.Length];
                    var tag = new byte[TagSizeBytes];
                    var aad = BuildAssociatedData(companyId, companyDatabaseId, relativeKey);

                    using (var aes = new AesGcm(dek, TagSizeBytes))
                    {
                        aes.Encrypt(nonce, validatedBytes, ciphertext, tag, aad);
                    }

                    payloadToWrite = new byte[EnvelopeMagic.Length + NonceSizeBytes + TagSizeBytes + ciphertext.Length];
                    Buffer.BlockCopy(EnvelopeMagic, 0, payloadToWrite, 0, EnvelopeMagic.Length);
                    Buffer.BlockCopy(nonce, 0, payloadToWrite, EnvelopeMagic.Length, NonceSizeBytes);
                    Buffer.BlockCopy(tag, 0, payloadToWrite, EnvelopeMagic.Length + NonceSizeBytes, TagSizeBytes);
                    Buffer.BlockCopy(ciphertext, 0, payloadToWrite, EnvelopeMagic.Length + NonceSizeBytes + TagSizeBytes, ciphertext.Length);

                    var wrappedBytes = _payloadProtector!.Protect(
                        BuildTenantPurpose(companyId, companyDatabaseId),
                        dek);
                    wrappedEncryptionKey = Convert.ToBase64String(wrappedBytes);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(dek);
                }
            }
            else
            {
                payloadToWrite = validatedBytes;
            }

            var tempPath = fullPath + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, payloadToWrite, cancellationToken);
                File.Move(tempPath, fullPath, overwrite: false);
            }
            catch
            {
                TryDeleteFileQuietly(tempPath);
                throw;
            }

            return new StoredDocumentResult(
                StoredFileKey: relativeKey,
                WrappedEncryptionKey: wrappedEncryptionKey,
                Sha256Hash: sha256Hash,
                FileSizeBytes: validatedBytes.LongLength);
        }

        public async Task<Stream> OpenReadAsync(
            int companyId,
            int companyDatabaseId,
            string storedFileKey,
            string? wrappedEncryptionKey,
            CancellationToken cancellationToken = default)
        {
            ValidateTenantScope(companyId, companyDatabaseId);
            var fullPath = ResolveSafePath(companyId, companyDatabaseId, storedFileKey);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Stored document payload was not found.");
            }

            var storedBytes = await File.ReadAllBytesAsync(fullPath, cancellationToken);
            if (!_encryptAtRest)
            {
                return new MemoryStream(storedBytes, writable: false);
            }

            if (string.IsNullOrWhiteSpace(wrappedEncryptionKey))
            {
                throw new CryptographicException("Document encryption key is unavailable or has been disposed.");
            }

            byte[] wrappedKeyBytes;
            try
            {
                wrappedKeyBytes = Convert.FromBase64String(wrappedEncryptionKey.Trim());
            }
            catch (FormatException ex)
            {
                throw new CryptographicException("Document encryption key metadata is invalid.", ex);
            }

            var dek = _payloadProtector!.Unprotect(
                BuildTenantPurpose(companyId, companyDatabaseId),
                wrappedKeyBytes);

            try
            {
                if (dek.Length != AesKeySizeBytes)
                {
                    throw new CryptographicException("Document encryption key has an invalid length.");
                }

                int headerLength = EnvelopeMagic.Length + NonceSizeBytes + TagSizeBytes;
                if (storedBytes.Length < headerLength ||
                    !storedBytes.AsSpan(0, EnvelopeMagic.Length).SequenceEqual(EnvelopeMagic))
                {
                    throw new CryptographicException("Stored document payload does not contain a valid AES-GCM envelope.");
                }

                var nonce = storedBytes.AsSpan(EnvelopeMagic.Length, NonceSizeBytes);
                var tag = storedBytes.AsSpan(EnvelopeMagic.Length + NonceSizeBytes, TagSizeBytes);
                var ciphertext = storedBytes.AsSpan(headerLength);
                var plaintextBytes = new byte[ciphertext.Length];
                var aad = BuildAssociatedData(companyId, companyDatabaseId, storedFileKey.Trim().Replace('\\', '/'));

                using (var aes = new AesGcm(dek, TagSizeBytes))
                {
                    aes.Decrypt(nonce, ciphertext, tag, plaintextBytes, aad);
                }

                return new MemoryStream(plaintextBytes, writable: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(dek);
            }
        }

        public Task DeleteStoredFileAsync(
            int companyId,
            int companyDatabaseId,
            string storedFileKey,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateTenantScope(companyId, companyDatabaseId);
            if (string.IsNullOrWhiteSpace(storedFileKey))
            {
                return Task.CompletedTask;
            }

            var fullPath = ResolveSafePath(companyId, companyDatabaseId, storedFileKey);
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }

            return Task.CompletedTask;
        }

        private static string BuildTenantPurpose(int companyId, int companyDatabaseId) =>
            $"RealEstate.TenantDocuments.v1.Company.{companyId}.Db.{companyDatabaseId}";

        private static byte[] BuildAssociatedData(int companyId, int companyDatabaseId, string relativeKey) =>
            Encoding.UTF8.GetBytes($"RealEstate.TenantDoc.v1|C:{companyId}|DB:{companyDatabaseId}|K:{relativeKey}");

        private string ResolveSafePath(int companyId, int companyDatabaseId, string storedFileKey)
        {
            if (string.IsNullOrWhiteSpace(storedFileKey))
            {
                throw new ArgumentException("StoredFileKey cannot be blank.", nameof(storedFileKey));
            }

            var normalizedKey = storedFileKey.Trim().Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalizedKey) || normalizedKey.Contains("..", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Invalid document storage key.");
            }

            var expectedTenantPrefix = EnsureTrailingSeparator(
                Path.GetFullPath(Path.Combine(_rootPath, $"company-{companyId}", $"db-{companyDatabaseId}")));

            var candidatePath = Path.GetFullPath(Path.Combine(_rootPath, normalizedKey));
            if (!candidatePath.StartsWith(expectedTenantPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Document storage key escaped the tenant storage scope.");
            }

            return candidatePath;
        }

        private static string EnsureTrailingSeparator(string path) =>
            path.EndsWith(Path.DirectorySeparatorChar)
                ? path
                : path + Path.DirectorySeparatorChar;

        private static void ValidateTenantScope(int companyId, int companyDatabaseId)
        {
            if (companyId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be positive.");
            }

            if (companyDatabaseId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(companyDatabaseId), "CompanyDatabaseId must be positive.");
            }
        }

        private static string NormalizeSafeExtension(string extension)
        {
            var trimmed = (extension ?? string.Empty).Trim().ToLowerInvariant();
            return trimmed switch
            {
                ".pdf" or ".jpg" or ".jpeg" or ".png" => trimmed,
                _ => throw new ArgumentException("Unsupported document extension.", nameof(extension))
            };
        }

        private static void TryDeleteFileQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort cleanup of incomplete temporary write.
            }
        }
    }
}
