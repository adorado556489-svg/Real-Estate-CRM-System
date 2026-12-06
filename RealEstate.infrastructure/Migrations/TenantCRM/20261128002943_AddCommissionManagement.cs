using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCommissionManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommissionRules",
                columns: table => new
                {
                    CommissionRuleId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RuleCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CalculationType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Percentage"),
                    RatePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommissionRules", x => x.CommissionRuleId);
                    table.CheckConstraint("CK_CommissionRules_CalculationType", "[CalculationType] IN (N'Percentage')");
                    table.CheckConstraint("CK_CommissionRules_CreatedByUserId_NotBlank", "LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                    table.CheckConstraint("CK_CommissionRules_Name_NotBlank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_CommissionRules_RatePercent", "[RatePercent] > 0 AND [RatePercent] <= 100");
                    table.CheckConstraint("CK_CommissionRules_RuleCode_NotBlank", "LEN(LTRIM(RTRIM([RuleCode]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "AgentCommissions",
                columns: table => new
                {
                    AgentCommissionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommissionCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SalesOpportunityId = table.Column<int>(type: "int", nullable: false),
                    OfferId = table.Column<int>(type: "int", nullable: false),
                    CommissionRuleId = table.Column<int>(type: "int", nullable: false),
                    CreditedAgentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    AppliedRuleCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    AppliedRuleName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    AppliedCalculationType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Percentage"),
                    AppliedRatePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    BasisAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CommissionAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Pending"),
                    EarnedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ApprovedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PaidByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PayoutDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PayoutMethod = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PayoutReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CancelledByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentCommissions", x => x.AgentCommissionId);
                    table.CheckConstraint("CK_AgentCommissions_AppliedCalculationType", "[AppliedCalculationType] IN (N'Percentage')");
                    table.CheckConstraint("CK_AgentCommissions_AppliedRatePercent", "[AppliedRatePercent] > 0 AND [AppliedRatePercent] <= 100");
                    table.CheckConstraint("CK_AgentCommissions_BasisAmount", "[BasisAmount] > 0");
                    table.CheckConstraint("CK_AgentCommissions_CommissionAmount", "[CommissionAmount] >= 0");
                    table.CheckConstraint("CK_AgentCommissions_PayoutMethod", "[PayoutMethod] IS NULL OR [PayoutMethod] IN (N'BankTransfer', N'Check', N'Cash', N'OnlinePayment', N'Other')");
                    table.CheckConstraint("CK_AgentCommissions_RequiredStrings_NotBlank", "LEN(LTRIM(RTRIM([CommissionCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleName]))) > 0 AND LEN(LTRIM(RTRIM([CreditedAgentUserId]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                    table.CheckConstraint("CK_AgentCommissions_Status", "[Status] IN (N'Pending', N'Approved', N'Paid', N'Cancelled')");
                    table.CheckConstraint("CK_AgentCommissions_StatusAudit", "([Status] = N'Pending' AND [ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Approved' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Paid' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NOT NULL AND [PaidByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([PaidByUserId]))) > 0 AND [PayoutDate] IS NOT NULL AND [PayoutDate] >= [EarnedDate] AND [PayoutMethod] IS NOT NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Cancelled' AND [CancelledAt] IS NOT NULL AND [CancelledByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([CancelledByUserId]))) > 0 AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND (([ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL) OR ([ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0)))");
                    table.ForeignKey(
                        name: "FK_AgentCommissions_CommissionRules_CommissionRuleId",
                        column: x => x.CommissionRuleId,
                        principalTable: "CommissionRules",
                        principalColumn: "CommissionRuleId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgentCommissions_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "Offers",
                        principalColumn: "OfferId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgentCommissions_SalesOpportunities_SalesOpportunityId",
                        column: x => x.SalesOpportunityId,
                        principalTable: "SalesOpportunities",
                        principalColumn: "SalesOpportunityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentCommissions_CommissionRuleId",
                table: "AgentCommissions",
                column: "CommissionRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentCommissions_CreditedAgentUserId_Status_EarnedDate",
                table: "AgentCommissions",
                columns: new[] { "CreditedAgentUserId", "Status", "EarnedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentCommissions_OfferId",
                table: "AgentCommissions",
                column: "OfferId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentCommissions_Status_EarnedDate",
                table: "AgentCommissions",
                columns: new[] { "Status", "EarnedDate" });

            migrationBuilder.CreateIndex(
                name: "UX_AgentCommissions_CommissionCode",
                table: "AgentCommissions",
                column: "CommissionCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AgentCommissions_IdempotencyKey",
                table: "AgentCommissions",
                column: "IdempotencyKey",
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_AgentCommissions_SalesOpportunity_Active",
                table: "AgentCommissions",
                column: "SalesOpportunityId",
                unique: true,
                filter: "[Status] IN (N'Pending', N'Approved', N'Paid')");

            migrationBuilder.CreateIndex(
                name: "UX_CommissionRules_RuleCode",
                table: "CommissionRules",
                column: "RuleCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CommissionRules_SingleActive",
                table: "CommissionRules",
                column: "IsActive",
                unique: true,
                filter: "[IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentCommissions");

            migrationBuilder.DropTable(
                name: "CommissionRules");
        }
    }
}
