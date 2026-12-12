using System.Collections.Concurrent;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

internal interface ILoyaltyApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsSuperAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }

    Task<List<LoyaltyTierConfigDto>> GetLoyaltyTiersAsync(CancellationToken cancellationToken);
    Task<UpdateLoyaltyTierConfigResponseDto> UpdateLoyaltyTierAsync(string tierCode, UpdateLoyaltyTierConfigRequestDto request, CancellationToken cancellationToken);
    Task<CustomerLoyaltySummaryResponseDto> GetLoyaltySummaryAsync(CancellationToken cancellationToken);
    Task<PaginatedCustomerLoyaltyResponseDto> GetLoyaltyCustomersAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<CustomerLoyaltyDetailResponseDto> GetCustomerLoyaltyDetailAsync(int customerId, CancellationToken cancellationToken);
    Task<LoyaltyRecalculationResponseDto> RecalculateAllLoyaltyAsync(CancellationToken cancellationToken);
    Task<CustomerLoyaltyDetailResponseDto> RecalculateCustomerLoyaltyAsync(int customerId, CancellationToken cancellationToken);

    Task<List<LoyaltyTierBenefitDto>> GetLoyaltyBenefitsAsync(LoyaltyBenefitQuery? query, CancellationToken cancellationToken);
    Task<LoyaltyTierBenefitDto> CreateLoyaltyBenefitAsync(CreateLoyaltyTierBenefitRequestDto request, CancellationToken cancellationToken);
    Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitAsync(int benefitId, UpdateLoyaltyTierBenefitRequestDto request, CancellationToken cancellationToken);
    Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitStatusAsync(int benefitId, UpdateLoyaltyTierBenefitStatusRequestDto request, CancellationToken cancellationToken);

    Task<PaginatedPromotionsResponseDto> GetPromotionsAsync(PromotionQuery? query, CancellationToken cancellationToken);
    Task<PromotionDto> GetPromotionAsync(int promotionId, CancellationToken cancellationToken);
    Task<PromotionDto> CreatePromotionAsync(CreatePromotionRequestDto request, CancellationToken cancellationToken);
    Task<PromotionDto> UpdatePromotionAsync(int promotionId, UpdatePromotionRequestDto request, CancellationToken cancellationToken);
    Task<PromotionDto> UpdatePromotionStatusAsync(int promotionId, UpdatePromotionStatusRequestDto request, CancellationToken cancellationToken);

    Task<CustomerEligibleOffersResponseDto> GetCustomerEligibleOffersAsync(int customerId, CancellationToken cancellationToken);
    Task<RecordCustomerRedemptionResponseDto> RecordCustomerRedemptionAsync(int customerId, RecordCustomerRedemptionRequestDto request, CancellationToken cancellationToken);
    Task<PaginatedRedemptionsResponseDto> GetCustomerRedemptionsAsync(int customerId, RedemptionQuery? query, CancellationToken cancellationToken);
    Task<PaginatedRedemptionsResponseDto> GetLoyaltyRedemptionsAsync(RedemptionQuery? query, CancellationToken cancellationToken);
    Task<CustomerBenefitRedemptionDto> FulfillRedemptionAsync(int redemptionId, FulfillRedemptionRequestDto request, CancellationToken cancellationToken);
    Task<CustomerBenefitRedemptionDto> VoidRedemptionAsync(int redemptionId, VoidRedemptionRequestDto request, CancellationToken cancellationToken);
    Task<CustomerReferralSummaryResponseDto> GetCustomerReferralsAsync(int customerId, CancellationToken cancellationToken);
}

internal sealed class CrmApiClientLoyaltyGateway : ILoyaltyApiGateway
{
    private readonly CrmApiClient _api;

    public CrmApiClientLoyaltyGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAgent => _api.Session.IsAgent;
    public bool IsSuperAdmin => _api.Session.IsSuperAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;
    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;

    public Task<List<LoyaltyTierConfigDto>> GetLoyaltyTiersAsync(CancellationToken cancellationToken) =>
        _api.GetLoyaltyTiersAsync(cancellationToken);

    public Task<UpdateLoyaltyTierConfigResponseDto> UpdateLoyaltyTierAsync(string tierCode, UpdateLoyaltyTierConfigRequestDto request, CancellationToken cancellationToken) =>
        _api.UpdateLoyaltyTierAsync(tierCode, request, cancellationToken);

    public Task<CustomerLoyaltySummaryResponseDto> GetLoyaltySummaryAsync(CancellationToken cancellationToken) =>
        _api.GetLoyaltySummaryAsync(cancellationToken);

    public Task<PaginatedCustomerLoyaltyResponseDto> GetLoyaltyCustomersAsync(int page, int pageSize, CancellationToken cancellationToken) =>
        _api.GetLoyaltyCustomersAsync(page, pageSize, cancellationToken);

    public Task<CustomerLoyaltyDetailResponseDto> GetCustomerLoyaltyDetailAsync(int customerId, CancellationToken cancellationToken) =>
        _api.GetCustomerLoyaltyDetailAsync(customerId, cancellationToken);

    public Task<LoyaltyRecalculationResponseDto> RecalculateAllLoyaltyAsync(CancellationToken cancellationToken) =>
        _api.RecalculateAllLoyaltyAsync(cancellationToken);

    public Task<CustomerLoyaltyDetailResponseDto> RecalculateCustomerLoyaltyAsync(int customerId, CancellationToken cancellationToken) =>
        _api.RecalculateCustomerLoyaltyAsync(customerId, cancellationToken);

    public Task<List<LoyaltyTierBenefitDto>> GetLoyaltyBenefitsAsync(LoyaltyBenefitQuery? query, CancellationToken cancellationToken) =>
        _api.GetLoyaltyBenefitsAsync(query, cancellationToken);

    public Task<LoyaltyTierBenefitDto> CreateLoyaltyBenefitAsync(CreateLoyaltyTierBenefitRequestDto request, CancellationToken cancellationToken) =>
        _api.CreateLoyaltyBenefitAsync(request, cancellationToken);

    public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitAsync(int benefitId, UpdateLoyaltyTierBenefitRequestDto request, CancellationToken cancellationToken) =>
        _api.UpdateLoyaltyBenefitAsync(benefitId, request, cancellationToken);

    public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitStatusAsync(int benefitId, UpdateLoyaltyTierBenefitStatusRequestDto request, CancellationToken cancellationToken) =>
        _api.UpdateLoyaltyBenefitStatusAsync(benefitId, request, cancellationToken);

    public Task<PaginatedPromotionsResponseDto> GetPromotionsAsync(PromotionQuery? query, CancellationToken cancellationToken) =>
        _api.GetPromotionsAsync(query, cancellationToken);

    public Task<PromotionDto> GetPromotionAsync(int promotionId, CancellationToken cancellationToken) =>
        _api.GetPromotionAsync(promotionId, cancellationToken);

    public Task<PromotionDto> CreatePromotionAsync(CreatePromotionRequestDto request, CancellationToken cancellationToken) =>
        _api.CreatePromotionAsync(request, cancellationToken);

    public Task<PromotionDto> UpdatePromotionAsync(int promotionId, UpdatePromotionRequestDto request, CancellationToken cancellationToken) =>
        _api.UpdatePromotionAsync(promotionId, request, cancellationToken);

    public Task<PromotionDto> UpdatePromotionStatusAsync(int promotionId, UpdatePromotionStatusRequestDto request, CancellationToken cancellationToken) =>
        _api.UpdatePromotionStatusAsync(promotionId, request, cancellationToken);

    public Task<CustomerEligibleOffersResponseDto> GetCustomerEligibleOffersAsync(int customerId, CancellationToken cancellationToken) =>
        _api.GetCustomerEligibleOffersAsync(customerId, cancellationToken);

    public Task<RecordCustomerRedemptionResponseDto> RecordCustomerRedemptionAsync(int customerId, RecordCustomerRedemptionRequestDto request, CancellationToken cancellationToken) =>
        _api.RecordCustomerRedemptionAsync(customerId, request, cancellationToken);

    public Task<PaginatedRedemptionsResponseDto> GetCustomerRedemptionsAsync(int customerId, RedemptionQuery? query, CancellationToken cancellationToken) =>
        _api.GetCustomerRedemptionsAsync(customerId, query, cancellationToken);

    public Task<PaginatedRedemptionsResponseDto> GetLoyaltyRedemptionsAsync(RedemptionQuery? query, CancellationToken cancellationToken) =>
        _api.GetLoyaltyRedemptionsAsync(query, cancellationToken);

    public Task<CustomerBenefitRedemptionDto> FulfillRedemptionAsync(int redemptionId, FulfillRedemptionRequestDto request, CancellationToken cancellationToken) =>
        _api.FulfillRedemptionAsync(redemptionId, request, cancellationToken);

    public Task<CustomerBenefitRedemptionDto> VoidRedemptionAsync(int redemptionId, VoidRedemptionRequestDto request, CancellationToken cancellationToken) =>
        _api.VoidRedemptionAsync(redemptionId, request, cancellationToken);

    public Task<CustomerReferralSummaryResponseDto> GetCustomerReferralsAsync(int customerId, CancellationToken cancellationToken) =>
        _api.GetCustomerReferralsAsync(customerId, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Customer Loyalty tiers, tier benefits, promotions,
/// customer eligible offer evaluation, idempotent redemption recording/fulfillment/voiding,
/// and referral summaries while keeping role permissions and backend eligibility authoritative.
/// </summary>
public sealed class LoyaltyController
{
    private readonly ILoyaltyApiGateway _gateway;
    private readonly ConcurrentDictionary<string, byte> _inFlightRedemptionKeys = new(StringComparer.Ordinal);

    public LoyaltyController(CrmApiClient api)
        : this(new CrmApiClientLoyaltyGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal LoyaltyController(ILoyaltyApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin && !_gateway.IsSuperAdmin;
    public bool IsAgent => _gateway.IsAgent && !_gateway.IsSuperAdmin;
    public bool IsSuperAdmin => _gateway.IsSuperAdmin;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public bool CanAccessTenantLoyalty => IsAuthenticated && !IsSuperAdmin && (IsAdmin || IsAgent);
    public bool CanManageCatalogs => CanAccessTenantLoyalty && IsAdmin;
    public bool CanManageTierConfig => CanAccessTenantLoyalty && IsAdmin;
    public bool CanRecalculate => CanAccessTenantLoyalty && IsAdmin;
    public bool CanVoidRedemptions => CanAccessTenantLoyalty && IsAdmin;

    public string BuildHeaderSubtitle()
    {
        var company = _gateway.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        return IsAdmin
            ? $"{companyText} — Configure tier benefits, promotional campaigns, redemptions, and tier rules."
            : $"{companyText} — Active loyalty benefits, active promotions, and assigned customers' redemptions.";
    }

    public Task<List<LoyaltyTierConfigDto>> GetTiersAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        return _gateway.GetLoyaltyTiersAsync(cancellationToken);
    }

    public Task<CustomerLoyaltySummaryResponseDto> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        return _gateway.GetLoyaltySummaryAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<int, CustomerLoyaltyDirectoryItemDto>> GetCustomerLoyaltyLookupAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        var lookup = new Dictionary<int, CustomerLoyaltyDirectoryItemDto>();
        const int maxPages = 5;
        int page = 1;
        int totalPages = 1;

        while (page <= totalPages && page <= maxPages)
        {
            var response = await _gateway.GetLoyaltyCustomersAsync(page, 100, cancellationToken);
            foreach (var item in response.Items)
            {
                lookup[item.CustomerId] = item;
            }

            totalPages = Math.Max(1, response.TotalPages);
            page++;
        }

        return lookup;
    }

    public Task<UpdateLoyaltyTierConfigResponseDto> UpdateTierAsync(
        string tierCode,
        UpdateLoyaltyTierConfigRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may update loyalty tier thresholds.");
        ArgumentException.ThrowIfNullOrWhiteSpace(tierCode);
        ArgumentNullException.ThrowIfNull(request);
        return _gateway.UpdateLoyaltyTierAsync(tierCode.Trim(), request, cancellationToken);
    }

    public Task<LoyaltyRecalculationResponseDto> RecalculateAllAsync(CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may recalculate company-wide customer loyalty.");
        return _gateway.RecalculateAllLoyaltyAsync(cancellationToken);
    }

    public Task<CustomerLoyaltyDetailResponseDto> RecalculateCustomerAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may trigger manual customer loyalty recalculation.");
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return _gateway.RecalculateCustomerLoyaltyAsync(customerId, cancellationToken);
    }

    public Task<List<LoyaltyTierBenefitDto>> GetBenefitsAsync(
        LoyaltyBenefitQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        var effectiveQuery = query ?? new LoyaltyBenefitQuery();
        if (!IsAdmin)
        {
            effectiveQuery = new LoyaltyBenefitQuery
            {
                TierCode = effectiveQuery.TierCode,
                Category = effectiveQuery.Category,
                IncludeInactive = false,
                Search = effectiveQuery.Search,
            };
        }

        return _gateway.GetLoyaltyBenefitsAsync(effectiveQuery, cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> CreateBenefitAsync(
        CreateLoyaltyTierBenefitRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may create loyalty benefits.");
        ArgumentNullException.ThrowIfNull(request);

        var errors = LoyaltyPresentationHelper.ValidateBenefitInput(
            request.TierCode,
            request.Title,
            request.Description,
            request.Category,
            request.RedemptionLimitType,
            request.MaxRedemptionsPerCustomer,
            request.ValidFromUtc,
            request.ValidUntilUtc,
            request.DisplayOrder ?? 0);

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(request));
        }

        return _gateway.CreateLoyaltyBenefitAsync(request, cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> UpdateBenefitAsync(
        int benefitId,
        UpdateLoyaltyTierBenefitRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may update loyalty benefits.");
        if (benefitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(benefitId), "BenefitId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RowVersion))
        {
            throw new ArgumentException("RowVersion concurrency token is required.", nameof(request));
        }

        var errors = LoyaltyPresentationHelper.ValidateBenefitInput(
            request.TierCode,
            request.Title,
            request.Description,
            request.Category,
            request.RedemptionLimitType,
            request.MaxRedemptionsPerCustomer,
            request.ValidFromUtc,
            request.ValidUntilUtc,
            request.DisplayOrder ?? 0);

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(request));
        }

        return _gateway.UpdateLoyaltyBenefitAsync(benefitId, request, cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> SetBenefitStatusAsync(
        int benefitId,
        bool isActive,
        string rowVersion,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may activate or deactivate loyalty benefits.");
        if (benefitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(benefitId), "BenefitId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(rowVersion);

        return _gateway.UpdateLoyaltyBenefitStatusAsync(
            benefitId,
            new UpdateLoyaltyTierBenefitStatusRequestDto
            {
                IsActive = isActive,
                RowVersion = rowVersion.Trim(),
            },
            cancellationToken);
    }

    public Task<PaginatedPromotionsResponseDto> GetPromotionsAsync(
        PromotionQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        var effectiveQuery = query ?? new PromotionQuery();
        if (!IsAdmin)
        {
            effectiveQuery = new PromotionQuery
            {
                Status = PromotionStatuses.Active,
                Category = effectiveQuery.Category,
                TargetAudience = effectiveQuery.TargetAudience,
                ActiveWindowOnly = effectiveQuery.ActiveWindowOnly,
                Search = effectiveQuery.Search,
                Page = effectiveQuery.Page,
                PageSize = effectiveQuery.PageSize,
            };
        }

        return _gateway.GetPromotionsAsync(effectiveQuery, cancellationToken);
    }

    public Task<PromotionDto> GetPromotionAsync(
        int promotionId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        return _gateway.GetPromotionAsync(promotionId, cancellationToken);
    }

    public Task<PromotionDto> CreatePromotionAsync(
        CreatePromotionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may create promotions.");
        ArgumentNullException.ThrowIfNull(request);

        var errors = LoyaltyPresentationHelper.ValidatePromotionInput(
            request.Title,
            request.Description,
            request.Category,
            request.TargetAudience,
            request.AllowedTierCodes,
            request.StartAtUtc ?? default,
            request.EndAtUtc ?? default,
            request.Status,
            isCreate: true,
            request.GlobalRedemptionLimit,
            request.PerCustomerRedemptionLimit,
            request.TermsAndConditions);

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(request));
        }

        return _gateway.CreatePromotionAsync(request, cancellationToken);
    }

    public Task<PromotionDto> UpdatePromotionAsync(
        int promotionId,
        UpdatePromotionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may update promotions.");
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RowVersion))
        {
            throw new ArgumentException("RowVersion concurrency token is required.", nameof(request));
        }

        var errors = LoyaltyPresentationHelper.ValidatePromotionInput(
            request.Title,
            request.Description,
            request.Category,
            request.TargetAudience,
            request.AllowedTierCodes,
            request.StartAtUtc ?? default,
            request.EndAtUtc ?? default,
            initialStatus: null,
            isCreate: false,
            request.GlobalRedemptionLimit,
            request.PerCustomerRedemptionLimit,
            request.TermsAndConditions);

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(request));
        }

        return _gateway.UpdatePromotionAsync(promotionId, request, cancellationToken);
    }

    public Task<PromotionDto> SetPromotionStatusAsync(
        int promotionId,
        string currentStatus,
        string targetStatus,
        string rowVersion,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may change promotion statuses.");
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(rowVersion);

        var allowed = LoyaltyPresentationHelper.GetAllowedPromotionTransitions(currentStatus);
        if (!allowed.Any(s => string.Equals(s, targetStatus?.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Promotion transition from '{currentStatus}' to '{targetStatus}' is not allowed.");
        }

        return _gateway.UpdatePromotionStatusAsync(
            promotionId,
            new UpdatePromotionStatusRequestDto
            {
                Status = targetStatus.Trim(),
                RowVersion = rowVersion.Trim(),
            },
            cancellationToken);
    }

    public async Task<CustomerLoyaltyBundleDto> LoadCustomerLoyaltyBundleAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        var bundle = new CustomerLoyaltyBundleDto();

        var detailTask = TrySafeAsync(
            () => _gateway.GetCustomerLoyaltyDetailAsync(customerId, cancellationToken),
            cancellationToken);
        var offersTask = TrySafeAsync(
            () => _gateway.GetCustomerEligibleOffersAsync(customerId, cancellationToken),
            cancellationToken);
        var redemptionsTask = TrySafeAsync(
            () => _gateway.GetCustomerRedemptionsAsync(customerId, new RedemptionQuery { Page = 1, PageSize = 50 }, cancellationToken),
            cancellationToken);
        var referralsTask = TrySafeAsync(
            () => _gateway.GetCustomerReferralsAsync(customerId, cancellationToken),
            cancellationToken);

        await Task.WhenAll(detailTask, offersTask, redemptionsTask, referralsTask);

        (bundle.Detail, bundle.DetailError) = detailTask.Result;
        (bundle.EligibleOffers, bundle.EligibleOffersError) = offersTask.Result;
        (bundle.Redemptions, bundle.RedemptionsError) = redemptionsTask.Result;
        (bundle.Referrals, bundle.ReferralsError) = referralsTask.Result;

        return bundle;
    }

    public async Task<RecordCustomerRedemptionResponseDto> RecordRedemptionAsync(
        int customerId,
        RecordCustomerRedemptionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);

        bool hasBenefit = request.LoyaltyTierBenefitId.HasValue && request.LoyaltyTierBenefitId.Value > 0;
        bool hasPromo = request.PromotionId.HasValue && request.PromotionId.Value > 0;
        if (hasBenefit == hasPromo)
        {
            throw new ArgumentException("Specify either a valid LoyaltyTierBenefitId or PromotionId, not both.", nameof(request));
        }

        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? Guid.NewGuid().ToString("N")
            : request.IdempotencyKey.Trim();

        if (!_inFlightRedemptionKeys.TryAdd(idempotencyKey, 0))
        {
            throw new InvalidOperationException("A redemption submission with this idempotency key is already in progress.");
        }

        try
        {
            var payload = new RecordCustomerRedemptionRequestDto
            {
                LoyaltyTierBenefitId = request.LoyaltyTierBenefitId,
                PromotionId = request.PromotionId,
                SalesOpportunityId = request.SalesOpportunityId,
                IdempotencyKey = idempotencyKey,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            };

            return await _gateway.RecordCustomerRedemptionAsync(customerId, payload, cancellationToken);
        }
        finally
        {
            _inFlightRedemptionKeys.TryRemove(idempotencyKey, out _);
        }
    }

    public Task<PaginatedRedemptionsResponseDto> GetRedemptionsAsync(
        RedemptionQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        return _gateway.GetLoyaltyRedemptionsAsync(query, cancellationToken);
    }

    public Task<CustomerBenefitRedemptionDto> FulfillRedemptionAsync(
        CustomerBenefitRedemptionDto redemption,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantAccess();
        ArgumentNullException.ThrowIfNull(redemption);

        if (!LoyaltyPresentationHelper.CanFulfillRedemption(redemption.Status, CanAccessTenantLoyalty))
        {
            throw new InvalidOperationException($"Only redemptions in '{CustomerBenefitRedemptionStatuses.Recorded}' status can be fulfilled.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.RowVersion);

        return _gateway.FulfillRedemptionAsync(
            redemption.CustomerBenefitRedemptionId,
            new FulfillRedemptionRequestDto
            {
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                RowVersion = redemption.RowVersion,
            },
            cancellationToken);
    }

    public Task<CustomerBenefitRedemptionDto> VoidRedemptionAsync(
        CustomerBenefitRedemptionDto redemption,
        string reason,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminAccess("Only company Administrators may void customer redemptions.");
        ArgumentNullException.ThrowIfNull(redemption);

        if (!LoyaltyPresentationHelper.CanVoidRedemption(redemption.Status, IsAdmin))
        {
            throw new InvalidOperationException("Only Recorded redemptions may be voided by an Administrator. Fulfilled redemptions cannot be voided.");
        }

        string? reasonErr = LoyaltyPresentationHelper.ValidateVoidReason(reason);
        if (reasonErr is not null)
        {
            throw new ArgumentException(reasonErr, nameof(reason));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.RowVersion);

        return _gateway.VoidRedemptionAsync(
            redemption.CustomerBenefitRedemptionId,
            new VoidRedemptionRequestDto
            {
                Reason = reason.Trim(),
                RowVersion = redemption.RowVersion,
            },
            cancellationToken);
    }

    private void EnsureTenantAccess()
    {
        if (!CanAccessTenantLoyalty)
        {
            throw new InvalidOperationException("Company Admin or Agent authentication is required for tenant loyalty operations.");
        }
    }

    private void EnsureAdminAccess(string message)
    {
        if (!CanManageCatalogs)
        {
            throw new InvalidOperationException(message);
        }
    }

    private async Task<(T? Value, string? Error)> TrySafeAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken) where T : class
    {
        try
        {
            var value = await action();
            return (value, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                throw;
            }

            return (null, ex.Message);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }
}
