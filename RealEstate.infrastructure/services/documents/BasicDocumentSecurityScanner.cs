using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.documents
{
    /// <summary>
    /// Built-in static file validation and active-content screening control for Customer Documents.
    /// Enforces extension/MIME allowlist (.pdf, .jpg, .jpeg, .png), size caps, magic-byte verification,
    /// executable/archive/HTML/script marker rejection, and active PDF directive blocking across the full payload.
    /// NOTE: This is NOT a genuine antivirus/malware scanning engine and does NOT guarantee malware-free files;
    /// integrate an external AV scanner via <see cref="IDocumentSecurityScanner"/> in production deployments.
    /// </summary>
    public sealed class BasicDocumentSecurityScanner : IDocumentSecurityScanner
    {
        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf",
            ".jpg",
            ".jpeg",
            ".png"
        };

        private static readonly string[] ForbiddenPdfDirectives =
        {
            "/JavaScript",
            "/JS",
            "/Launch",
            "/OpenAction",
            "/AA",
            "/EmbeddedFile",
            "/XFA",
            "/RichMedia"
        };

        private static readonly string[] ForbiddenTextPayloads =
        {
            "<script",
            "<!doctype html",
            "<html",
            "<svg",
            "<?php"
        };

        public Task<DocumentSecurityScanResult> ScanAsync(
            string? fileName,
            string? declaredContentType,
            byte[] content,
            long maxFileSizeBytes,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (content is null || content.Length == 0)
            {
                return Task.FromResult(Reject("Uploaded file cannot be empty."));
            }

            if (maxFileSizeBytes <= 0)
            {
                maxFileSizeBytes = DocumentStorageOptions.DefaultMaxFileSizeBytes;
            }

            if (content.LongLength > maxFileSizeBytes)
            {
                return Task.FromResult(Reject(
                    $"Uploaded file exceeds the maximum allowed size of {maxFileSizeBytes / (1024 * 1024)} MB."));
            }

            var extension = Path.GetExtension(fileName ?? string.Empty).Trim().ToLowerInvariant();
            if (!AllowedExtensions.Contains(extension))
            {
                return Task.FromResult(Reject(
                    "Unsupported file type. Only PDF (.pdf), JPEG (.jpg, .jpeg), and PNG (.png) files are allowed."));
            }

            if (HasDisallowedBinarySignature(content))
            {
                return Task.FromResult(Reject(
                    "File failed security inspection: executable or archive content is prohibited."));
            }

            if (ContainsForbiddenTextMarker(content, ForbiddenTextPayloads))
            {
                return Task.FromResult(Reject(
                    "File failed security inspection: embedded script or markup content is prohibited."));
            }

            var normalizedMime = NormalizeMime(declaredContentType);

            if (extension == ".pdf")
            {
                if (!HasPdfSignature(content))
                {
                    return Task.FromResult(Reject(
                        "File content does not match a valid PDF document signature."));
                }

                if (normalizedMime is not null &&
                    !string.Equals(normalizedMime, "application/pdf", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(normalizedMime, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(Reject(
                        "Declared MIME type does not match PDF file contents."));
                }

                if (ContainsForbiddenPdfDirective(content))
                {
                    return Task.FromResult(Reject(
                        "PDF failed security inspection: active scripts, launch actions, or embedded files are prohibited."));
                }

                return Task.FromResult(new DocumentSecurityScanResult(true, "application/pdf", ".pdf", null));
            }

            if (extension is ".jpg" or ".jpeg")
            {
                if (!HasJpegSignature(content))
                {
                    return Task.FromResult(Reject(
                        "File content does not match a valid JPEG image signature."));
                }

                if (normalizedMime is not null &&
                    !string.Equals(normalizedMime, "image/jpeg", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(normalizedMime, "image/pjpeg", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(normalizedMime, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(Reject(
                        "Declared MIME type does not match JPEG file contents."));
                }

                return Task.FromResult(new DocumentSecurityScanResult(true, "image/jpeg", ".jpg", null));
            }

            if (extension == ".png")
            {
                if (!HasPngSignature(content))
                {
                    return Task.FromResult(Reject(
                        "File content does not match a valid PNG image signature."));
                }

                if (normalizedMime is not null &&
                    !string.Equals(normalizedMime, "image/png", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(normalizedMime, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(Reject(
                        "Declared MIME type does not match PNG file contents."));
                }

                return Task.FromResult(new DocumentSecurityScanResult(true, "image/png", ".png", null));
            }

            return Task.FromResult(Reject("Unsupported file format."));
        }

        private static DocumentSecurityScanResult Reject(string reason) =>
            new(false, null, null, reason);

        private static string? NormalizeMime(string? declaredContentType)
        {
            if (string.IsNullOrWhiteSpace(declaredContentType))
            {
                return null;
            }

            var semicolonIndex = declaredContentType.IndexOf(';');
            var core = (semicolonIndex >= 0
                ? declaredContentType[..semicolonIndex]
                : declaredContentType).Trim();

            return string.IsNullOrWhiteSpace(core) ? null : core;
        }

        private static bool HasPdfSignature(byte[] bytes)
        {
            // %PDF-
            return bytes.Length >= 5 &&
                   bytes[0] == 0x25 &&
                   bytes[1] == 0x50 &&
                   bytes[2] == 0x44 &&
                   bytes[3] == 0x46 &&
                   bytes[4] == 0x2D;
        }

        private static bool HasJpegSignature(byte[] bytes)
        {
            return bytes.Length >= 3 &&
                   bytes[0] == 0xFF &&
                   bytes[1] == 0xD8 &&
                   bytes[2] == 0xFF;
        }

        private static bool HasPngSignature(byte[] bytes)
        {
            return bytes.Length >= 8 &&
                   bytes[0] == 0x89 &&
                   bytes[1] == 0x50 &&
                   bytes[2] == 0x4E &&
                   bytes[3] == 0x47 &&
                   bytes[4] == 0x0D &&
                   bytes[5] == 0x0A &&
                   bytes[6] == 0x1A &&
                   bytes[7] == 0x0A;
        }

        private static bool HasDisallowedBinarySignature(byte[] bytes)
        {
            // PE/MZ executable
            if (bytes.Length >= 2 && bytes[0] == 0x4D && bytes[1] == 0x5A)
            {
                return true;
            }

            // ELF binary
            if (bytes.Length >= 4 &&
                bytes[0] == 0x7F && bytes[1] == 0x45 && bytes[2] == 0x4C && bytes[3] == 0x46)
            {
                return true;
            }

            // ZIP / Office OpenXML archive
            if (bytes.Length >= 4 &&
                bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04)
            {
                return true;
            }

            // OLE compound binary (legacy .doc/.xls)
            if (bytes.Length >= 4 &&
                bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0)
            {
                return true;
            }

            return false;
        }

        private static bool ContainsForbiddenTextMarker(byte[] bytes, string[] markers)
        {
            // Scan the entire validated payload (bounded by the 10 MB upload cap) rather than only a prefix.
            var text = Encoding.Latin1.GetString(bytes);
            foreach (var marker in markers)
            {
                if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsForbiddenPdfDirective(byte[] bytes)
        {
            var text = Encoding.Latin1.GetString(bytes);
            foreach (var directive in ForbiddenPdfDirectives)
            {
                var startIndex = 0;
                while ((startIndex = text.IndexOf(directive, startIndex, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    var endIndex = startIndex + directive.Length;
                    // Match full PDF name token boundary (e.g. avoid false positive on /JSmith).
                    if (endIndex >= text.Length || !char.IsLetterOrDigit(text[endIndex]))
                    {
                        return true;
                    }

                    startIndex = endIndex;
                }
            }

            return false;
        }
    }
}
