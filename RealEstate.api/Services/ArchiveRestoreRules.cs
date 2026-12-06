using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized role authorization, ownership, parent/child hierarchy, and lifecycle
/// validation rules for viewing and restoring archived tenant records.
/// </summary>
internal static class ArchiveRestoreRules
{
    public static class ArchiveModules
    {
        public const string Properties = "Properties";
        public const string Leads = "Leads";
        public const string SalesOpportunities = "SalesOpportunities";
        public const string Offers = "Offers";

        public static readonly IReadOnlyList<string> All =
        [
            Properties,
            Leads,
            SalesOpportunities,
            Offers
        ];

        public static readonly IReadOnlyList<string> AgentAllowed =
        [
            Leads,
            SalesOpportunities,
            Offers
        ];

        public static bool TryNormalizeModule(string? raw, out string normalized)
        {
            var trimmed = raw?.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                foreach (var module in All)
                {
                    if (string.Equals(module, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        normalized = module;
                        return true;
                    }
                }
            }

            normalized = string.Empty;
            return false;
        }

        public static IReadOnlyList<string> GetAllowedModules(bool isAdmin) =>
            isAdmin ? All : AgentAllowed;
    }

    public sealed record RestoreDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static RestoreDecision Allow() => new(true, StatusCodes.Status200OK);
        public static RestoreDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);
        public static RestoreDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);
        public static RestoreDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);
        public static RestoreDecision NotFound(string message) =>
            new(false, StatusCodes.Status404NotFound, message);
        public static RestoreDecision Conflict(string message) =>
            new(false, StatusCodes.Status409Conflict, message);
    }

    public sealed class SalesOpportunityRestoreContext
    {
        public SalesOpportunity? Opportunity { get; init; }
        public Lead? ParentLead { get; init; }
        public Property? ParentProperty { get; init; }
        public bool HasCompetingActiveOpenForLeadAndProperty { get; init; }
        public bool HasCompetingActiveWonForProperty { get; init; }
        public bool HasActiveAcceptedOfferForOpportunity { get; init; }
    }

    public sealed class OfferRestoreContext
    {
        public SalesOpportunity? ParentOpportunity { get; init; }
        public Offer? Offer { get; init; }
        public Lead? GrandparentLead { get; init; }
        public Property? GrandparentProperty { get; init; }
        public bool HasCompetingActiveSubmittedOffer { get; init; }
        public bool HasCompetingActiveAcceptedOffer { get; init; }
        public bool HasCompetingActiveWonForProperty { get; init; }
    }

    public static RestoreDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return RestoreDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return RestoreDecision.Forbidden(
                "Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return RestoreDecision.Allow();
    }

    public static RestoreDecision AuthorizeArchivedListing(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? rawModule,
        out string? normalizedModule)
    {
        normalizedModule = null;

        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (!string.IsNullOrWhiteSpace(rawModule))
        {
            if (!ArchiveModules.TryNormalizeModule(rawModule, out var matched))
            {
                return RestoreDecision.BadRequest(
                    $"Unsupported module filter '{rawModule.Trim()}'. Supported archived-record modules: {string.Join(", ", ArchiveModules.All)}.");
            }

            normalizedModule = matched;

            if (!currentUser!.IsAdmin &&
                string.Equals(normalizedModule, ArchiveModules.Properties, StringComparison.Ordinal))
            {
                return RestoreDecision.Forbidden(
                    "Forbidden: Agents do not have permission to view or restore archived properties.");
            }
        }

        return RestoreDecision.Allow();
    }

    public static RestoreDecision EvaluatePropertyRestore(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Property? property)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (!currentUser!.IsAdmin)
        {
            return RestoreDecision.Forbidden(
                "Forbidden: Administrator role is required to restore archived properties.");
        }

        if (property is null)
        {
            return RestoreDecision.NotFound("Property does not exist.");
        }

        if (property.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Property with ID {property.PropertyId} is already active and cannot be restored.");
        }

        if (!PropertyListingStatuses.All.Any(s =>
                string.Equals(s, property.ListingStatus, StringComparison.Ordinal)))
        {
            return RestoreDecision.Conflict(
                $"Property with ID {property.PropertyId} has unsupported listing status '{property.ListingStatus}'.");
        }

        return RestoreDecision.Allow();
    }

    public static RestoreDecision EvaluateLeadRestore(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        Lead? lead)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        if (lead is null)
        {
            return RestoreDecision.NotFound("Lead does not exist.");
        }

        if (currentUser!.IsAgent &&
            !string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
        {
            return RestoreDecision.Forbidden(
                "Forbidden: you can only restore leads assigned to you.");
        }

        if (lead.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Lead with ID {lead.LeadId} is already active and cannot be restored.");
        }

        if (!LeadTypes.All.Any(t => string.Equals(t, lead.LeadType, StringComparison.Ordinal)))
        {
            return RestoreDecision.Conflict(
                $"Lead with ID {lead.LeadId} has unsupported LeadType '{lead.LeadType}'.");
        }

        if (!LeadStatuses.All.Any(s => string.Equals(s, lead.Status, StringComparison.Ordinal)))
        {
            return RestoreDecision.Conflict(
                $"Lead with ID {lead.LeadId} has unsupported Status '{lead.Status}'.");
        }

        return RestoreDecision.Allow();
    }

    public static RestoreDecision EvaluateSalesOpportunityRestore(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        SalesOpportunityRestoreContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        var opp = ctx.Opportunity;
        if (opp is null)
        {
            return RestoreDecision.NotFound("Sales opportunity does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            if (!string.Equals(opp.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return RestoreDecision.Forbidden(
                    "Forbidden: you can only restore sales opportunities assigned to you.");
            }

            if (ctx.ParentLead is not null &&
                !string.Equals(ctx.ParentLead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return RestoreDecision.Forbidden(
                    "Forbidden: you cannot restore a sales opportunity whose parent lead is not assigned to you.");
            }
        }

        if (opp.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Sales opportunity with ID {opp.SalesOpportunityId} is already active and cannot be restored.");
        }

        if (!SalesOpportunityStages.All.Any(s => string.Equals(s, opp.Stage, StringComparison.Ordinal)))
        {
            return RestoreDecision.Conflict(
                $"Sales opportunity with ID {opp.SalesOpportunityId} has unsupported stage '{opp.Stage}'.");
        }

        if (ctx.ParentLead is null || !ctx.ParentLead.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Cannot restore sales opportunity {opp.SalesOpportunityId} because parent Lead {opp.LeadId} is archived. Restore the lead first.");
        }

        if (!string.Equals(ctx.ParentLead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return RestoreDecision.Conflict(
                $"Cannot restore sales opportunity {opp.SalesOpportunityId} because parent Lead {opp.LeadId} is not a '{LeadTypes.Buyer}' lead.");
        }

        if (ctx.ParentProperty is null || !ctx.ParentProperty.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Cannot restore sales opportunity {opp.SalesOpportunityId} because parent Property {opp.PropertyId} is archived. Restore the property first.");
        }

        if (IsOpenStage(opp.Stage))
        {
            if (IsClosedOrLostLeadStatus(ctx.ParentLead.Status))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore open sales opportunity {opp.SalesOpportunityId} because parent Lead {opp.LeadId} has status '{ctx.ParentLead.Status}'.");
            }

            if (!IsApprovedOrPublishedPropertyStatus(ctx.ParentProperty.ListingStatus))
            {
                return RestoreDecision.Conflict(currentUser.IsAdmin
                    ? $"Cannot restore open sales opportunity {opp.SalesOpportunityId} because parent Property {opp.PropertyId} has listing status '{ctx.ParentProperty.ListingStatus}' (must be Approved or Published)."
                    : $"Cannot restore open sales opportunity {opp.SalesOpportunityId} because the linked property is not currently Approved or Published.");
            }

            if (ctx.HasCompetingActiveOpenForLeadAndProperty)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore open sales opportunity {opp.SalesOpportunityId} because an active open sales opportunity already exists for Lead {opp.LeadId} and Property {opp.PropertyId}.");
            }

            if (ctx.HasCompetingActiveWonForProperty)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore open sales opportunity {opp.SalesOpportunityId} because Property {opp.PropertyId} already has an active '{SalesOpportunityStages.Won}' sales opportunity.");
            }
        }
        else if (string.Equals(opp.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
        {
            if (ctx.HasCompetingActiveWonForProperty)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{SalesOpportunityStages.Won}' sales opportunity {opp.SalesOpportunityId} because Property {opp.PropertyId} already has another active '{SalesOpportunityStages.Won}' sales opportunity.");
            }

            if (!ctx.HasActiveAcceptedOfferForOpportunity)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{SalesOpportunityStages.Won}' sales opportunity {opp.SalesOpportunityId} without a matching active '{OfferStatuses.Accepted}' offer.");
            }
        }

        return RestoreDecision.Allow();
    }

    public static RestoreDecision EvaluateOfferRestore(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        OfferRestoreContext ctx,
        DateOnly todayUtc)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        var opp = ctx.ParentOpportunity;
        if (opp is null)
        {
            return RestoreDecision.NotFound("Sales opportunity does not exist.");
        }

        if (currentUser!.IsAgent)
        {
            if (!string.Equals(opp.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return RestoreDecision.Forbidden(
                    "Forbidden: you can only restore offers for sales opportunities assigned to you.");
            }

            if (ctx.GrandparentLead is not null &&
                !string.Equals(ctx.GrandparentLead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return RestoreDecision.Forbidden(
                    "Forbidden: you cannot restore an offer whose parent lead is not assigned to you.");
            }
        }

        var offer = ctx.Offer;
        if (offer is null || offer.SalesOpportunityId != opp.SalesOpportunityId)
        {
            return RestoreDecision.NotFound(
                $"Offer does not exist for sales opportunity {opp.SalesOpportunityId}.");
        }

        if (offer.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Offer with ID {offer.OfferId} is already active and cannot be restored.");
        }

        if (!OfferStatuses.All.Any(s => string.Equals(s, offer.Status, StringComparison.Ordinal)))
        {
            return RestoreDecision.Conflict(
                $"Offer with ID {offer.OfferId} has unsupported status '{offer.Status}'.");
        }

        if (!opp.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Cannot restore offer {offer.OfferId} because parent sales opportunity {opp.SalesOpportunityId} is archived. Restore the sales opportunity first.");
        }

        if (ctx.GrandparentLead is null || !ctx.GrandparentLead.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Cannot restore offer {offer.OfferId} because parent Lead {opp.LeadId} is archived. Restore the lead first.");
        }

        if (ctx.GrandparentProperty is null || !ctx.GrandparentProperty.IsActive)
        {
            return RestoreDecision.Conflict(
                $"Cannot restore offer {offer.OfferId} because parent Property {opp.PropertyId} is archived. Restore the property first.");
        }

        if (string.Equals(offer.Status, OfferStatuses.Draft, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
        {
            if (!IsOpenStage(opp.Stage))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{offer.Status}' offer {offer.OfferId} because parent sales opportunity {opp.SalesOpportunityId} is in '{opp.Stage}' stage.");
            }

            if (!string.Equals(ctx.GrandparentLead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore offer {offer.OfferId} because parent Lead {opp.LeadId} is not a '{LeadTypes.Buyer}' lead.");
            }

            if (IsClosedOrLostLeadStatus(ctx.GrandparentLead.Status))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{offer.Status}' offer {offer.OfferId} because parent Lead {opp.LeadId} has status '{ctx.GrandparentLead.Status}'.");
            }

            if (!IsApprovedOrPublishedPropertyStatus(ctx.GrandparentProperty.ListingStatus))
            {
                return RestoreDecision.Conflict(currentUser.IsAdmin
                    ? $"Cannot restore '{offer.Status}' offer {offer.OfferId} because linked Property {opp.PropertyId} has listing status '{ctx.GrandparentProperty.ListingStatus}' (must be Approved or Published)."
                    : $"Cannot restore '{offer.Status}' offer {offer.OfferId} because the linked property is not currently Approved or Published.");
            }

            if (ctx.HasCompetingActiveWonForProperty)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{offer.Status}' offer {offer.OfferId} because Property {opp.PropertyId} already has an active '{SalesOpportunityStages.Won}' sales opportunity.");
            }

            if (string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
            {
                if (ctx.HasCompetingActiveSubmittedOffer)
                {
                    return RestoreDecision.Conflict(
                        $"Cannot restore '{OfferStatuses.Submitted}' offer {offer.OfferId} because sales opportunity {opp.SalesOpportunityId} already has an active '{OfferStatuses.Submitted}' offer.");
                }

                if (offer.ExpirationDate.HasValue && offer.ExpirationDate.Value < todayUtc)
                {
                    return RestoreDecision.Conflict(
                        $"Cannot restore '{OfferStatuses.Submitted}' offer {offer.OfferId} because its ExpirationDate ({offer.ExpirationDate.Value:yyyy-MM-dd}) has already passed.");
                }
            }
        }
        else if (string.Equals(offer.Status, OfferStatuses.Accepted, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(opp.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{OfferStatuses.Accepted}' offer {offer.OfferId} because parent sales opportunity {opp.SalesOpportunityId} has stage '{opp.Stage}' instead of '{SalesOpportunityStages.Won}'.");
            }

            if (ctx.HasCompetingActiveAcceptedOffer)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore '{OfferStatuses.Accepted}' offer {offer.OfferId} because sales opportunity {opp.SalesOpportunityId} already has an active '{OfferStatuses.Accepted}' offer.");
            }
        }
        else
        {
            // Rejected, Withdrawn, Expired
            if (string.Equals(opp.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore offer {offer.OfferId} because parent sales opportunity {opp.SalesOpportunityId} is closed as '{SalesOpportunityStages.Won}' and its offer history is locked.");
            }

            if (string.Equals(opp.Stage, SalesOpportunityStages.Cancelled, StringComparison.OrdinalIgnoreCase) &&
                offer.SubmittedAt.HasValue)
            {
                return RestoreDecision.Conflict(
                    $"Cannot restore offer {offer.OfferId} with formal submission history onto a '{SalesOpportunityStages.Cancelled}' sales opportunity.");
            }
        }

        return RestoreDecision.Allow();
    }

    public static void ApplyRestore(Property property, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(property);
        property.IsActive = true;
        property.UpdatedAt = utcNow;
    }

    public static void ApplyRestore(Lead lead, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(lead);
        lead.IsActive = true;
        lead.UpdatedAt = utcNow;
    }

    public static void ApplyRestore(SalesOpportunity opportunity, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(opportunity);
        opportunity.IsActive = true;
        opportunity.UpdatedAt = utcNow;
    }

    public static void ApplyRestore(Offer offer, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(offer);
        offer.IsActive = true;
        offer.UpdatedAt = utcNow;
    }

    public static IResult ToHttpResult(RestoreDecision decision)
    {
        if (decision.IsAllowed)
        {
            throw new InvalidOperationException("Cannot convert an allowed RestoreDecision into an error HTTP result.");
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

    public static async Task<IResult?> ValidateActingUserEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IAuthenticatedUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return Results.Unauthorized();
        }

        var requiredRole = currentUser.IsAdmin ? AppRoles.Admin : AppRoles.Agent;
        var normalizedRole = requiredRole.ToUpperInvariant();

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
                HasExpectedRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedRole || r.Name == requiredRole)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (user.CompanyId != companyId || !user.IsActive)
        {
            return Results.Json(
                new { message = "Forbidden: user account is not active in this company." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.Json(
                new { message = "Forbidden: user account is currently locked out." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!user.HasExpectedRole)
        {
            return Results.Json(
                new { message = $"Forbidden: user no longer holds the required '{requiredRole}' role." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return null;
    }

    private static bool IsOpenStage(string? stage) =>
        SalesOpportunityStages.Open.Any(s => string.Equals(s, stage, StringComparison.OrdinalIgnoreCase));

    private static bool IsClosedOrLostLeadStatus(string? status) =>
        string.Equals(status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase);

    private static bool IsApprovedOrPublishedPropertyStatus(string? listingStatus) =>
        string.Equals(listingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(listingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase);
}
