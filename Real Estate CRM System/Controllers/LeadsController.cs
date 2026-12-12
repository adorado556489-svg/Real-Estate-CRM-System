using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record LeadAgentFilterOption(string DisplayLabel, string? FilterKey, bool UnassignedOnly = false)
{
    public override string ToString() => DisplayLabel;
}

public sealed record LeadActionState(
    bool CanRefresh,
    bool CanRetry,
    bool CanFilter,
    bool CanViewDetails,
    bool CanViewCustomer,
    bool CanAdd,
    bool CanAssign,
    bool CanConvert,
    bool CanEdit,
    bool CanArchive);

public sealed record LeadChildActionState(
    bool TabMatchesLead,
    bool CanRefresh,
    bool CanRetry,
    bool CanViewDetails,
    bool CanAdd,
    bool CanEdit,
    bool CanDelete,
    bool ShowSubmissionActions,
    bool CanAcceptSubmission,
    bool CanRejectSubmission,
    string ActionHint);

public sealed record LeadsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<LeadDto> Leads,
    IReadOnlyList<AgentDirectoryItemDto> Agents,
    IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup,
    IReadOnlyList<PropertyDto> Properties,
    IReadOnlyDictionary<int, PropertyDto> PropertyLookup,
    string? ErrorMessage);

public sealed record LeadChildrenLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    int LeadId,
    IReadOnlyList<BuyerInquiryDto> Inquiries,
    IReadOnlyList<PropertySubmissionDto> Submissions,
    IReadOnlyList<CustomerInteractionDto> Interactions,
    string? ErrorMessage);

public sealed record LeadOperationResult<T>(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    T? Data,
    string? SuccessMessage,
    string? ErrorMessage);

public sealed record LeadActionResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    string? SuccessMessage,
    string? ErrorMessage);

internal interface ILeadsApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken);
    Task<LeadDto> GetLeadAsync(int leadId, CancellationToken cancellationToken);
    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);
    Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken cancellationToken);
    Task<LeadDto> CreateLeadAsync(SaveLeadDto request, CancellationToken cancellationToken);
    Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto request, CancellationToken cancellationToken);
    Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken cancellationToken);
    Task<CustomerDto> ConvertLeadToCustomerAsync(int leadId, CancellationToken cancellationToken);
    Task<LeadDto> ArchiveLeadAsync(int leadId, CancellationToken cancellationToken);
    Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken);
    Task<CustomerDto> GetCustomerByLeadAsync(int leadId, CancellationToken cancellationToken);
    Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken cancellationToken);
    Task<LeadDto> UpdateLeadReferralAsync(int leadId, UpdateLeadReferralDto request, CancellationToken cancellationToken);

    Task<List<BuyerInquiryDto>> GetInquiriesAsync(int leadId, CancellationToken cancellationToken);
    Task<BuyerInquiryDto> GetInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken);
    Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto request, CancellationToken cancellationToken);
    Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto request, CancellationToken cancellationToken);
    Task DeleteInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken);

    Task<List<PropertySubmissionDto>> GetSubmissionsAsync(int leadId, CancellationToken cancellationToken);
    Task<PropertySubmissionDto> GetSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken);
    Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto request, CancellationToken cancellationToken);
    Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto request, CancellationToken cancellationToken);
    Task<PropertySubmissionDto> UpdateSubmissionStatusAsync(int leadId, int submissionId, string status, CancellationToken cancellationToken);
    Task DeleteSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken);

    Task<List<CustomerInteractionDto>> GetInteractionsAsync(int leadId, CancellationToken cancellationToken);
    Task<CustomerInteractionDto> GetInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken);
    Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto request, CancellationToken cancellationToken);
    Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto request, CancellationToken cancellationToken);
    Task DeleteInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Leads loading, filtering, status/assignment/conversion/archive workflows,
/// child record coordination (Buyer Inquiries, Property Submissions, Customer Interactions), and presentation state.
/// </summary>
public sealed class LeadsController
{
    private sealed class CrmApiClientLeadsGateway : ILeadsApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientLeadsGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAdmin => _api.Session.IsAdmin;
        public bool IsAgent => _api.Session.IsAgent;
        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public AuthenticatedUserDto? CurrentUser => _api.Session.User;
        public AuthenticatedCompanyDto? Company => _api.Session.Company;
        public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
            _api.GetLeadsAsync(cancellationToken);

        public Task<LeadDto> GetLeadAsync(int leadId, CancellationToken cancellationToken) =>
            _api.GetLeadAsync(leadId, cancellationToken);

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);

        public Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken cancellationToken) =>
            _api.GetPropertiesAsync(listingStatus, propertyType, cancellationToken);

        public Task<LeadDto> CreateLeadAsync(SaveLeadDto request, CancellationToken cancellationToken) =>
            _api.CreateLeadAsync(request, cancellationToken);

        public Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto request, CancellationToken cancellationToken) =>
            _api.UpdateLeadAsync(leadId, request, cancellationToken);

        public Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken cancellationToken) =>
            _api.AssignLeadAsync(leadId, assignedAgentUserId, cancellationToken);

        public Task<CustomerDto> ConvertLeadToCustomerAsync(int leadId, CancellationToken cancellationToken) =>
            _api.ConvertLeadToCustomerAsync(leadId, cancellationToken);

        public Task<LeadDto> ArchiveLeadAsync(int leadId, CancellationToken cancellationToken) =>
            _api.ArchiveLeadAsync(leadId, cancellationToken);

        public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken) =>
            _api.RestoreLeadAsync(leadId, cancellationToken);

        public Task<CustomerDto> GetCustomerByLeadAsync(int leadId, CancellationToken cancellationToken) =>
            _api.GetCustomerByLeadAsync(leadId, cancellationToken);

        public Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken cancellationToken) =>
            _api.GetCustomersAsync(query, cancellationToken);

        public Task<LeadDto> UpdateLeadReferralAsync(int leadId, UpdateLeadReferralDto request, CancellationToken cancellationToken) =>
            _api.UpdateLeadReferralAsync(leadId, request, cancellationToken);

        public Task<List<BuyerInquiryDto>> GetInquiriesAsync(int leadId, CancellationToken cancellationToken) =>
            _api.GetInquiriesAsync(leadId, cancellationToken);

        public Task<BuyerInquiryDto> GetInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken) =>
            _api.GetInquiryAsync(leadId, inquiryId, cancellationToken);

        public Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto request, CancellationToken cancellationToken) =>
            _api.CreateInquiryAsync(leadId, request, cancellationToken);

        public Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto request, CancellationToken cancellationToken) =>
            _api.UpdateInquiryAsync(leadId, inquiryId, request, cancellationToken);

        public Task DeleteInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken) =>
            _api.DeleteInquiryAsync(leadId, inquiryId, cancellationToken);

        public Task<List<PropertySubmissionDto>> GetSubmissionsAsync(int leadId, CancellationToken cancellationToken) =>
            _api.GetSubmissionsAsync(leadId, cancellationToken);

        public Task<PropertySubmissionDto> GetSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken) =>
            _api.GetSubmissionAsync(leadId, submissionId, cancellationToken);

        public Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto request, CancellationToken cancellationToken) =>
            _api.CreateSubmissionAsync(leadId, request, cancellationToken);

        public Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto request, CancellationToken cancellationToken) =>
            _api.UpdateSubmissionAsync(leadId, submissionId, request, cancellationToken);

        public Task<PropertySubmissionDto> UpdateSubmissionStatusAsync(int leadId, int submissionId, string status, CancellationToken cancellationToken) =>
            _api.UpdateSubmissionStatusAsync(leadId, submissionId, status, cancellationToken);

        public Task DeleteSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken) =>
            _api.DeleteSubmissionAsync(leadId, submissionId, cancellationToken);

        public Task<List<CustomerInteractionDto>> GetInteractionsAsync(int leadId, CancellationToken cancellationToken) =>
            _api.GetInteractionsAsync(leadId, cancellationToken);

        public Task<CustomerInteractionDto> GetInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken) =>
            _api.GetInteractionAsync(leadId, interactionId, cancellationToken);

        public Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto request, CancellationToken cancellationToken) =>
            _api.CreateInteractionAsync(leadId, request, cancellationToken);

        public Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto request, CancellationToken cancellationToken) =>
            _api.UpdateInteractionAsync(leadId, interactionId, request, cancellationToken);

        public Task DeleteInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken) =>
            _api.DeleteInteractionAsync(leadId, interactionId, cancellationToken);
    }

    private readonly ILeadsApiGateway _gateway;
    private List<LeadDto> _allLeads = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);
    private List<PropertyDto> _properties = [];
    private Dictionary<int, PropertyDto> _propertyLookup = [];

    private List<BuyerInquiryDto> _inquiries = [];
    private List<PropertySubmissionDto> _submissions = [];
    private List<CustomerInteractionDto> _interactions = [];

    public LeadsController(CrmApiClient api)
        : this(new CrmApiClientLeadsGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal LeadsController(ILeadsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;
    public bool IsAgent => _gateway.IsAgent;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public IReadOnlyList<LeadDto> AllLeads => _allLeads;
    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;
    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;
    public IReadOnlyList<PropertyDto> Properties => _properties;
    public IReadOnlyDictionary<int, PropertyDto> PropertyLookup => _propertyLookup;

    public IReadOnlyList<BuyerInquiryDto> Inquiries => _inquiries;
    public IReadOnlyList<PropertySubmissionDto> Submissions => _submissions;
    public IReadOnlyList<CustomerInteractionDto> Interactions => _interactions;

    public int? LoadedChildLeadId { get; private set; }
    public bool HasMasterLoadError { get; private set; }
    public bool HasChildLoadError { get; private set; }

    public string BuildHeaderSubtitle()
    {
        var company = _gateway.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _gateway.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _gateway.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;

        string dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : dbId.HasValue
                ? $"Database {dbId.Value}"
                : "Tenant Database";

        string scope = IsAdmin
            ? "Company leads overview & agent assignment"
            : "Your assigned leads & client records";

        return $"{companyText} • {dbText} — {scope}";
    }

    public static string FormatAgentNameAndEmail(AgentDirectoryItemDto agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        return string.IsNullOrWhiteSpace(agent.FullName)
            ? agent.Email
            : string.IsNullOrWhiteSpace(agent.Email)
                ? agent.FullName
                : $"{agent.FullName} ({agent.Email})";
    }

    public string ResolveAgentDisplay(
        string? agentUserId,
        string unassignedText = "Unassigned",
        string fallbackText = "Assigned Agent")
    {
        if (string.IsNullOrWhiteSpace(agentUserId))
        {
            return unassignedText;
        }

        string trimmedId = agentUserId.Trim();
        var currentUser = _gateway.CurrentUser;
        if (_agentLookup.TryGetValue(trimmedId, out var agent))
        {
            string baseLabel = FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                baseLabel = $"{baseLabel} (Inactive)";
            }

            if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
            {
                return $"{baseLabel} (You)";
            }

            return baseLabel;
        }

        if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(currentUser.FullName)
                ? "You"
                : $"{currentUser.FullName} (You)";
        }

        return fallbackText;
    }

    public string ResolvePropertyDisplay(int? propertyId)
    {
        if (propertyId is not int pid)
        {
            return "—";
        }

        return _propertyLookup.TryGetValue(pid, out var prop)
            ? $"{prop.PropertyCode} ({prop.PropertyName})"
            : $"Property #{pid}";
    }

    public IReadOnlyList<LeadAgentFilterOption> BuildAgentFilterOptions()
    {
        var options = new List<LeadAgentFilterOption>
        {
            new("All Agents", null, UnassignedOnly: false),
            new("Unassigned", null, UnassignedOnly: true),
        };

        foreach (var agent in _agents)
        {
            string label = FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                label = $"{label} (Inactive)";
            }

            options.Add(new LeadAgentFilterOption(label, agent.Id, UnassignedOnly: false));
        }

        return options;
    }

    public IReadOnlyList<LeadDto> FilterLeads(
        string? searchText,
        string? typeFilter,
        string? statusFilter,
        LeadAgentFilterOption? agentFilter)
    {
        string query = (searchText ?? string.Empty).Trim();
        string effectiveType = string.IsNullOrWhiteSpace(typeFilter) ? "All Types" : typeFilter;
        string effectiveStatus = string.IsNullOrWhiteSpace(statusFilter) ? "All Statuses" : statusFilter;

        IEnumerable<LeadDto> filtered = _allLeads;
        if (!string.Equals(effectiveType, "All Types", StringComparison.Ordinal))
        {
            filtered = filtered.Where(l => string.Equals(l.LeadType, effectiveType, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(effectiveStatus, "All Statuses", StringComparison.Ordinal))
        {
            filtered = filtered.Where(l => string.Equals(l.Status, effectiveStatus, StringComparison.OrdinalIgnoreCase));
        }

        if (agentFilter is not null)
        {
            if (agentFilter.UnassignedOnly)
            {
                filtered = filtered.Where(l => string.IsNullOrWhiteSpace(l.AssignedAgentUserId));
            }
            else if (!string.IsNullOrWhiteSpace(agentFilter.FilterKey))
            {
                filtered = filtered.Where(l => string.Equals(l.AssignedAgentUserId, agentFilter.FilterKey, StringComparison.Ordinal));
            }
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(l =>
                l.LeadCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                l.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                InputValidation.FormatFullName(l.FirstName, null, l.LastName)
                    .Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (l.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.PhoneNumber?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.Source?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.CustomerCode?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                ResolveAgentDisplay(l.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.ToList();
    }

    public string BuildMasterFooterMessage(int visibleCount, bool isLoading)
    {
        if (isLoading)
        {
            return "Loading leads from API...";
        }

        if (HasMasterLoadError)
        {
            return "Unable to load leads.";
        }

        if (_allLeads.Count == visibleCount)
        {
            return $"Showing {visibleCount} active lead(s).";
        }

        return $"Showing {visibleCount} of {_allLeads.Count} active lead(s).";
    }

    public string BuildMasterEmptyStateMessage(bool isLoading)
    {
        if (isLoading)
        {
            return "Loading leads...";
        }

        if (HasMasterLoadError)
        {
            return "Unable to load leads. Use Retry above to try again.";
        }

        if (_allLeads.Count == 0)
        {
            return IsAgent
                ? "No active leads are currently assigned to you. Click 'Add Lead' to create one."
                : "No active leads exist in this tenant database.";
        }

        return "No active leads match your current search or filter criteria.";
    }

    public bool CanConvertLead(LeadDto? lead, out string? reason)
    {
        if (!IsAgent)
        {
            reason = "Only Agents can convert leads to customers.";
            return false;
        }

        if (lead is null || lead.LeadId <= 0 || !lead.IsActive)
        {
            reason = "Archived or invalid leads cannot be converted to customers.";
            return false;
        }

        if (lead.IsConverted)
        {
            reason = $"Lead '{lead.LeadCode}' has already been converted to a Customer record.";
            return false;
        }

        if (!string.Equals(lead.Status, LeadStatuses.Qualified, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"Only Qualified leads can be converted. Current status: '{lead.Status}'.";
            return false;
        }

        if (!LeadTypes.IsBuyer(lead.LeadType) && !LeadTypes.IsSeller(lead.LeadType))
        {
            reason = "Lead type must be Buyer or Seller to convert.";
            return false;
        }

        string? currentUserId = _gateway.CurrentUser?.Id;
        if (string.IsNullOrWhiteSpace(currentUserId) ||
            !string.Equals(lead.AssignedAgentUserId, currentUserId, StringComparison.Ordinal))
        {
            reason = "You can only convert leads currently assigned to your Agent account.";
            return false;
        }

        reason = null;
        return true;
    }

    public LeadActionState EvaluateLeadActionState(LeadDto? selected, bool isBusy)
    {
        bool hasLead = selected is not null;
        bool canConvert = selected is not null && CanConvertLead(selected, out _);

        return new LeadActionState(
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanFilter: !isBusy,
            CanViewDetails: !isBusy && hasLead,
            CanViewCustomer: !isBusy && selected is { IsConverted: true },
            CanAdd: !isBusy && IsAgent,
            CanAssign: !isBusy && hasLead && IsAdmin,
            CanConvert: !isBusy && canConvert,
            CanEdit: !isBusy && hasLead && IsAgent,
            CanArchive: !isBusy && hasLead && IsAgent && !selected!.IsConverted);
    }

    public static int ResolvePreferredChildTab(LeadDto lead, int currentTab)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (LeadTypes.IsSeller(lead.LeadType) && currentTab == 0)
        {
            return 1;
        }

        if (LeadTypes.IsBuyer(lead.LeadType) && currentTab == 1)
        {
            return 0;
        }

        return currentTab;
    }

    public (string InquiriesLabel, string SubmissionsLabel, string InteractionsLabel) BuildTabLabels(LeadDto? selectedLead)
    {
        if (selectedLead is null || HasChildLoadError)
        {
            return ("Buyer Inquiries", "Property Submissions", "Customer Interactions");
        }

        string inq = LeadTypes.IsBuyer(selectedLead.LeadType)
            ? $"Buyer Inquiries ({_inquiries.Count})"
            : "Buyer Inquiries (—)";
        string sub = LeadTypes.IsSeller(selectedLead.LeadType)
            ? $"Submissions ({_submissions.Count})"
            : "Submissions (—)";
        string inter = $"Interactions ({_interactions.Count})";

        return (inq, sub, inter);
    }

    public LeadChildActionState EvaluateChildActionState(
        LeadDto? lead,
        int activeTab,
        object? selectedItem,
        bool isBusy)
    {
        bool hasLead = lead is not null;
        bool hasSelection = selectedItem is not null;
        bool tabMatchesLead = IsTabApplicableToLead(lead, activeTab);

        bool canWriteLead = IsAgent &&
            lead is not null &&
            LoadedChildLeadId == lead.LeadId &&
            tabMatchesLead &&
            !LeadStatuses.IsClosedOrLost(lead.Status) &&
            !HasChildLoadError &&
            !isBusy;

        bool submissionEditable = activeTab != 1 ||
            (selectedItem is PropertySubmissionDto sub && PropertySubmissionStatuses.IsPending(sub.Status));

        bool isPendingSubmission = activeTab == 1 &&
            selectedItem is PropertySubmissionDto pendingSub &&
            PropertySubmissionStatuses.IsPending(pendingSub.Status);

        return new LeadChildActionState(
            TabMatchesLead: tabMatchesLead,
            CanRefresh: hasLead && !isBusy,
            CanRetry: hasLead && !isBusy,
            CanViewDetails: !isBusy && tabMatchesLead && hasSelection,
            CanAdd: canWriteLead,
            CanEdit: canWriteLead && hasSelection && submissionEditable,
            CanDelete: canWriteLead && hasSelection && submissionEditable,
            ShowSubmissionActions: IsAgent && activeTab == 1 && tabMatchesLead,
            CanAcceptSubmission: canWriteLead && isPendingSubmission,
            CanRejectSubmission: canWriteLead && isPendingSubmission,
            ActionHint: BuildChildActionHint(lead, activeTab, tabMatchesLead, selectedItem));
    }

    public static bool IsTabApplicableToLead(LeadDto? lead, int activeTab) =>
        lead is not null &&
        ((activeTab == 0 && LeadTypes.IsBuyer(lead.LeadType)) ||
         (activeTab == 1 && LeadTypes.IsSeller(lead.LeadType)) ||
         activeTab == 2 ||
         activeTab == 3);

    public string BuildEmptyChildMessage(LeadDto lead, int activeTab)
    {
        ArgumentNullException.ThrowIfNull(lead);

        bool closedOrLost = LeadStatuses.IsClosedOrLost(lead.Status);
        string moduleName = activeTab switch
        {
            0 => "buyer inquiries",
            1 => "property submissions",
            _ => "customer interactions",
        };

        if (IsAdmin)
        {
            return $"No {moduleName} recorded for '{lead.FullName}'.";
        }

        if (closedOrLost)
        {
            return $"No {moduleName} recorded. This lead has status '{lead.Status}', so new child records cannot be added.";
        }

        return $"No {moduleName} recorded yet for '{lead.FullName}'. Use the Add button above to record one.";
    }

    public string? BuildChildNoticeMessage(
        LeadDto? lead,
        int activeTab,
        bool isLoadingChildren,
        int visibleRowCount)
    {
        if (lead is null)
        {
            return "Select an active lead in the directory above to inspect its child records.";
        }

        if (!IsTabApplicableToLead(lead, activeTab))
        {
            return activeTab == 0
                ? $"'{lead.FullName}' is a Seller lead. Buyer Inquiries apply only to Buyer leads — switch to Property Submissions or Customer Interactions."
                : $"'{lead.FullName}' is a Buyer lead. Property Submissions apply only to Seller leads — switch to Buyer Inquiries or Customer Interactions.";
        }

        if (isLoadingChildren)
        {
            return "Loading child records...";
        }

        if (HasChildLoadError)
        {
            return "Unable to load child records for this lead. Use Retry above to try again.";
        }

        return visibleRowCount == 0
            ? BuildEmptyChildMessage(lead, activeTab)
            : null;
    }

    public string BuildChildActionHint(LeadDto? lead, int activeTab, bool tabMatchesLead, object? selectedItem)
    {
        if (lead is null)
        {
            return "Select an active lead above to inspect buyer inquiries, property submissions, or customer interactions.";
        }

        if (!IsAgent)
        {
            return "Administrator view is read-only for lead child records. Double-click any row or click View Details to inspect.";
        }

        if (!tabMatchesLead)
        {
            return LeadTypes.IsBuyer(lead.LeadType)
                ? "Property Submissions apply to Seller leads only. Switch to Buyer Inquiries or Customer Interactions."
                : "Buyer Inquiries apply to Buyer leads only. Switch to Property Submissions or Customer Interactions.";
        }

        if (LeadStatuses.IsClosedOrLost(lead.Status))
        {
            return $"Lead status is '{lead.Status}'. Child records are read-only while the lead is Closed or Lost.";
        }

        if (activeTab == 1 && selectedItem is PropertySubmissionDto sub)
        {
            if (PropertySubmissionStatuses.IsPending(sub.Status))
            {
                return $"'{sub.PropertyName}' is Pending — edit, delete, or finalize as Accepted or Rejected.";
            }

            return $"'{sub.PropertyName}' has terminal status '{sub.Status}' and cannot be edited, re-statused, or deleted.";
        }

        return activeTab switch
        {
            0 => "Manage buyer property preferences and budget inquiries. Double-click any row for details.",
            1 => "Submissions start Pending. Accepted or Rejected submissions become terminal and read-only.",
            _ => "Record calls, emails, meetings, site visits, or messages. Recorded-by attribution is immutable.",
        };
    }

    public void ClearChildState()
    {
        LoadedChildLeadId = null;
        HasChildLoadError = false;
        _inquiries = [];
        _submissions = [];
        _interactions = [];
    }

    public bool ReplaceCachedLead(LeadDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _allLeads.FindIndex(l => l.LeadId == updated.LeadId);
        if (idx < 0)
        {
            return false;
        }

        _allLeads[idx] = updated;
        return true;
    }

    public bool ReplaceCachedInquiry(BuyerInquiryDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _inquiries.FindIndex(x => x.BuyerInquiryId == updated.BuyerInquiryId);
        if (idx < 0)
        {
            return false;
        }

        _inquiries[idx] = updated;
        return true;
    }

    public bool ReplaceCachedSubmission(PropertySubmissionDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _submissions.FindIndex(x => x.PropertySubmissionId == updated.PropertySubmissionId);
        if (idx < 0)
        {
            return false;
        }

        _submissions[idx] = updated;
        return true;
    }

    public bool ReplaceCachedInteraction(CustomerInteractionDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _interactions.FindIndex(x => x.CustomerInteractionId == updated.CustomerInteractionId);
        if (idx < 0)
        {
            return false;
        }

        _interactions[idx] = updated;
        return true;
    }

    public async Task<LeadsLoadResult> LoadLeadsAsync(CancellationToken cancellationToken = default)
    {
        HasMasterLoadError = false;

        try
        {
            var leadsTask = _gateway.GetLeadsAsync(cancellationToken);
            var agentsTask = TryLoadAgentsSafeAsync(cancellationToken);
            var propsTask = TryLoadPropertiesSafeAsync(cancellationToken);

            await Task.WhenAll(leadsTask, agentsTask, propsTask);

            _allLeads = leadsTask.Result ?? [];

            if (agentsTask.Result is { } loadedAgents)
            {
                _agents = loadedAgents;
                _agentLookup = loadedAgents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            if (propsTask.Result is { } loadedProperties)
            {
                _properties = loadedProperties;
                _propertyLookup = loadedProperties
                    .GroupBy(p => p.PropertyId)
                    .ToDictionary(g => g.Key, g => g.First());
            }

            HasMasterLoadError = false;
            return new LeadsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Leads: _allLeads,
                Agents: _agents,
                AgentLookup: _agentLookup,
                Properties: _properties,
                PropertyLookup: _propertyLookup,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadsLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                Leads: _allLeads,
                Agents: _agents,
                AgentLookup: _agentLookup,
                Properties: _properties,
                PropertyLookup: _propertyLookup,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadsLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    Leads: _allLeads,
                    Agents: _agents,
                    AgentLookup: _agentLookup,
                    Properties: _properties,
                    PropertyLookup: _propertyLookup,
                    ErrorMessage: null);
            }

            _allLeads = [];
            HasMasterLoadError = true;
            return new LeadsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Leads: _allLeads,
                Agents: _agents,
                AgentLookup: _agentLookup,
                Properties: _properties,
                PropertyLookup: _propertyLookup,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            _allLeads = [];
            HasMasterLoadError = true;
            return new LeadsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Leads: _allLeads,
                Agents: _agents,
                AgentLookup: _agentLookup,
                Properties: _properties,
                PropertyLookup: _propertyLookup,
                ErrorMessage: $"Unexpected error while loading leads: {ex.Message}");
        }
    }

    public async Task<LeadChildrenLoadResult> LoadChildrenForLeadAsync(
        LeadDto lead,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lead);

        HasChildLoadError = false;

        try
        {
            var interactionsTask = _gateway.GetInteractionsAsync(lead.LeadId, cancellationToken);

            if (LeadTypes.IsBuyer(lead.LeadType))
            {
                var inquiriesTask = _gateway.GetInquiriesAsync(lead.LeadId, cancellationToken);
                await Task.WhenAll(inquiriesTask, interactionsTask);
                _inquiries = inquiriesTask.Result ?? [];
                _submissions = [];
            }
            else
            {
                var submissionsTask = _gateway.GetSubmissionsAsync(lead.LeadId, cancellationToken);
                await Task.WhenAll(submissionsTask, interactionsTask);
                _submissions = submissionsTask.Result ?? [];
                _inquiries = [];
            }

            _interactions = interactionsTask.Result ?? [];
            LoadedChildLeadId = lead.LeadId;
            HasChildLoadError = false;

            return new LeadChildrenLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                LeadId: lead.LeadId,
                Inquiries: _inquiries,
                Submissions: _submissions,
                Interactions: _interactions,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadChildrenLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                LeadId: lead.LeadId,
                Inquiries: _inquiries,
                Submissions: _submissions,
                Interactions: _interactions,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadChildrenLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    LeadId: lead.LeadId,
                    Inquiries: _inquiries,
                    Submissions: _submissions,
                    Interactions: _interactions,
                    ErrorMessage: null);
            }

            LoadedChildLeadId = lead.LeadId;
            HasChildLoadError = true;
            _inquiries = [];
            _submissions = [];
            _interactions = [];
            return new LeadChildrenLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                LeadId: lead.LeadId,
                Inquiries: _inquiries,
                Submissions: _submissions,
                Interactions: _interactions,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            LoadedChildLeadId = lead.LeadId;
            HasChildLoadError = true;
            _inquiries = [];
            _submissions = [];
            _interactions = [];
            return new LeadChildrenLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                LeadId: lead.LeadId,
                Inquiries: _inquiries,
                Submissions: _submissions,
                Interactions: _interactions,
                ErrorMessage: $"Unexpected error loading child records: {ex.Message}");
        }
    }

    public async Task<LeadDto> LoadLeadDetailsAsync(int leadId, CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetLeadAsync(leadId, cancellationToken);
        ReplaceCachedLead(fresh);
        return fresh;
    }

    public async Task<LeadOperationResult<CustomerDto>> LoadCustomerForLeadAsync(
        int leadId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var customer = await _gateway.GetCustomerByLeadAsync(leadId, cancellationToken);
            return new LeadOperationResult<CustomerDto>(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Data: customer,
                SuccessMessage: null,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadOperationResult<CustomerDto>(false, true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadOperationResult<CustomerDto>(false, false, true, null, null, null);
            }

            return new LeadOperationResult<CustomerDto>(false, false, false, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new LeadOperationResult<CustomerDto>(
                false, false, false, null, null, $"Unexpected error loading customer: {ex.Message}");
        }
    }

    public async Task<List<AgentDirectoryItemDto>> LoadEligibleActiveAgentsAsync(CancellationToken cancellationToken = default)
    {
        EnsureAdmin("Only Administrators can assign or reassign leads.");
        var agents = await _gateway.GetAgentsAsync(includeInactive: false, search: null, cancellationToken);
        return agents
            .Where(a => a.IsActive && !string.IsNullOrWhiteSpace(a.Id))
            .ToList();
    }

    public Task<LeadDto> CreateLeadAsync(SaveLeadDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or update leads.");
        return _gateway.CreateLeadAsync(request, cancellationToken);
    }

    public Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or update leads.");
        return _gateway.UpdateLeadAsync(leadId, request, cancellationToken);
    }

    public Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            throw new ArgumentException("Assigned agent user ID is required.", nameof(assignedAgentUserId));
        }

        EnsureAdmin("Only Administrators can assign or reassign leads.");
        return _gateway.AssignLeadAsync(leadId, assignedAgentUserId, cancellationToken);
    }

    public Task<CustomerDto> ConvertLeadAsync(LeadDto lead, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (!CanConvertLead(lead, out string? reason))
        {
            throw new InvalidOperationException(reason ?? "Lead cannot be converted to a customer.");
        }

        return _gateway.ConvertLeadToCustomerAsync(lead.LeadId, cancellationToken);
    }

    public async Task<LeadActionResult> ArchiveLeadAsync(LeadDto lead, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (!IsAgent)
        {
            return new LeadActionResult(false, false, false, null, "Only Agents can archive leads.");
        }

        if (lead.IsConverted)
        {
            return new LeadActionResult(false, false, false, null, "Converted leads cannot be archived.");
        }

        try
        {
            await _gateway.ArchiveLeadAsync(lead.LeadId, cancellationToken);
            return new LeadActionResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                SuccessMessage: $"Archived lead '{lead.LeadCode} — {lead.FullName}'.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadActionResult(false, true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadActionResult(false, false, true, null, null);
            }

            return new LeadActionResult(false, false, false, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new LeadActionResult(false, false, false, null, $"Unexpected error: {ex.Message}");
        }
    }

    public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can restore archived leads.");
        return _gateway.RestoreLeadAsync(leadId, cancellationToken);
    }

    public async Task<BuyerInquiryDto> LoadInquiryDetailsAsync(int leadId, int inquiryId, CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetInquiryAsync(leadId, inquiryId, cancellationToken);
        ReplaceCachedInquiry(fresh);
        return fresh;
    }

    public async Task<PropertySubmissionDto> LoadSubmissionDetailsAsync(int leadId, int submissionId, CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetSubmissionAsync(leadId, submissionId, cancellationToken);
        ReplaceCachedSubmission(fresh);
        return fresh;
    }

    public async Task<CustomerInteractionDto> LoadInteractionDetailsAsync(int leadId, int interactionId, CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetInteractionAsync(leadId, interactionId, cancellationToken);
        ReplaceCachedInteraction(fresh);
        return fresh;
    }

    public Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can record or update buyer inquiries.");
        return _gateway.CreateInquiryAsync(leadId, request, cancellationToken);
    }

    public Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can record or update buyer inquiries.");
        return _gateway.UpdateInquiryAsync(leadId, inquiryId, request, cancellationToken);
    }

    public Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or update property submissions.");
        return _gateway.CreateSubmissionAsync(leadId, request, cancellationToken);
    }

    public Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or update property submissions.");
        return _gateway.UpdateSubmissionAsync(leadId, submissionId, request, cancellationToken);
    }

    public Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can record or update customer interactions.");
        return _gateway.CreateInteractionAsync(leadId, request, cancellationToken);
    }

    public Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can record or update customer interactions.");
        return _gateway.UpdateInteractionAsync(leadId, interactionId, request, cancellationToken);
    }

    public async Task<LeadOperationResult<PropertySubmissionDto>> TransitionSubmissionStatusAsync(
        LeadDto lead,
        PropertySubmissionDto submission,
        string targetStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(submission);

        if (!ActionConfirmationPolicy.CanTransitionSellerSubmission(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(lead.Status),
                currentStatus: submission.Status,
                targetStatus: targetStatus,
                out string? blockedReason))
        {
            return new LeadOperationResult<PropertySubmissionDto>(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Data: null,
                SuccessMessage: null,
                ErrorMessage: blockedReason ?? "This seller submission cannot transition to the requested status.");
        }

        try
        {
            var updated = await _gateway.UpdateSubmissionStatusAsync(
                lead.LeadId,
                submission.PropertySubmissionId,
                targetStatus,
                cancellationToken);

            return new LeadOperationResult<PropertySubmissionDto>(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Data: updated,
                SuccessMessage: $"Marked '{updated.PropertyName}' as {updated.Status}.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadOperationResult<PropertySubmissionDto>(false, true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadOperationResult<PropertySubmissionDto>(false, false, true, null, null, null);
            }

            return new LeadOperationResult<PropertySubmissionDto>(false, false, false, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new LeadOperationResult<PropertySubmissionDto>(
                false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    public async Task<LeadActionResult> DeleteChildRecordAsync(
        LeadDto lead,
        object childItem,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(childItem);

        if (!ActionConfirmationPolicy.CanExecutePermanentDelete(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(lead.Status),
                requiresPendingStatus: childItem is PropertySubmissionDto,
                recordStatus: (childItem as PropertySubmissionDto)?.Status,
                out string? blockedReason))
        {
            return new LeadActionResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                SuccessMessage: null,
                ErrorMessage: blockedReason ?? "This record cannot be deleted.");
        }

        string label = childItem switch
        {
            BuyerInquiryDto inq => $"Buyer Inquiry #{inq.BuyerInquiryId}",
            PropertySubmissionDto sub => $"Pending Property Submission '{sub.PropertyName}'",
            CustomerInteractionDto ci => $"Customer Interaction #{ci.CustomerInteractionId} ({InteractionTypes.ToDisplayLabel(ci.InteractionType)})",
            _ => throw new ArgumentException("Unsupported child record type.", nameof(childItem)),
        };

        try
        {
            switch (childItem)
            {
                case BuyerInquiryDto inq:
                    await _gateway.DeleteInquiryAsync(lead.LeadId, inq.BuyerInquiryId, cancellationToken);
                    break;
                case PropertySubmissionDto sub:
                    await _gateway.DeleteSubmissionAsync(lead.LeadId, sub.PropertySubmissionId, cancellationToken);
                    break;
                case CustomerInteractionDto ci:
                    await _gateway.DeleteInteractionAsync(lead.LeadId, ci.CustomerInteractionId, cancellationToken);
                    break;
            }

            return new LeadActionResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                SuccessMessage: $"Deleted {label}.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadActionResult(false, true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadActionResult(false, false, true, null, null);
            }

            return new LeadActionResult(false, false, false, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new LeadActionResult(false, false, false, null, $"Unexpected error: {ex.Message}");
        }
    }

    private void EnsureAdmin(string message)
    {
        if (!IsAdmin)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void EnsureAgent(string message)
    {
        if (!IsAgent)
        {
            throw new InvalidOperationException(message);
        }
    }

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentsSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<PropertyDto>?> TryLoadPropertiesSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _gateway.GetPropertiesAsync(listingStatus: null, propertyType: null, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public bool CanEditLeadReferral(LeadDto? lead)
    {
        if (lead is null || !IsAuthenticated || !lead.IsActive)
        {
            return false;
        }

        if (IsAdmin)
        {
            return true;
        }

        if (!IsAgent)
        {
            return false;
        }

        string? userId = CurrentUser?.Id;
        return !string.IsNullOrWhiteSpace(userId) &&
               !string.IsNullOrWhiteSpace(lead.AssignedAgentUserId) &&
               string.Equals(lead.AssignedAgentUserId.Trim(), userId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<ReferrerCustomerOptionDto>> GetReferrerCustomerOptionsAsync(
        int? excludeLeadId,
        CancellationToken cancellationToken = default)
    {
        var collected = new List<CustomerDto>();
        const int maxPages = 5;
        int page = 1;
        int totalPages = 1;

        while (page <= totalPages && page <= maxPages)
        {
            var response = await _gateway.GetCustomersAsync(
                new CustomerQuery
                {
                    CustomerType = LeadTypes.Buyer,
                    Status = CustomerStatuses.Active,
                    Page = page,
                    PageSize = 100,
                },
                cancellationToken);

            if (response.Items.Count > 0)
            {
                collected.AddRange(response.Items);
            }

            totalPages = Math.Max(1, response.TotalPages);
            page++;
        }

        return LoyaltyPresentationHelper.FilterEligibleReferrers(
            collected,
            excludeLeadId,
            CurrentUser?.Id,
            IsAdmin);
    }

    public async Task<LeadOperationResult<LeadDto>> UpdateLeadReferralAsync(
        int leadId,
        int? referredByCustomerId,
        string? referralNotes,
        CancellationToken cancellationToken = default)
    {
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be a positive integer.");
        }

        string? normalizedNotes = referredByCustomerId.HasValue && !string.IsNullOrWhiteSpace(referralNotes)
            ? referralNotes.Trim()
            : null;

        if (normalizedNotes is not null && normalizedNotes.Length > 500)
        {
            return new LeadOperationResult<LeadDto>(
                false,
                false,
                false,
                null,
                null,
                "Referral notes must be 500 characters or fewer.");
        }

        try
        {
            var updated = await _gateway.UpdateLeadReferralAsync(
                leadId,
                new UpdateLeadReferralDto
                {
                    ReferredByCustomerId = referredByCustomerId,
                    ReferralNotes = normalizedNotes,
                },
                cancellationToken);

            return new LeadOperationResult<LeadDto>(
                true,
                false,
                false,
                updated,
                "Lead referral details updated.",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeadOperationResult<LeadDto>(false, true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new LeadOperationResult<LeadDto>(false, false, true, null, null, null);
            }

            return new LeadOperationResult<LeadDto>(false, false, false, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new LeadOperationResult<LeadDto>(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }
}
