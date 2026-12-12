using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Options;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.documents;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class TenantDocumentStorageServiceTests
{
    private sealed class XorTestProtector : IDocumentPayloadProtector
    {
        public byte[] Protect(string purpose, byte[] plaintext)
        {
            byte keyByte = (byte)(purpose.Length & 0xFF);
            var header = Encoding.UTF8.GetBytes($"ENC[{purpose}]:");
            var body = plaintext.Select(b => (byte)(b ^ keyByte ^ 0x5A)).ToArray();
            return header.Concat(body).ToArray();
        }

        public byte[] Unprotect(string purpose, byte[] protectedPayload)
        {
            var header = Encoding.UTF8.GetBytes($"ENC[{purpose}]:");
            if (protectedPayload.Length < header.Length ||
                !protectedPayload.AsSpan(0, header.Length).SequenceEqual(header))
            {
                throw new CryptographicException("Tenant scope or key mismatch during unprotect.");
            }

            byte keyByte = (byte)(purpose.Length & 0xFF);
            return protectedPayload.AsSpan(header.Length)
                .ToArray()
                .Select(b => (byte)(b ^ keyByte ^ 0x5A))
                .ToArray();
        }
    }

    private static byte[] CreateMinimalValidPdf(string textMarker = "Clean PDF") =>
        Encoding.Latin1.GetBytes($"%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\n({textMarker})\nendobj\n%%EOF");

    private static byte[] CreateMinimalJpeg() =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    private static byte[] CreateMinimalPng() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x00];

    [Fact]
    public async Task SecurityScanner_AcceptsValidPdfJpgPng_AndRejectsSpoofedOrActivePayloads()
    {
        var scanner = new BasicDocumentSecurityScanner();
        const long maxBytes = 10 * 1024 * 1024;

        var pdfRes = await scanner.ScanAsync("title.pdf", "application/pdf", CreateMinimalValidPdf(), maxBytes);
        Assert.True(pdfRes.IsSafe);
        Assert.Equal("application/pdf", pdfRes.DetectedContentType);
        Assert.Equal(".pdf", pdfRes.NormalizedExtension);

        var jpgRes = await scanner.ScanAsync("id.jpeg", "image/jpeg", CreateMinimalJpeg(), maxBytes);
        Assert.True(jpgRes.IsSafe);
        Assert.Equal("image/jpeg", jpgRes.DetectedContentType);
        Assert.Equal(".jpg", jpgRes.NormalizedExtension);

        var pngRes = await scanner.ScanAsync("scan.png", "image/png", CreateMinimalPng(), maxBytes);
        Assert.True(pngRes.IsSafe);
        Assert.Equal("image/png", pngRes.DetectedContentType);
        Assert.Equal(".png", pngRes.NormalizedExtension);

        // MZ executable disguised as .pdf -> rejected
        var exeDisguised = await scanner.ScanAsync("fake.pdf", "application/pdf", [0x4D, 0x5A, 0x90, 0x00, 0x03], maxBytes);
        Assert.False(exeDisguised.IsSafe);

        // ZIP disguised as .png -> rejected
        var zipDisguised = await scanner.ScanAsync("fake.png", "image/png", [0x50, 0x4B, 0x03, 0x04, 0x14], maxBytes);
        Assert.False(zipDisguised.IsSafe);

        // Active PDF containing /JavaScript -> rejected
        var jsPdf = Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /JavaScript (app.alert(1)) >> endobj");
        var jsPdfRes = await scanner.ScanAsync("evil.pdf", "application/pdf", jsPdf, maxBytes);
        Assert.False(jsPdfRes.IsSafe);
        Assert.Contains("active scripts", jsPdfRes.RejectionReason, StringComparison.OrdinalIgnoreCase);

        // HTML/SVG payload -> rejected
        var htmlRes = await scanner.ScanAsync("xss.jpg", "image/jpeg", Encoding.UTF8.GetBytes("<script>alert(1)</script>"), maxBytes);
        Assert.False(htmlRes.IsSafe);

        // Full-payload screening past 256 KB: marker at offset ~300 KB must still be caught
        var largeCleanPdf = new byte[340 * 1024];
        Array.Fill(largeCleanPdf, (byte)'A');
        var pdfHeader = Encoding.Latin1.GetBytes("%PDF-1.4\n");
        Array.Copy(pdfHeader, largeCleanPdf, pdfHeader.Length);
        var cleanLargeRes = await scanner.ScanAsync("clean-large.pdf", "application/pdf", largeCleanPdf, maxBytes);
        Assert.True(cleanLargeRes.IsSafe);

        var markerBytes = Encoding.Latin1.GetBytes("<script>alert(1)</script>");
        Array.Copy(markerBytes, 0, largeCleanPdf, 300 * 1024, markerBytes.Length);
        var lateMarkerRes = await scanner.ScanAsync("late-xss.pdf", "application/pdf", largeCleanPdf, maxBytes);
        Assert.False(lateMarkerRes.IsSafe);
        Assert.Contains("script or markup", lateMarkerRes.RejectionReason, StringComparison.OrdinalIgnoreCase);

        // Exceeds size limit -> rejected
        var oversized = new byte[1024];
        Array.Copy(CreateMinimalValidPdf(), oversized, 5);
        var sizeRes = await scanner.ScanAsync("large.pdf", "application/pdf", oversized, maxFileSizeBytes: 512);
        Assert.False(sizeRes.IsSafe);
    }

    [Fact]
    public async Task LocalStorageService_UsesUniquePerVersionAesGcmKeys_IsolatesTenants_AndBlocksKeyMismatch()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "RealEstateDocTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var options = Options.Create(new DocumentStorageOptions
            {
                RootPath = tempRoot,
                EncryptAtRest = true
            });
            var storage = new LocalTenantDocumentStorageService(options, new XorTestProtector());

            var plaintext = CreateMinimalValidPdf("Sensitive Passport Copy");
            var storedV1 = await storage.SaveAsync(
                companyId: 2,
                companyDatabaseId: 5,
                leadId: 42,
                versionNumber: 1,
                normalizedExtension: ".pdf",
                validatedBytes: plaintext);

            var storedV2 = await storage.SaveAsync(
                companyId: 2,
                companyDatabaseId: 5,
                leadId: 42,
                versionNumber: 2,
                normalizedExtension: ".pdf",
                validatedBytes: plaintext);

            Assert.StartsWith("company-2/db-5/lead-42/", storedV1.StoredFileKey, StringComparison.Ordinal);
            Assert.EndsWith(".enc", storedV1.StoredFileKey, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(storedV1.WrappedEncryptionKey));
            Assert.False(string.IsNullOrWhiteSpace(storedV2.WrappedEncryptionKey));
            Assert.NotEqual(storedV1.WrappedEncryptionKey, storedV2.WrappedEncryptionKey);

            // Files on disk use AES-GCM envelope ("RED1") and differ even for identical plaintext
            var fullDiskPathV1 = Path.Combine(tempRoot, storedV1.StoredFileKey.Replace('/', Path.DirectorySeparatorChar));
            var fullDiskPathV2 = Path.Combine(tempRoot, storedV2.StoredFileKey.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullDiskPathV1));
            var diskBytesV1 = await File.ReadAllBytesAsync(fullDiskPathV1);
            var diskBytesV2 = await File.ReadAllBytesAsync(fullDiskPathV2);
            Assert.Equal("RED1", Encoding.ASCII.GetString(diskBytesV1, 0, 4));
            Assert.False(diskBytesV1.AsSpan().SequenceEqual(plaintext));
            Assert.False(diskBytesV1.AsSpan().SequenceEqual(diskBytesV2));
            Assert.DoesNotContain("Sensitive Passport Copy", Encoding.Latin1.GetString(diskBytesV1));

            // Authorized same-tenant read with matching wrapped key decrypts cleanly
            await using (var readStream = await storage.OpenReadAsync(2, 5, storedV1.StoredFileKey, storedV1.WrappedEncryptionKey))
            using (var ms = new MemoryStream())
            {
                await readStream.CopyToAsync(ms);
                Assert.True(ms.ToArray().AsSpan().SequenceEqual(plaintext));
            }

            // Missing or wrong version's wrapped key cannot decrypt v1
            await Assert.ThrowsAnyAsync<CryptographicException>(
                () => storage.OpenReadAsync(2, 5, storedV1.StoredFileKey, null));
            await Assert.ThrowsAnyAsync<CryptographicException>(
                () => storage.OpenReadAsync(2, 5, storedV1.StoredFileKey, storedV2.WrappedEncryptionKey));

            // Cross-tenant access or path traversal MUST fail
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => storage.OpenReadAsync(companyId: 3, companyDatabaseId: 5, storedV1.StoredFileKey, storedV1.WrappedEncryptionKey));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => storage.OpenReadAsync(companyId: 2, companyDatabaseId: 5, "../../outside.pdf", storedV1.WrappedEncryptionKey));

            // Delete removes file from disk cleanly and is idempotent
            await storage.DeleteStoredFileAsync(2, 5, storedV1.StoredFileKey);
            Assert.False(File.Exists(fullDiskPathV1));
            await storage.DeleteStoredFileAsync(2, 5, storedV1.StoredFileKey);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DocumentRetentionService_ClearsWrappedKeyDeletesFilePreservesHistoryAndIsIdempotent()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "RealEstateRetentionTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var options = Options.Create(new DocumentStorageOptions
            {
                RootPath = tempRoot,
                EncryptAtRest = true
            });
            var storage = new LocalTenantDocumentStorageService(options, new XorTestProtector());

            var expiredStored = await storage.SaveAsync(1, 1, 10, 1, ".pdf", CreateMinimalValidPdf("Old V1"));
            var activeStored = await storage.SaveAsync(1, 1, 10, 2, ".pdf", CreateMinimalValidPdf("Current V2"));

            var utcNow = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
            var doc = new CustomerDocument
            {
                CustomerDocumentId = 1,
                DocumentCode = "DOC-2026-000010",
                LeadId = 10,
                DocumentType = CustomerDocumentTypes.GovernmentId,
                Status = CustomerDocumentStatuses.Approved,
                CurrentVersionNumber = 2,
                OriginalFileName = "id_v2.pdf",
                StoredFileKey = activeStored.StoredFileKey,
                ContentType = "application/pdf",
                FileSizeBytes = activeStored.FileSizeBytes,
                Sha256Hash = activeStored.Sha256Hash,
                SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                SecurityScannedAtUtc = utcNow,
                UploadedByUserId = "agent-1",
                UploadedAtUtc = utcNow,
                RetentionExpiresAtUtc = utcNow.AddDays(300)
            };

            var v1 = new CustomerDocumentVersion
            {
                CustomerDocumentVersionId = 1,
                CustomerDocumentId = 1,
                CustomerDocument = doc,
                VersionNumber = 1,
                OriginalFileName = "id_v1.pdf",
                StoredFileKey = expiredStored.StoredFileKey,
                WrappedEncryptionKey = expiredStored.WrappedEncryptionKey,
                ContentType = "application/pdf",
                FileSizeBytes = expiredStored.FileSizeBytes,
                Sha256Hash = expiredStored.Sha256Hash,
                SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                SecurityScannedAtUtc = utcNow.AddDays(-400),
                UploadedByUserId = "agent-1",
                UploadedAtUtc = utcNow.AddDays(-400),
                IsCurrent = false,
                SupersededAtUtc = utcNow.AddDays(-390),
                RetentionExpiresAtUtc = utcNow.AddDays(-1)
            };

            var v2 = new CustomerDocumentVersion
            {
                CustomerDocumentVersionId = 2,
                CustomerDocumentId = 1,
                CustomerDocument = doc,
                VersionNumber = 2,
                OriginalFileName = "id_v2.pdf",
                StoredFileKey = activeStored.StoredFileKey,
                WrappedEncryptionKey = activeStored.WrappedEncryptionKey,
                ContentType = "application/pdf",
                FileSizeBytes = activeStored.FileSizeBytes,
                Sha256Hash = activeStored.Sha256Hash,
                SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                SecurityScannedAtUtc = utcNow,
                UploadedByUserId = "agent-1",
                UploadedAtUtc = utcNow,
                IsCurrent = true,
                RetentionExpiresAtUtc = utcNow.AddDays(300)
            };

            doc.Versions.Add(v1);
            doc.Versions.Add(v2);
            doc.ReviewHistory.Add(new CustomerDocumentReviewHistory
            {
                VersionNumber = 1,
                Action = CustomerDocumentHistoryActions.Rejected,
                FromStatus = CustomerDocumentStatuses.PendingReview,
                ToStatus = CustomerDocumentStatuses.Rejected,
                ActorUserId = "admin-1",
                ActorDisplayName = "Admin User",
                ActorRole = "Admin",
                Reason = "Blurry photo",
                CreatedAtUtc = utcNow.AddDays(-395)
            });

            var retention = new DocumentRetentionService(storage, TimeProvider.System);
            var firstPurge = await retention.DisposeExpiredVersionsCoreAsync(
                new[] { v1, v2 },
                utcNow,
                companyId: 1,
                companyDatabaseId: 1);

            Assert.Equal(1, firstPurge.DisposedVersionCount);
            Assert.Equal(0, firstPurge.DisposedCurrentDocumentCount);
            Assert.True(v1.IsDisposed);
            Assert.Equal(utcNow, v1.DisposedAtUtc);
            Assert.Null(v1.WrappedEncryptionKey);
            Assert.False(v2.IsDisposed);
            Assert.NotNull(v2.WrappedEncryptionKey);
            Assert.False(doc.IsDisposed);
            Assert.Single(doc.ReviewHistory);

            var expiredDiskPath = Path.Combine(tempRoot, expiredStored.StoredFileKey.Replace('/', Path.DirectorySeparatorChar));
            var activeDiskPath = Path.Combine(tempRoot, activeStored.StoredFileKey.Replace('/', Path.DirectorySeparatorChar));
            Assert.False(File.Exists(expiredDiskPath));
            Assert.True(File.Exists(activeDiskPath));

            // Repeated purge execution must be safe and idempotent
            var secondPurge = await retention.DisposeExpiredVersionsCoreAsync(
                new[] { v1, v2 },
                utcNow.AddHours(1),
                companyId: 1,
                companyDatabaseId: 1);
            Assert.Equal(0, secondPurge.DisposedVersionCount);
            Assert.Equal(0, secondPurge.DisposedCurrentDocumentCount);
            Assert.Equal(utcNow, v1.DisposedAtUtc);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void TenantCrmModel_ConfiguresPropertyScopedUniqueIndexesAndChecksForCustomerDocuments()
    {
        var dbOptions = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(dbOptions);
        var model = db.GetService<IDesignTimeModel>().Model;

        var docEntity = model.FindEntityType(typeof(CustomerDocument));
        Assert.NotNull(docEntity);

        var indexes = docEntity!.GetIndexes().ToList();
        Assert.Contains(indexes, i =>
            i.IsUnique &&
            i.GetDatabaseName() == "UX_CustomerDocuments_LeadId_DocumentType_NullProperty" &&
            i.GetFilter() == "[PropertyId] IS NULL");
        Assert.Contains(indexes, i =>
            i.IsUnique &&
            i.GetDatabaseName() == "UX_CustomerDocuments_LeadId_PropertyId_DocumentType" &&
            i.GetFilter() == "[PropertyId] IS NOT NULL");

        var checks = docEntity.GetCheckConstraints().Select(c => c.Name).ToList();
        Assert.Contains("CK_CustomerDocuments_ScopeConsistency", checks);
        Assert.Contains("CK_CustomerDocuments_Status", checks);

        var versionEntity = model.FindEntityType(typeof(CustomerDocumentVersion));
        Assert.NotNull(versionEntity);
        var wrappedKeyProp = versionEntity!.FindProperty(nameof(CustomerDocumentVersion.WrappedEncryptionKey));
        Assert.NotNull(wrappedKeyProp);
        Assert.True(wrappedKeyProp!.IsNullable);
        Assert.Equal(1000, wrappedKeyProp.GetMaxLength());
    }
}
