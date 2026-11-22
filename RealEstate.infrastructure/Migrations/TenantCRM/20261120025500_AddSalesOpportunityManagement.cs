using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddSalesOpportunityManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SalesOpportunities",
                columns: table => new
                {
                    SalesOpportunityId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OpportunityCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    AssignedAgentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Prospecting"),
                    StageChangedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EstimatedValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ExpectedCloseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesOpportunities", x => x.SalesOpportunityId);
                    table.CheckConstraint("CK_SalesOpportunities_Cancellation", "([Stage] = N'Cancelled' AND [CancelledAt] IS NOT NULL) OR ([Stage] <> N'Cancelled' AND [CancelledAt] IS NULL)");
                    table.CheckConstraint("CK_SalesOpportunities_EstimatedValue", "[EstimatedValue] IS NULL OR [EstimatedValue] > 0");
                    table.CheckConstraint("CK_SalesOpportunities_Stage", "[Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold', N'Cancelled')");
                    table.ForeignKey(
                        name: "FK_SalesOpportunities_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "LeadId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesOpportunities_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "PropertyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesOpportunities_AssignedAgentUserId_Stage",
                table: "SalesOpportunities",
                columns: new[] { "AssignedAgentUserId", "Stage" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesOpportunities_LeadId",
                table: "SalesOpportunities",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOpportunities_OpportunityCode",
                table: "SalesOpportunities",
                column: "OpportunityCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesOpportunities_PropertyId",
                table: "SalesOpportunities",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOpportunities_Stage_ExpectedCloseDate",
                table: "SalesOpportunities",
                columns: new[] { "Stage", "ExpectedCloseDate" });

            migrationBuilder.CreateIndex(
                name: "UX_SalesOpportunities_Lead_Property_Open",
                table: "SalesOpportunities",
                columns: new[] { "LeadId", "PropertyId" },
                unique: true,
                filter: "[IsActive] = 1 AND [Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalesOpportunities");
        }
    }
}
