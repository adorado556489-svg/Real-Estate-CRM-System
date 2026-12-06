using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCustomerPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerPayments",
                columns: table => new
                {
                    CustomerPaymentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PaymentCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    SalesOpportunityId = table.Column<int>(type: "int", nullable: false),
                    OfferId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReferenceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Completed"),
                    StatusReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AssignedAgentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    RecordedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ReversedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ReversedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerPayments", x => x.CustomerPaymentId);
                    table.CheckConstraint("CK_CustomerPayments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_CustomerPayments_AssignedAgentUserId_NotBlank", "LEN(LTRIM(RTRIM([AssignedAgentUserId]))) > 0");
                    table.CheckConstraint("CK_CustomerPayments_PaymentCode_NotBlank", "LEN(LTRIM(RTRIM([PaymentCode]))) > 0");
                    table.CheckConstraint("CK_CustomerPayments_PaymentMethod", "[PaymentMethod] IN (N'Cash', N'BankTransfer', N'Check', N'CreditCard', N'OnlinePayment', N'Other')");
                    table.CheckConstraint("CK_CustomerPayments_PaymentType", "[PaymentType] IN (N'ReservationFee', N'EarnestMoney', N'DownPayment', N'Installment', N'ClosingBalance', N'FullPayment', N'FinancingDisbursement', N'Other')");
                    table.CheckConstraint("CK_CustomerPayments_RecordedByUserId_NotBlank", "LEN(LTRIM(RTRIM([RecordedByUserId]))) > 0");
                    table.CheckConstraint("CK_CustomerPayments_ReversalAudit", "([Status] = N'Completed' AND [ReversedAt] IS NULL AND [ReversedByUserId] IS NULL AND [StatusReason] IS NULL) OR ([Status] IN (N'Voided', N'Refunded') AND [ReversedAt] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ReversedByUserId]))) > 0 AND [StatusReason] IS NOT NULL AND LEN(LTRIM(RTRIM([StatusReason]))) > 0)");
                    table.CheckConstraint("CK_CustomerPayments_Status", "[Status] IN (N'Completed', N'Voided', N'Refunded')");
                    table.ForeignKey(
                        name: "FK_CustomerPayments_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerPayments_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "Offers",
                        principalColumn: "OfferId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerPayments_SalesOpportunities_SalesOpportunityId",
                        column: x => x.SalesOpportunityId,
                        principalTable: "SalesOpportunities",
                        principalColumn: "SalesOpportunityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_AssignedAgentUserId_PaymentDate",
                table: "CustomerPayments",
                columns: new[] { "AssignedAgentUserId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_CustomerId_PaymentDate",
                table: "CustomerPayments",
                columns: new[] { "CustomerId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_OfferId",
                table: "CustomerPayments",
                column: "OfferId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_SalesOpportunityId_Status",
                table: "CustomerPayments",
                columns: new[] { "SalesOpportunityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_Status_PaymentDate",
                table: "CustomerPayments",
                columns: new[] { "Status", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerPayments_IdempotencyKey",
                table: "CustomerPayments",
                column: "IdempotencyKey",
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerPayments_Method_Reference_Completed",
                table: "CustomerPayments",
                columns: new[] { "PaymentMethod", "ReferenceNumber" },
                unique: true,
                filter: "[ReferenceNumber] IS NOT NULL AND [Status] = N'Completed'");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerPayments_PaymentCode",
                table: "CustomerPayments",
                column: "PaymentCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerPayments");
        }
    }
}
