using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Seeding;

/// <summary>
/// Additive, strictly transactional, idempotent realistic CRM dataset seeder.
/// Allocates every coded entity through <see cref="IRecordCodeGenerator"/> and records legitimate
/// audit history through <see cref="IAuditLogRecorder"/> using the resolved Admin and earliest 5 Agents.
/// </summary>
public sealed class RealisticTenantSeederService
{
    public const string SeedBatchId = "REALISTIC-SEED-V1";
    public const string PaymentIdempotencyPrefix = "REALISTIC-SEED-V1:PAY-";
    public const string CommissionIdempotencyPrefix = "REALISTIC-SEED-V1:COMM-";
    public const string LeadEmailDomainSuffix = ".seedv1@crm-seed.invalid";

    public const int RequiredAdminCount = 1;
    public const int AssignedAgentCount = 5;
    public const int ExpectedPaymentMarkerCount = 16;
    public const int ExpectedCommissionMarkerCount = 8;
    public const int ExpectedLeadMarkerCount = 30;
    public const int ExpectedBusinessRecordTotal = 249;

    private static readonly string[] PropertyTypes =
    [
        "Condominium",
        "Single-Family Home",
        "Townhouse",
        "House and Lot",
        "Commercial Space",
        "Penthouse Suite"
    ];

    private static readonly string[] Locations =
    [
        "Bonifacio Global City, Taguig",
        "Makati Central Business District",
        "Rockwell Center, Makati",
        "Ortigas Center, Pasig",
        "Alabang Hills, Muntinlupa",
        "New Manila, Quezon City",
        "Eastwood City, Quezon City",
        "Salcedo Village, Makati"
    ];

    private static readonly string[] LeadSources =
    [
        "Website",
        "Referral",
        "Open House",
        "Social Media",
        "Partner Broker"
    ];

    private static readonly (string FirstName, string? MiddleName, string LastName)[] BuyerNames =
    [
        ("Rafael", "Cruz", "Mendoza"),
        ("Clarisse", null, "Villanueva"),
        ("Mateo", "Santos", "Reyes"),
        ("Isabella", "Dizon", "Navarro"),
        ("Gabriel", null, "Torres"),
        ("Beatriz", "Pascual", "Castillo"),
        ("Lorenzo", "Lim", "Aquino"),
        ("Camille", null, "Bautista"),
        ("Miguel", "Tan", "Soriano"),
        ("Sophia", "Garcia", "Salazar"),
        ("Diego", null, "Mercado"),
        ("Hannah", "Ocampo", "Velasco"),
        ("Anton", "Alvarez", "Delgado"),
        ("Nadine", null, "Evangelista"),
        ("Julian", "Ramos", "Concepcion"),
        ("Bianca", null, "Aguilar"),
        ("Enzo", "Miranda", "De Leon"),
        ("Andrea", null, "Estrada"),
        ("Marco", "Santiago", "Serrano"),
        ("Patricia", null, "Manalo")
    ];

    private static readonly (string FirstName, string? MiddleName, string LastName)[] SellerNames =
    [
        ("Eduardo", "Mendoza", "Alvarez"),
        ("Victoria", null, "Miranda"),
        ("Hector", "Reyes", "Estrada"),
        ("Marisol", null, "Ocampo"),
        ("Arturo", "Santos", "Aguilar"),
        ("Carmela", null, "Delgado"),
        ("Roberto", "Cruz", "Evangelista"),
        ("Elena", null, "Concepcion"),
        ("Fernando", "Navarro", "De Leon"),
        ("Teresa", null, "Santiago")
    ];

    private static readonly string[] FinancingTypes =
    [
        "Bank Financing",
        "Cash",
        "In-House Financing",
        "Pag-IBIG / Bank Split",
        "Deferred Cash"
    ];

    private readonly IRecordCodeGenerator _codeGenerator;
    private readonly IAuditLogRecorder _auditRecorder;

    public RealisticTenantSeederService(
        IRecordCodeGenerator codeGenerator,
        IAuditLogRecorder auditRecorder)
    {
        _codeGenerator = codeGenerator ?? throw new ArgumentNullException(nameof(codeGenerator));
        _auditRecorder = auditRecorder ?? throw new ArgumentNullException(nameof(auditRecorder));
    }

    internal sealed record MasterPrincipalRecord(
        string UserId,
        string Email,
        DateTime CreatedAt,
        IReadOnlyList<string?> RoleNames);

    public sealed record SelectedSeedActors(
        string AdminUserId,
        string AdminEmail,
        IReadOnlyList<(string UserId, string Email)> AssignedAgents,
        int TotalActiveAgentsFound);

    internal enum BatchSeedState
    {
        NotSeeded = 0,
        AlreadySeeded = 1,
        IncompleteOrInconsistent = 2
    }

    internal sealed record BatchMarkerSnapshot(
        int MatchedPaymentKeys,
        int MatchedCommissionKeys,
        int MatchedLeadEmails);

    public sealed class RealisticSeedExecutionResult
    {
        public required bool DryRun { get; init; }
        public required bool AlreadySeeded { get; init; }
        public required int AssignedAgentCount { get; init; }
        public required int TotalActiveAgentsFound { get; init; }
        public required int ExistingActiveCommissionRuleId { get; init; }
        public required bool PreservedExistingActiveRule { get; init; }
        public required int CommissionRules { get; init; }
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
            CommissionRules +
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

    internal static bool TrySelectSeedActors(
        IReadOnlyList<MasterPrincipalRecord> activeNonLockedUsers,
        out SelectedSeedActors? selected,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(activeNonLockedUsers);

        selected = null;
        error = null;

        var admins = new List<(string UserId, string Email, DateTime CreatedAt)>();
        var agents = new List<(string UserId, string Email, DateTime CreatedAt)>();

        foreach (var user in activeNonLockedUsers)
        {
            if (string.IsNullOrWhiteSpace(user.UserId))
            {
                error = "Encountered an active MasterCRM user record without a valid UserId.";
                return false;
            }

            if (user.RoleNames is null || user.RoleNames.Count != 1)
            {
                error = $"Active user '{user.Email}' must hold exactly one role (found {user.RoleNames?.Count ?? 0}).";
                return false;
            }

            var canonicalRole = AppRoles.All.FirstOrDefault(r =>
                string.Equals(r, user.RoleNames[0]?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (canonicalRole is null)
            {
                error = $"Active user '{user.Email}' holds unsupported role '{user.RoleNames[0]}'.";
                return false;
            }

            if (string.Equals(canonicalRole, AppRoles.Admin, StringComparison.Ordinal))
            {
                admins.Add((user.UserId.Trim(), user.Email?.Trim() ?? string.Empty, user.CreatedAt));
            }
            else if (string.Equals(canonicalRole, AppRoles.Agent, StringComparison.Ordinal))
            {
                agents.Add((user.UserId.Trim(), user.Email?.Trim() ?? string.Empty, user.CreatedAt));
            }
        }

        if (admins.Count < RequiredAdminCount)
        {
            error = $"Target company must have at least {RequiredAdminCount} active Admin (found {admins.Count}).";
            return false;
        }

        if (agents.Count < AssignedAgentCount)
        {
            error = $"Target company must have at least {AssignedAgentCount} active non-locked Agents (found {agents.Count}).";
            return false;
        }

        var chosenAdmin = admins
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.UserId, StringComparer.Ordinal)
            .First();

        // Assign strictly to the earliest 5 active Agents ordered by (CreatedAt, Id),
        // leaving any additional Agent accounts untouched.
        var earliestAgents = agents
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.UserId, StringComparer.Ordinal)
            .Take(AssignedAgentCount)
            .Select(a => (a.UserId, a.Email))
            .ToList();

        selected = new SelectedSeedActors(
            AdminUserId: chosenAdmin.UserId,
            AdminEmail: chosenAdmin.Email,
            AssignedAgents: earliestAgents,
            TotalActiveAgentsFound: agents.Count);

        return true;
    }

    internal static (BatchSeedState State, IReadOnlyList<string> Diagnostics) EvaluateBatchState(
        BatchMarkerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.MatchedPaymentKeys == 0 &&
            snapshot.MatchedCommissionKeys == 0 &&
            snapshot.MatchedLeadEmails == 0)
        {
            return (BatchSeedState.NotSeeded, Array.Empty<string>());
        }

        if (snapshot.MatchedPaymentKeys == ExpectedPaymentMarkerCount &&
            snapshot.MatchedCommissionKeys == ExpectedCommissionMarkerCount &&
            snapshot.MatchedLeadEmails == ExpectedLeadMarkerCount)
        {
            return (BatchSeedState.AlreadySeeded, Array.Empty<string>());
        }

        var diagnostics = new List<string>
        {
            $"Payment markers ('{PaymentIdempotencyPrefix}*'): {snapshot.MatchedPaymentKeys}/{ExpectedPaymentMarkerCount}",
            $"Commission markers ('{CommissionIdempotencyPrefix}*'): {snapshot.MatchedCommissionKeys}/{ExpectedCommissionMarkerCount}",
            $"Lead markers ('*{LeadEmailDomainSuffix}'): {snapshot.MatchedLeadEmails}/{ExpectedLeadMarkerCount}"
        };

        return (BatchSeedState.IncompleteOrInconsistent, diagnostics);
    }

    public async Task<RealisticSeedExecutionResult> SeedAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        SelectedSeedActors actors,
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
            var snapshot = await CaptureBatchSnapshotAsync(tenantDb, cancellationToken);
            var (batchState, diagnostics) = EvaluateBatchState(snapshot);

            if (batchState == BatchSeedState.AlreadySeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                var existingRuleId = await tenantDb.CommissionRules
                    .AsNoTracking()
                    .Where(r => r.IsActive)
                    .Select(r => r.CommissionRuleId)
                    .FirstOrDefaultAsync(cancellationToken);

                return CreateEmptyResult(
                    dryRun,
                    alreadySeeded: true,
                    actors,
                    existingRuleId,
                    preservedExistingActiveRule: existingRuleId > 0);
            }

            if (batchState == BatchSeedState.IncompleteOrInconsistent)
            {
                await transaction.RollbackAsync(cancellationToken);
                throw new InvalidOperationException(
                    "Incomplete or inconsistent realistic seed batch detected: " +
                    string.Join("; ", diagnostics));
            }

            var auditCount = 0;
            void RecordAudit(AuditActorInfo actor, AuditLogEntry entry)
            {
                _auditRecorder.AddWithActor(tenantDb, actor, entry);
                auditCount++;
            }

            // 1. Commission Rules (2): keep any existing active rule (e.g. CMR-00001) untouched.
            var existingActiveRule = await tenantDb.CommissionRules
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.IsActive, cancellationToken);

            var preservedExistingActiveRule = existingActiveRule is not null;
            CommissionRule activeRuleForCommissions;

            var ruleSpecs = preservedExistingActiveRule
                ? new[]
                {
                    ("Q1 2026 Introductory Standard Rate", "Historical inactive baseline schedule archived prior to current 5% standard rule.", 3.0000m, false),
                    ("Q2 2026 Broker Partner Rate", "Historical inactive promotional schedule kept for reporting provenance.", 4.0000m, false)
                }
                : new[]
                {
                    ("Q1 2026 Introductory Standard Rate", "Historical inactive baseline schedule retained for provenance.", 3.0000m, false),
                    ("Standard Company Sales Commission", "Active company-wide percentage commission schedule.", 5.0000m, true)
                };

            var createdRules = new List<CommissionRule>(ruleSpecs.Length);
            foreach (var (name, desc, rate, activate) in ruleSpecs)
            {
                EnsureAllowed(CommissionWorkflowRules.AuthorizeAdminOnly(adminAccessor, companyId), "CommissionRule.Create");
                var (ruleInput, ruleErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(name, rate, desc, activate);
                if (ruleErrors.Count > 0 || ruleInput is null)
                {
                    throw new InvalidOperationException("CommissionRule validation failed.");
                }

                var ruleCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.CommissionRule, cancellationToken);

                var rule = new CommissionRule
                {
                    RuleCode = ruleCode,
                    Name = ruleInput.Name,
                    Description = ruleInput.Description,
                    CalculationType = CommissionCalculationTypes.Percentage,
                    RatePercent = ruleInput.RatePercent!.Value,
                    IsActive = ruleInput.ActivateImmediately,
                    CreatedByUserId = actors.AdminUserId,
                    CreatedAt = effectiveUtc.AddDays(-60)
                };

                tenantDb.CommissionRules.Add(rule);
                await tenantDb.SaveChangesAsync(cancellationToken);

                RecordAudit(adminAuditActor, new AuditLogEntry(
                    AuditActions.CommissionRuleCreated,
                    AuditEntityTypes.CommissionRule,
                    rule.CommissionRuleId.ToString(CultureInfo.InvariantCulture),
                    $"{rule.RuleCode} — {rule.Name}",
                    $"Created commission rule '{rule.RuleCode} — {rule.Name}' ({rule.RatePercent:0.##}%).",
                    NewValues: new Dictionary<string, object?>
                    {
                        ["RuleCode"] = rule.RuleCode,
                        ["Name"] = rule.Name,
                        ["RatePercent"] = rule.RatePercent,
                        ["IsActive"] = rule.IsActive
                    }));

                createdRules.Add(rule);
            }

            activeRuleForCommissions = existingActiveRule ?? createdRules.Single(r => r.IsActive);

            // 2. Properties (25): Admin creates and progresses review/publish workflows (5 assigned per Agent).
            var properties = new List<Property>(25);
            var propPendingWorkflowAudits = new List<(Property Entity, string Action, string Desc)>();

            var propertyTemplates = new[]
            {
                ("Serendra One-Bedroom Garden Suite", "Condominium", "11th Ave, Bonifacio Global City, Taguig", 6_850_000m, PropertyListingStatuses.Published),
                ("Salcedo Sky Residences 2BR Corner", "Condominium", "Valero St, Salcedo Village, Makati", 9_400_000m, PropertyListingStatuses.Published),
                ("Ayala Alabang Courtyards Villa", "House and Lot", "Champak Ave, Alabang Hills, Muntinlupa", 24_500_000m, PropertyListingStatuses.Published),
                ("Rockwell Proscenium Loft 2BR", "Condominium", "Estrella St, Rockwell Center, Makati", 16_200_000m, PropertyListingStatuses.Published),
                ("Ortigas Exchange Boutique Office", "Commercial Space", "Emerald Ave, Ortigas Center, Pasig", 14_800_000m, PropertyListingStatuses.Published),
                ("Eastwood Grand Terrace 3BR", "Condominium", "Orchard Rd, Eastwood City, Quezon City", 11_750_000m, PropertyListingStatuses.Published),
                ("New Manila Heritage Townhome", "Townhouse", "Gilmore Ave, New Manila, Quezon City", 18_300_000m, PropertyListingStatuses.Published),
                ("BGC High Street South Penthouse", "Penthouse Suite", "26th St, Bonifacio Global City, Taguig", 31_000_000m, PropertyListingStatuses.Published),
                // Properties 8..13 match Accepted Seller Submissions (0..5)
                ("Acacia Estates Courtyard Home", "Single-Family Home", "Acacia Ave, Taguig", 15_600_000m, PropertyListingStatuses.Published),
                ("Legaspi Village Executive Flat", "Condominium", "Rada St, Legaspi Village, Makati", 10_250_000m, PropertyListingStatuses.Published),
                ("Valle Verde Classic Residence", "House and Lot", "Capricorn St, Valle Verde 3, Pasig", 27_900_000m, PropertyListingStatuses.Published),
                ("Capitol Commons Parkview 2BR", "Condominium", "Meralco Ave, Ortigas Center, Pasig", 12_100_000m, PropertyListingStatuses.Published),
                ("Magallanes Duplex Townhouse", "Townhouse", "Lapu-Lapu Ave, Makati", 17_400_000m, PropertyListingStatuses.Published),
                ("South Forbes Modern Bungalow", "Single-Family Home", "Inchican Blvd, Silang, Cavite", 13_850_000m, PropertyListingStatuses.Published),
                ("Bel-Air Boutique Retail Unit", "Commercial Space", "Jupiter St, Bel-Air, Makati", 19_500_000m, PropertyListingStatuses.Published),
                ("Uptown Ritz Garden Two-Bedroom", "Condominium", "36th St, Bonifacio Global City, Taguig", 14_100_000m, PropertyListingStatuses.Approved),
                ("Greenhills North Family Residence", "House and Lot", "Connecticut St, San Juan", 26_000_000m, PropertyListingStatuses.Approved),
                ("Toscana Courtyard Townvilla", "Townhouse", "Katipunan Ext, Quezon City", 11_900_000m, PropertyListingStatuses.Approved),
                ("Makati Cinema Square Commercial Bay", "Commercial Space", "Chino Roces Ave, Makati", 9_800_000m, PropertyListingStatuses.Approved),
                ("Vertis North Tower Studio Deluxe", "Condominium", "North Ave, Quezon City", 5_950_000m, PropertyListingStatuses.PendingReview),
                ("Filinvest City Lakeside Suite", "Condominium", "Corporate Ave, Alabang, Muntinlupa", 8_700_000m, PropertyListingStatuses.PendingReview),
                ("BGC Park Triangle Pre-Sale 1BR", "Condominium", "11th Ave, Taguig", 7_600_000m, PropertyListingStatuses.Draft),
                ("Scout Tobias Corner Residential Lot", "Single-Family Home", "Scout Tobias St, Quezon City", 21_000_000m, PropertyListingStatuses.Draft),
                ("Unverified Strip Mall Mezzanine", "Commercial Space", "Aurora Blvd, Quezon City", 8_200_000m, PropertyListingStatuses.Rejected),
                ("Taft University Garden Studio", "Condominium", "Taft Ave, Malate, Manila", 4_950_000m, PropertyListingStatuses.Unpublished)
            };

            for (var i = 0; i < propertyTemplates.Length; i++)
            {
                var (name, type, addr, price, targetStatus) = propertyTemplates[i];
                var agentIdx = i % AssignedAgentCount;
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Property, cancellationToken);

                var createdAt = effectiveUtc.AddDays(-(50 - i));
                var prop = new Property
                {
                    PropertyCode = code,
                    PropertyName = name,
                    PropertyType = type,
                    Address = addr,
                    Price = price,
                    Description = $"Managed {type.ToLowerInvariant()} listing in {Locations[i % Locations.Length]} with verified title documentation.",
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    ListingStatus = targetStatus,
                    SubmittedForReviewAt = targetStatus != PropertyListingStatuses.Draft ? createdAt.AddHours(4) : null,
                    ReviewedAt = targetStatus is PropertyListingStatuses.Approved or PropertyListingStatuses.Published or PropertyListingStatuses.Unpublished or PropertyListingStatuses.Rejected
                        ? createdAt.AddHours(8)
                        : null,
                    ReviewedByUserId = targetStatus is PropertyListingStatuses.Approved or PropertyListingStatuses.Published or PropertyListingStatuses.Unpublished or PropertyListingStatuses.Rejected
                        ? actors.AdminUserId
                        : null,
                    ReviewNotes = targetStatus is PropertyListingStatuses.Approved or PropertyListingStatuses.Published or PropertyListingStatuses.Unpublished
                        ? "Title, zoning, and pricing documentation verified."
                        : null,
                    RejectionReason = targetStatus == PropertyListingStatuses.Rejected
                        ? "Incomplete tax declaration and outdated floor-plan attachment."
                        : null,
                    PublishedAt = targetStatus == PropertyListingStatuses.Published ? createdAt.AddHours(12) : null,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                properties.Add(prop);
                tenantDb.Properties.Add(prop);

                if (targetStatus != PropertyListingStatuses.Draft)
                {
                    var workflowAction = targetStatus switch
                    {
                        PropertyListingStatuses.PendingReview => AuditActions.PropertySubmittedForReview,
                        PropertyListingStatuses.Approved => AuditActions.PropertyApproved,
                        PropertyListingStatuses.Published => AuditActions.PropertyPublished,
                        PropertyListingStatuses.Unpublished => AuditActions.PropertyUnpublished,
                        PropertyListingStatuses.Rejected => AuditActions.PropertyRejected,
                        _ => AuditActions.PropertyUpdated
                    };
                    propPendingWorkflowAudits.Add((prop, workflowAction, $"Transitioned property '{code}' to '{targetStatus}'."));
                }
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var prop in properties)
            {
                RecordAudit(adminAuditActor, new AuditLogEntry(
                    AuditActions.PropertyCreated,
                    AuditEntityTypes.Property,
                    prop.PropertyId.ToString(CultureInfo.InvariantCulture),
                    $"{prop.PropertyCode} — {prop.PropertyName}",
                    $"Created property listing '{prop.PropertyCode} — {prop.PropertyName}'.",
                    NewValues: new Dictionary<string, object?>
                    {
                        ["PropertyCode"] = prop.PropertyCode,
                        ["ListingStatus"] = PropertyListingStatuses.Draft,
                        ["Price"] = prop.Price
                    }));
            }

            foreach (var (prop, action, desc) in propPendingWorkflowAudits)
            {
                RecordAudit(adminAuditActor, new AuditLogEntry(
                    action,
                    AuditEntityTypes.Property,
                    prop.PropertyId.ToString(CultureInfo.InvariantCulture),
                    $"{prop.PropertyCode} — {prop.PropertyName}",
                    desc));
            }

            // 3. Leads (30): 20 Buyer + 10 Seller (6 per Agent: 4 Buyer + 2 Seller), created by owning Agent.
            var buyerStatuses = new[]
            {
                LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified,
                LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified,
                LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified,
                LeadStatuses.Contacted, LeadStatuses.Contacted, LeadStatuses.Contacted, LeadStatuses.Contacted,
                LeadStatuses.New, LeadStatuses.New,
                LeadStatuses.Closed,
                LeadStatuses.Lost
            };

            var sellerStatuses = new[]
            {
                LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified, LeadStatuses.Qualified,
                LeadStatuses.Contacted, LeadStatuses.Contacted, LeadStatuses.Contacted,
                LeadStatuses.New, LeadStatuses.New
            };

            var buyerLeads = new List<Lead>(20);
            var sellerLeads = new List<Lead>(10);

            for (var i = 0; i < 20; i++)
            {
                var agentIdx = i % AssignedAgentCount;
                var person = BuyerNames[i];
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Lead, cancellationToken);
                var createdAt = effectiveUtc.AddDays(-(45 - i));

                var lead = new Lead
                {
                    LeadCode = code,
                    LeadType = LeadTypes.Buyer,
                    FirstName = person.FirstName,
                    MiddleName = person.MiddleName,
                    LastName = person.LastName,
                    Email = $"buyer.{i + 1:D2}{LeadEmailDomainSuffix}",
                    PhoneNumber = $"+63-917-550-{1001 + i:D4}",
                    Status = buyerStatuses[i],
                    Source = LeadSources[i % LeadSources.Length],
                    Notes = $"Prospective buyer looking for {PropertyTypes[i % PropertyTypes.Length]} in {Locations[i % Locations.Length]}.",
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    AssignedAt = createdAt,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                buyerLeads.Add(lead);
                tenantDb.Leads.Add(lead);
            }

            for (var i = 0; i < 10; i++)
            {
                var agentIdx = i % AssignedAgentCount;
                var person = SellerNames[i];
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Lead, cancellationToken);
                var createdAt = effectiveUtc.AddDays(-(44 - i));

                var lead = new Lead
                {
                    LeadCode = code,
                    LeadType = LeadTypes.Seller,
                    FirstName = person.FirstName,
                    MiddleName = person.MiddleName,
                    LastName = person.LastName,
                    Email = $"seller.{i + 1:D2}{LeadEmailDomainSuffix}",
                    PhoneNumber = $"+63-918-660-{2001 + i:D4}",
                    Status = sellerStatuses[i],
                    Source = LeadSources[(i + 2) % LeadSources.Length],
                    Notes = $"Property owner exploring exclusive listing representation in {Locations[(i + 1) % Locations.Length]}.",
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    AssignedAt = createdAt,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                sellerLeads.Add(lead);
                tenantDb.Leads.Add(lead);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);

            foreach (var lead in buyerLeads.Concat(sellerLeads))
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.LeadCreated,
                    AuditEntityTypes.Lead,
                    lead.LeadId.ToString(CultureInfo.InvariantCulture),
                    $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                    $"Created {lead.LeadType} lead '{lead.LeadCode}'.",
                    NewValues: new Dictionary<string, object?>
                    {
                        ["LeadCode"] = lead.LeadCode,
                        ["LeadType"] = lead.LeadType,
                        ["Status"] = lead.Status
                    }));
            }

            // 4. Customers (14): Convert 10 Qualified Buyer leads (0..9) + 4 Qualified Seller leads (0..3) via LeadConversionRules.
            var buyerCustomers = new List<Customer>(10);
            var sellerCustomers = new List<Customer>(4);

            for (var i = 0; i < 10; i++)
            {
                var lead = buyerLeads[i];
                var customer = await ConvertLeadToCustomerAsync(
                    tenantDb, companyId, lead, actors, agentAccessors, agentAuditActors, RecordAudit, effectiveUtc.AddDays(-(35 - i)), cancellationToken);
                buyerCustomers.Add(customer);
            }

            for (var i = 0; i < 4; i++)
            {
                var lead = sellerLeads[i];
                var customer = await ConvertLeadToCustomerAsync(
                    tenantDb, companyId, lead, actors, agentAccessors, agentAuditActors, RecordAudit, effectiveUtc.AddDays(-(32 - i)), cancellationToken);
                sellerCustomers.Add(customer);
            }

            // 5. BuyerInquiries (24): across active Buyer leads linked to Published/Approved properties (+ 4 general criteria).
            var inquiries = new List<BuyerInquiry>(24);
            for (var i = 0; i < 24; i++)
            {
                var lead = buyerLeads[i % 18]; // active non-Closed/non-Lost buyer leads
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var linkedProperty = i < 20 ? properties[i % 19] : null;
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.BuyerInquiry, cancellationToken);
                var createdAt = effectiveUtc.AddDays(-(30 - i));

                var inquiry = new BuyerInquiry
                {
                    InquiryCode = code,
                    LeadId = lead.LeadId,
                    PropertyId = linkedProperty?.PropertyId,
                    PreferredPropertyType = linkedProperty?.PropertyType ?? PropertyTypes[i % PropertyTypes.Length],
                    PreferredLocation = Locations[i % Locations.Length],
                    MinBudget = 5_000_000m + (i % 5) * 1_500_000m,
                    MaxBudget = 12_000_000m + (i % 6) * 3_000_000m,
                    Message = linkedProperty is not null
                        ? $"Requested floor plan, association dues, and viewing availability for {linkedProperty.PropertyName}."
                        : $"Looking for move-in ready options in {Locations[i % Locations.Length]} with parking.",
                    InquiryDate = createdAt,
                    CreatedAt = createdAt
                };

                inquiries.Add(inquiry);
                tenantDb.BuyerInquiries.Add(inquiry);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var inquiry in inquiries)
            {
                var lead = buyerLeads.First(l => l.LeadId == inquiry.LeadId);
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.BuyerInquiryCreated,
                    AuditEntityTypes.BuyerInquiry,
                    inquiry.BuyerInquiryId.ToString(CultureInfo.InvariantCulture),
                    inquiry.InquiryCode,
                    $"Recorded buyer inquiry '{inquiry.InquiryCode}' for lead '{lead.LeadCode}'."));
            }

            // 6. PropertySubmissions (15): 6 Accepted (paired with Published Properties 8..13), 6 Pending, 3 Rejected.
            var submissions = new List<PropertySubmission>(15);
            var submissionAuditList = new List<(PropertySubmission Sub, int AgentIdx)>();

            for (var i = 0; i < 15; i++)
            {
                var lead = sellerLeads[i % 10];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.PropertySubmission, cancellationToken);
                var createdAt = effectiveUtc.AddDays(-(34 - i));

                string status;
                string propName;
                string propType;
                string addr;
                decimal askingPrice;

                if (i < 6)
                {
                    status = PropertySubmissionStatuses.Accepted;
                    var matchingListing = properties[8 + i];
                    propName = matchingListing.PropertyName;
                    propType = matchingListing.PropertyType;
                    addr = matchingListing.Address;
                    askingPrice = matchingListing.Price;
                }
                else
                {
                    status = i < 12 ? PropertySubmissionStatuses.Pending : PropertySubmissionStatuses.Rejected;
                    propName = i < 12
                        ? $"Seller Submitted Residence #{i - 5}"
                        : $"Unlisted Parcel Proposal #{i - 11}";
                    propType = PropertyTypes[i % PropertyTypes.Length];
                    addr = $"{100 + i * 12} {Locations[i % Locations.Length]}";
                    askingPrice = 8_500_000m + i * 750_000m;
                }

                var submission = new PropertySubmission
                {
                    SubmissionCode = code,
                    LeadId = lead.LeadId,
                    PropertyName = propName,
                    PropertyType = propType,
                    Address = addr,
                    AskingPrice = askingPrice,
                    Description = status == PropertySubmissionStatuses.Accepted
                        ? "Complete ownership dossier verified and onboarded as a company listing."
                        : status == PropertySubmissionStatuses.Pending
                            ? "Pending initial comparative market analysis and title verification."
                            : "Declined due to unresolved encumbrance documentation.",
                    Status = status,
                    SubmittedAt = createdAt,
                    CreatedAt = createdAt
                };

                submissions.Add(submission);
                tenantDb.PropertySubmissions.Add(submission);
                submissionAuditList.Add((submission, agentIdx));
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var (sub, agentIdx) in submissionAuditList)
            {
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.PropertySubmissionCreated,
                    AuditEntityTypes.PropertySubmission,
                    sub.PropertySubmissionId.ToString(CultureInfo.InvariantCulture),
                    $"{sub.SubmissionCode} — {sub.PropertyName}",
                    $"Submitted property '{sub.SubmissionCode} — {sub.PropertyName}'."));

                if (sub.Status != PropertySubmissionStatuses.Pending)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        AuditActions.PropertySubmissionStatusChanged,
                        AuditEntityTypes.PropertySubmission,
                        sub.PropertySubmissionId.ToString(CultureInfo.InvariantCulture),
                        $"{sub.SubmissionCode} — {sub.PropertyName}",
                        $"Updated submission '{sub.SubmissionCode}' status to '{sub.Status}'."));
                }
            }

            // 7. CustomerInteractions (30): across Buyer and Seller leads (including converted Customers' originating leads).
            var allLeads = buyerLeads.Concat(sellerLeads).ToList();
            var interactions = new List<CustomerInteraction>(30);
            for (var i = 0; i < 30; i++)
            {
                var lead = allLeads[i];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var interactionType = InteractionTypes.All[i % InteractionTypes.All.Length];
                var when = effectiveUtc.AddDays(-(28 - (i % 25)));

                var interaction = new CustomerInteraction
                {
                    LeadId = lead.LeadId,
                    InteractionType = interactionType,
                    InteractionDate = when,
                    Subject = $"{interactionType} consultation with {lead.FirstName} {lead.LastName}",
                    Notes = $"Discussed timeline, financing readiness, and next milestones for lead {lead.LeadCode}.",
                    Outcome = i % 3 == 0 ? "Confirmed next appointment" : "Sent updated brochure & pricing sheet",
                    RecordedByUserId = actors.AssignedAgents[agentIdx].UserId,
                    CreatedAt = when
                };

                interactions.Add(interaction);
                tenantDb.CustomerInteractions.Add(interaction);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var interaction in interactions)
            {
                var lead = allLeads.First(l => l.LeadId == interaction.LeadId);
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.CustomerInteractionCreated,
                    AuditEntityTypes.CustomerInteraction,
                    interaction.CustomerInteractionId.ToString(CultureInfo.InvariantCulture),
                    interaction.Subject ?? interaction.InteractionType,
                    $"Logged {interaction.InteractionType} interaction for lead '{lead.LeadCode}'."));
            }

            // 8. FollowUpActivities (25): 12 Pending, 10 Completed, 3 Cancelled.
            var followUps = new List<FollowUpActivity>(25);
            for (var i = 0; i < 25; i++)
            {
                var lead = allLeads[i % allLeads.Count];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var createdAt = effectiveUtc.AddDays(-(22 - (i % 18)));
                var status = i < 12
                    ? FollowUpStatuses.Pending
                    : i < 22
                        ? FollowUpStatuses.Completed
                        : FollowUpStatuses.Cancelled;

                var followUp = new FollowUpActivity
                {
                    LeadId = lead.LeadId,
                    Title = status == FollowUpStatuses.Pending
                        ? $"Schedule follow-up review with {lead.FirstName} {lead.LastName}"
                        : status == FollowUpStatuses.Completed
                            ? $"Completed document verification with {lead.FirstName} {lead.LastName}"
                            : $"Cancelled duplicate call task for {lead.LeadCode}",
                    Description = $"Follow-up action item tracked under {lead.LeadType} workflow for {lead.LeadCode}.",
                    DueDate = status == FollowUpStatuses.Pending
                        ? effectiveUtc.AddDays(2 + i)
                        : effectiveUtc.AddDays(-(2 + (i % 10))),
                    Status = status,
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    CompletedAt = status == FollowUpStatuses.Completed ? effectiveUtc.AddDays(-(1 + (i % 8))) : null,
                    CreatedAt = createdAt
                };

                followUps.Add(followUp);
                tenantDb.FollowUpActivities.Add(followUp);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var followUp in followUps)
            {
                var lead = allLeads.First(l => l.LeadId == followUp.LeadId);
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.FollowUpCreated,
                    AuditEntityTypes.FollowUpActivity,
                    followUp.FollowUpActivityId.ToString(CultureInfo.InvariantCulture),
                    followUp.Title,
                    $"Created follow-up '{followUp.Title}' for lead '{lead.LeadCode}'."));

                if (followUp.Status != FollowUpStatuses.Pending)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        AuditActions.FollowUpStatusChanged,
                        AuditEntityTypes.FollowUpActivity,
                        followUp.FollowUpActivityId.ToString(CultureInfo.InvariantCulture),
                        followUp.Title,
                        $"Updated follow-up '{followUp.Title}' to '{followUp.Status}'."));
                }
            }

            // 9. ViewingAppointments (20): 6 Scheduled, 4 Confirmed, 6 Completed, 2 Cancelled, 2 NoShow.
            // Determine conflict-free future window beyond any existing active appointments for the 5 Agents.
            var selectedAgentIds = actors.AssignedAgents.Select(a => a.UserId).ToHashSet(StringComparer.Ordinal);
            var latestExistingActiveEnd = await tenantDb.ViewingAppointments
                .AsNoTracking()
                .Where(va =>
                    (va.Status == ViewingAppointmentStatuses.Scheduled ||
                     va.Status == ViewingAppointmentStatuses.Confirmed) &&
                    selectedAgentIds.Contains(va.AssignedAgentUserId))
                .Select(va => (DateTime?)va.ScheduledEndAt)
                .MaxAsync(cancellationToken);

            var futureAnchor = effectiveUtc.Date.AddDays(14);
            if (latestExistingActiveEnd.HasValue && latestExistingActiveEnd.Value.Date.AddDays(3) > futureAnchor)
            {
                futureAnchor = latestExistingActiveEnd.Value.Date.AddDays(3);
            }

            var appointments = new List<ViewingAppointment>(20);
            for (var i = 0; i < 20; i++)
            {
                var lead = buyerLeads[i % 16];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var prop = properties[i % 19]; // Published or Approved
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.ViewingAppointment, cancellationToken);

                string status = i switch
                {
                    < 6 => ViewingAppointmentStatuses.Scheduled,
                    < 10 => ViewingAppointmentStatuses.Confirmed,
                    < 16 => ViewingAppointmentStatuses.Completed,
                    < 18 => ViewingAppointmentStatuses.Cancelled,
                    _ => ViewingAppointmentStatuses.NoShow
                };

                DateTime startAt = status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed
                    ? futureAnchor.AddDays(i / 5).AddHours(9 + (i % 5) * 2) // distinct non-overlapping hours
                    : effectiveUtc.Date.AddDays(-(20 - i)).AddHours(10);

                DateTime endAt = startAt.AddHours(1);
                var createdAt = status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed
                    ? effectiveUtc.AddDays(-(5 - (i % 4)))
                    : startAt.AddDays(-2);

                var appt = new ViewingAppointment
                {
                    AppointmentCode = code,
                    PropertyId = prop.PropertyId,
                    LeadId = lead.LeadId,
                    AssignedAgentUserId = actors.AssignedAgents[agentIdx].UserId,
                    ScheduledStartAt = startAt,
                    ScheduledEndAt = endAt,
                    Status = status,
                    Notes = $"Private property tour of {prop.PropertyName} for {lead.FirstName} {lead.LastName}.",
                    OutcomeNotes = status == ViewingAppointmentStatuses.Completed
                        ? "Buyer toured unit and common amenities; requested formal quotation."
                        : null,
                    CancellationReason = status == ViewingAppointmentStatuses.Cancelled
                        ? "Client rescheduled due to travel conflict."
                        : null,
                    CompletedAt = status == ViewingAppointmentStatuses.Completed ? endAt : null,
                    CancelledAt = status == ViewingAppointmentStatuses.Cancelled ? startAt.AddHours(-6) : null,
                    CreatedAt = createdAt,
                    UpdatedAt = status == ViewingAppointmentStatuses.Scheduled ? null : createdAt.AddHours(6)
                };

                appointments.Add(appt);
                tenantDb.ViewingAppointments.Add(appt);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var appt in appointments)
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, appt.AssignedAgentUserId);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.AppointmentScheduled,
                    AuditEntityTypes.ViewingAppointment,
                    appt.ViewingAppointmentId.ToString(CultureInfo.InvariantCulture),
                    appt.AppointmentCode,
                    $"Scheduled viewing appointment '{appt.AppointmentCode}'."));

                var statusAudit = appt.Status switch
                {
                    ViewingAppointmentStatuses.Confirmed => AuditActions.AppointmentConfirmed,
                    ViewingAppointmentStatuses.Completed => AuditActions.AppointmentCompleted,
                    ViewingAppointmentStatuses.Cancelled => AuditActions.AppointmentCancelled,
                    ViewingAppointmentStatuses.NoShow => AuditActions.AppointmentNoShow,
                    _ => null
                };

                if (statusAudit is not null)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        statusAudit,
                        AuditEntityTypes.ViewingAppointment,
                        appt.ViewingAppointmentId.ToString(CultureInfo.InvariantCulture),
                        appt.AppointmentCode,
                        $"Updated appointment '{appt.AppointmentCode}' status to '{appt.Status}'."));
                }
            }

            // 10. SalesOpportunities (18): 8 Won (Properties 0..7 + BuyerCustomers 0..7),
            //     7 Open (Prospecting, Qualified, Viewing, 3 Negotiation, OnHold on Properties 8..14),
            //     2 Lost (Properties 15..16), 1 Cancelled (Property 17).
            var wonOfferAmounts = new[]
            {
                6_700_000m, 9_200_000m, 24_000_000m, 15_900_000m,
                14_500_000m, 11_500_000m, 18_000_000m, 30_500_000m
            };

            var openStages = new[]
            {
                SalesOpportunityStages.Negotiation,
                SalesOpportunityStages.Negotiation,
                SalesOpportunityStages.Negotiation,
                SalesOpportunityStages.Viewing,
                SalesOpportunityStages.OnHold,
                SalesOpportunityStages.Qualified,
                SalesOpportunityStages.Prospecting
            };

            var opportunities = new List<SalesOpportunity>(18);
            for (var i = 0; i < 18; i++)
            {
                var prop = properties[i];
                var lead = i < 8 ? buyerLeads[i] : buyerLeads[8 + (i - 8) % 8];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var code = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.SalesOpportunity, cancellationToken);
                var createdAt = effectiveUtc.AddDays(-(30 - i));

                string stage;
                decimal? closedAmount = null;
                DateTime? closedAt = null;
                string? lossReason = null;
                string? outcomeNotes = null;
                string? cancelReason = null;
                DateTime? cancelledAt = null;

                if (i < 8)
                {
                    stage = SalesOpportunityStages.Won;
                    closedAmount = wonOfferAmounts[i];
                    closedAt = effectiveUtc.AddDays(-(18 - i * 2)); // strictly in the past (between 18 and 4 days ago)
                    outcomeNotes = "Reservation and formal offer acceptance completed.";
                }
                else if (i < 15)
                {
                    stage = openStages[i - 8];
                }
                else if (i < 17)
                {
                    stage = SalesOpportunityStages.Lost;
                    closedAt = effectiveUtc.AddDays(-(6 + (i - 15)));
                    lossReason = i == 15
                        ? "Buyer opted for a larger unit closer to workplace."
                        : "Bank mortgage pre-approval fell short of asking price.";
                    outcomeNotes = "Closed without transaction; buyer remains on newsletter.";
                }
                else
                {
                    stage = SalesOpportunityStages.Cancelled;
                    cancelledAt = effectiveUtc.AddDays(-5);
                    cancelReason = "Buyer relocated abroad prior to offer submission.";
                }

                var opp = new SalesOpportunity
                {
                    OpportunityCode = code,
                    Title = $"{prop.PropertyName} — {lead.FirstName} {lead.LastName}",
                    LeadId = lead.LeadId,
                    PropertyId = prop.PropertyId,
                    AssignedAgentUserId = lead.AssignedAgentUserId!,
                    AssignedAt = createdAt,
                    Stage = stage,
                    StageChangedAt = closedAt ?? cancelledAt ?? createdAt.AddDays(2),
                    EstimatedValue = prop.Price,
                    ExpectedCloseDate = utcToday.AddDays(15 + i),
                    Notes = $"Active deal pipeline tracking for {prop.PropertyCode} and buyer {lead.LeadCode}.",
                    ClosedAmount = closedAmount,
                    ClosedAt = closedAt,
                    LossReason = lossReason,
                    OutcomeNotes = outcomeNotes,
                    CancellationReason = cancelReason,
                    CancelledAt = cancelledAt,
                    IsActive = true,
                    CreatedAt = createdAt
                };

                opportunities.Add(opp);
                tenantDb.SalesOpportunities.Add(opp);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var opp in opportunities)
            {
                var agentIdx = FindAgentIndex(actors.AssignedAgents, opp.AssignedAgentUserId);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.SalesOpportunityCreated,
                    AuditEntityTypes.SalesOpportunity,
                    opp.SalesOpportunityId.ToString(CultureInfo.InvariantCulture),
                    $"{opp.OpportunityCode} — {opp.Title}",
                    $"Created sales opportunity '{opp.OpportunityCode}'."));

                if (opp.Stage == SalesOpportunityStages.Lost)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        AuditActions.SalesOpportunityMarkedLost,
                        AuditEntityTypes.SalesOpportunity,
                        opp.SalesOpportunityId.ToString(CultureInfo.InvariantCulture),
                        $"{opp.OpportunityCode} — {opp.Title}",
                        $"Marked opportunity '{opp.OpportunityCode}' as Lost."));
                }
                else if (opp.Stage == SalesOpportunityStages.Cancelled)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        AuditActions.SalesOpportunityCancelled,
                        AuditEntityTypes.SalesOpportunity,
                        opp.SalesOpportunityId.ToString(CultureInfo.InvariantCulture),
                        $"{opp.OpportunityCode} — {opp.Title}",
                        $"Cancelled opportunity '{opp.OpportunityCode}'."));
                }
            }

            // 11. Offers (22):
            //     - 8 Accepted (1 per Won opportunity 0..7)
            //     - 4 Submitted (1 each on Open opportunities 8..11)
            //     - 4 Draft (on Open opportunities 12..14 and 8)
            //     - 3 Rejected (prior offers on Open opportunities 9..10 and Lost opportunity 15)
            //     - 2 Withdrawn (on Open opportunity 12 and Cancelled opportunity 17)
            //     - 1 Expired (on Lost opportunity 16)
            var offers = new List<Offer>(22);
            var acceptedOffers = new List<Offer>(8);

            for (var i = 0; i < 8; i++)
            {
                var opp = opportunities[i];
                var closedUtc = opp.ClosedAt!.Value;
                var submittedAt = closedUtc.AddDays(-2);
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, wonOfferAmounts[i], OfferStatuses.Accepted,
                    FinancingTypes[i % FinancingTypes.Length],
                    DateOnly.FromDateTime(closedUtc.AddDays(5)),
                    DateOnly.FromDateTime(closedUtc.AddDays(30)),
                    submittedAt, closedUtc, null,
                    "Buyer offer accepted with standard reservation and closing schedule.",
                    "Accepted by seller with agreed closing terms.", null,
                    opp.CreatedAt.AddDays(1), cancellationToken);
                offers.Add(offer);
                acceptedOffers.Add(offer);
            }

            // 4 Submitted on distinct open opportunities 8..11
            for (var i = 0; i < 4; i++)
            {
                var opp = opportunities[8 + i];
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, decimal.Round(opp.EstimatedValue!.Value * 0.96m, 2),
                    OfferStatuses.Submitted, FinancingTypes[(i + 1) % FinancingTypes.Length],
                    utcToday.AddDays(14 + i), utcToday.AddDays(45 + i),
                    effectiveUtc.AddDays(-(3 - i % 2)), null, null,
                    "Formal written offer submitted awaiting seller counter-signature.", null, null,
                    effectiveUtc.AddDays(-4), cancellationToken);
                offers.Add(offer);
            }

            // 4 Draft offers
            for (var i = 0; i < 4; i++)
            {
                var opp = opportunities[i < 3 ? 12 + i : 8];
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, decimal.Round(opp.EstimatedValue!.Value * 0.94m, 2),
                    OfferStatuses.Draft, FinancingTypes[i % FinancingTypes.Length],
                    utcToday.AddDays(21), utcToday.AddDays(50),
                    null, null, null,
                    "Draft offer worksheet prepared for buyer review.", null, null,
                    effectiveUtc.AddDays(-2), cancellationToken);
                offers.Add(offer);
            }

            // 3 Rejected offers
            foreach (var oppIdx in new[] { 9, 10, 15 })
            {
                var opp = opportunities[oppIdx];
                var submittedAt = opp.CreatedAt.AddDays(1);
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, decimal.Round(opp.EstimatedValue!.Value * 0.88m, 2),
                    OfferStatuses.Rejected, "Cash",
                    DateOnly.FromDateTime(submittedAt.AddDays(7)), DateOnly.FromDateTime(submittedAt.AddDays(25)),
                    submittedAt, submittedAt.AddDays(2), null,
                    "Initial discounted cash offer.",
                    "Seller countered for higher net price.", null,
                    submittedAt, cancellationToken);
                offers.Add(offer);
            }

            // 2 Withdrawn offers
            foreach (var oppIdx in new[] { 12, 17 })
            {
                var opp = opportunities[oppIdx];
                var baseTime = opp.CreatedAt.AddDays(1);
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, decimal.Round(opp.EstimatedValue!.Value * 0.95m, 2),
                    OfferStatuses.Withdrawn, "Bank Financing",
                    DateOnly.FromDateTime(baseTime.AddDays(10)), DateOnly.FromDateTime(baseTime.AddDays(30)),
                    baseTime, null, baseTime.AddDays(1),
                    "Conditional financing offer.",
                    null, "Client adjusted financing structure.",
                    baseTime, cancellationToken);
                offers.Add(offer);
            }

            // 1 Expired offer
            {
                var opp = opportunities[16];
                var baseTime = opp.CreatedAt.AddDays(1);
                var offer = await CreateOfferAsync(
                    tenantDb, companyId, opp, decimal.Round(opp.EstimatedValue!.Value * 0.92m, 2),
                    OfferStatuses.Expired, "In-House Financing",
                    DateOnly.FromDateTime(baseTime.AddDays(3)), DateOnly.FromDateTime(baseTime.AddDays(20)),
                    baseTime, null, null,
                    "Time-bound offer lapsed after validity period.", null, null,
                    baseTime, cancellationToken);
                offers.Add(offer);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var offer in offers)
            {
                var opp = opportunities.First(o => o.SalesOpportunityId == offer.SalesOpportunityId);
                var agentIdx = FindAgentIndex(actors.AssignedAgents, opp.AssignedAgentUserId);
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.OfferCreated,
                    AuditEntityTypes.Offer,
                    offer.OfferId.ToString(CultureInfo.InvariantCulture),
                    offer.OfferCode,
                    $"Created offer '{offer.OfferCode}' on opportunity '{opp.OpportunityCode}'."));

                var offerStatusAudit = offer.Status switch
                {
                    OfferStatuses.Submitted => AuditActions.OfferSubmitted,
                    OfferStatuses.Accepted => AuditActions.OfferAccepted,
                    OfferStatuses.Rejected => AuditActions.OfferRejected,
                    OfferStatuses.Withdrawn => AuditActions.OfferWithdrawn,
                    OfferStatuses.Expired => AuditActions.OfferExpired,
                    _ => null
                };

                if (offerStatusAudit is not null)
                {
                    RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                        offerStatusAudit,
                        AuditEntityTypes.Offer,
                        offer.OfferId.ToString(CultureInfo.InvariantCulture),
                        offer.OfferCode,
                        $"Updated offer '{offer.OfferCode}' status to '{offer.Status}'."));
                }
            }

            // 12. CustomerPayments (16): across the 8 Won deals.
            //     Deals 0..3: Paid in Full (9 completed payments: [2, 2, 3, 2])
            //     Deals 4..6: Partially Paid (5 completed payments: [2, 2, 1])
            //     Deal  7   : 1 Completed + 1 Admin-Reversed (Refunded) = 2 payments
            //     Total     = 16 payments.
            var paymentPlan = new List<(int DealIdx, decimal Amount, string Type, string Method, bool Reverse)>
            {
                // Deal 0: OfferAmount = 6,700,000 -> Full (1,000,000 + 5,700,000)
                (0, 1_000_000m, CustomerPaymentTypes.ReservationFee, CustomerPaymentMethods.BankTransfer, false),
                (0, 5_700_000m, CustomerPaymentTypes.FullPayment, CustomerPaymentMethods.Check, false),
                // Deal 1: OfferAmount = 9,200,000 -> Full (500,000 + 8,700,000)
                (1, 500_000m, CustomerPaymentTypes.ReservationFee, CustomerPaymentMethods.BankTransfer, false),
                (1, 8_700_000m, CustomerPaymentTypes.FinancingDisbursement, CustomerPaymentMethods.BankTransfer, false),
                // Deal 2: OfferAmount = 24,000,000 -> Full (1,000,000 + 4,000,000 + 19,000,000)
                (2, 1_000_000m, CustomerPaymentTypes.EarnestMoney, CustomerPaymentMethods.Check, false),
                (2, 4_000_000m, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.BankTransfer, false),
                (2, 19_000_000m, CustomerPaymentTypes.ClosingBalance, CustomerPaymentMethods.BankTransfer, false),
                // Deal 3: OfferAmount = 15,900,000 -> Full (1,900,000 + 14,000,000)
                (3, 1_900_000m, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.OnlinePayment, false),
                (3, 14_000_000m, CustomerPaymentTypes.FullPayment, CustomerPaymentMethods.BankTransfer, false),
                // Deal 4: OfferAmount = 14,500,000 -> Partial (500,000 + 2,500,000)
                (4, 500_000m, CustomerPaymentTypes.ReservationFee, CustomerPaymentMethods.Cash, false),
                (4, 2_500_000m, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.BankTransfer, false),
                // Deal 5: OfferAmount = 11,500,000 -> Partial (500,000 + 1,500,000)
                (5, 500_000m, CustomerPaymentTypes.EarnestMoney, CustomerPaymentMethods.CreditCard, false),
                (5, 1_500_000m, CustomerPaymentTypes.Installment, CustomerPaymentMethods.BankTransfer, false),
                // Deal 6: OfferAmount = 18,000,000 -> Partial (3,600,000)
                (6, 3_600_000m, CustomerPaymentTypes.DownPayment, CustomerPaymentMethods.BankTransfer, false),
                // Deal 7: OfferAmount = 30,500,000 -> Partial + 1 Refunded duplicate reservation check
                (7, 1_000_000m, CustomerPaymentTypes.ReservationFee, CustomerPaymentMethods.BankTransfer, false),
                (7, 500_000m, CustomerPaymentTypes.ReservationFee, CustomerPaymentMethods.Check, true)
            };

            var completedPerDeal = new decimal[8];
            var createdPayments = new List<(CustomerPayment Payment, bool Reverse, int AgentIdx)>(paymentPlan.Count);

            for (var i = 0; i < paymentPlan.Count; i++)
            {
                var (dealIdx, amount, payType, payMethod, reverse) = paymentPlan[i];
                var opp = opportunities[dealIdx];
                var offer = acceptedOffers[dealIdx];
                var customer = buyerCustomers[dealIdx];
                var lead = buyerLeads[dealIdx];
                var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
                var recorderAccessor = agentAccessors[agentIdx];

                var payDate = DateOnly.FromDateTime(opp.ClosedAt!.Value.AddDays(i % 3));
                if (payDate > utcToday)
                {
                    payDate = utcToday;
                }

                var idempotencyKey = $"{PaymentIdempotencyPrefix}{i + 1:D2}";
                var refNumber = $"REF-SEEDV1-{i + 1:D4}";

                var (validatedInput, validationErrors) = CustomerPaymentRules.ValidateRecordInput(
                    customer.CustomerId,
                    opp.SalesOpportunityId,
                    offer.OfferId,
                    amount,
                    payDate,
                    payType,
                    payMethod,
                    refNumber,
                    idempotencyKey,
                    reverse ? "Duplicate reservation deposit check queued for refund." : "Verified deal payment installment.",
                    utcToday: utcToday);

                if (validationErrors.Count > 0 || validatedInput is null)
                {
                    throw new InvalidOperationException(
                        $"CustomerPayment validation failed for index {i}: {string.Join("; ", validationErrors.Values)}");
                }

                var decision = CustomerPaymentRules.EvaluateRecordingEligibility(
                    recorderAccessor,
                    companyId,
                    customer,
                    lead,
                    opp,
                    lead,
                    opportunityLeadHasCustomer: true,
                    offer,
                    completedPerDeal[dealIdx],
                    validatedInput.Amount);

                if (!decision.IsAllowed)
                {
                    throw new InvalidOperationException($"CustomerPayment eligibility failed: {decision.ErrorMessage}");
                }

                var paymentCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Payment, cancellationToken);

                var payment = CustomerPaymentRules.CreatePayment(
                    validatedInput,
                    paymentCode,
                    lead.AssignedAgentUserId!,
                    recorderAccessor.UserId!,
                    opp.ClosedAt.Value.AddHours(2 + i));

                if (!reverse)
                {
                    completedPerDeal[dealIdx] += payment.Amount;
                }
                else
                {
                    var reversalDecision = CustomerPaymentRules.EvaluateReversal(
                        adminAccessor,
                        companyId,
                        payment,
                        CustomerPaymentStatuses.Refunded,
                        "Duplicate reservation check refunded after wire clearance.");

                    if (!reversalDecision.IsAllowed)
                    {
                        throw new InvalidOperationException($"CustomerPayment reversal failed: {reversalDecision.ErrorMessage}");
                    }

                    payment.Status = CustomerPaymentStatuses.Refunded;
                    payment.ReversedByUserId = actors.AdminUserId;
                    payment.ReversedAt = opp.ClosedAt.Value.AddDays(1);
                    payment.StatusReason = "Duplicate reservation check refunded after wire clearance.";
                    payment.UpdatedAt = payment.ReversedAt;
                }

                tenantDb.CustomerPayments.Add(payment);
                createdPayments.Add((payment, reverse, agentIdx));
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var (payment, reversed, agentIdx) in createdPayments)
            {
                RecordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
                    AuditActions.PaymentRecorded,
                    AuditEntityTypes.Payment,
                    payment.CustomerPaymentId.ToString(CultureInfo.InvariantCulture),
                    payment.PaymentCode,
                    $"Recorded {payment.PaymentType} payment '{payment.PaymentCode}' ({payment.Amount:N2})."));

                if (reversed)
                {
                    RecordAudit(adminAuditActor, new AuditLogEntry(
                        AuditActions.PaymentRefunded,
                        AuditEntityTypes.Payment,
                        payment.CustomerPaymentId.ToString(CultureInfo.InvariantCulture),
                        payment.PaymentCode,
                        $"Refunded payment '{payment.PaymentCode}': {payment.StatusReason}"));
                }
            }

            // 13. AgentCommissions (8): 1 per Won opportunity (0..2 Paid, 3..4 Approved, 5..6 Pending, 7 Cancelled).
            var createdCommissions = new List<AgentCommission>(8);
            for (var i = 0; i < 8; i++)
            {
                var opp = opportunities[i];
                var offer = acceptedOffers[i];

                EnsureAllowed(CommissionWorkflowRules.AuthorizeAdminOnly(adminAccessor, companyId), "Commission.Create");
                var eligibility = CommissionWorkflowRules.EvaluateDealEligibility(
                    opp, offer, activeRuleForCommissions, hasActiveExistingCommission: false);
                if (!eligibility.IsAllowed)
                {
                    throw new InvalidOperationException($"Commission eligibility failed: {eligibility.ErrorMessage}");
                }

                var commCode = await _codeGenerator.GenerateNextCodeAsync(
                    tenantDb, companyId, RecordCodePrefixes.Commission, cancellationToken);

                var basisAmount = offer.OfferAmount;
                var commissionAmount = CommissionWorkflowRules.CalculatePercentageCommission(
                    basisAmount, activeRuleForCommissions.RatePercent);
                var earnedDate = CommissionWorkflowRules.DeriveEarnedDate(opp.ClosedAt!.Value);
                var createdAt = opp.ClosedAt.Value.AddHours(6);

                var commission = new AgentCommission
                {
                    CommissionCode = commCode,
                    SalesOpportunityId = opp.SalesOpportunityId,
                    OfferId = offer.OfferId,
                    CommissionRuleId = activeRuleForCommissions.CommissionRuleId,
                    CreditedAgentUserId = opp.AssignedAgentUserId,
                    AppliedRuleCode = activeRuleForCommissions.RuleCode,
                    AppliedRuleName = activeRuleForCommissions.Name,
                    AppliedCalculationType = activeRuleForCommissions.CalculationType,
                    AppliedRatePercent = activeRuleForCommissions.RatePercent,
                    BasisAmount = basisAmount,
                    CommissionAmount = commissionAmount,
                    Status = AgentCommissionStatuses.Pending,
                    EarnedDate = earnedDate,
                    IdempotencyKey = $"{CommissionIdempotencyPrefix}{i + 1:D2}",
                    Notes = $"Commission computed under active rule '{activeRuleForCommissions.RuleCode}' ({activeRuleForCommissions.RatePercent:0.##}%).",
                    CreatedByUserId = actors.AdminUserId,
                    CreatedAt = createdAt
                };

                if (i < 5)
                {
                    var approveDecision = CommissionWorkflowRules.EvaluateApprove(commission);
                    if (!approveDecision.IsAllowed)
                    {
                        throw new InvalidOperationException($"Commission approve failed: {approveDecision.ErrorMessage}");
                    }

                    commission.Status = AgentCommissionStatuses.Approved;
                    commission.ApprovedByUserId = actors.AdminUserId;
                    commission.ApprovedAt = createdAt.AddDays(1);
                    commission.UpdatedAt = commission.ApprovedAt;
                }

                if (i < 3)
                {
                    var payoutDate = earnedDate.AddDays(2);
                    if (payoutDate > utcToday)
                    {
                        payoutDate = utcToday;
                    }

                    var payoutMethod = CommissionPayoutMethods.All[i % CommissionPayoutMethods.All.Length];
                    var (paidInput, paidErrors, paidConflict) = CommissionWorkflowRules.EvaluateMarkPaid(
                        commission,
                        payoutDate,
                        payoutMethod,
                        $"PAYOUT-SEEDV1-{i + 1:D3}",
                        utcToday: utcToday);

                    if (paidConflict is not null || paidErrors.Count > 0 || paidInput is null)
                    {
                        throw new InvalidOperationException("Commission mark-paid validation failed.");
                    }

                    commission.Status = AgentCommissionStatuses.Paid;
                    commission.PaidByUserId = actors.AdminUserId;
                    commission.PaidAt = createdAt.AddDays(2);
                    commission.PayoutDate = paidInput.PayoutDate;
                    commission.PayoutMethod = paidInput.PayoutMethod;
                    commission.PayoutReference = paidInput.PayoutReference;
                    commission.UpdatedAt = commission.PaidAt;
                }
                else if (i == 7)
                {
                    var (reason, cancelError) = CommissionWorkflowRules.EvaluateCancel(
                        commission,
                        "Re-scoped payout terms pending updated broker split addendum.");
                    if (cancelError is not null || reason is null)
                    {
                        throw new InvalidOperationException($"Commission cancellation failed: {cancelError?.ErrorMessage}");
                    }

                    commission.Status = AgentCommissionStatuses.Cancelled;
                    commission.CancelledByUserId = actors.AdminUserId;
                    commission.CancelledAt = createdAt.AddDays(1);
                    commission.CancellationReason = reason;
                    commission.UpdatedAt = commission.CancelledAt;
                }

                tenantDb.AgentCommissions.Add(commission);
                createdCommissions.Add(commission);
            }

            await tenantDb.SaveChangesAsync(cancellationToken);
            foreach (var comm in createdCommissions)
            {
                RecordAudit(adminAuditActor, new AuditLogEntry(
                    AuditActions.CommissionCreated,
                    AuditEntityTypes.Commission,
                    comm.AgentCommissionId.ToString(CultureInfo.InvariantCulture),
                    comm.CommissionCode,
                    $"Generated commission '{comm.CommissionCode}' ({comm.CommissionAmount:N2}) under rule '{comm.AppliedRuleCode}'."));

                if (comm.ApprovedAt.HasValue)
                {
                    RecordAudit(adminAuditActor, new AuditLogEntry(
                        AuditActions.CommissionApproved,
                        AuditEntityTypes.Commission,
                        comm.AgentCommissionId.ToString(CultureInfo.InvariantCulture),
                        comm.CommissionCode,
                        $"Approved commission '{comm.CommissionCode}'."));
                }

                if (comm.PaidAt.HasValue)
                {
                    RecordAudit(adminAuditActor, new AuditLogEntry(
                        AuditActions.CommissionMarkedPaid,
                        AuditEntityTypes.Commission,
                        comm.AgentCommissionId.ToString(CultureInfo.InvariantCulture),
                        comm.CommissionCode,
                        $"Marked commission '{comm.CommissionCode}' as Paid ({comm.PayoutReference})."));
                }
                else if (comm.CancelledAt.HasValue)
                {
                    RecordAudit(adminAuditActor, new AuditLogEntry(
                        AuditActions.CommissionCancelled,
                        AuditEntityTypes.Commission,
                        comm.AgentCommissionId.ToString(CultureInfo.InvariantCulture),
                        comm.CommissionCode,
                        $"Cancelled commission '{comm.CommissionCode}': {comm.CancellationReason}"));
                }
            }

            await tenantDb.SaveChangesAsync(cancellationToken);

            var result = new RealisticSeedExecutionResult
            {
                DryRun = dryRun,
                AlreadySeeded = false,
                AssignedAgentCount = actors.AssignedAgents.Count,
                TotalActiveAgentsFound = actors.TotalActiveAgentsFound,
                ExistingActiveCommissionRuleId = activeRuleForCommissions.CommissionRuleId,
                PreservedExistingActiveRule = preservedExistingActiveRule,
                CommissionRules = createdRules.Count,
                Properties = properties.Count,
                Leads = buyerLeads.Count + sellerLeads.Count,
                BuyerInquiries = inquiries.Count,
                PropertySubmissions = submissions.Count,
                Customers = buyerCustomers.Count + sellerCustomers.Count,
                CustomerInteractions = interactions.Count,
                FollowUpActivities = followUps.Count,
                ViewingAppointments = appointments.Count,
                SalesOpportunities = opportunities.Count,
                Offers = offers.Count,
                CustomerPayments = createdPayments.Count,
                AgentCommissions = createdCommissions.Count,
                AuditLogCount = auditCount
            };

            if (dryRun)
            {
                // Exercise every real code generation, EF validation, SQL constraint, and audit write,
                // then roll back unconditionally so zero database changes persist.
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

    private async Task<Customer> ConvertLeadToCustomerAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        Lead lead,
        SelectedSeedActors actors,
        SeedActorAccessor[] agentAccessors,
        AuditActorInfo[] agentAuditActors,
        Action<AuditActorInfo, AuditLogEntry> recordAudit,
        DateTime convertedAtUtc,
        CancellationToken cancellationToken)
    {
        var agentIdx = FindAgentIndex(actors.AssignedAgents, lead.AssignedAgentUserId!);
        var agentAccessor = agentAccessors[agentIdx];

        var decision = LeadConversionRules.EvaluateConversion(
            agentAccessor, companyId, lead, hasExistingCustomer: false);
        if (!decision.IsAllowed)
        {
            throw new InvalidOperationException($"Lead conversion failed for {lead.LeadCode}: {decision.ErrorMessage}");
        }

        var customerCode = await _codeGenerator.GenerateNextCodeAsync(
            tenantDb, companyId, RecordCodePrefixes.Customer, cancellationToken);

        var customer = LeadConversionRules.CreateCustomerFromLead(
            lead, customerCode, agentAccessor.UserId!, convertedAtUtc);

        tenantDb.Customers.Add(customer);
        await tenantDb.SaveChangesAsync(cancellationToken);

        recordAudit(agentAuditActors[agentIdx], new AuditLogEntry(
            AuditActions.LeadConverted,
            AuditEntityTypes.Lead,
            lead.LeadId.ToString(CultureInfo.InvariantCulture),
            $"{lead.LeadCode} -> {customer.CustomerCode}",
            $"Converted lead '{lead.LeadCode}' to customer '{customer.CustomerCode}'.",
            NewValues: new Dictionary<string, object?>
            {
                ["LeadCode"] = lead.LeadCode,
                ["CustomerId"] = customer.CustomerId,
                ["CustomerCode"] = customer.CustomerCode,
                ["CustomerType"] = customer.CustomerType
            }));

        return customer;
    }

    private async Task<Offer> CreateOfferAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        SalesOpportunity opp,
        decimal offerAmount,
        string status,
        string financingType,
        DateOnly? expirationDate,
        DateOnly? proposedClosingDate,
        DateTime? submittedAt,
        DateTime? respondedAt,
        DateTime? withdrawnAt,
        string? termsAndConditions,
        string? decisionNotes,
        string? withdrawalReason,
        DateTime createdAt,
        CancellationToken cancellationToken)
    {
        var code = await _codeGenerator.GenerateNextCodeAsync(
            tenantDb, companyId, RecordCodePrefixes.Offer, cancellationToken);

        var offer = new Offer
        {
            OfferCode = code,
            SalesOpportunityId = opp.SalesOpportunityId,
            OfferAmount = offerAmount,
            Status = status,
            FinancingType = financingType,
            ExpirationDate = expirationDate,
            ProposedClosingDate = proposedClosingDate,
            TermsAndConditions = termsAndConditions,
            SubmittedAt = submittedAt,
            RespondedAt = respondedAt,
            DecisionNotes = decisionNotes,
            WithdrawnAt = withdrawnAt,
            WithdrawalReason = withdrawalReason,
            IsActive = true,
            CreatedAt = createdAt,
            UpdatedAt = status == OfferStatuses.Draft ? null : (respondedAt ?? withdrawnAt ?? submittedAt)
        };

        tenantDb.Offers.Add(offer);
        return offer;
    }

    private static async Task<BatchMarkerSnapshot> CaptureBatchSnapshotAsync(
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

        return new BatchMarkerSnapshot(paymentKeys, commissionKeys, leadEmails);
    }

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

    private static void EnsureAllowed(CommissionWorkflowRules.CommissionDecision decision, string context)
    {
        if (!decision.IsAllowed)
        {
            throw new InvalidOperationException($"{context} authorization failed: {decision.ErrorMessage}");
        }
    }

    private static DateTime NormalizeUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static RealisticSeedExecutionResult CreateEmptyResult(
        bool dryRun,
        bool alreadySeeded,
        SelectedSeedActors actors,
        int existingActiveRuleId,
        bool preservedExistingActiveRule) => new()
    {
        DryRun = dryRun,
        AlreadySeeded = alreadySeeded,
        AssignedAgentCount = actors.AssignedAgents.Count,
        TotalActiveAgentsFound = actors.TotalActiveAgentsFound,
        ExistingActiveCommissionRuleId = existingActiveRuleId,
        PreservedExistingActiveRule = preservedExistingActiveRule,
        CommissionRules = 0,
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
