using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Seeding;

/// <summary>
/// Additive, strictly transactional, idempotent retention cohort seeder for local TenantCRM development testing.
/// Populates historical pre-period customers, returning repeat customers, single-deal payment-retained customers,
/// non-retained customers (interactions, follow-ups, lost/cancelled/voided/refunded/pending/rejected activity),
/// and newly acquired in-period customers without altering MasterCRM accounts or existing CRM records.
/// </summary>
public sealed class RetentionCohortSeederService
{
    public const string SeedBatchId = "RETENTION-SEED-V1";
    public const string PaymentIdempotencyPrefix = "RETENTION-SEED-V1:PAY-";
    public const string CommissionIdempotencyPrefix = "RETENTION-SEED-V1:COMM-";
    public const string LeadEmailDomainSuffix = ".retv1@crm-seed.invalid";

    public const int RequiredAdminCount = RealisticTenantSeederService.RequiredAdminCount;
    public const int AssignedAgentCount = RealisticTenantSeederService.AssignedAgentCount;
    public const int ExpectedLeadMarkerCount = 24;
    public const int ExpectedPaymentMarkerCount = 28;
    public const int ExpectedCommissionMarkerCount = 11;
    public const int ExpectedBusinessRecordTotal = 240;

    private static readonly (string FirstName, string? MiddleName, string LastName)[] CohortNames =
    [
        // 0..7: Repeat retained buyers (pre-period conversion + Deal A pre-period + Deal B in-period)
        ("Adrian", "Santos", "Villareal"),
        ("Beatrice", null, "Soriano"),
        ("Caleb", "Mendoza", "Panganiban"),
        ("Danica", "Reyes", "Tolentino"),
        ("Emilio", null, "Castaneda"),
        ("Fiona", "Cruz", "Dizon"),
        ("Gideon", "Lim", "Macapagal"),
        ("Helena", null, "Zamora"),
        // 8..10: Single-deal payment-retained buyers (Aug Won deal + in-period ClosingBalance payment)
        ("Ivan", "Torres", "Balagtas"),
        ("Jocelyn", null, "Magbanua"),
        ("Kenneth", "Ocampo", "Dimaculangan"),
        // 11..14: Non-retained pre-period buyers (reversed/lost/cancelled/open/interactions only in period)
        ("Larissa", null, "Pangilinan"),
        ("Matteo", "Garcia", "Legaspi"),
        ("Noemi", "Bautista", "Hidalgo"),
        ("Orlando", null, "Valdez"),
        // 15..16: Repeat retained sellers (1 Accepted pre-period + 1 Accepted in-period submission)
        ("Priscilla", "Navarro", "Alcantara"),
        ("Quentin", null, "Sison"),
        // 17..19: Non-retained pre-period sellers (Pending/Rejected only in period)
        ("Rosalind", "Aquino", "Yabut"),
        ("Salvador", null, "Montenegro"),
        ("Tessa", "Delgado", "Fernandez"),
        // 20..23: New in-period buyers (ConvertedAt inside Sep 5 - Dec 3, 2026)
        ("Ulysses", "Miranda", "Salonga"),
        ("Valerie", null, "Cuenco"),
        ("Winston", "Evangelista", "Cabrera"),
        ("Ximena", null, "Banzon")
    ];

    private static readonly (string Name, string Type, string Address, decimal Price)[] PropertySpecs =
    [
        // 0..7: Deal A properties (pre-period Won)
        ("Makati Heritage Townhome A", "Townhouse", "12 Salcedo St, Makati", 11_200_000m),
        ("Ortigas Garden Loft A", "Condominium", "45 Ruby Rd, Ortigas Center, Pasig", 8_400_000m),
        ("Alabang Courtyard Villa A", "House and Lot", "8 Acacia Ave, Ayala Alabang, Muntinlupa", 22_000_000m),
        ("Rockwell Executive Suite A", "Condominium", "19 Palma St, Rockwell, Makati", 13_500_000m),
        ("BGC South Commercial Bay A", "Commercial Space", "28 26th St, BGC, Taguig", 16_800_000m),
        ("New Manila Duplex A", "Townhouse", "33 Hemady St, Quezon City", 15_400_000m),
        ("Greenhills West Bungalow A", "Single-Family Home", "14 Madison St, San Juan", 19_200_000m),
        ("Eastwood Parkside Flat A", "Condominium", "72 Orchard Rd, Quezon City", 9_100_000m),
        // 8..15: Deal B properties (in-period Won for repeat buyers)
        ("BGC North Tower 2BR B", "Condominium", "5 9th Ave, BGC, Taguig", 12_600_000m),
        ("Legaspi Village Corner Unit B", "Condominium", "88 Trasierra St, Makati", 10_400_000m),
        ("Valle Verde Estate Home B", "House and Lot", "16 Saint Martin St, Pasig", 25_000_000m),
        ("Bel-Air Retail Mezzanine B", "Commercial Space", "51 Polaris St, Makati", 17_500_000m),
        ("San Lorenzo Family Residence B", "House and Lot", "22 Hidalgo St, Makati", 21_400_000m),
        ("Capitol Commons Horizon 3BR B", "Condominium", "9 Camino Verde, Pasig", 14_200_000m),
        ("Acacia Estates Courtyard B", "Townhouse", "41 Cedar Rd, Taguig", 15_900_000m),
        ("High Street South Penthouse B", "Penthouse Suite", "10 11th Ave, BGC, Taguig", 28_500_000m),
        // 16..18: Aug 2026 Won properties for payment-retained buyers 8..10
        ("Serendra Garden Two-Bedroom", "Condominium", "14 11th Ave, BGC, Taguig", 11_800_000m),
        ("Scout Rallos Modern Home", "Single-Family Home", "63 Scout Rallos, Quezon City", 18_600_000m),
        ("Salcedo Parkside Studio", "Condominium", "27 Tordesillas St, Makati", 7_900_000m),
        // 19..20: Pre-period Won properties for non-retained buyers 11..12
        ("Katipunan Heights Townhome", "Townhouse", "90 Xavierville Ave, Quezon City", 12_900_000m),
        ("Mandaluyong Skyline 2BR", "Condominium", "18 Sheridan St, Mandaluyong", 8_800_000m),
        // 21..22: In-period Won properties for new buyers 20..21
        ("Filinvest Lakeside Corner", "Condominium", "21 Spectrum Midway, Muntinlupa", 9_600_000m),
        ("Pasig Riverfront Commercial", "Commercial Space", "54 Shaw Blvd, Pasig", 14_900_000m),
        // 23..25: Open / lost / cancelled / viewing properties
        ("Vertis North Garden Flat", "Condominium", "12 North Ave, Quezon City", 8_300_000m),
        ("Commonwealth Family Lot", "Single-Family Home", "77 Don Antonio Dr, Quezon City", 15_100_000m),
        ("McKinley West Atelier Suite", "Condominium", "33 Le Grand Ave, Taguig", 10_700_000m)
    ];

    private readonly IRecordCodeGenerator _codeGenerator;
    private readonly IAuditLogRecorder _auditRecorder;

    public RetentionCohortSeederService(
        IRecordCodeGenerator codeGenerator,
        IAuditLogRecorder auditRecorder)
    {
        _codeGenerator = codeGenerator ?? throw new ArgumentNullException(nameof(codeGenerator));
        _auditRecorder = auditRecorder ?? throw new ArgumentNullException(nameof(auditRecorder));
    }

    public sealed class RetentionSeedExecutionResult
    {
        public required bool DryRun { get; init; }
        public required bool AlreadySeeded { get; init; }
        public required int AssignedAgentCount { get; init; }
        public required int TotalActiveAgentsFound { get; init; }
        public required int ExistingActiveCommissionRuleId { get; init; }
        public required string ExistingActiveCommissionRuleCode { get; init; }
        public required int Properties { get; init; }
        public required int Leads { get; init; }
        public required int BuyerInquiries { get; init; }
        public required int PropertySubmissions { get; init; }
        public required int Customers { get; init; }
        public required int CustomerInteractions { get; init; }
        public required int FollowUpActivities { get; init; }
        public required int ViewingAppointments { get; init; }
        public required int SalesOpportunities { get; init; }
        public required int Offers { get; init; }
        public required int CustomerPayments { get; init; }
        public required int AgentCommissions { get; init; }
        public required int AuditLogCount { get; init; }

        public int TotalBusinessRecords =>
            Properties +
            Leads +
            BuyerInquiries +
            PropertySubmissions +
            Customers +
            CustomerInteractions +
            FollowUpActivities +
            ViewingAppointments +
            SalesOpportunities +
            Offers +
            CustomerPayments +
            AgentCommissions;
    }

    private sealed class SeedActorAccessor : IAuthenticatedUserAccessor
    {
        public required bool IsAuthenticated { get; init; }
        public required string? UserId { get; init; }
        public required int? CompanyId { get; init; }
        public required string? Email { get; init; }
        public required string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }

    internal static (RealisticTenantSeederService.BatchSeedState State, IReadOnlyList<string> Diagnostics) EvaluateBatchState(
        RealisticTenantSeederService.BatchMarkerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.MatchedPaymentKeys == 0 &&
            snapshot.MatchedCommissionKeys == 0 &&
            snapshot.MatchedLeadEmails == 0)
        {
            return (RealisticTenantSeederService.BatchSeedState.NotSeeded, Array.Empty<string>());
        }

        if (snapshot.MatchedPaymentKeys == ExpectedPaymentMarkerCount &&
            snapshot.MatchedCommissionKeys == ExpectedCommissionMarkerCount &&
            snapshot.MatchedLeadEmails == ExpectedLeadMarkerCount)
        {
            return (RealisticTenantSeederService.BatchSeedState.AlreadySeeded, Array.Empty<string>());
        }

        var diagnostics = new List<string>
        {
            $"Payment markers ('{PaymentIdempotencyPrefix}*'): {snapshot.MatchedPaymentKeys}/{ExpectedPaymentMarkerCount}",
            $"Commission markers ('{CommissionIdempotencyPrefix}*'): {snapshot.MatchedCommissionKeys}/{ExpectedCommissionMarkerCount}",
            $"Lead markers ('*{LeadEmailDomainSuffix}'): {snapshot.MatchedLeadEmails}/{ExpectedLeadMarkerCount}"
        };

        return (RealisticTenantSeederService.BatchSeedState.IncompleteOrInconsistent, diagnostics);
    }

    public async Task<RetentionSeedExecutionResult> SeedAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        RealisticTenantSeederService.SelectedSeedActors actors,
        bool dryRun,
        DateTime? referenceUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantDb);
        ArgumentNullException.ThrowIfNull(actors);
        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), companyId, "CompanyId must be positive.");
        }

        if (actors.AssignedAgents.Count != AssignedAgentCount)
        {
            throw new ArgumentException($"Expected exactly {AssignedAgentCount} assigned Agents.", nameof(actors));
        }

        var effectiveUtc = NormalizeUtc(referenceUtc ?? DateTime.UtcNow);
        var utcToday = DateOnly.FromDateTime(effectiveUtc);

        var adminAccessor = CreateActorAccessor(actors.AdminUserId, actors.AdminEmail, companyId, AppRoles.Admin);
        var adminAuditActor = await _auditRecorder.ResolveActorAsync(adminAccessor, cancellationToken);

        var agentAccessors = new SeedActorAccessor[AssignedAgentCount];
        var agentAuditActors = new AuditActorInfo[AssignedAgentCount];
        for (var i = 0; i < AssignedAgentCount; i++)
        {
            var agent = actors.AssignedAgents[i];
            agentAccessors[i] = CreateActorAccessor(agent.UserId, agent.Email, companyId, AppRoles.Agent);
            agentAuditActors[i] = await _auditRecorder.ResolveActorAsync(agentAccessors[i], cancellationToken);
        }

        await using var transaction = await tenantDb.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        try
        {
            var existingActiveRule = await tenantDb.CommissionRules
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("Expected an active CommissionRule in TenantCRM before retention seeding.");

            var snapshot = await CaptureBatchSnapshotAsync(tenantDb, cancellationToken);
            var (batchState, diagnostics) = EvaluateBatchState(snapshot);

            if (batchState == RealisticTenantSeederService.BatchSeedState.AlreadySeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                return CreateEmptyResult(dryRun, alreadySeeded: true, actors, existingActiveRule);
            }

            if (batchState == RealisticTenantSeederService.BatchSeedState.IncompleteOrInconsistent)
            {
                await transaction.RollbackAsync(cancellationToken);
                throw new InvalidOperationException(
                    "Incomplete or inconsistent retention cohort seed batch detected: " +
                    string.Join("; ", diagnostics));
            }

            var auditCount = 0;
            void RecordAudit(AuditActorInfo actor, AuditLogEntry entry)
            {
                _auditRecorder.AddWithActor(tenantDb, actor, entry);
                auditCount++;
            }

            // 1. Properties (26): Admin creates and publishes listings (assigned evenly across earliest 5 Agents).
            var properties = new List<Property>(PropertySpecs.Length);
            for (var i = 0; i < PropertySpecs.Length; i++)
            {
                var (name, type, address, price) = PropertySpecs[i];
                var agentIdx = i % AssignedAgentCount;
                var createdAt = Utc(2026, 2 + (i % 6), 1 + (i % 20));
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Property, cancellationToken);

                var property = new Property
                {
                    PropertyCode = code,
                    PropertyName = name,
                    PropertyType = type,
                    Address = address,
                    Price = price,
                    Description = $"Verified {type.ToLowerInvariant()} portfolio listing in {address}.",
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    ListingStatus = PropertyListingStatuses.Published,
                    SubmittedForReviewAt = createdAt.AddHours(3),
                    ReviewedAt = createdAt.AddHours(6),
                    ReviewedByUserId = actors.AdminUserId,
                    ReviewNotes = "Verified title and valuation documentation.",
                    PublishedAt = createdAt.AddHours(10),
                    IsActive = true,
                    CreatedAt = createdAt
                };

                properties.Add(property);
                tenantDb.Properties.Add(property);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var prop in properties)
            {
                RecordAudit(adminAuditActor, new AuditLogEntry(
                    AuditActions.PropertyCreated,
                    AuditEntityTypes.Property,
                    prop.PropertyId.ToString(CultureInfo.InvariantCulture),
                    $"{prop.PropertyCode} — {prop.PropertyName}",
                    $"Created and published property '{prop.PropertyCode}' ({prop.PropertyName})."));
            }

            // 2. Leads (24) & Customers (24):
            //    0..14  Pre-period Buyers (< 2026-09-05)
            //    15..19 Pre-period Sellers (< 2026-09-05)
            //    20..23 New in-period Buyers (Sep 20 - Nov 15, 2026)
            var conversionDates = new DateTime[]
            {
                // 0..7: Repeat retained buyers
                Utc(2026, 3, 10), Utc(2026, 3, 22), Utc(2026, 4, 8), Utc(2026, 4, 24),
                Utc(2026, 5, 6), Utc(2026, 5, 19), Utc(2026, 6, 4), Utc(2026, 6, 25),
                // 8..10: Single-deal payment-retained buyers
                Utc(2026, 7, 5), Utc(2026, 7, 20), Utc(2026, 8, 10),
                // 11..14: Non-retained pre-period buyers
                Utc(2026, 4, 5), Utc(2026, 5, 12), Utc(2026, 6, 18), Utc(2026, 8, 20),
                // 15..16: Repeat retained sellers
                Utc(2026, 4, 12), Utc(2026, 5, 18),
                // 17..19: Non-retained pre-period sellers
                Utc(2026, 5, 20), Utc(2026, 6, 15), Utc(2026, 8, 12),
                // 20..23: New in-period buyers
                Utc(2026, 9, 20), Utc(2026, 10, 12), Utc(2026, 10, 25), Utc(2026, 11, 15)
            };

            string[] sources = ["Referral", "Website", "Open House", "Partner Broker", "Social Media"];
            var leads = new List<Lead>(CohortNames.Length);

            for (var i = 0; i < CohortNames.Length; i++)
            {
                var (first, middle, last) = CohortNames[i];
                var agentIdx = i % AssignedAgentCount;
                var leadType = i is >= 15 and <= 19 ? LeadTypes.Seller : LeadTypes.Buyer;
                var convertedAt = conversionDates[i];
                var createdAt = convertedAt.AddDays(-12);
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Lead, cancellationToken);

                var lead = new Lead
                {
                    LeadCode = code,
                    LeadType = leadType,
                    FirstName = first,
                    MiddleName = middle,
                    LastName = last,
                    Email = $"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}.ret{i + 1:D2}{LeadEmailDomainSuffix}",
                    PhoneNumber = $"+63-917-820-{1000 + i:D4}",
                    Status = LeadStatuses.Qualified,
                    Source = sources[i % sources.Length],
                    Notes = i < 20
                        ? "Pre-period converted cohort client preserved for longitudinal retention tracking."
                        : "Newly acquired customer converted during Sep–Dec 2026 reporting window.",
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    AssignedAt = createdAt.AddHours(2),
                    IsActive = true,
                    CreatedAt = createdAt
                };

                leads.Add(lead);
                tenantDb.Leads.Add(lead);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var lead in leads)
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.LeadCreated,
                    AuditEntityTypes.Lead,
                    lead.LeadId.ToString(CultureInfo.InvariantCulture),
                    $"{lead.LeadCode} — {lead.FirstName} {lead.LastName}",
                    $"Created {lead.LeadType} cohort lead '{lead.LeadCode}'."));
            }

            var customers = new List<Customer>(CohortNames.Length);
            for (var i = 0; i < leads.Count; i++)
            {
                var lead = leads[i];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var accessor = agentAccessors[agentIdx];
                var decision = LeadConversionRules.EvaluateConversion(accessor, companyId, lead, hasExistingCustomer: false);
                if (!decision.IsAllowed)
                {
                    throw new InvalidOperationException($"Lead conversion failed for {lead.LeadCode}: {decision.ErrorMessage}");
                }

                var custCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Customer, cancellationToken);

                var customer = LeadConversionRules.CreateCustomerFromLead(
                    lead, custCode, accessor.UserId!, conversionDates[i]);
                customers.Add(customer);
                tenantDb.Customers.Add(customer);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var cust in customers)
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, cust.AssignedAgentUserId);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.LeadConverted,
                    AuditEntityTypes.Lead,
                    cust.LeadId.ToString(CultureInfo.InvariantCulture),
                    cust.CustomerCode,
                    $"Converted cohort lead {cust.LeadId} to customer '{cust.CustomerCode}'."));
            }

            // 3. BuyerInquiries (15): one per pre-period Buyer lead (0..14)
            var inquiries = new List<BuyerInquiry>(15);
            for (var i = 0; i < 15; i++)
            {
                var lead = leads[i];
                var prop = properties[i];
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.BuyerInquiry, cancellationToken);

                var inquiry = new BuyerInquiry
                {
                    InquiryCode = code,
                    LeadId = lead.LeadId,
                    PropertyId = prop.PropertyId,
                    PreferredPropertyType = prop.PropertyType,
                    PreferredLocation = prop.Address,
                    MinBudget = decimal.Round(prop.Price * 0.85m, 2),
                    MaxBudget = decimal.Round(prop.Price * 1.15m, 2),
                    Message = "Recorded buyer portfolio acquisition brief.",
                    InquiryDate = lead.CreatedAt.AddDays(2),
                    CreatedAt = lead.CreatedAt.AddDays(2)
                };

                inquiries.Add(inquiry);
                tenantDb.BuyerInquiries.Add(inquiry);
            }

            // 4. PropertySubmissions (8) across Seller leads (15..19):
            //    Seller 15: Accepted pre-period (May 5) + Accepted in-period (Sep 22) -> Repeat Retained Seller
            //    Seller 16: Accepted pre-period (Jun 12) + Accepted in-period (Nov 08) -> Repeat Retained Seller
            //    Seller 17: Accepted pre-period (Jun 02) + Pending in-period (Oct 14) -> Non-Retained
            //    Seller 18: Rejected in-period (Oct 20) -> Non-Retained
            //    Seller 19: Pending in-period (Nov 12) -> Non-Retained
            var submissionSpecs = new (int LeadIdx, string Name, string Type, string Addr, decimal Asking, string Status, DateTime SubmittedAt)[]
            {
                (15, "Alcantara Bel-Air Townhome", "Townhouse", "12 Zodiac St, Bel-Air, Makati", 16_500_000m, PropertySubmissionStatuses.Accepted, Utc(2026, 5, 5)),
                (15, "Alcantara Salcedo Condo", "Condominium", "44 Bautista St, Makati", 11_400_000m, PropertySubmissionStatuses.Accepted, Utc(2026, 9, 22)),
                (16, "Sison Ortigas Loft", "Condominium", "18 Garnet Rd, Pasig", 9_900_000m, PropertySubmissionStatuses.Accepted, Utc(2026, 6, 12)),
                (16, "Sison BGC Executive 2BR", "Condominium", "31 32nd St, BGC, Taguig", 15_800_000m, PropertySubmissionStatuses.Accepted, Utc(2026, 11, 8)),
                (17, "Yabut Greenhills Duplex", "Townhouse", "9 Annapolis St, San Juan", 17_200_000m, PropertySubmissionStatuses.Accepted, Utc(2026, 6, 2)),
                (17, "Yabut White Plains Lot", "House and Lot", "25 Katipunan Ave, Quezon City", 24_000_000m, PropertySubmissionStatuses.Pending, Utc(2026, 10, 14)),
                (18, "Montenegro Retail Corner", "Commercial Space", "80 Pasay Rd, Makati", 19_000_000m, PropertySubmissionStatuses.Rejected, Utc(2026, 10, 20)),
                (19, "Fernandez Diliman Residence", "Single-Family Home", "15 Maginhawa St, Quezon City", 13_400_000m, PropertySubmissionStatuses.Pending, Utc(2026, 11, 12))
            };

            var submissions = new List<PropertySubmission>(submissionSpecs.Length);
            foreach (var spec in submissionSpecs)
            {
                var lead = leads[spec.LeadIdx];
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.PropertySubmission, cancellationToken);

                var sub = new PropertySubmission
                {
                    SubmissionCode = code,
                    LeadId = lead.LeadId,
                    PropertyName = spec.Name,
                    PropertyType = spec.Type,
                    Address = spec.Addr,
                    AskingPrice = spec.Asking,
                    Description = $"Seller property listing dossier ({spec.Status}).",
                    Status = spec.Status,
                    SubmittedAt = spec.SubmittedAt,
                    CreatedAt = spec.SubmittedAt
                };

                submissions.Add(sub);
                tenantDb.PropertySubmissions.Add(sub);
            }

            // 5. CustomerInteractions (20) — explicitly must NEVER qualify a customer as retained on its own
            var interactions = new List<CustomerInteraction>(20);
            for (var i = 0; i < 20; i++)
            {
                var lead = leads[i];
                var isInPeriod = i is >= 11 and <= 14 or >= 17 and <= 19;
                var when = isInPeriod ? Utc(2026, 10, 5 + (i % 15)) : lead.CreatedAt.AddDays(4);

                var interaction = new CustomerInteraction
                {
                    LeadId = lead.LeadId,
                    InteractionType = InteractionTypes.All[i % InteractionTypes.All.Length],
                    InteractionDate = when,
                    Subject = isInPeriod ? "In-period relationship check-in" : "Historical onboarding consultation",
                    Notes = "Logged client communication (excluded from transactional retention numerator).",
                    Outcome = isInPeriod ? "No completed purchase in period" : "Progressed to deal review",
                    RecordedByUserId = lead.AssignedAgentUserId,
                    CreatedAt = when
                };

                interactions.Add(interaction);
                tenantDb.CustomerInteractions.Add(interaction);
            }

            // 6. FollowUpActivities (16)
            var followUps = new List<FollowUpActivity>(16);
            for (var i = 0; i < 16; i++)
            {
                var lead = leads[(i + 8) % 20];
                var status = i < 6
                    ? FollowUpStatuses.Completed
                    : i < 14
                        ? FollowUpStatuses.Pending
                        : FollowUpStatuses.Cancelled;
                var due = Utc(2026, 10, 1 + i);

                var followUp = new FollowUpActivity
                {
                    LeadId = lead.LeadId,
                    Title = $"Portfolio review call #{i + 1}",
                    Description = "Scheduled client follow-up (does not count as completed business).",
                    DueDate = due,
                    Status = status,
                    CompletedAt = status == FollowUpStatuses.Completed ? due.AddHours(2) : null,
                    AssignedAgentUserId = lead.AssignedAgentUserId!,
                    CreatedAt = due.AddDays(-3)
                };

                followUps.Add(followUp);
                tenantDb.FollowUpActivities.Add(followUp);
            }

            // 7. ViewingAppointments (12) — distinct (PropertyId, ScheduledStartAt)
            var appointments = new List<ViewingAppointment>(12);
            for (var i = 0; i < 12; i++)
            {
                var lead = leads[i % 15];
                var prop = properties[(i + 12) % PropertySpecs.Length];
                var start = Utc(2026, 9, 10, 10 + (i % 5)).AddDays(i * 2);
                var status = i < 7
                    ? ViewingAppointmentStatuses.Completed
                    : i < 10
                        ? ViewingAppointmentStatuses.Confirmed
                        : ViewingAppointmentStatuses.NoShow;
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.ViewingAppointment, cancellationToken);

                var appt = new ViewingAppointment
                {
                    AppointmentCode = code,
                    PropertyId = prop.PropertyId,
                    LeadId = lead.LeadId,
                    AssignedAgentUserId = lead.AssignedAgentUserId!,
                    ScheduledStartAt = start,
                    ScheduledEndAt = start.AddHours(1),
                    Status = status,
                    Notes = "Scheduled property inspection.",
                    CompletedAt = status == ViewingAppointmentStatuses.Completed ? start.AddHours(1) : null,
                    OutcomeNotes = status == ViewingAppointmentStatuses.Completed ? "Client inspected property." : null,
                    CreatedAt = start.AddDays(-3),
                    UpdatedAt = status == ViewingAppointmentStatuses.Completed ? start.AddHours(1) : start.AddDays(-1)
                };

                appointments.Add(appt);
                tenantDb.ViewingAppointments.Add(appt);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);

            // 8. SalesOpportunities (29):
            //    - Deal A Won for Repeat Buyers 0..7   (pre-period ClosedAt: Apr 15 - Jul 25, 2026, Props 0..7)
            //    - Deal B Won for Repeat Buyers 0..7   (in-period ClosedAt:  Sep 12 - Nov 26, 2026, Props 8..15)
            //    - Aug Won for Payment-Retained 8..10  (pre-period ClosedAt: Aug 05 - Aug 25, 2026, Props 16..18)
            //    - Pre Won for Non-Retained 11..12     (pre-period ClosedAt: May 15, Jun 20, 2026, Props 19..20)
            //    - In-period Won for New Buyers 20..21 (in-period ClosedAt:  Oct 04, Nov 03, 2026, Props 21..22)
            //    - 6 non-Won opportunities (Lost/Cancelled/Open) on Props 23..25
            var oppList = new List<SalesOpportunity>(29);
            var wonOpps = new List<(SalesOpportunity Opp, decimal OfferAmount, DateTime PayDate1Utc, DateTime? PayDate2Utc, int CohortIdx)>(23);

            DateTime[] dealAClosed =
            [
                Utc(2026, 4, 15), Utc(2026, 4, 28), Utc(2026, 5, 14), Utc(2026, 5, 27),
                Utc(2026, 6, 10), Utc(2026, 6, 24), Utc(2026, 7, 11), Utc(2026, 7, 25)
            ];
            DateTime[] dealBClosed =
            [
                Utc(2026, 9, 12), Utc(2026, 9, 25), Utc(2026, 10, 6), Utc(2026, 10, 18),
                Utc(2026, 10, 29), Utc(2026, 11, 9), Utc(2026, 11, 18), Utc(2026, 11, 26)
            ];

            async Task<SalesOpportunity> AddOpportunityAsync(
                int leadIdx,
                int propIdx,
                string title,
                string stage,
                DateTime createdAt,
                DateTime? closedAt,
                decimal? closedAmount,
                string? lossReason = null,
                string? cancellationReason = null)
            {
                var lead = leads[leadIdx];
                var prop = properties[propIdx];
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.SalesOpportunity, cancellationToken);

                var opp = new SalesOpportunity
                {
                    OpportunityCode = code,
                    Title = title,
                    LeadId = lead.LeadId,
                    PropertyId = prop.PropertyId,
                    AssignedAgentUserId = lead.AssignedAgentUserId!,
                    AssignedAt = createdAt,
                    Stage = stage,
                    StageChangedAt = closedAt ?? createdAt.AddDays(3),
                    EstimatedValue = prop.Price,
                    ExpectedCloseDate = DateOnly.FromDateTime((closedAt ?? createdAt.AddDays(30))),
                    ClosedAmount = closedAmount,
                    ClosedAt = stage is SalesOpportunityStages.Won or SalesOpportunityStages.Lost ? closedAt : null,
                    LossReason = lossReason,
                    CancelledAt = stage == SalesOpportunityStages.Cancelled ? closedAt : null,
                    CancellationReason = cancellationReason,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                oppList.Add(opp);
                tenantDb.SalesOpportunities.Add(opp);
                return opp;
            }

            // 8 Deal A Won (idx 0..7)
            for (var i = 0; i < 8; i++)
            {
                var prop = properties[i];
                var closed = dealAClosed[i];
                var amt = decimal.Round(prop.Price * 0.96m, 2);
                var opp = await AddOpportunityAsync(
                    i, i, $"{CohortNames[i].LastName} Initial Acquisition", SalesOpportunityStages.Won,
                    closed.AddDays(-14), closed, amt);
                wonOpps.Add((opp, amt, closed.AddDays(1), null, i));
            }

            // 8 Deal B Won (idx 8..15)
            for (var i = 0; i < 8; i++)
            {
                var prop = properties[8 + i];
                var closed = dealBClosed[i];
                var amt = decimal.Round(prop.Price * 0.97m, 2);
                var opp = await AddOpportunityAsync(
                    i, 8 + i, $"{CohortNames[i].LastName} Repeat Acquisition", SalesOpportunityStages.Won,
                    closed.AddDays(-12), closed, amt);
                wonOpps.Add((opp, amt, closed.AddDays(1), null, i));
            }

            // 3 Payment-Retained Aug Won (idx 16..18) -> Pre-period DownPayment + In-period ClosingBalance
            var augClosed = new[] { Utc(2026, 8, 5), Utc(2026, 8, 15), Utc(2026, 8, 25) };
            var inPeriodFinalPay = new[] { Utc(2026, 9, 20), Utc(2026, 10, 18), Utc(2026, 11, 18) };
            for (var j = 0; j < 3; j++)
            {
                var buyerIdx = 8 + j;
                var propIdx = 16 + j;
                var prop = properties[propIdx];
                var closed = augClosed[j];
                var amt = decimal.Round(prop.Price * 0.95m, 2);
                var opp = await AddOpportunityAsync(
                    buyerIdx, propIdx, $"{CohortNames[buyerIdx].LastName} Deferred Settlement Deal", SalesOpportunityStages.Won,
                    closed.AddDays(-10), closed, amt);
                wonOpps.Add((opp, amt, closed.AddDays(1), inPeriodFinalPay[j], buyerIdx));
            }

            // 2 Pre-period Won for Non-Retained Buyers 11..12 (idx 19..20) -> later have Voided/Refunded in period
            var nonRetClosed = new[] { Utc(2026, 5, 15), Utc(2026, 6, 20) };
            for (var j = 0; j < 2; j++)
            {
                var buyerIdx = 11 + j;
                var propIdx = 19 + j;
                var prop = properties[propIdx];
                var closed = nonRetClosed[j];
                var amt = decimal.Round(prop.Price * 0.96m, 2);
                var opp = await AddOpportunityAsync(
                    buyerIdx, propIdx, $"{CohortNames[buyerIdx].LastName} Historical Deal", SalesOpportunityStages.Won,
                    closed.AddDays(-14), closed, amt);
                wonOpps.Add((opp, amt, closed.AddDays(1), null, buyerIdx));
            }

            // 2 In-period Won for New Buyers 20..21 (idx 21..22)
            var newBuyerClosed = new[] { Utc(2026, 10, 4), Utc(2026, 11, 3) };
            for (var j = 0; j < 2; j++)
            {
                var buyerIdx = 20 + j;
                var propIdx = 21 + j;
                var prop = properties[propIdx];
                var closed = newBuyerClosed[j];
                var amt = decimal.Round(prop.Price * 0.97m, 2);
                var opp = await AddOpportunityAsync(
                    buyerIdx, propIdx, $"{CohortNames[buyerIdx].LastName} New Client Deal", SalesOpportunityStages.Won,
                    closed.AddDays(-10), closed, amt);
                wonOpps.Add((opp, amt, closed.AddDays(1), null, buyerIdx));
            }

            // 6 non-Won opportunities (no duplicate open LeadId+PropertyId)
            var oppLost11 = await AddOpportunityAsync(
                11, 23, "Larissa Second Inquiry - Lost", SalesOpportunityStages.Lost,
                Utc(2026, 9, 25), Utc(2026, 10, 8), null, lossReason: "Buyer shifted budget out of metro.");
            var oppCancel12 = await AddOpportunityAsync(
                12, 24, "Matteo Follow-On - Cancelled", SalesOpportunityStages.Cancelled,
                Utc(2026, 10, 1), Utc(2026, 10, 12), null, cancellationReason: "Financing application withdrawn.");
            var oppNeg13 = await AddOpportunityAsync(
                13, 23, "Noemi Negotiation Pipeline", SalesOpportunityStages.Negotiation,
                Utc(2026, 10, 15), null, null);
            var oppLost14 = await AddOpportunityAsync(
                14, 25, "Orlando Lost Deal", SalesOpportunityStages.Lost,
                Utc(2026, 10, 18), Utc(2026, 11, 2), null, lossReason: "Selected competing listing.");
            var oppOpen22 = await AddOpportunityAsync(
                22, 24, "Winston New Client Qualified", SalesOpportunityStages.Qualified,
                Utc(2026, 10, 28), null, null);
            var oppOpen23 = await AddOpportunityAsync(
                23, 25, "Ximena New Client Viewing", SalesOpportunityStages.Viewing,
                Utc(2026, 11, 18), null, null);

            await tenantDb.SaveChangesAsync(cancellationToken);

            // 9. Offers (27): 23 Accepted (one per Won opportunity) + 4 non-Accepted
            var acceptedOffers = new List<Offer>(23);
            var allOffers = new List<Offer>(27);

            async Task<Offer> AddOfferAsync(
                SalesOpportunity opp,
                decimal amount,
                string status,
                DateTime createdAt,
                DateTime? submittedAt,
                DateTime? respondedAt,
                string? decisionNotes = null)
            {
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Offer, cancellationToken);

                var offer = new Offer
                {
                    OfferCode = code,
                    SalesOpportunityId = opp.SalesOpportunityId,
                    OfferAmount = amount,
                    Status = status,
                    FinancingType = "Bank Financing",
                    ProposedClosingDate = DateOnly.FromDateTime(createdAt.AddDays(30)),
                    ExpirationDate = DateOnly.FromDateTime(createdAt.AddDays(15)),
                    SubmittedAt = submittedAt,
                    RespondedAt = respondedAt,
                    DecisionNotes = decisionNotes,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                allOffers.Add(offer);
                tenantDb.Offers.Add(offer);
                return offer;
            }

            foreach (var (opp, amt, _, _, _) in wonOpps)
            {
                var offer = await AddOfferAsync(
                    opp, amt, OfferStatuses.Accepted, opp.CreatedAt.AddDays(1),
                    opp.CreatedAt.AddDays(2), opp.ClosedAt, "Accepted closing offer.");
                acceptedOffers.Add(offer);
            }

            await AddOfferAsync(oppNeg13, 7_600_000m, OfferStatuses.Rejected, Utc(2026, 10, 16), Utc(2026, 10, 17), Utc(2026, 10, 20), "Below seller reserve.");
            await AddOfferAsync(oppLost14, 9_800_000m, OfferStatuses.Expired, Utc(2026, 10, 20), Utc(2026, 10, 21), null);
            await AddOfferAsync(oppOpen22, 14_200_000m, OfferStatuses.Submitted, Utc(2026, 11, 1), Utc(2026, 11, 2), null);
            await AddOfferAsync(oppOpen23, 10_100_000m, OfferStatuses.Draft, Utc(2026, 11, 20), null, null);

            await tenantDb.SaveChangesAsync(cancellationToken);

            // 10. CustomerPayments (28):
            //     - 0..7 Deal A: 8 pre-period Completed
            //     - 8..15 Deal B: 8 in-period Completed
            //     - 16..18 Aug Won (buyers 8..10): 3 pre-period Completed + 3 in-period Completed (6 total)
            //     - 19..20 Historical Won (buyers 11..12): 2 pre-period Completed + 1 Voided (Oct 10) + 1 Refunded (Oct 15) = 4 total
            //     - 21..22 New Buyer Won (buyers 20..21): 2 in-period Completed
            var paymentPlan = new List<(int WonIdx, decimal Amount, string Type, DateOnly PayDate, string TargetStatus, string Reason)>();
            var completedTotals = new decimal[wonOpps.Count];

            // Deal A + Deal B + Aug pre + Hist pre + New Won -> initial Completed payments
            for (var idx = 0; idx < wonOpps.Count; idx++)
            {
                var (opp, offerAmt, payUtc1, payUtc2, _) = wonOpps[idx];
                var amount1 = payUtc2.HasValue
                    ? decimal.Round(offerAmt * 0.25m, 2)
                    : decimal.Round(offerAmt * (idx is 19 or 20 ? 0.50m : 1.00m), 2);
                var type1 = payUtc2.HasValue || idx is 19 or 20
                    ? CustomerPaymentTypes.DownPayment
                    : CustomerPaymentTypes.FullPayment;

                paymentPlan.Add((idx, amount1, type1, DateOnly.FromDateTime(payUtc1), CustomerPaymentStatuses.Completed, "Verified deal payment."));
            }

            // Second ClosingBalance in-period payments for buyers 8..10 (WonIdx 16..18)
            for (var idx = 16; idx <= 18; idx++)
            {
                var (_, offerAmt, _, payUtc2, _) = wonOpps[idx];
                var amount2 = offerAmt - decimal.Round(offerAmt * 0.25m, 2);
                paymentPlan.Add((idx, amount2, CustomerPaymentTypes.ClosingBalance, DateOnly.FromDateTime(payUtc2!.Value), CustomerPaymentStatuses.Completed, "Final closing balance installment."));
            }

            // In-period Voided & Refunded payments on non-retained buyers 11..12 (WonIdx 19..20)
            paymentPlan.Add((19, 250_000m, CustomerPaymentTypes.Installment, new DateOnly(2026, 10, 10), CustomerPaymentStatuses.Voided, "Voided erroneous check entry."));
            paymentPlan.Add((20, 200_000m, CustomerPaymentTypes.Installment, new DateOnly(2026, 10, 15), CustomerPaymentStatuses.Refunded, "Refunded duplicate fee."));

            var payments = new List<CustomerPayment>(paymentPlan.Count);
            for (var i = 0; i < paymentPlan.Count; i++)
            {
                var (wonIdx, amount, payType, payDate, targetStatus, reason) = paymentPlan[i];
                var (opp, _, _, _, cohortIdx) = wonOpps[wonIdx];
                var offer = acceptedOffers[wonIdx];
                var customer = customers[cohortIdx];
                var lead = leads[cohortIdx];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var recorderAccessor = agentAccessors[agentIdx];
                var idempotencyKey = $"{PaymentIdempotencyPrefix}{i + 1:D2}";
                var refNumber = $"REF-RETV1-{i + 1:D4}";

                var (validatedInput, validationErrors) = CustomerPaymentRules.ValidateRecordInput(
                    customer.CustomerId,
                    opp.SalesOpportunityId,
                    offer.OfferId,
                    amount,
                    payDate,
                    payType,
                    CustomerPaymentMethods.BankTransfer,
                    refNumber,
                    idempotencyKey,
                    reason,
                    utcToday: utcToday);

                if (validationErrors.Count > 0 || validatedInput is null)
                {
                    throw new InvalidOperationException(
                        $"Payment validation failed at index {i}: {string.Join("; ", validationErrors.Values)}");
                }

                var eligibility = CustomerPaymentRules.EvaluateRecordingEligibility(
                    recorderAccessor,
                    companyId,
                    customer,
                    lead,
                    opp,
                    lead,
                    opportunityLeadHasCustomer: true,
                    offer,
                    completedTotals[wonIdx],
                    validatedInput.Amount);

                if (!eligibility.IsAllowed)
                {
                    throw new InvalidOperationException($"Payment eligibility failed: {eligibility.ErrorMessage}");
                }

                var payCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Payment, cancellationToken);

                var createdAt = payDate.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);
                var payment = CustomerPaymentRules.CreatePayment(
                    validatedInput,
                    payCode,
                    lead.AssignedAgentUserId!,
                    recorderAccessor.UserId!,
                    createdAt);

                if (targetStatus == CustomerPaymentStatuses.Completed)
                {
                    completedTotals[wonIdx] += payment.Amount;
                }
                else
                {
                    var reversalDecision = CustomerPaymentRules.EvaluateReversal(
                        adminAccessor, companyId, payment, targetStatus, reason);
                    if (!reversalDecision.IsAllowed)
                    {
                        throw new InvalidOperationException($"Payment reversal failed: {reversalDecision.ErrorMessage}");
                    }

                    payment.Status = targetStatus;
                    payment.ReversedByUserId = actors.AdminUserId;
                    payment.ReversedAt = createdAt.AddHours(6);
                    payment.StatusReason = reason;
                    payment.UpdatedAt = payment.ReversedAt;
                }

                payments.Add(payment);
                tenantDb.CustomerPayments.Add(payment);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var p in payments)
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, p.AssignedAgentUserId);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.PaymentRecorded,
                    AuditEntityTypes.Payment,
                    p.CustomerPaymentId.ToString(CultureInfo.InvariantCulture),
                    p.PaymentCode,
                    $"Recorded {p.Status} payment '{p.PaymentCode}' ({p.Amount:N2})."));
            }

            // 11. AgentCommissions (11): across the 8 Deal B Won deals (WonIdx 8..15),
            //     2 New Buyer Won deals (WonIdx 21..22), and 1 Aug Won deal (WonIdx 16).
            var commissionTargetWonIndices = new[] { 8, 9, 10, 11, 12, 13, 14, 15, 16, 21, 22 };
            var commissions = new List<AgentCommission>(commissionTargetWonIndices.Length);

            for (var idx = 0; idx < commissionTargetWonIndices.Length; idx++)
            {
                var wonIdx = commissionTargetWonIndices[idx];
                var (opp, _, _, _, _) = wonOpps[wonIdx];
                var offer = acceptedOffers[wonIdx];

                var eligibility = CommissionWorkflowRules.EvaluateDealEligibility(
                    opp, offer, existingActiveRule, hasActiveExistingCommission: false);
                if (!eligibility.IsAllowed)
                {
                    throw new InvalidOperationException($"Commission eligibility failed: {eligibility.ErrorMessage}");
                }

                var commCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Commission, cancellationToken);
                var earnedDate = CommissionWorkflowRules.DeriveEarnedDate(opp.ClosedAt!.Value);
                var createdAt = opp.ClosedAt.Value.AddHours(4);

                var comm = new AgentCommission
                {
                    CommissionCode = commCode,
                    SalesOpportunityId = opp.SalesOpportunityId,
                    OfferId = offer.OfferId,
                    CommissionRuleId = existingActiveRule.CommissionRuleId,
                    CreditedAgentUserId = opp.AssignedAgentUserId,
                    AppliedRuleCode = existingActiveRule.RuleCode,
                    AppliedRuleName = existingActiveRule.Name,
                    AppliedCalculationType = existingActiveRule.CalculationType,
                    AppliedRatePercent = existingActiveRule.RatePercent,
                    BasisAmount = offer.OfferAmount,
                    CommissionAmount = CommissionWorkflowRules.CalculatePercentageCommission(offer.OfferAmount, existingActiveRule.RatePercent),
                    Status = AgentCommissionStatuses.Pending,
                    EarnedDate = earnedDate,
                    IdempotencyKey = $"{CommissionIdempotencyPrefix}{idx + 1:D2}",
                    Notes = $"Retention cohort commission under '{existingActiveRule.RuleCode}'.",
                    CreatedByUserId = actors.AdminUserId,
                    CreatedAt = createdAt
                };

                if (idx < 7)
                {
                    comm.Status = AgentCommissionStatuses.Approved;
                    comm.ApprovedByUserId = actors.AdminUserId;
                    comm.ApprovedAt = createdAt.AddDays(1);
                    comm.UpdatedAt = comm.ApprovedAt;
                }

                if (idx < 4)
                {
                    var payoutDate = earnedDate.AddDays(2);
                    if (payoutDate > utcToday)
                    {
                        payoutDate = utcToday;
                    }

                    comm.Status = AgentCommissionStatuses.Paid;
                    comm.PaidByUserId = actors.AdminUserId;
                    comm.PaidAt = createdAt.AddDays(2);
                    comm.PayoutDate = payoutDate;
                    comm.PayoutMethod = CommissionPayoutMethods.BankTransfer;
                    comm.PayoutReference = $"PAYOUT-RETV1-{idx + 1:D3}";
                    comm.UpdatedAt = comm.PaidAt;
                }

                commissions.Add(comm);
                tenantDb.AgentCommissions.Add(comm);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var comm in commissions)
            {
                RecordAudit(adminAuditActor, new AuditLogEntry(
                    AuditActions.CommissionCreated,
                    AuditEntityTypes.Commission,
                    comm.AgentCommissionId.ToString(CultureInfo.InvariantCulture),
                    comm.CommissionCode,
                    $"Created retention cohort commission '{comm.CommissionCode}' ({comm.Status})."));
            }

            await tenantDb.SaveChangesAsync(cancellationToken);

            var result = new RetentionSeedExecutionResult
            {
                DryRun = dryRun,
                AlreadySeeded = false,
                AssignedAgentCount = actors.AssignedAgents.Count,
                TotalActiveAgentsFound = actors.TotalActiveAgentsFound,
                ExistingActiveCommissionRuleId = existingActiveRule.CommissionRuleId,
                ExistingActiveCommissionRuleCode = existingActiveRule.RuleCode,
                Properties = properties.Count,
                Leads = leads.Count,
                BuyerInquiries = inquiries.Count,
                PropertySubmissions = submissions.Count,
                Customers = customers.Count,
                CustomerInteractions = interactions.Count,
                FollowUpActivities = followUps.Count,
                ViewingAppointments = appointments.Count,
                SalesOpportunities = oppList.Count,
                Offers = allOffers.Count,
                CustomerPayments = payments.Count,
                AgentCommissions = commissions.Count,
                AuditLogCount = auditCount
            };

            if (dryRun)
            {
                await transaction.RollbackAsync(cancellationToken);
                tenantDb.ChangeTracker.Clear();
            }
            else
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            tenantDb.ChangeTracker.Clear();
            throw;
        }
    }

    private static async Task<RealisticTenantSeederService.BatchMarkerSnapshot> CaptureBatchSnapshotAsync(
        TenantCRMdbContext tenantDb,
        CancellationToken cancellationToken)
    {
        var paymentKeys = await tenantDb.CustomerPayments
            .AsNoTracking()
            .CountAsync(p => p.IdempotencyKey != null && p.IdempotencyKey.StartsWith(PaymentIdempotencyPrefix), cancellationToken);

        var commissionKeys = await tenantDb.AgentCommissions
            .AsNoTracking()
            .CountAsync(c => c.IdempotencyKey != null && c.IdempotencyKey.StartsWith(CommissionIdempotencyPrefix), cancellationToken);

        var leadEmails = await tenantDb.Leads
            .AsNoTracking()
            .CountAsync(l => l.Email != null && l.Email.EndsWith(LeadEmailDomainSuffix), cancellationToken);

        return new RealisticTenantSeederService.BatchMarkerSnapshot(paymentKeys, commissionKeys, leadEmails);
    }

    private static DateTime Utc(int year, int month, int day, int hour = 9) =>
        new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static DateTime NormalizeUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static SeedActorAccessor CreateActorAccessor(
        string userId,
        string email,
        int companyId,
        string role) => new()
    {
        IsAuthenticated = true,
        UserId = userId,
        CompanyId = companyId,
        Email = email,
        Role = role
    };

    private static int FindAgentIndex(
        IReadOnlyList<(string UserId, string Email)> assignedAgents,
        string agentUserId)
    {
        for (var i = 0; i < assignedAgents.Count; i++)
        {
            if (string.Equals(assignedAgents[i].UserId, agentUserId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Agent '{agentUserId}' is not among the selected seed agents.");
    }

    private static RetentionSeedExecutionResult CreateEmptyResult(
        bool dryRun,
        bool alreadySeeded,
        RealisticTenantSeederService.SelectedSeedActors actors,
        CommissionRule existingActiveRule) => new()
    {
        DryRun = dryRun,
        AlreadySeeded = alreadySeeded,
        AssignedAgentCount = actors.AssignedAgents.Count,
        TotalActiveAgentsFound = actors.TotalActiveAgentsFound,
        ExistingActiveCommissionRuleId = existingActiveRule.CommissionRuleId,
        ExistingActiveCommissionRuleCode = existingActiveRule.RuleCode,
        Properties = 0,
        Leads = 0,
        BuyerInquiries = 0,
        PropertySubmissions = 0,
        Customers = 0,
        CustomerInteractions = 0,
        FollowUpActivities = 0,
        ViewingAppointments = 0,
        SalesOpportunities = 0,
        Offers = 0,
        CustomerPayments = 0,
        AgentCommissions = 0,
        AuditLogCount = 0
    };

    private static async Task SafeRollbackAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore secondary rollback failures when transaction/connection is already aborted.
        }
    }
}
