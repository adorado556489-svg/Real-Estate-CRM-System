using System.Globalization;
using Microsoft.AspNetCore.Http;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Pure validation, authorization, cumulative benefit inheritance, promotional audience evaluation,
/// redemption lifecycle, and referral attribution rules for Customer Loyalty Batch 2A.
/// </summary>
internal static class LoyaltyBenefitsPromotionsRules
{
    public const int TitleMaxLength = 120;
    public const int PromotionTitleMaxLength = 150;
    public const int BenefitDescriptionMaxLength = 1000;
    public const int PromotionDescriptionMaxLength = 1500;
    public const int TermsMaxLength = 1500;
    public const int NotesMaxLength = 1000;
    public const int ReferralNotesMaxLength = 500;
    public const int IdempotencyKeyMaxLength = 100;
    public const int MinVoidReasonLength = 5;
    public const int VoidReasonMaxLength = 500;
    public const int MaxSearchLength = 200;
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    public static class OfferOverallStates
    {
        public const string Eligible = "Eligible";
        public const string PendingRecalculation = "PendingRecalculation";
        public const string ProfileNotEvaluated = "ProfileNotEvaluated";
        public const string InactiveCustomer = "InactiveCustomer";
        public const string NotApplicable = "NotApplicable";
    }

    public static class RedemptionSourceTypes
    {
        public const string LoyaltyTierBenefit = "LoyaltyTierBenefit";
        public const string Promotion = "Promotion";
    }

    public sealed record RuleDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static RuleDecision Allow() => new(true, StatusCodes.Status200OK);

        public static RuleDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static RuleDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static RuleDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);

        public static RuleDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);

        public static RuleDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public sealed record ValidatedBenefitInput(
        string TierCode,
        string Title,
        string Description,
        string Category,
        bool IncludeHigherTiers,
        string RedemptionLimitType,
        int? MaxRedemptionsPerCustomer,
        DateTime? ValidFromUtc,
        DateTime? ValidUntilUtc,
        bool IsActive,
        int DisplayOrder);

    public sealed record ValidatedPromotionInput(
        string Title,
        string Description,
        string Category,
        string TargetAudience,
        string? AllowedTierCodesCsv,
        IReadOnlyList<string> AllowedTierCodesList,
        DateTime StartAtUtc,
        DateTime EndAtUtc,
        string Status,
        int? GlobalRedemptionLimit,
        int? PerCustomerRedemptionLimit,
        string? TermsAndConditions);

    public sealed record ValidatedRedemptionInput(
        int? LoyaltyTierBenefitId,
        int? PromotionId,
        int? SalesOpportunityId,
        string? IdempotencyKey,
        string? Notes);

    public sealed record ValidatedReferralInput(
        int? ReferredByCustomerId,
        string? ReferralNotes);

    public sealed record BenefitEligibilityOutcome(
        bool IsEligible,
        string? IneligibilityReason,
        int? RemainingCustomerRedemptions);

    public sealed record PromotionEligibilityOutcome(
        bool IsEligible,
        string? IneligibilityReason,
        int? RemainingGlobalRedemptions,
        int? RemainingCustomerRedemptions);

    private static readonly Dictionary<string, int> CanonicalTierRankByCode = new(StringComparer.OrdinalIgnoreCase)
    {
        [LoyaltyTierCodes.Silver] = 1,
        [LoyaltyTierCodes.Gold] = 2,
        [LoyaltyTierCodes.Platinum] = 3
    };

    private static readonly Dictionary<string, string[]> AllowedPromotionStatusTransitions = new(StringComparer.Ordinal)
    {
        [PromotionStatuses.Draft] = [PromotionStatuses.Active, PromotionStatuses.Archived],
        [PromotionStatuses.Active] = [PromotionStatuses.Paused, PromotionStatuses.Ended],
        [PromotionStatuses.Paused] = [PromotionStatuses.Active, PromotionStatuses.Ended],
        [PromotionStatuses.Ended] = [PromotionStatuses.Archived],
        [PromotionStatuses.Archived] = []
    };

    public static RuleDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        var inner = CustomerLoyaltyRules.AuthorizeCompanyMember(currentUser, routeCompanyId);
        return FromLoyaltyDecision(inner);
    }

    public static RuleDecision AuthorizeAdminOnly(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string forbiddenMessage = "Forbidden: only Administrators can manage loyalty benefits, promotions, or void redemptions.")
    {
        var inner = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, routeCompanyId, forbiddenMessage);
        return FromLoyaltyDecision(inner);
    }

    public static RuleDecision EvaluateCustomerAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Customer? customer,
        string? originatingLeadAssignedAgentUserId = null,
        string agentForbiddenMessage = "Forbidden: you can only access loyalty offers and redemptions for customers assigned to you.")
    {
        var member = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!member.IsAllowed)
        {
            return member;
        }

        if (customer is null)
        {
            return RuleDecision.NotFound("Customer does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = !string.IsNullOrWhiteSpace(originatingLeadAssignedAgentUserId)
                ? originatingLeadAssignedAgentUserId.Trim()
                : CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(customer);

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return RuleDecision.Forbidden(agentForbiddenMessage);
            }
        }

        return RuleDecision.Allow();
    }

    public static RuleDecision EvaluateLeadReferralAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Lead? lead)
    {
        var member = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!member.IsAllowed)
        {
            return member;
        }

        if (lead is null)
        {
            return RuleDecision.NotFound("Lead does not exist.");
        }

        if (!lead.IsActive)
        {
            return RuleDecision.Conflict($"Lead with ID {lead.LeadId} is archived and cannot update referral attribution.");
        }

        if (currentUser!.IsAgent &&
            !string.Equals(lead.AssignedAgentUserId?.Trim(), currentUser.UserId, StringComparison.Ordinal))
        {
            return RuleDecision.Forbidden("Forbidden: you can only manage referral attribution for leads assigned to you.");
        }

        return RuleDecision.Allow();
    }

    public static IResult ToHttpResult(RuleDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);

        return decision.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => Results.Unauthorized(),
            StatusCodes.Status400BadRequest => Results.BadRequest(new { message = decision.ErrorMessage }),
            StatusCodes.Status403Forbidden => Results.Json(
                new { message = decision.ErrorMessage },
                statusCode: StatusCodes.Status403Forbidden),
            StatusCodes.Status404NotFound => Results.NotFound(new { message = decision.ErrorMessage }),
            StatusCodes.Status409Conflict => Results.Conflict(new { message = decision.ErrorMessage }),
            _ => Results.StatusCode(decision.StatusCode)
        };
    }

    public static int? TryGetCanonicalTierRank(string? tierCode)
    {
        if (string.IsNullOrWhiteSpace(tierCode))
        {
            return null;
        }

        return CanonicalTierRankByCode.TryGetValue(tierCode.Trim(), out int rank) ? rank : null;
    }

    public static bool TryNormalizeTierCode(string? rawTierCode, out string canonicalTierCode)
    {
        canonicalTierCode = string.Empty;
        if (string.IsNullOrWhiteSpace(rawTierCode))
        {
            return false;
        }

        var matched = LoyaltyTierCodes.Configurable.FirstOrDefault(c =>
            string.Equals(c, rawTierCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matched is null)
        {
            return false;
        }

        canonicalTierCode = matched;
        return true;
    }

    public static (ValidatedBenefitInput? Input, Dictionary<string, string> Errors) ValidateCreateBenefit(
        string? rawTierCode,
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        bool? includeHigherTiers,
        string? rawRedemptionLimitType,
        int? maxRedemptionsPerCustomer,
        DateTime? validFromUtc,
        DateTime? validUntilUtc,
        bool? isActive,
        int? displayOrder)
    {
        return ValidateBenefitCore(
            rawTierCode,
            rawTitle,
            rawDescription,
            rawCategory,
            includeHigherTiers ?? false,
            rawRedemptionLimitType,
            maxRedemptionsPerCustomer,
            validFromUtc,
            validUntilUtc,
            isActive ?? true,
            displayOrder ?? 0);
    }

    public static (ValidatedBenefitInput? Input, Dictionary<string, string> Errors) ValidateUpdateBenefit(
        LoyaltyTierBenefit existing,
        string existingTierCode,
        string? rawTierCode,
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        bool? includeHigherTiers,
        string? rawRedemptionLimitType,
        int? maxRedemptionsPerCustomer,
        DateTime? validFromUtc,
        DateTime? validUntilUtc,
        int? displayOrder)
    {
        ArgumentNullException.ThrowIfNull(existing);

        return ValidateBenefitCore(
            rawTierCode ?? existingTierCode,
            rawTitle,
            rawDescription,
            rawCategory ?? existing.Category,
            includeHigherTiers ?? existing.IncludeHigherTiers,
            rawRedemptionLimitType ?? existing.RedemptionLimitType,
            maxRedemptionsPerCustomer,
            validFromUtc,
            validUntilUtc,
            existing.IsActive,
            displayOrder ?? existing.DisplayOrder);
    }

    private static (ValidatedBenefitInput? Input, Dictionary<string, string> Errors) ValidateBenefitCore(
        string? rawTierCode,
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        bool includeHigherTiers,
        string? rawRedemptionLimitType,
        int? maxRedemptionsPerCustomer,
        DateTime? validFromUtc,
        DateTime? validUntilUtc,
        bool isActive,
        int displayOrder)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!TryNormalizeTierCode(rawTierCode, out var canonicalTierCode))
        {
            errors["TierCode"] = $"TierCode must be one of: {string.Join(", ", LoyaltyTierCodes.Configurable)}.";
        }

        string title = rawTitle?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            errors["Title"] = "Title is required.";
        }
        else if (title.Length > TitleMaxLength)
        {
            errors["Title"] = $"Title cannot exceed {TitleMaxLength} characters.";
        }

        string description = rawDescription?.Trim() ?? string.Empty;
        if (description.Length == 0)
        {
            errors["Description"] = "Description is required.";
        }
        else if (description.Length > BenefitDescriptionMaxLength)
        {
            errors["Description"] = $"Description cannot exceed {BenefitDescriptionMaxLength} characters.";
        }

        string categoryRaw = rawCategory?.Trim() ?? string.Empty;
        var matchedCategory = LoyaltyBenefitCategories.All.FirstOrDefault(c =>
            string.Equals(c, categoryRaw, StringComparison.OrdinalIgnoreCase));
        if (matchedCategory is null)
        {
            errors["Category"] = $"Category must be one of: {string.Join(", ", LoyaltyBenefitCategories.All)}.";
        }

        string limitTypeRaw = rawRedemptionLimitType?.Trim() ?? string.Empty;
        var matchedLimitType = LoyaltyBenefitRedemptionLimitTypes.All.FirstOrDefault(l =>
            string.Equals(l, limitTypeRaw, StringComparison.OrdinalIgnoreCase));
        if (matchedLimitType is null)
        {
            errors["RedemptionLimitType"] =
                $"RedemptionLimitType must be one of: {string.Join(", ", LoyaltyBenefitRedemptionLimitTypes.All)}.";
        }
        else if (string.Equals(matchedLimitType, LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer, StringComparison.Ordinal))
        {
            if (!maxRedemptionsPerCustomer.HasValue || maxRedemptionsPerCustomer.Value < 1)
            {
                errors["MaxRedemptionsPerCustomer"] =
                    "MaxRedemptionsPerCustomer is required and must be at least 1 when RedemptionLimitType is MaxPerCustomer.";
            }
        }
        else if (maxRedemptionsPerCustomer.HasValue)
        {
            errors["MaxRedemptionsPerCustomer"] =
                $"MaxRedemptionsPerCustomer must be null when RedemptionLimitType is {matchedLimitType}.";
        }

        DateTime? normalizedFrom = NormalizeUtc(validFromUtc);
        DateTime? normalizedUntil = NormalizeUtc(validUntilUtc);
        if (normalizedFrom.HasValue && normalizedUntil.HasValue && normalizedUntil.Value <= normalizedFrom.Value)
        {
            errors["ValidityWindow"] = "ValidUntilUtc must be later than ValidFromUtc.";
        }

        if (displayOrder < 0)
        {
            errors["DisplayOrder"] = "DisplayOrder cannot be negative.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedBenefitInput(
                canonicalTierCode,
                title,
                description,
                matchedCategory!,
                includeHigherTiers,
                matchedLimitType!,
                string.Equals(matchedLimitType, LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer, StringComparison.Ordinal)
                    ? maxRedemptionsPerCustomer
                    : null,
                normalizedFrom,
                normalizedUntil,
                isActive,
                displayOrder),
            errors);
    }

    public static (ValidatedPromotionInput? Input, Dictionary<string, string> Errors) ValidateCreatePromotion(
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        string? rawTargetAudience,
        IReadOnlyList<string>? rawAllowedTierCodes,
        DateTime? startAtUtc,
        DateTime? endAtUtc,
        string? rawStatus,
        int? globalRedemptionLimit,
        int? perCustomerRedemptionLimit,
        string? rawTermsAndConditions)
    {
        string requestedStatus = string.IsNullOrWhiteSpace(rawStatus)
            ? PromotionStatuses.Draft
            : rawStatus.Trim();

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        string? matchedCreateStatus = null;
        if (string.Equals(requestedStatus, PromotionStatuses.Draft, StringComparison.OrdinalIgnoreCase))
        {
            matchedCreateStatus = PromotionStatuses.Draft;
        }
        else if (string.Equals(requestedStatus, PromotionStatuses.Active, StringComparison.OrdinalIgnoreCase))
        {
            matchedCreateStatus = PromotionStatuses.Active;
        }
        else
        {
            errors["Status"] = "Initial promotion Status must be either Draft or Active.";
        }

        var (validated, coreErrors) = ValidatePromotionCore(
            rawTitle,
            rawDescription,
            rawCategory,
            rawTargetAudience,
            rawAllowedTierCodes,
            startAtUtc,
            endAtUtc,
            matchedCreateStatus ?? PromotionStatuses.Draft,
            globalRedemptionLimit,
            perCustomerRedemptionLimit,
            rawTermsAndConditions);

        foreach (var kv in coreErrors)
        {
            errors[kv.Key] = kv.Value;
        }

        return errors.Count > 0 ? (null, errors) : (validated, errors);
    }

    public static (ValidatedPromotionInput? Input, Dictionary<string, string> Errors) ValidateUpdatePromotion(
        Promotion existing,
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        string? rawTargetAudience,
        IReadOnlyList<string>? rawAllowedTierCodes,
        DateTime? startAtUtc,
        DateTime? endAtUtc,
        int? globalRedemptionLimit,
        int? perCustomerRedemptionLimit,
        string? rawTermsAndConditions)
    {
        ArgumentNullException.ThrowIfNull(existing);

        return ValidatePromotionCore(
            rawTitle,
            rawDescription,
            rawCategory ?? existing.Category,
            rawTargetAudience ?? existing.TargetAudience,
            rawAllowedTierCodes,
            startAtUtc ?? existing.StartAtUtc,
            endAtUtc ?? existing.EndAtUtc,
            existing.Status,
            globalRedemptionLimit,
            perCustomerRedemptionLimit,
            rawTermsAndConditions);
    }

    private static (ValidatedPromotionInput? Input, Dictionary<string, string> Errors) ValidatePromotionCore(
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        string? rawTargetAudience,
        IReadOnlyList<string>? rawAllowedTierCodes,
        DateTime? startAtUtc,
        DateTime? endAtUtc,
        string canonicalStatus,
        int? globalRedemptionLimit,
        int? perCustomerRedemptionLimit,
        string? rawTermsAndConditions)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        string title = rawTitle?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            errors["Title"] = "Title is required.";
        }
        else if (title.Length > PromotionTitleMaxLength)
        {
            errors["Title"] = $"Title cannot exceed {PromotionTitleMaxLength} characters.";
        }

        string description = rawDescription?.Trim() ?? string.Empty;
        if (description.Length == 0)
        {
            errors["Description"] = "Description is required.";
        }
        else if (description.Length > PromotionDescriptionMaxLength)
        {
            errors["Description"] = $"Description cannot exceed {PromotionDescriptionMaxLength} characters.";
        }

        string categoryRaw = rawCategory?.Trim() ?? string.Empty;
        var matchedCategory = PromotionCategories.All.FirstOrDefault(c =>
            string.Equals(c, categoryRaw, StringComparison.OrdinalIgnoreCase));
        if (matchedCategory is null)
        {
            errors["Category"] = $"Category must be one of: {string.Join(", ", PromotionCategories.All)}.";
        }

        string audienceRaw = rawTargetAudience?.Trim() ?? string.Empty;
        var matchedAudience = PromotionTargetAudiences.All.FirstOrDefault(a =>
            string.Equals(a, audienceRaw, StringComparison.OrdinalIgnoreCase));
        if (matchedAudience is null)
        {
            errors["TargetAudience"] =
                $"TargetAudience must be one of: {string.Join(", ", PromotionTargetAudiences.All)}.";
        }

        IReadOnlyList<string> canonicalTierList = Array.Empty<string>();
        string? canonicalTierCsv = null;
        if (string.Equals(matchedAudience, PromotionTargetAudiences.SpecificLoyaltyTiers, StringComparison.Ordinal))
        {
            if (!TryValidateAllowedTierCodes(rawAllowedTierCodes, out canonicalTierList, out canonicalTierCsv, out var tierError))
            {
                errors["AllowedTierCodes"] = tierError!;
            }
        }
        else if (rawAllowedTierCodes is not null && rawAllowedTierCodes.Count > 0)
        {
            errors["AllowedTierCodes"] =
                "AllowedTierCodes may only be supplied when TargetAudience is SpecificLoyaltyTiers.";
        }

        DateTime? normalizedStart = NormalizeUtc(startAtUtc);
        DateTime? normalizedEnd = NormalizeUtc(endAtUtc);
        if (!normalizedStart.HasValue)
        {
            errors["StartAtUtc"] = "StartAtUtc is required.";
        }

        if (!normalizedEnd.HasValue)
        {
            errors["EndAtUtc"] = "EndAtUtc is required.";
        }

        if (normalizedStart.HasValue && normalizedEnd.HasValue && normalizedEnd.Value <= normalizedStart.Value)
        {
            errors["DateWindow"] = "EndAtUtc must be later than StartAtUtc.";
        }

        if (globalRedemptionLimit.HasValue && globalRedemptionLimit.Value < 1)
        {
            errors["GlobalRedemptionLimit"] = "GlobalRedemptionLimit must be at least 1 when specified.";
        }

        if (perCustomerRedemptionLimit.HasValue && perCustomerRedemptionLimit.Value < 1)
        {
            errors["PerCustomerRedemptionLimit"] = "PerCustomerRedemptionLimit must be at least 1 when specified.";
        }
        else if (globalRedemptionLimit.HasValue &&
                 perCustomerRedemptionLimit.HasValue &&
                 perCustomerRedemptionLimit.Value > globalRedemptionLimit.Value)
        {
            errors["PerCustomerRedemptionLimit"] =
                "PerCustomerRedemptionLimit cannot exceed GlobalRedemptionLimit.";
        }

        string? terms = string.IsNullOrWhiteSpace(rawTermsAndConditions) ? null : rawTermsAndConditions.Trim();
        if (terms is not null && terms.Length > TermsMaxLength)
        {
            errors["TermsAndConditions"] = $"TermsAndConditions cannot exceed {TermsMaxLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedPromotionInput(
                title,
                description,
                matchedCategory!,
                matchedAudience!,
                canonicalTierCsv,
                canonicalTierList,
                normalizedStart!.Value,
                normalizedEnd!.Value,
                canonicalStatus,
                globalRedemptionLimit,
                perCustomerRedemptionLimit,
                terms),
            errors);
    }

    public static bool TryValidateAllowedTierCodes(
        IReadOnlyList<string>? rawTierCodes,
        out IReadOnlyList<string> canonicalTierList,
        out string? canonicalCsv,
        out string? errorMessage)
    {
        canonicalTierList = Array.Empty<string>();
        canonicalCsv = null;
        errorMessage = null;

        if (rawTierCodes is null || rawTierCodes.Count == 0)
        {
            errorMessage = "At least one valid loyalty tier code is required for SpecificLoyaltyTiers.";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collected = new List<string>();
        foreach (var raw in rawTierCodes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                errorMessage = "AllowedTierCodes cannot contain blank values.";
                return false;
            }

            if (!TryNormalizeTierCode(raw, out var canonical))
            {
                errorMessage =
                    $"Unknown loyalty tier code '{raw.Trim()}'. Allowed values: {string.Join(", ", LoyaltyTierCodes.Configurable)}.";
                return false;
            }

            if (!seen.Add(canonical))
            {
                errorMessage = $"Duplicate loyalty tier code '{canonical}' is not allowed in AllowedTierCodes.";
                return false;
            }

            collected.Add(canonical);
        }

        var ordered = collected
            .OrderBy(c => TryGetCanonicalTierRank(c) ?? int.MaxValue)
            .ToArray();

        canonicalTierList = ordered;
        canonicalCsv = string.Join(",", ordered);
        return true;
    }

    public static IReadOnlyList<string> ParseStoredAllowedTierCodes(string? allowedTierCodesCsv)
    {
        if (string.IsNullOrWhiteSpace(allowedTierCodesCsv))
        {
            return Array.Empty<string>();
        }

        return allowedTierCodesCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(code => TryNormalizeTierCode(code, out _))
            .Select(code =>
            {
                TryNormalizeTierCode(code, out var canonical);
                return canonical;
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => TryGetCanonicalTierRank(code) ?? int.MaxValue)
            .ToArray();
    }

    public static RuleDecision ValidatePromotionGlobalLimitUpdate(
        int currentRedemptionCount,
        int? requestedGlobalLimit)
    {
        if (requestedGlobalLimit.HasValue && requestedGlobalLimit.Value < currentRedemptionCount)
        {
            return RuleDecision.Conflict(
                $"GlobalRedemptionLimit ({requestedGlobalLimit.Value}) cannot be lower than CurrentRedemptionCount ({currentRedemptionCount}).");
        }

        return RuleDecision.Allow();
    }

    public static RuleDecision ValidatePromotionStatusTransition(
        string currentStatus,
        string? rawTargetStatus,
        out string canonicalTargetStatus)
    {
        canonicalTargetStatus = string.Empty;
        if (string.IsNullOrWhiteSpace(rawTargetStatus))
        {
            return RuleDecision.BadRequest("Status is required.");
        }

        var matchedTarget = PromotionStatuses.All.FirstOrDefault(s =>
            string.Equals(s, rawTargetStatus.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matchedTarget is null)
        {
            return RuleDecision.BadRequest($"Status must be one of: {string.Join(", ", PromotionStatuses.All)}.");
        }

        canonicalTargetStatus = matchedTarget;
        if (string.Equals(currentStatus, matchedTarget, StringComparison.Ordinal))
        {
            return RuleDecision.Allow();
        }

        if (!AllowedPromotionStatusTransitions.TryGetValue(currentStatus, out var allowedTargets) ||
            !allowedTargets.Contains(matchedTarget, StringComparer.Ordinal))
        {
            return RuleDecision.Conflict(
                $"Promotion cannot transition from '{currentStatus}' to '{matchedTarget}'.");
        }

        return RuleDecision.Allow();
    }

    public static (ValidatedRedemptionInput? Input, Dictionary<string, string> Errors) ValidateRecordRedemptionInput(
        int? loyaltyTierBenefitId,
        int? promotionId,
        int? salesOpportunityId,
        string? rawIdempotencyKey,
        string? rawNotes)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        bool hasBenefit = loyaltyTierBenefitId.HasValue;
        bool hasPromotion = promotionId.HasValue;

        if (hasBenefit == hasPromotion)
        {
            errors["Target"] = "Provide either LoyaltyTierBenefitId or PromotionId, not both and not neither.";
        }
        else if (hasBenefit && loyaltyTierBenefitId!.Value <= 0)
        {
            errors["LoyaltyTierBenefitId"] = "LoyaltyTierBenefitId must be a positive integer.";
        }
        else if (hasPromotion && promotionId!.Value <= 0)
        {
            errors["PromotionId"] = "PromotionId must be a positive integer.";
        }

        if (salesOpportunityId.HasValue && salesOpportunityId.Value <= 0)
        {
            errors["SalesOpportunityId"] = "SalesOpportunityId must be a positive integer when provided.";
        }

        string? idempotencyKey = string.IsNullOrWhiteSpace(rawIdempotencyKey) ? null : rawIdempotencyKey.Trim();
        if (rawIdempotencyKey is not null && idempotencyKey is null)
        {
            errors["IdempotencyKey"] = "IdempotencyKey cannot be blank whitespace when provided.";
        }
        else if (idempotencyKey is not null && idempotencyKey.Length > IdempotencyKeyMaxLength)
        {
            errors["IdempotencyKey"] = $"IdempotencyKey cannot exceed {IdempotencyKeyMaxLength} characters.";
        }

        string? notes = string.IsNullOrWhiteSpace(rawNotes) ? null : rawNotes.Trim();
        if (notes is not null && notes.Length > NotesMaxLength)
        {
            errors["Notes"] = $"Notes cannot exceed {NotesMaxLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedRedemptionInput(
                loyaltyTierBenefitId,
                promotionId,
                salesOpportunityId,
                idempotencyKey,
                notes),
            errors);
    }

    public static (string? Reason, Dictionary<string, string> Errors) ValidateVoidReason(string? rawReason)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        string reason = rawReason?.Trim() ?? string.Empty;

        if (reason.Length == 0)
        {
            errors["Reason"] = "Void reason is required.";
        }
        else if (reason.Length < MinVoidReasonLength)
        {
            errors["Reason"] = $"Void reason must be at least {MinVoidReasonLength} characters.";
        }
        else if (reason.Length > VoidReasonMaxLength)
        {
            errors["Reason"] = $"Void reason cannot exceed {VoidReasonMaxLength} characters.";
        }

        return errors.Count > 0 ? (null, errors) : (reason, errors);
    }

    public static (ValidatedReferralInput? Input, Dictionary<string, string> Errors) ValidateReferralInput(
        int? referredByCustomerId,
        string? rawReferralNotes)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (referredByCustomerId.HasValue && referredByCustomerId.Value <= 0)
        {
            errors["ReferredByCustomerId"] = "ReferredByCustomerId must be a positive integer when specified.";
        }

        string? referralNotes = string.IsNullOrWhiteSpace(rawReferralNotes) ? null : rawReferralNotes.Trim();
        if (referralNotes is not null && referralNotes.Length > ReferralNotesMaxLength)
        {
            errors["ReferralNotes"] = $"ReferralNotes cannot exceed {ReferralNotesMaxLength} characters.";
        }

        if (referralNotes is not null && !referredByCustomerId.HasValue)
        {
            errors["ReferralNotes"] = "ReferralNotes cannot be provided without ReferredByCustomerId.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedReferralInput(referredByCustomerId, referralNotes), errors);
    }

    public static RuleDecision ValidateReferrerEligibility(
        int? targetLeadId,
        Customer? referrerCustomer)
    {
        if (referrerCustomer is null)
        {
            return RuleDecision.BadRequest("ReferredByCustomerId does not reference an existing customer in this tenant.");
        }

        if (targetLeadId.HasValue && referrerCustomer.LeadId == targetLeadId.Value)
        {
            return RuleDecision.Conflict("A customer cannot refer themselves.");
        }

        if (!string.Equals(referrerCustomer.CustomerType, CustomerTypes.Buyer, StringComparison.OrdinalIgnoreCase) ||
            (referrerCustomer.Lead is not null &&
             !string.Equals(referrerCustomer.Lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase)))
        {
            return RuleDecision.BadRequest("Only active Buyer customers may be assigned as referrers.");
        }

        if (!string.Equals(referrerCustomer.Status, CustomerStatuses.Active, StringComparison.OrdinalIgnoreCase) ||
            (referrerCustomer.Lead is not null && !referrerCustomer.Lead.IsActive))
        {
            return RuleDecision.Conflict("The selected referring customer is inactive and cannot be attributed as a referrer.");
        }

        return RuleDecision.Allow();
    }

    public static BenefitEligibilityOutcome EvaluateBenefitEligibility(
        Customer customer,
        Lead lead,
        LoyaltyTierConfig? customerTier,
        bool hasLoyaltyProfile,
        bool isLoyaltyRecalculationPending,
        LoyaltyTierBenefit benefit,
        LoyaltyTierConfig benefitTier,
        int customerTotalNonVoidedRedemptions,
        int customerCurrentYearNonVoidedRedemptions,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(benefit);
        ArgumentNullException.ThrowIfNull(benefitTier);

        int? remaining = ComputeRemainingBenefitRedemptions(
            benefit.RedemptionLimitType,
            benefit.MaxRedemptionsPerCustomer,
            customerTotalNonVoidedRedemptions,
            customerCurrentYearNonVoidedRedemptions);

        if (CustomerLoyaltyRules.IsSellerCustomer(customer, lead))
        {
            return new BenefitEligibilityOutcome(
                false,
                "Loyalty benefits apply only to Buyer customers.",
                remaining);
        }

        if (!CustomerLoyaltyRules.IsActiveBuyerCustomer(customer, lead))
        {
            return new BenefitEligibilityOutcome(
                false,
                "Customer or originating Buyer Lead is inactive.",
                remaining);
        }

        if (!benefit.IsActive)
        {
            return new BenefitEligibilityOutcome(
                false,
                "This loyalty benefit is currently inactive.",
                remaining);
        }

        if (benefit.ValidFromUtc.HasValue && utcNow < benefit.ValidFromUtc.Value)
        {
            return new BenefitEligibilityOutcome(
                false,
                "This loyalty benefit has not reached its effective start date.",
                remaining);
        }

        if (benefit.ValidUntilUtc.HasValue && utcNow > benefit.ValidUntilUtc.Value)
        {
            return new BenefitEligibilityOutcome(
                false,
                "This loyalty benefit has expired.",
                remaining);
        }

        if (isLoyaltyRecalculationPending)
        {
            return new BenefitEligibilityOutcome(
                false,
                "Customer loyalty recalculation is currently pending. Retry after recalculation completes.",
                remaining);
        }

        if (!hasLoyaltyProfile)
        {
            return new BenefitEligibilityOutcome(
                false,
                "Customer loyalty profile has not been evaluated yet. Run loyalty recalculation before redeeming tier benefits.",
                remaining);
        }

        if (!benefitTier.IsActive)
        {
            return new BenefitEligibilityOutcome(
                false,
                $"The benefit's configured loyalty tier '{benefitTier.TierName}' is currently inactive.",
                remaining);
        }

        if (customerTier is null || !customerTier.IsActive)
        {
            return new BenefitEligibilityOutcome(
                false,
                $"Customer does not currently hold an active qualifying tier (requires at least '{benefitTier.TierName}').",
                remaining);
        }

        int? customerRank = TryGetCanonicalTierRank(customerTier.TierCode);
        int? benefitRank = TryGetCanonicalTierRank(benefitTier.TierCode);
        if (!customerRank.HasValue || !benefitRank.HasValue || customerRank.Value != customerTier.TierRank || benefitRank.Value != benefitTier.TierRank)
        {
            return new BenefitEligibilityOutcome(
                false,
                "Loyalty tier ordering metadata is invalid.",
                remaining);
        }

        if (benefit.IncludeHigherTiers)
        {
            if (customerRank.Value < benefitRank.Value)
            {
                return new BenefitEligibilityOutcome(
                    false,
                    $"Requires tier '{benefitTier.TierName}' or higher; customer is currently '{customerTier.TierName}'.",
                    remaining);
            }
        }
        else
        {
            if (customerRank.Value != benefitRank.Value)
            {
                return new BenefitEligibilityOutcome(
                    false,
                    $"Exclusive to exact tier '{benefitTier.TierName}'; customer is currently '{customerTier.TierName}'.",
                    remaining);
            }
        }

        if (remaining.HasValue && remaining.Value <= 0)
        {
            string limitMsg = string.Equals(benefit.RedemptionLimitType, LoyaltyBenefitRedemptionLimitTypes.OncePerYear, StringComparison.Ordinal)
                ? "Customer has already used this annual benefit this calendar year."
                : "Customer has reached the maximum redemption limit for this benefit.";

            return new BenefitEligibilityOutcome(false, limitMsg, 0);
        }

        return new BenefitEligibilityOutcome(true, null, remaining);
    }

    public static PromotionEligibilityOutcome EvaluatePromotionEligibility(
        Customer customer,
        Lead lead,
        LoyaltyTierConfig? customerTier,
        int completedPurchasesCount,
        bool hasLoyaltyProfile,
        bool isLoyaltyRecalculationPending,
        Promotion promotion,
        int customerNonVoidedRedemptions,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(promotion);

        int? remainingGlobal = promotion.GlobalRedemptionLimit.HasValue
            ? Math.Max(0, promotion.GlobalRedemptionLimit.Value - promotion.CurrentRedemptionCount)
            : null;
        int? remainingCustomer = promotion.PerCustomerRedemptionLimit.HasValue
            ? Math.Max(0, promotion.PerCustomerRedemptionLimit.Value - customerNonVoidedRedemptions)
            : null;

        if (CustomerLoyaltyRules.IsSellerCustomer(customer, lead))
        {
            return new PromotionEligibilityOutcome(
                false,
                "Promotions apply only to Buyer customers.",
                remainingGlobal,
                remainingCustomer);
        }

        if (!CustomerLoyaltyRules.IsActiveBuyerCustomer(customer, lead))
        {
            return new PromotionEligibilityOutcome(
                false,
                "Customer or originating Buyer Lead is inactive.",
                remainingGlobal,
                remainingCustomer);
        }

        if (!string.Equals(promotion.Status, PromotionStatuses.Active, StringComparison.Ordinal))
        {
            return new PromotionEligibilityOutcome(
                false,
                $"Promotion status is '{promotion.Status}' and is not Active.",
                remainingGlobal,
                remainingCustomer);
        }

        if (utcNow < promotion.StartAtUtc)
        {
            return new PromotionEligibilityOutcome(
                false,
                "Promotion has not started yet.",
                remainingGlobal,
                remainingCustomer);
        }

        if (utcNow > promotion.EndAtUtc)
        {
            return new PromotionEligibilityOutcome(
                false,
                "Promotion end date has passed.",
                remainingGlobal,
                remainingCustomer);
        }

        if (remainingGlobal.HasValue && remainingGlobal.Value <= 0)
        {
            return new PromotionEligibilityOutcome(
                false,
                "Promotion has reached its global redemption limit.",
                0,
                remainingCustomer);
        }

        if (remainingCustomer.HasValue && remainingCustomer.Value <= 0)
        {
            return new PromotionEligibilityOutcome(
                false,
                "Customer has reached the per-customer redemption limit for this promotion.",
                remainingGlobal,
                0);
        }

        switch (promotion.TargetAudience)
        {
            case PromotionTargetAudiences.AllActiveBuyers:
                break;

            case PromotionTargetAudiences.ReferredBuyers:
                if (!lead.ReferredByCustomerId.HasValue)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Promotion is limited to referred buyer customers.",
                        remainingGlobal,
                        remainingCustomer);
                }
                break;

            case PromotionTargetAudiences.SpecificLoyaltyTiers:
                if (isLoyaltyRecalculationPending)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty recalculation is currently pending. Retry after recalculation completes.",
                        remainingGlobal,
                        remainingCustomer);
                }

                if (!hasLoyaltyProfile)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty profile has not been evaluated yet. Profile-dependent promotions require an evaluated loyalty profile.",
                        remainingGlobal,
                        remainingCustomer);
                }

                var allowedTiers = ParseStoredAllowedTierCodes(promotion.AllowedTierCodes);
                if (customerTier is null ||
                    !customerTier.IsActive ||
                    !allowedTiers.Contains(customerTier.TierCode, StringComparer.OrdinalIgnoreCase))
                {
                    string expected = allowedTiers.Count > 0 ? string.Join(", ", allowedTiers) : "configured tiers";
                    return new PromotionEligibilityOutcome(
                        false,
                        $"Promotion requires an active loyalty tier in: {expected}.",
                        remainingGlobal,
                        remainingCustomer);
                }
                break;

            case PromotionTargetAudiences.FirstTimeBuyers:
                if (isLoyaltyRecalculationPending)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty recalculation is currently pending. Retry after recalculation completes.",
                        remainingGlobal,
                        remainingCustomer);
                }

                if (!hasLoyaltyProfile)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty profile has not been evaluated yet. Profile-dependent promotions require an evaluated loyalty profile.",
                        remainingGlobal,
                        remainingCustomer);
                }

                if (completedPurchasesCount != 0)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Promotion is limited to first-time buyers with 0 completed purchases.",
                        remainingGlobal,
                        remainingCustomer);
                }
                break;

            case PromotionTargetAudiences.RepeatBuyers:
                if (isLoyaltyRecalculationPending)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty recalculation is currently pending. Retry after recalculation completes.",
                        remainingGlobal,
                        remainingCustomer);
                }

                if (!hasLoyaltyProfile)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Customer loyalty profile has not been evaluated yet. Profile-dependent promotions require an evaluated loyalty profile.",
                        remainingGlobal,
                        remainingCustomer);
                }

                if (completedPurchasesCount < 1)
                {
                    return new PromotionEligibilityOutcome(
                        false,
                        "Promotion is limited to repeat buyers with at least 1 completed purchase.",
                        remainingGlobal,
                        remainingCustomer);
                }
                break;

            default:
                return new PromotionEligibilityOutcome(
                    false,
                    "Unsupported promotion target audience.",
                    remainingGlobal,
                    remainingCustomer);
        }

        return new PromotionEligibilityOutcome(true, null, remainingGlobal, remainingCustomer);
    }

    public static int? ComputeRemainingBenefitRedemptions(
        string limitType,
        int? maxPerCustomer,
        int totalNonVoided,
        int currentYearNonVoided)
    {
        return limitType switch
        {
            LoyaltyBenefitRedemptionLimitTypes.Unlimited => null,
            LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer => Math.Max(0, 1 - totalNonVoided),
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer => maxPerCustomer.HasValue
                ? Math.Max(0, maxPerCustomer.Value - totalNonVoided)
                : 0,
            LoyaltyBenefitRedemptionLimitTypes.OncePerYear => Math.Max(0, 1 - currentYearNonVoided),
            _ => 0
        };
    }

    public static string ResolveOverallEligibilityState(
        Customer customer,
        Lead lead,
        bool hasLoyaltyProfile,
        bool isRecalculationPending)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);

        if (CustomerLoyaltyRules.IsSellerCustomer(customer, lead))
        {
            return OfferOverallStates.NotApplicable;
        }

        if (!CustomerLoyaltyRules.IsActiveBuyerCustomer(customer, lead))
        {
            return OfferOverallStates.InactiveCustomer;
        }

        if (isRecalculationPending)
        {
            return OfferOverallStates.PendingRecalculation;
        }

        return hasLoyaltyProfile
            ? OfferOverallStates.Eligible
            : OfferOverallStates.ProfileNotEvaluated;
    }

    public static bool ResolveCanEvaluateOrRedeem(
        string overallEligibilityState,
        bool hasAnyEligibleOffer)
    {
        if (string.Equals(overallEligibilityState, OfferOverallStates.NotApplicable, StringComparison.Ordinal) ||
            string.Equals(overallEligibilityState, OfferOverallStates.InactiveCustomer, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(overallEligibilityState, OfferOverallStates.Eligible, StringComparison.Ordinal))
        {
            return true;
        }

        // For ProfileNotEvaluated and PendingRecalculation, loyalty-tier benefits and profile-dependent
        // promotions remain blocked, while profile-independent promotions (AllActiveBuyers / ReferredBuyers)
        // remain redeemable whenever at least one offer evaluates as eligible.
        return hasAnyEligibleOffer;
    }

    public static RuleDecision ValidateRedemptionFulfillTransition(
        string currentStatus,
        out bool isAlreadyFulfilled)
    {
        isAlreadyFulfilled = false;
        if (string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Fulfilled, StringComparison.Ordinal))
        {
            isAlreadyFulfilled = true;
            return RuleDecision.Allow();
        }

        if (string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Voided, StringComparison.Ordinal))
        {
            return RuleDecision.Conflict("Cannot fulfill a redemption that has already been voided.");
        }

        if (!string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Recorded, StringComparison.Ordinal))
        {
            return RuleDecision.Conflict($"Unsupported redemption status '{currentStatus}'.");
        }

        return RuleDecision.Allow();
    }

    public static RuleDecision ValidateRedemptionVoidTransition(string currentStatus)
    {
        if (string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Voided, StringComparison.Ordinal))
        {
            return RuleDecision.Conflict("This redemption has already been voided.");
        }

        if (string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Fulfilled, StringComparison.Ordinal))
        {
            return RuleDecision.Conflict(
                "Cannot void a fulfilled redemption because the benefit or promotional service has already been delivered.");
        }

        if (!string.Equals(currentStatus, CustomerBenefitRedemptionStatuses.Recorded, StringComparison.Ordinal))
        {
            return RuleDecision.Conflict($"Unsupported redemption status '{currentStatus}'.");
        }

        return RuleDecision.Allow();
    }

    public static bool TryParseRowVersion(string? rawRowVersion, out byte[]? parsedBytes, out string? errorMessage)
    {
        parsedBytes = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawRowVersion))
        {
            return true;
        }

        try
        {
            var decoded = Convert.FromBase64String(rawRowVersion.Trim());
            if (decoded.Length != 8)
            {
                errorMessage = "RowVersion must be a valid 8-byte base64 concurrency token.";
                return false;
            }

            parsedBytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            errorMessage = "RowVersion is not valid base64.";
            return false;
        }
    }

    public static bool MatchesRowVersion(byte[] currentRowVersion, byte[]? expectedRowVersion)
    {
        if (expectedRowVersion is null)
        {
            return true;
        }

        return currentRowVersion.AsSpan().SequenceEqual(expectedRowVersion);
    }

    public static DateTime? NormalizeUtc(DateTime? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        var dt = value.Value;
        return dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
    }

    public static DateTime SpecifyUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime? SpecifyUtc(DateTime? value) =>
        value.HasValue ? SpecifyUtc(value.Value) : null;

    private static RuleDecision FromLoyaltyDecision(CustomerLoyaltyRules.LoyaltyDecision decision) =>
        new(decision.IsAllowed, decision.StatusCode, decision.ErrorMessage);
}
