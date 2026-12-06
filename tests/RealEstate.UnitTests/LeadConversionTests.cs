using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class LeadConversionTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private static readonly DateTime LeadCreatedUtc = new(2026, 11, 10, 8, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime ConvertUtc = new(2026, 11, 23, 14, 0, 0, DateTimeKind.Utc);

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = LeadConversionTests.CompanyId;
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

    private static Lead CreateLead(
        int id = 12,
        string leadType = LeadTypes.Buyer,
        string status = LeadStatuses.Qualified,
        bool isActive = true,
        string? agentId = Agent1UserId,
        Customer? existingCustomer = null) => new()
    {
        LeadId = id,
        LeadCode = $"DEV-LEAD-{id:D2}",
        LeadType = leadType,
        FirstName = "Clarissa",
        LastName = "Villanueva",
        Email = "clarissa@example.test",
        PhoneNumber = "+63-917-555-0199",
        Status = status,
        Source = "Direct Referral",
        Notes = "Pre-approved mortgage letter verified",
        AssignedAgentUserId = agentId,
        AssignedAt = LeadCreatedUtc,
        IsActive = isActive,
        CreatedAt = LeadCreatedUtc,
        UpdatedAt = LeadCreatedUtc.AddDays(2),
        Customer = existingCustomer
    };

    private static Customer CreateCustomer(
        int customerId = 100,
        int leadId = 12,
        string customerType = CustomerTypes.Buyer,
        string agentId = Agent1UserId,
        Lead? lead = null) => new()
    {
        CustomerId = customerId,
        CustomerCode = $"CUST-{leadId:D5}",
        LeadId = leadId,
        Lead = lead!,
        CustomerType = customerType,
        FirstName = "Clarissa",
        LastName = "Villanueva",
        Email = "clarissa@example.test",
        PhoneNumber = "+63-917-555-0199",
        Notes = "Converted from Qualified lead",
        AssignedAgentUserId = agentId,
        ConvertedByUserId = agentId,
        ConvertedAt = ConvertUtc,
        Status = CustomerStatuses.Active,
        CreatedAt = ConvertUtc,
        UpdatedAt = null
    };

    // 1. Successful Buyer Lead conversion
    [Fact]
    public void EvaluateConversion_And_CreateCustomerFromLead_SucceedsForOwnedActiveQualifiedBuyerLead()
    {
        var agent = AgentUser(Agent1UserId);
        var lead = CreateLead(id: 12, leadType: LeadTypes.Buyer, status: LeadStatuses.Qualified, isActive: true, agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent, CompanyId, lead, hasExistingCustomer: false);

        Assert.True(decision.IsAllowed);

        var code = LeadConversionRules.GenerateUniqueCustomerCode(lead.LeadId, _ => false);
        var customer = LeadConversionRules.CreateCustomerFromLead(lead, code, agent.UserId!, ConvertUtc);

        Assert.Equal("CUST-00012", customer.CustomerCode);
        Assert.Equal(lead.LeadId, customer.LeadId);
        Assert.Equal(CustomerTypes.Buyer, customer.CustomerType);
        Assert.Equal(lead.FirstName, customer.FirstName);
        Assert.Equal(lead.LastName, customer.LastName);
        Assert.Equal(lead.Email, customer.Email);
        Assert.Equal(lead.PhoneNumber, customer.PhoneNumber);
        Assert.Equal(lead.Notes, customer.Notes);
        Assert.Equal(Agent1UserId, customer.AssignedAgentUserId);
        Assert.Equal(Agent1UserId, customer.ConvertedByUserId);
        Assert.Equal(ConvertUtc, customer.ConvertedAt);
        Assert.Equal(DateTimeKind.Utc, customer.ConvertedAt.Kind);
        Assert.Equal(CustomerStatuses.Active, customer.Status);
        Assert.Equal(ConvertUtc, customer.CreatedAt);
        Assert.Null(customer.UpdatedAt);
        Assert.Equal(LeadStatuses.Qualified, lead.Status);
    }

    // 2. Successful Seller Lead conversion
    [Fact]
    public void EvaluateConversion_And_CreateCustomerFromLead_SucceedsForOwnedActiveQualifiedSellerLead()
    {
        var agent = AgentUser(Agent1UserId);
        var lead = CreateLead(id: 27, leadType: LeadTypes.Seller, status: LeadStatuses.Qualified, isActive: true, agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent, CompanyId, lead, hasExistingCustomer: false);

        Assert.True(decision.IsAllowed);

        var code = LeadConversionRules.GenerateUniqueCustomerCode(lead.LeadId, _ => false);
        var customer = LeadConversionRules.CreateCustomerFromLead(lead, code, agent.UserId!, ConvertUtc);

        Assert.Equal("CUST-00027", customer.CustomerCode);
        Assert.Equal(CustomerTypes.Seller, customer.CustomerType);
        Assert.Equal(LeadTypes.Seller, lead.LeadType);
        Assert.Equal(LeadStatuses.Qualified, lead.Status);
        Assert.Equal(Agent1UserId, customer.AssignedAgentUserId);
        Assert.Equal(Agent1UserId, customer.ConvertedByUserId);
    }

    // 3. Admin cannot convert a Lead
    [Fact]
    public void EvaluateConversion_RejectsAdminWithForbidden()
    {
        var admin = AdminUser();
        var lead = CreateLead(status: LeadStatuses.Qualified, agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(admin, CompanyId, lead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
    }

    // 4. Unauthorized / unauthenticated user cannot convert
    [Fact]
    public void EvaluateConversion_RejectsUnauthenticatedUserWithUnauthorized()
    {
        var anon = new StubUserAccessor { IsAuthenticated = false, UserId = null, Role = null };
        var lead = CreateLead(status: LeadStatuses.Qualified);

        var decision = LeadConversionRules.EvaluateConversion(anon, CompanyId, lead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status401Unauthorized, decision.StatusCode);
    }

    [Fact]
    public void EvaluateConversion_RejectsUnsupportedRoleWithUnauthorized()
    {
        var unknownRole = new StubUserAccessor { IsAuthenticated = true, UserId = "user-x", Role = "Viewer" };
        var lead = CreateLead(status: LeadStatuses.Qualified);

        var decision = LeadConversionRules.EvaluateConversion(unknownRole, CompanyId, lead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status401Unauthorized, decision.StatusCode);
    }

    // 5. Agent cannot convert another Agent's Lead (or unassigned Lead)
    [Fact]
    public void EvaluateConversion_RejectsAgentConvertingAnotherAgentsLead_EvenWhenInactiveOrNonQualified()
    {
        var agent2 = AgentUser(Agent2UserId);
        var otherAgentsInactiveNewLead = CreateLead(
            id: 55,
            status: LeadStatuses.New,
            isActive: false,
            agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent2, CompanyId, otherAgentsInactiveNewLead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
    }

    [Fact]
    public void EvaluateConversion_RejectsAgentConvertingUnassignedLead()
    {
        var agent1 = AgentUser(Agent1UserId);
        var unassignedLead = CreateLead(status: LeadStatuses.Qualified, agentId: null);

        var decision = LeadConversionRules.EvaluateConversion(agent1, CompanyId, unassignedLead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
    }

    [Fact]
    public void EvaluateConversion_ReturnsNotFound_WhenLeadDoesNotExist()
    {
        var agent = AgentUser(Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent, CompanyId, lead: null, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status404NotFound, decision.StatusCode);
    }

    // 6. Inactive Lead cannot be converted
    [Fact]
    public void EvaluateConversion_RejectsInactiveLeadWithConflict()
    {
        var agent = AgentUser(Agent1UserId);
        var inactiveLead = CreateLead(isActive: false, status: LeadStatuses.Qualified, agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent, CompanyId, inactiveLead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decision.StatusCode);
    }

    // 7. Non-Qualified Lead cannot be converted
    [Theory]
    [InlineData(LeadStatuses.New)]
    [InlineData(LeadStatuses.Contacted)]
    [InlineData(LeadStatuses.Closed)]
    [InlineData(LeadStatuses.Lost)]
    public void EvaluateConversion_RejectsNonQualifiedLeadStatusesWithConflict(string status)
    {
        var agent = AgentUser(Agent1UserId);
        var lead = CreateLead(status: status, isActive: true, agentId: Agent1UserId);

        var decision = LeadConversionRules.EvaluateConversion(agent, CompanyId, lead, hasExistingCustomer: false);

        Assert.False(decision.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decision.StatusCode);
    }

    // 8. Duplicate conversion is rejected
    [Fact]
    public void EvaluateConversion_RejectsAlreadyConvertedLead_ViaDatabaseFlagOrNavigation()
    {
        var agent = AgentUser(Agent1UserId);
        var leadWithoutNav = CreateLead(status: LeadStatuses.Qualified, agentId: Agent1UserId, existingCustomer: null);
        var decisionByFlag = LeadConversionRules.EvaluateConversion(agent, CompanyId, leadWithoutNav, hasExistingCustomer: true);

        Assert.False(decisionByFlag.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decisionByFlag.StatusCode);

        var leadWithNav = CreateLead(status: LeadStatuses.Qualified, agentId: Agent1UserId);
        leadWithNav.Customer = CreateCustomer(leadId: leadWithNav.LeadId, lead: leadWithNav);
        var decisionByNav = LeadConversionRules.EvaluateConversion(agent, CompanyId, leadWithNav, hasExistingCustomer: false);

        Assert.False(decisionByNav.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, decisionByNav.StatusCode);
    }

    // 9. Converted Lead cannot change Buyer/Seller classification
    [Fact]
    public void EvaluateLeadTypeChange_BlocksChangingBuyerToSellerAfterConversion_AllowsUnchangedType()
    {
        var lead = CreateLead(leadType: LeadTypes.Buyer, status: LeadStatuses.Qualified);

        var blocked = LeadConversionRules.EvaluateLeadTypeChange(lead, LeadTypes.Seller, hasExistingCustomer: true);
        Assert.False(blocked.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, blocked.StatusCode);

        var allowedSameType = LeadConversionRules.EvaluateLeadTypeChange(lead, LeadTypes.Buyer, hasExistingCustomer: true);
        Assert.True(allowedSameType.IsAllowed);

        var allowedUnconverted = LeadConversionRules.EvaluateLeadTypeChange(lead, LeadTypes.Seller, hasExistingCustomer: false);
        Assert.True(allowedUnconverted.IsAllowed);
    }

    // 10. Converted Lead cannot be archived
    [Fact]
    public void EvaluateLeadArchive_BlocksArchivingConvertedLead_AllowsUnconvertedLead()
    {
        var lead = CreateLead(status: LeadStatuses.Qualified);

        var blocked = LeadConversionRules.EvaluateLeadArchive(lead, hasExistingCustomer: true);
        Assert.False(blocked.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, blocked.StatusCode);

        var allowed = LeadConversionRules.EvaluateLeadArchive(lead, hasExistingCustomer: false);
        Assert.True(allowed.IsAllowed);
    }

    // 11. Admin can view all company Customers
    [Fact]
    public void EvaluateCustomerReadAccess_AllowsAdminForAnyAgentsCustomerWithinCompany()
    {
        var admin = AdminUser(CompanyId);
        var lead = CreateLead(id: 33, agentId: Agent2UserId);
        var customer = CreateCustomer(customerId: 500, leadId: 33, agentId: Agent2UserId, lead: lead);

        var decision = LeadConversionRules.EvaluateCustomerReadAccess(admin, CompanyId, customer, lead.AssignedAgentUserId);

        Assert.True(decision.IsAllowed);
    }

    // 12. Agent can view only their own Customers
    [Fact]
    public void EvaluateCustomerReadAccess_And_ListFilter_RestrictAgentToOwnCustomersOnly()
    {
        var agent1 = AgentUser(Agent1UserId, CompanyId);
        var agent2 = AgentUser(Agent2UserId, CompanyId);
        var lead = CreateLead(id: 34, agentId: Agent1UserId);
        var customer = CreateCustomer(customerId: 501, leadId: 34, agentId: Agent1UserId, lead: lead);

        var ownDecision = LeadConversionRules.EvaluateCustomerReadAccess(agent1, CompanyId, customer, lead.AssignedAgentUserId);
        Assert.True(ownDecision.IsAllowed);

        var otherDecision = LeadConversionRules.EvaluateCustomerReadAccess(agent2, CompanyId, customer, lead.AssignedAgentUserId);
        Assert.False(otherDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, otherDecision.StatusCode);

        var crossFilterDecision = LeadConversionRules.EvaluateCustomerListAgentFilter(agent2, CompanyId, Agent1UserId);
        Assert.False(crossFilterDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, crossFilterDecision.StatusCode);

        var selfFilterDecision = LeadConversionRules.EvaluateCustomerListAgentFilter(agent2, CompanyId, Agent2UserId);
        Assert.True(selfFilterDecision.IsAllowed);
    }

    // 13. Cross-company access is rejected
    [Fact]
    public void CrossCompanyAccess_IsRejectedWithForbidden_ForConversionAndCustomerReads()
    {
        var otherCompanyAgent = AgentUser(Agent1UserId, OtherCompanyId);
        var otherCompanyAdmin = AdminUser(OtherCompanyId);
        var lead = CreateLead(id: 40, agentId: Agent1UserId);
        var customer = CreateCustomer(customerId: 600, leadId: 40, agentId: Agent1UserId, lead: lead);

        var convertDecision = LeadConversionRules.EvaluateConversion(otherCompanyAgent, CompanyId, lead, hasExistingCustomer: false);
        Assert.False(convertDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, convertDecision.StatusCode);

        var readAgentDecision = LeadConversionRules.EvaluateCustomerReadAccess(otherCompanyAgent, CompanyId, customer, lead.AssignedAgentUserId);
        Assert.False(readAgentDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, readAgentDecision.StatusCode);

        var readAdminDecision = LeadConversionRules.EvaluateCustomerReadAccess(otherCompanyAdmin, CompanyId, customer, lead.AssignedAgentUserId);
        Assert.False(readAdminDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, readAdminDecision.StatusCode);

        var listDecision = LeadConversionRules.EvaluateCustomerListAgentFilter(otherCompanyAdmin, CompanyId, requestedAssignedAgentUserId: null);
        Assert.False(listDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, listDecision.StatusCode);
    }

    // 14. CustomerCode uniqueness and concurrent conversion protection
    [Fact]
    public void GenerateUniqueCustomerCode_FallsBackWhenBaseOrPriorCandidateCollides()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CUST-00012",
            "CUST-00012-AAA111"
        };

        var suffixes = new Queue<string>(["AAA111", "BBB222"]);

        var code = LeadConversionRules.GenerateUniqueCustomerCode(
            leadId: 12,
            candidate => taken.Contains(candidate),
            () => suffixes.Dequeue());

        Assert.Equal("CUST-00012-BBB222", code);
    }

    [Fact]
    public void ClassifyUniqueConstraintConflict_DistinguishesDuplicateLeadAndDuplicateCode()
    {
        Assert.Equal(
            LeadConversionRules.UniqueConstraintConflictKind.DuplicateLeadConversion,
            LeadConversionRules.ClassifyUniqueConstraintConflict(
                "Cannot insert duplicate key row in object 'dbo.Customers' with unique index 'UX_Customers_LeadId'."));

        Assert.Equal(
            LeadConversionRules.UniqueConstraintConflictKind.DuplicateCustomerCode,
            LeadConversionRules.ClassifyUniqueConstraintConflict(
                "Violation of UNIQUE KEY constraint 'UX_Customers_CustomerCode'."));

        Assert.Equal(
            LeadConversionRules.UniqueConstraintConflictKind.Other,
            LeadConversionRules.ClassifyUniqueConstraintConflict("Some unrelated SQL error"));
    }

    [Fact]
    public void TenantCrmModel_EnforcesOneCustomerPerLead_UniqueIndexes_RestrictDelete_AndConstraints()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=localhost;Database=ModelInspectionOnly;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;
        var customerEntity = designModel.FindEntityType(typeof(Customer));
        Assert.NotNull(customerEntity);

        var leadIdIndex = customerEntity!.GetIndexes()
            .FirstOrDefault(i => i.GetDatabaseName() == "UX_Customers_LeadId");
        Assert.NotNull(leadIdIndex);
        Assert.True(leadIdIndex!.IsUnique);
        Assert.Equal([nameof(Customer.LeadId)], leadIdIndex.Properties.Select(p => p.Name).ToArray());

        var codeIndex = customerEntity.GetIndexes()
            .FirstOrDefault(i => i.GetDatabaseName() == "UX_Customers_CustomerCode");
        Assert.NotNull(codeIndex);
        Assert.True(codeIndex!.IsUnique);
        Assert.Equal([nameof(Customer.CustomerCode)], codeIndex.Properties.Select(p => p.Name).ToArray());

        var leadFk = customerEntity.GetForeignKeys()
            .FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Lead));
        Assert.NotNull(leadFk);
        Assert.True(leadFk!.IsUnique);
        Assert.True(leadFk.IsRequired);
        Assert.Equal(DeleteBehavior.Restrict, leadFk.DeleteBehavior);

        var constraintNames = customerEntity.GetCheckConstraints()
            .Select(c => c.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_Customers_CustomerType", constraintNames);
        Assert.Contains("CK_Customers_Status", constraintNames);
        Assert.Contains("CK_Customers_AssignedAgentUserId_NotBlank", constraintNames);
        Assert.Contains("CK_Customers_ConvertedByUserId_NotBlank", constraintNames);

        Assert.DoesNotContain("Converted", LeadStatuses.All, StringComparer.OrdinalIgnoreCase);
    }

    // 15. Original Lead status and historical data remain unchanged
    [Fact]
    public void CreateCustomerFromLead_PreservesOriginalLeadStatusTimestampsAndChildCollections()
    {
        var agent = AgentUser(Agent1UserId);
        var lead = CreateLead(id: 77, leadType: LeadTypes.Buyer, status: LeadStatuses.Qualified, agentId: Agent1UserId);

        var inquiry = new BuyerInquiry { BuyerInquiryId = 1, LeadId = lead.LeadId, Message = "Budget confirmed" };
        var interaction = new CustomerInteraction { CustomerInteractionId = 2, LeadId = lead.LeadId, InteractionType = InteractionTypes.Call, Notes = "Called buyer" };
        var followUp = new FollowUpActivity { FollowUpActivityId = 3, LeadId = lead.LeadId, Title = "Send contract draft", DueDate = ConvertUtc.AddDays(1) };
        var appointment = new ViewingAppointment { ViewingAppointmentId = 4, LeadId = lead.LeadId, PropertyId = 5, ScheduledStartAt = ConvertUtc.AddDays(-2), ScheduledEndAt = ConvertUtc.AddDays(-2).AddHours(1), Status = ViewingAppointmentStatuses.Completed };
        var opportunity = new SalesOpportunity { SalesOpportunityId = 5, LeadId = lead.LeadId, PropertyId = 5, OpportunityCode = "OPP-77", Title = "Unit 77 Deal", Stage = SalesOpportunityStages.Negotiation, AssignedAgentUserId = Agent1UserId };

        lead.BuyerInquiries.Add(inquiry);
        lead.CustomerInteractions.Add(interaction);
        lead.FollowUpActivities.Add(followUp);
        lead.ViewingAppointments.Add(appointment);
        lead.SalesOpportunities.Add(opportunity);

        var updatedBefore = lead.UpdatedAt;
        var customer = LeadConversionRules.CreateCustomerFromLead(lead, "CUST-00077", agent.UserId!, ConvertUtc);

        Assert.Equal("CUST-00077", customer.CustomerCode);
        Assert.Equal(LeadStatuses.Qualified, lead.Status);
        Assert.True(lead.IsActive);
        Assert.Equal(LeadCreatedUtc, lead.CreatedAt);
        Assert.Equal(updatedBefore, lead.UpdatedAt);
        Assert.Equal(Agent1UserId, lead.AssignedAgentUserId);

        Assert.Single(lead.BuyerInquiries);
        Assert.Single(lead.CustomerInteractions);
        Assert.Single(lead.FollowUpActivities);
        Assert.Single(lead.ViewingAppointments);
        Assert.Single(lead.SalesOpportunities);
    }

    [Theory]
    [InlineData(LeadTypes.Buyer, "Santos", "Santos")]
    [InlineData(LeadTypes.Seller, "  Cruz ", "Cruz")]
    [InlineData(LeadTypes.Buyer, null, null)]
    [InlineData(LeadTypes.Seller, "   ", null)]
    public void CreateCustomerFromLead_PreservesAndNormalizesOptionalMiddleName(
        string leadType,
        string? leadMiddleName,
        string? expectedCustomerMiddleName)
    {
        var lead = CreateLead(id: 88, leadType: leadType, status: LeadStatuses.Qualified, agentId: Agent1UserId);
        lead.MiddleName = leadMiddleName;

        var customer = LeadConversionRules.CreateCustomerFromLead(lead, "CUST-00088", Agent1UserId, ConvertUtc);

        Assert.Equal(lead.FirstName, customer.FirstName);
        Assert.Equal(expectedCustomerMiddleName, customer.MiddleName);
        Assert.Equal(lead.LastName, customer.LastName);
    }

    [Fact]
    public void IsTransientSerializationConflict_DetectsAppLockDeadlockAndTimeout_AndRejectsUnrelatedExceptions()
    {
        var deadlockEx = new RecordCodeLockConcurrencyException(
            "RecordCodeSeq:1:CUST:2026",
            RecordCodeLockConcurrencyException.AppLockDeadlockVictimCode);
        var timeoutEx = new RecordCodeLockConcurrencyException(
            "RecordCodeSeq:1:CUST:2026",
            RecordCodeLockConcurrencyException.AppLockTimeoutCode);
        var wrappedTimeout = new InvalidOperationException("Wrapped lock conflict", timeoutEx);

        Assert.True(LeadEndpoints.IsTransientSerializationConflict(deadlockEx));
        Assert.True(LeadEndpoints.IsTransientSerializationConflict(timeoutEx));
        Assert.True(LeadEndpoints.IsTransientSerializationConflict(wrappedTimeout));

        Assert.False(LeadEndpoints.IsTransientSerializationConflict(
            new InvalidOperationException("Failed to acquire transaction application lock 'RecordCodeSeq:1:CUST:2026' (sp_getapplock returned -999).")));
        Assert.False(LeadEndpoints.IsTransientSerializationConflict(new ArgumentException("Bad input")));
        Assert.False(LeadEndpoints.IsTransientSerializationConflict(new DbUpdateException("Generic update failure")));
    }
}
