using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCustomerLoyaltyBenefitsPromotionsAndReferrals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReferralNotes",
                table: "Leads",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReferredByCustomerId",
                table: "Leads",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LoyaltyTierBenefits",
                columns: table => new
                {
                    LoyaltyTierBenefitId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BenefitCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LoyaltyTierConfigId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Category = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    IncludeHigherTiers = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RedemptionLimitType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    MaxRedemptionsPerCustomer = table.Column<int>(type: "int", nullable: true),
                    ValidFromUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ValidUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyTierBenefits", x => x.LoyaltyTierBenefitId);
                    table.CheckConstraint("CK_LoyaltyTierBenefits_Category", "[Category] IN (N'ServicePrivilege', N'ConsultationAssistance', N'DocumentationAssistance', N'PartnerDiscount', N'ReferralPerk', N'ExclusiveOffer')");
                    table.CheckConstraint("CK_LoyaltyTierBenefits_DisplayOrder_NonNegative", "[DisplayOrder] >= 0");
                    table.CheckConstraint("CK_LoyaltyTierBenefits_MaxRedemptions", "([RedemptionLimitType] = N'MaxPerCustomer' AND [MaxRedemptionsPerCustomer] IS NOT NULL AND [MaxRedemptionsPerCustomer] >= 1) OR ([RedemptionLimitType] <> N'MaxPerCustomer' AND [MaxRedemptionsPerCustomer] IS NULL)");
                    table.CheckConstraint("CK_LoyaltyTierBenefits_RedemptionLimitType", "[RedemptionLimitType] IN (N'Unlimited', N'OncePerCustomer', N'MaxPerCustomer', N'OncePerYear')");
                    table.CheckConstraint("CK_LoyaltyTierBenefits_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([BenefitCode]))) > 0 AND LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                    table.CheckConstraint("CK_LoyaltyTierBenefits_ValidityWindow", "[ValidFromUtc] IS NULL OR [ValidUntilUtc] IS NULL OR [ValidUntilUtc] > [ValidFromUtc]");
                    table.ForeignKey(
                        name: "FK_LoyaltyTierBenefits_LoyaltyTierConfigs_LoyaltyTierConfigId",
                        column: x => x.LoyaltyTierConfigId,
                        principalTable: "LoyaltyTierConfigs",
                        principalColumn: "LoyaltyTierConfigId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Promotions",
                columns: table => new
                {
                    PromotionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PromotionCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: false),
                    Category = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    TargetAudience = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    AllowedTierCodes = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StartAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    GlobalRedemptionLimit = table.Column<int>(type: "int", nullable: true),
                    PerCustomerRedemptionLimit = table.Column<int>(type: "int", nullable: true),
                    CurrentRedemptionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    TermsAndConditions = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Promotions", x => x.PromotionId);
                    table.CheckConstraint("CK_Promotions_AllowedTierCodes", "([TargetAudience] = N'SpecificLoyaltyTiers' AND [AllowedTierCodes] IS NOT NULL AND LEN(LTRIM(RTRIM([AllowedTierCodes]))) > 0) OR ([TargetAudience] <> N'SpecificLoyaltyTiers' AND [AllowedTierCodes] IS NULL)");
                    table.CheckConstraint("CK_Promotions_Category", "[Category] IN (N'ReturnBuyerOffer', N'LoyaltyExclusive', N'ReferralCampaign', N'ServicePrivilege', N'PartnerDiscount', N'SeasonalOffer')");
                    table.CheckConstraint("CK_Promotions_CurrentRedemptionCount", "[CurrentRedemptionCount] >= 0 AND ([GlobalRedemptionLimit] IS NULL OR [CurrentRedemptionCount] <= [GlobalRedemptionLimit])");
                    table.CheckConstraint("CK_Promotions_DateWindow", "[EndAtUtc] > [StartAtUtc]");
                    table.CheckConstraint("CK_Promotions_GlobalLimit", "[GlobalRedemptionLimit] IS NULL OR [GlobalRedemptionLimit] >= 1");
                    table.CheckConstraint("CK_Promotions_PerCustomerLimit", "[PerCustomerRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] >= 1");
                    table.CheckConstraint("CK_Promotions_PerCustomerLimit_Leq_GlobalLimit", "[GlobalRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] <= [GlobalRedemptionLimit]");
                    table.CheckConstraint("CK_Promotions_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([PromotionCode]))) > 0 AND LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                    table.CheckConstraint("CK_Promotions_Status", "[Status] IN (N'Draft', N'Active', N'Paused', N'Ended', N'Archived')");
                    table.CheckConstraint("CK_Promotions_TargetAudience", "[TargetAudience] IN (N'AllActiveBuyers', N'SpecificLoyaltyTiers', N'FirstTimeBuyers', N'RepeatBuyers', N'ReferredBuyers')");
                });

            migrationBuilder.CreateTable(
                name: "CustomerBenefitRedemptions",
                columns: table => new
                {
                    CustomerBenefitRedemptionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RedemptionCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoyaltyTierBenefitId = table.Column<int>(type: "int", nullable: true),
                    PromotionId = table.Column<int>(type: "int", nullable: true),
                    SalesOpportunityId = table.Column<int>(type: "int", nullable: true),
                    TierCodeSnapshot = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BenefitOrPromotionTitleSnapshot = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Recorded"),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RecordedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    FulfilledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FulfilledByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    VoidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VoidedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    VoidReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerBenefitRedemptions", x => x.CustomerBenefitRedemptionId);
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_ExactlyOneTarget", "(([LoyaltyTierBenefitId] IS NOT NULL AND [PromotionId] IS NULL) OR ([LoyaltyTierBenefitId] IS NULL AND [PromotionId] IS NOT NULL))");
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_IdempotencyKey_NotBlank", "[IdempotencyKey] IS NULL OR LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0");
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([RedemptionCode]))) > 0 AND LEN(LTRIM(RTRIM([BenefitOrPromotionTitleSnapshot]))) > 0 AND LEN(LTRIM(RTRIM([RecordedByUserId]))) > 0");
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_Status", "[Status] IN (N'Recorded', N'Fulfilled', N'Voided')");
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_StatusAudit", "([Status] = N'Recorded' AND [FulfilledAtUtc] IS NULL AND [FulfilledByUserId] IS NULL AND [VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR ([Status] = N'Fulfilled' AND [FulfilledAtUtc] IS NOT NULL AND [FulfilledByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([FulfilledByUserId]))) > 0 AND [VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR ([Status] = N'Voided' AND [FulfilledAtUtc] IS NULL AND [FulfilledByUserId] IS NULL AND [VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([VoidedByUserId]))) > 0 AND [VoidReason] IS NOT NULL AND LEN(LTRIM(RTRIM([VoidReason]))) > 0)");
                    table.CheckConstraint("CK_CustomerBenefitRedemptions_TierCodeSnapshot", "[TierCodeSnapshot] IN (N'Standard', N'Silver', N'Gold', N'Platinum')");
                    table.ForeignKey(
                        name: "FK_CustomerBenefitRedemptions_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerBenefitRedemptions_LoyaltyTierBenefits_LoyaltyTierBenefitId",
                        column: x => x.LoyaltyTierBenefitId,
                        principalTable: "LoyaltyTierBenefits",
                        principalColumn: "LoyaltyTierBenefitId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerBenefitRedemptions_Promotions_PromotionId",
                        column: x => x.PromotionId,
                        principalTable: "Promotions",
                        principalColumn: "PromotionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerBenefitRedemptions_SalesOpportunities_SalesOpportunityId",
                        column: x => x.SalesOpportunityId,
                        principalTable: "SalesOpportunities",
                        principalColumn: "SalesOpportunityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Leads_ReferredByCustomerId",
                table: "Leads",
                column: "ReferredByCustomerId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Leads_ReferralNotes_NotBlankWhenPresent",
                table: "Leads",
                sql: "[ReferralNotes] IS NULL OR LEN(LTRIM(RTRIM([ReferralNotes]))) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Leads_ReferralNotes_RequiresReferrer",
                table: "Leads",
                sql: "[ReferralNotes] IS NULL OR [ReferredByCustomerId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBenefitRedemptions_BenefitId_CustomerId_Status",
                table: "CustomerBenefitRedemptions",
                columns: new[] { "LoyaltyTierBenefitId", "CustomerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBenefitRedemptions_CustomerId_RecordedAtUtc",
                table: "CustomerBenefitRedemptions",
                columns: new[] { "CustomerId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBenefitRedemptions_PromotionId_CustomerId_Status",
                table: "CustomerBenefitRedemptions",
                columns: new[] { "PromotionId", "CustomerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBenefitRedemptions_SalesOpportunityId",
                table: "CustomerBenefitRedemptions",
                column: "SalesOpportunityId");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerBenefitRedemptions_CustomerId_IdempotencyKey",
                table: "CustomerBenefitRedemptions",
                columns: new[] { "CustomerId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerBenefitRedemptions_RedemptionCode",
                table: "CustomerBenefitRedemptions",
                column: "RedemptionCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyTierBenefits_Tier_Active_DisplayOrder",
                table: "LoyaltyTierBenefits",
                columns: new[] { "LoyaltyTierConfigId", "IsActive", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_LoyaltyTierBenefits_BenefitCode",
                table: "LoyaltyTierBenefits",
                column: "BenefitCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Promotions_Status_Window",
                table: "Promotions",
                columns: new[] { "Status", "StartAtUtc", "EndAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_Promotions_PromotionCode",
                table: "Promotions",
                column: "PromotionCode",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Leads_Customers_ReferredByCustomerId",
                table: "Leads",
                column: "ReferredByCustomerId",
                principalTable: "Customers",
                principalColumn: "CustomerId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Leads_Customers_ReferredByCustomerId",
                table: "Leads");

            migrationBuilder.DropTable(
                name: "CustomerBenefitRedemptions");

            migrationBuilder.DropTable(
                name: "LoyaltyTierBenefits");

            migrationBuilder.DropTable(
                name: "Promotions");

            migrationBuilder.DropIndex(
                name: "IX_Leads_ReferredByCustomerId",
                table: "Leads");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Leads_ReferralNotes_NotBlankWhenPresent",
                table: "Leads");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Leads_ReferralNotes_RequiresReferrer",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "ReferralNotes",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "ReferredByCustomerId",
                table: "Leads");
        }
    }
}
