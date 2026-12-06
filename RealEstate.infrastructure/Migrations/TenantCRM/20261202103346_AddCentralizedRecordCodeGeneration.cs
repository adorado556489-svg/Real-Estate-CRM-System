using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.infrastructure.Migrations.TenantCRM
{
    /// <inheritdoc />
    public partial class AddCentralizedRecordCodeGeneration : Migration
    {
        // Matches RecordCodeGenerator.MigrationBaselineCompanyId so post-migration code allocation
        // never reuses backfilled/existing formatted numbers even if the highest row is deleted first.
        private const int MigrationBaselineCompanyId = int.MaxValue;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecordCodeSequences",
                columns: table => new
                {
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    ModulePrefix = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SequenceYear = table.Column<int>(type: "int", nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordCodeSequences", x => new { x.CompanyId, x.ModulePrefix, x.SequenceYear });
                    table.CheckConstraint("CK_RecordCodeSequences_CompanyId_Positive", "[CompanyId] > 0");
                    table.CheckConstraint("CK_RecordCodeSequences_LastNumber_NonNegative", "[LastNumber] >= 0");
                    table.CheckConstraint("CK_RecordCodeSequences_ModulePrefix_NotBlank", "LEN(LTRIM(RTRIM([ModulePrefix]))) > 0");
                    table.CheckConstraint("CK_RecordCodeSequences_SequenceYear_Range", "[SequenceYear] >= 2000 AND [SequenceYear] <= 9999");
                });

            // 1. Add the 4 new code columns as nullable first so existing rows can be backfilled safely.
            migrationBuilder.AddColumn<string>(
                name: "AppointmentCode",
                table: "ViewingAppointments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmissionCode",
                table: "PropertySubmissions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OfferCode",
                table: "Offers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InquiryCode",
                table: "BuyerInquiries",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 2. Safely backfill NULL or blank codes without touching any existing non-blank record code.
            migrationBuilder.Sql(BuildSafeBackfillSql("BuyerInquiries", "BuyerInquiryId", "InquiryCode", "INQ"));
            migrationBuilder.Sql(BuildSafeBackfillSql("PropertySubmissions", "PropertySubmissionId", "SubmissionCode", "SUB"));
            migrationBuilder.Sql(BuildSafeBackfillSql("ViewingAppointments", "ViewingAppointmentId", "AppointmentCode", "VIEW"));
            migrationBuilder.Sql(BuildSafeBackfillSql("Offers", "OfferId", "OfferCode", "OFR"));
            migrationBuilder.Sql(BuildSafeBackfillSql("Properties", "PropertyId", "PropertyCode", "PROP"));
            migrationBuilder.Sql(BuildSafeBackfillSql("Leads", "LeadId", "LeadCode", "LEAD"));
            migrationBuilder.Sql(BuildSafeBackfillSql("SalesOpportunities", "SalesOpportunityId", "OpportunityCode", "SALE"));
            migrationBuilder.Sql(BuildSafeBackfillSql("Customers", "CustomerId", "CustomerCode", "CUST"));
            migrationBuilder.Sql(BuildSafeBackfillSql("CustomerPayments", "CustomerPaymentId", "PaymentCode", "PAY"));
            migrationBuilder.Sql(BuildSafeBackfillSql("AgentCommissions", "AgentCommissionId", "CommissionCode", "COMM"));
            migrationBuilder.Sql(BuildSafeBackfillSql("CommissionRules", "CommissionRuleId", "RuleCode", "RULE"));

            // 3. Enforce NOT NULL, non-blank check constraints, and unique indexes on the 4 new code columns.
            migrationBuilder.AlterColumn<string>(
                name: "AppointmentCode",
                table: "ViewingAppointments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SubmissionCode",
                table: "PropertySubmissions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OfferCode",
                table: "Offers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "InquiryCode",
                table: "BuyerInquiries",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_ViewingAppointments_AppointmentCode",
                table: "ViewingAppointments",
                column: "AppointmentCode",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ViewingAppointments_AppointmentCode_NotBlank",
                table: "ViewingAppointments",
                sql: "LEN(LTRIM(RTRIM([AppointmentCode]))) > 0");

            migrationBuilder.CreateIndex(
                name: "UX_PropertySubmissions_SubmissionCode",
                table: "PropertySubmissions",
                column: "SubmissionCode",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PropertySubmissions_SubmissionCode_NotBlank",
                table: "PropertySubmissions",
                sql: "LEN(LTRIM(RTRIM([SubmissionCode]))) > 0");

            migrationBuilder.CreateIndex(
                name: "UX_Offers_OfferCode",
                table: "Offers",
                column: "OfferCode",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Offers_OfferCode_NotBlank",
                table: "Offers",
                sql: "LEN(LTRIM(RTRIM([OfferCode]))) > 0");

            migrationBuilder.CreateIndex(
                name: "UX_BuyerInquiries_InquiryCode",
                table: "BuyerInquiries",
                column: "InquiryCode",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_BuyerInquiries_InquiryCode_NotBlank",
                table: "BuyerInquiries",
                sql: "LEN(LTRIM(RTRIM([InquiryCode]))) > 0");

            // 4. Seed RecordCodeSequences baseline counters from all existing/backfilled formatted codes
            //    so no previously allocated or backfilled code can ever be reused if later deleted.
            migrationBuilder.Sql(BuildInitializeSequenceSql("BuyerInquiries", "InquiryCode", "INQ"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("PropertySubmissions", "SubmissionCode", "SUB"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("ViewingAppointments", "AppointmentCode", "VIEW"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("Offers", "OfferCode", "OFR"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("Properties", "PropertyCode", "PROP"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("Leads", "LeadCode", "LEAD"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("SalesOpportunities", "OpportunityCode", "SALE"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("Customers", "CustomerCode", "CUST"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("CustomerPayments", "PaymentCode", "PAY"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("AgentCommissions", "CommissionCode", "COMM"));
            migrationBuilder.Sql(BuildInitializeSequenceSql("CommissionRules", "RuleCode", "RULE"));
        }

        private static string BuildInitializeSequenceSql(
            string tableName,
            string codeColumn,
            string prefix)
        {
            int suffixStartIndex = prefix.Length + 7; // "{PREFIX}-{YYYY}-" length + 1 (1-based SQL SUBSTRING)
            return $@"
;WITH [FormattedYearMax] AS (
    SELECT
        TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {prefix.Length + 2}, 4)) AS [SequenceYear],
        MAX(TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {suffixStartIndex}, 50))) AS [MaxSeq]
    FROM [{tableName}]
    WHERE LTRIM(RTRIM([{codeColumn}])) LIKE N'{prefix}-[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9][0-9][0-9]%'
      AND SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {suffixStartIndex}, 50) NOT LIKE N'%[^0-9]%'
      AND TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {prefix.Length + 2}, 4)) BETWEEN 2000 AND 9999
      AND TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {suffixStartIndex}, 50)) > 0
    GROUP BY TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {prefix.Length + 2}, 4))
)
INSERT INTO [RecordCodeSequences] ([CompanyId], [ModulePrefix], [SequenceYear], [LastNumber], [UpdatedAtUtc])
SELECT
    {MigrationBaselineCompanyId},
    N'{prefix}',
    f.[SequenceYear],
    f.[MaxSeq],
    SYSUTCDATETIME()
FROM [FormattedYearMax] f
WHERE f.[MaxSeq] > 0
  AND NOT EXISTS (
      SELECT 1
      FROM [RecordCodeSequences] s
      WHERE s.[CompanyId] = {MigrationBaselineCompanyId}
        AND s.[ModulePrefix] = N'{prefix}'
        AND s.[SequenceYear] = f.[SequenceYear]
  );";
        }

        private static string BuildSafeBackfillSql(
            string tableName,
            string pkColumn,
            string codeColumn,
            string prefix)
        {
            int suffixStartIndex = prefix.Length + 7; // "{PREFIX}-{YYYY}-" length + 1 (1-based SQL SUBSTRING)
            return $@"
;WITH [MissingRows] AS (
    SELECT
        [{pkColumn}] AS [RecordId],
        CASE
            WHEN YEAR(COALESCE([CreatedAt], SYSUTCDATETIME())) < 2000 THEN 2000
            WHEN YEAR(COALESCE([CreatedAt], SYSUTCDATETIME())) > 9999 THEN 9999
            ELSE YEAR(COALESCE([CreatedAt], SYSUTCDATETIME()))
        END AS [CodeYear],
        [CreatedAt]
    FROM [{tableName}]
    WHERE [{codeColumn}] IS NULL OR LEN(LTRIM(RTRIM([{codeColumn}]))) = 0
),
[ExistingYearMax] AS (
    SELECT
        TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {prefix.Length + 2}, 4)) AS [CodeYear],
        MAX(TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {suffixStartIndex}, 50))) AS [MaxSeq]
    FROM [{tableName}]
    WHERE LTRIM(RTRIM([{codeColumn}])) LIKE N'{prefix}-[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9][0-9][0-9]%'
      AND SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {suffixStartIndex}, 50) NOT LIKE N'%[^0-9]%'
    GROUP BY TRY_CONVERT(INT, SUBSTRING(LTRIM(RTRIM([{codeColumn}])), {prefix.Length + 2}, 4))
),
[NumberedRows] AS (
    SELECT
        m.[RecordId],
        m.[CodeYear],
        ISNULL(e.[MaxSeq], 0) + ROW_NUMBER() OVER (PARTITION BY m.[CodeYear] ORDER BY m.[CreatedAt], m.[RecordId]) AS [SeqNum]
    FROM [MissingRows] m
    LEFT JOIN [ExistingYearMax] e ON e.[CodeYear] = m.[CodeYear]
)
UPDATE t
SET t.[{codeColumn}] = CONCAT(
    N'{prefix}-',
    RIGHT(CONCAT(N'0000', CAST(n.[CodeYear] AS NVARCHAR(10))), 4),
    N'-',
    CASE
        WHEN n.[SeqNum] >= 1000000 THEN CAST(n.[SeqNum] AS NVARCHAR(20))
        ELSE RIGHT(CONCAT(N'000000', CAST(n.[SeqNum] AS NVARCHAR(20))), 6)
    END)
FROM [{tableName}] t
INNER JOIN [NumberedRows] n ON n.[RecordId] = t.[{pkColumn}];";
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecordCodeSequences");

            migrationBuilder.DropIndex(
                name: "UX_ViewingAppointments_AppointmentCode",
                table: "ViewingAppointments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ViewingAppointments_AppointmentCode_NotBlank",
                table: "ViewingAppointments");

            migrationBuilder.DropIndex(
                name: "UX_PropertySubmissions_SubmissionCode",
                table: "PropertySubmissions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PropertySubmissions_SubmissionCode_NotBlank",
                table: "PropertySubmissions");

            migrationBuilder.DropIndex(
                name: "UX_Offers_OfferCode",
                table: "Offers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Offers_OfferCode_NotBlank",
                table: "Offers");

            migrationBuilder.DropIndex(
                name: "UX_BuyerInquiries_InquiryCode",
                table: "BuyerInquiries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BuyerInquiries_InquiryCode_NotBlank",
                table: "BuyerInquiries");

            migrationBuilder.DropColumn(
                name: "AppointmentCode",
                table: "ViewingAppointments");

            migrationBuilder.DropColumn(
                name: "SubmissionCode",
                table: "PropertySubmissions");

            migrationBuilder.DropColumn(
                name: "OfferCode",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "InquiryCode",
                table: "BuyerInquiries");
        }
    }
}
