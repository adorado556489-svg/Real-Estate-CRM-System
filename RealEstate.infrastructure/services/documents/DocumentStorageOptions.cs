using System;
using System.IO;

namespace RealEstate.infrastructure.services.documents
{
    public sealed class DocumentStorageOptions
    {
        public const string SectionName = "DocumentStorage";

        public const long DefaultMaxFileSizeBytes = 10 * 1024 * 1024;
        public const int DefaultActiveRetentionDays = 1825;
        public const int DefaultSupersededOrRejectedRetentionDays = 365;

        public string RootPath { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RealEstateCRM",
            "DocumentVault");

        public long MaxFileSizeBytes { get; set; } = DefaultMaxFileSizeBytes;

        public int ActiveRetentionDays { get; set; } = DefaultActiveRetentionDays;

        public int SupersededOrRejectedRetentionDays { get; set; } = DefaultSupersededOrRejectedRetentionDays;

        public bool EncryptAtRest { get; set; } = true;
    }
}
