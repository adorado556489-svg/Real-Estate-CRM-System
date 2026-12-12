using System.Net;
using System.Text;
using System.Text.Json;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerLoyaltyDesktopTests
{
    private static readonly JsonSerializerOptions CamelJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> _handler;

        public RecordingHttpMessageHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        public List<(HttpMethod Method, string PathAndQuery, string? AuthScheme, string? AuthParam, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;

            Requests.Add((
                request.Method,
                request.RequestUri?.PathAndQuery ?? string.Empty,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                body));

            return _handler(request, body);
        }
    }

    private sealed class StubLoyaltyGateway : ILoyaltyApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsSuperAdmin { get; set; }
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "agent-1", Email = "agent1@acme.test", FirstName = "Agent", LastName = "One", Role = "Agent" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 1, CompanyCode = "ACME", CompanyName = "Acme Realty" };
        public int? ActiveCompanyDatabaseId { get; set; } = 10;

        public Func<CancellationToken, Task<List<LoyaltyTierConfigDto>>>? OnGetTiers { get; set; }
        public Func<string, UpdateLoyaltyTierConfigRequestDto, CancellationToken, Task<UpdateLoyaltyTierConfigResponseDto>>? OnUpdateTier { get; set; }
        public Func<CancellationToken, Task<CustomerLoyaltySummaryResponseDto>>? OnGetSummary { get; set; }
        public Func<int, int, CancellationToken, Task<PaginatedCustomerLoyaltyResponseDto>>? OnGetLoyaltyCustomers { get; set; }
        public Func<int, CancellationToken, Task<CustomerLoyaltyDetailResponseDto>>? OnGetCustomerDetail { get; set; }
        public Func<CancellationToken, Task<LoyaltyRecalculationResponseDto>>? OnRecalculateAll { get; set; }
        public Func<int, CancellationToken, Task<CustomerLoyaltyDetailResponseDto>>? OnRecalculateCustomer { get; set; }
        public Func<LoyaltyBenefitQuery?, CancellationToken, Task<List<LoyaltyTierBenefitDto>>>? OnGetBenefits { get; set; }
        public Func<CreateLoyaltyTierBenefitRequestDto, CancellationToken, Task<LoyaltyTierBenefitDto>>? OnCreateBenefit { get; set; }
        public Func<int, UpdateLoyaltyTierBenefitRequestDto, CancellationToken, Task<LoyaltyTierBenefitDto>>? OnUpdateBenefit { get; set; }
        public Func<int, UpdateLoyaltyTierBenefitStatusRequestDto, CancellationToken, Task<LoyaltyTierBenefitDto>>? OnUpdateBenefitStatus { get; set; }
        public Func<PromotionQuery?, CancellationToken, Task<PaginatedPromotionsResponseDto>>? OnGetPromotions { get; set; }
        public Func<int, CancellationToken, Task<PromotionDto>>? OnGetPromotion { get; set; }
        public Func<CreatePromotionRequestDto, CancellationToken, Task<PromotionDto>>? OnCreatePromotion { get; set; }
        public Func<int, UpdatePromotionRequestDto, CancellationToken, Task<PromotionDto>>? OnUpdatePromotion { get; set; }
        public Func<int, UpdatePromotionStatusRequestDto, CancellationToken, Task<PromotionDto>>? OnUpdatePromotionStatus { get; set; }
        public Func<int, CancellationToken, Task<CustomerEligibleOffersResponseDto>>? OnGetEligibleOffers { get; set; }
        public Func<int, RecordCustomerRedemptionRequestDto, CancellationToken, Task<RecordCustomerRedemptionResponseDto>>? OnRecordRedemption { get; set; }
        public Func<int, RedemptionQuery?, CancellationToken, Task<PaginatedRedemptionsResponseDto>>? OnGetCustomerRedemptions { get; set; }
        public Func<RedemptionQuery?, CancellationToken, Task<PaginatedRedemptionsResponseDto>>? OnGetLoyaltyRedemptions { get; set; }
        public Func<int, FulfillRedemptionRequestDto, CancellationToken, Task<CustomerBenefitRedemptionDto>>? OnFulfillRedemption { get; set; }
        public Func<int, VoidRedemptionRequestDto, CancellationToken, Task<CustomerBenefitRedemptionDto>>? OnVoidRedemption { get; set; }
        public Func<int, CancellationToken, Task<CustomerReferralSummaryResponseDto>>? OnGetReferrals { get; set; }

        public Task<List<LoyaltyTierConfigDto>> GetLoyaltyTiersAsync(CancellationToken ct) => OnGetTiers!(ct);
        public Task<UpdateLoyaltyTierConfigResponseDto> UpdateLoyaltyTierAsync(string tierCode, UpdateLoyaltyTierConfigRequestDto req, CancellationToken ct) => OnUpdateTier!(tierCode, req, ct);
        public Task<CustomerLoyaltySummaryResponseDto> GetLoyaltySummaryAsync(CancellationToken ct) => OnGetSummary!(ct);
        public Task<PaginatedCustomerLoyaltyResponseDto> GetLoyaltyCustomersAsync(int page, int pageSize, CancellationToken ct) => OnGetLoyaltyCustomers!(page, pageSize, ct);
        public Task<CustomerLoyaltyDetailResponseDto> GetCustomerLoyaltyDetailAsync(int customerId, CancellationToken ct) => OnGetCustomerDetail!(customerId, ct);
        public Task<LoyaltyRecalculationResponseDto> RecalculateAllLoyaltyAsync(CancellationToken ct) => OnRecalculateAll!(ct);
        public Task<CustomerLoyaltyDetailResponseDto> RecalculateCustomerLoyaltyAsync(int customerId, CancellationToken ct) => OnRecalculateCustomer!(customerId, ct);
        public Task<List<LoyaltyTierBenefitDto>> GetLoyaltyBenefitsAsync(LoyaltyBenefitQuery? query, CancellationToken ct) => OnGetBenefits!(query, ct);
        public Task<LoyaltyTierBenefitDto> CreateLoyaltyBenefitAsync(CreateLoyaltyTierBenefitRequestDto req, CancellationToken ct) => OnCreateBenefit!(req, ct);
        public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitAsync(int id, UpdateLoyaltyTierBenefitRequestDto req, CancellationToken ct) => OnUpdateBenefit!(id, req, ct);
        public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitStatusAsync(int id, UpdateLoyaltyTierBenefitStatusRequestDto req, CancellationToken ct) => OnUpdateBenefitStatus!(id, req, ct);
        public Task<PaginatedPromotionsResponseDto> GetPromotionsAsync(PromotionQuery? query, CancellationToken ct) => OnGetPromotions!(query, ct);
        public Task<PromotionDto> GetPromotionAsync(int id, CancellationToken ct) => OnGetPromotion!(id, ct);
        public Task<PromotionDto> CreatePromotionAsync(CreatePromotionRequestDto req, CancellationToken ct) => OnCreatePromotion!(req, ct);
        public Task<PromotionDto> UpdatePromotionAsync(int id, UpdatePromotionRequestDto req, CancellationToken ct) => OnUpdatePromotion!(id, req, ct);
        public Task<PromotionDto> UpdatePromotionStatusAsync(int id, UpdatePromotionStatusRequestDto req, CancellationToken ct) => OnUpdatePromotionStatus!(id, req, ct);
        public Task<CustomerEligibleOffersResponseDto> GetCustomerEligibleOffersAsync(int customerId, CancellationToken ct) => OnGetEligibleOffers!(customerId, ct);
        public Task<RecordCustomerRedemptionResponseDto> RecordCustomerRedemptionAsync(int customerId, RecordCustomerRedemptionRequestDto req, CancellationToken ct) => OnRecordRedemption!(customerId, req, ct);
        public Task<PaginatedRedemptionsResponseDto> GetCustomerRedemptionsAsync(int customerId, RedemptionQuery? query, CancellationToken ct) => OnGetCustomerRedemptions!(customerId, query, ct);
        public Task<PaginatedRedemptionsResponseDto> GetLoyaltyRedemptionsAsync(RedemptionQuery? query, CancellationToken ct) => OnGetLoyaltyRedemptions!(query, ct);
        public Task<CustomerBenefitRedemptionDto> FulfillRedemptionAsync(int id, FulfillRedemptionRequestDto req, CancellationToken ct) => OnFulfillRedemption!(id, req, ct);
        public Task<CustomerBenefitRedemptionDto> VoidRedemptionAsync(int id, VoidRedemptionRequestDto req, CancellationToken ct) => OnVoidRedemption!(id, req, ct);
        public Task<CustomerReferralSummaryResponseDto> GetCustomerReferralsAsync(int customerId, CancellationToken ct) => OnGetReferrals!(customerId, ct);
    }

    private sealed class StubLeadsGatewayForReferral : ILeadsApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "agent-1", Role = "Agent" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 1, CompanyCode = "ACME", CompanyName = "Acme" };
        public int? ActiveCompanyDatabaseId { get; set; } = 10;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = [];

        public Func<CustomerQuery?, CancellationToken, Task<PaginatedCustomersDto>>? OnGetCustomers { get; set; }
        public Func<int, UpdateLeadReferralDto, CancellationToken, Task<LeadDto>>? OnUpdateReferral { get; set; }

        public Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken cancellationToken) => OnGetCustomers!(query, cancellationToken);
        public Task<LeadDto> UpdateLeadReferralAsync(int leadId, UpdateLeadReferralDto request, CancellationToken cancellationToken) => OnUpdateReferral!(leadId, request, cancellationToken);

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> GetLeadAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> CreateLeadAsync(SaveLeadDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken ct) => throw new NotSupportedException();
        public Task<CustomerDto> ConvertLeadToCustomerAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> ArchiveLeadAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<CustomerDto> GetCustomerByLeadAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<BuyerInquiryDto>> GetInquiriesAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<BuyerInquiryDto> GetInquiryAsync(int leadId, int inquiryId, CancellationToken ct) => throw new NotSupportedException();
        public Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteInquiryAsync(int leadId, int inquiryId, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<PropertySubmissionDto>> GetSubmissionsAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<PropertySubmissionDto> GetSubmissionAsync(int leadId, int submissionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<PropertySubmissionDto> UpdateSubmissionStatusAsync(int leadId, int submissionId, string status, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteSubmissionAsync(int leadId, int submissionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<CustomerInteractionDto>> GetInteractionsAsync(int leadId, CancellationToken ct) => throw new NotSupportedException();
        public Task<CustomerInteractionDto> GetInteractionAsync(int leadId, int interactionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto request, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteInteractionAsync(int leadId, int interactionId, CancellationToken ct) => throw new NotSupportedException();
    }

    private static UserSession CreateSession(string role, string userId = "user-1")
    {
        var session = new UserSession();
        bool isSuperAdmin = string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

        session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "jwt-token-xyz",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = userId,
                Email = "tester@acme.test",
                FirstName = "Test",
                LastName = "User",
                Role = role,
                IsActive = true,
            },
            Company = isSuperAdmin ? null : new AuthenticatedCompanyDto { CompanyId = 1, CompanyCode = "ACME", CompanyName = "Acme Realty" },
            DefaultCompanyDatabaseId = isSuperAdmin ? null : 10,
            TenantDatabases = isSuperAdmin
                ? []
                : [new TenantDatabaseSummaryDto { CompanyDatabaseId = 10, CompanyCode = "ACME", CompanyName = "Acme Primary" }],
        });

        return session;
    }

    private static HttpResponseMessage JsonResponse<T>(T payload, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, CamelJson), Encoding.UTF8, "application/json"),
        };

    [Fact]
    public async Task CrmApiClient_LoyaltyPromotionsRedemptionsAndReferrals_SerializeRoutesPayloadsAndDeserialize()
    {
        var handler = new RecordingHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path.EndsWith("/loyalty/benefits", StringComparison.Ordinal))
            {
                return JsonResponse(new List<LoyaltyTierBenefitDto>
                {
                    new()
                    {
                        LoyaltyTierBenefitId = 5,
                        BenefitCode = "BEN-0005",
                        LoyaltyTierConfigId = 2,
                        TierCode = "Gold",
                        TierName = "Gold",
                        TierRank = 2,
                        Title = "Priority Legal Processing",
                        Description = "Fast-track deed documentation.",
                        Category = "DocumentationAssistance",
                        IncludeHigherTiers = true,
                        RedemptionLimitType = "OncePerYear",
                        IsActive = true,
                        DisplayOrder = 1,
                        CreatedAtUtc = DateTime.UtcNow,
                        RowVersion = "AQAAAA==",
                    }
                });
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/promotions", StringComparison.Ordinal))
            {
                return JsonResponse(new PromotionDto
                {
                    PromotionId = 9,
                    PromotionCode = "PROMO-0009",
                    Title = "Repeat Buyer Closing Gift",
                    Description = "Legal doc assistance credit",
                    Category = "ReturnBuyerOffer",
                    TargetAudience = "SpecificLoyaltyTiers",
                    AllowedTierCodes = ["Silver", "Gold"],
                    StartAtUtc = DateTime.UtcNow,
                    EndAtUtc = DateTime.UtcNow.AddDays(30),
                    Status = "Active",
                    GlobalRedemptionLimit = 25,
                    PerCustomerRedemptionLimit = 1,
                    CurrentRedemptionCount = 0,
                    RemainingGlobalRedemptions = 25,
                    IsCurrentlyWithinWindow = true,
                    CreatedAtUtc = DateTime.UtcNow,
                    RowVersion = "AQAAAA==",
                }, HttpStatusCode.Created);
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/customers/12/eligible-offers", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerEligibleOffersResponseDto
                {
                    CustomerId = 12,
                    CustomerCode = "CUST-0012",
                    FullName = "Elena Cruz",
                    EligibilityStatus = "Eligible",
                    OverallEligibilityState = "PendingRecalculation",
                    CanEvaluateOrRedeem = true,
                    HasLoyaltyProfile = true,
                    IsLoyaltyRecalculationPending = true,
                    CurrentTierCode = "Silver",
                    CurrentTierName = "Silver",
                    CurrentTierRank = 1,
                    CompletedPurchasesCount = 1,
                    VerifiedTransactionValue = 12500000m,
                    IsReferredBuyer = false,
                    EvaluatedAtUtc = DateTime.UtcNow,
                    Benefits =
                    [
                        new EligibleLoyaltyBenefitDto
                        {
                            LoyaltyTierBenefitId = 5,
                            BenefitCode = "BEN-0005",
                            TierCode = "Silver",
                            TierName = "Silver",
                            TierRank = 1,
                            IncludeHigherTiers = true,
                            Title = "Priority Desk",
                            Description = "Priority desk access.",
                            Category = "ServicePrivilege",
                            RedemptionLimitType = "OncePerCustomer",
                            CustomerRedemptionCount = 0,
                            RemainingCustomerRedemptions = 1,
                            IsEligible = false,
                            IneligibilityReason = "Loyalty recalculation pending.",
                        }
                    ],
                    Promotions =
                    [
                        new EligiblePromotionDto
                        {
                            PromotionId = 9,
                            PromotionCode = "PROMO-0009",
                            Title = "All Active Buyers Welcome",
                            Description = "Welcome session",
                            Category = "ServicePrivilege",
                            TargetAudience = "AllActiveBuyers",
                            AllowedTierCodes = [],
                            StartAtUtc = DateTime.UtcNow.AddDays(-1),
                            EndAtUtc = DateTime.UtcNow.AddDays(10),
                            CurrentRedemptionCount = 1,
                            CustomerRedemptionCount = 0,
                            IsEligible = true,
                        }
                    ],
                });
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/customers/12/redemptions", StringComparison.Ordinal))
            {
                return JsonResponse(new RecordCustomerRedemptionResponseDto
                {
                    IsIdempotentReplay = false,
                    Redemption = new CustomerBenefitRedemptionDto
                    {
                        CustomerBenefitRedemptionId = 44,
                        RedemptionCode = "RED-0044",
                        CustomerId = 12,
                        SourceType = "Promotion",
                        PromotionId = 9,
                        PromotionCode = "PROMO-0009",
                        TierCodeSnapshot = "Silver",
                        BenefitOrPromotionTitleSnapshot = "All Active Buyers Welcome",
                        Status = "Recorded",
                        IdempotencyKey = "idem-123",
                        RecordedAtUtc = DateTime.UtcNow,
                        RecordedByUserId = "user-1",
                        RowVersion = "AQAAAA==",
                    },
                }, HttpStatusCode.Created);
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/redemptions/44/void", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerBenefitRedemptionDto
                {
                    CustomerBenefitRedemptionId = 44,
                    RedemptionCode = "RED-0044",
                    CustomerId = 12,
                    SourceType = "Promotion",
                    TierCodeSnapshot = "Silver",
                    BenefitOrPromotionTitleSnapshot = "All Active Buyers Welcome",
                    Status = "Voided",
                    RecordedAtUtc = DateTime.UtcNow,
                    RecordedByUserId = "agent-1",
                    RecordedByFullName = "Agent One",
                    VoidedAtUtc = DateTime.UtcNow,
                    VoidedByUserId = "user-1",
                    VoidedByFullName = "Admin User",
                    VoidReason = "Entered in error",
                    RowVersion = "AgAAAA==",
                });
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/leads/77/referral", StringComparison.Ordinal))
            {
                return JsonResponse(new LeadDto
                {
                    LeadId = 77,
                    LeadCode = "LEAD-0077",
                    FirstName = "Marco",
                    LastName = "Reyes",
                    ReferredByCustomerId = 12,
                    ReferredByCustomerCode = "CUST-0012",
                    ReferralNotes = "Referred during turnover",
                });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/customers/12/referrals", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerReferralSummaryResponseDto
                {
                    CustomerId = 12,
                    CustomerCode = "CUST-0012",
                    FullName = "Elena Cruz",
                    TotalReferredLeadsCount = 1,
                    ActiveReferredLeadsCount = 1,
                    ConvertedReferralsCount = 0,
                    ReferredLeads = [],
                });
            }

            return JsonResponse(new { message = "Unexpected route" }, HttpStatusCode.NotFound);
        });

        using var adminClient = new CrmApiClient(new ApiConnectionSettings(), CreateSession("Admin"), handler);

        var benefits = await adminClient.GetLoyaltyBenefitsAsync(new LoyaltyBenefitQuery { TierCode = "Gold", IncludeInactive = true, Search = "Legal" });
        Assert.Single(benefits);
        Assert.Equal("BEN-0005", benefits[0].BenefitCode);
        Assert.Contains("includeInactive=true", handler.Requests[0].PathAndQuery);
        Assert.Equal("Bearer", handler.Requests[0].AuthScheme);
        Assert.Equal("jwt-token-xyz", handler.Requests[0].AuthParam);

        var createdPromo = await adminClient.CreatePromotionAsync(new CreatePromotionRequestDto
        {
            Title = "Repeat Buyer Closing Gift",
            Description = "Legal doc assistance credit",
            Category = "ReturnBuyerOffer",
            TargetAudience = "SpecificLoyaltyTiers",
            AllowedTierCodes = ["Silver", "Gold"],
            StartAtUtc = DateTime.UtcNow,
            EndAtUtc = DateTime.UtcNow.AddDays(30),
            Status = "Active",
        });
        Assert.Equal("PROMO-0009", createdPromo.PromotionCode);
        Assert.Contains("\"allowedTierCodes\":[\"Silver\",\"Gold\"]", handler.Requests[1].Body);

        var offers = await adminClient.GetCustomerEligibleOffersAsync(12);
        Assert.Equal(OfferOverallEligibilityStates.PendingRecalculation, offers.OverallEligibilityState);
        Assert.True(offers.CanEvaluateOrRedeem);
        Assert.False(offers.Benefits[0].IsEligible);
        Assert.True(offers.Promotions[0].IsEligible);

        var redemption = await adminClient.RecordCustomerRedemptionAsync(12, new RecordCustomerRedemptionRequestDto
        {
            PromotionId = 9,
            IdempotencyKey = "idem-123",
        });
        Assert.Equal("RED-0044", redemption.Redemption.RedemptionCode);
        Assert.Contains("\"idempotencyKey\":\"idem-123\"", handler.Requests[3].Body);

        var voided = await adminClient.VoidRedemptionAsync(44, new VoidRedemptionRequestDto
        {
            Reason = "Entered in error",
            RowVersion = "AQAAAA==",
        });
        Assert.Equal("Voided", voided.Status);
        Assert.Equal("Agent One", voided.RecordedByFullName);

        var updatedLead = await adminClient.UpdateLeadReferralAsync(77, new UpdateLeadReferralDto
        {
            ReferredByCustomerId = 12,
            ReferralNotes = "Referred during turnover",
        });
        Assert.Equal(12, updatedLead.ReferredByCustomerId);
        Assert.Equal("CUST-0012", updatedLead.ReferredByCustomerCode);

        var referrals = await adminClient.GetCustomerReferralsAsync(12);
        Assert.Equal(1, referrals.TotalReferredLeadsCount);
    }

    [Fact]
    public async Task LoyaltyController_EnforcesRolePermissions_ForAdminAgentAndSuperAdmin()
    {
        var agentGateway = new StubLoyaltyGateway
        {
            IsAdmin = false,
            IsAgent = true,
            IsSuperAdmin = false,
            OnGetBenefits = (q, _) => Task.FromResult(new List<LoyaltyTierBenefitDto>()),
            OnGetPromotions = (q, _) => Task.FromResult(new PaginatedPromotionsResponseDto()),
        };

        var agentController = new LoyaltyController(agentGateway);
        Assert.True(agentController.CanAccessTenantLoyalty);
        Assert.False(agentController.CanManageCatalogs);
        Assert.False(agentController.CanVoidRedemptions);
        Assert.False(agentController.CanRecalculate);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            agentController.CreateBenefitAsync(new CreateLoyaltyTierBenefitRequestDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            agentController.CreatePromotionAsync(new CreatePromotionRequestDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            agentController.UpdateTierAsync("Silver", new UpdateLoyaltyTierConfigRequestDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            agentController.RecalculateAllAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            agentController.VoidRedemptionAsync(
                new CustomerBenefitRedemptionDto { CustomerBenefitRedemptionId = 1, Status = "Recorded", RowVersion = "AQ==" },
                "Agent should be blocked"));

        LoyaltyBenefitQuery? capturedBenefitQuery = null;
        agentGateway.OnGetBenefits = (q, _) =>
        {
            capturedBenefitQuery = q;
            return Task.FromResult(new List<LoyaltyTierBenefitDto>());
        };
        await agentController.GetBenefitsAsync(new LoyaltyBenefitQuery { IncludeInactive = true });
        Assert.NotNull(capturedBenefitQuery);
        Assert.False(capturedBenefitQuery!.IncludeInactive);

        PromotionQuery? capturedPromoQuery = null;
        agentGateway.OnGetPromotions = (q, _) =>
        {
            capturedPromoQuery = q;
            return Task.FromResult(new PaginatedPromotionsResponseDto());
        };
        await agentController.GetPromotionsAsync(new PromotionQuery { Status = PromotionStatuses.Draft });
        Assert.Equal(PromotionStatuses.Active, capturedPromoQuery!.Status);

        var superAdminGateway = new StubLoyaltyGateway
        {
            IsAdmin = false,
            IsAgent = false,
            IsSuperAdmin = true,
            IsAuthenticated = true,
        };
        var superAdminController = new LoyaltyController(superAdminGateway);
        Assert.False(superAdminController.CanAccessTenantLoyalty);
        await Assert.ThrowsAsync<InvalidOperationException>(() => superAdminController.GetBenefitsAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => superAdminController.GetCustomerEligibleOffersAsyncStub(superAdminController));
    }

    [Fact]
    public async Task LoyaltyController_LoadBundle_RespectsBackendSellerNotApplicableAndPendingRecalculationStates()
    {
        var gateway = new StubLoyaltyGateway
        {
            OnGetCustomerDetail = (id, _) => Task.FromResult(new CustomerLoyaltyDetailResponseDto
            {
                CustomerId = id,
                CustomerCode = "CUST-0100",
                LeadId = 50,
                LeadCode = "LEAD-0050",
                FullName = "Seller Client",
                CustomerType = "Seller",
                CustomerStatus = "Active",
                LeadIsActive = true,
                CurrentTierCode = "Standard",
                CurrentTierName = "Standard",
                EligibilityStatus = LoyaltyEligibilityStatuses.NotApplicable,
                CanRedeemBenefits = false,
                History = [],
            }),
            OnGetEligibleOffers = (id, _) => Task.FromResult(new CustomerEligibleOffersResponseDto
            {
                CustomerId = id,
                OverallEligibilityState = OfferOverallEligibilityStates.NotApplicable,
                CanEvaluateOrRedeem = false,
                HasLoyaltyProfile = false,
                IsLoyaltyRecalculationPending = false,
                Benefits =
                [
                    new EligibleLoyaltyBenefitDto { LoyaltyTierBenefitId = 1, Title = "Benefit", IsEligible = false, IneligibilityReason = "Seller customer not eligible." }
                ],
                Promotions =
                [
                    new EligiblePromotionDto { PromotionId = 2, Title = "Buyer Promo", IsEligible = false, IneligibilityReason = "Active buyer customer required." }
                ],
            }),
            OnGetCustomerRedemptions = (_, _, _) => Task.FromResult(new PaginatedRedemptionsResponseDto()),
            OnGetReferrals = (id, _) => Task.FromResult(new CustomerReferralSummaryResponseDto { CustomerId = id }),
        };

        var controller = new LoyaltyController(gateway);
        var sellerBundle = await controller.LoadCustomerLoyaltyBundleAsync(100);
        Assert.Equal("N/A (Seller customers do not participate in Buyer loyalty tiers)", LoyaltyPresentationHelper.FormatNextTierSummary(sellerBundle.Detail!));
        Assert.All(sellerBundle.EligibleOffers!.Benefits, b => Assert.False(b.IsEligible));
        Assert.All(sellerBundle.EligibleOffers!.Promotions, p => Assert.False(p.IsEligible));
    }

    [Fact]
    public void LoyaltyValidation_AndLifecycleTransitions_EnforceBackendRulesClientSide()
    {
        var maxPerCustomerErrors = LoyaltyPresentationHelper.ValidateBenefitInput(
            "Gold",
            "Concierge",
            "Concierge transfer support",
            LoyaltyBenefitCategories.ServicePrivilege,
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
            maxRedemptionsPerCustomer: null,
            validFromUtc: null,
            validUntilUtc: null,
            displayOrder: 0);
        Assert.Contains(maxPerCustomerErrors, e => e.Contains("at least 1", StringComparison.OrdinalIgnoreCase));

        var unusedMaxErrors = LoyaltyPresentationHelper.ValidateBenefitInput(
            "Gold",
            "Concierge",
            "Concierge transfer support",
            LoyaltyBenefitCategories.ServicePrivilege,
            LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer,
            maxRedemptionsPerCustomer: 2,
            validFromUtc: null,
            validUntilUtc: null,
            displayOrder: 0);
        Assert.Contains(unusedMaxErrors, e => e.Contains("empty", StringComparison.OrdinalIgnoreCase));

        var promoErrors = LoyaltyPresentationHelper.ValidatePromotionInput(
            "VIP Promo",
            "Details",
            PromotionCategories.LoyaltyExclusive,
            PromotionTargetAudiences.SpecificLoyaltyTiers,
            allowedTierCodes: Array.Empty<string>(),
            startAtUtc: DateTime.UtcNow,
            endAtUtc: DateTime.UtcNow.AddDays(5),
            initialStatus: PromotionStatuses.Draft,
            isCreate: true,
            globalRedemptionLimit: 10,
            perCustomerRedemptionLimit: 15,
            termsAndConditions: null);
        Assert.Equal(2, promoErrors.Count);

        Assert.Equal([PromotionStatuses.Active, PromotionStatuses.Archived], LoyaltyPresentationHelper.GetAllowedPromotionTransitions(PromotionStatuses.Draft));
        Assert.Equal([PromotionStatuses.Paused, PromotionStatuses.Ended], LoyaltyPresentationHelper.GetAllowedPromotionTransitions(PromotionStatuses.Active));
        Assert.Equal([PromotionStatuses.Active, PromotionStatuses.Ended], LoyaltyPresentationHelper.GetAllowedPromotionTransitions(PromotionStatuses.Paused));
        Assert.Equal([PromotionStatuses.Archived], LoyaltyPresentationHelper.GetAllowedPromotionTransitions(PromotionStatuses.Ended));
        Assert.Empty(LoyaltyPresentationHelper.GetAllowedPromotionTransitions(PromotionStatuses.Archived));
    }

    [Fact]
    public async Task LoyaltyController_RedemptionIdempotency_PreventsDoubleSubmit_AndEnforcesFulfillAndVoidGuards()
    {
        var tcs = new TaskCompletionSource<RecordCustomerRedemptionResponseDto>();
        string? sentKey = null;

        var gateway = new StubLoyaltyGateway
        {
            IsAdmin = true,
            IsAgent = false,
            CurrentUser = new AuthenticatedUserDto { Id = "admin-1", Role = "Admin" },
            OnRecordRedemption = (_, req, _) =>
            {
                sentKey = req.IdempotencyKey;
                return tcs.Task;
            },
            OnFulfillRedemption = (id, req, _) => Task.FromResult(new CustomerBenefitRedemptionDto
            {
                CustomerBenefitRedemptionId = id,
                Status = CustomerBenefitRedemptionStatuses.Fulfilled,
                RowVersion = "AgAAAA==",
            }),
            OnVoidRedemption = (id, req, _) => Task.FromResult(new CustomerBenefitRedemptionDto
            {
                CustomerBenefitRedemptionId = id,
                Status = CustomerBenefitRedemptionStatuses.Voided,
                VoidReason = req.Reason,
                RowVersion = "AwAAAA==",
            }),
        };

        var controller = new LoyaltyController(gateway);

        var firstTask = controller.RecordRedemptionAsync(5, new RecordCustomerRedemptionRequestDto
        {
            PromotionId = 2,
            IdempotencyKey = "fixed-key-001",
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.RecordRedemptionAsync(5, new RecordCustomerRedemptionRequestDto
            {
                PromotionId = 2,
                IdempotencyKey = "fixed-key-001",
            }));

        tcs.SetResult(new RecordCustomerRedemptionResponseDto
        {
            IsIdempotentReplay = false,
            Redemption = new CustomerBenefitRedemptionDto
            {
                CustomerBenefitRedemptionId = 99,
                RedemptionCode = "RED-0099",
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                RowVersion = "AQAAAA==",
            },
        });
        var recorded = await firstTask;
        Assert.Equal("fixed-key-001", sentKey);
        Assert.Equal("RED-0099", recorded.Redemption.RedemptionCode);

        // Fulfilled redemptions cannot be voided or re-fulfilled.
        var fulfilled = await controller.FulfillRedemptionAsync(recorded.Redemption, "Delivered voucher");
        Assert.False(LoyaltyPresentationHelper.CanVoidRedemption(fulfilled.Status, isAdmin: true));
        Assert.False(LoyaltyPresentationHelper.CanFulfillRedemption(fulfilled.Status, canAccessTenantLoyalty: true));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.VoidRedemptionAsync(fulfilled, "Attempt void on fulfilled"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            controller.VoidRedemptionAsync(recorded.Redemption, "no"));
    }

    [Fact]
    public async Task LeadsController_ReferralPicker_FiltersOutSellersInactiveAndSelf_AndRespectsRoleScoping()
    {
        var sampleCustomers = new List<CustomerDto>
        {
            new() { CustomerId = 1, CustomerCode = "CUST-0001", LeadId = 10, CustomerType = LeadTypes.Buyer, Status = CustomerStatuses.Active, LeadIsActive = true, AssignedAgentUserId = "agent-1", FirstName = "Alice", LastName = "Buyer" },
            new() { CustomerId = 2, CustomerCode = "CUST-0002", LeadId = 20, CustomerType = LeadTypes.Buyer, Status = CustomerStatuses.Active, LeadIsActive = true, AssignedAgentUserId = "agent-2", FirstName = "Bob", LastName = "OtherAgent" },
            new() { CustomerId = 3, CustomerCode = "CUST-0003", LeadId = 30, CustomerType = LeadTypes.Seller, Status = CustomerStatuses.Active, LeadIsActive = true, AssignedAgentUserId = "agent-1", FirstName = "Sam", LastName = "Seller" },
            new() { CustomerId = 4, CustomerCode = "CUST-0004", LeadId = 40, CustomerType = LeadTypes.Buyer, Status = CustomerStatuses.Inactive, LeadIsActive = true, AssignedAgentUserId = "agent-1", FirstName = "Ina", LastName = "InactiveCust" },
            new() { CustomerId = 5, CustomerCode = "CUST-0005", LeadId = 50, CustomerType = LeadTypes.Buyer, Status = CustomerStatuses.Active, LeadIsActive = false, AssignedAgentUserId = "agent-1", FirstName = "Leo", LastName = "ArchivedLead" },
            new() { CustomerId = 6, CustomerCode = "CUST-0006", LeadId = 60, CustomerType = LeadTypes.Buyer, Status = CustomerStatuses.Active, LeadIsActive = true, AssignedAgentUserId = "agent-1", FirstName = "Self", LastName = "Referral" },
        };

        var agentGateway = new StubLeadsGatewayForReferral
        {
            IsAdmin = false,
            IsAgent = true,
            CurrentUser = new AuthenticatedUserDto { Id = "agent-1", Role = "Agent" },
            OnGetCustomers = (_, _) => Task.FromResult(new PaginatedCustomersDto
            {
                Items = sampleCustomers,
                Page = 1,
                PageSize = 100,
                TotalCount = sampleCustomers.Count,
                TotalPages = 1,
            }),
        };

        var agentLeads = new LeadsController(agentGateway);
        var agentOptions = await agentLeads.GetReferrerCustomerOptionsAsync(excludeLeadId: 60);
        Assert.Single(agentOptions);
        Assert.Equal(1, agentOptions[0].CustomerId);

        var adminGateway = new StubLeadsGatewayForReferral
        {
            IsAdmin = true,
            IsAgent = false,
            CurrentUser = new AuthenticatedUserDto { Id = "admin-1", Role = "Admin" },
            OnGetCustomers = agentGateway.OnGetCustomers,
        };

        var adminLeads = new LeadsController(adminGateway);
        var adminOptions = await adminLeads.GetReferrerCustomerOptionsAsync(excludeLeadId: 60);
        Assert.Equal([1, 2], adminOptions.Select(o => o.CustomerId!.Value).ToArray());

        Assert.True(agentLeads.CanEditLeadReferral(new LeadDto { LeadId = 77, IsActive = true, AssignedAgentUserId = "agent-1" }));
        Assert.False(agentLeads.CanEditLeadReferral(new LeadDto { LeadId = 78, IsActive = true, AssignedAgentUserId = "agent-2" }));
        Assert.False(agentLeads.CanEditLeadReferral(new LeadDto { LeadId = 79, IsActive = false, AssignedAgentUserId = "agent-1" }));
        Assert.True(adminLeads.CanEditLeadReferral(new LeadDto { LeadId = 78, IsActive = true, AssignedAgentUserId = "agent-2" }));
    }

    [Fact]
    public void ConflictErrorFormatter_IncludesRefreshGuidance()
    {
        var conflict = new ApiClientException("Concurrency conflict: row modified.", statusCode: 409);
        string msg = LoyaltyPresentationHelper.FormatApiError(conflict, "updating benefit");
        Assert.Contains("Concurrency conflict", msg);
        Assert.Contains("Refresh", msg);
    }

    [Fact]
    public async Task CrmApiClient_Batch1AndBatch2ARemainingRoutes_UseExactPathsVerbsAndPayloads()
    {
        var handler = new RecordingHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path.EndsWith("/loyalty/tiers", StringComparison.Ordinal))
            {
                return JsonResponse(new List<LoyaltyTierConfigDto> { new() { LoyaltyTierConfigId = 1, TierCode = "Silver", TierName = "Silver", TierRank = 1, MinimumCompletedPurchases = 1, MinimumVerifiedTransactionValue = 10000000m, IsActive = true } });
            }

            if (req.Method == HttpMethod.Put && path.EndsWith("/loyalty/tiers/Silver", StringComparison.Ordinal))
            {
                return JsonResponse(new UpdateLoyaltyTierConfigResponseDto { TierUpdated = true, RecalculationStatus = "Completed", Tier = new() { TierCode = "Silver", TierName = "Silver Plus" } });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/loyalty/summary", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerLoyaltySummaryResponseDto { TotalCustomers = 10, EligibleCustomersCount = 8 });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/customers/12/loyalty", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerLoyaltyDetailResponseDto { CustomerId = 12, CustomerCode = "CUST-0012", CurrentTierCode = "Silver", EligibilityStatus = "Eligible" });
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/customers/12/loyalty/recalculate", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerLoyaltyDetailResponseDto { CustomerId = 12, CurrentTierCode = "Gold" });
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/loyalty/recalculate", StringComparison.Ordinal))
            {
                return JsonResponse(new LoyaltyRecalculationResponseDto { EvaluatedCount = 10, TierChangedCount = 2 });
            }

            if (req.Method == HttpMethod.Put && path.EndsWith("/loyalty/benefits/5", StringComparison.Ordinal))
            {
                return JsonResponse(new LoyaltyTierBenefitDto { LoyaltyTierBenefitId = 5, BenefitCode = "BEN-0005", TierCode = "Gold", RowVersion = "AgAAAA==" });
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/loyalty/benefits/5/status", StringComparison.Ordinal))
            {
                return JsonResponse(new LoyaltyTierBenefitDto { LoyaltyTierBenefitId = 5, IsActive = false, RowVersion = "AwAAAA==" });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/promotions", StringComparison.Ordinal))
            {
                return JsonResponse(new PaginatedPromotionsResponseDto { Page = 1, PageSize = 25, TotalCount = 1, TotalPages = 1 });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/promotions/9", StringComparison.Ordinal))
            {
                return JsonResponse(new PromotionDto { PromotionId = 9, PromotionCode = "PROMO-0009", Status = "Active" });
            }

            if (req.Method == HttpMethod.Put && path.EndsWith("/promotions/9", StringComparison.Ordinal))
            {
                return JsonResponse(new PromotionDto { PromotionId = 9, Title = "Updated Promo", RowVersion = "AgAAAA==" });
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/promotions/9/status", StringComparison.Ordinal))
            {
                return JsonResponse(new PromotionDto { PromotionId = 9, Status = "Paused", RowVersion = "AwAAAA==" });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/customers/12/redemptions", StringComparison.Ordinal))
            {
                return JsonResponse(new PaginatedRedemptionsResponseDto { Page = 1, PageSize = 25, TotalCount = 1, TotalPages = 1 });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/loyalty/redemptions", StringComparison.Ordinal))
            {
                return JsonResponse(new PaginatedRedemptionsResponseDto { Page = 1, PageSize = 25, TotalCount = 2, TotalPages = 1 });
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/redemptions/44/fulfill", StringComparison.Ordinal))
            {
                return JsonResponse(new CustomerBenefitRedemptionDto { CustomerBenefitRedemptionId = 44, Status = "Fulfilled", RowVersion = "AgAAAA==" });
            }

            if (req.Method == HttpMethod.Put && path.EndsWith("/leads/77", StringComparison.Ordinal))
            {
                return JsonResponse(new LeadDto { LeadId = 77, LeadCode = "LEAD-0077", ReferredByCustomerId = null });
            }

            return JsonResponse(new { message = "Not found" }, HttpStatusCode.NotFound);
        });

        using var adminClient = new CrmApiClient(new ApiConnectionSettings(), CreateSession("Admin"), handler);

        var tiers = await adminClient.GetLoyaltyTiersAsync();
        Assert.Single(tiers);

        var updatedTier = await adminClient.UpdateLoyaltyTierAsync("Silver", new UpdateLoyaltyTierConfigRequestDto { TierName = "Silver Plus", MinimumCompletedPurchases = 1, MinimumVerifiedTransactionValue = 8000000m, IsActive = true });
        Assert.True(updatedTier.TierUpdated);

        var summary = await adminClient.GetLoyaltySummaryAsync();
        Assert.Equal(8, summary.EligibleCustomersCount);

        var detail = await adminClient.GetCustomerLoyaltyDetailAsync(12);
        Assert.Equal("Silver", detail.CurrentTierCode);

        var recalcAll = await adminClient.RecalculateAllLoyaltyAsync();
        Assert.Equal(10, recalcAll.EvaluatedCount);

        var recalcOne = await adminClient.RecalculateCustomerLoyaltyAsync(12);
        Assert.Equal("Gold", recalcOne.CurrentTierCode);

        var updatedBenefit = await adminClient.UpdateLoyaltyBenefitAsync(5, new UpdateLoyaltyTierBenefitRequestDto { TierCode = "Gold", Title = "Updated", Description = "Desc", Category = "ServicePrivilege", RedemptionLimitType = "Unlimited", DisplayOrder = 1, RowVersion = "AQAAAA==" });
        Assert.Equal("AgAAAA==", updatedBenefit.RowVersion);

        var toggledBenefit = await adminClient.UpdateLoyaltyBenefitStatusAsync(5, new UpdateLoyaltyTierBenefitStatusRequestDto { IsActive = false, RowVersion = "AgAAAA==" });
        Assert.False(toggledBenefit.IsActive);

        var promoPage = await adminClient.GetPromotionsAsync(new PromotionQuery { Status = "Active", ActiveWindowOnly = true });
        Assert.Equal(1, promoPage.TotalCount);
        Assert.Contains("activeWindowOnly=true", handler.Requests[^1].PathAndQuery);

        var promo = await adminClient.GetPromotionAsync(9);
        Assert.Equal("PROMO-0009", promo.PromotionCode);

        var updatedPromo = await adminClient.UpdatePromotionAsync(9, new UpdatePromotionRequestDto { Title = "Updated Promo", RowVersion = "AQAAAA==" });
        Assert.Equal("Updated Promo", updatedPromo.Title);

        var pausedPromo = await adminClient.UpdatePromotionStatusAsync(9, new UpdatePromotionStatusRequestDto { Status = "Paused", RowVersion = "AgAAAA==" });
        Assert.Equal("Paused", pausedPromo.Status);

        var custRedemptions = await adminClient.GetCustomerRedemptionsAsync(12, new RedemptionQuery { Status = "Recorded" });
        Assert.Equal(1, custRedemptions.TotalCount);

        var allRedemptions = await adminClient.GetLoyaltyRedemptionsAsync(new RedemptionQuery { CustomerId = 12, SourceType = "Promotion" });
        Assert.Equal(2, allRedemptions.TotalCount);
        Assert.Contains("customerId=12", handler.Requests[^1].PathAndQuery);

        var fulfilled = await adminClient.FulfillRedemptionAsync(44, new FulfillRedemptionRequestDto { Notes = "Done", RowVersion = "AQAAAA==" });
        Assert.Equal("Fulfilled", fulfilled.Status);

        using var agentClient = new CrmApiClient(new ApiConnectionSettings(), CreateSession("Agent"), handler);
        var updatedLead = await agentClient.UpdateLeadAsync(77, new SaveLeadDto { LeadType = "Buyer", Status = "New", FirstName = "A", LastName = "B", Email = "a@b.test", ClearReferral = true });
        Assert.Null(updatedLead.ReferredByCustomerId);
        Assert.Contains("\"clearReferral\":true", handler.Requests[^1].Body);
    }

    [Fact]
    public async Task CrmApiClient_GetLoyaltyCustomers_UsesExpectedRouteAndQueryParams()
    {
        var handler = new RecordingHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath.EndsWith("/loyalty/customers", StringComparison.Ordinal))
            {
                return JsonResponse(new PaginatedCustomerLoyaltyResponseDto
                {
                    Page = 2,
                    PageSize = 50,
                    TotalCount = 1,
                    TotalPages = 2,
                    Items =
                    [
                        new CustomerLoyaltyDirectoryItemDto
                        {
                            CustomerId = 12,
                            CustomerCode = "CUST-0012",
                            CurrentTierCode = "Gold",
                            CurrentTierName = "Gold",
                            EligibilityStatus = "Eligible",
                        }
                    ],
                });
            }

            return JsonResponse(new { message = "Not found" }, HttpStatusCode.NotFound);
        });

        using var client = new CrmApiClient(new ApiConnectionSettings(), CreateSession("Agent"), handler);
        var page = await client.GetLoyaltyCustomersAsync(page: 2, pageSize: 50);

        Assert.Single(page.Items);
        Assert.Equal("Gold", page.Items[0].CurrentTierCode);
        Assert.Contains("page=2", handler.Requests[0].PathAndQuery);
        Assert.Contains("pageSize=50", handler.Requests[0].PathAndQuery);
    }
}

internal static class LoyaltyTestExtensions
{
    public static Task<CustomerLoyaltyBundleDto> GetCustomerEligibleOffersAsyncStub(this LoyaltyController controller, LoyaltyController _) =>
        controller.LoadCustomerLoyaltyBundleAsync(1);
}
