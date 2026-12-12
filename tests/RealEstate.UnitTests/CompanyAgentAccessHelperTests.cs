using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public class CompanyAgentAccessHelperTests
{
    [Fact]
    public async Task Guards_NullOrBlankArguments_ThrowExpectedExceptions()
    {
        Assert.Throws<ArgumentNullException>(() => new CompanyAgentAccessHelper(null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                null!,
                1,
                "agent-1",
                "follow-up assignment"));

        var options = new DbContextOptionsBuilder<MasterCRMdbContext>().Options;
        await using var masterDb = new MasterCRMdbContext(options);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                1,
                "agent-1",
                " "));

        var agent = new StubUserAccessor
        {
            IsAuthenticated = true,
            UserId = "agent-1",
            CompanyId = 1,
            Role = AppRoles.Agent,
        };
        Assert.Throws<ArgumentException>(() =>
            CompanyAgentAccessHelper.VerifyAgentAccess(agent, 1, " "));
    }

    [Fact]
    public async Task Forbidden_Returns403WithExactMessage()
    {
        var result = CompanyAgentAccessHelper.Forbidden("Forbidden: custom restriction.");

        var (statusCode, message) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status403Forbidden, statusCode);
        Assert.Equal("Forbidden: custom restriction.", message);
    }

    [Fact]
    public async Task VerifyCompanyMemberAccess_EnforcesAuthenticationRoleAndCompanyMembership()
    {
        Assert.Equal(
            StatusCodes.Status401Unauthorized,
            (await ExecuteResultAsync(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(null, 1)!)).StatusCode);

        var unauthenticated = new StubUserAccessor { IsAuthenticated = false, UserId = "u1", CompanyId = 1, Role = AppRoles.Agent };
        Assert.Equal(
            StatusCodes.Status401Unauthorized,
            (await ExecuteResultAsync(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(unauthenticated, 1)!)).StatusCode);

        var missingCompany = new StubUserAccessor { IsAuthenticated = true, UserId = "u1", CompanyId = null, Role = AppRoles.Admin };
        Assert.Equal(
            StatusCodes.Status401Unauthorized,
            (await ExecuteResultAsync(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(missingCompany, 1)!)).StatusCode);

        var nonCompanyRole = new StubUserAccessor { IsAuthenticated = true, UserId = "sa1", CompanyId = 1, Role = AppRoles.SuperAdmin };
        Assert.Equal(
            StatusCodes.Status401Unauthorized,
            (await ExecuteResultAsync(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(nonCompanyRole, 1)!)).StatusCode);

        var wrongCompanyAgent = new StubUserAccessor { IsAuthenticated = true, UserId = "u1", CompanyId = 2, Role = AppRoles.Agent };
        var (forbiddenStatus, forbiddenMessage) = await ExecuteResultAsync(
            CompanyAgentAccessHelper.VerifyCompanyMemberAccess(wrongCompanyAgent, 1)!);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenStatus);
        Assert.Equal(
            "Forbidden: you do not have permission to access resources belonging to another company.",
            forbiddenMessage);

        var sameCompanyAdmin = new StubUserAccessor { IsAuthenticated = true, UserId = "a1", CompanyId = 1, Role = AppRoles.Admin };
        Assert.Null(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(sameCompanyAdmin, 1));

        var sameCompanyAgent = new StubUserAccessor { IsAuthenticated = true, UserId = "u1", CompanyId = 1, Role = AppRoles.Agent };
        Assert.Null(CompanyAgentAccessHelper.VerifyCompanyMemberAccess(sameCompanyAgent, 1));
    }

    [Fact]
    public async Task VerifyAgentAccess_RejectsAdminWithCustomMessageAndAllowsMatchingAgent()
    {
        const string agentOnlyMessage = "Forbidden: only Agents can create, update, or delete buyer inquiries.";

        var admin = new StubUserAccessor
        {
            IsAuthenticated = true,
            UserId = "admin-1",
            CompanyId = 7,
            Role = AppRoles.Admin,
        };
        var (statusCode, message) = await ExecuteResultAsync(
            CompanyAgentAccessHelper.VerifyAgentAccess(admin, 7, agentOnlyMessage)!);
        Assert.Equal(StatusCodes.Status403Forbidden, statusCode);
        Assert.Equal(agentOnlyMessage, message);

        var otherCompanyAdmin = new StubUserAccessor
        {
            IsAuthenticated = true,
            UserId = "admin-2",
            CompanyId = 9,
            Role = AppRoles.Admin,
        };
        var (crossStatus, crossMessage) = await ExecuteResultAsync(
            CompanyAgentAccessHelper.VerifyAgentAccess(otherCompanyAdmin, 7, agentOnlyMessage)!);
        Assert.Equal(StatusCodes.Status403Forbidden, crossStatus);
        Assert.Equal(
            "Forbidden: you do not have permission to access resources belonging to another company.",
            crossMessage);

        var agent = new StubUserAccessor
        {
            IsAuthenticated = true,
            UserId = "agent-1",
            CompanyId = 7,
            Role = AppRoles.Agent,
        };
        Assert.Null(CompanyAgentAccessHelper.VerifyAgentAccess(agent, 7, agentOnlyMessage));
    }

    [Fact]
    public async Task EvaluateAgentEligibility_CoversMissingWrongCompanyInactiveLockoutRoleAndValidAgent()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        const string purpose = "follow-up assignment";

        var notFound = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(null, 5, "agent-missing", purpose, now)!);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
        Assert.Equal("Agent user with ID 'agent-missing' does not exist.", notFound.Message);

        var wrongCompanySnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 99, IsActive: true, LockoutEnabled: false, LockoutEnd: null, HasAgentRole: true);
        var wrongCompany = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(wrongCompanySnapshot, 5, "u1", purpose, now)!);
        Assert.Equal(StatusCodes.Status400BadRequest, wrongCompany.StatusCode);
        Assert.Equal("User 'u1' does not belong to Company 5 and is not eligible for follow-up assignment.", wrongCompany.Message);

        var inactiveSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: false, LockoutEnabled: false, LockoutEnd: null, HasAgentRole: true);
        var inactive = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(inactiveSnapshot, 5, "u1", purpose, now)!);
        Assert.Equal(StatusCodes.Status400BadRequest, inactive.StatusCode);
        Assert.Equal("User 'u1' is inactive and is not eligible for follow-up assignment.", inactive.Message);

        var lockedOutSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: true, LockoutEnabled: true, LockoutEnd: now.AddMinutes(10), HasAgentRole: true);
        var lockedOut = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(lockedOutSnapshot, 5, "u1", purpose, now)!);
        Assert.Equal(StatusCodes.Status400BadRequest, lockedOut.StatusCode);
        Assert.Equal("User 'u1' is currently locked out and is not eligible for follow-up assignment.", lockedOut.Message);

        var expiredLockoutSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: true, LockoutEnabled: true, LockoutEnd: now, HasAgentRole: true);
        Assert.Null(CompanyAgentAccessHelper.EvaluateAgentEligibility(expiredLockoutSnapshot, 5, "u1", purpose, now));

        var disabledLockoutSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: true, LockoutEnabled: false, LockoutEnd: now.AddHours(1), HasAgentRole: true);
        Assert.Null(CompanyAgentAccessHelper.EvaluateAgentEligibility(disabledLockoutSnapshot, 5, "u1", purpose, now));

        var nonAgentSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: true, LockoutEnabled: false, LockoutEnd: null, HasAgentRole: false);
        var missingRole = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(nonAgentSnapshot, 5, "u1", purpose, now)!);
        Assert.Equal(StatusCodes.Status400BadRequest, missingRole.StatusCode);
        Assert.Equal($"User 'u1' does not have the '{AppRoles.Agent}' role and is not eligible for follow-up assignment.", missingRole.Message);
    }

    [Fact]
    public async Task EvaluateAgentEligibility_WithCustomMessages_PreservesEndpointSpecificWording()
    {
        var messages = new AgentEligibilityMessages(
            NotFoundMessage: "Assigned Agent user with ID 'u1' does not exist.",
            WrongCompanyMessage: "Assigned user 'u1' does not belong to Company 5 and is not eligible to manage offers.",
            InactiveMessage: "Assigned Agent user 'u1' is inactive and cannot manage offers.",
            LockedOutMessage: "Assigned Agent user 'u1' is currently locked out and cannot manage offers.",
            MissingRoleMessage: $"Assigned user 'u1' does not have the '{AppRoles.Agent}' role and cannot manage offers.");

        var inactiveSnapshot = new AgentEligibilitySnapshot("u1", CompanyId: 5, IsActive: false, LockoutEnabled: false, LockoutEnd: null, HasAgentRole: true);
        var (statusCode, message) = await ExecuteResultAsync(
            CompanyAgentAccessHelper.EvaluateAgentEligibility(inactiveSnapshot, 5, messages)!);

        Assert.Equal(StatusCodes.Status400BadRequest, statusCode);
        Assert.Equal("Assigned Agent user 'u1' is inactive and cannot manage offers.", message);
    }

    private static async Task<(int StatusCode, string? Message)> ExecuteResultAsync(IResult result)
    {
        using var provider = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider,
        };
        await using var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;

        await result.ExecuteAsync(httpContext);

        bodyStream.Position = 0;
        string? message = null;
        if (bodyStream.Length > 0)
        {
            using var doc = await JsonDocument.ParseAsync(bodyStream);
            if (doc.RootElement.TryGetProperty("message", out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                message = prop.GetString();
            }
        }

        return (httpContext.Response.StatusCode, message);
    }

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; }
        public string? UserId { get; init; }
        public int? CompanyId { get; init; }
        public string? Email { get; init; } = "user@test.local";
        public string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }
}
