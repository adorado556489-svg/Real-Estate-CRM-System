using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CommissionsControllerTests
{
    private sealed class FakeCommissionsApiGateway : ICommissionsApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public int? ActiveCompanyDatabaseId { get; set; } = 2;

        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<CancellationToken, Task<ActiveCommissionRuleResponseDto>>? OnGetActiveCommissionRuleAsync { get; set; }
        public Func<bool?, CancellationToken, Task<IReadOnlyList<CommissionRuleDto>>>? OnGetCommissionRulesAsync { get; set; }
        public Func<CreateCommissionRuleRequestDto, CancellationToken, Task<CommissionRuleDto>>? OnCreateCommissionRuleAsync { get; set; }
        public Func<int, UpdateCommissionRuleRequestDto, CancellationToken, Task<CommissionRuleDto>>? OnUpdateCommissionRuleAsync { get; set; }
        public Func<int, bool, CancellationToken, Task<CommissionRuleDto>>? OnSetCommissionRuleStatusAsync { get; set; }
        public Func<CancellationToken, Task<IReadOnlyList<EligibleCommissionDealDto>>>? OnGetEligibleCommissionDealsAsync { get; set; }
        public Func<int, CancellationToken, Task<CommissionPreviewDto>>? OnPreviewCommissionAsync { get; set; }
        public Func<CreateCommissionRequestDto, CancellationToken, Task<AgentCommissionDto>>? OnCreateCommissionAsync { get; set; }
        public Func<CommissionsQuery?, CancellationToken, Task<PaginatedAgentCommissionsDto>>? OnGetCommissionsAsync { get; set; }
        public Func<int, CancellationToken, Task<AgentCommissionDto>>? OnGetCommissionAsync { get; set; }
        public Func<int, CancellationToken, Task<AgentCommissionDto>>? OnApproveCommissionAsync { get; set; }
        public Func<int, MarkCommissionPaidRequestDto, CancellationToken, Task<AgentCommissionDto>>? OnMarkCommissionPaidAsync { get; set; }
        public Func<int, CancelCommissionRequestDto, CancellationToken, Task<AgentCommissionDto>>? OnCancelCommissionAsync { get; set; }

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken ct) =>
            OnGetAgentsAsync is not null ? OnGetAgentsAsync(includeInactive, search, ct) : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<ActiveCommissionRuleResponseDto> GetActiveCommissionRuleAsync(CancellationToken ct) =>
            OnGetActiveCommissionRuleAsync is not null
                ? OnGetActiveCommissionRuleAsync(ct)
                : Task.FromResult(new ActiveCommissionRuleResponseDto { HasActiveRule = false });

        public Task<IReadOnlyList<CommissionRuleDto>> GetCommissionRulesAsync(bool? isActive, CancellationToken ct) =>
            OnGetCommissionRulesAsync is not null
                ? OnGetCommissionRulesAsync(isActive, ct)
                : Task.FromResult<IReadOnlyList<CommissionRuleDto>>(Array.Empty<CommissionRuleDto>());

        public Task<CommissionRuleDto> CreateCommissionRuleAsync(CreateCommissionRuleRequestDto req, CancellationToken ct) =>
            OnCreateCommissionRuleAsync is not null
                ? OnCreateCommissionRuleAsync(req, ct)
                : Task.FromResult(MakeRule(1, req.Name, req.RatePercent, req.ActivateImmediately));

        public Task<CommissionRuleDto> UpdateCommissionRuleAsync(int ruleId, UpdateCommissionRuleRequestDto req, CancellationToken ct) =>
            OnUpdateCommissionRuleAsync is not null
                ? OnUpdateCommissionRuleAsync(ruleId, req, ct)
                : Task.FromResult(MakeRule(ruleId, req.Name, req.RatePercent ?? 3.0m, true));

        public Task<CommissionRuleDto> SetCommissionRuleStatusAsync(int ruleId, bool isActive, CancellationToken ct) =>
            OnSetCommissionRuleStatusAsync is not null
                ? OnSetCommissionRuleStatusAsync(ruleId, isActive, ct)
                : Task.FromResult(MakeRule(ruleId, "Switched Rate", 3.5m, isActive));

        public Task<IReadOnlyList<EligibleCommissionDealDto>> GetEligibleCommissionDealsAsync(CancellationToken ct) =>
            OnGetEligibleCommissionDealsAsync is not null
                ? OnGetEligibleCommissionDealsAsync(ct)
                : Task.FromResult<IReadOnlyList<EligibleCommissionDealDto>>(Array.Empty<EligibleCommissionDealDto>());

        public Task<CommissionPreviewDto> PreviewCommissionAsync(int oppId, CancellationToken ct) =>
            OnPreviewCommissionAsync is not null
                ? OnPreviewCommissionAsync(oppId, ct)
                : Task.FromResult(new CommissionPreviewDto { SalesOpportunityId = oppId, CommissionRuleId = 1, AppliedRatePercent = 3m, CommissionAmount = 90_000m });

        public Task<AgentCommissionDto> CreateCommissionAsync(CreateCommissionRequestDto req, CancellationToken ct) =>
            OnCreateCommissionAsync is not null
                ? OnCreateCommissionAsync(req, ct)
                : Task.FromResult(MakeCommission(10, AgentCommissionStatuses.Pending));

        public Task<PaginatedAgentCommissionsDto> GetCommissionsAsync(CommissionsQuery? query, CancellationToken ct) =>
            OnGetCommissionsAsync is not null
                ? OnGetCommissionsAsync(query, ct)
                : Task.FromResult(new PaginatedAgentCommissionsDto { Items = [], Page = query?.Page ?? 1, PageSize = query?.PageSize ?? 25, TotalCount = 0, TotalPages = 0 });

        public Task<AgentCommissionDto> GetCommissionAsync(int commissionId, CancellationToken ct) =>
            OnGetCommissionAsync is not null
                ? OnGetCommissionAsync(commissionId, ct)
                : Task.FromResult(MakeCommission(commissionId, AgentCommissionStatuses.Pending));

        public Task<AgentCommissionDto> ApproveCommissionAsync(int commissionId, CancellationToken ct) =>
            OnApproveCommissionAsync is not null
                ? OnApproveCommissionAsync(commissionId, ct)
                : Task.FromResult(MakeCommission(commissionId, AgentCommissionStatuses.Approved));

        public Task<AgentCommissionDto> MarkCommissionPaidAsync(int commissionId, MarkCommissionPaidRequestDto req, CancellationToken ct) =>
            OnMarkCommissionPaidAsync is not null
                ? OnMarkCommissionPaidAsync(commissionId, req, ct)
                : Task.FromResult(MakeCommission(commissionId, AgentCommissionStatuses.Paid));

        public Task<AgentCommissionDto> CancelCommissionAsync(int commissionId, CancelCommissionRequestDto req, CancellationToken ct) =>
            OnCancelCommissionAsync is not null
                ? OnCancelCommissionAsync(commissionId, req, ct)
                : Task.FromResult(MakeCommission(commissionId, AgentCommissionStatuses.Cancelled));
    }

    private static AgentCommissionDto MakeCommission(int id, string status) =>
        new()
        {
            AgentCommissionId = id,
            CommissionCode = $"COM-{id:000}",
            Status = status,
            AppliedRatePercent = 3m,
            BasisAmount = 3_000_000m,
            CommissionAmount = 90_000m,
            OpportunityCode = "OPP-001",
            PropertyCode = "PROP-001",
        };

    private static CommissionRuleDto MakeRule(int id, string name, decimal rate, bool isActive) =>
        new()
        {
            CommissionRuleId = id,
            RuleCode = $"RULE-{id:000}",
            Name = name,
            RatePercent = rate,
            IsActive = isActive,
            CreatedAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
        };

    [Fact]
    public void BuildQuery_SwapsInvertedDateRangeAndHidesAgentFilterForNonAdmin()
    {
        var agentController = new CommissionsController(new FakeCommissionsApiGateway { IsAdmin = false });
        var query = agentController.BuildQuery(
            search: "  COM-001 ",
            status: AgentCommissionStatuses.Approved,
            creditedAgentUserId: "ag-9",
            dateFilterEnabled: true,
            fromDate: new DateTime(2026, 6, 20),
            toDate: new DateTime(2026, 6, 10),
            page: 0,
            pageSize: 0);

        Assert.Equal("COM-001", query.Search);
        Assert.Equal(AgentCommissionStatuses.Approved, query.Status);
        Assert.Null(query.CreditedAgentUserId);
        Assert.Equal(new DateOnly(2026, 6, 10), query.DateFrom);
        Assert.Equal(new DateOnly(2026, 6, 20), query.DateTo);
        Assert.Equal(1, query.Page);
        Assert.Equal(1, query.PageSize);
    }

    [Fact]
    public async Task LoadCommissionsAndSettings_ClampsPageAndSplitsActiveHistoricalRules()
    {
        var activeRule = MakeRule(2, "Standard 3.5%", 3.5m, isActive: true);
        var olderRule = MakeRule(1, "Legacy 3.0%", 3.0m, isActive: false);

        var gateway = new FakeCommissionsApiGateway
        {
            OnGetCommissionsAsync = (q, _) => Task.FromResult(new PaginatedAgentCommissionsDto
            {
                Items = q!.Page > 1 ? [] : [MakeCommission(1, AgentCommissionStatuses.Pending)],
                Page = q.Page,
                PageSize = q.PageSize,
                TotalCount = 1,
                TotalPages = 1,
            }),
            OnGetCommissionRulesAsync = (_, _) => Task.FromResult<IReadOnlyList<CommissionRuleDto>>([olderRule, activeRule]),
            OnGetActiveCommissionRuleAsync = _ => Task.FromResult(new ActiveCommissionRuleResponseDto
            {
                HasActiveRule = true,
                ActiveRule = activeRule,
            }),
        };
        var controller = new CommissionsController(gateway);

        var load = await controller.LoadCommissionsAsync(new CommissionsQuery { Page = 4, PageSize = 25 });
        Assert.True(load.Succeeded);
        Assert.Equal(1, load.EffectivePage);
        Assert.Single(controller.Commissions);

        var settings = await controller.LoadSettingsAsync();
        Assert.True(settings.Succeeded);
        Assert.Equal(2, settings.ActiveRule?.CommissionRuleId);
        Assert.Single(settings.HistoricalRules);
        Assert.Equal(1, settings.HistoricalRules[0].CommissionRuleId);
    }

    [Fact]
    public void EvaluateActionState_EnforcesAdminOnlyMutationsAndStatusTransitions()
    {
        var pending = MakeCommission(1, AgentCommissionStatuses.Pending);
        var approved = MakeCommission(2, AgentCommissionStatuses.Approved);
        var paid = MakeCommission(3, AgentCommissionStatuses.Paid);

        var agentController = new CommissionsController(new FakeCommissionsApiGateway { IsAdmin = false });
        var agentPending = agentController.EvaluateActionState(pending, null, isSettingsTab: false, isLoading: false, isDateFilterChecked: false, activeRuleExists: true);
        Assert.True(agentPending.CanViewDetails);
        Assert.False(agentPending.CanCreateCommission);
        Assert.False(agentPending.CanApprove);
        Assert.False(agentPending.CanMarkPaid);
        Assert.False(agentPending.CanCancel);

        var adminController = new CommissionsController(new FakeCommissionsApiGateway { IsAdmin = true });
        var adminPending = adminController.EvaluateActionState(pending, null, isSettingsTab: false, isLoading: false, isDateFilterChecked: false, activeRuleExists: true);
        Assert.True(adminPending.CanCreateCommission);
        Assert.True(adminPending.CanApprove);
        Assert.False(adminPending.CanMarkPaid);
        Assert.True(adminPending.CanCancel);

        var adminApproved = adminController.EvaluateActionState(approved, null, isSettingsTab: false, isLoading: false, isDateFilterChecked: false, activeRuleExists: true);
        Assert.False(adminApproved.CanApprove);
        Assert.True(adminApproved.CanMarkPaid);
        Assert.True(adminApproved.CanCancel);

        var adminPaid = adminController.EvaluateActionState(paid, null, isSettingsTab: false, isLoading: false, isDateFilterChecked: false, activeRuleExists: true);
        Assert.False(adminPaid.CanApprove);
        Assert.False(adminPaid.CanMarkPaid);
        Assert.False(adminPaid.CanCancel);
    }

    [Fact]
    public async Task MutationsAndSettings_ValidateRoleInputsAndErrors()
    {
        var agentController = new CommissionsController(new FakeCommissionsApiGateway { IsAdmin = false });
        var nonAdminApprove = await agentController.ApproveCommissionAsync(1);
        Assert.False(nonAdminApprove.Succeeded);
        Assert.Contains("Only Administrators", nonAdminApprove.ErrorMessage);

        var adminController = new CommissionsController(new FakeCommissionsApiGateway { IsAdmin = true });

        var missingReason = await adminController.CancelCommissionAsync(1, new CancelCommissionRequestDto { Reason = " " });
        Assert.False(missingReason.Succeeded);
        Assert.Contains("reason is required", missingReason.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var invalidRate = await adminController.CreateCommissionRuleAsync(new CreateCommissionRuleRequestDto { Name = "Bad", RatePercent = 120m });
        Assert.False(invalidRate.Succeeded);
        Assert.Contains("100%", invalidRate.ErrorMessage);

        var missingPayoutMethod = await adminController.MarkCommissionPaidAsync(1, new MarkCommissionPaidRequestDto { PayoutDate = "2026-06-15", PayoutMethod = "" });
        Assert.False(missingPayoutMethod.Succeeded);

        var validPaid = await adminController.MarkCommissionPaidAsync(1, new MarkCommissionPaidRequestDto { PayoutDate = "2026-06-15", PayoutMethod = CommissionPayoutMethods.BankTransfer });
        Assert.True(validPaid.Succeeded);
        Assert.Equal(AgentCommissionStatuses.Paid, validPaid.Data?.Status);
    }

    [Fact]
    public async Task LoadCommissionsAndExecuteAsync_HandleCancellationAnd401SessionExpiry()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var gateway = new FakeCommissionsApiGateway
        {
            OnGetCommissionsAsync = (_, ct) => Task.FromCanceled<PaginatedAgentCommissionsDto>(ct),
            OnApproveCommissionAsync = (_, _) => throw new ApiClientException("Expired", statusCode: 401),
        };
        var controller = new CommissionsController(gateway);

        var canceled = await controller.LoadCommissionsAsync(new CommissionsQuery(), cancellationToken: cts.Token);
        Assert.True(canceled.WasCanceled);

        gateway.IsAuthenticated = false;
        var expired = await controller.ApproveCommissionAsync(10);
        Assert.False(expired.Succeeded);
        Assert.True(expired.SessionExpired);
    }
}
