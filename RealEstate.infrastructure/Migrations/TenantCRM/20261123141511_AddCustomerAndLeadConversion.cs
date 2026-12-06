using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCustomerAndLeadConversion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Customers",
                columns: table => new
                {
                    CustomerId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    CustomerType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PhoneNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AssignedAgentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ConvertedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ConvertedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Active"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.CustomerId);
                    table.CheckConstraint("CK_Customers_AssignedAgentUserId_NotBlank", "LEN(LTRIM(RTRIM([AssignedAgentUserId]))) > 0");
                    table.CheckConstraint("CK_Customers_ConvertedByUserId_NotBlank", "LEN(LTRIM(RTRIM([ConvertedByUserId]))) > 0");
                    table.CheckConstraint("CK_Customers_CustomerType", "[CustomerType] IN (N'Buyer', N'Seller')");
                    table.CheckConstraint("CK_Customers_Status", "[Status] IN (N'Active', N'Inactive')");
                    table.ForeignKey(
                        name: "FK_Customers_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "LeadId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_AssignedAgentUserId",
                table: "Customers",
                column: "AssignedAgentUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_ConvertedAt",
                table: "Customers",
                column: "ConvertedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CustomerType_Status",
                table: "Customers",
                columns: new[] { "CustomerType", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Customers_CustomerCode",
                table: "Customers",
                column: "CustomerCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Customers_LeadId",
                table: "Customers",
                column: "LeadId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Customers");
        }
    }
}
