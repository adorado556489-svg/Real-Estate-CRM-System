using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCredentialKeyToCompanyDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CredentialKey",
                table: "CompanyDatabases",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql(@"
                ;WITH Backfill AS (
                    SELECT
                        [Id],
                        BaseKey = CASE
                            WHEN LTRIM(RTRIM(ISNULL([CompanyCode], N''))) <> N''
                                THEN LTRIM(RTRIM([CompanyCode]))
                            ELSE CONCAT(N'COMPANY_', CAST([Id] AS nvarchar(20)))
                        END,
                        RowNum = ROW_NUMBER() OVER (
                            PARTITION BY CASE
                                WHEN LTRIM(RTRIM(ISNULL([CompanyCode], N''))) <> N''
                                    THEN LTRIM(RTRIM([CompanyCode]))
                                ELSE CONCAT(N'COMPANY_', CAST([Id] AS nvarchar(20)))
                            END
                            ORDER BY [Id]
                        )
                    FROM [CompanyDatabases]
                )
                UPDATE cd
                SET cd.[CredentialKey] = CASE
                    WHEN b.RowNum = 1 THEN LEFT(b.BaseKey, 200)
                    ELSE CONCAT(LEFT(b.BaseKey, 175), N'_', CAST(cd.[Id] AS nvarchar(20)))
                END
                FROM [CompanyDatabases] cd
                INNER JOIN Backfill b ON cd.[Id] = b.[Id]
                WHERE cd.[CredentialKey] IS NULL OR LTRIM(RTRIM(cd.[CredentialKey])) = N'';
            ");

            migrationBuilder.AlterColumn<string>(
                name: "CredentialKey",
                table: "CompanyDatabases",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyDatabases_CredentialKey",
                table: "CompanyDatabases",
                column: "CredentialKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CompanyDatabases_CredentialKey",
                table: "CompanyDatabases");

            migrationBuilder.DropColumn(
                name: "CredentialKey",
                table: "CompanyDatabases");
        }
    }
}
