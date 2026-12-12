using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class PropertyEndpoints
{
    internal static readonly SerializableTransactionOptions SerializableTransactionConfig =
        SerializableTransactionOptions.ForEntity("property");
    private sealed class ValidatedPropertyInput
    {
        public required string PropertyName { get; init; }
        public required string PropertyType { get; init; }
        public required string Address { get; init; }
        public required decimal Price { get; init; }
        public string? Description { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public int? SellerLeadId { get; init; }
        public required bool RequiresRepresentativeAuthorization { get; init; }
    }

    public static IEndpointRouteBuilder MapPropertyEndpoints(this IEndpointRouteBuilder app)
    {
        var properties = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}/properties")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a property as Draft (Admin only; Serializable transaction)
        properties.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            CreatePropertyRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidatePropertyInput(
                request.PropertyName,
                request.PropertyType,
                request.Address,
                request.Price,
                request.Description,
                request.AssignedAgentUserId,
                request.SellerLeadId,
                request.RequiresRepresentativeAuthorization);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            if (input!.AssignedAgentUserId is not null)
            {
                var agentError = await ValidateAgentEligibilityAsync(
                    masterDb,
                    companyId,
                    input.AssignedAgentUserId,
                    cancellationToken);

                if (agentError is not null)
                {
                    return agentError;
                }
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    if (input.SellerLeadId.HasValue)
                    {
                        var sellerValidationError = await ValidateSellerLeadAssociationAsync(
                            db,
                            input.SellerLeadId.Value,
                            ct);

                        if (sellerValidationError is not null)
                        {
                            await transaction.RollbackAsync(ct);
                            return sellerValidationError;
                        }
                    }

                    var propertyCode = await recordCodeGenerator.GenerateNextCodeAsync(
                        db,
                        currentUser.CompanyId!.Value,
                        RecordCodePrefixes.Property,
                        ct);

                    var property = new Property
                    {
                        PropertyCode = propertyCode,
                        PropertyName = input.PropertyName,
                        PropertyType = input.PropertyType,
                        Address = input.Address,
                        Price = input.Price,
                        Description = input.Description,
                        AssignedAgentUserId = input.AssignedAgentUserId,
                        SellerLeadId = input.SellerLeadId,
                        RequiresRepresentativeAuthorization = input.RequiresRepresentativeAuthorization,
                        ListingStatus = PropertyListingStatuses.Draft,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    db.Properties.Add(property);

                    try
                    {
                        await db.SaveChangesAsync(ct);
                    }
                    catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                    {
                        await transaction.RollbackAsync(ct);
                        db.ChangeTracker.Clear();

                        return Results.Conflict(new
                        {
                            message = $"A property with PropertyCode '{property.PropertyCode}' already exists."
                        });
                    }

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyCreated,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Created property listing '{property.PropertyCode} — {property.PropertyName}'.",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["PropertyCode"] = property.PropertyCode,
                                ["PropertyName"] = property.PropertyName,
                                ["PropertyType"] = property.PropertyType,
                                ["Address"] = property.Address,
                                ["Price"] = property.Price,
                                ["Description"] = property.Description,
                                ["AssignedAgentUserId"] = property.AssignedAgentUserId,
                                ["SellerLeadId"] = property.SellerLeadId,
                                ["RequiresRepresentativeAuthorization"] = property.RequiresRepresentativeAuthorization,
                                ["ListingStatus"] = property.ListingStatus,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    var location =
                        $"/companies/{companyId}/databases/{companyDatabaseId}/properties/{property.PropertyId}";

                    await transaction.CommitAsync(ct);

                    return Results.Created(location, response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 2. Retrieve active properties (Admin: all active statuses; Agent: active Approved/Published only; archived excluded)
        properties.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? listingStatus,
            string? propertyType,
            bool? isActive,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            if (isActive == false)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["isActive"] = "Archived properties do not appear in normal property listings."
                    }
                });
            }

            var filterErrors = new Dictionary<string, string>();

            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(listingStatus))
            {
                matchedStatus = MatchListingStatus(listingStatus);
                if (matchedStatus is null)
                {
                    filterErrors["listingStatus"] =
                        $"listingStatus must be one of: {string.Join(", ", PropertyListingStatuses.All)}.";
                }
            }

            var trimmedPropertyType = TrimOrNull(propertyType);
            if (trimmedPropertyType is not null && trimmedPropertyType.Length > 50)
            {
                filterErrors["propertyType"] = "propertyType cannot exceed 50 characters.";
            }

            if (filterErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = filterErrors });
            }

            if (currentUser.IsAgent && matchedStatus is not null && !IsAgentVisibleStatus(matchedStatus))
            {
                return Forbidden(
                    $"Agents may only view active properties with ListingStatus '{PropertyListingStatuses.Approved}' or '{PropertyListingStatuses.Published}'.");
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.Properties
                .AsNoTracking()
                .Where(p => p.IsActive);

            if (currentUser.IsAgent)
            {
                query = query.Where(p =>
                    p.ListingStatus == PropertyListingStatuses.Approved ||
                    p.ListingStatus == PropertyListingStatuses.Published);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(p => p.ListingStatus == matchedStatus);
            }

            if (trimmedPropertyType is not null)
            {
                query = query.Where(p => p.PropertyType == trimmedPropertyType);
            }

            var propertyList = await query
                .OrderBy(p => p.PropertyId)
                .ToListAsync(cancellationToken);

            return Results.Ok(propertyList.Select(ToResponse));
        });

        // 3. Retrieve an active property by ID (Admin: any active status; Agent: active Approved/Published only)
        properties.MapGet("/{propertyId:int}", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var property = await db.Properties
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.PropertyId == propertyId && p.IsActive, cancellationToken);

            if (property is null || (currentUser.IsAgent && !IsAgentVisibleStatus(property.ListingStatus)))
            {
                return Results.NotFound(new
                {
                    message = $"Property with ID {propertyId} does not exist."
                });
            }

            return Results.Ok(ToResponse(property));
        });

        // 4. Update editable property fields according to workflow state rules (Admin only; Serializable transaction)
        properties.MapPut("/{propertyId:int}", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            UpdatePropertyRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidatePropertyInput(
                request.PropertyName,
                request.PropertyType,
                request.Address,
                request.Price,
                request.Description,
                request.AssignedAgentUserId,
                request.SellerLeadId,
                request.RequiresRepresentativeAuthorization);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            if (input!.AssignedAgentUserId is not null)
            {
                var agentError = await ValidateAgentEligibilityAsync(
                    masterDb,
                    companyId,
                    input.AssignedAgentUserId,
                    cancellationToken);

                if (agentError is not null)
                {
                    return agentError;
                }
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be edited."
                        });
                    }

                    if (string.Equals(property.ListingStatus, PropertyListingStatuses.PendingReview, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} cannot be edited while in '{PropertyListingStatuses.PendingReview}' status."
                        });
                    }

                    if (string.Equals(property.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} cannot be edited while '{PropertyListingStatuses.Published}'. Unpublish the listing before editing."
                        });
                    }

                    var isApprovedResetToDraft = string.Equals(
                        property.ListingStatus,
                        PropertyListingStatuses.Approved,
                        StringComparison.OrdinalIgnoreCase);

                    if (isApprovedResetToDraft)
                    {
                        var blockingError = await ValidateNoBlockingDownstreamRecordsAsync(
                            db,
                            propertyId,
                            actionVerb: "reset to Draft",
                            ct);

                        if (blockingError is not null)
                        {
                            await transaction.RollbackAsync(ct);
                            return blockingError;
                        }
                    }

                    if (input.SellerLeadId.HasValue)
                    {
                        var sellerValidationError = await ValidateSellerLeadAssociationAsync(
                            db,
                            input.SellerLeadId.Value,
                            ct);

                        if (sellerValidationError is not null)
                        {
                            await transaction.RollbackAsync(ct);
                            return sellerValidationError;
                        }
                    }

                    if (property.SellerLeadId.HasValue && input.SellerLeadId != property.SellerLeadId)
                    {
                        bool hasPropertyScopedDocs = await db.CustomerDocuments
                            .AsNoTracking()
                            .AnyAsync(d => d.PropertyId == propertyId, ct);

                        if (hasPropertyScopedDocs)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot change or remove SellerLeadId on property {propertyId} because property-specific Seller documents are already attached to it."
                            });
                        }
                    }

                    var oldSnapshot = new Dictionary<string, object?>
                    {
                        ["PropertyCode"] = property.PropertyCode,
                        ["PropertyName"] = property.PropertyName,
                        ["PropertyType"] = property.PropertyType,
                        ["Address"] = property.Address,
                        ["Price"] = property.Price,
                        ["Description"] = property.Description,
                        ["AssignedAgentUserId"] = property.AssignedAgentUserId,
                        ["SellerLeadId"] = property.SellerLeadId,
                        ["RequiresRepresentativeAuthorization"] = property.RequiresRepresentativeAuthorization,
                        ["ListingStatus"] = property.ListingStatus,
                    };

                    // PropertyCode is immutable once generated.
                    property.PropertyName = input.PropertyName;
                    property.PropertyType = input.PropertyType;
                    property.Address = input.Address;
                    property.Price = input.Price;
                    property.Description = input.Description;
                    property.AssignedAgentUserId = input.AssignedAgentUserId;
                    property.SellerLeadId = input.SellerLeadId;
                    property.RequiresRepresentativeAuthorization = input.RequiresRepresentativeAuthorization;

                    // Editing an Approved or Unpublished listing resets it to Draft and clears prior approval/publication metadata.
                    // Draft remains Draft; Rejected remains Rejected until resubmission.
                    if (isApprovedResetToDraft ||
                        string.Equals(property.ListingStatus, PropertyListingStatuses.Unpublished, StringComparison.OrdinalIgnoreCase))
                    {
                        property.ListingStatus = PropertyListingStatuses.Draft;
                        property.SubmittedForReviewAt = null;
                        property.ReviewedByUserId = null;
                        property.ReviewedAt = null;
                        property.ReviewNotes = null;
                        property.RejectionReason = null;
                        property.PublishedAt = null;
                    }

                    property.UpdatedAt = DateTime.UtcNow;

                    try
                    {
                        await db.SaveChangesAsync(ct);
                    }
                    catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                    {
                        await transaction.RollbackAsync(ct);
                        db.ChangeTracker.Clear();

                        return Results.Conflict(new
                        {
                            message = $"Unable to save changes to property listing '{property.PropertyCode}' due to a database constraint conflict."
                        });
                    }

                    var newSnapshot = new Dictionary<string, object?>
                    {
                        ["PropertyCode"] = property.PropertyCode,
                        ["PropertyName"] = property.PropertyName,
                        ["PropertyType"] = property.PropertyType,
                        ["Address"] = property.Address,
                        ["Price"] = property.Price,
                        ["Description"] = property.Description,
                        ["AssignedAgentUserId"] = property.AssignedAgentUserId,
                        ["SellerLeadId"] = property.SellerLeadId,
                        ["RequiresRepresentativeAuthorization"] = property.RequiresRepresentativeAuthorization,
                        ["ListingStatus"] = property.ListingStatus,
                    };

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyUpdated,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Updated property listing '{property.PropertyCode} — {property.PropertyName}'.",
                            OldValues: oldSnapshot,
                            NewValues: newSnapshot),
                        ct);
                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 5. Submit a Draft or Rejected property for review (Draft | Rejected -> PendingReview; Admin only; Serializable transaction)
        properties.MapPatch("/{propertyId:int}/submit-for-review", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be submitted for review."
                        });
                    }

                    var canSubmit =
                        string.Equals(property.ListingStatus, PropertyListingStatuses.Draft, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(property.ListingStatus, PropertyListingStatuses.Rejected, StringComparison.OrdinalIgnoreCase);

                    if (!canSubmit)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot submit property with ID {propertyId} for review from status '{property.ListingStatus}'. Allowed source statuses: {PropertyListingStatuses.Draft}, {PropertyListingStatuses.Rejected}."
                        });
                    }

                    var previousStatus = property.ListingStatus;
                    var now = DateTime.UtcNow;
                    property.ListingStatus = PropertyListingStatuses.PendingReview;
                    property.SubmittedForReviewAt = now;

                    // Clear obsolete review metadata when submitting/resubmitting for review.
                    property.ReviewedByUserId = null;
                    property.ReviewedAt = null;
                    property.ReviewNotes = null;
                    property.RejectionReason = null;

                    property.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertySubmittedForReview,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Submitted property '{property.PropertyCode}' for review.",
                            OldValues: new Dictionary<string, object?> { ["ListingStatus"] = previousStatus },
                            NewValues: new Dictionary<string, object?> { ["ListingStatus"] = property.ListingStatus }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 6. Approve a property listing under review (PendingReview -> Approved; Admin only; reviewer derived from claims; Serializable transaction)
        properties.MapPatch("/{propertyId:int}/approve", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApprovePropertyRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var suppliedReviewerId = TrimOrNull(request?.ReviewedByUserId);
            if (suppliedReviewerId is not null &&
                !string.Equals(suppliedReviewerId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("ReviewedByUserId cannot differ from the authenticated Administrator's user ID.");
            }

            var reviewerId = currentUser.UserId!;
            var errors = new Dictionary<string, string>();
            var reviewNotes = TrimOrNull(request?.ReviewNotes);

            if (reviewNotes is not null && reviewNotes.Length > 1000)
            {
                errors["ReviewNotes"] = "ReviewNotes cannot exceed 1000 characters.";
            }

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var reviewerError = await ValidateReviewerEligibilityAsync(
                masterDb,
                companyId,
                reviewerId,
                cancellationToken);

            if (reviewerError is not null)
            {
                return reviewerError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be approved."
                        });
                    }

                    if (!string.Equals(property.ListingStatus, PropertyListingStatuses.PendingReview, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot approve property with ID {propertyId} from status '{property.ListingStatus}'. Property must be in '{PropertyListingStatuses.PendingReview}' status."
                        });
                    }

                    var sellerDocGateError = await ValidateSellerPropertyVerificationGateAsync(db, property, ct);
                    if (sellerDocGateError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return sellerDocGateError;
                    }

                    var oldStatus = property.ListingStatus;
                    var now = DateTime.UtcNow;
                    property.ListingStatus = PropertyListingStatuses.Approved;
                    property.ReviewedByUserId = reviewerId;
                    property.ReviewedAt = now;
                    property.ReviewNotes = reviewNotes;
                    property.RejectionReason = null;
                    property.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyApproved,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Approved property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?> { ["ListingStatus"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["ListingStatus"] = property.ListingStatus,
                                ["ReviewNotes"] = property.ReviewNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 7. Reject a property listing under review (PendingReview -> Rejected; Admin only; reviewer derived from claims; Serializable transaction)
        properties.MapPatch("/{propertyId:int}/reject", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            RejectPropertyRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var suppliedReviewerId = TrimOrNull(request.ReviewedByUserId);
            if (suppliedReviewerId is not null &&
                !string.Equals(suppliedReviewerId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("ReviewedByUserId cannot differ from the authenticated Administrator's user ID.");
            }

            var reviewerId = currentUser.UserId!;
            var errors = new Dictionary<string, string>();
            var rejectionReason = TrimOrNull(request.RejectionReason);
            var reviewNotes = TrimOrNull(request.ReviewNotes);

            if (rejectionReason is null)
            {
                errors["RejectionReason"] = "RejectionReason is required when rejecting a property listing.";
            }
            else if (rejectionReason.Length > 1000)
            {
                errors["RejectionReason"] = "RejectionReason cannot exceed 1000 characters.";
            }

            if (reviewNotes is not null && reviewNotes.Length > 1000)
            {
                errors["ReviewNotes"] = "ReviewNotes cannot exceed 1000 characters.";
            }

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var reviewerError = await ValidateReviewerEligibilityAsync(
                masterDb,
                companyId,
                reviewerId,
                cancellationToken);

            if (reviewerError is not null)
            {
                return reviewerError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be rejected."
                        });
                    }

                    if (!string.Equals(property.ListingStatus, PropertyListingStatuses.PendingReview, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot reject property with ID {propertyId} from status '{property.ListingStatus}'. Property must be in '{PropertyListingStatuses.PendingReview}' status."
                        });
                    }

                    var oldStatus = property.ListingStatus;
                    var now = DateTime.UtcNow;
                    property.ListingStatus = PropertyListingStatuses.Rejected;
                    property.ReviewedByUserId = reviewerId;
                    property.ReviewedAt = now;
                    property.RejectionReason = rejectionReason;
                    property.ReviewNotes = reviewNotes;
                    property.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyRejected,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Rejected property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?> { ["ListingStatus"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["ListingStatus"] = property.ListingStatus,
                                ["RejectionReason"] = property.RejectionReason,
                                ["ReviewNotes"] = property.ReviewNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 8. Publish an Approved or Unpublished property listing (Approved | Unpublished -> Published; Admin only; Serializable transaction)
        properties.MapPatch("/{propertyId:int}/publish", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be published."
                        });
                    }

                    var canPublish =
                        string.Equals(property.ListingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(property.ListingStatus, PropertyListingStatuses.Unpublished, StringComparison.OrdinalIgnoreCase);

                    if (!canPublish)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot publish property with ID {propertyId} from status '{property.ListingStatus}'. Allowed source statuses: {PropertyListingStatuses.Approved}, {PropertyListingStatuses.Unpublished}."
                        });
                    }

                    var sellerDocGateError = await ValidateSellerPropertyVerificationGateAsync(db, property, ct);
                    if (sellerDocGateError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return sellerDocGateError;
                    }

                    var oldStatus = property.ListingStatus;
                    var now = DateTime.UtcNow;
                    property.ListingStatus = PropertyListingStatuses.Published;
                    property.PublishedAt = now;
                    property.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyPublished,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Published property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?> { ["ListingStatus"] = oldStatus },
                            NewValues: new Dictionary<string, object?> { ["ListingStatus"] = property.ListingStatus }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 9. Unpublish a Published property listing (Published -> Unpublished; Admin only; Serializable with downstream guards)
        properties.MapPatch("/{propertyId:int}/unpublish", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Property with ID {propertyId} is archived and cannot be unpublished."
                        });
                    }

                    if (!string.Equals(property.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot unpublish property with ID {propertyId} from status '{property.ListingStatus}'. Property must be in '{PropertyListingStatuses.Published}' status."
                        });
                    }

                    var blockingError = await ValidateNoBlockingDownstreamRecordsAsync(
                        db,
                        propertyId,
                        actionVerb: "unpublish",
                        ct);

                    if (blockingError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return blockingError;
                    }

                    var oldStatus = property.ListingStatus;
                    property.ListingStatus = PropertyListingStatuses.Unpublished;
                    property.PublishedAt = null;
                    property.UpdatedAt = DateTime.UtcNow;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyUnpublished,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Unpublished property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?> { ["ListingStatus"] = oldStatus },
                            NewValues: new Dictionary<string, object?> { ["ListingStatus"] = property.ListingStatus }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 10. Soft-archive a property record (replaces permanent DELETE; Admin only; Serializable with downstream guards)
        properties.MapPatch("/{propertyId:int}/archive", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    if (property is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {propertyId} does not exist."
                        });
                    }

                    if (!property.IsActive)
                    {
                        var alreadyArchivedResponse = ToResponse(property);
                        await transaction.RollbackAsync(ct);
                        return Results.Ok(alreadyArchivedResponse);
                    }

                    var blockingError = await ValidateNoBlockingDownstreamRecordsAsync(
                        db,
                        propertyId,
                        actionVerb: "archive",
                        ct);

                    if (blockingError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return blockingError;
                    }

                    var oldStatus = property.ListingStatus;
                    property.IsActive = false;

                    // Ensure an archived property does not remain in the live Published state.
                    if (string.Equals(property.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase))
                    {
                        property.ListingStatus = PropertyListingStatuses.Unpublished;
                        property.PublishedAt = null;
                    }

                    property.UpdatedAt = DateTime.UtcNow;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyArchived,
                            AuditEntityTypes.Property,
                            property.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Archived property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?>
                            {
                                ["IsActive"] = true,
                                ["ListingStatus"] = oldStatus,
                            },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["IsActive"] = false,
                                ["ListingStatus"] = property.ListingStatus,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 11. Restore an archived property record (IsActive = true; Admin only; preserves status/history/ownership; Serializable transaction)
        properties.MapPatch("/{propertyId:int}/restore", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and propertyId must be positive integers."
                });
            }

            var userError = await ArchiveRestoreRules.ValidateActingUserEligibilityAsync(
                masterDb, companyId, currentUser, cancellationToken);
            if (userError is not null)
            {
                return userError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var property = await db.Properties
                        .FirstOrDefaultAsync(p => p.PropertyId == propertyId, ct);

                    var decision = ArchiveRestoreRules.EvaluatePropertyRestore(currentUser, companyId, property);
                    if (!decision.IsAllowed)
                    {
                        await transaction.RollbackAsync(ct);
                        return ArchiveRestoreRules.ToHttpResult(decision);
                    }

                    ArchiveRestoreRules.ApplyRestore(property!, DateTime.UtcNow);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.PropertyRestored,
                            AuditEntityTypes.Property,
                            property!.PropertyId.ToString(),
                            $"{property.PropertyCode} — {property.PropertyName}",
                            $"Restored archived property listing '{property.PropertyCode}'.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = false },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = true }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(property!);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        return app;
    }

    private static IResult? VerifyCompanyMemberAccess(
        IAuthenticatedUserAccessor currentUser,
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
            return Forbidden("Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return null;
    }

    private static IResult? VerifyAdminAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        var memberError = VerifyCompanyMemberAccess(currentUser, routeCompanyId);
        if (memberError is not null)
        {
            return memberError;
        }

        if (!currentUser.IsAdmin)
        {
            return Forbidden("Forbidden: Administrator role is required for this property operation.");
        }

        return null;
    }

    private static bool IsAgentVisibleStatus(string? listingStatus) =>
        string.Equals(listingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(listingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase);

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult?> ValidateNoBlockingDownstreamRecordsAsync(
        TenantCRMdbContext db,
        int propertyId,
        string actionVerb,
        CancellationToken cancellationToken)
    {
        var hasActiveWonOpportunity = await db.SalesOpportunities
            .AsNoTracking()
            .AnyAsync(
                so => so.PropertyId == propertyId
                   && so.IsActive
                   && so.Stage == SalesOpportunityStages.Won,
                cancellationToken);

        if (hasActiveWonOpportunity)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} property with ID {propertyId} because it has an active '{SalesOpportunityStages.Won}' sales opportunity."
            });
        }

        var hasActiveOpenOpportunity = await db.SalesOpportunities
            .AsNoTracking()
            .AnyAsync(
                so => so.PropertyId == propertyId
                   && so.IsActive
                   && SalesOpportunityStages.Open.Contains(so.Stage),
                cancellationToken);

        if (hasActiveOpenOpportunity)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} property with ID {propertyId} because it has an active open sales opportunity."
            });
        }

        var hasActiveSubmittedOffer = await db.Offers
            .AsNoTracking()
            .AnyAsync(
                o => o.SalesOpportunity.PropertyId == propertyId
                  && o.IsActive
                  && o.Status == OfferStatuses.Submitted,
                cancellationToken);

        if (hasActiveSubmittedOffer)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} property with ID {propertyId} because it has an active '{OfferStatuses.Submitted}' offer."
            });
        }

        var hasActiveViewingAppointment = await db.ViewingAppointments
            .AsNoTracking()
            .AnyAsync(
                va => va.PropertyId == propertyId
                   && (va.Status == ViewingAppointmentStatuses.Scheduled ||
                       va.Status == ViewingAppointmentStatuses.Confirmed),
                cancellationToken);

        if (hasActiveViewingAppointment)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} property with ID {propertyId} because it has an active '{ViewingAppointmentStatuses.Scheduled}' or '{ViewingAppointmentStatuses.Confirmed}' viewing appointment."
            });
        }

        return null;
    }

    // Verifies that AssignedAgentUserId exists in MasterCRM, belongs to companyId,
    // is active, is not currently locked out, and holds the Agent role.
    private static async Task<IResult?> ValidateAgentEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string agentUserId,
        CancellationToken cancellationToken)
    {
        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();

        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == agentUserId)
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
            return Results.NotFound(new
            {
                message = $"Agent user with ID '{agentUserId}' does not exist."
            });
        }

        if (user.CompanyId != companyId)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for property assignment."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for property assignment."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for property assignment."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for property assignment."
            });
        }

        return null;
    }

    // Verifies that ReviewedByUserId exists in MasterCRM, belongs to companyId,
    // is active, is not currently locked out, and holds the Admin role.
    private static async Task<IResult?> ValidateReviewerEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string reviewerUserId,
        CancellationToken cancellationToken)
    {
        var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();

        var reviewer = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == reviewerUserId)
            .Select(u => new
            {
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.LockoutEnabled,
                u.LockoutEnd,
                HasAdminRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAdminRole ||
                         r.Name == AppRoles.Admin)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (reviewer is null)
        {
            return Results.NotFound(new
            {
                message = $"Reviewer user with ID '{reviewerUserId}' does not exist."
            });
        }

        if (reviewer.CompanyId != companyId)
        {
            return Results.BadRequest(new
            {
                message = $"User '{reviewerUserId}' does not belong to Company {companyId} and cannot review property listings."
            });
        }

        if (!reviewer.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{reviewerUserId}' is inactive and cannot review property listings."
            });
        }

        if (reviewer.LockoutEnabled && reviewer.LockoutEnd.HasValue && reviewer.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{reviewerUserId}' is currently locked out and cannot review property listings."
            });
        }

        if (!reviewer.HasAdminRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{reviewerUserId}' must have the '{AppRoles.Admin}' role to approve or reject property listings."
            });
        }

        return null;
    }

    private static async Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        ITenantDbContextFactory tenantDbContextFactory,
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken)
    {
        try
        {
            var tenantDb = await tenantDbContextFactory.CreateDbContextAsync(
                companyId,
                companyDatabaseId,
                cancellationToken);

            return (tenantDb, null);
        }
        catch (TenantAuthenticationRequiredException)
        {
            return (null, Results.Unauthorized());
        }
        catch (TenantAccessForbiddenException)
        {
            return (null, Forbidden("Forbidden: you do not have permission to access resources belonging to another company."));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("No active tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.NotFound(new
            {
                message = "The requested tenant database registration does not exist or is inactive."
            }));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Multiple active tenant database registrations", StringComparison.Ordinal))
        {
            return (null, Results.BadRequest(new
            {
                message = "Multiple active tenant database registrations exist for this company. Specify an explicit companyDatabaseId."
            }));
        }
        catch (TenantConfigurationException)
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("is not configured under", StringComparison.Ordinal) ||
                                                   ex.Message.Contains("is missing on tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException)
        {
            return (null, Results.BadRequest(new
            {
                message = "Unable to resolve the target tenant database request."
            }));
        }
    }

    private static (ValidatedPropertyInput? Input, Dictionary<string, string> Errors) ValidatePropertyInput(
        string? rawPropertyName,
        string? rawPropertyType,
        string? rawAddress,
        decimal? rawPrice,
        string? rawDescription,
        string? rawAssignedAgentUserId,
        int? rawSellerLeadId,
        bool? rawRequiresRepresentativeAuthorization)
    {
        var errors = new Dictionary<string, string>();

        var propertyName = rawPropertyName?.Trim() ?? string.Empty;
        var propertyType = rawPropertyType?.Trim() ?? string.Empty;
        var address = rawAddress?.Trim() ?? string.Empty;
        var description = TrimOrNull(rawDescription);
        var assignedAgentUserId = TrimOrNull(rawAssignedAgentUserId);

        if (propertyName.Length == 0)
        {
            errors["PropertyName"] = "PropertyName is required.";
        }
        else if (propertyName.Length > 200)
        {
            errors["PropertyName"] = "PropertyName cannot exceed 200 characters.";
        }

        if (propertyType.Length == 0)
        {
            errors["PropertyType"] = "PropertyType is required.";
        }
        else if (propertyType.Length > 50)
        {
            errors["PropertyType"] = "PropertyType cannot exceed 50 characters.";
        }

        if (address.Length == 0)
        {
            errors["Address"] = "Address is required.";
        }
        else if (address.Length > 300)
        {
            errors["Address"] = "Address cannot exceed 300 characters.";
        }

        if (!rawPrice.HasValue)
        {
            errors["Price"] = "Price is required.";
        }
        else if (rawPrice.Value <= 0)
        {
            errors["Price"] = "Price must be greater than zero.";
        }
        else if (rawPrice.Value >= 10_000_000_000_000_000m)
        {
            errors["Price"] = "Price is too large.";
        }
        else if (decimal.Round(rawPrice.Value, 2) != rawPrice.Value)
        {
            errors["Price"] = "Price cannot have more than 2 decimal places.";
        }

        if (description is not null && description.Length > 2000)
        {
            errors["Description"] = "Description cannot exceed 2000 characters.";
        }

        if (assignedAgentUserId is not null && assignedAgentUserId.Length > 450)
        {
            errors["AssignedAgentUserId"] = "AssignedAgentUserId cannot exceed 450 characters.";
        }

        if (rawSellerLeadId.HasValue && rawSellerLeadId.Value <= 0)
        {
            errors["SellerLeadId"] = "SellerLeadId must be a positive integer.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedPropertyInput
        {
            PropertyName = propertyName,
            PropertyType = propertyType,
            Address = address,
            Price = rawPrice!.Value,
            Description = description,
            AssignedAgentUserId = assignedAgentUserId,
            SellerLeadId = rawSellerLeadId,
            RequiresRepresentativeAuthorization = rawRequiresRepresentativeAuthorization ?? false
        }, errors);
    }

    private static async Task<IResult?> ValidateSellerLeadAssociationAsync(
        TenantCRMdbContext db,
        int sellerLeadId,
        CancellationToken cancellationToken)
    {
        var sellerLead = await db.Leads
            .AsNoTracking()
            .Where(l => l.LeadId == sellerLeadId)
            .Select(l => new { l.LeadId, l.LeadType, l.IsActive })
            .FirstOrDefaultAsync(cancellationToken);

        if (sellerLead is null || !sellerLead.IsActive)
        {
            return Results.NotFound(new
            {
                message = $"Seller Lead with ID {sellerLeadId} does not exist or is inactive."
            });
        }

        if (!string.Equals(sellerLead.LeadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new
            {
                message = "Validation failed.",
                errors = new Dictionary<string, string>
                {
                    ["SellerLeadId"] = $"Lead {sellerLeadId} has LeadType '{sellerLead.LeadType}'. Only Seller leads can be linked to a property listing."
                }
            });
        }

        return null;
    }

    private static async Task<IResult?> ValidateSellerPropertyVerificationGateAsync(
        TenantCRMdbContext db,
        Property property,
        CancellationToken cancellationToken)
    {
        if (!property.SellerLeadId.HasValue)
        {
            return null;
        }

        var sellerLead = await db.Leads
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.LeadId == property.SellerLeadId.Value, cancellationToken);

        var docs = await db.CustomerDocuments
            .AsNoTracking()
            .Where(d =>
                d.LeadId == property.SellerLeadId.Value &&
                (d.PropertyId == null || d.PropertyId == property.PropertyId))
            .ToListAsync(cancellationToken);

        var verification = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            property.PropertyId,
            property.SellerLeadId,
            property.RequiresRepresentativeAuthorization,
            sellerLead,
            docs,
            DateOnly.FromDateTime(DateTime.UtcNow));

        if (verification.IsSatisfied)
        {
            return null;
        }

        return Results.Conflict(new
        {
            message = verification.BlockingMessage,
            missingDocuments = verification.MissingOrUnmetRequirements
        });
    }

    private static string? MatchListingStatus(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return PropertyListingStatuses.All.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    internal static bool IsDuplicateKeyError(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    private static PropertyResponse ToResponse(Property property) => new()
    {
        PropertyId = property.PropertyId,
        PropertyCode = property.PropertyCode,
        PropertyName = property.PropertyName,
        PropertyType = property.PropertyType,
        Address = property.Address,
        Price = property.Price,
        Description = property.Description,
        AssignedAgentUserId = property.AssignedAgentUserId,
        SellerLeadId = property.SellerLeadId,
        RequiresRepresentativeAuthorization = property.RequiresRepresentativeAuthorization,
        ListingStatus = property.ListingStatus,
        SubmittedForReviewAt = property.SubmittedForReviewAt,
        ReviewedByUserId = property.ReviewedByUserId,
        ReviewedAt = property.ReviewedAt,
        ReviewNotes = property.ReviewNotes,
        RejectionReason = property.RejectionReason,
        PublishedAt = property.PublishedAt,
        IsActive = property.IsActive,
        CreatedAt = property.CreatedAt,
        UpdatedAt = property.UpdatedAt
    };
}
