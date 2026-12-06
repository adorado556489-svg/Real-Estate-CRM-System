using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class SalesControllerTests
{
    private sealed class FakeSalesApiGateway : ISalesApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "ag-1", FirstName = "Alex", LastName = "Santos", Email = "agent1@tenant.test" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 2, CompanyName = "TenantCRM_B" };
        public int? ActiveCompanyDatabaseId { get; set; } = 2;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 2, CompanyName = "TenantCRM_B" },
        ];

        public Func<CancellationToken, Task<List<LeadDto>>>? OnGetLeadsAsync { get; set; }
        public Func<CancellationToken, Task<List<PropertyDto>>>? OnGetPropertiesAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<SalesOpportunityQuery?, CancellationToken, Task<List<SalesOpportunityDto>>>? OnGetSalesOpportunitiesAsync { get; set; }
        public Func<int, CancellationToken, Task<SalesOpportunityDto>>? OnGetSalesOpportunityAsync { get; set; }
        public Func<CreateSalesOpportunityDto, CancellationToken, Task<SalesOpportunityDto>>? OnCreateSalesOpportunityAsync { get; set; }
        public Func<int, UpdateSalesOpportunityDto, CancellationToken, Task<SalesOpportunityDto>>? OnUpdateSalesOpportunityAsync { get; set; }
        public Func<int, string, CancellationToken, Task<SalesOpportunityDto>>? OnChangeSalesOpportunityStageAsync { get; set; }
        public Func<int, LoseSalesOpportunityDto, CancellationToken, Task<SalesOpportunityDto>>? OnLoseSalesOpportunityAsync { get; set; }
        public Func<int, CancelSalesOpportunityDto, CancellationToken, Task<SalesOpportunityDto>>? OnCancelSalesOpportunityAsync { get; set; }
        public Func<int, CancellationToken, Task<SalesOpportunityDto>>? OnArchiveSalesOpportunityAsync { get; set; }
        public Func<int, CancellationToken, Task<SalesOpportunityDto>>? OnRestoreSalesOpportunityAsync { get; set; }
        public Func<int, OfferQuery?, CancellationToken, Task<List<OfferDto>>>? OnGetOffersAsync { get; set; }
        public Func<int, int, CancellationToken, Task<OfferDto>>? OnGetOfferAsync { get; set; }
        public Func<int, SaveOfferDto, CancellationToken, Task<OfferDto>>? OnCreateOfferAsync { get; set; }
        public Func<int, int, SaveOfferDto, CancellationToken, Task<OfferDto>>? OnUpdateOfferAsync { get; set; }
        public Func<int, int, CancellationToken, Task<OfferDto>>? OnSubmitOfferAsync { get; set; }
        public Func<int, int, AcceptOfferDto?, CancellationToken, Task<OfferDto>>? OnAcceptOfferAsync { get; set; }
        public Func<int, int, RejectOfferDto, CancellationToken, Task<OfferDto>>? OnRejectOfferAsync { get; set; }
        public Func<int, int, WithdrawOfferDto, CancellationToken, Task<OfferDto>>? OnWithdrawOfferAsync { get; set; }
        public Func<int, int, ExpireOfferDto?, CancellationToken, Task<OfferDto>>? OnExpireOfferAsync { get; set; }
        public Func<int, int, CancellationToken, Task<OfferDto>>? OnArchiveOfferAsync { get; set; }
        public Func<int, int, CancellationToken, Task<OfferDto>>? OnRestoreOfferAsync { get; set; }

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken ct) =>
            OnGetLeadsAsync is not null ? OnGetLeadsAsync(ct) : Task.FromResult(new List<LeadDto>());

        public Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken ct) =>
            OnGetPropertiesAsync is not null ? OnGetPropertiesAsync(ct) : Task.FromResult(new List<PropertyDto>());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken ct) =>
            OnGetAgentsAsync is not null ? OnGetAgentsAsync(includeInactive, search, ct) : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken ct) =>
            OnGetSalesOpportunitiesAsync is not null ? OnGetSalesOpportunitiesAsync(query, ct) : Task.FromResult(new List<SalesOpportunityDto>());

        public Task<SalesOpportunityDto> GetSalesOpportunityAsync(int opportunityId, CancellationToken ct) =>
            OnGetSalesOpportunityAsync is not null ? OnGetSalesOpportunityAsync(opportunityId, ct) : Task.FromResult(MakeOpp(opportunityId));

        public Task<SalesOpportunityDto> CreateSalesOpportunityAsync(CreateSalesOpportunityDto req, CancellationToken ct) =>
            OnCreateSalesOpportunityAsync is not null ? OnCreateSalesOpportunityAsync(req, ct) : Task.FromResult(MakeOpp(10));

        public Task<SalesOpportunityDto> UpdateSalesOpportunityAsync(int opportunityId, UpdateSalesOpportunityDto req, CancellationToken ct) =>
            OnUpdateSalesOpportunityAsync is not null ? OnUpdateSalesOpportunityAsync(opportunityId, req, ct) : Task.FromResult(MakeOpp(opportunityId));

        public Task<SalesOpportunityDto> ChangeSalesOpportunityStageAsync(int opportunityId, string stage, CancellationToken ct) =>
            OnChangeSalesOpportunityStageAsync is not null ? OnChangeSalesOpportunityStageAsync(opportunityId, stage, ct) : Task.FromResult(MakeOpp(opportunityId, stage: stage));

        public Task<SalesOpportunityDto> LoseSalesOpportunityAsync(int opportunityId, LoseSalesOpportunityDto req, CancellationToken ct) =>
            OnLoseSalesOpportunityAsync is not null ? OnLoseSalesOpportunityAsync(opportunityId, req, ct) : Task.FromResult(MakeOpp(opportunityId, stage: SalesOpportunityStages.Lost));

        public Task<SalesOpportunityDto> CancelSalesOpportunityAsync(int opportunityId, CancelSalesOpportunityDto req, CancellationToken ct) =>
            OnCancelSalesOpportunityAsync is not null ? OnCancelSalesOpportunityAsync(opportunityId, req, ct) : Task.FromResult(MakeOpp(opportunityId, stage: SalesOpportunityStages.Cancelled));

        public Task<SalesOpportunityDto> ArchiveSalesOpportunityAsync(int opportunityId, CancellationToken ct) =>
            OnArchiveSalesOpportunityAsync is not null ? OnArchiveSalesOpportunityAsync(opportunityId, ct) : Task.FromResult(MakeOpp(opportunityId, isActive: false));

        public Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken ct) =>
            OnRestoreSalesOpportunityAsync is not null ? OnRestoreSalesOpportunityAsync(opportunityId, ct) : Task.FromResult(MakeOpp(opportunityId, isActive: true));

        public Task<List<OfferDto>> GetOffersAsync(int opportunityId, OfferQuery? query, CancellationToken ct) =>
            OnGetOffersAsync is not null ? OnGetOffersAsync(opportunityId, query, ct) : Task.FromResult(new List<OfferDto>());

        public Task<OfferDto> GetOfferAsync(int opportunityId, int offerId, CancellationToken ct) =>
            OnGetOfferAsync is not null ? OnGetOfferAsync(opportunityId, offerId, ct) : Task.FromResult(MakeOffer(offerId, opportunityId));

        public Task<OfferDto> CreateOfferAsync(int opportunityId, SaveOfferDto req, CancellationToken ct) =>
            OnCreateOfferAsync is not null ? OnCreateOfferAsync(opportunityId, req, ct) : Task.FromResult(MakeOffer(20, opportunityId));

        public Task<OfferDto> UpdateOfferAsync(int opportunityId, int offerId, SaveOfferDto req, CancellationToken ct) =>
            OnUpdateOfferAsync is not null ? OnUpdateOfferAsync(opportunityId, offerId, req, ct) : Task.FromResult(MakeOffer(offerId, opportunityId));

        public Task<OfferDto> SubmitOfferAsync(int opportunityId, int offerId, CancellationToken ct) =>
            OnSubmitOfferAsync is not null ? OnSubmitOfferAsync(opportunityId, offerId, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, status: OfferStatuses.Submitted));

        public Task<OfferDto> AcceptOfferAsync(int opportunityId, int offerId, AcceptOfferDto? req, CancellationToken ct) =>
            OnAcceptOfferAsync is not null ? OnAcceptOfferAsync(opportunityId, offerId, req, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, status: OfferStatuses.Accepted));

        public Task<OfferDto> RejectOfferAsync(int opportunityId, int offerId, RejectOfferDto req, CancellationToken ct) =>
            OnRejectOfferAsync is not null ? OnRejectOfferAsync(opportunityId, offerId, req, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, status: OfferStatuses.Rejected));

        public Task<OfferDto> WithdrawOfferAsync(int opportunityId, int offerId, WithdrawOfferDto req, CancellationToken ct) =>
            OnWithdrawOfferAsync is not null ? OnWithdrawOfferAsync(opportunityId, offerId, req, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, status: OfferStatuses.Withdrawn));

        public Task<OfferDto> ExpireOfferAsync(int opportunityId, int offerId, ExpireOfferDto? req, CancellationToken ct) =>
            OnExpireOfferAsync is not null ? OnExpireOfferAsync(opportunityId, offerId, req, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, status: OfferStatuses.Expired));

        public Task<OfferDto> ArchiveOfferAsync(int opportunityId, int offerId, CancellationToken ct) =>
            OnArchiveOfferAsync is not null ? OnArchiveOfferAsync(opportunityId, offerId, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, isActive: false));

        public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken ct) =>
            OnRestoreOfferAsync is not null ? OnRestoreOfferAsync(opportunityId, offerId, ct) : Task.FromResult(MakeOffer(offerId, opportunityId, isActive: true));
    }

    private static SalesOpportunityDto MakeOpp(
        int id,
        string stage = SalesOpportunityStages.Qualified,
        bool isActive = true,
        string? title = "Cedar Residence Deal",
        string? leadName = "Maria Cruz") =>
        new()
        {
            SalesOpportunityId = id,
            OpportunityCode = $"OPP-{id:000}",
            Title = title ?? $"Opp {id}",
            LeadId = 1,
            LeadName = leadName ?? "Maria Cruz",
            PropertyId = 10,
            PropertyCode = "PROP-010",
            PropertyName = "Cedar Villa",
            AssignedAgentUserId = "ag-1",
            Stage = stage,
            IsActive = isActive,
            EstimatedValue = 3_500_000m,
            ClosedAmount = stage == SalesOpportunityStages.Won ? 3_400_000m : null,
        };

    private static OfferDto MakeOffer(
        int offerId,
        int oppId,
        string status = OfferStatuses.Draft,
        bool isActive = true,
        DateOnly? expirationDate = null) =>
        new()
        {
            OfferId = offerId,
            OfferCode = $"OFF-{offerId:000}",
            SalesOpportunityId = oppId,
            OfferAmount = 3_400_000m,
            Status = status,
            IsActive = isActive,
            ExpirationDate = expirationDate,
        };

    [Fact]
    public async Task LoadOpportunitiesAndOffers_FiltersAndClearsState()
    {
        var gateway = new FakeSalesApiGateway
        {
            OnGetSalesOpportunitiesAsync = (_, _) => Task.FromResult(new List<SalesOpportunityDto>
            {
                MakeOpp(1, title: "Cedar Residence Deal", leadName: "Maria Cruz"),
                MakeOpp(2, title: "Harbor Penthouse Deal", leadName: "John Reyes"),
            }),
            OnGetOffersAsync = (oppId, _, _) => Task.FromResult(new List<OfferDto>
            {
                MakeOffer(101, oppId, status: OfferStatuses.Submitted),
            }),
        };
        var controller = new SalesController(gateway);

        var oppLoad = await controller.LoadOpportunitiesAsync(new SalesOpportunityQuery());
        Assert.True(oppLoad.Succeeded);
        Assert.Equal(2, controller.Opportunities.Count);

        var filtered = controller.FilterOpportunities("harbor");
        Assert.Single(filtered);
        Assert.Equal(2, filtered[0].SalesOpportunityId);

        var offerLoad = await controller.LoadOffersAsync(2, new OfferQuery());
        Assert.True(offerLoad.Succeeded);
        Assert.Equal(2, controller.LoadedOffersForOppId);
        Assert.Single(controller.Offers);

        controller.ClearOffers();
        Assert.Null(controller.LoadedOffersForOppId);
        Assert.Empty(controller.Offers);
    }

    [Fact]
    public void EvaluateOpportunityAndOfferActionStates_RespectsAdminReadOnlyWonAndExpirationRules()
    {
        var wonOpp = MakeOpp(1, stage: SalesOpportunityStages.Won);
        var openOpp = MakeOpp(2, stage: SalesOpportunityStages.Negotiation);
        var lostOpp = MakeOpp(3, stage: SalesOpportunityStages.Lost);

        var adminController = new SalesController(new FakeSalesApiGateway { IsAdmin = true, IsAgent = false });
        var adminWonState = adminController.EvaluateOpportunityActionState(wonOpp, isBusy: false);
        Assert.True(adminWonState.CanViewDetails);
        Assert.True(adminWonState.CanViewPayments);
        Assert.False(adminWonState.CanAdd);
        Assert.False(adminWonState.CanEdit);
        Assert.False(adminWonState.CanArchive);

        var agentController = new SalesController(new FakeSalesApiGateway { IsAdmin = false, IsAgent = true });
        Assert.False(agentController.EvaluateOpportunityActionState(wonOpp, isBusy: false).CanArchive);
        Assert.True(agentController.EvaluateOpportunityActionState(lostOpp, isBusy: false).CanArchive);

        var today = new DateOnly(2026, 6, 15);
        var expiredSubmitted = MakeOffer(10, 2, OfferStatuses.Submitted, expirationDate: new DateOnly(2026, 6, 10));
        var expiredState = agentController.EvaluateOfferActionState(openOpp, expiredSubmitted, isBusy: false, utcToday: today);
        Assert.False(expiredState.CanAccept);
        Assert.True(expiredState.CanExpire);
        Assert.True(expiredState.CanReject);
        Assert.True(expiredState.CanWithdraw);

        var activeSubmitted = MakeOffer(11, 2, OfferStatuses.Submitted, expirationDate: new DateOnly(2026, 6, 20));
        var activeState = agentController.EvaluateOfferActionState(openOpp, activeSubmitted, isBusy: false, utcToday: today);
        Assert.True(activeState.CanAccept);
        Assert.False(activeState.CanExpire);
    }

    [Fact]
    public async Task SubmitAndArchiveOffer_EnforcesRolePreconditionsAndSyncsCache()
    {
        var openOpp = MakeOpp(5, stage: SalesOpportunityStages.Negotiation);
        var draftOffer = MakeOffer(12, 5, status: OfferStatuses.Draft);
        var submittedOffer = MakeOffer(12, 5, status: OfferStatuses.Submitted);
        var rejectedOffer = MakeOffer(13, 5, status: OfferStatuses.Rejected);
        var archivedOffer = MakeOffer(13, 5, status: OfferStatuses.Rejected, isActive: false);

        var gateway = new FakeSalesApiGateway
        {
            OnGetOffersAsync = (_, _, _) => Task.FromResult(new List<OfferDto> { draftOffer, rejectedOffer }),
            OnSubmitOfferAsync = (_, _, _) => Task.FromResult(submittedOffer),
            OnArchiveOfferAsync = (_, _, _) => Task.FromResult(archivedOffer),
        };
        var controller = new SalesController(gateway);
        await controller.LoadOffersAsync(5, new OfferQuery());

        var submitResult = await controller.SubmitOfferAsync(openOpp, draftOffer);
        Assert.True(submitResult.Succeeded);
        Assert.Equal(OfferStatuses.Submitted, controller.Offers[0].Status);

        var archiveResult = await controller.ArchiveOfferAsync(openOpp, rejectedOffer);
        Assert.True(archiveResult.Succeeded);
        Assert.False(controller.Offers[1].IsActive);

        var adminController = new SalesController(new FakeSalesApiGateway { IsAdmin = true, IsAgent = false });
        var blockedAdminSubmit = await adminController.SubmitOfferAsync(openOpp, draftOffer);
        Assert.False(blockedAdminSubmit.Succeeded);
        Assert.Contains("Only Agents", blockedAdminSubmit.ErrorMessage);
    }

    [Fact]
    public async Task ArchiveOpportunity_BlocksWonAndSyncsCacheWhenAllowed()
    {
        var wonOpp = MakeOpp(1, stage: SalesOpportunityStages.Won);
        var openOpp = MakeOpp(2, stage: SalesOpportunityStages.Qualified);
        var archivedOpen = MakeOpp(2, stage: SalesOpportunityStages.Qualified, isActive: false);

        var gateway = new FakeSalesApiGateway
        {
            OnGetSalesOpportunitiesAsync = (_, _) => Task.FromResult(new List<SalesOpportunityDto> { wonOpp, openOpp }),
            OnArchiveSalesOpportunityAsync = (id, _) =>
            {
                Assert.Equal(2, id);
                return Task.FromResult(archivedOpen);
            },
        };
        var controller = new SalesController(gateway);
        await controller.LoadOpportunitiesAsync(new SalesOpportunityQuery());

        var blockedWon = await controller.ArchiveOpportunityAsync(wonOpp);
        Assert.False(blockedWon.Succeeded);

        var archivedResult = await controller.ArchiveOpportunityAsync(openOpp);
        Assert.True(archivedResult.Succeeded);
        Assert.False(controller.Opportunities[1].IsActive);
    }

    [Fact]
    public async Task LoadOpportunities_HandlesCancellationAnd401()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var gateway = new FakeSalesApiGateway
        {
            OnGetSalesOpportunitiesAsync = (_, ct) => Task.FromCanceled<List<SalesOpportunityDto>>(ct),
        };
        var controller = new SalesController(gateway);
        var canceled = await controller.LoadOpportunitiesAsync(new SalesOpportunityQuery(), cts.Token);
        Assert.True(canceled.WasCanceled);

        gateway.IsAuthenticated = false;
        gateway.OnGetSalesOpportunitiesAsync = (_, _) => throw new ApiClientException("Session expired", statusCode: 401);
        var expired = await controller.LoadOpportunitiesAsync(new SalesOpportunityQuery());
        Assert.True(expired.SessionExpired);
    }
}
