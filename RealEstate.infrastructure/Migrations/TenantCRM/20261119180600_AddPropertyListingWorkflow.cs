using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddPropertyListingWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AssignedAgentUserId",
                table: "Properties",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Properties",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ListingStatus",
                table: "Properties",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "Properties",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "Properties",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "Properties",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "Properties",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewedByUserId",
                table: "Properties",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedForReviewAt",
                table: "Properties",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Properties",
                type: "datetime2",
                nullable: true);

            // Safely backfill any pre-existing property rows with 'Draft' before enforcing NOT NULL and CHECK constraint.
            migrationBuilder.Sql(@"
                UPDATE [Properties]
                SET [ListingStatus] = N'Draft'
                WHERE [ListingStatus] IS NULL
                   OR LTRIM(RTRIM([ListingStatus])) NOT IN (N'Draft', N'PendingReview', N'Approved', N'Rejected', N'Published', N'Unpublished');
            ");

            migrationBuilder.AlterColumn<string>(
                name: "ListingStatus",
                table: "Properties",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Draft",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Properties_AssignedAgentUserId",
                table: "Properties",
                column: "AssignedAgentUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Properties_ListingStatus",
                table: "Properties",
                column: "ListingStatus");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Properties_ListingStatus",
                table: "Properties",
                sql: "[ListingStatus] IN (N'Draft', N'PendingReview', N'Approved', N'Rejected', N'Published', N'Unpublished')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Properties_ListingStatus",
                table: "Properties");

            migrationBuilder.DropIndex(
                name: "IX_Properties_AssignedAgentUserId",
                table: "Properties");

            migrationBuilder.DropIndex(
                name: "IX_Properties_ListingStatus",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "AssignedAgentUserId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ListingStatus",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SubmittedForReviewAt",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Properties");
        }
    }
}
