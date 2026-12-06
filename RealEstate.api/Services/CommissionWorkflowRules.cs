using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized authorization, validation, calculation, rounding, lifecycle transition,
/// deduplication, and MasterCRM actor/agent verification rules for Commission Management (v2).
/// </summary>
internal static class CommissionWorkflowRules
{
    public const int RuleCodeMaxLength = 50;
    public const int RuleNameMaxLength = 150;
    public const int RuleDescriptionMaxLength = 500;
    public const int CommissionCodeMaxLength = 50;
    public const int IdempotencyKeyMaxLength = 64;
    public const int NotesMaxLength = 1000;
    public const int PayoutReferenceMaxLength = 100;
    public const int CancellationReasonMaxLength = 500;
    public const decimal MaxRatePercent = 100m;

    public enum UniqueConstraintConflictKind
    {
        None = 0,
        DuplicateRuleCode = 1,
        MultipleActiveRules = 2,
        DuplicateCommissionCode = 3,
        DuplicateActiveOpportunityCommission = 4,
        DuplicateIdempotencyKey = 5,
        Other = 6
    }

    public sealed record CommissionDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static CommissionDecision Allow() => new(true, StatusCodes.Status200OK);

        public static CommissionDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static CommissionDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static CommissionDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);

        public static CommissionDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);

        public static CommissionDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public sealed record ValidatedCommissionRuleInput(
        string Name,
        string? Description,
        decimal? RatePercent,
        bool ActivateImmediately);

    public sealed record ValidatedMarkPaidInput(
        DateOnly PayoutDate,
        string PayoutMethod,
        string? PayoutReference);

    public sealed record DealPaymentContext(
        string ProgressStatus,
        string DisplayLabel,
        decimal TotalCompletedAmount,
        decimal? RemainingBalance);

    public sealed record CreditedAgentResolution(
        bool IsEligible,
        string UserId,
        string? FullName,
        string? Email,
        string? IneligibilityReason);

    public static CommissionDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return CommissionDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return CommissionDecision.Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision AuthorizeAdminOnly(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string forbiddenMessage = "Forbidden: only Administrators can manage commission rules and agent commissions.")
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (!currentUser!.IsAdmin)
        {
            return CommissionDecision.Forbidden(forbiddenMessage);
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision EvaluateRuleListAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        bool? requestedIsActive)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (currentUser!.IsAgent && requestedIsActive == false)
        {
            return CommissionDecision.Forbidden(
                "Forbidden: Agents can only view the currently active company commission rule.");
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision EvaluateCommissionListAgentFilter(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? requestedCreditedAgentUserId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (currentUser!.IsAgent &&
            !string.IsNullOrWhiteSpace(requestedCreditedAgentUserId) &&
            !string.Equals(requestedCreditedAgentUserId.Trim(), currentUser.UserId, StringComparison.Ordinal))
        {
            return CommissionDecision.Forbidden(
                "Forbidden: Agents can only view their own commission records.");
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision EvaluateCommissionReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        AgentCommission? commission)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (commission is null)
        {
            return CommissionDecision.NotFound("Commission record does not exist.");
        }

        if (currentUser!.IsAgent &&
            !string.Equals(commission.CreditedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
        {
            return CommissionDecision.Forbidden(
                "Forbidden: you can only view your own commission records.");
        }

        return CommissionDecision.Allow();
    }

    /// <summary>
    /// Calculates the commission amount from BasisAmount * (RatePercent / 100) using exact decimal math,
    /// rounded to 2 decimal places using MidpointRounding.AwayFromZero.
    /// </summary>
    public static decimal CalculatePercentageCommission(decimal basisAmount, decimal ratePercent)
    {
        if (basisAmount <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(basisAmount), "BasisAmount must be greater than zero.");
        }

        if (ratePercent <= 0m || ratePercent > MaxRatePercent)
        {
            throw new ArgumentOutOfRangeException(nameof(ratePercent), "RatePercent must be greater than 0 and at most 100.");
        }

        return decimal.Round(basisAmount * (ratePercent / 100m), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Derives the calendar EarnedDate from SalesOpportunity.ClosedAt while preserving UTC semantics.
    /// Converts DateTimeKind.Local to UTC cleanly; treats DateTimeKind.Utc and SQL Server datetime2
    /// (DateTimeKind.Unspecified stored from DateTime.UtcNow) directly without mislabeling Local values.
    /// </summary>
    public static DateOnly DeriveEarnedDate(DateTime closedAt)
    {
        var utcClosedAt = closedAt.Kind == DateTimeKind.Local
            ? closedAt.ToUniversalTime()
            : closedAt;

        return DateOnly.FromDateTime(utcClosedAt);
    }

    public static (ValidatedCommissionRuleInput? Input, Dictionary<string, string> Errors) ValidateCreateRuleInput(
        string? name,
        decimal? ratePercent,
        string? description,
        bool? activateImmediately)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var trimmedName = ValidateRuleName(name, errors);
        var trimmedDescription = ValidateRuleDescription(description, errors);
        var validatedRate = ValidateRatePercent(ratePercent, required: true, errors);

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedCommissionRuleInput(
                Name: trimmedName!,
                Description: trimmedDescription,
                RatePercent: validatedRate!.Value,
                ActivateImmediately: activateImmediately ?? true),
            errors);
    }

    public static (ValidatedCommissionRuleInput? Input, Dictionary<string, string> Errors) ValidateUpdateRuleInput(
        string? name,
        decimal? ratePercent,
        string? description)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var trimmedName = ValidateRuleName(name, errors);
        var trimmedDescription = ValidateRuleDescription(description, errors);
        var validatedRate = ValidateRatePercent(ratePercent, required: false, errors);

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (
            new ValidatedCommissionRuleInput(
                Name: trimmedName!,
                Description: trimmedDescription,
                RatePercent: validatedRate,
                ActivateImmediately: false),
            errors);
    }

    public static CommissionDecision EvaluateRuleUpdate(
        CommissionRule? existingRule,
        bool isReferencedByCommissions,
        decimal? requestedRatePercent)
    {
        if (existingRule is null)
        {
            return CommissionDecision.NotFound("Commission rule does not exist.");
        }

        if (isReferencedByCommissions &&
            requestedRatePercent.HasValue &&
            requestedRatePercent.Value != existingRule.RatePercent)
        {
            return CommissionDecision.Conflict(
                $"Commission rule '{existingRule.RuleCode}' is already referenced by one or more commission records, so its RatePercent ({existingRule.RatePercent:0.####}%) is immutable. Create and activate a new commission rule to change the rate.");
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision EvaluateDealEligibility(
        SalesOpportunity? opportunity,
        Offer? acceptedOffer,
        CommissionRule? activeRule,
        bool hasActiveExistingCommission)
    {
        if (opportunity is null)
        {
            return CommissionDecision.NotFound("Sales opportunity does not exist.");
        }

        if (!opportunity.IsActive)
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} is archived and not eligible for commission creation.");
        }

        if (!string.Equals(opportunity.Stage, SalesOpportunityStages.Won, StringComparison.Ordinal))
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} is in '{opportunity.Stage}' stage. Only '{SalesOpportunityStages.Won}' opportunities are eligible for commission creation.");
        }

        if (!opportunity.ClosedAt.HasValue)
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} is missing ClosedAt and cannot derive an EarnedDate.");
        }

        if (acceptedOffer is null ||
            !acceptedOffer.IsActive ||
            acceptedOffer.SalesOpportunityId != opportunity.SalesOpportunityId ||
            !string.Equals(acceptedOffer.Status, OfferStatuses.Accepted, StringComparison.Ordinal))
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} does not have an active '{OfferStatuses.Accepted}' offer.");
        }

        if (acceptedOffer.OfferAmount <= 0m ||
            !opportunity.ClosedAmount.HasValue ||
            opportunity.ClosedAmount.Value != acceptedOffer.OfferAmount)
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} ClosedAmount does not match its active Accepted OfferAmount.");
        }

        if (hasActiveExistingCommission)
        {
            return CommissionDecision.Conflict(
                $"Sales opportunity '{opportunity.OpportunityCode}' already has an active commission record. Cancel an existing Pending or Approved commission before creating another.");
        }

        if (activeRule is null || !activeRule.IsActive)
        {
            return CommissionDecision.Conflict(
                "No active company-wide commission rule is configured. Configure and activate a commission rule first.");
        }

        return CommissionDecision.Allow();
    }

    public static CommissionDecision EvaluatePreviewConcurrency(
        CommissionRule activeRule,
        int? expectedCommissionRuleId,
        decimal? expectedRatePercent)
    {
        ArgumentNullException.ThrowIfNull(activeRule);

        if (expectedCommissionRuleId.HasValue &&
            expectedCommissionRuleId.Value != activeRule.CommissionRuleId)
        {
            return CommissionDecision.Conflict(
                "The active company commission rule changed since preview. Refresh the preview before creating the commission.");
        }

        if (expectedRatePercent.HasValue &&
            expectedRatePercent.Value != activeRule.RatePercent)
        {
            return CommissionDecision.Conflict(
                "The active company commission rate changed since preview. Refresh the preview before creating the commission.");
        }

        return CommissionDecision.Allow();
    }

    public static DealPaymentContext CalculateReadOnlyPaymentContext(
        string? leadType,
        bool hasConvertedCustomer,
        decimal acceptedOfferAmount,
        decimal completedPaymentsTotal)
    {
        if (string.Equals(leadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase))
        {
            return new DealPaymentContext(
                CommissionDealPaymentProgressStatuses.NotApplicable,
                "N/A (Seller)",
                0m,
                null);
        }

        if (!hasConvertedCustomer)
        {
            return new DealPaymentContext(
                CommissionDealPaymentProgressStatuses.NotApplicable,
                "N/A (Unconverted)",
                0m,
                null);
        }

        var safeCompleted = completedPaymentsTotal < 0m ? 0m : completedPaymentsTotal;
        var remaining = acceptedOfferAmount - safeCompleted;
        if (remaining < 0m)
        {
            remaining = 0m;
        }

        string status = safeCompleted <= 0m
            ? CommissionDealPaymentProgressStatuses.Unpaid
            : safeCompleted < acceptedOfferAmount
                ? CommissionDealPaymentProgressStatuses.PartiallyPaid
                : CommissionDealPaymentProgressStatuses.PaidInFull;

        string display = status switch
        {
            DealPaymentProgressStatuses.PartiallyPaid => "Partially Paid",
            DealPaymentProgressStatuses.PaidInFull => "Paid in Full",
            _ => "Unpaid"
        };

        return new DealPaymentContext(status, display, safeCompleted, remaining);
    }

    public static CommissionDecision EvaluateApprove(AgentCommission? commission)
    {
        if (commission is null)
        {
            return CommissionDecision.NotFound("Commission record does not exist.");
        }

        if (!string.Equals(commission.Status, AgentCommissionStatuses.Pending, StringComparison.Ordinal))
        {
            return CommissionDecision.Conflict(
                $"Commission '{commission.CommissionCode}' has status '{commission.Status}'. Only '{AgentCommissionStatuses.Pending}' commissions can be approved.");
        }

        return CommissionDecision.Allow();
    }

    public static (ValidatedMarkPaidInput? Input, Dictionary<string, string> Errors, CommissionDecision? StatusConflict)
        EvaluateMarkPaid(
            AgentCommission? commission,
            DateOnly? rawPayoutDate,
            string? rawPayoutMethod,
            string? rawPayoutReference,
            IReadOnlyDictionary<string, string>? deserializationErrors = null,
            DateOnly? utcToday = null)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (deserializationErrors is not null)
        {
            foreach (var kv in deserializationErrors)
            {
                errors[kv.Key] = kv.Value;
            }
        }

        if (commission is null)
        {
            return (null, errors, CommissionDecision.NotFound("Commission record does not exist."));
        }

        if (!string.Equals(commission.Status, AgentCommissionStatuses.Approved, StringComparison.Ordinal))
        {
            return (null, errors, CommissionDecision.Conflict(
                $"Commission '{commission.CommissionCode}' has status '{commission.Status}'. Only '{AgentCommissionStatuses.Approved}' commissions can be marked as Paid."));
        }

        var effectiveToday = utcToday ?? DateOnly.FromDateTime(DateTime.UtcNow);
        DateOnly effectivePayoutDate = effectiveToday;
        if (!errors.ContainsKey("PayoutDate"))
        {
            effectivePayoutDate = rawPayoutDate ?? effectiveToday;
            if (effectivePayoutDate < commission.EarnedDate)
            {
                errors["PayoutDate"] =
                    $"PayoutDate ({effectivePayoutDate:yyyy-MM-dd}) cannot be earlier than EarnedDate ({commission.EarnedDate:yyyy-MM-dd}).";
            }
            else if (effectivePayoutDate > effectiveToday)
            {
                errors["PayoutDate"] =
                    $"PayoutDate ({effectivePayoutDate:yyyy-MM-dd}) cannot be in the future (after {effectiveToday:yyyy-MM-dd} UTC).";
            }
        }

        var trimmedMethod = TrimOrNull(rawPayoutMethod);
        string? matchedMethod = null;
        if (trimmedMethod is null)
        {
            errors["PayoutMethod"] = "PayoutMethod is required.";
        }
        else
        {
            matchedMethod = CommissionPayoutMethods.All.FirstOrDefault(m =>
                string.Equals(m, trimmedMethod, StringComparison.OrdinalIgnoreCase));

            if (matchedMethod is null)
            {
                errors["PayoutMethod"] =
                    $"PayoutMethod must be one of: {string.Join(", ", CommissionPayoutMethods.All)}.";
            }
        }

        var trimmedReference = TrimOrNull(rawPayoutReference);
        if (trimmedReference is not null && trimmedReference.Length > PayoutReferenceMaxLength)
        {
            errors["PayoutReference"] = $"PayoutReference cannot exceed {PayoutReferenceMaxLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors, null);
        }

        return (
            new ValidatedMarkPaidInput(
                PayoutDate: effectivePayoutDate,
                PayoutMethod: matchedMethod!,
                PayoutReference: trimmedReference),
            errors,
            null);
    }

    public static (string? Reason, CommissionDecision? Error) EvaluateCancel(
        AgentCommission? commission,
        string? rawReason)
    {
        if (commission is null)
        {
            return (null, CommissionDecision.NotFound("Commission record does not exist."));
        }

        if (string.Equals(commission.Status, AgentCommissionStatuses.Paid, StringComparison.Ordinal))
        {
            return (null, CommissionDecision.Conflict(
                $"Commission '{commission.CommissionCode}' is '{AgentCommissionStatuses.Paid}' and immutable; it cannot be cancelled."));
        }

        if (string.Equals(commission.Status, AgentCommissionStatuses.Cancelled, StringComparison.Ordinal))
        {
            return (null, CommissionDecision.Conflict(
                $"Commission '{commission.CommissionCode}' is already '{AgentCommissionStatuses.Cancelled}'."));
        }

        var trimmedReason = TrimOrNull(rawReason);
        if (trimmedReason is null)
        {
            return (null, CommissionDecision.BadRequest("Cancellation reason is required."));
        }

        if (trimmedReason.Length > CancellationReasonMaxLength)
        {
            return (null, CommissionDecision.BadRequest(
                $"Cancellation reason cannot exceed {CancellationReasonMaxLength} characters."));
        }

        return (trimmedReason, null);
    }

    public static async Task<IResult?> ValidateActorInMasterDbAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IAuthenticatedUserAccessor? currentUser,
        bool requireAdmin,
        CancellationToken cancellationToken)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            return Results.Unauthorized();
        }

        if (requireAdmin && !currentUser.IsAdmin)
        {
            return Results.Json(
                new { message = "Forbidden: only Administrators can perform this commission action." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!currentUser.IsAdmin && !currentUser.IsAgent)
        {
            return Results.Json(
                new { message = "Forbidden: user does not hold an authorized CRM role." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var expectedRole = currentUser.IsAdmin ? AppRoles.Admin : AppRoles.Agent;
        var normalizedExpectedRole = expectedRole.ToUpperInvariant();

        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUser.UserId)
            .Select(u => new
            {
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.LockoutEnabled,
                u.LockoutEnd,
                HasExpectedRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedExpectedRole || r.Name == expectedRole)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (user.CompanyId != companyId || !user.IsActive)
        {
            return Results.Json(
                new { message = "Forbidden: user account is not active in this company." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.Json(
                new { message = "Forbidden: user account is currently locked out." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!user.HasExpectedRole)
        {
            return Results.Json(
                new { message = $"Forbidden: user no longer holds the required '{expectedRole}' role." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return null;
    }

    /// <summary>
    /// Validates that the credited Agent (SalesOpportunity.AssignedAgentUserId) belongs to the same company,
    /// has IsActive == true, and still holds the Agent role in MasterCRM.
    /// Deliberately does NOT reject temporarily locked-out active Agents (LockoutEnd in the future).
    /// </summary>
    public static async Task<CreditedAgentResolution> ValidateCreditedAgentInMasterDbAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string? creditedAgentUserId,
        CancellationToken cancellationToken)
    {
        var trimmedId = TrimOrNull(creditedAgentUserId);
        if (trimmedId is null)
        {
            return new CreditedAgentResolution(
                false,
                string.Empty,
                null,
                null,
                "Sales opportunity does not have an assigned Agent.");
        }

        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();
        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == trimmedId)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email,
                u.CompanyId,
                u.IsActive,
                HasAgentRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return new CreditedAgentResolution(
                false,
                trimmedId,
                null,
                null,
                $"Credited agent '{trimmedId}' no longer exists in MasterCRM.");
        }

        var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(user.FirstName, user.MiddleName, user.LastName);
        if (string.IsNullOrWhiteSpace(fullName))
        {
            fullName = user.Email ?? user.Id;
        }

        if (user.CompanyId != companyId)
        {
            return new CreditedAgentResolution(
                false,
                user.Id,
                fullName,
                user.Email,
                $"Credited agent '{fullName}' does not belong to company {companyId}.");
        }

        if (!user.IsActive)
        {
            return new CreditedAgentResolution(
                false,
                user.Id,
                fullName,
                user.Email,
                $"Credited agent '{fullName}' is inactive and ineligible for new commission creation.");
        }

        if (!user.HasAgentRole)
        {
            return new CreditedAgentResolution(
                false,
                user.Id,
                fullName,
                user.Email,
                $"Credited agent '{fullName}' no longer holds the '{AppRoles.Agent}' role in this company.");
        }

        return new CreditedAgentResolution(true, user.Id, fullName, user.Email, null);
    }

    public static async Task<string> GenerateUniqueRuleCodeAsync(
        TenantCRMdbContext db,
        CancellationToken cancellationToken,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(db);

        var nextSequence = (await db.CommissionRules
            .AsNoTracking()
            .MaxAsync(r => (int?)r.CommissionRuleId, cancellationToken) ?? 0) + 1;

        var baseCode = $"CMR-{nextSequence:D5}";
        if (!await db.CommissionRules.AsNoTracking().AnyAsync(r => r.RuleCode == baseCode, cancellationToken))
        {
            return baseCode;
        }

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var candidate = $"{baseCode}-{suffix}";
            if (candidate.Length > RuleCodeMaxLength)
            {
                candidate = candidate[..RuleCodeMaxLength];
            }

            if (!await db.CommissionRules.AsNoTracking().AnyAsync(r => r.RuleCode == candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Unable to generate a unique RuleCode after {maxAttempts} attempts.");
    }

    public static async Task<string> GenerateUniqueCommissionCodeAsync(
        TenantCRMdbContext db,
        CancellationToken cancellationToken,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(db);

        var nextSequence = (await db.AgentCommissions
            .AsNoTracking()
            .MaxAsync(c => (int?)c.AgentCommissionId, cancellationToken) ?? 0) + 1;

        var baseCode = $"COM-{nextSequence:D5}";
        if (!await db.AgentCommissions.AsNoTracking().AnyAsync(c => c.CommissionCode == baseCode, cancellationToken))
        {
            return baseCode;
        }

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var candidate = $"{baseCode}-{suffix}";
            if (candidate.Length > CommissionCodeMaxLength)
            {
                candidate = candidate[..CommissionCodeMaxLength];
            }

            if (!await db.AgentCommissions.AsNoTracking().AnyAsync(c => c.CommissionCode == candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Unable to generate a unique CommissionCode after {maxAttempts} attempts.");
    }

    public static UniqueConstraintConflictKind ClassifyUniqueConstraintConflict(string? sqlErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(sqlErrorMessage))
        {
            return UniqueConstraintConflictKind.Other;
        }

        if (sqlErrorMessage.Contains("UX_CommissionRules_RuleCode", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateRuleCode;
        }

        if (sqlErrorMessage.Contains("UX_CommissionRules_SingleActive", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.MultipleActiveRules;
        }

        if (sqlErrorMessage.Contains("UX_AgentCommissions_CommissionCode", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateCommissionCode;
        }

        if (sqlErrorMessage.Contains("UX_AgentCommissions_SalesOpportunity_Active", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateActiveOpportunityCommission;
        }

        if (sqlErrorMessage.Contains("UX_AgentCommissions_IdempotencyKey", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateIdempotencyKey;
        }

        return UniqueConstraintConflictKind.Other;
    }

    public static IResult ToHttpResult(CommissionDecision decision)
    {
        if (decision.IsAllowed)
        {
            throw new InvalidOperationException("Cannot convert an allowed CommissionDecision into an error HTTP result.");
        }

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

    private static string? ValidateRuleName(string? name, Dictionary<string, string> errors)
    {
        var trimmed = TrimOrNull(name);
        if (trimmed is null)
        {
            errors["Name"] = "Name is required.";
            return null;
        }

        if (trimmed.Length > RuleNameMaxLength)
        {
            errors["Name"] = $"Name cannot exceed {RuleNameMaxLength} characters.";
            return null;
        }

        return trimmed;
    }

    private static string? ValidateRuleDescription(string? description, Dictionary<string, string> errors)
    {
        var trimmed = TrimOrNull(description);
        if (trimmed is not null && trimmed.Length > RuleDescriptionMaxLength)
        {
            errors["Description"] = $"Description cannot exceed {RuleDescriptionMaxLength} characters.";
            return null;
        }

        return trimmed;
    }

    private static decimal? ValidateRatePercent(
        decimal? ratePercent,
        bool required,
        Dictionary<string, string> errors)
    {
        if (!ratePercent.HasValue)
        {
            if (required)
            {
                errors["RatePercent"] = "RatePercent is required.";
            }

            return null;
        }

        if (ratePercent.Value <= 0m || ratePercent.Value > MaxRatePercent)
        {
            errors["RatePercent"] = $"RatePercent must be greater than 0 and at most {MaxRatePercent}.";
            return null;
        }

        if (decimal.Round(ratePercent.Value, 4, MidpointRounding.AwayFromZero) != ratePercent.Value)
        {
            errors["RatePercent"] = "RatePercent cannot have more than 4 decimal places.";
            return null;
        }

        return ratePercent.Value;
    }

    public static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
