using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized business, authorization, ownership, uniqueness, and lifecycle rules
/// for converting eligible Leads to Customers and enforcing post-conversion invariants.
/// </summary>
internal static class LeadConversionRules
{
    public const int CustomerCodeMaxLength = 50;

    public enum UniqueConstraintConflictKind
    {
        None = 0,
        DuplicateLeadConversion = 1,
        DuplicateCustomerCode = 2,
        Other = 3
    }

    public sealed record ConversionDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static ConversionDecision Allow() => new(true, StatusCodes.Status200OK);

        public static ConversionDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static ConversionDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static ConversionDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);

        public static ConversionDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);

        public static ConversionDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public static ConversionDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return ConversionDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return ConversionDecision.Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision AuthorizeConversionActor(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (!currentUser!.IsAgent)
        {
            return ConversionDecision.Forbidden(
                "Forbidden: only Agents can convert leads to customers.");
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision EvaluateConversion(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Lead? lead,
        bool hasExistingCustomer)
    {
        var actorDecision = AuthorizeConversionActor(currentUser, routeCompanyId);
        if (!actorDecision.IsAllowed)
        {
            return actorDecision;
        }

        if (lead is null)
        {
            return ConversionDecision.NotFound("Lead does not exist.");
        }

        // Enforce ownership before lifecycle checks so an Agent cannot probe another Agent's lead state.
        if (!string.Equals(lead.AssignedAgentUserId, currentUser!.UserId, StringComparison.Ordinal))
        {
            return ConversionDecision.Forbidden(
                "Forbidden: you can only convert leads assigned to you.");
        }

        if (!lead.IsActive)
        {
            return ConversionDecision.Conflict(
                $"Lead with ID {lead.LeadId} is inactive/archived and cannot be converted.");
        }

        if (hasExistingCustomer || lead.Customer is not null)
        {
            return ConversionDecision.Conflict(
                $"Lead with ID {lead.LeadId} has already been converted to a customer.");
        }

        if (!string.Equals(lead.Status, LeadStatuses.Qualified, StringComparison.Ordinal))
        {
            return ConversionDecision.Conflict(
                $"Lead with ID {lead.LeadId} has status '{lead.Status}'. Only '{LeadStatuses.Qualified}' leads can be converted to a customer.");
        }

        if (!LeadTypes.All.Any(t => string.Equals(t, lead.LeadType, StringComparison.Ordinal)))
        {
            return ConversionDecision.Conflict(
                $"Lead with ID {lead.LeadId} has unsupported LeadType '{lead.LeadType}'.");
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision EvaluateCustomerReadAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Customer? customer,
        string? originatingLeadAssignedAgentUserId = null)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (customer is null)
        {
            return ConversionDecision.NotFound("Customer does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            var effectiveOwner = originatingLeadAssignedAgentUserId
                ?? customer.Lead?.AssignedAgentUserId
                ?? customer.AssignedAgentUserId;

            if (!string.Equals(effectiveOwner, currentUser.UserId, StringComparison.Ordinal))
            {
                return ConversionDecision.Forbidden(
                    "Forbidden: you can only view customers associated with your own assigned leads.");
            }
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision EvaluateCustomerListAgentFilter(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? requestedAssignedAgentUserId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (currentUser!.IsAgent &&
            !string.IsNullOrWhiteSpace(requestedAssignedAgentUserId) &&
            !string.Equals(requestedAssignedAgentUserId.Trim(), currentUser.UserId, StringComparison.Ordinal))
        {
            return ConversionDecision.Forbidden(
                "Forbidden: Agents cannot filter customers assigned to another agent.");
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision EvaluateLeadTypeChange(
        Lead lead,
        string newLeadType,
        bool hasExistingCustomer)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (!string.Equals(lead.LeadType, newLeadType, StringComparison.Ordinal) &&
            (hasExistingCustomer || lead.Customer is not null))
        {
            return ConversionDecision.Conflict(
                $"Cannot change LeadType from '{lead.LeadType}' to '{newLeadType}' because Lead {lead.LeadId} has already been converted to a customer.");
        }

        return ConversionDecision.Allow();
    }

    public static ConversionDecision EvaluateLeadArchive(
        Lead lead,
        bool hasExistingCustomer)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (hasExistingCustomer || lead.Customer is not null)
        {
            return ConversionDecision.Conflict(
                $"Cannot archive lead with ID {lead.LeadId} because it has already been converted to a customer.");
        }

        return ConversionDecision.Allow();
    }

    public static string BuildBaseCustomerCode(int leadId)
    {
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "leadId must be a positive integer.");
        }

        return $"CUST-{leadId:D5}";
    }

    public static string GenerateUniqueCustomerCode(
        int leadId,
        Func<string, bool> codeExists,
        Func<string>? suffixFactory = null,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(codeExists);

        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "maxAttempts must be at least 1.");
        }

        var baseCode = BuildBaseCustomerCode(leadId);
        if (!codeExists(baseCode))
        {
            return baseCode;
        }

        var buildSuffix = suffixFactory ?? (() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var rawSuffix = buildSuffix()?.Trim() ?? string.Empty;
            if (rawSuffix.Length == 0)
            {
                rawSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            }

            var candidate = $"{baseCode}-{rawSuffix}";
            if (candidate.Length > CustomerCodeMaxLength)
            {
                candidate = candidate[..CustomerCodeMaxLength];
            }

            if (!codeExists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique CustomerCode for Lead {leadId} after {maxAttempts} attempts.");
    }

    public static async Task<string> GenerateUniqueCustomerCodeAsync(
        TenantCRMdbContext db,
        int leadId,
        CancellationToken cancellationToken,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "maxAttempts must be at least 1.");
        }

        var baseCode = BuildBaseCustomerCode(leadId);
        var baseExists = await db.Customers
            .AsNoTracking()
            .AnyAsync(c => c.CustomerCode == baseCode, cancellationToken);

        if (!baseExists)
        {
            return baseCode;
        }

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var candidate = $"{baseCode}-{suffix}";
            if (candidate.Length > CustomerCodeMaxLength)
            {
                candidate = candidate[..CustomerCodeMaxLength];
            }

            var candidateExists = await db.Customers
                .AsNoTracking()
                .AnyAsync(c => c.CustomerCode == candidate, cancellationToken);

            if (!candidateExists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique CustomerCode for Lead {leadId} after {maxAttempts} attempts.");
    }

    public static UniqueConstraintConflictKind ClassifyUniqueConstraintConflict(string? sqlErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(sqlErrorMessage))
        {
            return UniqueConstraintConflictKind.Other;
        }

        if (sqlErrorMessage.Contains("UX_Customers_LeadId", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateLeadConversion;
        }

        if (sqlErrorMessage.Contains("UX_Customers_CustomerCode", StringComparison.OrdinalIgnoreCase))
        {
            return UniqueConstraintConflictKind.DuplicateCustomerCode;
        }

        return UniqueConstraintConflictKind.Other;
    }

    public static Customer CreateCustomerFromLead(
        Lead lead,
        string customerCode,
        string actingAgentUserId,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(lead);

        if (string.IsNullOrWhiteSpace(customerCode))
        {
            throw new ArgumentException("CustomerCode cannot be blank.", nameof(customerCode));
        }

        if (string.IsNullOrWhiteSpace(actingAgentUserId))
        {
            throw new ArgumentException("Acting Agent user ID cannot be blank.", nameof(actingAgentUserId));
        }

        var normalizedCode = customerCode.Trim();
        var normalizedActorId = actingAgentUserId.Trim();
        var normalizedTimestamp = utcNow.Kind switch
        {
            DateTimeKind.Utc => utcNow,
            DateTimeKind.Local => utcNow.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)
        };

        return new Customer
        {
            CustomerCode = normalizedCode,
            LeadId = lead.LeadId,
            CustomerType = lead.LeadType,
            FirstName = lead.FirstName,
            MiddleName = RealEstate.domain.PersonNameFormatter.NormalizeOptionalName(lead.MiddleName),
            LastName = lead.LastName,
            Email = lead.Email,
            PhoneNumber = lead.PhoneNumber,
            Notes = lead.Notes,
            AssignedAgentUserId = normalizedActorId,
            ConvertedByUserId = normalizedActorId,
            ConvertedAt = normalizedTimestamp,
            Status = CustomerStatuses.Active,
            CreatedAt = normalizedTimestamp,
            UpdatedAt = null
        };
    }

    public static IResult ToHttpResult(ConversionDecision decision)
    {
        if (decision.IsAllowed)
        {
            throw new InvalidOperationException("Cannot convert an allowed ConversionDecision into an error HTTP result.");
        }

        return decision.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => Results.Unauthorized(),
            StatusCodes.Status400BadRequest => Results.BadRequest(new { message = decision.ErrorMessage }),
            StatusCodes.Status403Forbidden => Results.Json(
                new { message = decision.ErrorMessage },
                statusCode: StatusCodes.Status403Forbidden),
            StatusCodes.Status404NotFound => Results.NotFound(new { message = decision.ErrorMessage }),
            StatusCodes.Status409Conflict => Results.Conflict(new { message = decision.ErrorMessage }),
            _ => Results.StatusCode(decision.StatusCode)
        };
    }

    public static async Task<IResult?> ValidateActingAgentEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IAuthenticatedUserAccessor? currentUser,
        CancellationToken cancellationToken)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            return Results.Unauthorized();
        }

        if (!currentUser.IsAgent)
        {
            return Results.Json(
                new { message = "Forbidden: only Agents can convert leads to customers." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();

        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUser.UserId)
            .Select(u => new
            {
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.LockoutEnabled,
                u.LockoutEnd,
                HasAgentRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (user.CompanyId != companyId || !user.IsActive)
        {
            return Results.Json(
                new { message = "Forbidden: Agent account is not active in this company." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.Json(
                new { message = "Forbidden: Agent account is currently locked out." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!user.HasAgentRole)
        {
            return Results.Json(
                new { message = $"Forbidden: user no longer holds the required '{AppRoles.Agent}' role." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return null;
    }
}
