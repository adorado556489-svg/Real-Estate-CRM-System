using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized authorization, ownership, validation, balance arithmetic, deduplication,
/// code generation, and reversal rules for the Customer Payments module.
/// </summary>
internal static class CustomerPaymentRules
{
    public const int PaymentCodeMaxLength = 50;
    public const int ReferenceNumberMaxLength = 100;
    public const int IdempotencyKeyMaxLength = 64;
    public const int StatusReasonMaxLength = 500;
    public const int NotesMaxLength = 1000;
    public const decimal MaxPaymentAmount = 9999999999999999.99m;

    public enum UniqueConstraintConflictKind
    {
        None = 0,
        DuplicatePaymentCode = 1,
        DuplicateIdempotencyKey = 2,
        DuplicateCompletedReference = 3,
        Other = 4
    }

    public sealed record PaymentDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static PaymentDecision Allow() => new(true, StatusCodes.Status200OK);

        public static PaymentDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static PaymentDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static PaymentDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);

        public static PaymentDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);

        public static PaymentDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public sealed record ValidatedRecordPaymentInput(
        int CustomerId,
        int SalesOpportunityId,
        int OfferId,
        decimal Amount,
        DateOnly PaymentDate,
        string PaymentType,
        string PaymentMethod,
        string? ReferenceNumber,
        string? IdempotencyKey,
        string? Notes);

    public sealed record DealPaymentSummary(
        decimal AcceptedOfferAmount,
        decimal TotalCompletedAmount,
        decimal RemainingBalance,
        string PaymentProgressStatus,
        int CompletedPaymentCount,
        int TotalPaymentCount);

    public static PaymentDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return PaymentDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return PaymentDecision.Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision AuthorizePaymentRecorder(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId) =>
        AuthorizeCompanyMember(currentUser, routeCompanyId);

    public static PaymentDecision AuthorizePaymentReversalActor(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (!currentUser!.IsAdmin)
        {
            return PaymentDecision.Forbidden(
                "Forbidden: only Administrators can void or refund customer payments.");
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision EvaluatePaymentListAgentFilter(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? requestedAssignedAgentUserId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (currentUser!.IsAgent &&
            !string.IsNullOrWhiteSpace(requestedAssignedAgentUserId) &&
            !string.Equals(requestedAssignedAgentUserId.Trim(), currentUser.UserId, StringComparison.Ordinal))
        {
            return PaymentDecision.Forbidden(
                "Forbidden: Agents cannot filter payments assigned to another agent.");
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision EvaluatePaymentReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        CustomerPayment? payment,
        string? originatingLeadAssignedAgentUserId = null)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (payment is null)
        {
            return PaymentDecision.NotFound("Customer payment does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = originatingLeadAssignedAgentUserId
                ?? payment.Customer?.Lead?.AssignedAgentUserId
                ?? payment.AssignedAgentUserId;

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return PaymentDecision.Forbidden(
                    "Forbidden: you can only view payments belonging to your own assigned customers.");
            }
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision EvaluateCustomerPaymentsReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Customer? customer,
        string? originatingLeadAssignedAgentUserId = null)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (customer is null)
        {
            return PaymentDecision.NotFound("Customer does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = originatingLeadAssignedAgentUserId
                ?? customer.Lead?.AssignedAgentUserId
                ?? customer.AssignedAgentUserId;

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return PaymentDecision.Forbidden(
                    "Forbidden: you can only view payment history for customers assigned to you.");
            }
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision EvaluateOpportunityPaymentsReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        SalesOpportunity? opportunity,
        Lead? opportunityLead)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (opportunity is null)
        {
            return PaymentDecision.NotFound("Sales opportunity does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = !string.IsNullOrWhiteSpace(opportunityLead?.AssignedAgentUserId)
                ? opportunityLead!.AssignedAgentUserId
                : opportunity.AssignedAgentUserId;

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return PaymentDecision.Forbidden(
                    "Forbidden: you can only view payment summaries for sales opportunities assigned to you.");
            }
        }

        return PaymentDecision.Allow();
    }

    public static (ValidatedRecordPaymentInput? Input, Dictionary<string, string> Errors) ValidateRecordInput(
        int? customerId,
        int? salesOpportunityId,
        int? offerId,
        decimal? amount,
        DateOnly? paymentDate,
        string? paymentType,
        string? paymentMethod,
        string? referenceNumber,
        string? idempotencyKey,
        string? notes,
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

        if (!customerId.HasValue || customerId.Value <= 0)
        {
            errors["CustomerId"] = "CustomerId must be a positive integer.";
        }

        if (!salesOpportunityId.HasValue || salesOpportunityId.Value <= 0)
        {
            errors["SalesOpportunityId"] = "SalesOpportunityId must be a positive integer.";
        }

        if (!offerId.HasValue || offerId.Value <= 0)
        {
            errors["OfferId"] = "OfferId must be a positive integer.";
        }

        if (!amount.HasValue)
        {
            errors["Amount"] = "Amount is required.";
        }
        else if (amount.Value <= 0m)
        {
            errors["Amount"] = "Amount must be greater than zero.";
        }
        else if (amount.Value > MaxPaymentAmount)
        {
            errors["Amount"] = "Amount exceeds the maximum supported monetary precision.";
        }
        else if (decimal.Round(amount.Value, 2, MidpointRounding.AwayFromZero) != amount.Value)
        {
            errors["Amount"] = "Amount cannot have more than 2 decimal places.";
        }

        var effectiveToday = utcToday ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (!errors.ContainsKey("PaymentDate"))
        {
            if (!paymentDate.HasValue)
            {
                errors["PaymentDate"] = "PaymentDate is required in 'yyyy-MM-dd' format.";
            }
            else if (paymentDate.Value > effectiveToday)
            {
                errors["PaymentDate"] =
                    $"PaymentDate ({paymentDate.Value:yyyy-MM-dd}) cannot be in the future (after {effectiveToday:yyyy-MM-dd} UTC).";
            }
        }

        var trimmedType = TrimOrNull(paymentType);
        string? matchedType = null;
        if (trimmedType is null)
        {
            errors["PaymentType"] = "PaymentType is required.";
        }
        else
        {
            matchedType = CustomerPaymentTypes.All.FirstOrDefault(t =>
                string.Equals(t, trimmedType, StringComparison.OrdinalIgnoreCase));

            if (matchedType is null)
            {
                errors["PaymentType"] =
                    $"PaymentType must be one of: {string.Join(", ", CustomerPaymentTypes.All)}.";
            }
        }

        var trimmedMethod = TrimOrNull(paymentMethod);
        string? matchedMethod = null;
        if (trimmedMethod is null)
        {
            errors["PaymentMethod"] = "PaymentMethod is required.";
        }
        else
        {
            matchedMethod = CustomerPaymentMethods.All.FirstOrDefault(m =>
                string.Equals(m, trimmedMethod, StringComparison.OrdinalIgnoreCase));

            if (matchedMethod is null)
            {
                errors["PaymentMethod"] =
                    $"PaymentMethod must be one of: {string.Join(", ", CustomerPaymentMethods.All)}.";
            }
        }

        var trimmedReference = TrimOrNull(referenceNumber);
        if (trimmedReference is not null && trimmedReference.Length > ReferenceNumberMaxLength)
        {
            errors["ReferenceNumber"] = $"ReferenceNumber cannot exceed {ReferenceNumberMaxLength} characters.";
        }

        var trimmedIdempotencyKey = TrimOrNull(idempotencyKey);
        if (trimmedIdempotencyKey is not null && trimmedIdempotencyKey.Length > IdempotencyKeyMaxLength)
        {
            errors["IdempotencyKey"] = $"IdempotencyKey cannot exceed {IdempotencyKeyMaxLength} characters.";
        }

        var trimmedNotes = TrimOrNull(notes);
        if (trimmedNotes is not null && trimmedNotes.Length > NotesMaxLength)
        {
            errors["Notes"] = $"Notes cannot exceed {NotesMaxLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedRecordPaymentInput(
            CustomerId: customerId!.Value,
            SalesOpportunityId: salesOpportunityId!.Value,
            OfferId: offerId!.Value,
            Amount: decimal.Round(amount!.Value, 2, MidpointRounding.AwayFromZero),
            PaymentDate: paymentDate!.Value,
            PaymentType: matchedType!,
            PaymentMethod: matchedMethod!,
            ReferenceNumber: trimmedReference,
            IdempotencyKey: trimmedIdempotencyKey,
            Notes: trimmedNotes), errors);
    }

    public static PaymentDecision EvaluateRecordingEligibility(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Customer? customer,
        Lead? customerLead,
        SalesOpportunity? opportunity,
        Lead? opportunityLead,
        bool opportunityLeadHasCustomer,
        Offer? offer,
        decimal currentCompletedTotal,
        decimal requestedAmount)
    {
        var actorDecision = AuthorizePaymentRecorder(currentUser, routeCompanyId);
        if (!actorDecision.IsAllowed)
        {
            return actorDecision;
        }

        // Enforce Agent ownership BEFORE revealing unrelated lifecycle or existence details.
        if (currentUser!.IsAgent)
        {
            if (customer is not null)
            {
                var customerOwner = customerLead?.AssignedAgentUserId ?? customer.AssignedAgentUserId;
                if (!string.Equals(customerOwner, currentUser.UserId, StringComparison.Ordinal))
                {
                    return PaymentDecision.Forbidden(
                        "Forbidden: you can only record payments for customers assigned to you.");
                }
            }

            if (opportunity is not null)
            {
                var opportunityOwner = !string.IsNullOrWhiteSpace(opportunityLead?.AssignedAgentUserId)
                    ? opportunityLead!.AssignedAgentUserId
                    : opportunity.AssignedAgentUserId;

                if (!string.Equals(opportunityOwner, currentUser.UserId, StringComparison.Ordinal))
                {
                    return PaymentDecision.Forbidden(
                        "Forbidden: you can only record payments for sales opportunities assigned to you.");
                }
            }
        }

        if (opportunity is not null && !opportunityLeadHasCustomer)
        {
            return PaymentDecision.Conflict(
                $"Cannot record payment because Lead {opportunity.LeadId} associated with sales opportunity {opportunity.SalesOpportunityId} has not been converted to a Customer.");
        }

        if (customer is null)
        {
            return PaymentDecision.NotFound("Customer does not exist.");
        }

        if (!string.Equals(customer.Status, CustomerStatuses.Active, StringComparison.Ordinal))
        {
            return PaymentDecision.Conflict(
                $"Customer {customer.CustomerId} has status '{customer.Status}'. Payments can only be recorded for active customers.");
        }

        if (!string.Equals(customer.CustomerType, CustomerTypes.Buyer, StringComparison.Ordinal))
        {
            return PaymentDecision.Conflict(
                $"Customer {customer.CustomerId} is a '{customer.CustomerType}' customer. Payments can only be recorded for Buyer customers.");
        }

        if (customerLead is null || !customerLead.IsActive)
        {
            return PaymentDecision.Conflict(
                $"Customer {customer.CustomerId}'s originating Lead is inactive and cannot receive new payments.");
        }

        if (opportunity is null)
        {
            return PaymentDecision.NotFound("Sales opportunity does not exist.");
        }

        if (!opportunity.IsActive)
        {
            return PaymentDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} is archived and cannot receive payments.");
        }

        if (opportunity.LeadId != customer.LeadId)
        {
            return PaymentDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} does not belong to the same Lead as Customer {customer.CustomerId}.");
        }

        if (!string.Equals(opportunity.Stage, SalesOpportunityStages.Won, StringComparison.Ordinal))
        {
            return PaymentDecision.Conflict(
                $"Sales opportunity {opportunity.SalesOpportunityId} is in '{opportunity.Stage}' stage. Only '{SalesOpportunityStages.Won}' opportunities can receive payments.");
        }

        if (offer is null)
        {
            return PaymentDecision.NotFound("Offer does not exist.");
        }

        if (offer.SalesOpportunityId != opportunity.SalesOpportunityId)
        {
            return PaymentDecision.Conflict(
                $"Offer {offer.OfferId} does not belong to sales opportunity {opportunity.SalesOpportunityId}.");
        }

        if (!offer.IsActive)
        {
            return PaymentDecision.Conflict(
                $"Offer {offer.OfferId} is archived and cannot receive payments.");
        }

        if (!string.Equals(offer.Status, OfferStatuses.Accepted, StringComparison.Ordinal))
        {
            return PaymentDecision.Conflict(
                $"Offer {offer.OfferId} has status '{offer.Status}'. Only '{OfferStatuses.Accepted}' offers can receive payments.");
        }

        if (requestedAmount <= 0m)
        {
            return PaymentDecision.BadRequest("Amount must be greater than zero.");
        }

        var remainingBalance = offer.OfferAmount - currentCompletedTotal;
        if (remainingBalance <= 0m)
        {
            return PaymentDecision.Conflict(
                $"Accepted Offer {offer.OfferId} (OfferAmount: {FormatMoney(offer.OfferAmount)}) is already paid in full.");
        }

        if (currentCompletedTotal + requestedAmount > offer.OfferAmount)
        {
            return PaymentDecision.Conflict(
                $"Payment amount ({FormatMoney(requestedAmount)}) would exceed the remaining balance ({FormatMoney(remainingBalance)}) for Accepted Offer {offer.OfferId}.");
        }

        return PaymentDecision.Allow();
    }

    public static PaymentDecision EvaluateReversal(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        CustomerPayment? payment,
        string targetStatus,
        string? rawReason)
    {
        var actorDecision = AuthorizePaymentReversalActor(currentUser, routeCompanyId);
        if (!actorDecision.IsAllowed)
        {
            return actorDecision;
        }

        if (!string.Equals(targetStatus, CustomerPaymentStatuses.Voided, StringComparison.Ordinal) &&
            !string.Equals(targetStatus, CustomerPaymentStatuses.Refunded, StringComparison.Ordinal))
        {
            return PaymentDecision.BadRequest(
                $"Unsupported reversal status '{targetStatus}'.");
        }

        if (payment is null)
        {
            return PaymentDecision.NotFound("Customer payment does not exist.");
        }

        if (!string.Equals(payment.Status, CustomerPaymentStatuses.Completed, StringComparison.Ordinal))
        {
            return PaymentDecision.Conflict(
                $"Payment '{payment.PaymentCode}' is already '{payment.Status}' and cannot be reversed again.");
        }

        var trimmedReason = TrimOrNull(rawReason);
        if (trimmedReason is null)
        {
            return PaymentDecision.BadRequest("Reason is required when voiding or refunding a payment.");
        }

        if (trimmedReason.Length > StatusReasonMaxLength)
        {
            return PaymentDecision.BadRequest($"Reason cannot exceed {StatusReasonMaxLength} characters.");
        }

        return PaymentDecision.Allow();
    }

    public static DealPaymentSummary CalculateBalanceSummary(
        decimal acceptedOfferAmount,
        IEnumerable<CustomerPayment> payments)
    {
        ArgumentNullException.ThrowIfNull(payments);

        decimal completedTotal = 0m;
        int completedCount = 0;
        int totalCount = 0;

        foreach (var payment in payments)
        {
            totalCount++;
            if (string.Equals(payment.Status, CustomerPaymentStatuses.Completed, StringComparison.Ordinal))
            {
                completedTotal += payment.Amount;
                completedCount++;
            }
        }

        var remaining = acceptedOfferAmount - completedTotal;
        if (remaining < 0m)
        {
            remaining = 0m;
        }

        string progress = completedTotal <= 0m
            ? DealPaymentProgressStatuses.Unpaid
            : completedTotal < acceptedOfferAmount
                ? DealPaymentProgressStatuses.PartiallyPaid
                : DealPaymentProgressStatuses.PaidInFull;

        return new DealPaymentSummary(
            AcceptedOfferAmount: acceptedOfferAmount,
            TotalCompletedAmount: completedTotal,
            RemainingBalance: remaining,
            PaymentProgressStatus: progress,
            CompletedPaymentCount: completedCount,
            TotalPaymentCount: totalCount);
    }

    public static string BuildBasePaymentCode(int sequenceNumber)
    {
        if (sequenceNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequenceNumber), "sequenceNumber must be a positive integer.");
        }

        return $"PAY-{sequenceNumber:D5}";
    }

    public static string GenerateUniquePaymentCode(
        int sequenceNumber,
        Func<string, bool> codeExists,
        Func<string>? suffixFactory = null,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(codeExists);

        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "maxAttempts must be at least 1.");
        }

        var baseCode = BuildBasePaymentCode(sequenceNumber);
        if (!codeExists(baseCode))
        {
            return baseCode;
        }

        var buildSuffix = suffixFactory ?? (() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var rawSuffix = buildSuffix()?.Trim() ?? string.Empty;
            if (rawSuffix.Length == 0)
            {
                rawSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            }

            var candidate = $"{baseCode}-{rawSuffix}";
            if (candidate.Length > PaymentCodeMaxLength)
            {
                candidate = candidate[..PaymentCodeMaxLength];
            }

            if (!codeExists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique PaymentCode after {maxAttempts} attempts.");
    }

    public static async Task<string> GenerateUniquePaymentCodeAsync(
        TenantCRMdbContext db,
        CancellationToken cancellationToken,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "maxAttempts must be at least 1.");
        }

        var nextSequence = (await db.CustomerPayments
            .AsNoTracking()
            .MaxAsync(p => (int?)p.CustomerPaymentId, cancellationToken) ?? 0) + 1;

        var baseCode = BuildBasePaymentCode(nextSequence);
        var baseExists = await db.CustomerPayments
            .AsNoTracking()
            .AnyAsync(p => p.PaymentCode == baseCode, cancellationToken);

        if (!baseExists)
        {
            return baseCode;
        }

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var candidate = $"{baseCode}-{suffix}";
            if (candidate.Length > PaymentCodeMaxLength)
            {
                candidate = candidate[..PaymentCodeMaxLength];
            }

            var exists = await db.CustomerPayments
                .AsNoTracking()
                .AnyAsync(p => p.PaymentCode == candidate, cancellationToken);

            if (!exists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique PaymentCode after {maxAttempts} attempts.");
    }

    public static UniqueConstraintConflictKind ClassifyUniqueConstraintConflict(string? sqlErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(sqlErrorMessage))
        {
            return UniqueConstraintConflictKind.Other;
        }

        if (sqlErrorMessage.Contains("UX_CustomerPayments_PaymentCode", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicatePaymentCode;
        }

        if (sqlErrorMessage.Contains("UX_CustomerPayments_IdempotencyKey", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateIdempotencyKey;
        }

        if (sqlErrorMessage.Contains("UX_CustomerPayments_Method_Reference_Completed", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateCompletedReference;
        }

        return UniqueConstraintConflictKind.Other;
    }

    public static CustomerPayment CreatePayment(
        ValidatedRecordPaymentInput input,
        string paymentCode,
        string canonicalAssignedAgentUserId,
        string recordedByUserId,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (string.IsNullOrWhiteSpace(paymentCode))
        {
            throw new ArgumentException("PaymentCode cannot be blank.", nameof(paymentCode));
        }

        if (string.IsNullOrWhiteSpace(canonicalAssignedAgentUserId))
        {
            throw new ArgumentException("AssignedAgentUserId cannot be blank.", nameof(canonicalAssignedAgentUserId));
        }

        if (string.IsNullOrWhiteSpace(recordedByUserId))
        {
            throw new ArgumentException("RecordedByUserId cannot be blank.", nameof(recordedByUserId));
        }

        var normalizedNow = NormalizeUtc(utcNow);

        return new CustomerPayment
        {
            PaymentCode = paymentCode.Trim(),
            CustomerId = input.CustomerId,
            SalesOpportunityId = input.SalesOpportunityId,
            OfferId = input.OfferId,
            Amount = input.Amount,
            PaymentDate = input.PaymentDate,
            PaymentType = input.PaymentType,
            PaymentMethod = input.PaymentMethod,
            ReferenceNumber = input.ReferenceNumber,
            IdempotencyKey = input.IdempotencyKey,
            Status = CustomerPaymentStatuses.Completed,
            StatusReason = null,
            AssignedAgentUserId = canonicalAssignedAgentUserId.Trim(),
            RecordedByUserId = recordedByUserId.Trim(),
            ReversedByUserId = null,
            ReversedAt = null,
            Notes = input.Notes,
            CreatedAt = normalizedNow,
            UpdatedAt = null
        };
    }

    public static void ApplyReversal(
        CustomerPayment payment,
        string targetStatus,
        string reason,
        string reversedByUserId,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(payment);

        if (!string.Equals(payment.Status, CustomerPaymentStatuses.Completed, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only Completed payments can be reversed.");
        }

        if (!string.Equals(targetStatus, CustomerPaymentStatuses.Voided, StringComparison.Ordinal) &&
            !string.Equals(targetStatus, CustomerPaymentStatuses.Refunded, StringComparison.Ordinal))
        {
            throw new ArgumentException("Target status must be Voided or Refunded.", nameof(targetStatus));
        }

        var trimmedReason = TrimOrNull(reason)
            ?? throw new ArgumentException("Reversal reason is required.", nameof(reason));

        if (string.IsNullOrWhiteSpace(reversedByUserId))
        {
            throw new ArgumentException("ReversedByUserId is required.", nameof(reversedByUserId));
        }

        var normalizedNow = NormalizeUtc(utcNow);

        payment.Status = targetStatus;
        payment.StatusReason = trimmedReason;
        payment.ReversedByUserId = reversedByUserId.Trim();
        payment.ReversedAt = normalizedNow;
        payment.UpdatedAt = normalizedNow;
    }

    public static async Task<IResult?> ValidateActingUserEligibilityAsync(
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
                new { message = "Forbidden: only Administrators can perform this payment action." },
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

    public static IResult ToHttpResult(PaymentDecision decision)
    {
        if (decision.IsAllowed)
        {
            throw new InvalidOperationException("Cannot convert an allowed PaymentDecision into an error HTTP result.");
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

    private static DateTime NormalizeUtc(DateTime utcNow) =>
        utcNow.Kind switch
        {
            DateTimeKind.Utc => utcNow,
            DateTimeKind.Local => utcNow.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)
        };

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string FormatMoney(decimal amount) =>
        amount.ToString("N2", CultureInfo.InvariantCulture);
}
