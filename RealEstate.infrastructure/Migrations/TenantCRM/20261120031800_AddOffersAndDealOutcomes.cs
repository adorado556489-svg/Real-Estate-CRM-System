using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddOffersAndDealOutcomes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOpportunities_Stage",
                table: "SalesOpportunities");

            migrationBuilder.AddColumn<decimal>(
                name: "ClosedAmount",
                table: "SalesOpportunities",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAt",
                table: "SalesOpportunities",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LossReason",
                table: "SalesOpportunities",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutcomeNotes",
                table: "SalesOpportunities",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Offers",
                columns: table => new
                {
                    OfferId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesOpportunityId = table.Column<int>(type: "int", nullable: false),
                    OfferAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    FinancingType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProposedClosingDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ExpirationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TermsAndConditions = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RespondedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DecisionNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    WithdrawnAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    WithdrawalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Offers", x => x.OfferId);
                    table.CheckConstraint("CK_Offers_DateOrder", "[ExpirationDate] IS NULL OR [ProposedClosingDate] IS NULL OR [ProposedClosingDate] >= [ExpirationDate]");
                    table.CheckConstraint("CK_Offers_DecisionTimestamp", "([Status] IN (N'Accepted', N'Rejected') AND [RespondedAt] IS NOT NULL) OR ([Status] NOT IN (N'Accepted', N'Rejected') AND [RespondedAt] IS NULL)");
                    table.CheckConstraint("CK_Offers_OfferAmount", "[OfferAmount] > 0");
                    table.CheckConstraint("CK_Offers_Status", "[Status] IN (N'Draft', N'Submitted', N'Accepted', N'Rejected', N'Withdrawn', N'Expired')");
                    table.CheckConstraint("CK_Offers_SubmittedTimestamp", "([Status] = N'Draft' AND [SubmittedAt] IS NULL) OR ([Status] IN (N'Submitted', N'Accepted', N'Rejected', N'Expired') AND [SubmittedAt] IS NOT NULL) OR ([Status] = N'Withdrawn')");
                    table.CheckConstraint("CK_Offers_WithdrawalTimestamp", "([Status] = N'Withdrawn' AND [WithdrawnAt] IS NOT NULL) OR ([Status] <> N'Withdrawn' AND [WithdrawnAt] IS NULL)");
                    table.ForeignKey(
                        name: "FK_Offers_SalesOpportunities_SalesOpportunityId",
                        column: x => x.SalesOpportunityId,
                        principalTable: "SalesOpportunities",
                        principalColumn: "SalesOpportunityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_SalesOpportunities_Property_Won",
                table: "SalesOpportunities",
                column: "PropertyId",
                unique: true,
                filter: "[IsActive] = 1 AND [Stage] = N'Won'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOpportunities_ClosedOutcome",
                table: "SalesOpportunities",
                sql: "([Stage] = N'Won' AND [ClosedAt] IS NOT NULL AND [ClosedAmount] IS NOT NULL AND [ClosedAmount] > 0 AND [LossReason] IS NULL) OR ([Stage] = N'Lost' AND [ClosedAt] IS NOT NULL AND [ClosedAmount] IS NULL AND [LossReason] IS NOT NULL AND LTRIM(RTRIM([LossReason])) <> N'') OR ([Stage] NOT IN (N'Won', N'Lost') AND [ClosedAt] IS NULL AND [ClosedAmount] IS NULL AND [LossReason] IS NULL AND [OutcomeNotes] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOpportunities_Stage",
                table: "SalesOpportunities",
                sql: "[Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold', N'Won', N'Lost', N'Cancelled')");

            migrationBuilder.CreateIndex(
                name: "IX_Offers_SalesOpportunityId_CreatedAt",
                table: "Offers",
                columns: new[] { "SalesOpportunityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Offers_Status_ExpirationDate",
                table: "Offers",
                columns: new[] { "Status", "ExpirationDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Offers_SalesOpportunity_Accepted",
                table: "Offers",
                column: "SalesOpportunityId",
                unique: true,
                filter: "[IsActive] = 1 AND [Status] = N'Accepted'");

            migrationBuilder.CreateIndex(
                name: "UX_Offers_SalesOpportunity_Submitted",
                table: "Offers",
                column: "SalesOpportunityId",
                unique: true,
                filter: "[IsActive] = 1 AND [Status] = N'Submitted'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Offers");

            migrationBuilder.DropIndex(
                name: "UX_SalesOpportunities_Property_Won",
                table: "SalesOpportunities");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOpportunities_ClosedOutcome",
                table: "SalesOpportunities");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOpportunities_Stage",
                table: "SalesOpportunities");

            migrationBuilder.DropColumn(
                name: "ClosedAmount",
                table: "SalesOpportunities");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "SalesOpportunities");

            migrationBuilder.DropColumn(
                name: "LossReason",
                table: "SalesOpportunities");

            migrationBuilder.DropColumn(
                name: "OutcomeNotes",
                table: "SalesOpportunities");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOpportunities_Stage",
                table: "SalesOpportunities",
                sql: "[Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold', N'Cancelled')");
        }
    }
}
