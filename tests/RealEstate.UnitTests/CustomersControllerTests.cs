using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomersControllerTests
{
    private sealed class FakeCustomersApiGateway : ICustomersApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "ag-1",
            FirstName = "Sam",
            LastName = "Lim",
            Email = "sam@crm.test",
            Role = AppRoles.Agent,
        };
        public AuthenticatedCompanyDto? Company { get; set; } = new()
        {
            CompanyId = 1,
            CompanyName = "TenantCRM_A",
        };
        public int? ActiveCompanyDatabaseId { get; set; } = 1;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 1, CompanyName = "TenantCRM_A" },
        ];

        public Func<CustomerQuery?, CancellationToken, Task<PaginatedCustomersDto>>? OnGetCustomersAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerDto>>? OnGetCustomerAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerPaymentHistoryDto>>? OnGetCustomerPaymentsAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }

        public Task<PaginatedCustomersDto> GetCustomersAsync(
            CustomerQuery? query,
            CancellationToken cancellationToken) =>
            OnGetCustomersAsync is not null
                ? OnGetCustomersAsync(query, cancellationToken)
                : Task.FromResult(new PaginatedCustomersDto());

        public Task<CustomerDto> GetCustomerAsync(
            int customerId,
            CancellationToken cancellationToken) =>
            OnGetCustomerAsync is not null
                ? OnGetCustomerAsync(customerId, cancellationToken)
                : Task.FromResult(new CustomerDto { CustomerId = customerId, CustomerCode = $"CUST-{customerId:000}" });

        public Task<CustomerPaymentHistoryDto> GetCustomerPaymentsAsync(
            int customerId,
            CancellationToken cancellationToken) =>
            OnGetCustomerPaymentsAsync is not null
                ? OnGetCustomerPaymentsAsync(customerId, cancellationToken)
                : Task.FromResult(new CustomerPaymentHistoryDto());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
            bool includeInactive,
            string? search,
            CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());

        public PaymentsController CreatePaymentsController() =>
            throw new NotSupportedException("Payment dialog creation is not exercised in CustomersController unit tests.");

        public CustomerDocumentsController CreateCustomerDocumentsController() =>
            throw new NotSupportedException("Document dialog creation is not exercised in CustomersController unit tests.");

        public LoyaltyController CreateLoyaltyController() =>
            throw new NotSupportedException("Loyalty dialog creation is not exercised in CustomersController unit tests.");
    }

    private static CustomerDto MakeCustomer(int id, int leadId = 10, bool leadIsActive = true) =>
        new()
        {
            CustomerId = id,
            CustomerCode = $"CUST-{id:000}",
            CustomerType = LeadTypes.Buyer,
            FirstName = "Jamie",
            LastName = "Rivera",
            Status = CustomerStatuses.Active,
            LeadId = leadId,
            LeadCode = $"LEAD-{leadId:000}",
            LeadStatus = LeadStatuses.Qualified,
            LeadIsActive = leadIsActive,
            AssignedAgentUserId = "ag-1",
        };

    [Fact]
    public void BuildHeaderSubtitleAndActionState_ReflectRoleAndLeadState()
    {
        var adminController = new CustomersController(new FakeCustomersApiGateway { IsAdmin = true });
        var agentController = new CustomersController(new FakeCustomersApiGateway { IsAdmin = false });

        Assert.Equal("TenantCRM_A • TenantCRM_A — Company-wide converted customer directory", adminController.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_A • TenantCRM_A — Customers converted from your assigned Qualified leads", agentController.BuildHeaderSubtitle());

        var noneState = adminController.EvaluateActionState(null, isLoading: false);
        Assert.False(noneState.CanViewDetails);
        Assert.False(noneState.CanViewLead);

        var archivedLeadState = agentController.EvaluateActionState(MakeCustomer(1, 10, leadIsActive: false), isLoading: false);
        Assert.True(archivedLeadState.CanViewDetails);
        Assert.False(archivedLeadState.CanViewLead);
        Assert.Contains("archived", archivedLeadState.ActionHint, StringComparison.OrdinalIgnoreCase);

        var activeLeadState = agentController.EvaluateActionState(MakeCustomer(2, 11, leadIsActive: true), isLoading: false);
        Assert.True(activeLeadState.CanViewDetails);
        Assert.True(activeLeadState.CanViewLead);
    }

    [Fact]
    public async Task LoadAgentDirectoryAsync_PopulatesLookupAndFilterOptions()
    {
        bool? capturedIncludeInactive = null;
        var gateway = new FakeCustomersApiGateway
        {
            IsAdmin = true,
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Sam", LastName = "Lim", FullName = "Sam Lim", Email = "sam@crm.test", IsActive = true },
                    new() { Id = "ag-2", FirstName = "Former", LastName = "Rep", FullName = "Former Rep", Email = "former@crm.test", IsActive = false },
                });
            },
        };

        var controller = new CustomersController(gateway);
        var result = await controller.LoadAgentDirectoryAsync();

        Assert.True(result.Succeeded);
        Assert.True(capturedIncludeInactive);
        Assert.Equal(2, controller.AgentLookup.Count);

        var options = controller.GetAgentFilterOptions();
        Assert.Equal(3, options.Count);
        Assert.Equal("All Agents", options[0].Label);
        Assert.EndsWith("(Inactive)", options[2].Label);
        Assert.EndsWith("(You)", controller.ResolveAgentDisplay("ag-1"));
    }

    [Fact]
    public async Task LoadCustomersAsync_ClampsOutOfRangePageForwardsQueryAndCachesItems()
    {
        var capturedPages = new List<int>();
        CustomerQuery? lastQuery = null;

        var gateway = new FakeCustomersApiGateway
        {
            IsAdmin = false,
            OnGetCustomersAsync = (query, _) =>
            {
                lastQuery = query;
                capturedPages.Add(query!.Page);
                if (query.Page == 5)
                {
                    return Task.FromResult(new PaginatedCustomersDto
                    {
                        Page = 5,
                        PageSize = 25,
                        TotalCount = 30,
                        TotalPages = 2,
                        Items = [],
                    });
                }

                return Task.FromResult(new PaginatedCustomersDto
                {
                    Page = 2,
                    PageSize = 25,
                    TotalCount = 30,
                    TotalPages = 2,
                    Items = [MakeCustomer(7)],
                });
            },
        };

        var controller = new CustomersController(gateway);
        var result = await controller.LoadCustomersAsync(new CustomerQuery
        {
            Search = "  rivera  ",
            CustomerType = LeadTypes.Buyer,
            Status = CustomerStatuses.Active,
            AssignedAgentUserId = "ag-1",
            Page = 5,
            PageSize = 25,
        });

        Assert.True(result.Succeeded);
        Assert.Equal([5, 2], capturedPages);
        Assert.Equal(2, controller.CurrentPage);
        Assert.NotNull(lastQuery);
        Assert.Equal("rivera", lastQuery!.Search);
        Assert.Null(lastQuery.AssignedAgentUserId);
        Assert.Single(controller.PageItems);

        var updated = MakeCustomer(7);
        updated.LastName = "Rivera-Updated";
        Assert.True(controller.TryUpdateCachedCustomer(updated));
        Assert.Equal("Jamie Rivera-Updated", controller.PageItems[0].FullName);
    }

    [Fact]
    public async Task LoadCustomersAsync_HandlesSessionMissingDbAndErrors()
    {
        var expiredResult = await new CustomersController(new FakeCustomersApiGateway { IsAuthenticated = false })
            .LoadCustomersAsync(new CustomerQuery());
        Assert.True(expiredResult.SessionExpired);

        var missingDbResult = await new CustomersController(new FakeCustomersApiGateway { ActiveCompanyDatabaseId = null })
            .LoadCustomersAsync(new CustomerQuery());
        Assert.True(missingDbResult.MissingActiveDatabase);

        var errController = new CustomersController(new FakeCustomersApiGateway
        {
            OnGetCustomersAsync = (_, _) => throw new ApiClientException("Customers offline", 503),
        });
        var errResult = await errController.LoadCustomersAsync(new CustomerQuery());
        Assert.False(errResult.Succeeded);
        Assert.True(errController.HasLoadError);
        Assert.Equal("Customers offline", errResult.ErrorMessage);
    }

    [Fact]
    public async Task LoadCustomerDetailsAsync_PreservesPartialSuccessWhenPaymentHistoryFails()
    {
        var gateway = new FakeCustomersApiGateway
        {
            OnGetCustomerAsync = (id, _) => Task.FromResult(MakeCustomer(id)),
            OnGetCustomerPaymentsAsync = (_, _) => throw new ApiClientException("Payments unavailable", 500),
        };

        var controller = new CustomersController(gateway);
        var detailResult = await controller.LoadCustomerDetailsAsync(42);

        Assert.True(detailResult.Succeeded);
        Assert.NotNull(detailResult.Customer);
        Assert.Equal(42, detailResult.Customer!.CustomerId);
        Assert.Null(detailResult.PaymentHistory);
        Assert.Equal("Payments unavailable", detailResult.PaymentsLoadError);
    }
}
