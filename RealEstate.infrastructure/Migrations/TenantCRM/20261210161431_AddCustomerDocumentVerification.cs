using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCustomerDocumentVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RequiresRepresentativeAuthorization",
                table: "Properties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SellerLeadId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequiredAdditionalDocumentTypes",
                table: "Offers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequiresSourceOfFundsVerification",
                table: "Offers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CustomerDocuments",
                columns: table => new
                {
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    DocumentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, defaultValue: "PendingReview"),
                    CurrentVersionNumber = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    StoredFileKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SecurityScanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Passed"),
                    SecurityScannedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpirationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SubmissionNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UploadedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReviewNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RetentionExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDisposed = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    DisposedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDocuments", x => x.CustomerDocumentId);
                    table.CheckConstraint("CK_CustomerDocuments_CurrentVersionNumber_Positive", "[CurrentVersionNumber] >= 1");
                    table.CheckConstraint("CK_CustomerDocuments_DocumentCode_NotBlank", "LEN(LTRIM(RTRIM([DocumentCode]))) > 0");
                    table.CheckConstraint("CK_CustomerDocuments_DocumentType", "[DocumentType] IN (N'GovernmentId', N'ProofOfIncomeOrFunds', N'TaxIdentificationDocument', N'BuyerIntentForm', N'ProofOfOwnershipTitle', N'AuthorityToSell', N'TaxDeclarationOrReceipt', N'SpaOrCorporateAuthorization')");
                    table.CheckConstraint("CK_CustomerDocuments_FileSizeBytes_Positive", "[FileSizeBytes] > 0");
                    table.CheckConstraint("CK_CustomerDocuments_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([OriginalFileName]))) > 0 AND LEN(LTRIM(RTRIM([StoredFileKey]))) > 0 AND LEN(LTRIM(RTRIM([ContentType]))) > 0 AND LEN(LTRIM(RTRIM([Sha256Hash]))) > 0 AND LEN(LTRIM(RTRIM([UploadedByUserId]))) > 0");
                    table.CheckConstraint("CK_CustomerDocuments_ScopeConsistency", "(([DocumentType] IN (N'GovernmentId', N'ProofOfIncomeOrFunds', N'TaxIdentificationDocument', N'BuyerIntentForm') AND [PropertyId] IS NULL) OR ([DocumentType] IN (N'ProofOfOwnershipTitle', N'AuthorityToSell', N'TaxDeclarationOrReceipt', N'SpaOrCorporateAuthorization') AND [PropertyId] IS NOT NULL))");
                    table.CheckConstraint("CK_CustomerDocuments_SecurityScanStatus", "[SecurityScanStatus] IN (N'Passed', N'Rejected')");
                    table.CheckConstraint("CK_CustomerDocuments_Status", "[Status] IN (N'PendingReview', N'Approved', N'Rejected', N'ReplacementRequired')");
                    table.ForeignKey(
                        name: "FK_CustomerDocuments_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "LeadId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerDocuments_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "PropertyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerDocumentReviewHistories",
                columns: table => new
                {
                    CustomerDocumentReviewHistoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ToStatus = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ActorUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ActorDisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ActorRole = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDocumentReviewHistories", x => x.CustomerDocumentReviewHistoryId);
                    table.CheckConstraint("CK_CustomerDocumentReviewHistories_Action", "[Action] IN (N'Submitted', N'Replaced', N'Approved', N'Rejected', N'ReplacementRequested')");
                    table.CheckConstraint("CK_CustomerDocumentReviewHistories_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([ActorUserId]))) > 0 AND LEN(LTRIM(RTRIM([ActorDisplayName]))) > 0 AND LEN(LTRIM(RTRIM([ActorRole]))) > 0 AND LEN(LTRIM(RTRIM([ToStatus]))) > 0");
                    table.CheckConstraint("CK_CustomerDocumentReviewHistories_VersionNumber_Positive", "[VersionNumber] >= 1");
                    table.ForeignKey(
                        name: "FK_CustomerDocumentReviewHistories_CustomerDocuments_CustomerDocumentId",
                        column: x => x.CustomerDocumentId,
                        principalTable: "CustomerDocuments",
                        principalColumn: "CustomerDocumentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerDocumentVersions",
                columns: table => new
                {
                    CustomerDocumentVersionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    StoredFileKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    WrappedEncryptionKey = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SecurityScanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Passed"),
                    SecurityScannedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpirationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SubmissionNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UploadedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    SupersededAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RetentionExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDisposed = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    DisposedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDocumentVersions", x => x.CustomerDocumentVersionId);
                    table.CheckConstraint("CK_CustomerDocumentVersions_FileSizeBytes_Positive", "[FileSizeBytes] > 0");
                    table.CheckConstraint("CK_CustomerDocumentVersions_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([OriginalFileName]))) > 0 AND LEN(LTRIM(RTRIM([StoredFileKey]))) > 0 AND LEN(LTRIM(RTRIM([ContentType]))) > 0 AND LEN(LTRIM(RTRIM([Sha256Hash]))) > 0 AND LEN(LTRIM(RTRIM([UploadedByUserId]))) > 0");
                    table.CheckConstraint("CK_CustomerDocumentVersions_SecurityScanStatus", "[SecurityScanStatus] IN (N'Passed', N'Rejected')");
                    table.CheckConstraint("CK_CustomerDocumentVersions_VersionNumber_Positive", "[VersionNumber] >= 1");
                    table.ForeignKey(
                        name: "FK_CustomerDocumentVersions_CustomerDocuments_CustomerDocumentId",
                        column: x => x.CustomerDocumentId,
                        principalTable: "CustomerDocuments",
                        principalColumn: "CustomerDocumentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Properties_SellerLeadId",
                table: "Properties",
                column: "SellerLeadId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocumentReviewHistories_DocId_CreatedAtUtc",
                table: "CustomerDocumentReviewHistories",
                columns: new[] { "CustomerDocumentId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocuments_LeadId",
                table: "CustomerDocuments",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocuments_PropertyId",
                table: "CustomerDocuments",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocuments_RetentionExpiresAtUtc",
                table: "CustomerDocuments",
                column: "RetentionExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocuments_Status_UploadedAtUtc",
                table: "CustomerDocuments",
                columns: new[] { "Status", "UploadedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerDocuments_DocumentCode",
                table: "CustomerDocuments",
                column: "DocumentCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CustomerDocuments_LeadId_DocumentType_NullProperty",
                table: "CustomerDocuments",
                columns: new[] { "LeadId", "DocumentType" },
                unique: true,
                filter: "[PropertyId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerDocuments_LeadId_PropertyId_DocumentType",
                table: "CustomerDocuments",
                columns: new[] { "LeadId", "PropertyId", "DocumentType" },
                unique: true,
                filter: "[PropertyId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDocumentVersions_RetentionExpiresAtUtc",
                table: "CustomerDocumentVersions",
                column: "RetentionExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerDocumentVersions_DocId_Version",
                table: "CustomerDocumentVersions",
                columns: new[] { "CustomerDocumentId", "VersionNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_Leads_SellerLeadId",
                table: "Properties",
                column: "SellerLeadId",
                principalTable: "Leads",
                principalColumn: "LeadId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Properties_Leads_SellerLeadId",
                table: "Properties");

            migrationBuilder.DropTable(
                name: "CustomerDocumentReviewHistories");

            migrationBuilder.DropTable(
                name: "CustomerDocumentVersions");

            migrationBuilder.DropTable(
                name: "CustomerDocuments");

            migrationBuilder.DropIndex(
                name: "IX_Properties_SellerLeadId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "RequiresRepresentativeAuthorization",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SellerLeadId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "RequiredAdditionalDocumentTypes",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "RequiresSourceOfFundsVerification",
                table: "Offers");
        }
    }
}
