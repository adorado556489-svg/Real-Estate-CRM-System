using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Services;
using RealEstate.api.Seeding;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Strictly safety-gated SQL Server integration test for <see cref="RealisticTenantSeederService"/>.
/// Runs exclusively against an isolated disposable database on <c>localhost\CRMINTEGTEST</c>,
/// never touching <c>TenantCRM_A</c> or persistent databases.
/// </summary>
public sealed class RealisticTenantSeederIntegrationTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task RealisticTenantSeeder_DryRunRollsBack_LiveRunSeeds249ConnectedRecordsAndAuditLogs_PreservesExistingData_AndIsIdempotent()
    {
        var env = new SqlServerTestEnvironment();

        try
        {
            await env.InitializeAsync();

            var services = new ServiceCollection();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(env.BuildIsolatedConfigurationEntries(
                    "IntegrationTestSigningKey_AtLeast32BytesLong_123456!"))
                .Build();

            services.AddSingleton<IConfiguration>(config);
            services.AddDbContext<MasterCRMdbContext>(opt =>
                opt.UseSqlServer(env.BuildMasterConnectionString()));

            services
                .AddIdentityCore<ApplicationUser>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<MasterCRMdbContext>();

            services.AddSingleton<TimeProvider>(
                new FixedTimeProvider(new DateTimeOffset(2026, 8, 15, 10, 0, 0, TimeSpan.Zero)));
            services.AddScoped<ITenantDatabaseResolver, TenantDatabaseResolver>();
            services.AddScoped<ITenantDbContextFactory, TenantDbContextFactory>();
            services.AddScoped<IAuditLogRecorder, AuditLogRecorder>();
            services.AddScoped<IRecordCodeGenerator, RecordCodeGenerator>();
            services.AddScoped<RealisticTenantSeederService>();

            await using var provider = services.BuildServiceProvider();
            await IdentityRoleSeeder.SeedRolesAsync(provider);

            // 1. Seed 1 Company + 1 Admin + 6 active Agents in isolated test MasterCRM DB
            //    to prove only the earliest 5 active Agents receive assignments and the 6th is untouched.
            int companyId;
            string adminId;
            string adminEmail;
            var createdAgents = new List<(string UserId, string Email, DateTime CreatedAt)>();
            var baseCreatedUtc = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

            await using (var scope = provider.CreateAsyncScope())
            {
                var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

                var company = new Company
                {
                    CompanyCode = "TST-SEED-01",
                    CompanyName = "Test Realistic Seeder Corp",
                    isActive = true,
                    CreatedAt = baseCreatedUtc
                };
                masterDb.Companies.Add(company);
                await masterDb.SaveChangesAsync();
                companyId = company.CompanyId;

                masterDb.CompanyDatabases.Add(new CompanyDatabase
                {
                    CompanyId = companyId,
                    CompanyCode = company.CompanyCode,
                    CompanyName = company.CompanyName,
                    ServerName = env.ServerName,
                    DatabaseName = env.TenantADatabaseName,
                    CredentialKey = env.TenantACredentialKey,
                    IsActive = true,
                    CreatedAt = baseCreatedUtc
                });
                await masterDb.SaveChangesAsync();

                adminEmail = "admin.seed@test.invalid";
                var adminUser = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    FirstName = "Alice",
                    LastName = "Administrator",
                    CompanyId = companyId,
                    IsActive = true,
                    LockoutEnabled = true,
                    CreatedAt = baseCreatedUtc
                };
                Assert.True((await userManager.CreateAsync(adminUser, $"SynTest!9aB_{Guid.NewGuid():N}")).Succeeded);
                Assert.True((await userManager.AddToRoleAsync(adminUser, AppRoles.Admin)).Succeeded);
                adminId = adminUser.Id;

                for (var a = 0; a < 6; a++)
                {
                    var agentEmail = $"agent{a + 1}.seed@test.invalid";
                    var agentCreatedAt = baseCreatedUtc.AddHours(1 + a);
                    var agentUser = new ApplicationUser
                    {
                        UserName = agentEmail,
                        Email = agentEmail,
                        FirstName = $"Agent{a + 1}",
                        LastName = "Broker",
                        CompanyId = companyId,
                        IsActive = true,
                        LockoutEnabled = true,
                        CreatedAt = agentCreatedAt
                    };
                    Assert.True((await userManager.CreateAsync(agentUser, $"SynTest!9aB_{Guid.NewGuid():N}")).Succeeded);
                    Assert.True((await userManager.AddToRoleAsync(agentUser, AppRoles.Agent)).Succeeded);
                    createdAgents.Add((agentUser.Id, agentEmail, agentCreatedAt));
                }
            }

            var earliest5Agents = createdAgents
                .OrderBy(a => a.CreatedAt)
                .ThenBy(a => a.UserId, StringComparer.Ordinal)
                .Take(5)
                .Select(a => (a.UserId, a.Email))
                .ToList();
            var sixthAgentId = createdAgents
                .OrderBy(a => a.CreatedAt)
                .ThenBy(a => a.UserId, StringComparer.Ordinal)
                .Last()
                .UserId;

            var selectedActors = new RealisticTenantSeederService.SelectedSeedActors(
                adminId, adminEmail, earliest5Agents, TotalActiveAgentsFound: 6);

            // 2. Pre-seed legacy rows + existing active CMR-00001 + existing scheduled appointment
            //    to verify strictly additive behavior and zero mutation of pre-existing records.
            var tenantOptions = new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer(env.BuildTenantAConnectionString())
                .Options;

            var legacyNow = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
            await using (var preDb = new TenantCRMdbContext(tenantOptions))
            {
                var legacyProp = new Property
                {
                    PropertyCode = "DEV-PROP-01",
                    PropertyName = "Existing Legacy Villa",
                    PropertyType = "House and Lot",
                    Address = "1 Heritage Rd",
                    Price = 5_000_000m,
                    AssignedAgentUserId = earliest5Agents[0].UserId,
                    ListingStatus = PropertyListingStatuses.Published,
                    PublishedAt = legacyNow,
                    IsActive = true,
                    CreatedAt = legacyNow
                };
                var legacyLead = new Lead
                {
                    LeadCode = "DEV-LEAD-01",
                    LeadType = LeadTypes.Buyer,
                    FirstName = "Legacy",
                    LastName = "Buyer",
                    Email = "legacy.buyer@test.invalid",
                    Status = LeadStatuses.Qualified,
                    AssignedAgentUserId = earliest5Agents[0].UserId,
                    AssignedAt = legacyNow,
                    IsActive = true,
                    CreatedAt = legacyNow
                };
                preDb.Properties.Add(legacyProp);
                preDb.Leads.Add(legacyLead);
                await preDb.SaveChangesAsync();

                preDb.ViewingAppointments.Add(new ViewingAppointment
                {
                    AppointmentCode = "VIEW-2026-000099",
                    PropertyId = legacyProp.PropertyId,
                    LeadId = legacyLead.LeadId,
                    AssignedAgentUserId = earliest5Agents[0].UserId,
                    ScheduledStartAt = new DateTime(2026, 9, 10, 9, 0, 0, DateTimeKind.Utc),
                    ScheduledEndAt = new DateTime(2026, 9, 10, 10, 0, 0, DateTimeKind.Utc),
                    Status = ViewingAppointmentStatuses.Scheduled,
                    CreatedAt = legacyNow
                });

                preDb.CommissionRules.Add(new CommissionRule
                {
                    RuleCode = "CMR-00001",
                    Name = "Standard Sales Commission",
                    CalculationType = CommissionCalculationTypes.Percentage,
                    RatePercent = 5.0000m,
                    IsActive = true,
                    CreatedByUserId = adminId,
                    CreatedAt = legacyNow
                });
                await preDb.SaveChangesAsync();
            }

            // 3. Dry-run: must exercise all 249 records + audit logs and roll back cleanly (0 persistent changes).
            await using (var dryScope = provider.CreateAsyncScope())
            {
                var seeder = dryScope.ServiceProvider.GetRequiredService<RealisticTenantSeederService>();
                await using var tenantDb = new TenantCRMdbContext(tenantOptions);

                var dryResult = await seeder.SeedAsync(
                    tenantDb, companyId, selectedActors, dryRun: true,
                    referenceUtc: new DateTime(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc));

                Assert.True(dryResult.DryRun);
                Assert.False(dryResult.AlreadySeeded);
                Assert.True(dryResult.PreservedExistingActiveRule);
                Assert.Equal(249, dryResult.TotalBusinessRecords);
                Assert.True(dryResult.AuditLogCount >= 290);
            }

            await using (var checkDryDb = new TenantCRMdbContext(tenantOptions))
            {
                Assert.Equal(1, await checkDryDb.Properties.CountAsync());
                Assert.Equal(1, await checkDryDb.Leads.CountAsync());
                Assert.Equal(1, await checkDryDb.ViewingAppointments.CountAsync());
                Assert.Equal(1, await checkDryDb.CommissionRules.CountAsync());
                Assert.Equal(0, await checkDryDb.Customers.CountAsync());
                Assert.Equal(0, await checkDryDb.CustomerPayments.CountAsync());
                Assert.Equal(0, await checkDryDb.AgentCommissions.CountAsync());
                Assert.Equal(0, await checkDryDb.AuditLogs.CountAsync());
                Assert.Equal(0, await checkDryDb.RecordCodeSequences.CountAsync());
            }

            // 4. Live additive seeding run: commits all 249 connected records and legitimate audit logs.
            RealisticTenantSeederService.RealisticSeedExecutionResult liveResult;
            await using (var liveScope = provider.CreateAsyncScope())
            {
                var seeder = liveScope.ServiceProvider.GetRequiredService<RealisticTenantSeederService>();
                await using var tenantDb = new TenantCRMdbContext(tenantOptions);

                liveResult = await seeder.SeedAsync(
                    tenantDb, companyId, selectedActors, dryRun: false,
                    referenceUtc: new DateTime(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc));
            }

            Assert.False(liveResult.DryRun);
            Assert.False(liveResult.AlreadySeeded);
            Assert.Equal(5, liveResult.AssignedAgentCount);
            Assert.Equal(6, liveResult.TotalActiveAgentsFound);
            Assert.True(liveResult.PreservedExistingActiveRule);
            Assert.Equal(2, liveResult.CommissionRules);
            Assert.Equal(25, liveResult.Properties);
            Assert.Equal(30, liveResult.Leads);
            Assert.Equal(24, liveResult.BuyerInquiries);
            Assert.Equal(15, liveResult.PropertySubmissions);
            Assert.Equal(14, liveResult.Customers);
            Assert.Equal(30, liveResult.CustomerInteractions);
            Assert.Equal(25, liveResult.FollowUpActivities);
            Assert.Equal(20, liveResult.ViewingAppointments);
            Assert.Equal(18, liveResult.SalesOpportunities);
            Assert.Equal(22, liveResult.Offers);
            Assert.Equal(16, liveResult.CustomerPayments);
            Assert.Equal(8, liveResult.AgentCommissions);
            Assert.Equal(249, liveResult.TotalBusinessRecords);
            Assert.InRange(liveResult.AuditLogCount, 280, 350);

            await using (var verifyDb = new TenantCRMdbContext(tenantOptions))
            {
                // Verify pre-existing data preserved untouched
                Assert.True(await verifyDb.Properties.AnyAsync(p => p.PropertyCode == "DEV-PROP-01"));
                Assert.True(await verifyDb.Leads.AnyAsync(l => l.LeadCode == "DEV-LEAD-01"));
                var activeRule = await verifyDb.CommissionRules.SingleAsync(r => r.IsActive);
                Assert.Equal("CMR-00001", activeRule.RuleCode);
                Assert.Equal(5.0000m, activeRule.RatePercent);

                // Verify exact totals (pre-existing + 249 new)
                Assert.Equal(3, await verifyDb.CommissionRules.CountAsync());
                Assert.Equal(26, await verifyDb.Properties.CountAsync());
                Assert.Equal(31, await verifyDb.Leads.CountAsync());
                Assert.Equal(24, await verifyDb.BuyerInquiries.CountAsync());
                Assert.Equal(15, await verifyDb.PropertySubmissions.CountAsync());
                Assert.Equal(14, await verifyDb.Customers.CountAsync());
                Assert.Equal(30, await verifyDb.CustomerInteractions.CountAsync());
                Assert.Equal(25, await verifyDb.FollowUpActivities.CountAsync());
                Assert.Equal(21, await verifyDb.ViewingAppointments.CountAsync());
                Assert.Equal(18, await verifyDb.SalesOpportunities.CountAsync());
                Assert.Equal(22, await verifyDb.Offers.CountAsync());
                Assert.Equal(16, await verifyDb.CustomerPayments.CountAsync());
                Assert.Equal(8, await verifyDb.AgentCommissions.CountAsync());
                Assert.Equal(liveResult.AuditLogCount, await verifyDb.AuditLogs.CountAsync());

                // Verify 6th Agent received ZERO records
                Assert.Equal(0, await verifyDb.Properties.CountAsync(p => p.AssignedAgentUserId == sixthAgentId));
                Assert.Equal(0, await verifyDb.Leads.CountAsync(l => l.AssignedAgentUserId == sixthAgentId));
                Assert.Equal(0, await verifyDb.Customers.CountAsync(c => c.AssignedAgentUserId == sixthAgentId));
                Assert.Equal(0, await verifyDb.SalesOpportunities.CountAsync(o => o.AssignedAgentUserId == sixthAgentId));
                Assert.Equal(0, await verifyDb.CustomerPayments.CountAsync(p => p.AssignedAgentUserId == sixthAgentId));
                Assert.Equal(0, await verifyDb.AgentCommissions.CountAsync(c => c.CreditedAgentUserId == sixthAgentId));

                // Verify generated record codes follow PREFIX-YYYY-NNNNNN
                var newPropCodes = await verifyDb.Properties
                    .Where(p => p.PropertyCode != "DEV-PROP-01")
                    .Select(p => p.PropertyCode)
                    .ToListAsync();
                Assert.All(newPropCodes, code => Assert.True(RecordCodeFormatter.IsFormattedCode(code, RecordCodePrefixes.Property)));

                var paymentCodes = await verifyDb.CustomerPayments.Select(p => p.PaymentCode).ToListAsync();
                Assert.All(paymentCodes, code => Assert.True(RecordCodeFormatter.IsFormattedCode(code, RecordCodePrefixes.Payment)));

                var commissionCodes = await verifyDb.AgentCommissions.Select(c => c.CommissionCode).ToListAsync();
                Assert.All(commissionCodes, code => Assert.True(RecordCodeFormatter.IsFormattedCode(code, RecordCodePrefixes.Commission)));

                // Verify audit logs contain valid real actors & snapshots
                Assert.DoesNotContain(await verifyDb.AuditLogs.ToListAsync(), a => string.IsNullOrWhiteSpace(a.ActorUserId) || string.IsNullOrWhiteSpace(a.ActorDisplayName));
            }

            // 5. Idempotent re-run: must detect AlreadySeeded and insert 0 duplicates.
            await using (var repeatScope = provider.CreateAsyncScope())
            {
                var seeder = repeatScope.ServiceProvider.GetRequiredService<RealisticTenantSeederService>();
                await using var tenantDb = new TenantCRMdbContext(tenantOptions);

                var repeatResult = await seeder.SeedAsync(
                    tenantDb, companyId, selectedActors, dryRun: false,
                    referenceUtc: new DateTime(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc));

                Assert.True(repeatResult.AlreadySeeded);
                Assert.Equal(0, repeatResult.TotalBusinessRecords);
                Assert.Equal(0, repeatResult.AuditLogCount);
            }

            await using (var finalCheckDb = new TenantCRMdbContext(tenantOptions))
            {
                Assert.Equal(26, await finalCheckDb.Properties.CountAsync());
                Assert.Equal(31, await finalCheckDb.Leads.CountAsync());
                Assert.Equal(16, await finalCheckDb.CustomerPayments.CountAsync());
                Assert.Equal(8, await finalCheckDb.AgentCommissions.CountAsync());
                Assert.Equal(liveResult.AuditLogCount, await finalCheckDb.AuditLogs.CountAsync());
            }
        }
        finally
        {
            await env.DisposeAsync();
        }
    }
}
