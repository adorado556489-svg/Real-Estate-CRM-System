using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCustomerLoyaltyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerLoyaltyHistories",
                columns: table => new
                {
                    CustomerLoyaltyHistoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    FromTierCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ToTierCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CompletedPurchasesCount = table.Column<int>(type: "int", nullable: false),
                    VerifiedTransactionValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TriggerSource = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TriggerReferenceId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ChangedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ChangedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerLoyaltyHistories", x => x.CustomerLoyaltyHistoryId);
                    table.CheckConstraint("CK_CustomerLoyaltyHistories_FromTierCode", "[FromTierCode] IN (N'NotApplicable', N'Standard', N'Silver', N'Gold', N'Platinum')");
                    table.CheckConstraint("CK_CustomerLoyaltyHistories_Purchases_NonNegative", "[CompletedPurchasesCount] >= 0");
                    table.CheckConstraint("CK_CustomerLoyaltyHistories_ToTierCode", "[ToTierCode] IN (N'NotApplicable', N'Standard', N'Silver', N'Gold', N'Platinum')");
                    table.CheckConstraint("CK_CustomerLoyaltyHistories_TriggerSource_NotBlank", "LEN(LTRIM(RTRIM([TriggerSource]))) > 0");
                    table.CheckConstraint("CK_CustomerLoyaltyHistories_Value_NonNegative", "[VerifiedTransactionValue] >= 0");
                    table.ForeignKey(
                        name: "FK_CustomerLoyaltyHistories_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyRecalculationRequests",
                columns: table => new
                {
                    LoyaltyRecalculationRequestId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Scope = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    LeadId = table.Column<int>(type: "int", nullable: true),
                    DedupKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Pending"),
                    TriggerSource = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TriggerReferenceId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RequestedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ClaimToken = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LockedUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAttemptedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyRecalculationRequests", x => x.LoyaltyRecalculationRequestId);
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_CompletedAt", "([Status] = N'Completed' AND [CompletedAt] IS NOT NULL) OR ([Status] <> N'Completed' AND [CompletedAt] IS NULL)");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_DedupKey_NotBlank", "LEN(LTRIM(RTRIM([DedupKey]))) > 0");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_ProcessingLease", "([Status] = N'Processing' AND [ClaimToken] IS NOT NULL AND [LockedUntilUtc] IS NOT NULL) OR ([Status] <> N'Processing' AND [ClaimToken] IS NULL AND [LockedUntilUtc] IS NULL)");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_Scope", "[Scope] IN (N'Customer', N'Lead', N'TenantAll')");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_Status", "[Status] IN (N'Pending', N'Processing', N'Failed', N'Completed', N'Superseded')");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_Target", "([Scope] = N'Customer' AND [CustomerId] IS NOT NULL AND [LeadId] IS NULL) OR ([Scope] = N'Lead' AND [LeadId] IS NOT NULL AND [CustomerId] IS NULL) OR ([Scope] = N'TenantAll' AND [CustomerId] IS NULL AND [LeadId] IS NULL)");
                    table.CheckConstraint("CK_LoyaltyRecalculationRequests_TriggerSource_NotBlank", "LEN(LTRIM(RTRIM([TriggerSource]))) > 0");
                    table.ForeignKey(
                        name: "FK_LoyaltyRecalculationRequests_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyRecalculationRequests_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "LeadId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyTierConfigs",
                columns: table => new
                {
                    LoyaltyTierConfigId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TierCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TierName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    TierRank = table.Column<int>(type: "int", nullable: false),
                    MinimumCompletedPurchases = table.Column<int>(type: "int", nullable: false),
                    MinimumVerifiedTransactionValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyTierConfigs", x => x.LoyaltyTierConfigId);
                    table.CheckConstraint("CK_LoyaltyTierConfigs_MinPurchases", "[MinimumCompletedPurchases] >= 1");
                    table.CheckConstraint("CK_LoyaltyTierConfigs_MinValue", "[MinimumVerifiedTransactionValue] >= 0");
                    table.CheckConstraint("CK_LoyaltyTierConfigs_TierCode", "[TierCode] IN (N'Silver', N'Gold', N'Platinum')");
                    table.CheckConstraint("CK_LoyaltyTierConfigs_TierName_NotBlank", "LEN(LTRIM(RTRIM([TierName]))) > 0");
                    table.CheckConstraint("CK_LoyaltyTierConfigs_TierRank", "[TierRank] IN (1, 2, 3)");
                });

            migrationBuilder.CreateTable(
                name: "CustomerLoyaltyProfiles",
                columns: table => new
                {
                    CustomerLoyaltyProfileId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CurrentTierConfigId = table.Column<int>(type: "int", nullable: true),
                    CompletedPurchasesCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    VerifiedTransactionValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    QualifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastEvaluatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerLoyaltyProfiles", x => x.CustomerLoyaltyProfileId);
                    table.CheckConstraint("CK_CustomerLoyaltyProfiles_Purchases_NonNegative", "[CompletedPurchasesCount] >= 0");
                    table.CheckConstraint("CK_CustomerLoyaltyProfiles_Value_NonNegative", "[VerifiedTransactionValue] >= 0");
                    table.ForeignKey(
                        name: "FK_CustomerLoyaltyProfiles_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerLoyaltyProfiles_LoyaltyTierConfigs_CurrentTierConfigId",
                        column: x => x.CurrentTierConfigId,
                        principalTable: "LoyaltyTierConfigs",
                        principalColumn: "LoyaltyTierConfigId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerLoyaltyHistories_CustomerId_ChangedAt",
                table: "CustomerLoyaltyHistories",
                columns: new[] { "CustomerId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerLoyaltyProfiles_CurrentTierConfigId",
                table: "CustomerLoyaltyProfiles",
                column: "CurrentTierConfigId");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerLoyaltyProfiles_CustomerId",
                table: "CustomerLoyaltyProfiles",
                column: "CustomerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRecalculationRequests_CustomerId",
                table: "LoyaltyRecalculationRequests",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRecalculationRequests_LeadId",
                table: "LoyaltyRecalculationRequests",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRecalculationRequests_Status_LockedUntilUtc",
                table: "LoyaltyRecalculationRequests",
                columns: new[] { "Status", "LockedUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRecalculationRequests_Status_RequestedAt",
                table: "LoyaltyRecalculationRequests",
                columns: new[] { "Status", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_LoyaltyRecalculationRequests_ActiveDedupKey",
                table: "LoyaltyRecalculationRequests",
                column: "DedupKey",
                unique: true,
                filter: "[Status] IN (N'Pending', N'Failed')");

            migrationBuilder.CreateIndex(
                name: "UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll",
                table: "LoyaltyRecalculationRequests",
                column: "Scope",
                unique: true,
                filter: "[Scope] = N'TenantAll' AND [Status] = N'Processing'");

            migrationBuilder.CreateIndex(
                name: "UX_LoyaltyTierConfigs_TierCode",
                table: "LoyaltyTierConfigs",
                column: "TierCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_LoyaltyTierConfigs_TierRank",
                table: "LoyaltyTierConfigs",
                column: "TierRank",
                unique: true);

            // Deterministically seed default Silver/Gold/Platinum thresholds if missing without overwriting Admin customizations.
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [dbo].[LoyaltyTierConfigs] WHERE [TierCode] = N'Silver' OR [TierRank] = 1)
BEGIN
    INSERT INTO [dbo].[LoyaltyTierConfigs]
        ([TierCode], [TierName], [TierRank], [MinimumCompletedPurchases], [MinimumVerifiedTransactionValue], [IsActive], [CreatedAt], [UpdatedAt], [CreatedByUserId], [UpdatedByUserId])
    VALUES
        (N'Silver', N'Silver', 1, 1, 10000000.00, CAST(1 AS bit), '2026-12-11T00:00:00.0000000', NULL, NULL, NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [dbo].[LoyaltyTierConfigs] WHERE [TierCode] = N'Gold' OR [TierRank] = 2)
BEGIN
    INSERT INTO [dbo].[LoyaltyTierConfigs]
        ([TierCode], [TierName], [TierRank], [MinimumCompletedPurchases], [MinimumVerifiedTransactionValue], [IsActive], [CreatedAt], [UpdatedAt], [CreatedByUserId], [UpdatedByUserId])
    VALUES
        (N'Gold', N'Gold', 2, 2, 20000000.00, CAST(1 AS bit), '2026-12-11T00:00:00.0000000', NULL, NULL, NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [dbo].[LoyaltyTierConfigs] WHERE [TierCode] = N'Platinum' OR [TierRank] = 3)
BEGIN
    INSERT INTO [dbo].[LoyaltyTierConfigs]
        ([TierCode], [TierName], [TierRank], [MinimumCompletedPurchases], [MinimumVerifiedTransactionValue], [IsActive], [CreatedAt], [UpdatedAt], [CreatedByUserId], [UpdatedByUserId])
    VALUES
        (N'Platinum', N'Platinum', 3, 3, 30000000.00, CAST(1 AS bit), '2026-12-11T00:00:00.0000000', NULL, NULL, NULL);
END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerLoyaltyHistories");

            migrationBuilder.DropTable(
                name: "CustomerLoyaltyProfiles");

            migrationBuilder.DropTable(
                name: "LoyaltyRecalculationRequests");

            migrationBuilder.DropTable(
                name: "LoyaltyTierConfigs");
        }
    }
}
