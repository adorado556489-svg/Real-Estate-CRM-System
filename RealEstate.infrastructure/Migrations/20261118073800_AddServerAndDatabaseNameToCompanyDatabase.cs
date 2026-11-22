using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddServerAndDatabaseNameToCompanyDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DatabaseName",
                table: "CompanyDatabases",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServerName",
                table: "CompanyDatabases",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DatabaseName",
                table: "CompanyDatabases");

            migrationBuilder.DropColumn(
                name: "ServerName",
                table: "CompanyDatabases");
        }
    }
}
