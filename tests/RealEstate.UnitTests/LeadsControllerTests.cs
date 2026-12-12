using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class LeadsControllerTests
{
    private sealed class FakeLeadsApiGateway : ILeadsApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "ag-1", FirstName = "Alex", LastName = "Santos", Email = "agent1@tenantb.test" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 2, CompanyName = "TenantCRM_B" };
        public int? ActiveCompanyDatabaseId { get; set; } = 2;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 2, CompanyName = "TenantCRM_B" },
        ];

        public Func<CancellationToken, Task<List<LeadDto>>>? OnGetLeadsAsync { get; set; }
        public Func<int, CancellationToken, Task<LeadDto>>? OnGetLeadAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<string?, string?, CancellationToken, Task<List<PropertyDto>>>? OnGetPropertiesAsync { get; set; }
        public Func<SaveLeadDto, CancellationToken, Task<LeadDto>>? OnCreateLeadAsync { get; set; }
        public Func<int, SaveLeadDto, CancellationToken, Task<LeadDto>>? OnUpdateLeadAsync { get; set; }
        public Func<int, string, CancellationToken, Task<LeadDto>>? OnAssignLeadAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerDto>>? OnConvertLeadAsync { get; set; }
        public Func<int, CancellationToken, Task<LeadDto>>? OnArchiveLeadAsync { get; set; }
        public Func<int, CancellationToken, Task<LeadDto>>? OnRestoreLeadAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerDto>>? OnGetCustomerByLeadAsync { get; set; }

        public Func<int, CancellationToken, Task<List<BuyerInquiryDto>>>? OnGetInquiriesAsync { get; set; }
        public Func<int, int, CancellationToken, Task<BuyerInquiryDto>>? OnGetInquiryAsync { get; set; }
        public Func<int, SaveBuyerInquiryDto, CancellationToken, Task<BuyerInquiryDto>>? OnCreateInquiryAsync { get; set; }
        public Func<int, int, SaveBuyerInquiryDto, CancellationToken, Task<BuyerInquiryDto>>? OnUpdateInquiryAsync { get; set; }
        public Func<int, int, CancellationToken, Task>? OnDeleteInquiryAsync { get; set; }

        public Func<int, CancellationToken, Task<List<PropertySubmissionDto>>>? OnGetSubmissionsAsync { get; set; }
        public Func<int, int, CancellationToken, Task<PropertySubmissionDto>>? OnGetSubmissionAsync { get; set; }
        public Func<int, SavePropertySubmissionDto, CancellationToken, Task<PropertySubmissionDto>>? OnCreateSubmissionAsync { get; set; }
        public Func<int, int, SavePropertySubmissionDto, CancellationToken, Task<PropertySubmissionDto>>? OnUpdateSubmissionAsync { get; set; }
        public Func<int, int, string, CancellationToken, Task<PropertySubmissionDto>>? OnUpdateSubmissionStatusAsync { get; set; }
        public Func<int, int, CancellationToken, Task>? OnDeleteSubmissionAsync { get; set; }

        public Func<int, CancellationToken, Task<List<CustomerInteractionDto>>>? OnGetInteractionsAsync { get; set; }
        public Func<int, int, CancellationToken, Task<CustomerInteractionDto>>? OnGetInteractionAsync { get; set; }
        public Func<int, CreateCustomerInteractionDto, CancellationToken, Task<CustomerInteractionDto>>? OnCreateInteractionAsync { get; set; }
        public Func<int, int, UpdateCustomerInteractionDto, CancellationToken, Task<CustomerInteractionDto>>? OnUpdateInteractionAsync { get; set; }
        public Func<int, int, CancellationToken, Task>? OnDeleteInteractionAsync { get; set; }

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken ct) =>
            OnGetLeadsAsync is not null ? OnGetLeadsAsync(ct) : Task.FromResult(new List<LeadDto>());

        public Task<LeadDto> GetLeadAsync(int leadId, CancellationToken ct) =>
            OnGetLeadAsync is not null ? OnGetLeadAsync(leadId, ct) : Task.FromResult(MakeLead(leadId, $"LD-{leadId:000}", "Lead Name"));

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken ct) =>
            OnGetAgentsAsync is not null ? OnGetAgentsAsync(includeInactive, search, ct) : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<List<PropertyDto>> GetPropertiesAsync(string? status, string? type, CancellationToken ct) =>
            OnGetPropertiesAsync is not null ? OnGetPropertiesAsync(status, type, ct) : Task.FromResult(new List<PropertyDto>());

        public Task<LeadDto> CreateLeadAsync(SaveLeadDto req, CancellationToken ct) =>
            OnCreateLeadAsync is not null ? OnCreateLeadAsync(req, ct) : Task.FromResult(MakeLead(101, "LD-101", $"{req.FirstName} {req.LastName}"));

        public Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto req, CancellationToken ct) =>
            OnUpdateLeadAsync is not null ? OnUpdateLeadAsync(leadId, req, ct) : Task.FromResult(MakeLead(leadId, req.LeadCode ?? "LD-001", $"{req.FirstName} {req.LastName}", status: req.Status ?? LeadStatuses.New));

        public Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken ct) =>
            OnAssignLeadAsync is not null ? OnAssignLeadAsync(leadId, assignedAgentUserId, ct) : Task.FromResult(MakeLead(leadId, $"LD-{leadId:000}", "Assigned", agentId: assignedAgentUserId));

        public Task<CustomerDto> ConvertLeadToCustomerAsync(int leadId, CancellationToken ct) =>
            OnConvertLeadAsync is not null ? OnConvertLeadAsync(leadId, ct) : Task.FromResult(new CustomerDto { CustomerId = 50, LeadId = leadId, CustomerCode = "CUS-050" });

        public Task<LeadDto> ArchiveLeadAsync(int leadId, CancellationToken ct) =>
            OnArchiveLeadAsync is not null ? OnArchiveLeadAsync(leadId, ct) : Task.FromResult(MakeLead(leadId, $"LD-{leadId:000}", "Archived", isActive: false));

        public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken ct) =>
            OnRestoreLeadAsync is not null ? OnRestoreLeadAsync(leadId, ct) : Task.FromResult(MakeLead(leadId, $"LD-{leadId:000}", "Restored", isActive: true));

        public Task<CustomerDto> GetCustomerByLeadAsync(int leadId, CancellationToken ct) =>
            OnGetCustomerByLeadAsync is not null ? OnGetCustomerByLeadAsync(leadId, ct) : Task.FromResult(new CustomerDto { CustomerId = 50, LeadId = leadId, CustomerCode = "CUS-050" });

        public Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken ct) =>
            Task.FromResult(new PaginatedCustomersDto());

        public Task<LeadDto> UpdateLeadReferralAsync(int leadId, UpdateLeadReferralDto request, CancellationToken ct) =>
            Task.FromResult(MakeLead(leadId, $"LD-{leadId:000}", "Updated Referral"));

        public Task<List<BuyerInquiryDto>> GetInquiriesAsync(int leadId, CancellationToken ct) =>
            OnGetInquiriesAsync is not null ? OnGetInquiriesAsync(leadId, ct) : Task.FromResult(new List<BuyerInquiryDto>());

        public Task<BuyerInquiryDto> GetInquiryAsync(int leadId, int inquiryId, CancellationToken ct) =>
            OnGetInquiryAsync is not null ? OnGetInquiryAsync(leadId, inquiryId, ct) : Task.FromResult(new BuyerInquiryDto { BuyerInquiryId = inquiryId, LeadId = leadId, InquiryCode = $"INQ-{inquiryId}" });

        public Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto req, CancellationToken ct) =>
            OnCreateInquiryAsync is not null ? OnCreateInquiryAsync(leadId, req, ct) : Task.FromResult(new BuyerInquiryDto { BuyerInquiryId = 1, LeadId = leadId, InquiryCode = "INQ-001" });

        public Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto req, CancellationToken ct) =>
            OnUpdateInquiryAsync is not null ? OnUpdateInquiryAsync(leadId, inquiryId, req, ct) : Task.FromResult(new BuyerInquiryDto { BuyerInquiryId = inquiryId, LeadId = leadId, InquiryCode = $"INQ-{inquiryId}" });

        public Task DeleteInquiryAsync(int leadId, int inquiryId, CancellationToken ct) =>
            OnDeleteInquiryAsync is not null ? OnDeleteInquiryAsync(leadId, inquiryId, ct) : Task.CompletedTask;

        public Task<List<PropertySubmissionDto>> GetSubmissionsAsync(int leadId, CancellationToken ct) =>
            OnGetSubmissionsAsync is not null ? OnGetSubmissionsAsync(leadId, ct) : Task.FromResult(new List<PropertySubmissionDto>());

        public Task<PropertySubmissionDto> GetSubmissionAsync(int leadId, int submissionId, CancellationToken ct) =>
            OnGetSubmissionAsync is not null ? OnGetSubmissionAsync(leadId, submissionId, ct) : Task.FromResult(new PropertySubmissionDto { PropertySubmissionId = submissionId, LeadId = leadId, PropertyName = "Sample", Status = PropertySubmissionStatuses.Pending });

        public Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto req, CancellationToken ct) =>
            OnCreateSubmissionAsync is not null ? OnCreateSubmissionAsync(leadId, req, ct) : Task.FromResult(new PropertySubmissionDto { PropertySubmissionId = 1, LeadId = leadId, PropertyName = req.PropertyName ?? "Sample", Status = PropertySubmissionStatuses.Pending });

        public Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto req, CancellationToken ct) =>
            OnUpdateSubmissionAsync is not null ? OnUpdateSubmissionAsync(leadId, submissionId, req, ct) : Task.FromResult(new PropertySubmissionDto { PropertySubmissionId = submissionId, LeadId = leadId, PropertyName = req.PropertyName ?? "Sample", Status = PropertySubmissionStatuses.Pending });

        public Task<PropertySubmissionDto> UpdateSubmissionStatusAsync(int leadId, int submissionId, string status, CancellationToken ct) =>
            OnUpdateSubmissionStatusAsync is not null ? OnUpdateSubmissionStatusAsync(leadId, submissionId, status, ct) : Task.FromResult(new PropertySubmissionDto { PropertySubmissionId = submissionId, LeadId = leadId, PropertyName = "Updated Sub", Status = status });

        public Task DeleteSubmissionAsync(int leadId, int submissionId, CancellationToken ct) =>
            OnDeleteSubmissionAsync is not null ? OnDeleteSubmissionAsync(leadId, submissionId, ct) : Task.CompletedTask;

        public Task<List<CustomerInteractionDto>> GetInteractionsAsync(int leadId, CancellationToken ct) =>
            OnGetInteractionsAsync is not null ? OnGetInteractionsAsync(leadId, ct) : Task.FromResult(new List<CustomerInteractionDto>());

        public Task<CustomerInteractionDto> GetInteractionAsync(int leadId, int interactionId, CancellationToken ct) =>
            OnGetInteractionAsync is not null ? OnGetInteractionAsync(leadId, interactionId, ct) : Task.FromResult(new CustomerInteractionDto { CustomerInteractionId = interactionId, LeadId = leadId, Notes = "Called client" });

        public Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto req, CancellationToken ct) =>
            OnCreateInteractionAsync is not null ? OnCreateInteractionAsync(leadId, req, ct) : Task.FromResult(new CustomerInteractionDto { CustomerInteractionId = 1, LeadId = leadId, Notes = req.Notes ?? string.Empty });

        public Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto req, CancellationToken ct) =>
            OnUpdateInteractionAsync is not null ? OnUpdateInteractionAsync(leadId, interactionId, req, ct) : Task.FromResult(new CustomerInteractionDto { CustomerInteractionId = interactionId, LeadId = leadId, Notes = req.Notes ?? string.Empty });

        public Task DeleteInteractionAsync(int leadId, int interactionId, CancellationToken ct) =>
            OnDeleteInteractionAsync is not null ? OnDeleteInteractionAsync(leadId, interactionId, ct) : Task.CompletedTask;
    }

    private static LeadDto MakeLead(
        int id,
        string code,
        string fullName,
        string leadType = LeadTypes.Buyer,
        string status = LeadStatuses.New,
        string? agentId = "ag-1",
        bool isConverted = false,
        bool isActive = true)
    {
        var parts = fullName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        return new LeadDto
        {
            LeadId = id,
            LeadCode = code,
            LeadType = leadType,
            FirstName = parts.Length > 0 ? parts[0] : fullName,
            LastName = parts.Length > 1 ? parts[1] : "Client",
            Email = $"{code.ToLowerInvariant()}@test.invalid",
            Status = status,
            AssignedAgentUserId = agentId,
            IsConverted = isConverted,
            CustomerCode = isConverted ? $"CUS-{id:000}" : null,
            IsActive = isActive,
        };
    }

    [Fact]
    public void BuildHeaderSubtitle_ReflectsAdminAndAgentScope()
    {
        var admin = new LeadsController(new FakeLeadsApiGateway { IsAdmin = true, IsAgent = false });
        var agent = new LeadsController(new FakeLeadsApiGateway { IsAdmin = false, IsAgent = true });

        Assert.Equal("TenantCRM_B • TenantCRM_B — Company leads overview & agent assignment", admin.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_B • TenantCRM_B — Your assigned leads & client records", agent.BuildHeaderSubtitle());
    }

    [Fact]
    public async Task LoadLeadsAsync_FiltersByTypeStatusAgentAndSearch()
    {
        bool? capturedIncludeInactive = null;
        var gateway = new FakeLeadsApiGateway
        {
            IsAdmin = true,
            IsAgent = false,
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto>
            {
                MakeLead(1, "LD-001", "Maria Reyes", LeadTypes.Buyer, LeadStatuses.Qualified, agentId: "ag-1", isConverted: true),
                MakeLead(2, "LD-002", "Jose Cruz", LeadTypes.Seller, LeadStatuses.New, agentId: "ag-2"),
                MakeLead(3, "LD-003", "Unassigned Prospect", LeadTypes.Buyer, LeadStatuses.Contacted, agentId: null),
            }),
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FullName = "Alex Santos", Email = "agent1@tenantb.test", IsActive = true },
                    new() { Id = "ag-2", FullName = "Inactive Rep", Email = "old@tenantb.test", IsActive = false },
                });
            },
            OnGetPropertiesAsync = (_, _, _) => Task.FromResult(new List<PropertyDto>
            {
                new() { PropertyId = 10, PropertyCode = "PROP-010", PropertyName = "Skyline Condo" },
            }),
        };

        var controller = new LeadsController(gateway);
        var result = await controller.LoadLeadsAsync();

        Assert.True(result.Succeeded);
        Assert.True(capturedIncludeInactive);
        Assert.Equal(3, controller.AllLeads.Count);
        Assert.Equal("PROP-010 (Skyline Condo)", controller.ResolvePropertyDisplay(10));
        Assert.Equal("Property #99", controller.ResolvePropertyDisplay(99));
        Assert.Equal("—", controller.ResolvePropertyDisplay(null));
        Assert.Equal("Alex Santos (agent1@tenantb.test) (You)", controller.ResolveAgentDisplay("ag-1"));
        Assert.Equal("Inactive Rep (old@tenantb.test) (Inactive)", controller.ResolveAgentDisplay("ag-2"));
        Assert.Equal("Unassigned", controller.ResolveAgentDisplay(null));

        var agentOptions = controller.BuildAgentFilterOptions();
        Assert.Equal(4, agentOptions.Count);
        Assert.Single(controller.FilterLeads(null, "All Types", "All Statuses", agentOptions[1])); // Unassigned
        Assert.Single(controller.FilterLeads(null, LeadTypes.Seller, LeadStatuses.New, null));
        Assert.Single(controller.FilterLeads("CUS-001", null, null, null));
    }

    [Fact]
    public async Task LoadLeadsAsync_HandlesSafeFallbacksErrorsSessionExpiryAndCancellation()
    {
        var gateway = new FakeLeadsApiGateway
        {
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto> { MakeLead(1, "LD-001", "Alice") }),
            OnGetAgentsAsync = (_, _, _) => Task.FromException<List<AgentDirectoryItemDto>>(new InvalidOperationException("Down")),
            OnGetPropertiesAsync = (_, _, _) => Task.FromException<List<PropertyDto>>(new InvalidOperationException("Down")),
        };

        var controller = new LeadsController(gateway);
        var ok = await controller.LoadLeadsAsync();
        Assert.True(ok.Succeeded);
        Assert.Single(controller.AllLeads);

        gateway.OnGetLeadsAsync = _ => Task.FromException<List<LeadDto>>(new ApiClientException("Server error", 500));
        var err = await controller.LoadLeadsAsync();
        Assert.False(err.Succeeded);
        Assert.True(controller.HasMasterLoadError);
        Assert.Empty(controller.AllLeads);
        Assert.Equal("Unable to load leads.", controller.BuildMasterFooterMessage(0, isLoading: false));
        Assert.Contains("Retry", controller.BuildMasterEmptyStateMessage(isLoading: false));

        gateway.IsAuthenticated = false;
        gateway.OnGetLeadsAsync = _ => Task.FromException<List<LeadDto>>(new ApiClientException("Unauthorized", 401));
        var expired = await controller.LoadLeadsAsync();
        Assert.True(expired.SessionExpired);

        gateway.IsAuthenticated = true;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.OnGetLeadsAsync = Task.FromCanceled<List<LeadDto>>;
        var canceled = await controller.LoadLeadsAsync(cts.Token);
        Assert.True(canceled.WasCanceled);
    }

    [Fact]
    public void EvaluateLeadActionState_AndCanConvertLead_EnforceRoleAndWorkflowRules()
    {
        var agentController = new LeadsController(new FakeLeadsApiGateway { IsAdmin = false, IsAgent = true });
        var eligible = MakeLead(1, "LD-001", "Qualified Buyer", LeadTypes.Buyer, LeadStatuses.Qualified, agentId: "ag-1", isConverted: false);
        var state = agentController.EvaluateLeadActionState(eligible, isBusy: false);

        Assert.True(state.CanAdd);
        Assert.True(state.CanEdit);
        Assert.True(state.CanArchive);
        Assert.True(state.CanConvert);
        Assert.False(state.CanAssign);
        Assert.False(state.CanViewCustomer);

        var converted = MakeLead(2, "LD-002", "Converted", LeadTypes.Buyer, LeadStatuses.Qualified, agentId: "ag-1", isConverted: true);
        var convertedState = agentController.EvaluateLeadActionState(converted, isBusy: false);
        Assert.True(convertedState.CanViewCustomer);
        Assert.False(convertedState.CanConvert);
        Assert.False(convertedState.CanArchive);

        var otherAgentLead = MakeLead(3, "LD-003", "Other", LeadTypes.Buyer, LeadStatuses.Qualified, agentId: "ag-2", isConverted: false);
        Assert.False(agentController.CanConvertLead(otherAgentLead, out string? otherReason));
        Assert.Contains("assigned", otherReason, StringComparison.OrdinalIgnoreCase);

        var adminController = new LeadsController(new FakeLeadsApiGateway { IsAdmin = true, IsAgent = false });
        var adminState = adminController.EvaluateLeadActionState(eligible, isBusy: false);
        Assert.True(adminState.CanAssign);
        Assert.False(adminState.CanAdd);
        Assert.False(adminState.CanEdit);
        Assert.False(adminState.CanConvert);
        Assert.False(adminState.CanArchive);
    }

    [Fact]
    public async Task ChildrenWorkflow_LoadsByLeadTypeAndEvaluatesActionAndSubmissionRules()
    {
        var gateway = new FakeLeadsApiGateway { IsAgent = true };
        var buyer = MakeLead(10, "LD-010", "Buyer One", LeadTypes.Buyer, LeadStatuses.Qualified);
        var seller = MakeLead(20, "LD-020", "Seller Two", LeadTypes.Seller, LeadStatuses.Contacted);

        gateway.OnGetInquiriesAsync = (id, _) => Task.FromResult(new List<BuyerInquiryDto>
        {
            new() { BuyerInquiryId = 1, LeadId = id, InquiryCode = "INQ-001" },
        });
        gateway.OnGetSubmissionsAsync = (id, _) => Task.FromResult(new List<PropertySubmissionDto>
        {
            new() { PropertySubmissionId = 5, LeadId = id, PropertyName = "Palm Lot", Status = PropertySubmissionStatuses.Pending },
            new() { PropertySubmissionId = 6, LeadId = id, PropertyName = "Oak Lot", Status = PropertySubmissionStatuses.Accepted },
        });
        gateway.OnGetInteractionsAsync = (id, _) => Task.FromResult(new List<CustomerInteractionDto>
        {
            new() { CustomerInteractionId = 9, LeadId = id, Notes = "Intro call" },
        });

        var controller = new LeadsController(gateway);
        Assert.Equal(1, LeadsController.ResolvePreferredChildTab(seller, 0));
        Assert.Equal(0, LeadsController.ResolvePreferredChildTab(buyer, 1));

        var buyerChildren = await controller.LoadChildrenForLeadAsync(buyer);
        Assert.True(buyerChildren.Succeeded);
        Assert.Single(controller.Inquiries);
        Assert.Empty(controller.Submissions);
        var buyerLabels = controller.BuildTabLabels(buyer);
        Assert.Equal("Buyer Inquiries (1)", buyerLabels.InquiriesLabel);
        Assert.Equal("Submissions (—)", buyerLabels.SubmissionsLabel);
        Assert.Equal("Interactions (1)", buyerLabels.InteractionsLabel);

        var mismatched = controller.EvaluateChildActionState(buyer, activeTab: 1, selectedItem: null, isBusy: false);
        Assert.False(mismatched.TabMatchesLead);
        Assert.False(mismatched.CanAdd);

        var sellerChildren = await controller.LoadChildrenForLeadAsync(seller);
        Assert.True(sellerChildren.Succeeded);
        Assert.Equal(2, controller.Submissions.Count);

        var pendingSub = controller.Submissions[0];
        var acceptedSub = controller.Submissions[1];
        var pendingState = controller.EvaluateChildActionState(seller, activeTab: 1, pendingSub, isBusy: false);
        Assert.True(pendingState.ShowSubmissionActions);
        Assert.True(pendingState.CanEdit);
        Assert.True(pendingState.CanDelete);
        Assert.True(pendingState.CanAcceptSubmission);
        Assert.True(pendingState.CanRejectSubmission);

        var acceptedState = controller.EvaluateChildActionState(seller, activeTab: 1, acceptedSub, isBusy: false);
        Assert.False(acceptedState.CanEdit);
        Assert.False(acceptedState.CanDelete);
        Assert.False(acceptedState.CanAcceptSubmission);

        var acceptResult = await controller.TransitionSubmissionStatusAsync(seller, pendingSub, PropertySubmissionStatuses.Accepted);
        Assert.True(acceptResult.Succeeded);
        Assert.Equal(PropertySubmissionStatuses.Accepted, acceptResult.Data!.Status);

        var invalidTransition = await controller.TransitionSubmissionStatusAsync(seller, acceptedSub, PropertySubmissionStatuses.Rejected);
        Assert.False(invalidTransition.Succeeded);

        var deletePending = await controller.DeleteChildRecordAsync(seller, pendingSub);
        Assert.True(deletePending.Succeeded);

        var deleteAccepted = await controller.DeleteChildRecordAsync(seller, acceptedSub);
        Assert.False(deleteAccepted.Succeeded);
    }

    [Fact]
    public async Task MutationsRoleGuardsAndCacheSynchronization_WorkCorrectly()
    {
        var gateway = new FakeLeadsApiGateway
        {
            IsAdmin = false,
            IsAgent = true,
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto>
            {
                MakeLead(7, "LD-007", "Old Name", LeadTypes.Buyer, LeadStatuses.Qualified, agentId: "ag-1"),
            }),
            OnGetLeadAsync = (id, _) => Task.FromResult(MakeLead(id, "LD-007", "Fresh Name", LeadTypes.Buyer, LeadStatuses.Qualified)),
        };

        var controller = new LeadsController(gateway);
        await controller.LoadLeadsAsync();

        var fresh = await controller.LoadLeadDetailsAsync(7);
        Assert.Equal("Fresh Name", fresh.FullName);
        Assert.Equal("Fresh Name", controller.AllLeads[0].FullName);

        var created = await controller.CreateLeadAsync(new SaveLeadDto { LeadType = LeadTypes.Buyer, Status = LeadStatuses.New, FirstName = "Jane", LastName = "Doe" });
        Assert.Equal("LD-101", created.LeadCode);

        var updated = await controller.UpdateLeadAsync(7, new SaveLeadDto { LeadType = LeadTypes.Buyer, Status = LeadStatuses.Contacted, FirstName = "Fresh", LastName = "Name" });
        Assert.Equal(LeadStatuses.Contacted, updated.Status);

        var archivedConverted = await controller.ArchiveLeadAsync(MakeLead(8, "LD-008", "Conv", isConverted: true));
        Assert.False(archivedConverted.Succeeded);

        var archivedOk = await controller.ArchiveLeadAsync(controller.AllLeads[0]);
        Assert.True(archivedOk.Succeeded);

        // Agent cannot assign
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.AssignLeadAsync(7, "ag-2"));

        // Switch to Admin
        gateway.IsAdmin = true;
        gateway.IsAgent = false;
        var agents = await controller.LoadEligibleActiveAgentsAsync();
        Assert.Empty(agents);
        var assigned = await controller.AssignLeadAsync(7, "ag-2");
        Assert.Equal("ag-2", assigned.AssignedAgentUserId);

        // Admin cannot create/update/convert/archive/child-mutate
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.CreateLeadAsync(new SaveLeadDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.UpdateLeadAsync(7, new SaveLeadDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.ConvertLeadAsync(controller.AllLeads[0]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.CreateInquiryAsync(7, new SaveBuyerInquiryDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.CreateSubmissionAsync(7, new SavePropertySubmissionDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.CreateInteractionAsync(7, new CreateCustomerInteractionDto()));
        var adminArchive = await controller.ArchiveLeadAsync(controller.AllLeads[0]);
        Assert.False(adminArchive.Succeeded);
    }
}
