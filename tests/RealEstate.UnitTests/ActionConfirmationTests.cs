using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class ActionConfirmationTests
{
    [Fact]
    public void ActionConfirmationState_StartsUnconfirmedAndBlocksRequiredActionsUntilConfirmed()
    {
        var state = new ActionConfirmationState();

        Assert.False(state.IsConfirmed);
        Assert.False(state.CanProceed(isEligible: true, isBusy: false, requiresConfirmation: true));
        Assert.True(state.CanProceed(isEligible: true, isBusy: false, requiresConfirmation: false));
    }

    [Theory]
    [InlineData(false, false, true, true, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, true, true, true)]
    public void ActionConfirmationState_CanProceedRequiresEligibilityIdleRequiredInputsAndConfirmation(
        bool isEligible,
        bool isBusy,
        bool hasRequiredInputs,
        bool isConfirmed,
        bool expected)
    {
        var state = new ActionConfirmationState();
        state.SetConfirmed(isConfirmed);

        bool actual = state.CanProceed(
            isEligible: isEligible,
            isBusy: isBusy,
            requiresConfirmation: true,
            hasRequiredInputs: hasRequiredInputs);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ActionConfirmationState_SyncContextResetsConfirmationWhenDetailsChangeAndPreservesWhenUnchanged()
    {
        var state = new ActionConfirmationState();
        state.Reset("initial-context");
        state.SetConfirmed(true);
        Assert.True(state.IsConfirmed);

        bool unchangedReset = state.SyncContext("initial-context");
        Assert.False(unchangedReset);
        Assert.True(state.IsConfirmed);

        bool changedReset = state.SyncContext("updated-context");
        Assert.True(changedReset);
        Assert.False(state.IsConfirmed);
        Assert.Equal("updated-context", state.ContextFingerprint);
    }

    [Fact]
    public void ActionConfirmationState_ResetClearsConfirmationOnDialogReopen()
    {
        var state = new ActionConfirmationState();
        state.Reset("ctx-1");
        state.SetConfirmed(true);

        state.Reset("ctx-1");

        Assert.False(state.IsConfirmed);
        Assert.Equal("ctx-1", state.ContextFingerprint);
    }

    [Fact]
    public void BuildRecordPaymentFingerprint_ProducesDistinctFingerprintsWhenAnyTransactionDetailChanges()
    {
        var baseDate = new DateOnly(2026, 12, 3);
        string baseline = ActionConfirmationPolicy.BuildRecordPaymentFingerprint(
            customerId: 10,
            opportunityId: 20,
            offerId: 30,
            amountText: "250000.00",
            paymentDate: baseDate,
            paymentType: "DownPayment",
            paymentMethod: "BankTransfer",
            referenceNumber: "REF-001");

        string whitespaceEquivalent = ActionConfirmationPolicy.BuildRecordPaymentFingerprint(
            customerId: 10,
            opportunityId: 20,
            offerId: 30,
            amountText: "  250000.00  ",
            paymentDate: baseDate,
            paymentType: "DownPayment",
            paymentMethod: "BankTransfer",
            referenceNumber: " REF-001 ");

        Assert.Equal(baseline, whitespaceEquivalent);

        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(11, 20, 30, "250000.00", baseDate, "DownPayment", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 21, 30, "250000.00", baseDate, "DownPayment", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 31, "250000.00", baseDate, "DownPayment", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 30, "260000.00", baseDate, "DownPayment", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 30, "250000.00", baseDate.AddDays(-1), "DownPayment", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 30, "250000.00", baseDate, "ReservationFee", "BankTransfer", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 30, "250000.00", baseDate, "DownPayment", "Check", "REF-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildRecordPaymentFingerprint(10, 20, 30, "250000.00", baseDate, "DownPayment", "BankTransfer", "REF-002"));
    }

    [Fact]
    public void BuildMarkCommissionPaidFingerprint_ProducesDistinctFingerprintsWhenPayoutDetailsChange()
    {
        var payoutDate = new DateOnly(2026, 12, 3);
        string baseline = ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(
            commissionId: 55,
            payoutDate: payoutDate,
            payoutMethod: "BankTransfer",
            payoutReference: "BDO-001");

        Assert.Equal(
            baseline,
            ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(55, payoutDate, "BankTransfer", " BDO-001 "));

        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(55, payoutDate.AddDays(-1), "BankTransfer", "BDO-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(55, payoutDate, "Check", "BDO-001"));
        Assert.NotEqual(baseline, ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(55, payoutDate, "BankTransfer", "BDO-002"));
    }

    [Fact]
    public void CanExecutePermanentDelete_EnforcesAgentRoleOpenLeadAndPendingSubmissionRules()
    {
        Assert.False(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: false,
            isLeadClosedOrLost: false,
            requiresPendingStatus: false,
            recordStatus: null,
            out string? adminReason));
        Assert.Contains("Only Agents", adminReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: true,
            isLeadClosedOrLost: true,
            requiresPendingStatus: false,
            recordStatus: null,
            out string? closedReason));
        Assert.Contains("Closed or Lost", closedReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: true,
            isLeadClosedOrLost: false,
            requiresPendingStatus: true,
            recordStatus: "Accepted",
            out string? acceptedReason));
        Assert.Contains("Pending", acceptedReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: true,
            isLeadClosedOrLost: false,
            requiresPendingStatus: true,
            recordStatus: "Rejected",
            out _));

        Assert.True(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: true,
            isLeadClosedOrLost: false,
            requiresPendingStatus: true,
            recordStatus: "pending",
            out string? okPendingReason));
        Assert.Null(okPendingReason);

        Assert.True(ActionConfirmationPolicy.CanExecutePermanentDelete(
            isAgent: true,
            isLeadClosedOrLost: false,
            requiresPendingStatus: false,
            recordStatus: "Completed",
            out string? okFollowUpReason));
        Assert.Null(okFollowUpReason);
    }

    [Theory]
    [InlineData(null, "New", false)]
    [InlineData("New", "Qualified", false)]
    [InlineData("Qualified", "Closed", true)]
    [InlineData("New", "Lost", true)]
    [InlineData(null, "Closed", true)]
    [InlineData(null, "Lost", true)]
    [InlineData("Closed", "Closed", false)]
    [InlineData("Lost", "Lost", false)]
    [InlineData("Closed", "Lost", true)]
    [InlineData("Lost", "Closed", true)]
    [InlineData("Qualified", " closed ", true)]
    public void RequiresLeadCloseOrLostConfirmation_ReturnsTrueOnlyWhenEnteringClosedOrLost(
        string? previousStatus,
        string? targetStatus,
        bool expected)
    {
        bool actual = ActionConfirmationPolicy.RequiresLeadCloseOrLostConfirmation(previousStatus, targetStatus);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false, "agent-1", "agent-2", false)]
    [InlineData(true, "agent-1", "agent-1", false)]
    [InlineData(true, "agent-1", " agent-1 ", false)]
    [InlineData(true, "agent-1", "", false)]
    [InlineData(true, "agent-1", null, false)]
    [InlineData(true, null, "agent-2", true)]
    [InlineData(true, "agent-1", "agent-2", true)]
    public void RequiresConvertedLeadReassignmentConfirmation_ReturnsTrueOnlyWhenConvertedAndAgentChanges(
        bool isConverted,
        string? currentAgentUserId,
        string? targetAgentUserId,
        bool expected)
    {
        bool actual = ActionConfirmationPolicy.RequiresConvertedLeadReassignmentConfirmation(
            isConverted,
            currentAgentUserId,
            targetAgentUserId);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CanTransitionSellerSubmission_EnforcesAgentRoleOpenLeadPendingStatusAndValidTarget()
    {
        Assert.False(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: false,
            isLeadClosedOrLost: false,
            currentStatus: "Pending",
            targetStatus: "Accepted",
            out string? nonAgentReason));
        Assert.Contains("Only Agents", nonAgentReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: true,
            isLeadClosedOrLost: true,
            currentStatus: "Pending",
            targetStatus: "Accepted",
            out string? closedLeadReason));
        Assert.Contains("Closed or Lost", closedLeadReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: true,
            isLeadClosedOrLost: false,
            currentStatus: "Accepted",
            targetStatus: "Rejected",
            out string? nonPendingReason));
        Assert.Contains("Pending", nonPendingReason, StringComparison.OrdinalIgnoreCase);

        Assert.False(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: true,
            isLeadClosedOrLost: false,
            currentStatus: "Pending",
            targetStatus: "Pending",
            out string? invalidTargetReason));
        Assert.Contains("Accepted or Rejected", invalidTargetReason, StringComparison.OrdinalIgnoreCase);

        Assert.True(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: true,
            isLeadClosedOrLost: false,
            currentStatus: "pending",
            targetStatus: "Accepted",
            out string? acceptOk));
        Assert.Null(acceptOk);

        Assert.True(ActionConfirmationPolicy.CanTransitionSellerSubmission(
            isAgent: true,
            isLeadClosedOrLost: false,
            currentStatus: "Pending",
            targetStatus: "rejected",
            out string? rejectOk));
        Assert.Null(rejectOk);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void RequiresReplaceActiveCommissionRuleConfirmation_ReturnsTrueOnlyWhenReplacingActiveRule(
        bool isCreateAndActivateMode,
        bool hasExistingActiveRule,
        bool expected)
    {
        bool actual = ActionConfirmationPolicy.RequiresReplaceActiveCommissionRuleConfirmation(
            isCreateAndActivateMode,
            hasExistingActiveRule);
        Assert.Equal(expected, actual);
    }
}
