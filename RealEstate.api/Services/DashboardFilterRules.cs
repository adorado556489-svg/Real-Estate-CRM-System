using Microsoft.AspNetCore.Http;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Server-side validation, role/tenant security enforcement, and relationship-aware query filters
/// for the Dashboard filtering system.
/// </summary>
internal static class DashboardFilterRules
{
    public const int MaxAgentIdLength = 450;

    public sealed record DashboardFilterCriteria(
        DateOnly? DateFrom,
        DateOnly? DateTo,
        DateTime? UtcStartInclusive,
        DateTime? UtcEndExclusive,
        string? EffectiveAgentUserId,
        string? PropertyType,
        string? NormalizedPropertyType,
        bool IsAgentScoped);

    public sealed record DashboardFilterValidationResult(
        bool IsValid,
        int StatusCode,
        string? ErrorMessage,
        IReadOnlyDictionary<string, string>? ValidationErrors,
        DashboardFilterCriteria? Criteria)
    {
        public static DashboardFilterValidationResult Success(DashboardFilterCriteria criteria) =>
            new(true, StatusCodes.Status200OK, null, null, criteria);

        public static DashboardFilterValidationResult ValidationFailed(IReadOnlyDictionary<string, string> errors) =>
            new(false, StatusCodes.Status400BadRequest, "Validation failed.", errors, null);

        public static DashboardFilterValidationResult FromDecision(ReportRules.ReportDecision decision) =>
            new(false, decision.StatusCode, decision.ErrorMessage, null, null);
    }

    public static DashboardFilterValidationResult ValidateAndResolveFilters(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        int routeCompanyDatabaseId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? assignedAgentUserId,
        string? propertyType)
    {
        var memberDecision = ReportRules.AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return DashboardFilterValidationResult.FromDecision(memberDecision);
        }

        if (routeCompanyId <= 0 || routeCompanyDatabaseId <= 0)
        {
            return DashboardFilterValidationResult.FromDecision(
                ReportRules.ReportDecision.BadRequest("companyId and companyDatabaseId must be positive integers."));
        }

        var agentDecision = ReportRules.EvaluateAgentFilter(currentUser, routeCompanyId, assignedAgentUserId);
        if (!agentDecision.IsAllowed)
        {
            return DashboardFilterValidationResult.FromDecision(agentDecision);
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var (utcStart, utcEnd) = ReportRules.ValidateDateRange(dateFrom, dateTo, errors);

        string? trimmedAgentId = ReportRules.TrimOrNull(assignedAgentUserId);
        if (trimmedAgentId is not null)
        {
            if (trimmedAgentId.Length > MaxAgentIdLength)
            {
                errors["assignedAgentUserId"] = $"assignedAgentUserId cannot exceed {MaxAgentIdLength} characters.";
            }
            else if (ContainsControlCharacter(trimmedAgentId))
            {
                errors["assignedAgentUserId"] = "assignedAgentUserId contains invalid control characters.";
            }
        }

        string? trimmedType = ReportRules.TrimOrNull(propertyType);
        if (trimmedType is not null)
        {
            if (trimmedType.Length > ReportRules.MaxFilterLength)
            {
                errors["propertyType"] = $"propertyType cannot exceed {ReportRules.MaxFilterLength} characters.";
            }
            else if (ContainsControlCharacter(trimmedType))
            {
                errors["propertyType"] = "propertyType contains invalid control characters.";
            }
        }

        if (errors.Count > 0)
        {
            return DashboardFilterValidationResult.ValidationFailed(errors);
        }

        // Server-enforced ownership: Agents can never widen scope away from their own identity.
        string? effectiveAgentUserId = currentUser!.IsAgent
            ? currentUser.UserId!
            : trimmedAgentId;

        return DashboardFilterValidationResult.Success(new DashboardFilterCriteria(
            dateFrom,
            dateTo,
            utcStart,
            utcEnd,
            effectiveAgentUserId,
            trimmedType,
            trimmedType?.ToLowerInvariant(),
            currentUser.IsAgent));
    }

    public static IResult ToErrorHttpResult(DashboardFilterValidationResult validation)
    {
        if (validation.IsValid)
        {
            throw new InvalidOperationException("Cannot convert a valid DashboardFilterValidationResult into an error response.");
        }

        if (validation.ValidationErrors is { Count: > 0 })
        {
            return Results.BadRequest(new
            {
                message = validation.ErrorMessage ?? "Validation failed.",
                errors = validation.ValidationErrors
            });
        }

        return validation.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => Results.Unauthorized(),
            StatusCodes.Status400BadRequest => Results.BadRequest(new { message = validation.ErrorMessage }),
            StatusCodes.Status403Forbidden => Results.Json(
                new { message = validation.ErrorMessage },
                statusCode: StatusCodes.Status403Forbidden),
            _ => Results.StatusCode(validation.StatusCode)
        };
    }

    /// <summary>
    /// Properties respond to Agent visibility/assignment, CreatedAt date range, and PropertyType.
    /// Agents remain scoped to Approved/Published available properties.
    /// </summary>
    public static IQueryable<Property> ApplyPropertyFilters(
        IQueryable<Property> query,
        bool isAgent,
        DashboardFilterCriteria criteria,
        bool applyPropertyTypeFilter = true)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(p => p.IsActive);

        if (isAgent)
        {
            query = query.Where(p =>
                p.ListingStatus == PropertyListingStatuses.Approved ||
                p.ListingStatus == PropertyListingStatuses.Published);
        }
        else if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(p => p.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(p => p.CreatedAt >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(p => p.CreatedAt < criteria.UtcEndExclusive.Value);
        }

        if (applyPropertyTypeFilter && criteria.NormalizedPropertyType is not null)
        {
            string normalized = criteria.NormalizedPropertyType;
            query = query.Where(p => p.PropertyType != null && p.PropertyType.ToLower() == normalized);
        }

        return query;
    }

    /// <summary>
    /// Leads respond to Agent ownership and CreatedAt date range.
    /// PropertyType is intentionally NOT applied to Leads because leads have no direct PropertyType field.
    /// </summary>
    public static IQueryable<Lead> ApplyLeadFilters(
        IQueryable<Lead> query,
        DashboardFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(l => l.IsActive);

        if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(l => l.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(l => l.CreatedAt >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(l => l.CreatedAt < criteria.UtcEndExclusive.Value);
        }

        return query;
    }

    /// <summary>
    /// Sales Opportunities respond to Agent assignment, business date (ClosedAt for Won, otherwise CreatedAt),
    /// and the linked Property's PropertyType.
    /// </summary>
    public static IQueryable<SalesOpportunity> ApplyOpportunityFilters(
        IQueryable<SalesOpportunity> query,
        DashboardFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(so => so.IsActive);

        if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(so => so.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) < criteria.UtcEndExclusive.Value);
        }

        if (criteria.NormalizedPropertyType is not null)
        {
            string normalized = criteria.NormalizedPropertyType;
            query = query.Where(so =>
                so.Property != null &&
                so.Property.PropertyType != null &&
                so.Property.PropertyType.ToLower() == normalized);
        }

        return query;
    }

    /// <summary>
    /// Upcoming Viewing Appointments respond to Agent assignment, ScheduledStartAt date window (alongside >= utcNow),
    /// and the linked Property's PropertyType.
    /// </summary>
    public static IQueryable<ViewingAppointment> ApplyUpcomingAppointmentFilters(
        IQueryable<ViewingAppointment> query,
        DashboardFilterCriteria criteria,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(va =>
            va.Lead != null &&
            va.Lead.IsActive &&
            va.Property != null &&
            va.Property.IsActive &&
            va.ScheduledStartAt >= utcNow &&
            (va.Status == ViewingAppointmentStatuses.Scheduled ||
             va.Status == ViewingAppointmentStatuses.Confirmed));

        if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(va => va.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(va => va.ScheduledStartAt >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(va => va.ScheduledStartAt < criteria.UtcEndExclusive.Value);
        }

        if (criteria.NormalizedPropertyType is not null)
        {
            string normalized = criteria.NormalizedPropertyType;
            query = query.Where(va =>
                va.Property != null &&
                va.Property.PropertyType != null &&
                va.Property.PropertyType.ToLower() == normalized);
        }

        return query;
    }

    /// <summary>
    /// Follow-up activities respond to Lead agent assignment and DueDate range.
    /// PropertyType is intentionally NOT applied to FollowUps.
    /// </summary>
    public static IQueryable<FollowUpActivity> ApplyFollowUpFilters(
        IQueryable<FollowUpActivity> query,
        DashboardFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(fa => fa.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(fa => fa.Lead.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(fa => fa.DueDate >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(fa => fa.DueDate < criteria.UtcEndExclusive.Value);
        }

        return query;
    }

    /// <summary>
    /// Recent customer interactions respond to Lead agent assignment and InteractionDate range.
    /// PropertyType is intentionally NOT applied to CustomerInteractions.
    /// </summary>
    public static IQueryable<CustomerInteraction> ApplyInteractionFilters(
        IQueryable<CustomerInteraction> query,
        DashboardFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(criteria);

        query = query.Where(ci => ci.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(criteria.EffectiveAgentUserId))
        {
            query = query.Where(ci => ci.Lead.AssignedAgentUserId == criteria.EffectiveAgentUserId);
        }

        if (criteria.UtcStartInclusive.HasValue)
        {
            query = query.Where(ci => ci.InteractionDate >= criteria.UtcStartInclusive.Value);
        }

        if (criteria.UtcEndExclusive.HasValue)
        {
            query = query.Where(ci => ci.InteractionDate < criteria.UtcEndExclusive.Value);
        }

        return query;
    }

    public static decimal ResolveWonOpportunityAmount(SalesOpportunity opportunity)
    {
        ArgumentNullException.ThrowIfNull(opportunity);

        if (!opportunity.IsActive ||
            !string.Equals(opportunity.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
        {
            return 0m;
        }

        if (opportunity.ClosedAmount.HasValue)
        {
            return opportunity.ClosedAmount.Value;
        }

        return opportunity.Offers?
            .Where(o => o.IsActive && string.Equals(o.Status, OfferStatuses.Accepted, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o => o.RespondedAt ?? o.UpdatedAt ?? o.CreatedAt)
            .ThenByDescending(o => o.OfferId)
            .Select(o => (decimal?)o.OfferAmount)
            .FirstOrDefault() ?? 0m;
    }

    public static (int PendingCount, int OverduePendingCount, int DueTodayCount) ComputeFollowUpCounts(
        IEnumerable<FollowUpActivity> followUps,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(followUps);

        var utcTodayStart = utcNow.Date;
        var utcTomorrowStart = utcTodayStart.AddDays(1);

        int pending = 0;
        int overdue = 0;
        int dueToday = 0;

        foreach (var fa in followUps)
        {
            if (!string.Equals(fa.Status, FollowUpStatuses.Pending, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            pending++;
            if (fa.DueDate < utcNow)
            {
                overdue++;
            }

            if (fa.DueDate >= utcTodayStart && fa.DueDate < utcTomorrowStart)
            {
                dueToday++;
            }
        }

        return (pending, overdue, dueToday);
    }

    private static bool ContainsControlCharacter(string value) =>
        value.Any(char.IsControl);
}
