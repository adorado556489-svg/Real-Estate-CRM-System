using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddViewingAppointmentManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ViewingAppointments",
                columns: table => new
                {
                    ViewingAppointmentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    AssignedAgentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ScheduledStartAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ScheduledEndAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Scheduled"),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    OutcomeNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ViewingAppointments", x => x.ViewingAppointmentId);
                    table.CheckConstraint("CK_ViewingAppointments_Status", "[Status] IN (N'Scheduled', N'Confirmed', N'Completed', N'Cancelled', N'NoShow')");
                    table.CheckConstraint("CK_ViewingAppointments_TimeRange", "[ScheduledEndAt] > [ScheduledStartAt]");
                    table.ForeignKey(
                        name: "FK_ViewingAppointments_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "LeadId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ViewingAppointments_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "PropertyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ViewingAppointments_AssignedAgentUserId_ScheduledStartAt_ScheduledEndAt",
                table: "ViewingAppointments",
                columns: new[] { "AssignedAgentUserId", "ScheduledStartAt", "ScheduledEndAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ViewingAppointments_LeadId",
                table: "ViewingAppointments",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_ViewingAppointments_PropertyId_ScheduledStartAt_ScheduledEndAt",
                table: "ViewingAppointments",
                columns: new[] { "PropertyId", "ScheduledStartAt", "ScheduledEndAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ViewingAppointments_Status_ScheduledStartAt",
                table: "ViewingAppointments",
                columns: new[] { "Status", "ScheduledStartAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ViewingAppointments");
        }
    }
}
