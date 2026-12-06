using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class PaymentsControllerTests
{
    private sealed class FakePaymentsApiGateway : IPaymentsApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "adm-1", FirstName = "Dana", LastName = "Reyes", Email = "admin@tenant.test" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 2, CompanyName = "TenantCRM_B" };
        public int? ActiveCompanyDatabaseId { get; set; } = 2;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 2, CompanyName = "TenantCRM_B" },
        ];

        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<CustomerPaymentsQuery?, CancellationToken, Task<PaginatedCustomerPaymentsDto>>? OnGetPaymentsAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerPaymentDto>>? OnGetPaymentAsync { get; set; }
        public Func<RecordCustomerPaymentDto, CancellationToken, Task<CustomerPaymentDto>>? OnRecordPaymentAsync { get; set; }
        public Func<int, CancellationToken, Task<OpportunityPaymentSummaryDto>>? OnGetOpportunityPaymentsAsync { get; set; }
        public Func<int, string, CancellationToken, Task<CustomerPaymentDto>>? OnVoidPaymentAsync { get; set; }
        public Func<int, string, CancellationToken, Task<CustomerPaymentDto>>? OnRefundPaymentAsync { get; set; }
        public Func<SalesOpportunityQuery?, CancellationToken, Task<List<SalesOpportunityDto>>>? OnGetSalesOpportunitiesAsync { get; set; }
        public Func<CustomerQuery?, CancellationToken, Task<PaginatedCustomersDto>>? OnGetCustomersAsync { get; set; }

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken ct) =>
            OnGetAgentsAsync is not null ? OnGetAgentsAsync(includeInactive, search, ct) : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<PaginatedCustomerPaymentsDto> GetPaymentsAsync(CustomerPaymentsQuery? query, CancellationToken ct) =>
            OnGetPaymentsAsync is not null
                ? OnGetPaymentsAsync(query, ct)
                : Task.FromResult(new PaginatedCustomerPaymentsDto { Items = [], Page = query?.Page ?? 1, PageSize = query?.PageSize ?? 25, TotalCount = 0, TotalPages = 0 });

        public Task<CustomerPaymentDto> GetPaymentAsync(int paymentId, CancellationToken ct) =>
            OnGetPaymentAsync is not null ? OnGetPaymentAsync(paymentId, ct) : Task.FromResult(MakePayment(paymentId));

        public Task<CustomerPaymentDto> RecordPaymentAsync(RecordCustomerPaymentDto req, CancellationToken ct) =>
            OnRecordPaymentAsync is not null ? OnRecordPaymentAsync(req, ct) : Task.FromResult(MakePayment(10));

        public Task<OpportunityPaymentSummaryDto> GetOpportunityPaymentsAsync(int opportunityId, CancellationToken ct) =>
            OnGetOpportunityPaymentsAsync is not null ? OnGetOpportunityPaymentsAsync(opportunityId, ct) : Task.FromResult(new OpportunityPaymentSummaryDto { SalesOpportunityId = opportunityId });

        public Task<CustomerPaymentDto> VoidPaymentAsync(int paymentId, string reason, CancellationToken ct) =>
            OnVoidPaymentAsync is not null ? OnVoidPaymentAsync(paymentId, reason, ct) : Task.FromResult(MakePayment(paymentId, status: CustomerPaymentStatuses.Voided));

        public Task<CustomerPaymentDto> RefundPaymentAsync(int paymentId, string reason, CancellationToken ct) =>
            OnRefundPaymentAsync is not null ? OnRefundPaymentAsync(paymentId, reason, ct) : Task.FromResult(MakePayment(paymentId, status: CustomerPaymentStatuses.Refunded));

        public Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken ct) =>
            OnGetSalesOpportunitiesAsync is not null ? OnGetSalesOpportunitiesAsync(query, ct) : Task.FromResult(new List<SalesOpportunityDto>());

        public Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken ct) =>
            OnGetCustomersAsync is not null
                ? OnGetCustomersAsync(query, ct)
                : Task.FromResult(new PaginatedCustomersDto { Items = [], Page = query?.Page ?? 1, PageSize = query?.PageSize ?? 100, TotalCount = 0, TotalPages = 1 });
    }

    private static CustomerPaymentDto MakePayment(int id, string status = CustomerPaymentStatuses.Completed, decimal amount = 100_000m) =>
        new()
        {
            CustomerPaymentId = id,
            PaymentCode = $"PAY-{id:000}",
            CustomerId = 1,
            CustomerCode = "CUS-001",
            CustomerFullName = "Maria Cruz",
            SalesOpportunityId = 5,
            OpportunityCode = "OPP-005",
            Amount = amount,
            Status = status,
            DealRemainingBalance = 500_000m,
            DealPaymentProgressStatus = DealPaymentProgressStatuses.PartiallyPaid,
        };

    [Fact]
    public async Task LoadPayments_ClampsOutOfRangePageAndUpdatesPagination()
    {
        var requestedPages = new List<int>();
        var gateway = new FakePaymentsApiGateway
        {
            OnGetPaymentsAsync = (q, _) =>
            {
                requestedPages.Add(q!.Page);
                if (q.Page > 2)
                {
                    return Task.FromResult(new PaginatedCustomerPaymentsDto
                    {
                        Items = [],
                        Page = q.Page,
                        PageSize = q.PageSize,
                        TotalCount = 30,
                        TotalPages = 2,
                        TotalCompletedAmount = 1_200_000m,
                    });
                }

                return Task.FromResult(new PaginatedCustomerPaymentsDto
                {
                    Items = [MakePayment(1)],
                    Page = 2,
                    PageSize = q.PageSize,
                    TotalCount = 30,
                    TotalPages = 2,
                    TotalCompletedAmount = 1_200_000m,
                });
            },
        };
        var controller = new PaymentsController(gateway);

        var result = await controller.LoadPaymentsAsync(new CustomerPaymentsQuery { Page = 5, PageSize = 15 });

        Assert.True(result.Succeeded);
        Assert.Equal([5, 2], requestedPages);
        Assert.Equal(2, result.EffectivePage);
        Assert.Single(controller.PageItems);

        var (summary, canPrev, canNext) = controller.BuildPaginationState(isLoading: false);
        Assert.Contains("Page 2 of 2", summary);
        Assert.True(canPrev);
        Assert.False(canNext);
    }

    [Fact]
    public async Task LoadPayments_Handles401AndServerError()
    {
        var gateway = new FakePaymentsApiGateway
        {
            IsAuthenticated = false,
            OnGetPaymentsAsync = (_, _) => throw new ApiClientException("Expired", statusCode: 401),
        };
        var controller = new PaymentsController(gateway);

        var expired = await controller.LoadPaymentsAsync(new CustomerPaymentsQuery());
        Assert.True(expired.SessionExpired);
        Assert.False(controller.HasLoadError);

        gateway.IsAuthenticated = true;
        gateway.OnGetPaymentsAsync = (_, _) => throw new ApiClientException("Database timeout", statusCode: 500);
        var failed = await controller.LoadPaymentsAsync(new CustomerPaymentsQuery());
        Assert.False(failed.Succeeded);
        Assert.True(controller.HasLoadError);
        Assert.Equal("Unable to load payments.", controller.BuildPaginationState(false).SummaryText);
    }

    [Fact]
    public void EvaluateActionStateAndReversalEligibility_EnforceAdminOnlyVoidRefund()
    {
        var completed = MakePayment(1, CustomerPaymentStatuses.Completed);
        var voided = MakePayment(2, CustomerPaymentStatuses.Voided);

        var agentController = new PaymentsController(new FakePaymentsApiGateway { IsAdmin = false });
        var agentState = agentController.EvaluateActionState(completed, isLoading: false, isDateFilterChecked: true);
        Assert.True(agentState.CanRecordPayment);
        Assert.True(agentState.CanViewDetails);
        Assert.True(agentState.CanDatePickers);
        Assert.False(agentState.CanVoid);
        Assert.False(agentState.CanRefund);
        Assert.False(agentController.IsReversalEligible(completed, isVoid: true, out _));

        var adminController = new PaymentsController(new FakePaymentsApiGateway { IsAdmin = true });
        var adminCompleted = adminController.EvaluateActionState(completed, isLoading: false, isDateFilterChecked: false);
        Assert.True(adminCompleted.CanVoid);
        Assert.True(adminCompleted.CanRefund);
        Assert.False(adminCompleted.CanDatePickers);

        var adminVoided = adminController.EvaluateActionState(voided, isLoading: false, isDateFilterChecked: false);
        Assert.False(adminVoided.CanVoid);
        Assert.False(adminVoided.CanRefund);
    }

    [Fact]
    public async Task VoidAndRefundPayment_RequireAdminCompletedStatusAndNonEmptyReason()
    {
        var controller = new PaymentsController(new FakePaymentsApiGateway { IsAdmin = true });
        var completed = MakePayment(10, CustomerPaymentStatuses.Completed);

        await Assert.ThrowsAsync<ArgumentException>(() => controller.VoidPaymentAsync(completed, "   "));
        await Assert.ThrowsAsync<ArgumentException>(() => controller.RefundPaymentAsync(completed, ""));

        var voided = await controller.VoidPaymentAsync(completed, "  Duplicate entry ");
        Assert.Equal(CustomerPaymentStatuses.Voided, voided.Status);

        var nonAdminController = new PaymentsController(new FakePaymentsApiGateway { IsAdmin = false });
        await Assert.ThrowsAsync<InvalidOperationException>(() => nonAdminController.RefundPaymentAsync(completed, "Overpaid"));
    }

    [Fact]
    public async Task LoadRecordPaymentLookups_FiltersToActiveBuyerCustomersWithWonOpportunities()
    {
        var gateway = new FakePaymentsApiGateway
        {
            OnGetCustomersAsync = (q, _) => Task.FromResult(new PaginatedCustomersDto
            {
                Items =
                [
                    new CustomerDto { CustomerId = 1, CustomerCode = "CUS-001", LeadId = 100 },
                    new CustomerDto { CustomerId = 2, CustomerCode = "CUS-002", LeadId = 200 },
                ],
                Page = 1,
                PageSize = 100,
                TotalCount = 2,
                TotalPages = 1,
            }),
            OnGetSalesOpportunitiesAsync = (_, _) => Task.FromResult(new List<SalesOpportunityDto>
            {
                new() { SalesOpportunityId = 11, OpportunityCode = "OPP-011", LeadId = 100, Stage = SalesOpportunityStages.Won, IsActive = true },
                new() { SalesOpportunityId = 12, OpportunityCode = "OPP-012", LeadId = 300, Stage = SalesOpportunityStages.Won, IsActive = true },
            }),
        };
        var controller = new PaymentsController(gateway);

        var lookups = await controller.LoadRecordPaymentLookupsAsync();

        Assert.Single(lookups.EligibleCustomers);
        Assert.Equal(1, lookups.EligibleCustomers[0].CustomerId);
        Assert.Single(lookups.EligibleOpportunities);
        Assert.Equal(11, lookups.EligibleOpportunities[0].SalesOpportunityId);
        Assert.Equal(2, lookups.AllWonOpportunities.Count);
    }

    [Fact]
    public async Task RecordPayment_RequiresAuthentication()
    {
        var controller = new PaymentsController(new FakePaymentsApiGateway { IsAuthenticated = false });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.RecordPaymentAsync(new RecordCustomerPaymentDto { CustomerId = 1, Amount = 1000m }));
    }
}
