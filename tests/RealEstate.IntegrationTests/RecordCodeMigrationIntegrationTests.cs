using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Strictly safety-gated migration verification test that provisions a disposable local test database
/// on <c>localhost\CRMINTEGTEST</c>, migrates to the pre-code-generation baseline (<c>20261201110915_AddAuditLogs</c>),
/// seeds legacy records (including short legacy codes such as <c>CMR-00001</c>, <c>COM-00001</c>,
/// <c>DEV-PROP-01</c>, and <c>PAY-00001</c>), applies <c>20261202103346_AddCentralizedRecordCodeGeneration</c>,
/// verifies schema/model parity and backfill preservation, and drops only the disposable database.
/// </summary>
public sealed class RecordCodeMigrationIntegrationTests
{
    private const string PreviousMigrationId = "20261201110915_AddAuditLogs";
    private const string TargetMigrationId = "20261202103346_AddCentralizedRecordCodeGeneration";

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task AddCentralizedRecordCodeGeneration_MigratesPopulatedLegacyDatabaseSafely_PreservesLegacyCodes_BackfillsMissingCodes_AndMatchesModel()
    {
        var env = new SqlServerTestEnvironment();

        try
        {
            var (databaseName, connectionString) = await env.CreateDisposableEmptyTestDatabaseAsync("MigCodeGen");
            Assert.StartsWith(SqlServerTestEnvironment.RequiredTestDatabasePrefix, databaseName, StringComparison.Ordinal);

            var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer(connectionString)
                .Options;

            // 1. Bring the disposable database to the exact pre-migration baseline schema.
            await using (var preDb = new TenantCRMdbContext(options))
            {
                var migrator = preDb.GetInfrastructure().GetRequiredService<IMigrator>();
                await migrator.MigrateAsync(PreviousMigrationId);
            }

            // 2. Seed realistic legacy records directly into the pre-migration schema.
            var seedIds = await SeedLegacyPreMigrationDataAsync(connectionString);

            // 3. Apply the target migration onto the populated disposable database.
            await using (var migrateDb = new TenantCRMdbContext(options))
            {
                var migrator = migrateDb.GetInfrastructure().GetRequiredService<IMigrator>();
                await migrator.MigrateAsync(TargetMigrationId);
            }

            // 4. Verify EF Core migration history and exact model parity.
            await using (var verifyDb = new TenantCRMdbContext(options))
            {
                var applied = (await verifyDb.Database.GetAppliedMigrationsAsync()).ToHashSet(StringComparer.Ordinal);
                var pending = await verifyDb.Database.GetPendingMigrationsAsync();

                Assert.Contains(TargetMigrationId, applied);
                Assert.Empty(pending);
                Assert.False(verifyDb.Database.HasPendingModelChanges());

                // 5. Verify existing non-empty legacy codes are preserved verbatim and missing/blank codes are backfilled.
                Assert.Equal("DEV-PROP-01", await verifyDb.Properties.Where(x => x.PropertyId == seedIds.LegacyPropertyId).Select(x => x.PropertyCode).SingleAsync());
                Assert.Equal("PROP-01", await verifyDb.Properties.Where(x => x.PropertyId == seedIds.ShortPropertyId).Select(x => x.PropertyCode).SingleAsync());
                Assert.Equal("PROP-2026-000005", await verifyDb.Properties.Where(x => x.PropertyId == seedIds.FormattedPropertyId).Select(x => x.PropertyCode).SingleAsync());
                Assert.Equal("PROP-2026-000006", await verifyDb.Properties.Where(x => x.PropertyId == seedIds.BlankPropertyId).Select(x => x.PropertyCode).SingleAsync());

                Assert.Equal("DEV-LEAD-01", await verifyDb.Leads.Where(x => x.LeadId == seedIds.BuyerLeadId).Select(x => x.LeadCode).SingleAsync());
                Assert.Equal("LD-0001", await verifyDb.Leads.Where(x => x.LeadId == seedIds.SellerLeadId).Select(x => x.LeadCode).SingleAsync());
                Assert.Equal("LEAD-2026-000001", await verifyDb.Leads.Where(x => x.LeadId == seedIds.BlankLeadId).Select(x => x.LeadCode).SingleAsync());

                Assert.Equal("CUST-00001", await verifyDb.Customers.Where(x => x.CustomerId == seedIds.CustomerId).Select(x => x.CustomerCode).SingleAsync());
                Assert.Equal("DEV-OPP-01", await verifyDb.SalesOpportunities.Where(x => x.SalesOpportunityId == seedIds.OpportunityId).Select(x => x.OpportunityCode).SingleAsync());
                Assert.Equal("PAY-00001", await verifyDb.CustomerPayments.Where(x => x.CustomerPaymentId == seedIds.PaymentId).Select(x => x.PaymentCode).SingleAsync());
                Assert.Equal("CMR-00001", await verifyDb.CommissionRules.Where(x => x.CommissionRuleId == seedIds.CommissionRuleId).Select(x => x.RuleCode).SingleAsync());
                Assert.Equal("COM-00001", await verifyDb.AgentCommissions.Where(x => x.AgentCommissionId == seedIds.CommissionId).Select(x => x.CommissionCode).SingleAsync());

                // Newly added required code columns backfilled deterministically per UTC year.
                Assert.Equal("INQ-2025-000001", await verifyDb.BuyerInquiries.Where(x => x.BuyerInquiryId == seedIds.Inquiry2025Id).Select(x => x.InquiryCode).SingleAsync());
                Assert.Equal("INQ-2026-000001", await verifyDb.BuyerInquiries.Where(x => x.BuyerInquiryId == seedIds.Inquiry2026Id).Select(x => x.InquiryCode).SingleAsync());

                Assert.Equal("SUB-2026-000001", await verifyDb.PropertySubmissions.Where(x => x.PropertySubmissionId == seedIds.Submission1Id).Select(x => x.SubmissionCode).SingleAsync());
                Assert.Equal("SUB-2026-000002", await verifyDb.PropertySubmissions.Where(x => x.PropertySubmissionId == seedIds.Submission2Id).Select(x => x.SubmissionCode).SingleAsync());

                Assert.Equal("VIEW-2026-000001", await verifyDb.ViewingAppointments.Where(x => x.ViewingAppointmentId == seedIds.Viewing1Id).Select(x => x.AppointmentCode).SingleAsync());
                Assert.Equal("VIEW-2026-000002", await verifyDb.ViewingAppointments.Where(x => x.ViewingAppointmentId == seedIds.Viewing2Id).Select(x => x.AppointmentCode).SingleAsync());

                Assert.Equal("OFR-2026-000001", await verifyDb.Offers.Where(x => x.OfferId == seedIds.AcceptedOfferId).Select(x => x.OfferCode).SingleAsync());
                Assert.Equal("OFR-2026-000002", await verifyDb.Offers.Where(x => x.OfferId == seedIds.DraftOfferId).Select(x => x.OfferCode).SingleAsync());

                // Verify migration eagerly initialized baseline counters for formatted & backfilled codes only.
                var baselineSequences = await verifyDb.RecordCodeSequences
                    .AsNoTracking()
                    .Where(s => s.CompanyId == RecordCodeGenerator.MigrationBaselineCompanyId)
                    .ToListAsync();

                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Property && s.SequenceYear == 2026 && s.LastNumber == 6);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Lead && s.SequenceYear == 2026 && s.LastNumber == 1);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.BuyerInquiry && s.SequenceYear == 2025 && s.LastNumber == 1);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.BuyerInquiry && s.SequenceYear == 2026 && s.LastNumber == 1);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.PropertySubmission && s.SequenceYear == 2026 && s.LastNumber == 2);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.ViewingAppointment && s.SequenceYear == 2026 && s.LastNumber == 2);
                Assert.Contains(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Offer && s.SequenceYear == 2026 && s.LastNumber == 2);
                Assert.DoesNotContain(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.CommissionRule);
                Assert.DoesNotContain(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Commission);
                Assert.DoesNotContain(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Payment);
                Assert.DoesNotContain(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.Customer);
                Assert.DoesNotContain(baselineSequences, s => s.ModulePrefix == RecordCodePrefixes.SalesOpportunity);

                // 6. Verify RecordCodeGenerator allocates sequential codes cleanly on top of backfilled & legacy data.
                var generator = new RecordCodeGenerator(new FixedTimeProvider(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero)));
                await using var tx = await verifyDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);

                Assert.Equal("PROP-2026-000007", await generator.GenerateNextCodeAsync(verifyDb, 1, RecordCodePrefixes.Property));
                Assert.Equal("INQ-2026-000002", await generator.GenerateNextCodeAsync(verifyDb, 1, RecordCodePrefixes.BuyerInquiry));
                Assert.Equal("RULE-2026-000001", await generator.GenerateNextCodeAsync(verifyDb, 1, RecordCodePrefixes.CommissionRule));
                Assert.Equal("COMM-2026-000001", await generator.GenerateNextCodeAsync(verifyDb, 1, RecordCodePrefixes.Commission));
                Assert.Equal("PAY-2026-000001", await generator.GenerateNextCodeAsync(verifyDb, 1, RecordCodePrefixes.Payment));

                await tx.RollbackAsync();
            }

            // 7. Verify SQL Server system catalog metadata and live enforcement of unique indexes & check constraints.
            await VerifySchemaAndConstraintEnforcementAsync(connectionString, seedIds);
        }
        finally
        {
            await env.DisposeAsync();
        }
    }

    [Fact]
    public async Task AddCentralizedRecordCodeGeneration_InitializesSequences_NeverReusesDeletedHighestCode_SupportsConcurrency_AndResetsYearly()
    {
        var env = new SqlServerTestEnvironment();

        try
        {
            var (_, connectionString) = await env.CreateDisposableEmptyTestDatabaseAsync("MigNoReuse");

            var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer(connectionString)
                .Options;

            // 1. Migrate to baseline schema before centralized record-code generation.
            await using (var preDb = new TenantCRMdbContext(options))
            {
                var migrator = preDb.GetInfrastructure().GetRequiredService<IMigrator>();
                await migrator.MigrateAsync(PreviousMigrationId);
            }

            // 2. Seed pre-migration records: legacy non-standard codes, a formatted code PROP-2026-000005,
            //    and two 2026 BuyerInquiries that will be backfilled to INQ-2026-000001 & INQ-2026-000002.
            var seedIds = await SeedLegacyPreMigrationDataAsync(connectionString);

            // Seed a second 2026 BuyerInquiry so the highest backfilled inquiry code is INQ-2026-000002.
            int second2026InquiryId;
            await using (var extraConn = new SqlConnection(connectionString))
            {
                await extraConn.OpenAsync();
                await using var cmd = extraConn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO [BuyerInquiries] ([LeadId], [PropertyId], [PreferredPropertyType], [Message], [InquiryDate], [CreatedAt])
                    VALUES (@LeadId, @PropId, N'Condominium', N'Highest pre-migration inquiry', @CreatedAt, @CreatedAt);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);
                    """;
                cmd.Parameters.AddWithValue("@LeadId", seedIds.BuyerLeadId);
                cmd.Parameters.AddWithValue("@PropId", seedIds.LegacyPropertyId);
                cmd.Parameters.AddWithValue("@CreatedAt", new DateTime(2026, 6, 15, 10, 5, 0, DateTimeKind.Utc));
                second2026InquiryId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            }

            // 3. Apply target migration onto the populated disposable database.
            await using (var migrateDb = new TenantCRMdbContext(options))
            {
                var migrator = migrateDb.GetInfrastructure().GetRequiredService<IMigrator>();
                await migrator.MigrateAsync(TargetMigrationId);
            }

            // 4. Delete the records holding the highest generated codes BEFORE any new record is created.
            await using (var deleteDb = new TenantCRMdbContext(options))
            {
                var highestInquiry = await deleteDb.BuyerInquiries.SingleAsync(x => x.BuyerInquiryId == second2026InquiryId);
                Assert.Equal("INQ-2026-000002", highestInquiry.InquiryCode);
                deleteDb.BuyerInquiries.Remove(highestInquiry);

                var highestProp = await deleteDb.Properties.SingleAsync(x => x.PropertyId == seedIds.BlankPropertyId);
                Assert.Equal("PROP-2026-000006", highestProp.PropertyCode);
                deleteDb.Properties.Remove(highestProp);

                await deleteDb.SaveChangesAsync();
            }

            // 5. Create new records in 2026 and verify deleted highest codes (INQ-2026-000002, PROP-2026-000006) are NEVER reused.
            var utc2026 = new FixedTimeProvider(new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero));
            var generator2026 = new RecordCodeGenerator(utc2026);

            await using (var createDb = new TenantCRMdbContext(options))
            await using (var tx = await createDb.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                var nextInquiryCode = await generator2026.GenerateNextCodeAsync(createDb, companyId: 1, RecordCodePrefixes.BuyerInquiry);
                Assert.Equal("INQ-2026-000003", nextInquiryCode);

                createDb.BuyerInquiries.Add(new BuyerInquiry
                {
                    InquiryCode = nextInquiryCode,
                    LeadId = seedIds.BuyerLeadId,
                    PropertyId = seedIds.LegacyPropertyId,
                    PreferredPropertyType = "Condominium",
                    Message = "Created after highest code was deleted",
                    InquiryDate = utc2026.GetUtcNow().UtcDateTime,
                    CreatedAt = utc2026.GetUtcNow().UtcDateTime
                });

                var nextPropertyCode = await generator2026.GenerateNextCodeAsync(createDb, companyId: 1, RecordCodePrefixes.Property);
                Assert.Equal("PROP-2026-000007", nextPropertyCode);

                createDb.Properties.Add(new Property
                {
                    PropertyCode = nextPropertyCode,
                    PropertyName = "Post-Delete Listing",
                    PropertyType = "Condominium",
                    Address = "500 Post Migration Ave",
                    Price = 6_000_000m,
                    ListingStatus = PropertyListingStatuses.Draft,
                    IsActive = true,
                    CreatedAt = utc2026.GetUtcNow().UtcDateTime
                });

                await createDb.SaveChangesAsync();
                await tx.CommitAsync();

                // Verify legacy codes remain completely untouched.
                Assert.Equal("DEV-PROP-01", await createDb.Properties.Where(x => x.PropertyId == seedIds.LegacyPropertyId).Select(x => x.PropertyCode).SingleAsync());
                Assert.Equal("CMR-00001", await createDb.CommissionRules.Where(x => x.CommissionRuleId == seedIds.CommissionRuleId).Select(x => x.RuleCode).SingleAsync());
                Assert.Equal("COM-00001", await createDb.AgentCommissions.Where(x => x.AgentCommissionId == seedIds.CommissionId).Select(x => x.CommissionCode).SingleAsync());
                Assert.Equal("PAY-00001", await createDb.CustomerPayments.Where(x => x.CustomerPaymentId == seedIds.PaymentId).Select(x => x.PaymentCode).SingleAsync());
            }

            // 6. Verify concurrent allocations after migration produce unique, contiguous codes without conflicts.
            const int concurrentCreates = 5;
            var concurrentCodes = await Task.WhenAll(Enumerable.Range(0, concurrentCreates).Select(async i =>
            {
                await using var db = new TenantCRMdbContext(options);
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

                var code = await generator2026.GenerateNextCodeAsync(db, companyId: 1, RecordCodePrefixes.BuyerInquiry);
                db.BuyerInquiries.Add(new BuyerInquiry
                {
                    InquiryCode = code,
                    LeadId = seedIds.BuyerLeadId,
                    PropertyId = seedIds.LegacyPropertyId,
                    Message = $"Concurrent inquiry {i}",
                    InquiryDate = utc2026.GetUtcNow().UtcDateTime,
                    CreatedAt = utc2026.GetUtcNow().UtcDateTime
                });

                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return code;
            }));

            Assert.Equal(
                ["INQ-2026-000004", "INQ-2026-000005", "INQ-2026-000006", "INQ-2026-000007", "INQ-2026-000008"],
                concurrentCodes.OrderBy(c => c, StringComparer.Ordinal).ToArray());

            // 7. Verify yearly rollover to 2027 resets cleanly to 000001 while leaving 2026 counters intact.
            var generator2027 = new RecordCodeGenerator(
                new FixedTimeProvider(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)));

            await using (var db2027 = new TenantCRMdbContext(options))
            await using (var tx2027 = await db2027.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                Assert.Equal("INQ-2027-000001", await generator2027.GenerateNextCodeAsync(db2027, companyId: 1, RecordCodePrefixes.BuyerInquiry));
                Assert.Equal("PROP-2027-000001", await generator2027.GenerateNextCodeAsync(db2027, companyId: 1, RecordCodePrefixes.Property));
                await tx2027.CommitAsync();
            }
        }
        finally
        {
            await env.DisposeAsync();
        }
    }

    private sealed record SeededLegacyIds(
        int LegacyPropertyId,
        int ShortPropertyId,
        int FormattedPropertyId,
        int BlankPropertyId,
        int BuyerLeadId,
        int SellerLeadId,
        int BlankLeadId,
        int CustomerId,
        int Inquiry2025Id,
        int Inquiry2026Id,
        int Submission1Id,
        int Submission2Id,
        int Viewing1Id,
        int Viewing2Id,
        int OpportunityId,
        int AcceptedOfferId,
        int DraftOfferId,
        int PaymentId,
        int CommissionRuleId,
        int CommissionId);

    private static async Task<SeededLegacyIds> SeedLegacyPreMigrationDataAsync(string connectionString)
    {
        const string agentId = "seed-agent-01";
        const string adminId = "seed-admin-01";
        var utc2025 = new DateTime(2025, 11, 15, 10, 0, 0, DateTimeKind.Utc);
        var utc2026 = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();

        static async Task<int> InsertAndGetIdAsync(SqlConnection c, SqlTransaction t, string sql, params (string Name, object? Value)[] parameters)
        {
            await using var cmd = c.CreateCommand();
            cmd.Transaction = t;
            cmd.CommandText = sql + "; SELECT CAST(SCOPE_IDENTITY() AS INT);";
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        const string insertPropertySql = """
            INSERT INTO [Properties] ([PropertyCode], [PropertyName], [PropertyType], [Address], [Price], [AssignedAgentUserId], [ListingStatus], [PublishedAt], [IsActive], [CreatedAt])
            VALUES (@Code, @Name, N'Condominium', N'100 Heritage Ave', 5000000.00, @AgentId, @Status, @PublishedAt, 1, @CreatedAt)
            """;

        var legacyPropId = await InsertAndGetIdAsync(conn, tx, insertPropertySql,
            ("@Code", "DEV-PROP-01"), ("@Name", "Legacy Property"), ("@AgentId", agentId), ("@Status", PropertyListingStatuses.Published), ("@PublishedAt", utc2026), ("@CreatedAt", utc2026));
        var shortPropId = await InsertAndGetIdAsync(conn, tx, insertPropertySql,
            ("@Code", "PROP-01"), ("@Name", "Short Legacy Property"), ("@AgentId", agentId), ("@Status", PropertyListingStatuses.Draft), ("@PublishedAt", DBNull.Value), ("@CreatedAt", utc2026));
        var formattedPropId = await InsertAndGetIdAsync(conn, tx, insertPropertySql,
            ("@Code", "PROP-2026-000005"), ("@Name", "Formatted Property"), ("@AgentId", agentId), ("@Status", PropertyListingStatuses.Draft), ("@PublishedAt", DBNull.Value), ("@CreatedAt", utc2026));
        var blankPropId = await InsertAndGetIdAsync(conn, tx, insertPropertySql,
            ("@Code", "   "), ("@Name", "Blank Property"), ("@AgentId", agentId), ("@Status", PropertyListingStatuses.Draft), ("@PublishedAt", DBNull.Value), ("@CreatedAt", utc2026));

        const string insertLeadSql = """
            INSERT INTO [Leads] ([LeadCode], [LeadType], [FirstName], [LastName], [Email], [Status], [AssignedAgentUserId], [AssignedAt], [IsActive], [CreatedAt])
            VALUES (@Code, @LeadType, N'Legacy', @LastName, @Email, @Status, @AgentId, @CreatedAt, 1, @CreatedAt)
            """;

        var buyerLeadId = await InsertAndGetIdAsync(conn, tx, insertLeadSql,
            ("@Code", "DEV-LEAD-01"), ("@LeadType", LeadTypes.Buyer), ("@LastName", "Buyer"), ("@Email", "buyer@test.invalid"), ("@Status", LeadStatuses.Qualified), ("@AgentId", agentId), ("@CreatedAt", utc2026));
        var sellerLeadId = await InsertAndGetIdAsync(conn, tx, insertLeadSql,
            ("@Code", "LD-0001"), ("@LeadType", LeadTypes.Seller), ("@LastName", "Seller"), ("@Email", "seller@test.invalid"), ("@Status", LeadStatuses.Qualified), ("@AgentId", agentId), ("@CreatedAt", utc2026));
        var blankLeadId = await InsertAndGetIdAsync(conn, tx, insertLeadSql,
            ("@Code", "   "), ("@LeadType", LeadTypes.Buyer), ("@LastName", "Blank"), ("@Email", "blank@test.invalid"), ("@Status", LeadStatuses.New), ("@AgentId", agentId), ("@CreatedAt", utc2026));

        var customerId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [Customers] ([CustomerCode], [LeadId], [CustomerType], [FirstName], [LastName], [Email], [AssignedAgentUserId], [ConvertedByUserId], [ConvertedAt], [Status], [CreatedAt])
            VALUES (N'CUST-00001', @LeadId, N'Buyer', N'Legacy', N'Buyer', N'buyer@test.invalid', @AgentId, @AgentId, @CreatedAt, N'Active', @CreatedAt)
            """, ("@LeadId", buyerLeadId), ("@AgentId", agentId), ("@CreatedAt", utc2026));

        const string insertInquirySql = """
            INSERT INTO [BuyerInquiries] ([LeadId], [PropertyId], [PreferredPropertyType], [Message], [InquiryDate], [CreatedAt])
            VALUES (@LeadId, @PropId, N'Condominium', N'Inquiry note', @CreatedAt, @CreatedAt)
            """;

        var inq2025Id = await InsertAndGetIdAsync(conn, tx, insertInquirySql,
            ("@LeadId", buyerLeadId), ("@PropId", legacyPropId), ("@CreatedAt", utc2025));
        var inq2026Id = await InsertAndGetIdAsync(conn, tx, insertInquirySql,
            ("@LeadId", buyerLeadId), ("@PropId", legacyPropId), ("@CreatedAt", utc2026));

        const string insertSubSql = """
            INSERT INTO [PropertySubmissions] ([LeadId], [PropertyName], [PropertyType], [Address], [AskingPrice], [Status], [SubmittedAt], [CreatedAt])
            VALUES (@LeadId, @Name, N'House & Lot', N'200 Seller St', 4500000.00, N'Pending', @CreatedAt, @CreatedAt)
            """;

        var sub1Id = await InsertAndGetIdAsync(conn, tx, insertSubSql,
            ("@LeadId", sellerLeadId), ("@Name", "Submission One"), ("@CreatedAt", utc2026));
        var sub2Id = await InsertAndGetIdAsync(conn, tx, insertSubSql,
            ("@LeadId", sellerLeadId), ("@Name", "Submission Two"), ("@CreatedAt", utc2026.AddMinutes(5)));

        const string insertViewSql = """
            INSERT INTO [ViewingAppointments] ([PropertyId], [LeadId], [AssignedAgentUserId], [ScheduledStartAt], [ScheduledEndAt], [Status], [CreatedAt])
            VALUES (@PropId, @LeadId, @AgentId, @StartAt, @EndAt, N'Scheduled', @CreatedAt)
            """;

        var view1Id = await InsertAndGetIdAsync(conn, tx, insertViewSql,
            ("@PropId", legacyPropId), ("@LeadId", buyerLeadId), ("@AgentId", agentId), ("@StartAt", utc2026.AddDays(1)), ("@EndAt", utc2026.AddDays(1).AddHours(1)), ("@CreatedAt", utc2026));
        var view2Id = await InsertAndGetIdAsync(conn, tx, insertViewSql,
            ("@PropId", legacyPropId), ("@LeadId", buyerLeadId), ("@AgentId", agentId), ("@StartAt", utc2026.AddDays(2)), ("@EndAt", utc2026.AddDays(2).AddHours(1)), ("@CreatedAt", utc2026.AddMinutes(5)));

        var oppId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [SalesOpportunities] ([OpportunityCode], [Title], [LeadId], [PropertyId], [AssignedAgentUserId], [AssignedAt], [Stage], [StageChangedAt], [EstimatedValue], [ClosedAmount], [ClosedAt], [IsActive], [CreatedAt])
            VALUES (N'DEV-OPP-01', N'Legacy Deal', @LeadId, @PropId, @AgentId, @CreatedAt, N'Won', @CreatedAt, 5000000.00, 5000000.00, @CreatedAt, 1, @CreatedAt)
            """, ("@LeadId", buyerLeadId), ("@PropId", legacyPropId), ("@AgentId", agentId), ("@CreatedAt", utc2026));

        var acceptedOfferId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [Offers] ([SalesOpportunityId], [OfferAmount], [Status], [SubmittedAt], [RespondedAt], [IsActive], [CreatedAt])
            VALUES (@OppId, 5000000.00, N'Accepted', @CreatedAt, @CreatedAt, 1, @CreatedAt)
            """, ("@OppId", oppId), ("@CreatedAt", utc2026));

        var draftOfferId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [Offers] ([SalesOpportunityId], [OfferAmount], [Status], [IsActive], [CreatedAt])
            VALUES (@OppId, 4800000.00, N'Draft', 0, @CreatedAt)
            """, ("@OppId", oppId), ("@CreatedAt", utc2026.AddMinutes(5)));

        var paymentId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [CustomerPayments] ([PaymentCode], [CustomerId], [SalesOpportunityId], [OfferId], [Amount], [PaymentDate], [PaymentType], [PaymentMethod], [Status], [AssignedAgentUserId], [RecordedByUserId], [CreatedAt])
            VALUES (N'PAY-00001', @CustomerId, @OppId, @OfferId, 500000.00, '2026-06-15', N'ReservationFee', N'BankTransfer', N'Completed', @AgentId, @AgentId, @CreatedAt)
            """, ("@CustomerId", customerId), ("@OppId", oppId), ("@OfferId", acceptedOfferId), ("@AgentId", agentId), ("@CreatedAt", utc2026));

        var ruleId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [CommissionRules] ([RuleCode], [Name], [CalculationType], [RatePercent], [IsActive], [CreatedByUserId], [CreatedAt])
            VALUES (N'CMR-00001', N'Legacy Standard 3%', N'Percentage', 3.0000, 1, @AdminId, @CreatedAt)
            """, ("@AdminId", adminId), ("@CreatedAt", utc2026));

        var commissionId = await InsertAndGetIdAsync(conn, tx, """
            INSERT INTO [AgentCommissions] ([CommissionCode], [SalesOpportunityId], [OfferId], [CommissionRuleId], [CreditedAgentUserId], [AppliedRuleCode], [AppliedRuleName], [AppliedCalculationType], [AppliedRatePercent], [BasisAmount], [CommissionAmount], [Status], [EarnedDate], [CreatedByUserId], [CreatedAt])
            VALUES (N'COM-00001', @OppId, @OfferId, @RuleId, @AgentId, N'CMR-00001', N'Legacy Standard 3%', N'Percentage', 3.0000, 5000000.00, 150000.00, N'Pending', '2026-06-15', @AdminId, @CreatedAt)
            """, ("@OppId", oppId), ("@OfferId", acceptedOfferId), ("@RuleId", ruleId), ("@AgentId", agentId), ("@AdminId", adminId), ("@CreatedAt", utc2026));

        await tx.CommitAsync();

        return new SeededLegacyIds(
            legacyPropId,
            shortPropId,
            formattedPropId,
            blankPropId,
            buyerLeadId,
            sellerLeadId,
            blankLeadId,
            customerId,
            inq2025Id,
            inq2026Id,
            sub1Id,
            sub2Id,
            view1Id,
            view2Id,
            oppId,
            acceptedOfferId,
            draftOfferId,
            paymentId,
            ruleId,
            commissionId);
    }

    private static async Task VerifySchemaAndConstraintEnforcementAsync(
        string connectionString,
        SeededLegacyIds seedIds)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();

        // Check all 4 new columns are nvarchar(50) (100 bytes) NOT NULL
        await using (var colCmd = conn.CreateCommand())
        {
            colCmd.CommandText = """
                SELECT t.name, c.name, TYPE_NAME(c.user_type_id), c.max_length, c.is_nullable
                FROM sys.columns c
                INNER JOIN sys.tables t ON t.object_id = c.object_id
                WHERE (t.name = N'BuyerInquiries' AND c.name = N'InquiryCode')
                   OR (t.name = N'PropertySubmissions' AND c.name = N'SubmissionCode')
                   OR (t.name = N'ViewingAppointments' AND c.name = N'AppointmentCode')
                   OR (t.name = N'Offers' AND c.name = N'OfferCode');
                """;

            var foundColumns = new List<(string Table, string Column)>();
            await using var reader = await colCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                foundColumns.Add((reader.GetString(0), reader.GetString(1)));
                Assert.Equal("nvarchar", reader.GetString(2));
                Assert.Equal(100, Convert.ToInt32(reader.GetValue(3)));
                Assert.False(reader.GetBoolean(4));
            }

            Assert.Equal(4, foundColumns.Count);
        }

        // Check unique indexes exist and are enabled & unique
        await using (var idxCmd = conn.CreateCommand())
        {
            idxCmd.CommandText = """
                SELECT i.name, i.is_unique
                FROM sys.indexes i
                WHERE i.name IN (
                    N'UX_BuyerInquiries_InquiryCode',
                    N'UX_PropertySubmissions_SubmissionCode',
                    N'UX_ViewingAppointments_AppointmentCode',
                    N'UX_Offers_OfferCode'
                );
                """;

            var uniqueIndexes = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await idxCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                uniqueIndexes.Add(reader.GetString(0));
                Assert.True(reader.GetBoolean(1));
            }

            Assert.Equal(4, uniqueIndexes.Count);
        }

        // Check all check constraints and PK_RecordCodeSequences exist and are enabled
        await using (var chkCmd = conn.CreateCommand())
        {
            chkCmd.CommandText = """
                SELECT cc.name, cc.is_disabled
                FROM sys.check_constraints cc
                WHERE cc.name IN (
                    N'CK_BuyerInquiries_InquiryCode_NotBlank',
                    N'CK_PropertySubmissions_SubmissionCode_NotBlank',
                    N'CK_ViewingAppointments_AppointmentCode_NotBlank',
                    N'CK_Offers_OfferCode_NotBlank',
                    N'CK_RecordCodeSequences_CompanyId_Positive',
                    N'CK_RecordCodeSequences_LastNumber_NonNegative',
                    N'CK_RecordCodeSequences_ModulePrefix_NotBlank',
                    N'CK_RecordCodeSequences_SequenceYear_Range'
                );
                """;

            var checks = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await chkCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                checks.Add(reader.GetString(0));
                Assert.False(reader.GetBoolean(1));
            }

            Assert.Equal(8, checks.Count);
        }

        await using (var pkCmd = conn.CreateCommand())
        {
            pkCmd.CommandText = """
                SELECT COUNT(*)
                FROM sys.key_constraints
                WHERE name = N'PK_RecordCodeSequences' AND type = N'PK';
                """;
            Assert.Equal(1, Convert.ToInt32(await pkCmd.ExecuteScalarAsync()));
        }

        // Live enforcement test: duplicate InquiryCode fails unique index
        await using (var dupCmd = conn.CreateCommand())
        {
            dupCmd.CommandText = """
                INSERT INTO [BuyerInquiries] ([InquiryCode], [LeadId], [InquiryDate], [CreatedAt])
                VALUES (N'INQ-2026-000001', @LeadId, SYSUTCDATETIME(), SYSUTCDATETIME());
                """;
            dupCmd.Parameters.AddWithValue("@LeadId", seedIds.BuyerLeadId);

            var dupEx = await Assert.ThrowsAsync<SqlException>(() => dupCmd.ExecuteNonQueryAsync());
            Assert.Contains(dupEx.Number, new[] { 2601, 2627 });
        }

        // Live enforcement test: blank OfferCode fails CHECK constraint
        await using (var blankCmd = conn.CreateCommand())
        {
            blankCmd.CommandText = """
                INSERT INTO [Offers] ([OfferCode], [SalesOpportunityId], [OfferAmount], [Status], [IsActive], [CreatedAt])
                VALUES (N'   ', @OppId, 100000.00, N'Draft', 0, SYSUTCDATETIME());
                """;
            blankCmd.Parameters.AddWithValue("@OppId", seedIds.OpportunityId);

            var chkEx = await Assert.ThrowsAsync<SqlException>(() => blankCmd.ExecuteNonQueryAsync());
            Assert.Equal(547, chkEx.Number);
        }
    }
}
