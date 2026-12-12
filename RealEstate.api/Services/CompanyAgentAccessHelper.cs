using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

internal sealed record AgentEligibilitySnapshot(
    string Id,
    int? CompanyId,
    bool IsActive,
    bool LockoutEnabled,
    DateTimeOffset? LockoutEnd,
    bool HasAgentRole);

internal sealed record AgentEligibilityMessages(
    string NotFoundMessage,
    string WrongCompanyMessage,
    string InactiveMessage,
    string LockedOutMessage,
    string MissingRoleMessage)
{
    public static AgentEligibilityMessages ForPurpose(
        string agentUserId,
        int companyId,
        string eligibilityPurpose) => new(
            NotFoundMessage: $"Agent user with ID '{agentUserId}' does not exist.",
            WrongCompanyMessage: $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for {eligibilityPurpose}.",
            InactiveMessage: $"User '{agentUserId}' is inactive and is not eligible for {eligibilityPurpose}.",
            LockedOutMessage: $"User '{agentUserId}' is currently locked out and is not eligible for {eligibilityPurpose}.",
            MissingRoleMessage: $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for {eligibilityPurpose}.");
}

/// <summary>
/// Centralizes company-member / Agent access guards and MasterCRM agent-eligibility
/// checks across tenant CRM Minimal API endpoints without altering per-endpoint messages.
/// </summary>
internal sealed class CompanyAgentAccessHelper
{
    private readonly MasterCRMdbContext _masterDb;
    private readonly TimeProvider _timeProvider;

    public CompanyAgentAccessHelper(
        MasterCRMdbContext masterDb,
        TimeProvider? timeProvider = null)
    {
        _masterDb = masterDb ?? throw new ArgumentNullException(nameof(masterDb));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    public static IResult? VerifyCompanyMemberAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return Results.Unauthorized();
        }

        if (currentUser.CompanyId.Value != routeCompanyId)
        {
            return Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return null;
    }

    public static IResult? VerifyAgentAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string forbiddenMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(forbiddenMessage);

        var memberError = VerifyCompanyMemberAccess(currentUser, routeCompanyId);
        if (memberError is not null)
        {
            return memberError;
        }

        if (!currentUser!.IsAgent)
        {
            return Forbidden(forbiddenMessage);
        }

        return null;
    }

    public static IResult? EvaluateAgentEligibility(
        AgentEligibilitySnapshot? user,
        int companyId,
        string agentUserId,
        string eligibilityPurpose,
        DateTimeOffset? utcNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eligibilityPurpose);

        var messages = AgentEligibilityMessages.ForPurpose(agentUserId, companyId, eligibilityPurpose);
        return EvaluateAgentEligibility(user, companyId, messages, utcNow);
    }

    public static IResult? EvaluateAgentEligibility(
        AgentEligibilitySnapshot? user,
        int companyId,
        AgentEligibilityMessages messages,
        DateTimeOffset? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(messages);

        if (user is null)
        {
            return Results.NotFound(new
            {
                message = messages.NotFoundMessage
            });
        }

        if (user.CompanyId != companyId)
        {
            return Results.BadRequest(new
            {
                message = messages.WrongCompanyMessage
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = messages.InactiveMessage
            });
        }

        DateTimeOffset nowUtc = utcNow ?? DateTimeOffset.UtcNow;
        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > nowUtc)
        {
            return Results.BadRequest(new
            {
                message = messages.LockedOutMessage
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = messages.MissingRoleMessage
            });
        }

        return null;
    }

    public Task<IResult?> ValidateAgentEligibilityAsync(
        int companyId,
        string agentUserId,
        string eligibilityPurpose,
        CancellationToken cancellationToken = default) =>
        ValidateAgentEligibilityAsync(
            _masterDb,
            companyId,
            agentUserId,
            eligibilityPurpose,
            cancellationToken,
            _timeProvider);

    public static async Task<IResult?> ValidateAgentEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string agentUserId,
        string eligibilityPurpose,
        CancellationToken cancellationToken = default,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentException.ThrowIfNullOrWhiteSpace(eligibilityPurpose);

        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();
        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == agentUserId)
            .Select(u => new AgentEligibilitySnapshot(
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.LockoutEnabled,
                u.LockoutEnd,
                masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))))
            .FirstOrDefaultAsync(cancellationToken);

        DateTimeOffset nowUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
        return EvaluateAgentEligibility(user, companyId, agentUserId, eligibilityPurpose, nowUtc);
    }
}
