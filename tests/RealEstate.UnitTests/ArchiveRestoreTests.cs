using Microsoft.AspNetCore.Http;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class ArchiveRestoreTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private static readonly DateTime CreatedUtc = new(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime RestoreUtc = new(2026, 11, 23, 12, 30, 0, DateTimeKind.Utc);
    private static readonly DateOnly TodayUtc = new(2026, 11, 23);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = ArchiveRestoreTests.CompanyId;
        public string? Email { get; init; } = "user@test.local";
        public string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }

    private static StubUserAccessor AdminUser(int companyId = CompanyId) => new()
    {
        UserId = AdminUserId,
        CompanyId = companyId,
        Role = AppRoles.Admin
    };

    private static StubUserAccessor AgentUser(string agentId = Agent1UserId, int companyId = CompanyId) => new()
    {
        UserId = agentId,
        CompanyId = companyId,
        Role = AppRoles.Agent
    };

    private static Property CreateProperty(
        int id = 10,
        bool isActive = false,
        string listingStatus = PropertyListingStatuses.Unpublished,
        string? agentId = Agent1UserId) => new()
    {
        PropertyId = id,
        PropertyCode = $"DEV-PROP-{id:D2}",
        PropertyName = $"Meridian Tower {id}",
        PropertyType = "Condominium",
        Address = "100 Meridian Ave",
        Price = 9_500_000m,
        Description = "Archived listing",
        AssignedAgentUserId = agentId,
        ListingStatus = listingStatus,
        SubmittedForReviewAt = CreatedUtc.AddDays(1),
        ReviewedByUserId = AdminUserId,
        ReviewedAt = CreatedUtc.AddDays(2),
        ReviewNotes = "Initial review complete",
        RejectionReason = listingStatus == PropertyListingStatuses.Rejected ? "Missing title scan" : null,
        PublishedAt = listingStatus == PropertyListingStatuses.Published ? CreatedUtc.AddDays(3) : null,
        IsActive = isActive,
        CreatedAt = CreatedUtc,
        UpdatedAt = CreatedUtc.AddDays(4)
    };

    private static Lead CreateLead(
        int id = 20,
        bool isActive = false,
        string status = LeadStatuses.Contacted,
        string leadType = LeadTypes.Buyer,
        string? agentId = Agent1UserId) => new()
    {
        LeadId = id,
        LeadCode = $"DEV-LEAD-{id:D2}",
        LeadType = leadType,
        FirstName = "Clarissa",
        LastName = "Villanueva",
        Email = "clarissa@example.test",
        PhoneNumber = "+63-917-555-0100",
        Status = status,
        Source = "Direct Referral",
        Notes = "Interested in BGC 3BR unit",
        AssignedAgentUserId = agentId,
        AssignedAt = CreatedUtc,
        IsActive = isActive,
        CreatedAt = CreatedUtc,
        UpdatedAt = CreatedUtc.AddDays(3)
    };

    private static SalesOpportunity CreateOpportunity(
        int id = 30,
        bool isActive = false,
        string stage = SalesOpportunityStages.Negotiation,
        string agentId = Agent1UserId,
        int leadId = 20,
        int propertyId = 10) => new()
    {
        SalesOpportunityId = id,
        OpportunityCode = $"DEV-OPP-{id:D2}",
        Title = $"Acquisition Deal {id}",
        LeadId = leadId,
        PropertyId = propertyId,
        AssignedAgentUserId = agentId,
        AssignedAt = CreatedUtc.AddDays(1),
        Stage = stage,
        StageChangedAt = CreatedUtc.AddDays(2),
        EstimatedValue = 11_250_000m,
        ExpectedCloseDate = new DateOnly(2026, 12, 15),
        Notes = "Negotiating payment schedule",
        ClosedAmount = stage == SalesOpportunityStages.Won ? 11_000_000m : null,
        ClosedAt = stage is SalesOpportunityStages.Won or SalesOpportunityStages.Lost ? CreatedUtc.AddDays(5) : null,
        LossReason = stage == SalesOpportunityStages.Lost ? "Buyer selected another development" : null,
        OutcomeNotes = stage is SalesOpportunityStages.Won or SalesOpportunityStages.Lost ? "Outcome documented" : null,
        CancellationReason = stage == SalesOpportunityStages.Cancelled ? "Owner temporarily withdrew unit" : null,
        CancelledAt = stage == SalesOpportunityStages.Cancelled ? CreatedUtc.AddDays(5) : null,
        IsActive = isActive,
        CreatedAt = CreatedUtc.AddDays(1),
        UpdatedAt = CreatedUtc.AddDays(6)
    };

    private static Offer CreateOffer(
        int id = 40,
        int opportunityId = 30,
        bool isActive = false,
        string status = OfferStatuses.Draft,
        DateOnly? expirationDate = null,
        DateTime? submittedAt = null) => new()
    {
        OfferId = id,
        SalesOpportunityId = opportunityId,
        OfferAmount = 10_800_000m,
        Status = status,
        FinancingType = "Bank Financing",
        ExpirationDate = expirationDate ?? TodayUtc.AddDays(10),
        ProposedClosingDate = TodayUtc.AddDays(40),
        TermsAndConditions = "20% down payment upon signing",
        SubmittedAt = status == OfferStatuses.Draft
            ? null
            : submittedAt ?? (status == OfferStatuses.Withdrawn ? null : CreatedUtc.AddDays(2)),
        RespondedAt = status is OfferStatuses.Accepted or OfferStatuses.Rejected
            ? CreatedUtc.AddDays(3)
            : null,
        DecisionNotes = status is OfferStatuses.Accepted or OfferStatuses.Rejected
            ? "Decision recorded"
            : null,
        WithdrawnAt = status == OfferStatuses.Withdrawn ? CreatedUtc.AddDays(3) : null,
        WithdrawalReason = status == OfferStatuses.Withdrawn ? "Buyer revised terms" : null,
        IsActive = isActive,
        CreatedAt = CreatedUtc.AddDays(1),
        UpdatedAt = CreatedUtc.AddDays(4)
    };

    // =======================================================================
    // 1. Module Visibility & Role Authorization
    // =======================================================================

    [Fact]
    public void ArchiveModules_ExposesOnlyTrulyArchivableModulesPerRole()
    {
        Assert.Equal(
            [
                ArchiveRestoreRules.ArchiveModules.Properties,
                ArchiveRestoreRules.ArchiveModules.Leads,
                ArchiveRestoreRules.ArchiveModules.SalesOpportunities,
                ArchiveRestoreRules.ArchiveModules.Offers
            ],
            ArchiveRestoreRules.ArchiveModules.GetAllowedModules(isAdmin: true));

        Assert.Equal(
            [
                ArchiveRestoreRules.ArchiveModules.Leads,
                ArchiveRestoreRules.ArchiveModules.SalesOpportunities,
                ArchiveRestoreRules.ArchiveModules.Offers
            ],
            ArchiveRestoreRules.ArchiveModules.GetAllowedModules(isAdmin: false));
    }

    [Theory]
    [InlineData("FollowUps")]
    [InlineData("Appointments")]
    [InlineData("ViewingAppointments")]
    [InlineData("BuyerInquiries")]
    [InlineData("PropertySubmissions")]
    [InlineData("CustomerInteractions")]
    [InlineData("Users")]
    public void AuthorizeArchivedListing_RejectsNonArchivableModules_WithBadRequest(string unsupportedModule)
    {
        var decision = ArchiveRestoreRules.AuthorizeArchivedListing(
            AdminUser(), CompanyId, unsupportedModule, out var normalized);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status400BadRequest, decision.StatusCode);
        Assert.Null(normalized);
    }

    [Fact]
    public void AuthorizeArchivedListing_DeniesAgentFilteringProperties_AndCrossCompanyMembers()
    {
        var agentProps = ArchiveRestoreRules.AuthorizeArchivedListing(
            AgentUser(), CompanyId, "properties", out _);
        Assert.False(agentProps.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, agentProps.StatusCode);

        var otherCompany = ArchiveRestoreRules.AuthorizeArchivedListing(
            AdminUser(OtherCompanyId), CompanyId, null, out _);
        Assert.False(otherCompany.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, otherCompany.StatusCode);
    }

    [Fact]
    public void AuthorizeCompanyMember_DeniesUnauthenticatedMissingClaimsAndInvalidRole()
    {
        var unauth = ArchiveRestoreRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = false, UserId = AdminUserId, Role = AppRoles.Admin },
            CompanyId);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauth.StatusCode);

        var missingUser = ArchiveRestoreRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = true, UserId = null, Role = AppRoles.Admin },
            CompanyId);
        Assert.Equal(StatusCodes.Status401Unauthorized, missingUser.StatusCode);

        var missingCompany = ArchiveRestoreRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = true, UserId = AdminUserId, CompanyId = null, Role = AppRoles.Admin },
            CompanyId);
        Assert.Equal(StatusCodes.Status401Unauthorized, missingCompany.StatusCode);

        var invalidRole = ArchiveRestoreRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = true, UserId = "u-1", Role = "Viewer" },
            CompanyId);
        Assert.Equal(StatusCodes.Status401Unauthorized, invalidRole.StatusCode);
    }

    // =======================================================================
    // 2. Property Restore Authorization, State & Conflict Checks
    // =======================================================================

    [Theory]
    [InlineData(PropertyListingStatuses.Draft)]
    [InlineData(PropertyListingStatuses.PendingReview)]
    [InlineData(PropertyListingStatuses.Approved)]
    [InlineData(PropertyListingStatuses.Rejected)]
    [InlineData(PropertyListingStatuses.Unpublished)]
    public void EvaluatePropertyRestore_AllowsAdminOnArchivedProperties(string listingStatus)
    {
        var prop = CreateProperty(isActive: false, listingStatus: listingStatus);
        var decision = ArchiveRestoreRules.EvaluatePropertyRestore(AdminUser(), CompanyId, prop);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void EvaluatePropertyRestore_DeniesAgent_EvenOnAssignedArchivedProperty()
    {
        var prop = CreateProperty(isActive: false, agentId: Agent1UserId);
        var decision = ArchiveRestoreRules.EvaluatePropertyRestore(AgentUser(Agent1UserId), CompanyId, prop);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
    }

    [Fact]
    public void EvaluatePropertyRestore_RejectsAlreadyActiveAndMissingProperties()
    {
        var active = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var activeDecision = ArchiveRestoreRules.EvaluatePropertyRestore(AdminUser(), CompanyId, active);
        Assert.False(activeDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, activeDecision.StatusCode);

        var missingDecision = ArchiveRestoreRules.EvaluatePropertyRestore(AdminUser(), CompanyId, null);
        Assert.False(missingDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status404NotFound, missingDecision.StatusCode);
    }

    // =======================================================================
    // 3. Lead Restore Authorization, Ownership & Status Distinction
    // =======================================================================

    [Theory]
    [InlineData(LeadStatuses.New)]
    [InlineData(LeadStatuses.Contacted)]
    [InlineData(LeadStatuses.Qualified)]
    [InlineData(LeadStatuses.Closed)]
    [InlineData(LeadStatuses.Lost)]
    public void EvaluateLeadRestore_AllowsAdminAndOwningAgentForArchivedLeads(string status)
    {
        var lead = CreateLead(isActive: false, status: status, agentId: Agent1UserId);

        Assert.True(ArchiveRestoreRules.EvaluateLeadRestore(AdminUser(), CompanyId, lead).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateLeadRestore(AgentUser(Agent1UserId), CompanyId, lead).IsAllowed);
    }

    [Fact]
    public void EvaluateLeadRestore_DeniesAgentForOtherAgentOrUnassignedLeads()
    {
        var otherAgentLead = CreateLead(isActive: false, agentId: Agent2UserId);
        var unassignedLead = CreateLead(isActive: false, agentId: null);
        var otherAgentActiveLead = CreateLead(isActive: true, agentId: Agent2UserId);

        var d1 = ArchiveRestoreRules.EvaluateLeadRestore(AgentUser(Agent1UserId), CompanyId, otherAgentLead);
        var d2 = ArchiveRestoreRules.EvaluateLeadRestore(AgentUser(Agent1UserId), CompanyId, unassignedLead);
        var d3 = ArchiveRestoreRules.EvaluateLeadRestore(AgentUser(Agent1UserId), CompanyId, otherAgentActiveLead);

        Assert.Equal(StatusCodes.Status403Forbidden, d1.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, d2.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, d3.StatusCode);
    }

    [Theory]
    [InlineData(LeadStatuses.Qualified)]
    [InlineData(LeadStatuses.Closed)]
    [InlineData(LeadStatuses.Lost)]
    public void EvaluateLeadRestore_RejectsAlreadyActiveLeads_IncludingClosedOrLost(string status)
    {
        var activeLead = CreateLead(isActive: true, status: status, agentId: Agent1UserId);

        var decision = ArchiveRestoreRules.EvaluateLeadRestore(AgentUser(Agent1UserId), CompanyId, activeLead);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decision.StatusCode);
    }

    // =======================================================================
    // 4. Sales Opportunity Restore Ownership, Parent Hierarchy & Lifecycle Rules
    // =======================================================================

    [Fact]
    public void EvaluateSalesOpportunityRestore_AllowsAdminAndOwningAgentWhenEligible()
    {
        var lead = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var prop = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var openOpp = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Negotiation, agentId: Agent1UserId);
        var lostOpp = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Lost, agentId: Agent1UserId);
        var wonOpp = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Won, agentId: Agent1UserId);

        var openCtx = new ArchiveRestoreRules.SalesOpportunityRestoreContext
        {
            Opportunity = openOpp,
            ParentLead = lead,
            ParentProperty = prop
        };
        var lostCtx = new ArchiveRestoreRules.SalesOpportunityRestoreContext
        {
            Opportunity = lostOpp,
            ParentLead = CreateLead(isActive: true, status: LeadStatuses.Closed, agentId: Agent1UserId),
            ParentProperty = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Unpublished)
        };
        var wonCtx = new ArchiveRestoreRules.SalesOpportunityRestoreContext
        {
            Opportunity = wonOpp,
            ParentLead = lead,
            ParentProperty = prop,
            HasActiveAcceptedOfferForOpportunity = true
        };

        Assert.True(ArchiveRestoreRules.EvaluateSalesOpportunityRestore(AdminUser(), CompanyId, openCtx).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateSalesOpportunityRestore(AgentUser(Agent1UserId), CompanyId, openCtx).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateSalesOpportunityRestore(AgentUser(Agent1UserId), CompanyId, lostCtx).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateSalesOpportunityRestore(AdminUser(), CompanyId, wonCtx).IsAllowed);
    }

    [Fact]
    public void EvaluateSalesOpportunityRestore_DeniesOtherAgentOrMismatchedParentLeadOwner()
    {
        var oppOtherAgent = CreateOpportunity(isActive: false, agentId: Agent2UserId);
        var leadAgent2 = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent2UserId);
        var prop = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);

        var d1 = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = oppOtherAgent,
                ParentLead = leadAgent2,
                ParentProperty = prop
            });
        Assert.Equal(StatusCodes.Status403Forbidden, d1.StatusCode);

        // Opportunity assigned to Agent1, but parent Lead was reassigned to Agent2
        var oppAgent1 = CreateOpportunity(isActive: false, agentId: Agent1UserId);
        var d2 = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = oppAgent1,
                ParentLead = leadAgent2,
                ParentProperty = prop
            });
        Assert.Equal(StatusCodes.Status403Forbidden, d2.StatusCode);
    }

    [Fact]
    public void EvaluateSalesOpportunityRestore_RejectsArchivedParents_AndAlreadyActiveTerminalStages()
    {
        var activeLead = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var archivedLead = CreateLead(isActive: false, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var activeProp = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Approved);
        var archivedProp = CreateProperty(isActive: false, listingStatus: PropertyListingStatuses.Unpublished);

        var dArchivedLead = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = CreateOpportunity(isActive: false),
                ParentLead = archivedLead,
                ParentProperty = activeProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dArchivedLead.StatusCode);
        Assert.Contains("Restore the lead first", dArchivedLead.ErrorMessage);

        var dArchivedProp = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = CreateOpportunity(isActive: false),
                ParentLead = activeLead,
                ParentProperty = archivedProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dArchivedProp.StatusCode);
        Assert.Contains("Restore the property first", dArchivedProp.ErrorMessage);

        // Terminal Lost/Cancelled with IsActive=true are active (not archived)
        var dActiveLost = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Lost),
                ParentLead = activeLead,
                ParentProperty = activeProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dActiveLost.StatusCode);
    }

    [Fact]
    public void EvaluateSalesOpportunityRestore_RejectsLifecycleAndFilteredIndexConflicts()
    {
        var closedLead = CreateLead(isActive: true, status: LeadStatuses.Closed, agentId: Agent1UserId);
        var sellerLead = CreateLead(isActive: true, status: LeadStatuses.Qualified, leadType: LeadTypes.Seller, agentId: Agent1UserId);
        var qualifiedLead = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var draftProp = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Draft);
        var publishedProp = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var openOpp = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Prospecting);

        // Closed lead blocks open opportunity restore
        var dClosedLead = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = openOpp,
                ParentLead = closedLead,
                ParentProperty = publishedProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dClosedLead.StatusCode);

        // Seller lead blocks opportunity restore
        var dSellerLead = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AdminUser(),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = openOpp,
                ParentLead = sellerLead,
                ParentProperty = publishedProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dSellerLead.StatusCode);

        // Draft property blocks open opportunity restore without leaking hidden status to Agent
        var dDraftAgent = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = openOpp,
                ParentLead = qualifiedLead,
                ParentProperty = draftProp
            });
        Assert.Equal(StatusCodes.Status409Conflict, dDraftAgent.StatusCode);
        Assert.DoesNotContain("Draft", dDraftAgent.ErrorMessage);

        // Competing active open opportunity (UX_SalesOpportunities_Lead_Property_Open)
        var dCompetingOpen = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = openOpp,
                ParentLead = qualifiedLead,
                ParentProperty = publishedProp,
                HasCompetingActiveOpenForLeadAndProperty = true
            });
        Assert.Equal(StatusCodes.Status409Conflict, dCompetingOpen.StatusCode);

        // Competing active Won opportunity on property
        var dCompetingWon = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AdminUser(),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Won),
                ParentLead = qualifiedLead,
                ParentProperty = publishedProp,
                HasCompetingActiveWonForProperty = true,
                HasActiveAcceptedOfferForOpportunity = true
            });
        Assert.Equal(StatusCodes.Status409Conflict, dCompetingWon.StatusCode);

        // Won opportunity without active Accepted offer
        var dWonNoOffer = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
            AdminUser(),
            CompanyId,
            new ArchiveRestoreRules.SalesOpportunityRestoreContext
            {
                Opportunity = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Won),
                ParentLead = qualifiedLead,
                ParentProperty = publishedProp,
                HasActiveAcceptedOfferForOpportunity = false
            });
        Assert.Equal(StatusCodes.Status409Conflict, dWonNoOffer.StatusCode);
    }

    // =======================================================================
    // 5. Offer Restore Ownership, Parent Hierarchy & Lifecycle Rules
    // =======================================================================

    [Fact]
    public void EvaluateOfferRestore_AllowsEligibleArchivedOffersForAdminAndOwningAgent()
    {
        var lead = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var prop = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var openOpp = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Negotiation, agentId: Agent1UserId);
        var wonOpp = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Won, agentId: Agent1UserId);

        var draftOffer = CreateOffer(isActive: false, status: OfferStatuses.Draft);
        var submittedOffer = CreateOffer(isActive: false, status: OfferStatuses.Submitted, expirationDate: TodayUtc);
        var acceptedOffer = CreateOffer(isActive: false, status: OfferStatuses.Accepted);
        var rejectedOffer = CreateOffer(isActive: false, status: OfferStatuses.Rejected);

        var draftCtx = new ArchiveRestoreRules.OfferRestoreContext
        {
            ParentOpportunity = openOpp,
            Offer = draftOffer,
            GrandparentLead = lead,
            GrandparentProperty = prop
        };
        var submittedCtx = new ArchiveRestoreRules.OfferRestoreContext
        {
            ParentOpportunity = openOpp,
            Offer = submittedOffer,
            GrandparentLead = lead,
            GrandparentProperty = prop
        };
        var acceptedCtx = new ArchiveRestoreRules.OfferRestoreContext
        {
            ParentOpportunity = wonOpp,
            Offer = acceptedOffer,
            GrandparentLead = lead,
            GrandparentProperty = prop
        };
        var rejectedCtx = new ArchiveRestoreRules.OfferRestoreContext
        {
            ParentOpportunity = openOpp,
            Offer = rejectedOffer,
            GrandparentLead = lead,
            GrandparentProperty = prop
        };

        Assert.True(ArchiveRestoreRules.EvaluateOfferRestore(AgentUser(Agent1UserId), CompanyId, draftCtx, TodayUtc).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateOfferRestore(AgentUser(Agent1UserId), CompanyId, submittedCtx, TodayUtc).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateOfferRestore(AdminUser(), CompanyId, acceptedCtx, TodayUtc).IsAllowed);
        Assert.True(ArchiveRestoreRules.EvaluateOfferRestore(AgentUser(Agent1UserId), CompanyId, rejectedCtx, TodayUtc).IsAllowed);
    }

    [Fact]
    public void EvaluateOfferRestore_DeniesCrossAgentAndMismatchedLeadOwner()
    {
        var oppAgent2 = CreateOpportunity(isActive: true, agentId: Agent2UserId);
        var leadAgent2 = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent2UserId);
        var prop = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var offer = CreateOffer(isActive: false, status: OfferStatuses.Draft);

        var dOtherOpp = ArchiveRestoreRules.EvaluateOfferRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.OfferRestoreContext
            {
                ParentOpportunity = oppAgent2,
                Offer = offer,
                GrandparentLead = leadAgent2,
                GrandparentProperty = prop
            },
            TodayUtc);
        Assert.Equal(StatusCodes.Status403Forbidden, dOtherOpp.StatusCode);

        var oppAgent1 = CreateOpportunity(isActive: true, agentId: Agent1UserId);
        var dOtherLead = ArchiveRestoreRules.EvaluateOfferRestore(
            AgentUser(Agent1UserId),
            CompanyId,
            new ArchiveRestoreRules.OfferRestoreContext
            {
                ParentOpportunity = oppAgent1,
                Offer = offer,
                GrandparentLead = leadAgent2,
                GrandparentProperty = prop
            },
            TodayUtc);
        Assert.Equal(StatusCodes.Status403Forbidden, dOtherLead.StatusCode);
    }

    [Fact]
    public void EvaluateOfferRestore_RejectsArchivedAncestors_AlreadyActiveAndLifecycleConflicts()
    {
        var activeLead = CreateLead(isActive: true, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var archivedLead = CreateLead(isActive: false, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        var activeProp = CreateProperty(isActive: true, listingStatus: PropertyListingStatuses.Published);
        var archivedProp = CreateProperty(isActive: false, listingStatus: PropertyListingStatuses.Unpublished);
        var openOpp = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Negotiation, agentId: Agent1UserId);
        var archivedOpp = CreateOpportunity(isActive: false, stage: SalesOpportunityStages.Negotiation, agentId: Agent1UserId);
        var wonOpp = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Won, agentId: Agent1UserId);
        var cancelledOpp = CreateOpportunity(isActive: true, stage: SalesOpportunityStages.Cancelled, agentId: Agent1UserId);

        // Already active Rejected/Withdrawn/Expired offer is NOT archived
        var activeWithdrawn = CreateOffer(isActive: true, status: OfferStatuses.Withdrawn);
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = activeWithdrawn,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).StatusCode);

        // Archived Opportunity / Lead / Property
        var draftOffer = CreateOffer(isActive: false, status: OfferStatuses.Draft);
        Assert.Contains("Restore the sales opportunity first",
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = archivedOpp,
                    Offer = draftOffer,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).ErrorMessage);

        Assert.Contains("Restore the lead first",
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = draftOffer,
                    GrandparentLead = archivedLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).ErrorMessage);

        Assert.Contains("Restore the property first",
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = draftOffer,
                    GrandparentLead = activeLead,
                    GrandparentProperty = archivedProp
                },
                TodayUtc).ErrorMessage);

        // Submitted offer past expiration date
        var expiredSubmitted = CreateOffer(isActive: false, status: OfferStatuses.Submitted, expirationDate: TodayUtc.AddDays(-1));
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = expiredSubmitted,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).StatusCode);

        // Competing active Submitted offer (UX_Offers_SalesOpportunity_Submitted)
        var validSubmitted = CreateOffer(isActive: false, status: OfferStatuses.Submitted, expirationDate: TodayUtc.AddDays(5));
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AgentUser(Agent1UserId),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = validSubmitted,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp,
                    HasCompetingActiveSubmittedOffer = true
                },
                TodayUtc).StatusCode);

        // Accepted offer on non-Won opp or competing Accepted offer
        var acceptedOffer = CreateOffer(isActive: false, status: OfferStatuses.Accepted);
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AdminUser(),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = openOpp,
                    Offer = acceptedOffer,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).StatusCode);

        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AdminUser(),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = wonOpp,
                    Offer = acceptedOffer,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp,
                    HasCompetingActiveAcceptedOffer = true
                },
                TodayUtc).StatusCode);

        // Historical Rejected/Withdrawn/Expired offer locked on Won opp or submitted onto Cancelled opp
        var rejectedOffer = CreateOffer(isActive: false, status: OfferStatuses.Rejected);
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AdminUser(),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = wonOpp,
                    Offer = rejectedOffer,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).StatusCode);

        var submittedWithdrawn = CreateOffer(
            isActive: false,
            status: OfferStatuses.Withdrawn,
            submittedAt: CreatedUtc.AddDays(2));
        Assert.Equal(StatusCodes.Status409Conflict,
            ArchiveRestoreRules.EvaluateOfferRestore(
                AdminUser(),
                CompanyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = cancelledOpp,
                    Offer = submittedWithdrawn,
                    GrandparentLead = activeLead,
                    GrandparentProperty = activeProp
                },
                TodayUtc).StatusCode);
    }

    // =======================================================================
    // 6. Non-Destructive Restore Field Preservation
    // =======================================================================

    [Fact]
    public void ApplyRestore_PreservesStatusFinancialValuesHistoricalDatesAndOwnership()
    {
        var prop = CreateProperty(id: 1, isActive: false, listingStatus: PropertyListingStatuses.Rejected, agentId: Agent2UserId);
        var lead = CreateLead(id: 2, isActive: false, status: LeadStatuses.Closed, agentId: Agent2UserId);
        var opp = CreateOpportunity(id: 3, isActive: false, stage: SalesOpportunityStages.Lost, agentId: Agent2UserId);
        var offer = CreateOffer(id: 4, opportunityId: 3, isActive: false, status: OfferStatuses.Expired);

        ArchiveRestoreRules.ApplyRestore(prop, RestoreUtc);
        Assert.True(prop.IsActive);
        Assert.Equal(RestoreUtc, prop.UpdatedAt);
        Assert.Equal(PropertyListingStatuses.Rejected, prop.ListingStatus);
        Assert.Equal(9_500_000m, prop.Price);
        Assert.Equal(Agent2UserId, prop.AssignedAgentUserId);
        Assert.Equal("Missing title scan", prop.RejectionReason);
        Assert.Equal(CreatedUtc, prop.CreatedAt);

        ArchiveRestoreRules.ApplyRestore(lead, RestoreUtc);
        Assert.True(lead.IsActive);
        Assert.Equal(RestoreUtc, lead.UpdatedAt);
        Assert.Equal(LeadStatuses.Closed, lead.Status);
        Assert.Equal(Agent2UserId, lead.AssignedAgentUserId);
        Assert.Equal(CreatedUtc, lead.AssignedAt);
        Assert.Equal(CreatedUtc, lead.CreatedAt);

        ArchiveRestoreRules.ApplyRestore(opp, RestoreUtc);
        Assert.True(opp.IsActive);
        Assert.Equal(RestoreUtc, opp.UpdatedAt);
        Assert.Equal(SalesOpportunityStages.Lost, opp.Stage);
        Assert.Equal(11_250_000m, opp.EstimatedValue);
        Assert.Equal("Buyer selected another development", opp.LossReason);
        Assert.Equal(CreatedUtc.AddDays(5), opp.ClosedAt);
        Assert.Equal(Agent2UserId, opp.AssignedAgentUserId);

        ArchiveRestoreRules.ApplyRestore(offer, RestoreUtc);
        Assert.True(offer.IsActive);
        Assert.Equal(RestoreUtc, offer.UpdatedAt);
        Assert.Equal(OfferStatuses.Expired, offer.Status);
        Assert.Equal(10_800_000m, offer.OfferAmount);
        Assert.Equal(CreatedUtc.AddDays(2), offer.SubmittedAt);
        Assert.Equal(CreatedUtc.AddDays(1), offer.CreatedAt);
    }
}
