using System.Globalization;
using Microsoft.AspNetCore.Http;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized business rules, authorization guards, threshold validation,
/// PaidInFull purchase qualification, and idempotent tier-transition logic
/// for Customer Loyalty Management (Batch 1 foundation).
/// </summary>
internal static class CustomerLoyaltyRules
{
    public const int TierCodeMaxLength = 20;
    public const int TierNameMaxLength = 60;
    public const int NotesMaxLength = 500;
    public const int MaxSearchLength = 200;
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const decimal MaxThresholdAmount = 9999999999999999.99m;

    public sealed record DefaultTierSpec(
        string TierCode,
        string TierName,
        int TierRank,
        int MinimumCompletedPurchases,
        decimal MinimumVerifiedTransactionValue);

    /// <summary>
    /// Configurable tenant defaults calibrated from local historical transaction assessments:
    /// Silver (1 purchase &amp; PHP 10M), Gold (2 purchases &amp; PHP 20M), Platinum (3 purchases &amp; PHP 30M).
    /// </summary>
    public static readonly IReadOnlyList<DefaultTierSpec> DefaultTierSpecs =
    [
        new(LoyaltyTierCodes.Silver, "Silver", 1, 1, 10_000_000m),
        new(LoyaltyTierCodes.Gold, "Gold", 2, 2, 20_000_000m),
        new(LoyaltyTierCodes.Platinum, "Platinum", 3, 3, 30_000_000m),
    ];

    public sealed record LoyaltyDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static LoyaltyDecision Allow() => new(true, StatusCodes.Status200OK);

        public static LoyaltyDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static LoyaltyDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static LoyaltyDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);

        public static LoyaltyDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);

        public static LoyaltyDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public sealed record QualifyingDealCandidate(
        int SalesOpportunityId,
        int LeadId,
        bool OpportunityIsActive,
        string OpportunityStage,
        DateTime? ClosedAt,
        decimal? ClosedAmount,
        int? AcceptedOfferId,
        bool OfferIsActive,
        string? OfferStatus,
        decimal? OfferAmount);

    public sealed record EvaluatedCustomerMetrics(
        string EligibilityStatus,
        bool CanRedeemBenefits,
        int CompletedPurchasesCount,
        decimal VerifiedTransactionValue,
        IReadOnlyList<int> QualifyingOpportunityIds);

    public sealed record EvaluatedProfileTransition(
        string EligibilityStatus,
        bool CanRedeemBenefits,
        int? TargetTierConfigId,
        string FromTierCode,
        string ToTierCode,
        int CompletedPurchasesCount,
        decimal VerifiedTransactionValue,
        DateTime? QualifiedAt,
        bool ShouldRecordHistory,
        bool ProfileChanged);

    public sealed record ValidatedTierUpdate(
        string TierCode,
        string TierName,
        int MinimumCompletedPurchases,
        decimal MinimumVerifiedTransactionValue,
        bool IsActive);

    public sealed record ValidatedDirectoryQuery(
        int Page,
        int PageSize,
        string? Search,
        string? TierCode,
        string? EligibilityStatus,
        string? AssignedAgentUserId);

    public static LoyaltyDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return LoyaltyDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return LoyaltyDecision.Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return LoyaltyDecision.Allow();
    }

    public static LoyaltyDecision AuthorizeAdminOnly(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string forbiddenMessage = "Forbidden: only Administrators can manage customer loyalty tiers or trigger company-wide recalculation.")
    {
        var member = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!member.IsAllowed)
        {
            return member;
        }

        if (!currentUser!.IsAdmin)
        {
            return LoyaltyDecision.Forbidden(forbiddenMessage);
        }

        return LoyaltyDecision.Allow();
    }

    public static LoyaltyDecision EvaluateDirectoryAgentFilter(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? requestedAssignedAgentUserId)
    {
        var member = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!member.IsAllowed)
        {
            return member;
        }

        if (currentUser!.IsAgent &&
            !string.IsNullOrWhiteSpace(requestedAssignedAgentUserId) &&
            !string.Equals(requestedAssignedAgentUserId.Trim(), currentUser.UserId, StringComparison.Ordinal))
        {
            return LoyaltyDecision.Forbidden(
                "Forbidden: Agents cannot filter customer loyalty profiles assigned to another agent.");
        }

        return LoyaltyDecision.Allow();
    }

    public static string ResolveCanonicalAssignedAgentUserId(Customer customer, Lead? lead = null)
    {
        ArgumentNullException.ThrowIfNull(customer);

        var effectiveLead = lead ?? customer.Lead;
        if (!string.IsNullOrWhiteSpace(effectiveLead?.AssignedAgentUserId))
        {
            return effectiveLead.AssignedAgentUserId.Trim();
        }

        return string.IsNullOrWhiteSpace(customer.AssignedAgentUserId)
            ? string.Empty
            : customer.AssignedAgentUserId.Trim();
    }

    public static bool MatchesCanonicalAgentFilter(Customer customer, Lead? lead, string? requestedAssignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(requestedAssignedAgentUserId))
        {
            return true;
        }

        return string.Equals(
            ResolveCanonicalAssignedAgentUserId(customer, lead),
            requestedAssignedAgentUserId.Trim(),
            StringComparison.Ordinal);
    }

    public static LoyaltyDecision EvaluateCustomerLoyaltyReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Customer? customer,
        string? originatingLeadAssignedAgentUserId = null)
    {
        var member = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!member.IsAllowed)
        {
            return member;
        }

        if (customer is null)
        {
            return LoyaltyDecision.NotFound("Customer does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = !string.IsNullOrWhiteSpace(originatingLeadAssignedAgentUserId)
                ? originatingLeadAssignedAgentUserId.Trim()
                : ResolveCanonicalAssignedAgentUserId(customer);

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return LoyaltyDecision.Forbidden(
                    "Forbidden: you can only view loyalty profiles belonging to your own assigned customers.");
            }
        }

        return LoyaltyDecision.Allow();
    }

    public static IResult ToHttpResult(LoyaltyDecision decision)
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

    public static bool IsSellerCustomer(Customer customer, Lead lead)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);

        return !string.Equals(customer.CustomerType, CustomerTypes.Buyer, StringComparison.OrdinalIgnoreCase) ||
               !string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsActiveBuyerCustomer(Customer customer, Lead lead)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);

        return string.Equals(customer.CustomerType, CustomerTypes.Buyer, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(customer.Status, CustomerStatuses.Active, StringComparison.OrdinalIgnoreCase) &&
               lead.IsActive;
    }

    /// <summary>
    /// Evaluates verified completed purchases and cumulative transaction value for a customer,
    /// reusing <see cref="CustomerPaymentRules.CalculateBalanceSummary"/> for PaidInFull checks
    /// and counting each <c>SalesOpportunityId</c> at most once.
    /// </summary>
    public static EvaluatedCustomerMetrics EvaluateCustomerPurchaseMetrics(
        Customer customer,
        Lead lead,
        IEnumerable<QualifyingDealCandidate> opportunityCandidates,
        IEnumerable<CustomerPayment> customerPayments)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(opportunityCandidates);
        ArgumentNullException.ThrowIfNull(customerPayments);

        if (IsSellerCustomer(customer, lead))
        {
            return new EvaluatedCustomerMetrics(
                EligibilityStatus: LoyaltyEligibilityStatuses.NotApplicable,
                CanRedeemBenefits: false,
                CompletedPurchasesCount: 0,
                VerifiedTransactionValue: 0m,
                QualifyingOpportunityIds: Array.Empty<int>());
        }

        bool isActiveBuyer = IsActiveBuyerCustomer(customer, lead);
        string eligibilityStatus = isActiveBuyer
            ? LoyaltyEligibilityStatuses.Eligible
            : LoyaltyEligibilityStatuses.Inactive;

        var paymentsByDealAndOffer = customerPayments
            .Where(p => p.CustomerId == customer.CustomerId)
            .GroupBy(p => (p.SalesOpportunityId, p.OfferId))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CustomerPayment>)g.ToList());

        var countedOpportunityIds = new HashSet<int>();
        decimal cumulativeValue = 0m;

        foreach (var deal in opportunityCandidates)
        {
            if (deal.LeadId != customer.LeadId ||
                !deal.OpportunityIsActive ||
                !string.Equals(deal.OpportunityStage, SalesOpportunityStages.Won, StringComparison.Ordinal) ||
                !deal.ClosedAt.HasValue ||
                !deal.AcceptedOfferId.HasValue ||
                !deal.OfferIsActive ||
                !string.Equals(deal.OfferStatus, OfferStatuses.Accepted, StringComparison.Ordinal) ||
                !deal.OfferAmount.HasValue ||
                deal.OfferAmount.Value <= 0m ||
                !deal.ClosedAmount.HasValue ||
                deal.ClosedAmount.Value != deal.OfferAmount.Value)
            {
                continue;
            }

            if (!paymentsByDealAndOffer.TryGetValue((deal.SalesOpportunityId, deal.AcceptedOfferId.Value), out var dealPayments))
            {
                continue;
            }

            // Reuse exact PaidInFull balance rules from CustomerPaymentRules (excludes Voided/Refunded).
            var balance = CustomerPaymentRules.CalculateBalanceSummary(deal.OfferAmount.Value, dealPayments);
            if (!string.Equals(balance.PaymentProgressStatus, DealPaymentProgressStatuses.PaidInFull, StringComparison.Ordinal) ||
                balance.TotalCompletedAmount != deal.OfferAmount.Value)
            {
                continue;
            }

            if (countedOpportunityIds.Add(deal.SalesOpportunityId))
            {
                cumulativeValue += deal.OfferAmount.Value;
            }
        }

        var orderedIds = countedOpportunityIds.OrderBy(id => id).ToArray();
        return new EvaluatedCustomerMetrics(
            EligibilityStatus: eligibilityStatus,
            CanRedeemBenefits: isActiveBuyer,
            CompletedPurchasesCount: orderedIds.Length,
            VerifiedTransactionValue: decimal.Round(cumulativeValue, 2, MidpointRounding.AwayFromZero),
            QualifyingOpportunityIds: orderedIds);
    }

    /// <summary>
    /// Selects the highest active configurable tier whose AND thresholds are both satisfied.
    /// Returns null when the buyer does not qualify for any configured tier (Standard).
    /// </summary>
    public static LoyaltyTierConfig? ResolveHighestQualifyingTier(
        int completedPurchasesCount,
        decimal verifiedTransactionValue,
        IEnumerable<LoyaltyTierConfig> tierConfigs)
    {
        ArgumentNullException.ThrowIfNull(tierConfigs);

        if (completedPurchasesCount <= 0 || verifiedTransactionValue <= 0m)
        {
            return null;
        }

        foreach (var tier in tierConfigs
            .Where(t => t.IsActive)
            .OrderByDescending(t => t.TierRank))
        {
            if (completedPurchasesCount >= tier.MinimumCompletedPurchases &&
                verifiedTransactionValue >= tier.MinimumVerifiedTransactionValue)
            {
                return tier;
            }
        }

        return null;
    }

    public static string ResolveTierDisplayCode(
        Customer customer,
        Lead lead,
        CustomerLoyaltyProfile? profile,
        IReadOnlyDictionary<int, LoyaltyTierConfig> tiersById)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(tiersById);

        if (IsSellerCustomer(customer, lead))
        {
            return LoyaltyTierCodes.NotApplicable;
        }

        if (profile?.CurrentTierConfig is not null)
        {
            return profile.CurrentTierConfig.TierCode;
        }

        if (profile?.CurrentTierConfigId is int configId && tiersById.TryGetValue(configId, out var tier))
        {
            return tier.TierCode;
        }

        return LoyaltyTierCodes.Standard;
    }

    public static EvaluatedProfileTransition EvaluateProfileTransition(
        Customer customer,
        Lead lead,
        CustomerLoyaltyProfile? existingProfile,
        IReadOnlyCollection<LoyaltyTierConfig> allTiers,
        IReadOnlyDictionary<int, LoyaltyTierConfig> tiersById,
        IEnumerable<QualifyingDealCandidate> opportunityCandidates,
        IEnumerable<CustomerPayment> customerPayments,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(allTiers);
        ArgumentNullException.ThrowIfNull(tiersById);

        var metrics = EvaluateCustomerPurchaseMetrics(customer, lead, opportunityCandidates, customerPayments);

        string fromTierCode = existingProfile is not null
            ? ResolveTierDisplayCode(customer, lead, existingProfile, tiersById)
            : IsSellerCustomer(customer, lead)
                ? LoyaltyTierCodes.NotApplicable
                : LoyaltyTierCodes.Standard;

        if (string.Equals(metrics.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.Ordinal))
        {
            int? targetConfigId = null;
            string toTierCode = LoyaltyTierCodes.NotApplicable;
            bool shouldRecordHistory = existingProfile is not null &&
                                       !string.Equals(fromTierCode, toTierCode, StringComparison.Ordinal);

            // Do not create dummy profile rows for Seller-only customers without an existing profile.
            bool changed = existingProfile is not null &&
                           (existingProfile.CurrentTierConfigId != targetConfigId ||
                            existingProfile.CompletedPurchasesCount != 0 ||
                            existingProfile.VerifiedTransactionValue != 0m ||
                            existingProfile.QualifiedAt.HasValue);

            return new EvaluatedProfileTransition(
                EligibilityStatus: LoyaltyEligibilityStatuses.NotApplicable,
                CanRedeemBenefits: false,
                TargetTierConfigId: targetConfigId,
                FromTierCode: fromTierCode,
                ToTierCode: toTierCode,
                CompletedPurchasesCount: 0,
                VerifiedTransactionValue: 0m,
                QualifiedAt: null,
                ShouldRecordHistory: shouldRecordHistory,
                ProfileChanged: changed);
        }

        // Inactive buyer customers retain their existing loyalty tier & verified metrics as historical record,
        // without receiving upgrades or allowing future benefit redemptions while inactive.
        // When an inactive buyer has no profile yet, initialize their historical snapshot from verified purchases.
        if (string.Equals(metrics.EligibilityStatus, LoyaltyEligibilityStatuses.Inactive, StringComparison.Ordinal))
        {
            if (existingProfile is not null)
            {
                return new EvaluatedProfileTransition(
                    EligibilityStatus: LoyaltyEligibilityStatuses.Inactive,
                    CanRedeemBenefits: false,
                    TargetTierConfigId: existingProfile.CurrentTierConfigId,
                    FromTierCode: fromTierCode,
                    ToTierCode: fromTierCode,
                    CompletedPurchasesCount: existingProfile.CompletedPurchasesCount,
                    VerifiedTransactionValue: existingProfile.VerifiedTransactionValue,
                    QualifiedAt: existingProfile.QualifiedAt,
                    ShouldRecordHistory: false,
                    ProfileChanged: false);
            }

            var inactiveQualifyingTier = ResolveHighestQualifyingTier(
                metrics.CompletedPurchasesCount,
                metrics.VerifiedTransactionValue,
                allTiers);
            int? inactiveTierId = inactiveQualifyingTier?.LoyaltyTierConfigId;
            string inactiveTierCode = inactiveQualifyingTier?.TierCode ?? LoyaltyTierCodes.Standard;

            return new EvaluatedProfileTransition(
                EligibilityStatus: LoyaltyEligibilityStatuses.Inactive,
                CanRedeemBenefits: false,
                TargetTierConfigId: inactiveTierId,
                FromTierCode: LoyaltyTierCodes.Standard,
                ToTierCode: inactiveTierCode,
                CompletedPurchasesCount: metrics.CompletedPurchasesCount,
                VerifiedTransactionValue: metrics.VerifiedTransactionValue,
                QualifiedAt: inactiveTierId.HasValue ? utcNow : null,
                ShouldRecordHistory: inactiveTierId.HasValue,
                ProfileChanged: true);
        }

        var qualifyingTier = ResolveHighestQualifyingTier(
            metrics.CompletedPurchasesCount,
            metrics.VerifiedTransactionValue,
            allTiers);

        int? nextTierConfigId = qualifyingTier?.LoyaltyTierConfigId;
        string nextTierCode = qualifyingTier?.TierCode ?? LoyaltyTierCodes.Standard;

        bool tierChanged = !string.Equals(fromTierCode, nextTierCode, StringComparison.Ordinal);
        DateTime? nextQualifiedAt = nextTierConfigId is null
            ? null
            : (tierChanged ? utcNow : (existingProfile?.QualifiedAt ?? utcNow));

        bool recordHistory = existingProfile is not null
            ? tierChanged
            : nextTierConfigId is not null;

        bool profileChanged = existingProfile is null ||
                              existingProfile.CurrentTierConfigId != nextTierConfigId ||
                              existingProfile.CompletedPurchasesCount != metrics.CompletedPurchasesCount ||
                              existingProfile.VerifiedTransactionValue != metrics.VerifiedTransactionValue ||
                              existingProfile.QualifiedAt != nextQualifiedAt;

        return new EvaluatedProfileTransition(
            EligibilityStatus: LoyaltyEligibilityStatuses.Eligible,
            CanRedeemBenefits: true,
            TargetTierConfigId: nextTierConfigId,
            FromTierCode: fromTierCode,
            ToTierCode: nextTierCode,
            CompletedPurchasesCount: metrics.CompletedPurchasesCount,
            VerifiedTransactionValue: metrics.VerifiedTransactionValue,
            QualifiedAt: nextQualifiedAt,
            ShouldRecordHistory: recordHistory,
            ProfileChanged: profileChanged);
    }

    public static (ValidatedTierUpdate? Input, Dictionary<string, string> Errors, LoyaltyDecision? ConflictOrNotFound)
        ValidateTierUpdate(
            string rawTierCode,
            string? rawTierName,
            int? minimumCompletedPurchases,
            decimal? minimumVerifiedTransactionValue,
            bool? isActive,
            IReadOnlyCollection<LoyaltyTierConfig> existingTiers)
    {
        ArgumentNullException.ThrowIfNull(existingTiers);

        var matchedCode = LoyaltyTierCodes.Configurable.FirstOrDefault(t =>
            string.Equals(t, rawTierCode?.Trim(), StringComparison.OrdinalIgnoreCase));

        if (matchedCode is null)
        {
            return (null, new Dictionary<string, string>(StringComparer.Ordinal),
                LoyaltyDecision.BadRequest(
                    $"Invalid tierCode '{rawTierCode}'. Allowed configurable tiers: {string.Join(", ", LoyaltyTierCodes.Configurable)}."));
        }

        var targetTier = existingTiers.FirstOrDefault(t =>
            string.Equals(t.TierCode, matchedCode, StringComparison.Ordinal));

        if (targetTier is null)
        {
            return (null, new Dictionary<string, string>(StringComparer.Ordinal),
                LoyaltyDecision.NotFound($"Loyalty tier '{matchedCode}' was not found."));
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var trimmedName = string.IsNullOrWhiteSpace(rawTierName) ? null : rawTierName.Trim();

        if (trimmedName is null)
        {
            errors["TierName"] = "TierName is required.";
        }
        else if (trimmedName.Length > TierNameMaxLength)
        {
            errors["TierName"] = $"TierName cannot exceed {TierNameMaxLength} characters.";
        }

        if (!minimumCompletedPurchases.HasValue)
        {
            errors["MinimumCompletedPurchases"] = "MinimumCompletedPurchases is required.";
        }
        else if (minimumCompletedPurchases.Value < 1)
        {
            errors["MinimumCompletedPurchases"] = "MinimumCompletedPurchases must be at least 1.";
        }

        if (!minimumVerifiedTransactionValue.HasValue)
        {
            errors["MinimumVerifiedTransactionValue"] = "MinimumVerifiedTransactionValue is required.";
        }
        else if (minimumVerifiedTransactionValue.Value < 0m)
        {
            errors["MinimumVerifiedTransactionValue"] = "MinimumVerifiedTransactionValue cannot be negative.";
        }
        else if (minimumVerifiedTransactionValue.Value > MaxThresholdAmount)
        {
            errors["MinimumVerifiedTransactionValue"] = "MinimumVerifiedTransactionValue exceeds the maximum supported monetary value.";
        }
        else if (decimal.Round(minimumVerifiedTransactionValue.Value, 2, MidpointRounding.AwayFromZero) != minimumVerifiedTransactionValue.Value)
        {
            errors["MinimumVerifiedTransactionValue"] = "MinimumVerifiedTransactionValue cannot have more than 2 decimal places.";
        }

        if (errors.Count > 0)
        {
            return (null, errors, null);
        }

        bool effectiveIsActive = isActive ?? targetTier.IsActive;
        int newMinPurchases = minimumCompletedPurchases!.Value;
        decimal newMinValue = minimumVerifiedTransactionValue!.Value;

        // Enforce monotonic progression across Silver (1) -> Gold (2) -> Platinum (3).
        foreach (var peer in existingTiers.Where(t => !string.Equals(t.TierCode, matchedCode, StringComparison.Ordinal)))
        {
            if (peer.TierRank < targetTier.TierRank)
            {
                if (newMinPurchases < peer.MinimumCompletedPurchases ||
                    newMinValue < peer.MinimumVerifiedTransactionValue ||
                    (newMinPurchases == peer.MinimumCompletedPurchases && newMinValue == peer.MinimumVerifiedTransactionValue))
                {
                    return (null, errors, LoyaltyDecision.Conflict(
                        $"{matchedCode} (rank {targetTier.TierRank}) thresholds must meet or exceed {peer.TierCode} ({peer.MinimumCompletedPurchases} purchase(s), PHP {peer.MinimumVerifiedTransactionValue:N2}) and be strictly higher on at least one threshold."));
                }
            }
            else if (peer.TierRank > targetTier.TierRank)
            {
                if (newMinPurchases > peer.MinimumCompletedPurchases ||
                    newMinValue > peer.MinimumVerifiedTransactionValue ||
                    (newMinPurchases == peer.MinimumCompletedPurchases && newMinValue == peer.MinimumVerifiedTransactionValue))
                {
                    return (null, errors, LoyaltyDecision.Conflict(
                        $"{matchedCode} (rank {targetTier.TierRank}) thresholds cannot exceed {peer.TierCode} ({peer.MinimumCompletedPurchases} purchase(s), PHP {peer.MinimumVerifiedTransactionValue:N2}) and must remain strictly lower on at least one threshold."));
                }
            }
        }

        return (
            new ValidatedTierUpdate(
                TierCode: matchedCode,
                TierName: trimmedName!,
                MinimumCompletedPurchases: newMinPurchases,
                MinimumVerifiedTransactionValue: newMinValue,
                IsActive: effectiveIsActive),
            errors,
            null);
    }

    public static (ValidatedDirectoryQuery? Query, Dictionary<string, string> Errors) ValidateDirectoryQuery(
        int? page,
        int? pageSize,
        string? search,
        string? tierCode,
        string? eligibilityStatus,
        string? assignedAgentUserId)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        int effectivePage = page ?? DefaultPage;
        if (effectivePage < 1)
        {
            errors["page"] = "page must be at least 1.";
        }

        int effectivePageSize = pageSize ?? DefaultPageSize;
        if (effectivePageSize < 1 || effectivePageSize > MaxPageSize)
        {
            errors["pageSize"] = $"pageSize must be between 1 and {MaxPageSize}.";
        }

        string? trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
        {
            errors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
        }

        string? matchedTier = null;
        string? trimmedTier = string.IsNullOrWhiteSpace(tierCode) ? null : tierCode.Trim();
        if (trimmedTier is not null)
        {
            matchedTier = LoyaltyTierCodes.AllHistoryCodes.FirstOrDefault(t =>
                string.Equals(t, trimmedTier, StringComparison.OrdinalIgnoreCase));

            if (matchedTier is null)
            {
                errors["tierCode"] =
                    $"tierCode must be one of: {string.Join(", ", LoyaltyTierCodes.AllHistoryCodes)}.";
            }
        }

        string? matchedEligibility = null;
        string? trimmedEligibility = string.IsNullOrWhiteSpace(eligibilityStatus) ? null : eligibilityStatus.Trim();
        if (trimmedEligibility is not null)
        {
            matchedEligibility = LoyaltyEligibilityStatuses.All.FirstOrDefault(s =>
                string.Equals(s, trimmedEligibility, StringComparison.OrdinalIgnoreCase));

            if (matchedEligibility is null)
            {
                errors["eligibilityStatus"] =
                    $"eligibilityStatus must be one of: {string.Join(", ", LoyaltyEligibilityStatuses.All)}.";
            }
        }

        string? trimmedAgent = string.IsNullOrWhiteSpace(assignedAgentUserId) ? null : assignedAgentUserId.Trim();
        if (trimmedAgent is not null && trimmedAgent.Length > 450)
        {
            errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedDirectoryQuery(
                Page: effectivePage,
                PageSize: effectivePageSize,
                Search: trimmedSearch,
                TierCode: matchedTier,
                EligibilityStatus: matchedEligibility,
                AssignedAgentUserId: trimmedAgent),
            errors);
    }

    public static LoyaltyTierConfig? FindNextHigherTier(
        LoyaltyTierConfig? currentTier,
        IReadOnlyCollection<LoyaltyTierConfig> allTiers,
        bool canRedeemBenefits)
    {
        if (!canRedeemBenefits)
        {
            return null;
        }

        int currentRank = currentTier?.TierRank ?? 0;
        return allTiers
            .Where(t => t.IsActive && t.TierRank > currentRank)
            .OrderBy(t => t.TierRank)
            .FirstOrDefault();
    }

    public static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    public static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;

    public static string? NormalizeNotes(string? rawNotes)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
        {
            return null;
        }

        var trimmed = rawNotes.Trim();
        return trimmed.Length <= NotesMaxLength
            ? trimmed
            : trimmed[..NotesMaxLength];
    }

    public static string BuildDedupKey(string scope, int? customerId, int? leadId) => scope switch
    {
        LoyaltyRecalculationScopes.Customer when customerId is > 0 => $"Customer:{customerId.Value}",
        LoyaltyRecalculationScopes.Lead when leadId is > 0 => $"Lead:{leadId.Value}",
        LoyaltyRecalculationScopes.TenantAll => LoyaltyRecalculationScopes.TenantAll,
        _ => throw new ArgumentException($"Invalid loyalty recalculation scope '{scope}'.", nameof(scope))
    };

    public static string SanitizeRecalculationError(Exception? ex)
    {
        if (ex is null)
        {
            return "Loyalty recalculation failed.";
        }

        var message = ex.Message?.Trim();
        if (string.IsNullOrWhiteSpace(message))
        {
            return $"{ex.GetType().Name}: Loyalty recalculation failed.";
        }

        string[] sensitiveMarkers =
        [
            "Password=",
            "Pwd=",
            "User ID=",
            "UID=",
            "ConnectionString",
            "Bearer ",
            "Secret=",
            "Token=",
            "AccountKey=",
            "SharedAccessSignature",
            "Data Source=",
            "Server=",
            "@"
        ];

        for (var current = ex; current is not null; current = current.InnerException)
        {
            var currentMsg = current.Message;
            if (string.IsNullOrWhiteSpace(currentMsg))
            {
                continue;
            }

            if (sensitiveMarkers.Any(m => currentMsg.Contains(m, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{ex.GetType().Name}: Loyalty recalculation failed due to a protected system or connection error.";
            }
        }

        var combined = $"{ex.GetType().Name}: {message}";
        return combined.Length <= 500
            ? combined
            : combined[..500];
    }

    public static (LoyaltyRecalculationRequest Request, bool IsNew) ApplyEnqueuedRequest(
        LoyaltyRecalculationRequest? existingOpen,
        string scope,
        int? customerId,
        int? leadId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes,
        DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(triggerSource);

        var dedupKey = BuildDedupKey(scope, customerId, leadId);
        var cleanTrigger = AuditLogRules.Truncate(triggerSource.Trim(), 50);
        var cleanRef = string.IsNullOrWhiteSpace(triggerReferenceId)
            ? null
            : AuditLogRules.Truncate(triggerReferenceId.Trim(), 100);
        var cleanActor = string.IsNullOrWhiteSpace(actorUserId)
            ? null
            : AuditLogRules.Truncate(actorUserId.Trim(), 450);
        var cleanNotes = NormalizeNotes(notes);

        if (existingOpen is not null)
        {
            existingOpen.Status = LoyaltyRecalculationRequestStatuses.Pending;
            existingOpen.TriggerSource = cleanTrigger;
            existingOpen.TriggerReferenceId = cleanRef;
            existingOpen.RequestedByUserId = cleanActor;
            existingOpen.Notes = cleanNotes;
            existingOpen.LastError = null;
            existingOpen.ClaimToken = null;
            existingOpen.LockedUntilUtc = null;
            existingOpen.CompletedAt = null;
            existingOpen.RequestedAt = utcNow;
            return (existingOpen, false);
        }

        var created = new LoyaltyRecalculationRequest
        {
            Scope = scope,
            CustomerId = scope == LoyaltyRecalculationScopes.Customer ? customerId : null,
            LeadId = scope == LoyaltyRecalculationScopes.Lead ? leadId : null,
            DedupKey = dedupKey,
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = cleanTrigger,
            TriggerReferenceId = cleanRef,
            RequestedByUserId = cleanActor,
            Notes = cleanNotes,
            AttemptCount = 0,
            RequestedAt = utcNow
        };

        return (created, true);
    }
}
