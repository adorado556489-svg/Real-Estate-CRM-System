using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using RealEstate.domain.entities;

namespace RealEstate.api.Seeding;

/// <summary>
/// Builds and validates the deterministic 270-record development dataset (30 per tenant module)
/// and evaluates idempotency / incomplete-seed states without touching databases.
/// </summary>
internal static partial class DevTenantSeedDatasetBuilder
{
    public const string RequiredCompanyCode = "COMP-TEST-002";
    public const string RequiredCompanyName = "Test Real Estate Company 2";
    public const string RequiredDatabaseName = "TenantCRM_A";
    public const string RequiredMasterDatabaseName = "MasterCRM";

    public const int RequiredAdminCount = 1;
    public const int RequiredAgentCount = 5;
    public const int RecordsPerModule = 30;
    public const int ModuleCount = 9;
    public const int TotalRecordCount = RecordsPerModule * ModuleCount;

    public const string PropertyCodePrefix = "DEV-PROP-";
    public const string LeadCodePrefix = "DEV-LEAD-";
    public const string OpportunityCodePrefix = "DEV-OPP-";

    public const string BuyerInquiryMarkerPrefix = "[DEV-INQ-";
    public const string PropertySubmissionMarkerPrefix = "[DEV-SUB-";
    public const string CustomerInteractionMarkerPrefix = "[DEV-INT-";
    public const string FollowUpMarkerPrefix = "[DEV-FUP-";
    public const string ViewingAppointmentMarkerPrefix = "[DEV-APT-";
    public const string OfferMarkerPrefix = "[DEV-OFR-";

    private static readonly EmailAddressAttribute EmailValidator = new();

    private static readonly HashSet<string> ValidListingStatuses = new(PropertyListingStatuses.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidLeadTypes = new(LeadTypes.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidLeadStatuses = new(LeadStatuses.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidSubmissionStatuses = new(PropertySubmissionStatuses.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidInteractionTypes = new(InteractionTypes.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidFollowUpStatuses = new(FollowUpStatuses.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidAppointmentStatuses = new(ViewingAppointmentStatuses.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidOpportunityStages = new(SalesOpportunityStages.All, StringComparer.Ordinal);
    private static readonly HashSet<string> OpenOpportunityStages = new(SalesOpportunityStages.Open, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidOfferStatuses = new(OfferStatuses.All, StringComparer.Ordinal);

    private static readonly string[] PropertyTypes =
    [
        "Condominium",
        "Single-Family Home",
        "Townhouse",
        "Commercial Space",
        "House and Lot",
        "Penthouse Suite"
    ];

    private static readonly string[] PropertyAreas =
    [
        "Bonifacio Global City, Taguig",
        "Makati Central Business District",
        "Ortigas Center, Pasig",
        "Alabang Hills, Muntinlupa",
        "Rockwell Center, Makati",
        "New Manila, Quezon City"
    ];

    private static readonly string[] LeadSources =
    [
        "Website",
        "Referral",
        "Open House",
        "Social Media",
        "Partner Broker"
    ];

    private static readonly string[] BuyerFirstNames =
    [
        "Mateo", "Camille", "Rafael", "Sophia", "Gabriel",
        "Isabella", "Lorenzo", "Beatriz", "Miguel", "Clarisse",
        "Diego", "Hannah", "Anton", "Patricia", "Julian",
        "Nadine", "Marco", "Bianca", "Enzo", "Andrea"
    ];

    private static readonly string[] BuyerLastNames =
    [
        "Reyes", "Santos", "Mendoza", "Garcia", "Torres",
        "Navarro", "Castillo", "Aquino", "Villanueva", "Bautista",
        "Ramos", "Lim", "Tan", "Soriano", "Pascual",
        "Cruz", "Velasco", "Dizon", "Salazar", "Mercado"
    ];

    private static readonly string[] SellerFirstNames =
    [
        "Eduardo", "Victoria", "Hector", "Marisol", "Arturo",
        "Carmela", "Roberto", "Elena", "Fernando", "Teresa"
    ];

    private static readonly string[] SellerLastNames =
    [
        "Alvarez", "Miranda", "Estrada", "Ocampo", "Aguilar",
        "Delgado", "Evangelista", "Concepcion", "De Leon", "Santiago"
    ];

    private static readonly string[] FinancingTypes =
    [
        "Bank Mortgage",
        "Cash",
        "In-House Financing",
        "Pag-IBIG / Bank Split",
        "Deferred Cash"
    ];

    [GeneratedRegex(@"^\[(DEV-[A-Z]{3}-\d{2})\]", RegexOptions.CultureInvariant)]
    private static partial Regex BracketMarkerRegex();

    [GeneratedRegex(@"^\[(DEV-[A-Z]{3}-\d{2})\]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CaseInsensitiveBracketMarkerRegex();

    internal enum SeedStateKind
    {
        NotSeeded = 0,
        AlreadySeeded = 1,
        IncompleteOrInconsistent = 2
    }

    internal sealed class DevTenantSeedDataset
    {
        public required DateTime ReferenceUtc { get; init; }
        public required IReadOnlyList<Property> Properties { get; init; }
        public required IReadOnlyList<Lead> Leads { get; init; }
        public required IReadOnlyList<BuyerInquiry> BuyerInquiries { get; init; }
        public required IReadOnlyList<PropertySubmission> PropertySubmissions { get; init; }
        public required IReadOnlyList<CustomerInteraction> CustomerInteractions { get; init; }
        public required IReadOnlyList<FollowUpActivity> FollowUpActivities { get; init; }
        public required IReadOnlyList<ViewingAppointment> ViewingAppointments { get; init; }
        public required IReadOnlyList<SalesOpportunity> SalesOpportunities { get; init; }
        public required IReadOnlyList<Offer> Offers { get; init; }

        public int TotalCount =>
            Properties.Count +
            Leads.Count +
            BuyerInquiries.Count +
            PropertySubmissions.Count +
            CustomerInteractions.Count +
            FollowUpActivities.Count +
            ViewingAppointments.Count +
            SalesOpportunities.Count +
            Offers.Count;
    }

    internal sealed class ExistingSeedSnapshot
    {
        public required IReadOnlyList<string> PropertyCodes { get; init; }
        public required IReadOnlyList<string> LeadCodes { get; init; }
        public required IReadOnlyList<string> BuyerInquiryMarkers { get; init; }
        public required IReadOnlyList<string> PropertySubmissionMarkers { get; init; }
        public required IReadOnlyList<string> CustomerInteractionMarkers { get; init; }
        public required IReadOnlyList<string> FollowUpMarkers { get; init; }
        public required IReadOnlyList<string> ViewingAppointmentMarkers { get; init; }
        public required IReadOnlyList<string> OpportunityCodes { get; init; }
        public required IReadOnlyList<string> OfferMarkers { get; init; }
    }

    internal sealed record ModuleSeedEvaluation(
        string ModuleName,
        int MatchedCount,
        int ExpectedCount,
        int MissingCount,
        int DuplicateCount,
        int UnexpectedCount,
        bool IsCompleteAndConsistent);

    internal sealed class SeedStateEvaluation
    {
        public required SeedStateKind State { get; init; }
        public required IReadOnlyList<ModuleSeedEvaluation> Modules { get; init; }
        public required IReadOnlyList<string> DiagnosticMessages { get; init; }
    }

    public static string FormatTwoDigitIndex(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > RecordsPerModule)
        {
            throw new ArgumentOutOfRangeException(
                nameof(oneBasedIndex),
                oneBasedIndex,
                $"Seed index must be between 1 and {RecordsPerModule}.");
        }

        return oneBasedIndex.ToString("00", CultureInfo.InvariantCulture);
    }

    public static string PropertyCodeFor(int oneBasedIndex) =>
        $"{PropertyCodePrefix}{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string LeadCodeFor(int oneBasedIndex) =>
        $"{LeadCodePrefix}{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string OpportunityCodeFor(int oneBasedIndex) =>
        $"{OpportunityCodePrefix}{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string BuyerInquiryMarkerFor(int oneBasedIndex) =>
        $"DEV-INQ-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string PropertySubmissionMarkerFor(int oneBasedIndex) =>
        $"DEV-SUB-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string CustomerInteractionMarkerFor(int oneBasedIndex) =>
        $"DEV-INT-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string FollowUpMarkerFor(int oneBasedIndex) =>
        $"DEV-FUP-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string ViewingAppointmentMarkerFor(int oneBasedIndex) =>
        $"DEV-APT-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string OfferMarkerFor(int oneBasedIndex) =>
        $"DEV-OFR-{FormatTwoDigitIndex(oneBasedIndex)}";

    public static string? ExtractBracketMarker(
        string? text,
        string expectedBracketPrefix,
        bool ignoreCase = false)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(expectedBracketPrefix))
        {
            return null;
        }

        var trimmed = text.TrimStart();
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!trimmed.StartsWith(expectedBracketPrefix, comparison))
        {
            return null;
        }

        var match = (ignoreCase ? CaseInsensitiveBracketMarkerRegex() : BracketMarkerRegex()).Match(trimmed);
        return match.Success ? match.Groups[1].Value : trimmed;
    }

    public static DateTime NormalizeReferenceUtc(DateTime referenceUtc)
    {
        var utc = referenceUtc.Kind switch
        {
            DateTimeKind.Utc => referenceUtc,
            DateTimeKind.Local => referenceUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(referenceUtc, DateTimeKind.Utc)
        };

        return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, DateTimeKind.Utc);
    }

    public static DevTenantSeedDataset BuildAndValidate(
        string adminUserId,
        IReadOnlyList<string> agentUserIds,
        DateTime referenceUtc)
    {
        var dataset = Build(adminUserId, agentUserIds, referenceUtc);
        var errors = ValidateDataset(dataset, adminUserId, agentUserIds, dataset.ReferenceUtc);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Generated development seed dataset failed lifecycle/constraint validation ({errors.Count} error(s)): {string.Join(" | ", errors)}");
        }

        return dataset;
    }

    public static DevTenantSeedDataset Build(
        string adminUserId,
        IReadOnlyList<string> agentUserIds,
        DateTime referenceUtc)
    {
        if (string.IsNullOrWhiteSpace(adminUserId))
        {
            throw new ArgumentException("An active Admin user ID is required.", nameof(adminUserId));
        }

        ArgumentNullException.ThrowIfNull(agentUserIds);
        if (agentUserIds.Count != RequiredAgentCount)
        {
            throw new ArgumentException(
                $"Exactly {RequiredAgentCount} active Agent user IDs are required, but {agentUserIds.Count} were provided.",
                nameof(agentUserIds));
        }

        var normalizedAdminId = adminUserId.Trim();
        var normalizedAgents = new string[RequiredAgentCount];
        var distinctAgentSet = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < RequiredAgentCount; i++)
        {
            var agentId = agentUserIds[i]?.Trim();
            if (string.IsNullOrWhiteSpace(agentId))
            {
                throw new ArgumentException("Agent user IDs cannot be null or empty.", nameof(agentUserIds));
            }

            if (string.Equals(agentId, normalizedAdminId, StringComparison.Ordinal))
            {
                throw new ArgumentException("Admin user ID cannot also be included in the Agent user ID list.", nameof(agentUserIds));
            }

            if (!distinctAgentSet.Add(agentId))
            {
                throw new ArgumentException("Agent user IDs must be distinct.", nameof(agentUserIds));
            }

            normalizedAgents[i] = agentId;
        }

        var utcNow = NormalizeReferenceUtc(referenceUtc);
        var utcTodayStart = utcNow.Date;
        var todayUtc = DateOnly.FromDateTime(utcNow);

        var properties = BuildProperties(normalizedAdminId, normalizedAgents, utcTodayStart);
        var leads = BuildLeads(normalizedAgents, utcTodayStart);
        var buyerInquiries = BuildBuyerInquiries(leads, properties, utcTodayStart);
        var propertySubmissions = BuildPropertySubmissions(leads, utcTodayStart);
        var customerInteractions = BuildCustomerInteractions(leads, utcTodayStart);
        var followUpActivities = BuildFollowUpActivities(leads, utcTodayStart);
        var viewingAppointments = BuildViewingAppointments(leads, properties, utcTodayStart);
        var salesOpportunities = BuildSalesOpportunities(leads, properties, utcTodayStart, todayUtc);
        var offers = BuildOffers(salesOpportunities, utcTodayStart, todayUtc);

        return new DevTenantSeedDataset
        {
            ReferenceUtc = utcNow,
            Properties = properties,
            Leads = leads,
            BuyerInquiries = buyerInquiries,
            PropertySubmissions = propertySubmissions,
            CustomerInteractions = customerInteractions,
            FollowUpActivities = followUpActivities,
            ViewingAppointments = viewingAppointments,
            SalesOpportunities = salesOpportunities,
            Offers = offers
        };
    }

    private static List<Property> BuildProperties(
        string adminUserId,
        IReadOnlyList<string> agents,
        DateTime utcTodayStart)
    {
        var list = new List<Property>(RecordsPerModule);

        for (var i = 0; i < RecordsPerModule; i++)
        {
            var code = PropertyCodeFor(i + 1);
            var propType = PropertyTypes[i % PropertyTypes.Length];
            var area = PropertyAreas[(i / PropertyTypes.Length + i) % PropertyAreas.Length];
            var price = decimal.Round(3_250_000m + (i * 525_000m), 2, MidpointRounding.AwayFromZero);
            var createdAt = utcTodayStart.AddDays(-45 + i).AddHours(9);

            string listingStatus;
            DateTime? submittedForReviewAt = null;
            string? reviewedByUserId = null;
            DateTime? reviewedAt = null;
            string? reviewNotes = null;
            string? rejectionReason = null;
            DateTime? publishedAt = null;
            DateTime? updatedAt = null;

            if (i <= 17)
            {
                listingStatus = PropertyListingStatuses.Published;
                submittedForReviewAt = createdAt.AddDays(1);
                reviewedByUserId = adminUserId;
                reviewedAt = createdAt.AddDays(2);
                reviewNotes = $"Approved for publication ({code}).";
                publishedAt = createdAt.AddDays(3);
                updatedAt = publishedAt;
            }
            else if (i <= 21)
            {
                listingStatus = PropertyListingStatuses.Approved;
                submittedForReviewAt = createdAt.AddDays(1);
                reviewedByUserId = adminUserId;
                reviewedAt = createdAt.AddDays(2);
                reviewNotes = $"Approved pending marketing release ({code}).";
                updatedAt = reviewedAt;
            }
            else if (i <= 24)
            {
                listingStatus = PropertyListingStatuses.PendingReview;
                submittedForReviewAt = createdAt.AddDays(1);
                updatedAt = submittedForReviewAt;
            }
            else if (i <= 26)
            {
                listingStatus = PropertyListingStatuses.Draft;
            }
            else if (i <= 28)
            {
                listingStatus = PropertyListingStatuses.Rejected;
                submittedForReviewAt = createdAt.AddDays(1);
                reviewedByUserId = adminUserId;
                reviewedAt = createdAt.AddDays(2);
                reviewNotes = $"Returned to agent for document update ({code}).";
                rejectionReason = "Updated title deed scan and floor area certification required before approval.";
                updatedAt = reviewedAt;
            }
            else
            {
                listingStatus = PropertyListingStatuses.Unpublished;
                submittedForReviewAt = createdAt.AddDays(1);
                reviewedByUserId = adminUserId;
                reviewedAt = createdAt.AddDays(2);
                reviewNotes = $"Temporarily taken off public catalog ({code}).";
                updatedAt = createdAt.AddDays(6);
            }

            list.Add(new Property
            {
                PropertyCode = code,
                PropertyName = $"{propType} Residence {FormatTwoDigitIndex(i + 1)}",
                PropertyType = propType,
                Address = $"{100 + i * 7} Meridian Way, {area}",
                Price = price,
                Description = $"Seeded development listing {code} located in {area}.",
                AssignedAgentUserId = agents[i % RequiredAgentCount],
                ListingStatus = listingStatus,
                SubmittedForReviewAt = submittedForReviewAt,
                ReviewedByUserId = reviewedByUserId,
                ReviewedAt = reviewedAt,
                ReviewNotes = reviewNotes,
                RejectionReason = rejectionReason,
                PublishedAt = publishedAt,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = updatedAt
            });
        }

        return list;
    }

    private static List<Lead> BuildLeads(
        IReadOnlyList<string> agents,
        DateTime utcTodayStart)
    {
        var list = new List<Lead>(RecordsPerModule);

        for (var i = 0; i < RecordsPerModule; i++)
        {
            var twoDigit = FormatTwoDigitIndex(i + 1);
            var code = LeadCodeFor(i + 1);
            var isBuyer = i < 20;
            var leadType = isBuyer ? LeadTypes.Buyer : LeadTypes.Seller;

            var firstName = isBuyer ? BuyerFirstNames[i] : SellerFirstNames[i - 20];
            var lastName = isBuyer ? BuyerLastNames[i] : SellerLastNames[i - 20];

            string status;
            if (isBuyer)
            {
                status = i switch
                {
                    <= 9 => LeadStatuses.Qualified,
                    <= 14 => LeadStatuses.Contacted,
                    <= 16 => LeadStatuses.New,
                    17 => LeadStatuses.Closed,
                    _ => LeadStatuses.Lost
                };
            }
            else
            {
                status = (i - 20) switch
                {
                    <= 4 => LeadStatuses.Qualified,
                    <= 6 => LeadStatuses.Contacted,
                    7 => LeadStatuses.New,
                    8 => LeadStatuses.Closed,
                    _ => LeadStatuses.Lost
                };
            }

            var createdAt = utcTodayStart.AddDays(-35 + (i / 2)).AddHours(8);

            list.Add(new Lead
            {
                LeadCode = code,
                LeadType = leadType,
                FirstName = firstName,
                LastName = lastName,
                Email = $"dev.lead{twoDigit}@example.test",
                PhoneNumber = $"+63-917-555-01{twoDigit}",
                Status = status,
                Source = LeadSources[i % LeadSources.Length],
                Notes = $"Seeded {leadType} lead ({code}) in {status} stage.",
                AssignedAgentUserId = agents[i % RequiredAgentCount],
                AssignedAt = createdAt,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = status == LeadStatuses.New ? null : createdAt.AddDays(2)
            });
        }

        return list;
    }

    private static List<BuyerInquiry> BuildBuyerInquiries(
        IReadOnlyList<Lead> leads,
        IReadOnlyList<Property> properties,
        DateTime utcTodayStart)
    {
        var list = new List<BuyerInquiry>(RecordsPerModule);

        // 2 inquiries per each of the 15 open Buyer leads (DEV-LEAD-01..15) => 6 per Agent.
        for (var leadIdx = 0; leadIdx < 15; leadIdx++)
        {
            var lead = leads[leadIdx];
            for (var sub = 0; sub < 2; sub++)
            {
                var oneBased = (leadIdx * 2) + sub + 1;
                var marker = BuyerInquiryMarkerFor(oneBased);

                // Include 25 inquiries linked to Published/Approved properties (DEV-PROP-06..22) and 5 general criteria inquiries.
                Property? targetProperty = sub == 0
                    ? properties[5 + leadIdx]
                    : (leadIdx % 3 == 0 ? null : properties[20 + (leadIdx % 2)]);

                var preferredType = targetProperty?.PropertyType ?? PropertyTypes[oneBased % PropertyTypes.Length];
                var preferredLocation = PropertyAreas[oneBased % PropertyAreas.Length];
                var baseBudget = targetProperty?.Price ?? (4_500_000m + (oneBased * 250_000m));
                var minBudget = decimal.Round(baseBudget * 0.85m, 2, MidpointRounding.AwayFromZero);
                var maxBudget = decimal.Round(baseBudget * 1.10m, 2, MidpointRounding.AwayFromZero);
                var inquiryDate = utcTodayStart.AddDays(-(15 - (oneBased % 14))).AddHours(11);

                list.Add(new BuyerInquiry
                {
                    InquiryCode = marker,
                    Lead = lead,
                    Property = targetProperty,
                    PreferredPropertyType = preferredType,
                    PreferredLocation = preferredLocation,
                    MinBudget = minBudget,
                    MaxBudget = maxBudget,
                    Message = $"[{marker}] Seeking {preferredType} options in {preferredLocation} within target budget.",
                    InquiryDate = inquiryDate,
                    CreatedAt = inquiryDate
                });
            }
        }

        return list;
    }

    private static List<PropertySubmission> BuildPropertySubmissions(
        IReadOnlyList<Lead> leads,
        DateTime utcTodayStart)
    {
        var list = new List<PropertySubmission>(RecordsPerModule);

        // 3 submissions per each of the 10 Seller leads (DEV-LEAD-21..30) => 6 per Agent.
        for (var sellerOffset = 0; sellerOffset < 10; sellerOffset++)
        {
            var lead = leads[20 + sellerOffset];
            for (var sub = 0; sub < 3; sub++)
            {
                var oneBased = (sellerOffset * 3) + sub + 1;
                var marker = PropertySubmissionMarkerFor(oneBased);
                var propType = PropertyTypes[(oneBased + sellerOffset) % PropertyTypes.Length];
                var area = PropertyAreas[(oneBased + sub) % PropertyAreas.Length];
                var askingPrice = decimal.Round(4_100_000m + (oneBased * 375_000m), 2, MidpointRounding.AwayFromZero);
                var submittedAt = lead.CreatedAt.AddDays(1 + sub);

                string status;
                if (lead.Status == LeadStatuses.Closed)
                {
                    status = PropertySubmissionStatuses.Accepted;
                }
                else if (lead.Status == LeadStatuses.Lost)
                {
                    status = PropertySubmissionStatuses.Rejected;
                }
                else if (sellerOffset < 4)
                {
                    status = sub < 2 ? PropertySubmissionStatuses.Pending : PropertySubmissionStatuses.Accepted;
                }
                else
                {
                    status = sub switch
                    {
                        0 => PropertySubmissionStatuses.Pending,
                        1 => PropertySubmissionStatuses.Accepted,
                        _ => PropertySubmissionStatuses.Rejected
                    };
                }

                // Avoid unused parameter warning while documenting relation to today's date boundary.
                _ = utcTodayStart;

                list.Add(new PropertySubmission
                {
                    SubmissionCode = marker,
                    Lead = lead,
                    PropertyName = $"Seller Intake {propType} {FormatTwoDigitIndex(oneBased)}",
                    PropertyType = propType,
                    Address = $"{500 + oneBased * 9} Horizon Avenue, {area}",
                    AskingPrice = askingPrice,
                    Description = $"[{marker}] Owner-submitted {propType} listing packet in {area} ({status}).",
                    Status = status,
                    SubmittedAt = submittedAt,
                    CreatedAt = submittedAt
                });
            }
        }

        return list;
    }

    private static List<CustomerInteraction> BuildCustomerInteractions(
        IReadOnlyList<Lead> leads,
        DateTime utcTodayStart)
    {
        var list = new List<CustomerInteraction>(RecordsPerModule);

        for (var i = 0; i < RecordsPerModule; i++)
        {
            var lead = leads[i];
            var marker = CustomerInteractionMarkerFor(i + 1);
            var interactionType = InteractionTypes.All[i % InteractionTypes.All.Length];
            var interactionDate = utcTodayStart.AddDays(-((i % 15) + 1)).AddHours(9 + (i % 6));

            list.Add(new CustomerInteraction
            {
                Lead = lead,
                InteractionType = interactionType,
                InteractionDate = interactionDate,
                Subject = $"{interactionType} touchpoint with {RealEstate.domain.PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                Notes = $"[{marker}] Logged {interactionType} discussion regarding {lead.LeadType} requirements for {lead.LeadCode}.",
                Outcome = lead.Status == LeadStatuses.Lost
                    ? "Client deferred search for now"
                    : "Confirmed next milestone and preference details",
                RecordedByUserId = lead.AssignedAgentUserId,
                CreatedAt = interactionDate
            });
        }

        return list;
    }

    private static List<FollowUpActivity> BuildFollowUpActivities(
        IReadOnlyList<Lead> leads,
        DateTime utcTodayStart)
    {
        var list = new List<FollowUpActivity>(RecordsPerModule);

        // Cancelled assignment across 5 distinct agents:
        // DEV-LEAD-26 (i=25, A0), DEV-LEAD-27 (i=26, A1), DEV-LEAD-28 (i=27, A2),
        // DEV-LEAD-19 (i=18, A3 Lost), DEV-LEAD-30 (i=29, A4 Lost).
        var cancelledLeadIndices = new HashSet<int> { 18, 25, 26, 27, 29 };

        for (var i = 0; i < RecordsPerModule; i++)
        {
            var lead = leads[i];
            var marker = FollowUpMarkerFor(i + 1);
            var createdAt = lead.CreatedAt.AddDays(2);

            string status;
            DateTime dueDate;
            DateTime? completedAt = null;

            if (i <= 4)
            {
                // 5 Overdue Pending (1 per Agent)
                status = FollowUpStatuses.Pending;
                dueDate = utcTodayStart.AddDays(-(1 + (i % 5))).AddHours(14);
            }
            else if (i <= 9)
            {
                // 5 Due Today Pending (1 per Agent)
                status = FollowUpStatuses.Pending;
                dueDate = utcTodayStart.AddHours(23).AddMinutes(-5 * ((i % 5) + 1));
            }
            else if (i <= 14)
            {
                // 5 Upcoming Pending (1 per Agent)
                status = FollowUpStatuses.Pending;
                dueDate = utcTodayStart.AddDays(2 + (i % 5)).AddHours(10);
            }
            else if (cancelledLeadIndices.Contains(i))
            {
                // 5 Cancelled (1 per Agent)
                status = FollowUpStatuses.Cancelled;
                dueDate = utcTodayStart.AddDays(-(3 + (i % 5))).AddHours(15);
            }
            else
            {
                // 10 Completed (2 per Agent)
                status = FollowUpStatuses.Completed;
                dueDate = utcTodayStart.AddDays(-(2 + (i % 6))).AddHours(16);
                completedAt = dueDate.AddHours(-1);
            }

            list.Add(new FollowUpActivity
            {
                Lead = lead,
                Title = $"Follow up with {RealEstate.domain.PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)} ({lead.LeadCode})",
                Description = $"[{marker}] Scheduled {status.ToLowerInvariant()} agent follow-up for {lead.LeadCode}.",
                DueDate = dueDate,
                Status = status,
                CompletedAt = completedAt,
                AssignedAgentUserId = lead.AssignedAgentUserId,
                CreatedAt = createdAt
            });
        }

        return list;
    }

    private static List<ViewingAppointment> BuildViewingAppointments(
        IReadOnlyList<Lead> leads,
        IReadOnlyList<Property> properties,
        DateTime utcTodayStart)
    {
        var list = new List<ViewingAppointment>(RecordsPerModule);

        // 15 Upcoming active viewing appointments (k = 0..14: 8 Scheduled, 7 Confirmed) -> 3 per Agent.
        // Uses exclusively non-Closed/non-Lost Buyer leads (DEV-LEAD-01..15) and non-Won Published/Approved properties (DEV-PROP-06..20).
        for (var k = 0; k < 15; k++)
        {
            var lead = leads[k];
            var property = properties[5 + k];
            var marker = ViewingAppointmentMarkerFor(k + 1);
            var status = k < 8 ? ViewingAppointmentStatuses.Scheduled : ViewingAppointmentStatuses.Confirmed;
            var startAt = utcTodayStart.AddDays(1 + k).AddHours(9);
            var createdAt = utcTodayStart.AddDays(-2).AddHours(8);

            list.Add(new ViewingAppointment
            {
                AppointmentCode = marker,
                Property = property,
                Lead = lead,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                ScheduledStartAt = startAt,
                ScheduledEndAt = startAt.AddHours(1),
                Status = status,
                Notes = $"[{marker}] On-site property tour of {property.PropertyCode} with {lead.LeadCode}.",
                OutcomeNotes = null,
                CancellationReason = null,
                CompletedAt = null,
                CancelledAt = null,
                CreatedAt = createdAt,
                UpdatedAt = status == ViewingAppointmentStatuses.Confirmed ? createdAt.AddHours(2) : null
            });
        }

        // 15 Historical terminal viewing appointments (k = 15..29: 8 Completed, 4 Cancelled, 3 NoShow) -> 3 per Agent.
        // Every appointment uses a distinct UTC day so there are zero overlapping Property or Agent schedules.
        for (var k = 15; k < RecordsPerModule; k++)
        {
            var marker = ViewingAppointmentMarkerFor(k + 1);
            Lead lead;
            Property property;
            string status;
            DateTime startAt;
            string? outcomeNotes = null;
            string? cancellationReason = null;
            DateTime? completedAt = null;
            DateTime? cancelledAt = null;
            DateTime updatedAt;

            if (k <= 19)
            {
                // 5 Completed viewings on the 5 Won properties prior to deal closure (1 per Agent).
                var agentIdx = k - 15;
                property = properties[agentIdx];
                lead = agentIdx == 2 ? leads[17] : leads[agentIdx];
                status = ViewingAppointmentStatuses.Completed;
                startAt = utcTodayStart.AddDays(-17 + agentIdx).AddHours(14);
                completedAt = startAt.AddHours(1).AddMinutes(15);
                outcomeNotes = $"Buyer toured {property.PropertyCode} and requested offer drafting.";
                updatedAt = completedAt.Value;
            }
            else if (k <= 22)
            {
                // 3 Completed viewings (Agents 0, 1, 2).
                var offset = k - 20;
                property = properties[15 + offset];
                lead = leads[5 + offset];
                status = ViewingAppointmentStatuses.Completed;
                startAt = utcTodayStart.AddDays(-11 + offset).AddHours(14);
                completedAt = startAt.AddHours(1).AddMinutes(15);
                outcomeNotes = $"Positive walkthrough of {property.PropertyCode}; preparing comparison sheet.";
                updatedAt = completedAt.Value;
            }
            else if (k <= 26)
            {
                // 4 Cancelled viewings (Agents 3, 4, 0, 1).
                var offset = k - 23;
                property = properties[18 + offset];
                lead = offset switch
                {
                    0 => leads[18], // DEV-LEAD-19 (Lost, Agent 3)
                    1 => leads[19], // DEV-LEAD-20 (Lost, Agent 4)
                    2 => leads[10], // DEV-LEAD-11 (Contacted, Agent 0)
                    _ => leads[11]  // DEV-LEAD-12 (Contacted, Agent 1)
                };
                status = ViewingAppointmentStatuses.Cancelled;
                startAt = utcTodayStart.AddDays(-8 + offset).AddHours(14);
                cancelledAt = startAt.AddHours(-6);
                cancellationReason = "Client requested reschedule due to travel conflict.";
                updatedAt = cancelledAt.Value;
            }
            else
            {
                // 3 NoShow viewings (Agents 2, 3, 4).
                var offset = k - 27;
                property = properties[7 + offset];
                lead = leads[12 + offset];
                status = ViewingAppointmentStatuses.NoShow;
                startAt = utcTodayStart.AddDays(-4 + offset).AddHours(14);
                outcomeNotes = "Client did not arrive within the 30-minute viewing window.";
                updatedAt = startAt.AddHours(1).AddMinutes(30);
            }

            list.Add(new ViewingAppointment
            {
                AppointmentCode = marker,
                Property = property,
                Lead = lead,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                ScheduledStartAt = startAt,
                ScheduledEndAt = startAt.AddHours(1),
                Status = status,
                Notes = $"[{marker}] Historical {status} viewing of {property.PropertyCode} for {lead.LeadCode}.",
                OutcomeNotes = outcomeNotes,
                CancellationReason = cancellationReason,
                CompletedAt = completedAt,
                CancelledAt = cancelledAt,
                CreatedAt = startAt.AddDays(-2),
                UpdatedAt = updatedAt
            });
        }

        return list;
    }

    private static List<SalesOpportunity> BuildSalesOpportunities(
        IReadOnlyList<Lead> leads,
        IReadOnlyList<Property> properties,
        DateTime utcTodayStart,
        DateOnly todayUtc)
    {
        var list = new List<SalesOpportunity>(RecordsPerModule);

        // 01..05: 5 Won (1 per Agent, exclusive to DEV-PROP-01..05)
        for (var a = 0; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = a == 2 ? leads[17] : leads[a];
            var property = properties[a];
            var createdAt = utcTodayStart.AddDays(-18 + a).AddHours(9);
            var closedAt = createdAt.AddDays(6);
            var closedAmount = decimal.Round(property.Price * 0.98m, 2, MidpointRounding.AwayFromZero);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — Acquisition ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.Won,
                StageChangedAt = closedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = DateOnly.FromDateTime(closedAt).AddDays(14),
                Notes = $"Closed acquisition for {property.PropertyCode}.",
                ClosedAmount = closedAmount,
                ClosedAt = closedAt,
                LossReason = null,
                OutcomeNotes = "Accepted formal buyer offer and signed reservation agreement.",
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = closedAt
            });
        }

        // 06..10: 5 Negotiation (1 per Agent)
        for (var a = 0; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = leads[a];
            var property = properties[5 + a];
            var createdAt = utcTodayStart.AddDays(-16 + a).AddHours(9);
            var stageChangedAt = utcTodayStart.AddDays(-(5 - a)).AddHours(10);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — Offer Review ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.Negotiation,
                StageChangedAt = stageChangedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = todayUtc.AddDays(30 + (a * 5)),
                Notes = $"Active price negotiation on {property.PropertyCode}.",
                ClosedAmount = null,
                ClosedAt = null,
                LossReason = null,
                OutcomeNotes = null,
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = stageChangedAt
            });
        }

        // 11..15: 5 Viewing (1 per Agent)
        for (var a = 0; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = leads[5 + a];
            var property = properties[10 + a];
            var createdAt = utcTodayStart.AddDays(-12 + a).AddHours(9);
            var stageChangedAt = createdAt.AddDays(2);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — Property Viewing ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.Viewing,
                StageChangedAt = stageChangedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = todayUtc.AddDays(40 + (a * 5)),
                Notes = $"Buyer viewing and draft offer preparation for {property.PropertyCode}.",
                ClosedAmount = null,
                ClosedAt = null,
                LossReason = null,
                OutcomeNotes = null,
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = stageChangedAt
            });
        }

        // 16..20: 3 Qualified (a = 0..2) + 2 Prospecting (a = 3..4)
        for (var a = 0; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = leads[10 + a];
            var property = properties[15 + a];
            var createdAt = utcTodayStart.AddDays(-10 + a).AddHours(9);
            var isProspecting = a >= 3;
            var stage = isProspecting ? SalesOpportunityStages.Prospecting : SalesOpportunityStages.Qualified;
            var stageChangedAt = isProspecting ? createdAt : createdAt.AddDays(2);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — {stage} ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = stage,
                StageChangedAt = stageChangedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = todayUtc.AddDays(50 + (a * 5)),
                Notes = $"Early pipeline opportunity in {stage} stage.",
                ClosedAmount = null,
                ClosedAt = null,
                LossReason = null,
                OutcomeNotes = null,
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = isProspecting ? null : stageChangedAt
            });
        }

        // 21..25: 5 Lost (1 per Agent)
        for (var a = 0; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = a <= 2 ? leads[5 + a] : leads[15 + a]; // a=3->leads[18], a=4->leads[19]
            var property = properties[17 + a];
            var createdAt = utcTodayStart.AddDays(-20 + a).AddHours(9);
            var closedAt = createdAt.AddDays(10);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — Lost Deal ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.Lost,
                StageChangedAt = closedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = DateOnly.FromDateTime(closedAt).AddDays(20),
                Notes = $"Opportunity closed without agreement on {property.PropertyCode}.",
                ClosedAmount = null,
                ClosedAt = closedAt,
                LossReason = "Buyer selected an alternative property closer to workplace.",
                OutcomeNotes = "Closed cleanly after prior offer expiration.",
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = closedAt
            });
        }

        // 26..27: 2 OnHold (Agents 0, 1)
        for (var a = 0; a < 2; a++)
        {
            var index = list.Count + 1;
            var lead = leads[10 + a];
            var property = properties[20 + a];
            var createdAt = utcTodayStart.AddDays(-12 + a).AddHours(9);
            var stageChangedAt = createdAt.AddDays(4);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — On Hold ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.OnHold,
                StageChangedAt = stageChangedAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = todayUtc.AddDays(60 + (a * 7)),
                Notes = "Placed on hold while buyer awaits corporate relocation approval.",
                ClosedAmount = null,
                ClosedAt = null,
                LossReason = null,
                OutcomeNotes = null,
                CancellationReason = null,
                CancelledAt = null,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = stageChangedAt
            });
        }

        // 28..30: 3 Cancelled (Agents 2, 3, 4)
        for (var a = 2; a < 5; a++)
        {
            var index = list.Count + 1;
            var lead = leads[5 + a]; // DEV-LEAD-08, 09, 10
            var property = properties[3 + a]; // DEV-PROP-06, 07, 08
            var createdAt = utcTodayStart.AddDays(-12 + a).AddHours(9);
            var cancelledAt = createdAt.AddDays(3);

            list.Add(new SalesOpportunity
            {
                OpportunityCode = OpportunityCodeFor(index),
                Title = $"{property.PropertyName} — Cancelled ({lead.LeadCode})",
                Lead = lead,
                Property = property,
                AssignedAgentUserId = lead.AssignedAgentUserId!,
                AssignedAt = createdAt,
                Stage = SalesOpportunityStages.Cancelled,
                StageChangedAt = cancelledAt,
                EstimatedValue = property.Price,
                ExpectedCloseDate = DateOnly.FromDateTime(createdAt).AddDays(45),
                Notes = "Buyer redirected inquiry to another unit.",
                ClosedAmount = null,
                ClosedAt = null,
                LossReason = null,
                OutcomeNotes = null,
                CancellationReason = "Buyer paused acquisition of this specific unit before formal submission.",
                CancelledAt = cancelledAt,
                IsActive = true,
                CreatedAt = createdAt,
                UpdatedAt = cancelledAt
            });
        }

        return list;
    }

    private static List<Offer> BuildOffers(
        IReadOnlyList<SalesOpportunity> opportunities,
        DateTime utcTodayStart,
        DateOnly todayUtc)
    {
        var list = new List<Offer>(RecordsPerModule);

        // 01..05: 5 Accepted offers linked to Won opportunities (DEV-OPP-01..05)
        for (var a = 0; a < 5; a++)
        {
            var opp = opportunities[a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var respondedAt = opp.ClosedAt!.Value;
            var expirationDate = DateOnly.FromDateTime(respondedAt).AddDays(5);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = opp.ClosedAmount!.Value,
                Status = OfferStatuses.Accepted,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Binding purchase offer accepted subject to standard title transfer.",
                SubmittedAt = opp.CreatedAt.AddDays(4),
                RespondedAt = respondedAt,
                DecisionNotes = "Offer accepted in full by seller.",
                WithdrawnAt = null,
                WithdrawalReason = null,
                IsActive = true,
                CreatedAt = opp.CreatedAt.AddDays(3),
                UpdatedAt = respondedAt
            });
        }

        // 06..10: 5 Submitted offers linked to Negotiation opportunities (DEV-OPP-06..10)
        for (var a = 0; a < 5; a++)
        {
            var opp = opportunities[5 + a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var submittedAt = utcTodayStart.AddDays(-(5 - a)).AddHours(10);
            var expirationDate = todayUtc.AddDays(10 + a);
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.96m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Submitted,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Formal offer submitted with 20% earnest down payment.",
                SubmittedAt = submittedAt,
                RespondedAt = null,
                DecisionNotes = null,
                WithdrawnAt = null,
                WithdrawalReason = null,
                IsActive = true,
                CreatedAt = submittedAt.AddHours(-4),
                UpdatedAt = submittedAt
            });
        }

        // 11..15: 5 Draft offers linked to Viewing opportunities (DEV-OPP-11..15)
        for (var a = 0; a < 5; a++)
        {
            var opp = opportunities[10 + a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var expirationDate = todayUtc.AddDays(14 + a);
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.94m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Draft,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(35),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Draft offer sheet pending final buyer review.",
                SubmittedAt = null,
                RespondedAt = null,
                DecisionNotes = null,
                WithdrawnAt = null,
                WithdrawalReason = null,
                IsActive = true,
                CreatedAt = opp.StageChangedAt.AddHours(4),
                UpdatedAt = null
            });
        }

        // 16..20: 5 Rejected prior offers linked to Negotiation opportunities (DEV-OPP-06..10)
        for (var a = 0; a < 5; a++)
        {
            var opp = opportunities[5 + a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var submittedAt = opp.CreatedAt.AddDays(2);
            var respondedAt = opp.CreatedAt.AddDays(4);
            var expirationDate = DateOnly.FromDateTime(submittedAt).AddDays(7);
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.89m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Rejected,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Initial opening offer prior to revised submission.",
                SubmittedAt = submittedAt,
                RespondedAt = respondedAt,
                DecisionNotes = "Counter-requested higher valuation; superseded by updated offer.",
                WithdrawnAt = null,
                WithdrawalReason = null,
                IsActive = true,
                CreatedAt = opp.CreatedAt.AddDays(1),
                UpdatedAt = respondedAt
            });
        }

        // 21..25: 5 Expired offers linked to Lost opportunities (DEV-OPP-21..25)
        for (var a = 0; a < 5; a++)
        {
            var opp = opportunities[20 + a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var submittedAt = opp.CreatedAt.AddDays(2);
            var expirationDate = DateOnly.FromDateTime(submittedAt).AddDays(5);
            var expiredAt = expirationDate.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc).AddDays(1);
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.91m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Expired,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Time-bounded offer with 5-day acceptance window.",
                SubmittedAt = submittedAt,
                RespondedAt = null,
                DecisionNotes = "Offer validity period lapsed prior to seller response.",
                WithdrawnAt = null,
                WithdrawalReason = null,
                IsActive = true,
                CreatedAt = opp.CreatedAt.AddDays(1),
                UpdatedAt = expiredAt
            });
        }

        // 26..27: 2 Withdrawn offers (post-submission) linked to OnHold opportunities (DEV-OPP-26..27)
        for (var a = 0; a < 2; a++)
        {
            var opp = opportunities[25 + a];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var expirationDate = DateOnly.FromDateTime(opp.CreatedAt).AddDays(14);
            var withdrawnAt = opp.CreatedAt.AddDays(3);
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.93m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Withdrawn,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Conditional offer subject to relocation timeline confirmation.",
                SubmittedAt = opp.CreatedAt.AddDays(2),
                RespondedAt = null,
                DecisionNotes = null,
                WithdrawnAt = withdrawnAt,
                WithdrawalReason = "Buyer temporarily withdrew offer pending corporate relocation approval.",
                IsActive = true,
                CreatedAt = opp.CreatedAt.AddDays(1),
                UpdatedAt = withdrawnAt
            });
        }

        // 28..30: 3 Withdrawn offers (from Draft, SubmittedAt = null) linked to Cancelled opportunities (DEV-OPP-28..30)
        for (var i = 0; i < 3; i++)
        {
            var opp = opportunities[27 + i];
            var oneBased = list.Count + 1;
            var marker = OfferMarkerFor(oneBased);
            var expirationDate = DateOnly.FromDateTime(opp.CreatedAt).AddDays(14);
            var withdrawnAt = opp.CancelledAt!.Value;
            var amount = decimal.Round((opp.EstimatedValue ?? 5_000_000m) * 0.92m, 2, MidpointRounding.AwayFromZero);

            list.Add(new Offer
            {
                OfferCode = marker,
                SalesOpportunity = opp,
                OfferAmount = amount,
                Status = OfferStatuses.Withdrawn,
                FinancingType = FinancingTypes[oneBased % FinancingTypes.Length],
                ProposedClosingDate = expirationDate.AddDays(30),
                ExpirationDate = expirationDate,
                TermsAndConditions = $"[{marker}] Draft offer withdrawn when parent opportunity was cancelled.",
                SubmittedAt = null,
                RespondedAt = null,
                DecisionNotes = null,
                WithdrawnAt = withdrawnAt,
                WithdrawalReason = "Opportunity cancelled",
                IsActive = true,
                CreatedAt = opp.CreatedAt.AddDays(1),
                UpdatedAt = withdrawnAt
            });
        }

        return list;
    }

    public static IReadOnlyList<string> ValidateDataset(
        DevTenantSeedDataset dataset,
        string expectedAdminUserId,
        IReadOnlyList<string> expectedAgentUserIds,
        DateTime referenceUtc)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(expectedAgentUserIds);

        var errors = new List<string>();
        var utcNow = NormalizeReferenceUtc(referenceUtc);
        var todayUtc = DateOnly.FromDateTime(utcNow);
        var agentSet = new HashSet<string>(expectedAgentUserIds, StringComparer.Ordinal);

        if (dataset.Properties.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} Properties, found {dataset.Properties.Count}.");
        if (dataset.Leads.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} Leads, found {dataset.Leads.Count}.");
        if (dataset.BuyerInquiries.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} BuyerInquiries, found {dataset.BuyerInquiries.Count}.");
        if (dataset.PropertySubmissions.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} PropertySubmissions, found {dataset.PropertySubmissions.Count}.");
        if (dataset.CustomerInteractions.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} CustomerInteractions, found {dataset.CustomerInteractions.Count}.");
        if (dataset.FollowUpActivities.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} FollowUpActivities, found {dataset.FollowUpActivities.Count}.");
        if (dataset.ViewingAppointments.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} ViewingAppointments, found {dataset.ViewingAppointments.Count}.");
        if (dataset.SalesOpportunities.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} SalesOpportunities, found {dataset.SalesOpportunities.Count}.");
        if (dataset.Offers.Count != RecordsPerModule)
            errors.Add($"Expected {RecordsPerModule} Offers, found {dataset.Offers.Count}.");

        var propertySet = new HashSet<Property>(ReferenceEqualityComparer.Instance);
        var propertyCodes = new HashSet<string>(StringComparer.Ordinal);
        var propertyAgentCounts = InitAgentCounts(expectedAgentUserIds);

        foreach (var p in dataset.Properties)
        {
            propertySet.Add(p);
            ValidateRequiredMaxLength(p.PropertyCode, 50, "Property.PropertyCode", errors);
            ValidateRequiredMaxLength(p.PropertyName, 200, "Property.PropertyName", errors);
            ValidateRequiredMaxLength(p.PropertyType, 50, "Property.PropertyType", errors);
            ValidateRequiredMaxLength(p.Address, 300, "Property.Address", errors);
            ValidateOptionalMaxLength(p.Description, 2000, "Property.Description", errors);
            ValidateOptionalMaxLength(p.ReviewNotes, 1000, "Property.ReviewNotes", errors);
            ValidateOptionalMaxLength(p.RejectionReason, 1000, "Property.RejectionReason", errors);
            ValidatePositiveMoney(p.Price, "Property.Price", errors);

            if (!propertyCodes.Add(p.PropertyCode))
                errors.Add($"Duplicate PropertyCode '{p.PropertyCode}'.");
            if (!p.PropertyCode.StartsWith(PropertyCodePrefix, StringComparison.Ordinal))
                errors.Add($"PropertyCode '{p.PropertyCode}' must start with '{PropertyCodePrefix}'.");
            if (!ValidListingStatuses.Contains(p.ListingStatus))
                errors.Add($"Invalid Property.ListingStatus '{p.ListingStatus}'.");
            if (p.AssignedAgentUserId is null || !agentSet.Contains(p.AssignedAgentUserId))
                errors.Add($"Property '{p.PropertyCode}' has invalid AssignedAgentUserId.");
            else
                propertyAgentCounts[p.AssignedAgentUserId]++;

            ValidatePropertyLifecycle(p, expectedAdminUserId, errors);
        }

        var leadSet = new HashSet<Lead>(ReferenceEqualityComparer.Instance);
        var leadCodes = new HashSet<string>(StringComparer.Ordinal);
        var leadAgentCounts = InitAgentCounts(expectedAgentUserIds);

        foreach (var l in dataset.Leads)
        {
            leadSet.Add(l);
            ValidateRequiredMaxLength(l.LeadCode, 50, "Lead.LeadCode", errors);
            ValidateRequiredMaxLength(l.FirstName, 100, "Lead.FirstName", errors);
            ValidateOptionalMaxLength(l.MiddleName, 100, "Lead.MiddleName", errors);
            ValidateRequiredMaxLength(l.LastName, 100, "Lead.LastName", errors);
            ValidateOptionalMaxLength(l.Email, 256, "Lead.Email", errors);
            ValidateOptionalMaxLength(l.PhoneNumber, 30, "Lead.PhoneNumber", errors);
            ValidateOptionalMaxLength(l.Source, 50, "Lead.Source", errors);
            ValidateOptionalMaxLength(l.Notes, 1000, "Lead.Notes", errors);

            if (!leadCodes.Add(l.LeadCode))
                errors.Add($"Duplicate LeadCode '{l.LeadCode}'.");
            if (!l.LeadCode.StartsWith(LeadCodePrefix, StringComparison.Ordinal))
                errors.Add($"LeadCode '{l.LeadCode}' must start with '{LeadCodePrefix}'.");
            if (!ValidLeadTypes.Contains(l.LeadType))
                errors.Add($"Invalid Lead.LeadType '{l.LeadType}'.");
            if (!ValidLeadStatuses.Contains(l.Status))
                errors.Add($"Invalid Lead.Status '{l.Status}'.");
            if (string.IsNullOrWhiteSpace(l.Email) && string.IsNullOrWhiteSpace(l.PhoneNumber))
                errors.Add($"Lead '{l.LeadCode}' must have Email or PhoneNumber.");
            if (!string.IsNullOrWhiteSpace(l.Email) && !EmailValidator.IsValid(l.Email))
                errors.Add($"Lead '{l.LeadCode}' has invalid Email '{l.Email}'.");
            if (l.AssignedAgentUserId is null || !agentSet.Contains(l.AssignedAgentUserId))
                errors.Add($"Lead '{l.LeadCode}' has invalid AssignedAgentUserId.");
            else
                leadAgentCounts[l.AssignedAgentUserId]++;
        }

        var inquiryMarkers = new HashSet<string>(StringComparer.Ordinal);
        var inquiryAgentCounts = InitAgentCounts(expectedAgentUserIds);
        foreach (var bi in dataset.BuyerInquiries)
        {
            if (bi.Lead is null || !leadSet.Contains(bi.Lead))
            {
                errors.Add("BuyerInquiry must reference a dataset Lead.");
                continue;
            }

            if (!bi.Lead.IsActive || bi.Lead.LeadType != LeadTypes.Buyer)
                errors.Add($"BuyerInquiry must belong to an active Buyer lead (found {bi.Lead.LeadCode}).");
            if (bi.Lead.Status is LeadStatuses.Closed or LeadStatuses.Lost)
                errors.Add($"BuyerInquiry cannot belong to a {bi.Lead.Status} lead ({bi.Lead.LeadCode}).");

            if (bi.Lead.AssignedAgentUserId is not null && inquiryAgentCounts.ContainsKey(bi.Lead.AssignedAgentUserId))
                inquiryAgentCounts[bi.Lead.AssignedAgentUserId]++;

            if (bi.Property is not null)
            {
                if (!propertySet.Contains(bi.Property) || !IsAgentEligibleProperty(bi.Property))
                    errors.Add($"BuyerInquiry linked to ineligible Property '{bi.Property.PropertyCode}'.");
            }

            ValidateOptionalMaxLength(bi.PreferredPropertyType, 50, "BuyerInquiry.PreferredPropertyType", errors);
            ValidateOptionalMaxLength(bi.PreferredLocation, 200, "BuyerInquiry.PreferredLocation", errors);
            ValidateOptionalMaxLength(bi.Message, 1000, "BuyerInquiry.Message", errors);
            if (bi.MinBudget.HasValue) ValidatePositiveMoney(bi.MinBudget.Value, "BuyerInquiry.MinBudget", errors);
            if (bi.MaxBudget.HasValue) ValidatePositiveMoney(bi.MaxBudget.Value, "BuyerInquiry.MaxBudget", errors);
            if (bi.MinBudget.HasValue && bi.MaxBudget.HasValue && bi.MinBudget > bi.MaxBudget)
                errors.Add("BuyerInquiry MinBudget exceeds MaxBudget.");
            if (bi.InquiryDate > utcNow)
                errors.Add("BuyerInquiry InquiryDate cannot be in the future.");

            var marker = ExtractBracketMarker(bi.Message, BuyerInquiryMarkerPrefix);
            if (marker is null || !inquiryMarkers.Add(marker))
                errors.Add($"Missing or duplicate BuyerInquiry marker '{marker ?? "<null>"}'.");
        }

        var submissionMarkers = new HashSet<string>(StringComparer.Ordinal);
        var submissionAgentCounts = InitAgentCounts(expectedAgentUserIds);
        foreach (var ps in dataset.PropertySubmissions)
        {
            if (ps.Lead is null || !leadSet.Contains(ps.Lead))
            {
                errors.Add("PropertySubmission must reference a dataset Lead.");
                continue;
            }

            if (!ps.Lead.IsActive || ps.Lead.LeadType != LeadTypes.Seller)
                errors.Add($"PropertySubmission must belong to an active Seller lead (found {ps.Lead.LeadCode}).");
            if (!ValidSubmissionStatuses.Contains(ps.Status))
                errors.Add($"Invalid PropertySubmission.Status '{ps.Status}'.");
            if (ps.Lead.Status == LeadStatuses.Closed && ps.Status != PropertySubmissionStatuses.Accepted)
                errors.Add($"Closed Seller lead {ps.Lead.LeadCode} cannot have non-Accepted submission.");
            if (ps.Lead.Status == LeadStatuses.Lost && ps.Status != PropertySubmissionStatuses.Rejected)
                errors.Add($"Lost Seller lead {ps.Lead.LeadCode} cannot have non-Rejected submission.");

            if (ps.Lead.AssignedAgentUserId is not null && submissionAgentCounts.ContainsKey(ps.Lead.AssignedAgentUserId))
                submissionAgentCounts[ps.Lead.AssignedAgentUserId]++;

            ValidateRequiredMaxLength(ps.PropertyName, 200, "PropertySubmission.PropertyName", errors);
            ValidateRequiredMaxLength(ps.PropertyType, 50, "PropertySubmission.PropertyType", errors);
            ValidateRequiredMaxLength(ps.Address, 300, "PropertySubmission.Address", errors);
            ValidateOptionalMaxLength(ps.Description, 1000, "PropertySubmission.Description", errors);
            ValidatePositiveMoney(ps.AskingPrice, "PropertySubmission.AskingPrice", errors);
            if (ps.SubmittedAt > utcNow)
                errors.Add("PropertySubmission SubmittedAt cannot be in the future.");

            var marker = ExtractBracketMarker(ps.Description, PropertySubmissionMarkerPrefix);
            if (marker is null || !submissionMarkers.Add(marker))
                errors.Add($"Missing or duplicate PropertySubmission marker '{marker ?? "<null>"}'.");
        }

        var interactionMarkers = new HashSet<string>(StringComparer.Ordinal);
        var interactionAgentCounts = InitAgentCounts(expectedAgentUserIds);
        foreach (var ci in dataset.CustomerInteractions)
        {
            if (ci.Lead is null || !leadSet.Contains(ci.Lead))
            {
                errors.Add("CustomerInteraction must reference a dataset Lead.");
                continue;
            }

            if (!ValidInteractionTypes.Contains(ci.InteractionType))
                errors.Add($"Invalid CustomerInteraction.InteractionType '{ci.InteractionType}'.");
            if (!string.Equals(ci.RecordedByUserId, ci.Lead.AssignedAgentUserId, StringComparison.Ordinal))
                errors.Add($"CustomerInteraction RecordedByUserId does not match Lead {ci.Lead.LeadCode} AssignedAgentUserId.");
            else if (ci.RecordedByUserId is not null && interactionAgentCounts.ContainsKey(ci.RecordedByUserId))
                interactionAgentCounts[ci.RecordedByUserId]++;

            ValidateOptionalMaxLength(ci.Subject, 200, "CustomerInteraction.Subject", errors);
            ValidateRequiredMaxLength(ci.Notes, 2000, "CustomerInteraction.Notes", errors);
            ValidateOptionalMaxLength(ci.Outcome, 200, "CustomerInteraction.Outcome", errors);
            if (ci.InteractionDate > utcNow)
                errors.Add("CustomerInteraction InteractionDate cannot be in the future.");

            var marker = ExtractBracketMarker(ci.Notes, CustomerInteractionMarkerPrefix);
            if (marker is null || !interactionMarkers.Add(marker))
                errors.Add($"Missing or duplicate CustomerInteraction marker '{marker ?? "<null>"}'.");
        }

        var followUpMarkers = new HashSet<string>(StringComparer.Ordinal);
        var followUpAgentCounts = InitAgentCounts(expectedAgentUserIds);
        foreach (var fa in dataset.FollowUpActivities)
        {
            if (fa.Lead is null || !leadSet.Contains(fa.Lead))
            {
                errors.Add("FollowUpActivity must reference a dataset Lead.");
                continue;
            }

            if (!ValidFollowUpStatuses.Contains(fa.Status))
                errors.Add($"Invalid FollowUpActivity.Status '{fa.Status}'.");
            if (fa.Status == FollowUpStatuses.Completed && !fa.CompletedAt.HasValue)
                errors.Add("Completed FollowUpActivity must have CompletedAt.");
            if (fa.Status != FollowUpStatuses.Completed && fa.CompletedAt.HasValue)
                errors.Add($"Non-Completed FollowUpActivity ({fa.Status}) must have CompletedAt == null.");
            if (fa.Lead.Status is LeadStatuses.Closed or LeadStatuses.Lost && fa.Status == FollowUpStatuses.Pending)
                errors.Add($"Closed/Lost lead {fa.Lead.LeadCode} cannot have Pending follow-up.");
            if (!string.Equals(fa.AssignedAgentUserId, fa.Lead.AssignedAgentUserId, StringComparison.Ordinal))
                errors.Add($"FollowUpActivity AssignedAgentUserId does not match Lead {fa.Lead.LeadCode}.");
            else if (fa.AssignedAgentUserId is not null && followUpAgentCounts.ContainsKey(fa.AssignedAgentUserId))
                followUpAgentCounts[fa.AssignedAgentUserId]++;

            ValidateRequiredMaxLength(fa.Title, 200, "FollowUpActivity.Title", errors);
            ValidateOptionalMaxLength(fa.Description, 1000, "FollowUpActivity.Description", errors);

            var marker = ExtractBracketMarker(fa.Description, FollowUpMarkerPrefix);
            if (marker is null || !followUpMarkers.Add(marker))
                errors.Add($"Missing or duplicate FollowUpActivity marker '{marker ?? "<null>"}'.");
        }

        var appointmentMarkers = new HashSet<string>(StringComparer.Ordinal);
        var appointmentAgentCounts = InitAgentCounts(expectedAgentUserIds);
        var wonProperties = new HashSet<Property>(
            dataset.SalesOpportunities
                .Where(so => so.IsActive && so.Stage == SalesOpportunityStages.Won)
                .Select(so => so.Property),
            ReferenceEqualityComparer.Instance);

        var activeAppointments = new List<ViewingAppointment>();
        foreach (var va in dataset.ViewingAppointments)
        {
            if (va.Lead is null || !leadSet.Contains(va.Lead) || va.Property is null || !propertySet.Contains(va.Property))
            {
                errors.Add("ViewingAppointment must reference dataset Lead and Property.");
                continue;
            }

            if (!ValidAppointmentStatuses.Contains(va.Status))
                errors.Add($"Invalid ViewingAppointment.Status '{va.Status}'.");
            if (va.ScheduledEndAt <= va.ScheduledStartAt)
                errors.Add("ViewingAppointment ScheduledEndAt must be greater than ScheduledStartAt.");
            if (!va.Lead.IsActive || va.Lead.LeadType != LeadTypes.Buyer)
                errors.Add($"ViewingAppointment requires active Buyer lead (found {va.Lead.LeadCode}).");
            if (!IsAgentEligibleProperty(va.Property))
                errors.Add($"ViewingAppointment requires Approved or Published active property (found {va.Property.PropertyCode}).");
            if (!string.Equals(va.AssignedAgentUserId, va.Lead.AssignedAgentUserId, StringComparison.Ordinal))
                errors.Add($"ViewingAppointment AssignedAgentUserId does not match Lead {va.Lead.LeadCode}.");
            else if (appointmentAgentCounts.ContainsKey(va.AssignedAgentUserId))
                appointmentAgentCounts[va.AssignedAgentUserId]++;

            if (va.Status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed)
            {
                activeAppointments.Add(va);
                if (va.Lead.Status is LeadStatuses.Closed or LeadStatuses.Lost)
                    errors.Add($"Active ViewingAppointment cannot use {va.Lead.Status} lead {va.Lead.LeadCode}.");
                if (wonProperties.Contains(va.Property))
                    errors.Add($"Active ViewingAppointment cannot target Won property {va.Property.PropertyCode}.");
                if (va.CompletedAt.HasValue || va.CancelledAt.HasValue || va.CancellationReason is not null)
                    errors.Add($"Active ViewingAppointment ({va.Status}) cannot have completion/cancellation metadata.");
            }
            else if (va.Status == ViewingAppointmentStatuses.Completed)
            {
                if (!va.CompletedAt.HasValue || va.CancelledAt.HasValue || va.CancellationReason is not null)
                    errors.Add("Completed ViewingAppointment requires CompletedAt and null cancellation metadata.");
            }
            else if (va.Status == ViewingAppointmentStatuses.Cancelled)
            {
                if (!va.CancelledAt.HasValue || string.IsNullOrWhiteSpace(va.CancellationReason) || va.CompletedAt.HasValue)
                    errors.Add("Cancelled ViewingAppointment requires CancelledAt, CancellationReason, and null CompletedAt.");
            }
            else if (va.Status == ViewingAppointmentStatuses.NoShow)
            {
                if (va.CompletedAt.HasValue || va.CancelledAt.HasValue || va.CancellationReason is not null)
                    errors.Add("NoShow ViewingAppointment must have null CompletedAt and null cancellation metadata.");
            }

            ValidateOptionalMaxLength(va.Notes, 1000, "ViewingAppointment.Notes", errors);
            ValidateOptionalMaxLength(va.OutcomeNotes, 1000, "ViewingAppointment.OutcomeNotes", errors);
            ValidateOptionalMaxLength(va.CancellationReason, 500, "ViewingAppointment.CancellationReason", errors);

            var marker = ExtractBracketMarker(va.Notes, ViewingAppointmentMarkerPrefix);
            if (marker is null || !appointmentMarkers.Add(marker))
                errors.Add($"Missing or duplicate ViewingAppointment marker '{marker ?? "<null>"}'.");
        }

        // Check active appointment overlaps per Property and per Agent.
        for (var i = 0; i < activeAppointments.Count; i++)
        {
            for (var j = i + 1; j < activeAppointments.Count; j++)
            {
                var a = activeAppointments[i];
                var b = activeAppointments[j];
                if (a.ScheduledStartAt < b.ScheduledEndAt && a.ScheduledEndAt > b.ScheduledStartAt)
                {
                    if (ReferenceEquals(a.Property, b.Property))
                        errors.Add($"Overlapping active ViewingAppointments for Property {a.Property.PropertyCode}.");
                    if (string.Equals(a.AssignedAgentUserId, b.AssignedAgentUserId, StringComparison.Ordinal))
                        errors.Add($"Overlapping active ViewingAppointments for Agent '{a.AssignedAgentUserId}'.");
                }
            }
        }

        var oppSet = new HashSet<SalesOpportunity>(ReferenceEqualityComparer.Instance);
        var oppCodes = new HashSet<string>(StringComparer.Ordinal);
        var oppAgentCounts = InitAgentCounts(expectedAgentUserIds);
        var openLeadPropPairs = new HashSet<(Lead, Property)>();
        var wonPropCheck = new HashSet<Property>(ReferenceEqualityComparer.Instance);

        foreach (var so in dataset.SalesOpportunities)
        {
            oppSet.Add(so);
            ValidateRequiredMaxLength(so.OpportunityCode, 50, "SalesOpportunity.OpportunityCode", errors);
            ValidateRequiredMaxLength(so.Title, 200, "SalesOpportunity.Title", errors);
            ValidateOptionalMaxLength(so.Notes, 1000, "SalesOpportunity.Notes", errors);
            ValidateOptionalMaxLength(so.LossReason, 500, "SalesOpportunity.LossReason", errors);
            ValidateOptionalMaxLength(so.OutcomeNotes, 1000, "SalesOpportunity.OutcomeNotes", errors);
            ValidateOptionalMaxLength(so.CancellationReason, 500, "SalesOpportunity.CancellationReason", errors);

            if (!oppCodes.Add(so.OpportunityCode))
                errors.Add($"Duplicate OpportunityCode '{so.OpportunityCode}'.");
            if (!so.OpportunityCode.StartsWith(OpportunityCodePrefix, StringComparison.Ordinal))
                errors.Add($"OpportunityCode '{so.OpportunityCode}' must start with '{OpportunityCodePrefix}'.");
            if (!ValidOpportunityStages.Contains(so.Stage))
                errors.Add($"Invalid SalesOpportunity.Stage '{so.Stage}'.");
            if (so.EstimatedValue.HasValue)
                ValidatePositiveMoney(so.EstimatedValue.Value, "SalesOpportunity.EstimatedValue", errors);
            if (so.Lead is null || !leadSet.Contains(so.Lead) || so.Property is null || !propertySet.Contains(so.Property))
            {
                errors.Add($"SalesOpportunity '{so.OpportunityCode}' must reference dataset Lead and Property.");
                continue;
            }

            if (!so.Lead.IsActive || so.Lead.LeadType != LeadTypes.Buyer)
                errors.Add($"SalesOpportunity '{so.OpportunityCode}' requires active Buyer lead.");
            if (!IsAgentEligibleProperty(so.Property))
                errors.Add($"SalesOpportunity '{so.OpportunityCode}' requires active Approved/Published property.");
            if (!string.Equals(so.AssignedAgentUserId, so.Lead.AssignedAgentUserId, StringComparison.Ordinal))
                errors.Add($"SalesOpportunity '{so.OpportunityCode}' AssignedAgentUserId does not match Lead.");
            else if (oppAgentCounts.ContainsKey(so.AssignedAgentUserId))
                oppAgentCounts[so.AssignedAgentUserId]++;

            // Check constraints: CK_SalesOpportunities_Cancellation and CK_SalesOpportunities_ClosedOutcome
            if (so.Stage == SalesOpportunityStages.Cancelled)
            {
                if (!so.CancelledAt.HasValue || string.IsNullOrWhiteSpace(so.CancellationReason))
                    errors.Add($"Cancelled opportunity '{so.OpportunityCode}' requires CancelledAt and CancellationReason.");
                if (so.ClosedAt.HasValue || so.ClosedAmount.HasValue || so.LossReason is not null || so.OutcomeNotes is not null)
                    errors.Add($"Cancelled opportunity '{so.OpportunityCode}' must have null ClosedAt, ClosedAmount, LossReason, and OutcomeNotes.");
            }
            else if (so.CancelledAt.HasValue)
            {
                errors.Add($"Non-cancelled opportunity '{so.OpportunityCode}' must have CancelledAt == null.");
            }

            if (so.Stage == SalesOpportunityStages.Won)
            {
                if (!so.ClosedAt.HasValue || !so.ClosedAmount.HasValue || so.ClosedAmount.Value <= 0 || so.LossReason is not null)
                    errors.Add($"Won opportunity '{so.OpportunityCode}' violates ClosedOutcome check constraint.");
                else
                    ValidatePositiveMoney(so.ClosedAmount.Value, "SalesOpportunity.ClosedAmount", errors);

                if (so.IsActive && !wonPropCheck.Add(so.Property))
                    errors.Add($"Duplicate active Won opportunity for Property '{so.Property.PropertyCode}'.");
            }
            else if (so.Stage == SalesOpportunityStages.Lost)
            {
                if (!so.ClosedAt.HasValue || so.ClosedAmount.HasValue || string.IsNullOrWhiteSpace(so.LossReason))
                    errors.Add($"Lost opportunity '{so.OpportunityCode}' violates ClosedOutcome check constraint.");
            }
            else
            {
                if (so.ClosedAt.HasValue || so.ClosedAmount.HasValue || so.LossReason is not null || so.OutcomeNotes is not null)
                    errors.Add($"Non-Won/Lost opportunity '{so.OpportunityCode}' must have null ClosedAt, ClosedAmount, LossReason, and OutcomeNotes.");
            }

            if (so.IsActive && OpenOpportunityStages.Contains(so.Stage))
            {
                if (so.Lead.Status is LeadStatuses.Closed or LeadStatuses.Lost)
                    errors.Add($"Open opportunity '{so.OpportunityCode}' cannot belong to {so.Lead.Status} lead.");
                if (wonProperties.Contains(so.Property))
                    errors.Add($"Open opportunity '{so.OpportunityCode}' cannot target Won property '{so.Property.PropertyCode}'.");
                if (!openLeadPropPairs.Add((so.Lead, so.Property)))
                    errors.Add($"Duplicate open opportunity for Lead '{so.Lead.LeadCode}' and Property '{so.Property.PropertyCode}'.");
            }
        }

        var offerMarkers = new HashSet<string>(StringComparer.Ordinal);
        var offerAgentCounts = InitAgentCounts(expectedAgentUserIds);
        var oppWithSubmittedOffer = new HashSet<SalesOpportunity>(ReferenceEqualityComparer.Instance);
        var oppWithAcceptedOffer = new HashSet<SalesOpportunity>(ReferenceEqualityComparer.Instance);
        var offersByOpp = new Dictionary<SalesOpportunity, List<Offer>>(ReferenceEqualityComparer.Instance);

        foreach (var o in dataset.Offers)
        {
            if (o.SalesOpportunity is null || !oppSet.Contains(o.SalesOpportunity))
            {
                errors.Add("Offer must reference a dataset SalesOpportunity.");
                continue;
            }

            if (!offersByOpp.TryGetValue(o.SalesOpportunity, out var oppOffers))
            {
                oppOffers = new List<Offer>();
                offersByOpp[o.SalesOpportunity] = oppOffers;
            }
            oppOffers.Add(o);

            if (offerAgentCounts.ContainsKey(o.SalesOpportunity.AssignedAgentUserId))
                offerAgentCounts[o.SalesOpportunity.AssignedAgentUserId]++;

            if (!ValidOfferStatuses.Contains(o.Status))
                errors.Add($"Invalid Offer.Status '{o.Status}'.");
            ValidatePositiveMoney(o.OfferAmount, "Offer.OfferAmount", errors);
            ValidateOptionalMaxLength(o.FinancingType, 50, "Offer.FinancingType", errors);
            ValidateOptionalMaxLength(o.TermsAndConditions, 2000, "Offer.TermsAndConditions", errors);
            ValidateOptionalMaxLength(o.DecisionNotes, 1000, "Offer.DecisionNotes", errors);
            ValidateOptionalMaxLength(o.WithdrawalReason, 500, "Offer.WithdrawalReason", errors);

            if (o.ExpirationDate.HasValue && o.ProposedClosingDate.HasValue && o.ProposedClosingDate.Value < o.ExpirationDate.Value)
                errors.Add("Offer ProposedClosingDate cannot precede ExpirationDate.");

            // Check constraints: SubmittedTimestamp, DecisionTimestamp, WithdrawalTimestamp
            if (o.Status == OfferStatuses.Draft && o.SubmittedAt.HasValue)
                errors.Add("Draft Offer must have SubmittedAt == null.");
            if (o.Status is OfferStatuses.Submitted or OfferStatuses.Accepted or OfferStatuses.Rejected or OfferStatuses.Expired && !o.SubmittedAt.HasValue)
                errors.Add($"Offer with status '{o.Status}' requires SubmittedAt != null.");
            if (o.Status is OfferStatuses.Accepted or OfferStatuses.Rejected && !o.RespondedAt.HasValue)
                errors.Add($"Offer with status '{o.Status}' requires RespondedAt != null.");
            if (o.Status is not (OfferStatuses.Accepted or OfferStatuses.Rejected) && o.RespondedAt.HasValue)
                errors.Add($"Offer with status '{o.Status}' must have RespondedAt == null.");
            if (o.Status is OfferStatuses.Accepted or OfferStatuses.Rejected &&
                o.SubmittedAt.HasValue &&
                o.RespondedAt.HasValue &&
                o.RespondedAt.Value <= o.SubmittedAt.Value)
            {
                errors.Add($"Offer with status '{o.Status}' must have RespondedAt later than SubmittedAt.");
            }
            if (o.Status == OfferStatuses.Withdrawn && !o.WithdrawnAt.HasValue)
                errors.Add("Withdrawn Offer requires WithdrawnAt != null.");
            if (o.Status != OfferStatuses.Withdrawn && o.WithdrawnAt.HasValue)
                errors.Add($"Non-Withdrawn Offer ({o.Status}) must have WithdrawnAt == null.");

            // Lifecycle consistency checks
            if (o.Status == OfferStatuses.Submitted)
            {
                if (o.IsActive && !oppWithSubmittedOffer.Add(o.SalesOpportunity))
                    errors.Add($"Duplicate active Submitted Offer on '{o.SalesOpportunity.OpportunityCode}'.");
                if (o.SalesOpportunity.Stage != SalesOpportunityStages.Negotiation)
                    errors.Add($"Submitted Offer must sit on a Negotiation opportunity (found '{o.SalesOpportunity.Stage}').");
                if (o.ExpirationDate.HasValue && o.ExpirationDate.Value < todayUtc)
                    errors.Add($"Submitted Offer on '{o.SalesOpportunity.OpportunityCode}' cannot have past ExpirationDate.");
            }
            else if (o.Status == OfferStatuses.Accepted)
            {
                if (o.IsActive && !oppWithAcceptedOffer.Add(o.SalesOpportunity))
                    errors.Add($"Duplicate active Accepted Offer on '{o.SalesOpportunity.OpportunityCode}'.");
                if (o.SalesOpportunity.Stage != SalesOpportunityStages.Won)
                    errors.Add($"Accepted Offer must sit on a Won opportunity (found '{o.SalesOpportunity.Stage}').");
                if (o.SalesOpportunity.ClosedAmount != o.OfferAmount)
                    errors.Add($"Accepted Offer amount ({o.OfferAmount}) must match Won opportunity ClosedAmount ({o.SalesOpportunity.ClosedAmount}).");
                if (!o.RespondedAt.HasValue ||
                    !o.SalesOpportunity.ClosedAt.HasValue ||
                    o.RespondedAt.Value != o.SalesOpportunity.ClosedAt.Value)
                {
                    errors.Add(
                        $"Accepted Offer RespondedAt ({o.RespondedAt:O}) must match Won opportunity '{o.SalesOpportunity.OpportunityCode}' ClosedAt ({o.SalesOpportunity.ClosedAt:O}).");
                }
            }
            else if (o.Status == OfferStatuses.Expired)
            {
                if (!o.ExpirationDate.HasValue || o.ExpirationDate.Value >= todayUtc)
                    errors.Add($"Expired Offer on '{o.SalesOpportunity.OpportunityCode}' must have ExpirationDate strictly before today UTC.");
            }
            else if (o.Status == OfferStatuses.Rejected && string.IsNullOrWhiteSpace(o.DecisionNotes))
            {
                errors.Add("Rejected Offer requires DecisionNotes.");
            }
            else if (o.Status == OfferStatuses.Withdrawn && string.IsNullOrWhiteSpace(o.WithdrawalReason))
            {
                errors.Add("Withdrawn Offer requires WithdrawalReason.");
            }

            if (o.SalesOpportunity.Stage == SalesOpportunityStages.Cancelled &&
                ((o.IsActive && o.Status != OfferStatuses.Draft && o.Status != OfferStatuses.Withdrawn) || o.SubmittedAt.HasValue))
            {
                errors.Add($"Cancelled opportunity '{o.SalesOpportunity.OpportunityCode}' cannot have formally submitted offer history.");
            }

            var marker = ExtractBracketMarker(o.TermsAndConditions, OfferMarkerPrefix);
            if (marker is null || !offerMarkers.Add(marker))
                errors.Add($"Missing or duplicate Offer marker '{marker ?? "<null>"}'.");
        }

        // Every Won opportunity must have an Accepted offer; Lost opportunities must have no active Submitted offer.
        foreach (var so in dataset.SalesOpportunities)
        {
            var oppOffers = offersByOpp.GetValueOrDefault(so);
            if (so.Stage == SalesOpportunityStages.Won &&
                (oppOffers is null || !oppOffers.Any(o => o.IsActive && o.Status == OfferStatuses.Accepted)))
            {
                errors.Add($"Won opportunity '{so.OpportunityCode}' is missing an active Accepted Offer.");
            }

            if (so.Stage == SalesOpportunityStages.Lost &&
                oppOffers is not null &&
                oppOffers.Any(o => o.IsActive && o.Status == OfferStatuses.Submitted))
            {
                errors.Add($"Lost opportunity '{so.OpportunityCode}' cannot have an active Submitted Offer.");
            }
        }

        ValidateEvenAgentDistribution("Properties", propertyAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("Leads", leadAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("BuyerInquiries", inquiryAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("PropertySubmissions", submissionAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("CustomerInteractions", interactionAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("FollowUpActivities", followUpAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("ViewingAppointments", appointmentAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("SalesOpportunities", oppAgentCounts, expectedAgentUserIds.Count, errors);
        ValidateEvenAgentDistribution("Offers", offerAgentCounts, expectedAgentUserIds.Count, errors);

        return errors;
    }

    public static SeedStateEvaluation EvaluateSeedState(ExistingSeedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var expectedProperties = Enumerable.Range(1, RecordsPerModule).Select(PropertyCodeFor).ToHashSet(StringComparer.Ordinal);
        var expectedLeads = Enumerable.Range(1, RecordsPerModule).Select(LeadCodeFor).ToHashSet(StringComparer.Ordinal);
        var expectedInquiries = Enumerable.Range(1, RecordsPerModule).Select(BuyerInquiryMarkerFor).ToHashSet(StringComparer.Ordinal);
        var expectedSubmissions = Enumerable.Range(1, RecordsPerModule).Select(PropertySubmissionMarkerFor).ToHashSet(StringComparer.Ordinal);
        var expectedInteractions = Enumerable.Range(1, RecordsPerModule).Select(CustomerInteractionMarkerFor).ToHashSet(StringComparer.Ordinal);
        var expectedFollowUps = Enumerable.Range(1, RecordsPerModule).Select(FollowUpMarkerFor).ToHashSet(StringComparer.Ordinal);
        var expectedAppointments = Enumerable.Range(1, RecordsPerModule).Select(ViewingAppointmentMarkerFor).ToHashSet(StringComparer.Ordinal);
        var expectedOpps = Enumerable.Range(1, RecordsPerModule).Select(OpportunityCodeFor).ToHashSet(StringComparer.Ordinal);
        var expectedOffers = Enumerable.Range(1, RecordsPerModule).Select(OfferMarkerFor).ToHashSet(StringComparer.Ordinal);

        var evaluations = new List<ModuleSeedEvaluation>(ModuleCount)
        {
            EvaluateModule("Properties", snapshot.PropertyCodes, expectedProperties),
            EvaluateModule("Leads", snapshot.LeadCodes, expectedLeads),
            EvaluateModule("BuyerInquiries", snapshot.BuyerInquiryMarkers, expectedInquiries),
            EvaluateModule("PropertySubmissions", snapshot.PropertySubmissionMarkers, expectedSubmissions),
            EvaluateModule("CustomerInteractions", snapshot.CustomerInteractionMarkers, expectedInteractions),
            EvaluateModule("FollowUpActivities", snapshot.FollowUpMarkers, expectedFollowUps),
            EvaluateModule("ViewingAppointments", snapshot.ViewingAppointmentMarkers, expectedAppointments),
            EvaluateModule("SalesOpportunities", snapshot.OpportunityCodes, expectedOpps),
            EvaluateModule("Offers", snapshot.OfferMarkers, expectedOffers)
        };

        if (evaluations.All(m => m.MatchedCount == 0))
        {
            return new SeedStateEvaluation
            {
                State = SeedStateKind.NotSeeded,
                Modules = evaluations,
                DiagnosticMessages = Array.Empty<string>()
            };
        }

        if (evaluations.All(m => m.IsCompleteAndConsistent))
        {
            return new SeedStateEvaluation
            {
                State = SeedStateKind.AlreadySeeded,
                Modules = evaluations,
                DiagnosticMessages = Array.Empty<string>()
            };
        }

        var diagnostics = evaluations
            .Where(m => !m.IsCompleteAndConsistent)
            .Select(m =>
                $"{m.ModuleName}: found {m.MatchedCount}/{m.ExpectedCount} seeded record(s) " +
                $"(missing={m.MissingCount}, duplicates={m.DuplicateCount}, unexpected={m.UnexpectedCount}).")
            .ToList();

        return new SeedStateEvaluation
        {
            State = SeedStateKind.IncompleteOrInconsistent,
            Modules = evaluations,
            DiagnosticMessages = diagnostics
        };
    }

    private static ModuleSeedEvaluation EvaluateModule(
        string moduleName,
        IReadOnlyList<string> actualMarkers,
        HashSet<string> expectedMarkers)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = 0;
        var unexpected = 0;

        foreach (var raw in actualMarkers)
        {
            var marker = raw?.Trim();
            if (string.IsNullOrEmpty(marker) || !expectedMarkers.Contains(marker))
            {
                unexpected++;
                continue;
            }

            if (!seen.Add(marker))
            {
                duplicates++;
            }
        }

        var missing = expectedMarkers.Count - seen.Count;
        var isComplete = actualMarkers.Count == RecordsPerModule &&
                         missing == 0 &&
                         duplicates == 0 &&
                         unexpected == 0;

        return new ModuleSeedEvaluation(
            moduleName,
            actualMarkers.Count,
            RecordsPerModule,
            missing,
            duplicates,
            unexpected,
            isComplete);
    }

    private static void ValidatePropertyLifecycle(
        Property p,
        string expectedAdminUserId,
        List<string> errors)
    {
        switch (p.ListingStatus)
        {
            case PropertyListingStatuses.Draft:
                if (p.SubmittedForReviewAt.HasValue || p.ReviewedByUserId is not null || p.ReviewedAt.HasValue ||
                    p.ReviewNotes is not null || p.RejectionReason is not null || p.PublishedAt.HasValue)
                {
                    errors.Add($"Draft property '{p.PropertyCode}' must not carry review or publish metadata.");
                }
                break;

            case PropertyListingStatuses.PendingReview:
                if (!p.SubmittedForReviewAt.HasValue || p.ReviewedByUserId is not null || p.ReviewedAt.HasValue ||
                    p.ReviewNotes is not null || p.RejectionReason is not null || p.PublishedAt.HasValue)
                {
                    errors.Add($"PendingReview property '{p.PropertyCode}' requires SubmittedForReviewAt and null review/publish metadata.");
                }
                break;

            case PropertyListingStatuses.Approved:
                if (!p.SubmittedForReviewAt.HasValue || !p.ReviewedAt.HasValue ||
                    !string.Equals(p.ReviewedByUserId, expectedAdminUserId, StringComparison.Ordinal) ||
                    p.RejectionReason is not null || p.PublishedAt.HasValue)
                {
                    errors.Add($"Approved property '{p.PropertyCode}' has inconsistent review/publish metadata.");
                }
                break;

            case PropertyListingStatuses.Rejected:
                if (!p.SubmittedForReviewAt.HasValue || !p.ReviewedAt.HasValue ||
                    !string.Equals(p.ReviewedByUserId, expectedAdminUserId, StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(p.RejectionReason) || p.PublishedAt.HasValue)
                {
                    errors.Add($"Rejected property '{p.PropertyCode}' requires Reviewer, RejectionReason, and null PublishedAt.");
                }
                break;

            case PropertyListingStatuses.Published:
                if (!p.SubmittedForReviewAt.HasValue || !p.ReviewedAt.HasValue || !p.PublishedAt.HasValue ||
                    !string.Equals(p.ReviewedByUserId, expectedAdminUserId, StringComparison.Ordinal) ||
                    p.RejectionReason is not null)
                {
                    errors.Add($"Published property '{p.PropertyCode}' requires review and publication metadata.");
                }
                break;

            case PropertyListingStatuses.Unpublished:
                if (!p.SubmittedForReviewAt.HasValue || !p.ReviewedAt.HasValue ||
                    !string.Equals(p.ReviewedByUserId, expectedAdminUserId, StringComparison.Ordinal) ||
                    p.RejectionReason is not null || p.PublishedAt.HasValue)
                {
                    errors.Add($"Unpublished property '{p.PropertyCode}' has inconsistent review/publish metadata.");
                }
                break;
        }
    }

    private static bool IsAgentEligibleProperty(Property p) =>
        p.IsActive &&
        (p.ListingStatus == PropertyListingStatuses.Approved ||
         p.ListingStatus == PropertyListingStatuses.Published);

    private static Dictionary<string, int> InitAgentCounts(IReadOnlyList<string> agentIds)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in agentIds)
        {
            counts[id] = 0;
        }
        return counts;
    }

    private static void ValidateEvenAgentDistribution(
        string moduleName,
        Dictionary<string, int> counts,
        int agentCount,
        List<string> errors)
    {
        var expectedPerAgent = agentCount > 0 ? RecordsPerModule / agentCount : 0;
        foreach (var kv in counts)
        {
            if (kv.Value != expectedPerAgent)
            {
                errors.Add(
                    $"Module '{moduleName}' expected {expectedPerAgent} records for Agent '{kv.Key}', found {kv.Value}.");
            }
        }
    }

    private static void ValidateRequiredMaxLength(string? value, int maxLength, string fieldName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors.Add($"{fieldName} is required.");
        else if (value.Length > maxLength)
            errors.Add($"{fieldName} exceeds max length {maxLength}.");
    }

    private static void ValidateOptionalMaxLength(string? value, int maxLength, string fieldName, List<string> errors)
    {
        if (value is not null && value.Length > maxLength)
            errors.Add($"{fieldName} exceeds max length {maxLength}.");
    }

    private static void ValidatePositiveMoney(decimal value, string fieldName, List<string> errors)
    {
        if (value <= 0m)
            errors.Add($"{fieldName} must be greater than zero.");
        if (decimal.Round(value, 2) != value)
            errors.Add($"{fieldName} must have at most 2 decimal places.");
    }
}
