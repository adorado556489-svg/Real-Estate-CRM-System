using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RealEstate.desktop.Models;

/// <summary>Filter state used by <see cref="Controllers.AuditLogsController"/> and the Audit Logs view.</summary>
public sealed class AuditLogFilterModel
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
    public bool UseDateRange { get; set; }
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? ActorUserId { get; set; }
    public string? EntityType { get; set; }
    public string? Action { get; set; }
    public string? Search { get; set; }

    public AuditLogFilterModel Clone() => new()
    {
        Page = Page,
        PageSize = PageSize,
        UseDateRange = UseDateRange,
        DateFrom = DateFrom,
        DateTo = DateTo,
        ActorUserId = ActorUserId,
        EntityType = EntityType,
        Action = Action,
        Search = Search,
    };
}

public sealed record AuditLogOptionModel(string Label, string? Code, string? EntityType = null);

public sealed record AuditLogActorOptionModel(string UserId, string DisplayName, string? Email)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(Email)
            ? DisplayName
            : $"{DisplayName} ({Email})";
}

public sealed record AuditLogFieldChangeModel(string FieldLabel, string BeforeValue, string AfterValue);

public sealed class AuditLogSummaryModel
{
    public long AuditLogId { get; init; }
    public string TimestampDisplay { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }
    public string ActorUserId { get; init; } = string.Empty;
    public string ActorDisplay { get; init; } = string.Empty;
    public string? ActorEmail { get; init; }
    public string? ActorRole { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string ActionLabel { get; init; } = string.Empty;
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleLabel { get; init; } = string.Empty;
    public string EntityId { get; init; } = string.Empty;
    public string TargetDisplay { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool HasFieldChanges { get; init; }
}

public sealed class AuditLogDetailModel
{
    public long AuditLogId { get; init; }
    public string TimestampDisplay { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }
    public string ActorDisplay { get; init; } = string.Empty;
    public string? ActorEmail { get; init; }
    public string? ActorRole { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string ActionLabel { get; init; } = string.Empty;
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleLabel { get; init; } = string.Empty;
    public string EntityId { get; init; } = string.Empty;
    public string TargetDisplay { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<AuditLogFieldChangeModel> FieldChanges { get; init; } = Array.Empty<AuditLogFieldChangeModel>();
}

public sealed class AuditLogPageModel
{
    public IReadOnlyList<AuditLogSummaryModel> Items { get; init; } = Array.Empty<AuditLogSummaryModel>();
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = AuditLogFilterModel.DefaultPageSize;
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyList<AuditLogActorOptionModel> AvailableActors { get; init; } = Array.Empty<AuditLogActorOptionModel>();
}

/// <summary>
/// Converts backend audit action codes, module names, timestamps, and JSON snapshots
/// into human-readable presentation models.
/// </summary>
public static class AuditLogPresentationFormatter
{
    private static readonly string[] OrderedEntityTypes =
    [
        "User",
        "Property",
        "Lead",
        "BuyerInquiry",
        "PropertySubmission",
        "CustomerInteraction",
        "FollowUpActivity",
        "ViewingAppointment",
        "SalesOpportunity",
        "Offer",
        "Payment",
        "CommissionRule",
        "Commission",
    ];

    private static readonly IReadOnlyDictionary<string, string> EntityTypeLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["User"] = "Users & Agents",
            ["Property"] = "Properties",
            ["Lead"] = "Leads",
            ["BuyerInquiry"] = "Buyer Inquiries",
            ["PropertySubmission"] = "Property Submissions",
            ["CustomerInteraction"] = "Customer Interactions",
            ["FollowUpActivity"] = "Follow-Up Activities",
            ["ViewingAppointment"] = "Viewing Appointments",
            ["SalesOpportunity"] = "Sales Opportunities",
            ["Offer"] = "Offers",
            ["Payment"] = "Payments",
            ["CommissionRule"] = "Commission Rules",
            ["Commission"] = "Commissions",
        };

    private static readonly (string Code, string Label, string EntityType)[] OrderedActions =
    [
        ("UserCreated", "User Created", "User"),
        ("UserUpdated", "User Updated", "User"),
        ("UserActivated", "User Activated", "User"),
        ("UserDeactivated", "User Deactivated", "User"),
        ("UserPasswordReset", "Password Reset", "User"),
        ("UserUnlocked", "User Unlocked", "User"),

        ("PropertyCreated", "Property Created", "Property"),
        ("PropertyUpdated", "Property Updated", "Property"),
        ("PropertySubmittedForReview", "Submitted for Review", "Property"),
        ("PropertyApproved", "Property Approved", "Property"),
        ("PropertyRejected", "Property Rejected", "Property"),
        ("PropertyPublished", "Property Published", "Property"),
        ("PropertyUnpublished", "Property Unpublished", "Property"),
        ("PropertyArchived", "Property Archived", "Property"),
        ("PropertyRestored", "Property Restored", "Property"),

        ("LeadCreated", "Lead Created", "Lead"),
        ("LeadUpdated", "Lead Updated", "Lead"),
        ("LeadReassigned", "Lead Reassigned", "Lead"),
        ("LeadArchived", "Lead Archived", "Lead"),
        ("LeadRestored", "Lead Restored", "Lead"),
        ("LeadConverted", "Lead Converted", "Lead"),

        ("BuyerInquiryCreated", "Buyer Inquiry Created", "BuyerInquiry"),
        ("BuyerInquiryUpdated", "Buyer Inquiry Updated", "BuyerInquiry"),
        ("BuyerInquiryDeleted", "Buyer Inquiry Deleted", "BuyerInquiry"),

        ("PropertySubmissionCreated", "Property Submission Created", "PropertySubmission"),
        ("PropertySubmissionUpdated", "Property Submission Updated", "PropertySubmission"),
        ("PropertySubmissionStatusChanged", "Submission Status Changed", "PropertySubmission"),
        ("PropertySubmissionDeleted", "Property Submission Deleted", "PropertySubmission"),

        ("CustomerInteractionCreated", "Interaction Logged", "CustomerInteraction"),
        ("CustomerInteractionUpdated", "Interaction Updated", "CustomerInteraction"),
        ("CustomerInteractionDeleted", "Interaction Deleted", "CustomerInteraction"),

        ("FollowUpCreated", "Follow-Up Scheduled", "FollowUpActivity"),
        ("FollowUpUpdated", "Follow-Up Updated", "FollowUpActivity"),
        ("FollowUpStatusChanged", "Follow-Up Status Changed", "FollowUpActivity"),
        ("FollowUpDeleted", "Follow-Up Deleted", "FollowUpActivity"),

        ("AppointmentScheduled", "Appointment Scheduled", "ViewingAppointment"),
        ("AppointmentUpdated", "Appointment Updated", "ViewingAppointment"),
        ("AppointmentRescheduled", "Appointment Rescheduled", "ViewingAppointment"),
        ("AppointmentConfirmed", "Appointment Confirmed", "ViewingAppointment"),
        ("AppointmentCompleted", "Appointment Completed", "ViewingAppointment"),
        ("AppointmentCancelled", "Appointment Cancelled", "ViewingAppointment"),
        ("AppointmentNoShow", "Appointment No-Show", "ViewingAppointment"),

        ("SalesOpportunityCreated", "Opportunity Created", "SalesOpportunity"),
        ("SalesOpportunityUpdated", "Opportunity Updated", "SalesOpportunity"),
        ("SalesOpportunityStageChanged", "Opportunity Stage Changed", "SalesOpportunity"),
        ("SalesOpportunityMarkedLost", "Opportunity Marked Lost", "SalesOpportunity"),
        ("SalesOpportunityCancelled", "Opportunity Cancelled", "SalesOpportunity"),
        ("SalesOpportunityArchived", "Opportunity Archived", "SalesOpportunity"),
        ("SalesOpportunityRestored", "Opportunity Restored", "SalesOpportunity"),

        ("OfferCreated", "Offer Created", "Offer"),
        ("OfferUpdated", "Offer Updated", "Offer"),
        ("OfferSubmitted", "Offer Submitted", "Offer"),
        ("OfferAccepted", "Offer Accepted", "Offer"),
        ("OfferRejected", "Offer Rejected", "Offer"),
        ("OfferWithdrawn", "Offer Withdrawn", "Offer"),
        ("OfferExpired", "Offer Expired", "Offer"),
        ("OfferArchived", "Offer Archived", "Offer"),
        ("OfferRestored", "Offer Restored", "Offer"),

        ("PaymentRecorded", "Payment Recorded", "Payment"),
        ("PaymentVoided", "Payment Voided", "Payment"),
        ("PaymentRefunded", "Payment Refunded", "Payment"),

        ("CommissionRuleCreated", "Commission Rule Created", "CommissionRule"),
        ("CommissionRuleUpdated", "Commission Rule Updated", "CommissionRule"),
        ("CommissionRuleActivated", "Commission Rule Activated", "CommissionRule"),
        ("CommissionRuleDeactivated", "Commission Rule Deactivated", "CommissionRule"),

        ("CommissionCreated", "Commission Created", "Commission"),
        ("CommissionApproved", "Commission Approved", "Commission"),
        ("CommissionMarkedPaid", "Commission Marked Paid", "Commission"),
        ("CommissionCancelled", "Commission Cancelled", "Commission"),
    ];

    private static readonly IReadOnlyDictionary<string, (string Label, string EntityType)> ActionCatalog =
        OrderedActions.ToDictionary(
            x => x.Code,
            x => (x.Label, x.EntityType),
            StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, string> FieldLabelOverrides =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["IsActive"] = "Active Status",
            ["PropertyId"] = "Property ID",
            ["LeadId"] = "Lead ID",
            ["CustomerId"] = "Customer ID",
            ["SalesOpportunityId"] = "Sales Opportunity ID",
            ["AssignedAgentUserId"] = "Assigned Agent",
            ["CreditedAgentUserId"] = "Credited Agent",
            ["OpportunityStage"] = "Opportunity Stage",
        };

    public static IReadOnlyList<AuditLogOptionModel> GetModuleOptions()
    {
        var list = new List<AuditLogOptionModel>(OrderedEntityTypes.Length + 1)
        {
            new("All Modules", null)
        };

        foreach (string entityType in OrderedEntityTypes)
        {
            list.Add(new AuditLogOptionModel(FormatModuleLabel(entityType), entityType, entityType));
        }

        return list;
    }

    public static IReadOnlyList<AuditLogOptionModel> GetActionOptions(string? entityTypeFilter = null)
    {
        var list = new List<AuditLogOptionModel>
        {
            new("All Actions", null)
        };

        foreach (var (actionCode, label, entityType) in OrderedActions)
        {
            if (!string.IsNullOrWhiteSpace(entityTypeFilter) &&
                !string.Equals(entityType, entityTypeFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            list.Add(new AuditLogOptionModel(label, actionCode, entityType));
        }

        return list;
    }

    public static string FormatModuleLabel(string? entityType)
    {
        if (string.IsNullOrWhiteSpace(entityType))
        {
            return "Unknown";
        }

        string trimmed = entityType.Trim();
        return EntityTypeLabels.TryGetValue(trimmed, out string? label)
            ? label
            : SplitPascalCase(trimmed);
    }

    public static string FormatActionLabel(string? actionCode)
    {
        if (string.IsNullOrWhiteSpace(actionCode))
        {
            return "Unknown Action";
        }

        string trimmed = actionCode.Trim();
        return ActionCatalog.TryGetValue(trimmed, out var info)
            ? info.Label
            : SplitPascalCase(trimmed);
    }

    public static string FormatFieldLabel(string? fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return "Field";
        }

        string trimmed = fieldName.Trim();
        return FieldLabelOverrides.TryGetValue(trimmed, out string? label)
            ? label
            : SplitPascalCase(trimmed);
    }

    public static string FormatLocalTimestamp(DateTime utcTimestamp)
    {
        DateTime utc = utcTimestamp.Kind == DateTimeKind.Utc
            ? utcTimestamp
            : DateTime.SpecifyKind(utcTimestamp, DateTimeKind.Utc);
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static string FormatActorDisplay(string? displayName, string? role, string? userId = null)
    {
        string baseName = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : string.IsNullOrWhiteSpace(userId) ? "System Actor" : userId.Trim();

        return string.IsNullOrWhiteSpace(role)
            ? baseName
            : $"{baseName} ({role.Trim()})";
    }

    public static string FormatTargetDisplay(string? entityDisplayLabel, string? entityType, string? entityId)
    {
        if (!string.IsNullOrWhiteSpace(entityDisplayLabel))
        {
            return entityDisplayLabel.Trim();
        }

        string id = string.IsNullOrWhiteSpace(entityId) ? "—" : entityId.Trim();
        string module = string.IsNullOrWhiteSpace(entityType) ? "Record" : SplitPascalCase(entityType.Trim());
        return $"{module} #{id}";
    }

    public static IReadOnlyList<AuditLogFieldChangeModel> ParseFieldChanges(
        string? oldValuesJson,
        string? newValuesJson)
    {
        var oldMap = ParseSnapshotDictionary(oldValuesJson);
        var newMap = ParseSnapshotDictionary(newValuesJson);

        if (oldMap.Count == 0 && newMap.Count == 0)
        {
            return Array.Empty<AuditLogFieldChangeModel>();
        }

        var orderedKeys = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string key in oldMap.Keys)
        {
            if (seen.Add(key))
            {
                orderedKeys.Add(key);
            }
        }

        foreach (string key in newMap.Keys)
        {
            if (seen.Add(key))
            {
                orderedKeys.Add(key);
            }
        }

        var rows = new List<AuditLogFieldChangeModel>(orderedKeys.Count);
        foreach (string key in orderedKeys)
        {
            oldMap.TryGetValue(key, out string? rawBefore);
            newMap.TryGetValue(key, out string? rawAfter);

            rows.Add(new AuditLogFieldChangeModel(
                FormatFieldLabel(key),
                FormatDisplayValue(rawBefore),
                FormatDisplayValue(rawAfter)));
        }

        return rows;
    }

    public static string FormatDisplayValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "—";
        }

        string trimmed = raw.Trim();
        if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
        {
            return "Yes";
        }

        if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
        {
            return "No";
        }

        return trimmed;
    }

    private static Dictionary<string, string?> ParseSnapshotDictionary(string? json)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                string? val = prop.Value.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    _ => prop.Value.GetRawText(),
                };
                result[prop.Name] = val;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed snapshots safely without exposing raw JSON payloads.
        }

        return result;
    }

    private static string SplitPascalCase(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (i > 0 && char.IsUpper(c))
            {
                char prev = input[i - 1];
                bool nextLower = i + 1 < input.Length && char.IsLower(input[i + 1]);
                if (!char.IsUpper(prev) || nextLower)
                {
                    sb.Append(' ');
                }
            }

            sb.Append(c);
        }

        return sb.ToString();
    }
}
