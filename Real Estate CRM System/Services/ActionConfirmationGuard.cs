using System.Globalization;

namespace RealEstate.desktop.Services;

/// <summary>
/// Tracks explicit user confirmation state and invalidates it whenever the dialog resets
/// or underlying transaction context changes.
/// </summary>
public sealed class ActionConfirmationState
{
    public bool IsConfirmed { get; private set; }

    public string ContextFingerprint { get; private set; } = string.Empty;

    /// <summary>Resets confirmation state to unconfirmed and optionally binds a new context fingerprint.</summary>
    public void Reset(string? contextFingerprint = null)
    {
        IsConfirmed = false;
        ContextFingerprint = contextFingerprint ?? string.Empty;
    }

    /// <summary>Updates the confirmation flag and returns true if the state changed.</summary>
    public bool SetConfirmed(bool confirmed)
    {
        if (IsConfirmed == confirmed)
        {
            return false;
        }

        IsConfirmed = confirmed;
        return true;
    }

    /// <summary>
    /// Compares <paramref name="contextFingerprint"/> with the tracked context; if changed,
    /// clears confirmation and returns true so the UI can uncheck its confirmation control.
    /// </summary>
    public bool SyncContext(string? contextFingerprint)
    {
        string normalized = contextFingerprint ?? string.Empty;
        if (string.Equals(ContextFingerprint, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        ContextFingerprint = normalized;
        IsConfirmed = false;
        return true;
    }

    /// <summary>Determines whether the protected action button should be enabled.</summary>
    public bool CanProceed(
        bool isEligible,
        bool isBusy,
        bool requiresConfirmation,
        bool hasRequiredInputs = true) =>
        isEligible && !isBusy && hasRequiredInputs && (!requiresConfirmation || IsConfirmed);
}

/// <summary>
/// Shared, WinForms-free confirmation fingerprint builders and deletion eligibility rules.
/// </summary>
public static class ActionConfirmationPolicy
{
    /// <summary>
    /// Builds a deterministic normalized fingerprint covering all financially significant
    /// inputs of a customer payment transaction.
    /// </summary>
    public static string BuildRecordPaymentFingerprint(
        int? customerId,
        int? opportunityId,
        int? offerId,
        string? amountText,
        DateOnly paymentDate,
        string? paymentType,
        string? paymentMethod,
        string? referenceNumber)
    {
        return string.Join(
            "|",
            customerId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            opportunityId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            offerId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Normalize(amountText),
            paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Normalize(paymentType),
            Normalize(paymentMethod),
            Normalize(referenceNumber));
    }

    /// <summary>
    /// Builds a deterministic normalized fingerprint covering all payout settlement details
    /// when marking an approved commission as Paid.
    /// </summary>
    public static string BuildMarkCommissionPaidFingerprint(
        int commissionId,
        DateOnly payoutDate,
        string? payoutMethod,
        string? payoutReference)
    {
        return string.Join(
            "|",
            commissionId.ToString(CultureInfo.InvariantCulture),
            payoutDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Normalize(payoutMethod),
            Normalize(payoutReference));
    }

    /// <summary>
    /// Evaluates whether a permanent hard deletion is allowed under existing Agent-only,
    /// open-lead, and Pending-only submission rules.
    /// </summary>
    public static bool CanExecutePermanentDelete(
        bool isAgent,
        bool isLeadClosedOrLost,
        bool requiresPendingStatus,
        string? recordStatus,
        out string? blockReason)
    {
        if (!isAgent)
        {
            blockReason = "Only Agents can permanently delete this record.";
            return false;
        }

        if (isLeadClosedOrLost)
        {
            blockReason = "Records belonging to Closed or Lost leads cannot be deleted.";
            return false;
        }

        if (requiresPendingStatus &&
            !string.Equals(recordStatus?.Trim(), "Pending", StringComparison.OrdinalIgnoreCase))
        {
            blockReason = "Only Pending property submissions can be permanently deleted.";
            return false;
        }

        blockReason = null;
        return true;
    }

    /// <summary>
    /// Determines whether saving a Lead requires an explicit confirmation because the Lead's
    /// status is entering Closed or Lost.
    /// </summary>
    public static bool RequiresLeadCloseOrLostConfirmation(string? previousStatus, string? targetStatus)
    {
        string previous = Normalize(previousStatus);
        string target = Normalize(targetStatus);
        bool targetIsClosedOrLost =
            string.Equals(target, "Closed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target, "Lost", StringComparison.OrdinalIgnoreCase);

        return targetIsClosedOrLost && !string.Equals(previous, target, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Determines whether reassigning a Lead requires converted-customer cascade confirmation.
    /// </summary>
    public static bool RequiresConvertedLeadReassignmentConfirmation(
        bool isConverted,
        string? currentAgentUserId,
        string? targetAgentUserId)
    {
        if (!isConverted || string.IsNullOrWhiteSpace(targetAgentUserId))
        {
            return false;
        }

        return !string.Equals(Normalize(currentAgentUserId), Normalize(targetAgentUserId), StringComparison.Ordinal);
    }

    /// <summary>
    /// Evaluates whether a Pending Seller Submission can be transitioned to Accepted or Rejected.
    /// </summary>
    public static bool CanTransitionSellerSubmission(
        bool isAgent,
        bool isLeadClosedOrLost,
        string? currentStatus,
        string? targetStatus,
        out string? blockReason)
    {
        if (!isAgent)
        {
            blockReason = "Only Agents can accept or reject seller submissions.";
            return false;
        }

        if (isLeadClosedOrLost)
        {
            blockReason = "Submissions belonging to Closed or Lost leads cannot be transitioned.";
            return false;
        }

        if (!string.Equals(Normalize(currentStatus), "Pending", StringComparison.OrdinalIgnoreCase))
        {
            blockReason = "Only Pending property submissions can be accepted or rejected.";
            return false;
        }

        string normalizedTarget = Normalize(targetStatus);
        if (!string.Equals(normalizedTarget, "Accepted", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalizedTarget, "Rejected", StringComparison.OrdinalIgnoreCase))
        {
            blockReason = "Target submission status must be Accepted or Rejected.";
            return false;
        }

        blockReason = null;
        return true;
    }

    /// <summary>
    /// Determines whether creating and activating a new company commission rule will replace
    /// an existing active rule and therefore requires confirmation.
    /// </summary>
    public static bool RequiresReplaceActiveCommissionRuleConfirmation(
        bool isCreateAndActivateMode,
        bool hasExistingActiveRule) =>
        isCreateAndActivateMode && hasExistingActiveRule;

    private static string Normalize(string? value) =>
        value?.Trim() ?? string.Empty;
}
