using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.documents;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class CustomerDocumentEndpoints
{
    internal static readonly SerializableTransactionOptions SerializableTransactionConfig =
        SerializableTransactionOptions.ForEntity("customer document");

    private const string AgentUploadForbiddenMessage =
        "Forbidden: only Agents can upload or replace customer documents.";

    public static IEndpointRouteBuilder MapCustomerDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var tenantGroup = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Get Lead document checklist & submissions (CompanyMember; Agent: assigned lead only; Customer inherits via LeadId)
        tenantGroup.MapGet("/leads/{leadId:int}/documents", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int? propertyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || (propertyId.HasValue && propertyId.Value <= 0))
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId, and optional propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var lead = await db.Leads
                .AsNoTracking()
                .Include(l => l.Customer)
                .FirstOrDefaultAsync(l => l.LeadId == leadId, cancellationToken);

            if (lead is null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden(
                    "Forbidden: you can only view documents belonging to your own assigned leads.");
            }

            if (propertyId.HasValue)
            {
                var propertyExistsForLead = await db.Properties
                    .AsNoTracking()
                    .AnyAsync(p => p.PropertyId == propertyId.Value && p.SellerLeadId == leadId, cancellationToken);

                if (!propertyExistsForLead)
                {
                    return Results.NotFound(new
                    {
                        message = $"Property with ID {propertyId.Value} is not linked to Lead {leadId}."
                    });
                }
            }

            var response = await BuildLeadChecklistResponseAsync(
                db,
                masterDb,
                lead,
                propertyId,
                DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
                cancellationToken);

            return Results.Ok(response);
        });

        // 2. Upload & submit an initial document for a Lead or Seller Property (AgentOnly; assigned lead only)
        tenantGroup.MapPost("/leads/{leadId:int}/documents", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            HttpRequest httpRequest,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IDocumentSecurityScanner securityScanner,
            ITenantDocumentStorageService storageService,
            IOptions<DocumentStorageOptions> storageOptions,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyAgentAccess(currentUser, companyId, AgentUploadForbiddenMessage);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and leadId must be positive integers."
                });
            }

            var agentError = await CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                "customer document submission",
                cancellationToken,
                timeProvider);
            if (agentError is not null)
            {
                return agentError;
            }

            var (formData, formError) = await ReadUploadFormAsync(
                httpRequest,
                requireDocumentType: true,
                storageOptions.Value,
                cancellationToken);
            if (formError is not null)
            {
                return formError;
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var todayUtc = DateOnly.FromDateTime(utcNow);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var precheckLead = await db.Leads
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.LeadId == leadId, cancellationToken);

            if (precheckLead is null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
            }

            if (!string.Equals(precheckLead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden(
                    "Forbidden: you can only upload documents for leads assigned to you.");
            }

            if (!precheckLead.IsActive)
            {
                return Results.Conflict(new
                {
                    message = $"Lead with ID {leadId} is inactive/archived and cannot accept document uploads."
                });
            }

            var metaErrors = CustomerDocumentRules.ValidateUploadMetadata(
                precheckLead.LeadType,
                formData!.DocumentType,
                formData.PropertyId,
                formData.ExpirationDate,
                formData.SubmissionNotes,
                todayUtc,
                out var matchedDocType,
                out var normalizedNotes);

            if (metaErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = metaErrors });
            }

            if (formData.PropertyId.HasValue)
            {
                var linkedProperty = await db.Properties
                    .AsNoTracking()
                    .Where(p => p.PropertyId == formData.PropertyId.Value)
                    .Select(p => new { p.PropertyId, p.IsActive, p.SellerLeadId })
                    .FirstOrDefaultAsync(cancellationToken);

                if (linkedProperty is null || linkedProperty.SellerLeadId != leadId)
                {
                    return Results.NotFound(new
                    {
                        message = $"Property with ID {formData.PropertyId.Value} does not exist for Seller Lead {leadId}."
                    });
                }

                if (!linkedProperty.IsActive)
                {
                    return Results.Conflict(new
                    {
                        message = $"Property with ID {formData.PropertyId.Value} is archived and cannot accept documents."
                    });
                }
            }

            var scanResult = await securityScanner.ScanAsync(
                formData.OriginalFileName,
                formData.DeclaredContentType,
                formData.FileBytes,
                ResolveMaxFileSize(storageOptions.Value),
                cancellationToken);

            if (!scanResult.IsSafe || scanResult.NormalizedExtension is null || scanResult.DetectedContentType is null)
            {
                return Results.BadRequest(new
                {
                    message = scanResult.RejectionReason ?? "Uploaded document failed security inspection."
                });
            }

            var actor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);
            var safeFileName = CustomerDocumentRules.SanitizeOriginalFileName(formData.OriginalFileName);
            string? storedKeyForCleanup = null;

            try
            {
                var result = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
                {
                    var lead = await db.Leads
                        .Include(l => l.Customer)
                        .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                    if (lead is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
                    }

                    if (!string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return CompanyAgentAccessHelper.Forbidden(
                            "Forbidden: you can only upload documents for leads assigned to you.");
                    }

                    if (!lead.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Lead with ID {leadId} is inactive/archived and cannot accept document uploads."
                        });
                    }

                    bool slotExists = await db.CustomerDocuments
                        .AsNoTracking()
                        .AnyAsync(d =>
                            d.LeadId == leadId &&
                            d.DocumentType == matchedDocType &&
                            d.PropertyId == formData.PropertyId,
                            ct);

                    if (slotExists)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"A submission already exists for '{CustomerDocumentRules.GetDisplayLabel(matchedDocType)}'. Use the replace endpoint when a document is Rejected or Replacement Required."
                        });
                    }

                    if (storedKeyForCleanup is null)
                    {
                        var stored = await storageService.SaveAsync(
                            companyId,
                            companyDatabaseId,
                            leadId,
                            versionNumber: 1,
                            scanResult.NormalizedExtension,
                            formData.FileBytes,
                            ct);
                        storedKeyForCleanup = stored.StoredFileKey;

                        var documentCode = await recordCodeGenerator.GenerateNextCodeAsync(
                            db,
                            companyId,
                            RecordCodePrefixes.CustomerDocument,
                            ct);

                        var retentionExpiresAtUtc = ComputeRetentionExpiry(
                            utcNow,
                            storageOptions.Value.ActiveRetentionDays,
                            DocumentStorageOptions.DefaultActiveRetentionDays);

                        var document = new CustomerDocument
                        {
                            DocumentCode = documentCode,
                            LeadId = leadId,
                            PropertyId = formData.PropertyId,
                            DocumentType = matchedDocType,
                            Status = CustomerDocumentStatuses.PendingReview,
                            CurrentVersionNumber = 1,
                            OriginalFileName = safeFileName,
                            StoredFileKey = stored.StoredFileKey,
                            ContentType = scanResult.DetectedContentType,
                            FileSizeBytes = stored.FileSizeBytes,
                            Sha256Hash = stored.Sha256Hash,
                            SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                            SecurityScannedAtUtc = utcNow,
                            ExpirationDate = formData.ExpirationDate,
                            SubmissionNotes = normalizedNotes,
                            UploadedByUserId = currentUser.UserId!,
                            UploadedAtUtc = utcNow,
                            RetentionExpiresAtUtc = retentionExpiresAtUtc,
                            IsDisposed = false,
                            CreatedAtUtc = utcNow
                        };

                        document.Versions.Add(new CustomerDocumentVersion
                        {
                            VersionNumber = 1,
                            OriginalFileName = safeFileName,
                            StoredFileKey = stored.StoredFileKey,
                            WrappedEncryptionKey = stored.WrappedEncryptionKey,
                            ContentType = scanResult.DetectedContentType,
                            FileSizeBytes = stored.FileSizeBytes,
                            Sha256Hash = stored.Sha256Hash,
                            SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                            SecurityScannedAtUtc = utcNow,
                            ExpirationDate = formData.ExpirationDate,
                            SubmissionNotes = normalizedNotes,
                            UploadedByUserId = currentUser.UserId!,
                            UploadedAtUtc = utcNow,
                            IsCurrent = true,
                            RetentionExpiresAtUtc = retentionExpiresAtUtc,
                            IsDisposed = false
                        });

                        document.ReviewHistory.Add(new CustomerDocumentReviewHistory
                        {
                            VersionNumber = 1,
                            Action = CustomerDocumentHistoryActions.Submitted,
                            FromStatus = null,
                            ToStatus = CustomerDocumentStatuses.PendingReview,
                            ActorUserId = actor.UserId,
                            ActorDisplayName = actor.DisplayName,
                            ActorRole = actor.Role ?? AppRoles.Agent,
                            Notes = normalizedNotes,
                            CreatedAtUtc = utcNow
                        });

                        db.CustomerDocuments.Add(document);
                        await db.SaveChangesAsync(ct);

                        auditRecorder.AddWithActor(
                            db,
                            actor,
                            new AuditLogEntry(
                                Action: AuditActions.CustomerDocumentSubmitted,
                                EntityType: AuditEntityTypes.CustomerDocument,
                                EntityId: document.CustomerDocumentId.ToString(CultureInfo.InvariantCulture),
                                EntityDisplayLabel: $"{document.DocumentCode} — {CustomerDocumentRules.GetDisplayLabel(matchedDocType)}",
                                Description: $"Submitted {CustomerDocumentRules.GetDisplayLabel(matchedDocType)} (v1) for Lead '{lead.LeadCode}'.",
                                NewValues: new Dictionary<string, object?>
                                {
                                    ["DocumentCode"] = document.DocumentCode,
                                    ["LeadId"] = leadId,
                                    ["PropertyId"] = formData.PropertyId,
                                    ["DocumentType"] = matchedDocType,
                                    ["VersionNumber"] = 1,
                                    ["Status"] = CustomerDocumentStatuses.PendingReview,
                                    ["SecurityScanStatus"] = DocumentSecurityScanStatuses.Passed,
                                    ["ExpirationDate"] = formData.ExpirationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                                }));

                        await db.SaveChangesAsync(ct);
                        await transaction.CommitAsync(ct);

                        var detail = await LoadDocumentDetailAsync(
                            db,
                            masterDb,
                            document.CustomerDocumentId,
                            todayUtc,
                            ct);

                        storedKeyForCleanup = null; // Committed cleanly; do not delete stored payload.
                        return Results.Created(
                            $"/companies/{companyId}/databases/{companyDatabaseId}/documents/{document.CustomerDocumentId}",
                            detail);
                    }

                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = "Concurrent upload detected. Please retry."
                    });
                }, SerializableTransactionConfig, cancellationToken);

                if (storedKeyForCleanup is not null)
                {
                    await TryCleanupStoredFileAsync(storageService, companyId, companyDatabaseId, storedKeyForCleanup);
                }

                return result;
            }
            catch
            {
                if (storedKeyForCleanup is not null)
                {
                    await TryCleanupStoredFileAsync(storageService, companyId, companyDatabaseId, storedKeyForCleanup);
                }

                throw;
            }
        }).RequireAuthorization(AuthPolicies.AgentOnly).DisableAntiforgery();

        // 3. Replace & resubmit a Rejected or ReplacementRequired document (AgentOnly; assigned lead only)
        tenantGroup.MapPut("/leads/{leadId:int}/documents/{documentId:int}/replace", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int documentId,
            HttpRequest httpRequest,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IDocumentSecurityScanner securityScanner,
            ITenantDocumentStorageService storageService,
            IOptions<DocumentStorageOptions> storageOptions,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyAgentAccess(currentUser, companyId, AgentUploadForbiddenMessage);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || documentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId, and documentId must be positive integers."
                });
            }

            var agentError = await CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                "customer document replacement",
                cancellationToken,
                timeProvider);
            if (agentError is not null)
            {
                return agentError;
            }

            var (formData, formError) = await ReadUploadFormAsync(
                httpRequest,
                requireDocumentType: false,
                storageOptions.Value,
                cancellationToken);
            if (formError is not null)
            {
                return formError;
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var todayUtc = DateOnly.FromDateTime(utcNow);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var existingDocPrecheck = await db.CustomerDocuments
                .AsNoTracking()
                .Include(d => d.Lead)
                .FirstOrDefaultAsync(d => d.CustomerDocumentId == documentId && d.LeadId == leadId, cancellationToken);

            if (existingDocPrecheck is null)
            {
                return Results.NotFound(new
                {
                    message = $"Customer document with ID {documentId} does not exist for Lead {leadId}."
                });
            }

            if (!string.Equals(existingDocPrecheck.Lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden(
                    "Forbidden: you can only replace documents belonging to leads assigned to you.");
            }

            if (!existingDocPrecheck.Lead.IsActive)
            {
                return Results.Conflict(new
                {
                    message = $"Lead with ID {leadId} is inactive/archived and its documents cannot be replaced."
                });
            }

            if (!CustomerDocumentRules.CanAgentReplace(existingDocPrecheck.Status))
            {
                return Results.Conflict(new
                {
                    message = $"Document '{existingDocPrecheck.DocumentCode}' has status '{existingDocPrecheck.Status}'. Only Rejected or ReplacementRequired documents can be replaced."
                });
            }

            var metaErrors = CustomerDocumentRules.ValidateUploadMetadata(
                existingDocPrecheck.Lead.LeadType,
                existingDocPrecheck.DocumentType,
                existingDocPrecheck.PropertyId,
                formData!.ExpirationDate,
                formData.SubmissionNotes,
                todayUtc,
                out _,
                out var normalizedNotes);

            if (metaErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = metaErrors });
            }

            var scanResult = await securityScanner.ScanAsync(
                formData.OriginalFileName,
                formData.DeclaredContentType,
                formData.FileBytes,
                ResolveMaxFileSize(storageOptions.Value),
                cancellationToken);

            if (!scanResult.IsSafe || scanResult.NormalizedExtension is null || scanResult.DetectedContentType is null)
            {
                return Results.BadRequest(new
                {
                    message = scanResult.RejectionReason ?? "Uploaded replacement document failed security inspection."
                });
            }

            var actor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);
            var safeFileName = CustomerDocumentRules.SanitizeOriginalFileName(formData.OriginalFileName);
            string? storedKeyForCleanup = null;

            try
            {
                var result = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
                {
                    var document = await db.CustomerDocuments
                        .Include(d => d.Lead)
                        .Include(d => d.Versions)
                        .FirstOrDefaultAsync(d => d.CustomerDocumentId == documentId && d.LeadId == leadId, ct);

                    if (document is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Customer document with ID {documentId} does not exist for Lead {leadId}."
                        });
                    }

                    if (!string.Equals(document.Lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return CompanyAgentAccessHelper.Forbidden(
                            "Forbidden: you can only replace documents belonging to leads assigned to you.");
                    }

                    if (!CustomerDocumentRules.CanAgentReplace(document.Status))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Document '{document.DocumentCode}' has status '{document.Status}'. Only Rejected or ReplacementRequired documents can be replaced."
                        });
                    }

                    int nextVersion = document.CurrentVersionNumber + 1;

                    var stored = await storageService.SaveAsync(
                        companyId,
                        companyDatabaseId,
                        leadId,
                        nextVersion,
                        scanResult.NormalizedExtension,
                        formData.FileBytes,
                        ct);
                    storedKeyForCleanup = stored.StoredFileKey;

                    var supersededRetention = ComputeRetentionExpiry(
                        utcNow,
                        storageOptions.Value.SupersededOrRejectedRetentionDays,
                        DocumentStorageOptions.DefaultSupersededOrRejectedRetentionDays);

                    var activeRetention = ComputeRetentionExpiry(
                        utcNow,
                        storageOptions.Value.ActiveRetentionDays,
                        DocumentStorageOptions.DefaultActiveRetentionDays);

                    foreach (var priorVersion in document.Versions.Where(v => v.IsCurrent))
                    {
                        priorVersion.IsCurrent = false;
                        priorVersion.SupersededAtUtc = utcNow;
                        if (priorVersion.RetentionExpiresAtUtc > supersededRetention)
                        {
                            priorVersion.RetentionExpiresAtUtc = supersededRetention;
                        }
                    }

                    var oldStatus = document.Status;
                    var oldVersion = document.CurrentVersionNumber;

                    document.CurrentVersionNumber = nextVersion;
                    document.Status = CustomerDocumentStatuses.PendingReview;
                    document.OriginalFileName = safeFileName;
                    document.StoredFileKey = stored.StoredFileKey;
                    document.ContentType = scanResult.DetectedContentType;
                    document.FileSizeBytes = stored.FileSizeBytes;
                    document.Sha256Hash = stored.Sha256Hash;
                    document.SecurityScanStatus = DocumentSecurityScanStatuses.Passed;
                    document.SecurityScannedAtUtc = utcNow;
                    document.ExpirationDate = formData.ExpirationDate;
                    document.SubmissionNotes = normalizedNotes;
                    document.UploadedByUserId = currentUser.UserId!;
                    document.UploadedAtUtc = utcNow;
                    document.ReviewedByUserId = null;
                    document.ReviewedAtUtc = null;
                    document.ReviewReason = null;
                    document.ReviewNotes = null;
                    document.RetentionExpiresAtUtc = activeRetention;
                    document.IsDisposed = false;
                    document.DisposedAtUtc = null;
                    document.UpdatedAtUtc = utcNow;

                    db.CustomerDocumentVersions.Add(new CustomerDocumentVersion
                    {
                        CustomerDocumentId = document.CustomerDocumentId,
                        VersionNumber = nextVersion,
                        OriginalFileName = safeFileName,
                        StoredFileKey = stored.StoredFileKey,
                        WrappedEncryptionKey = stored.WrappedEncryptionKey,
                        ContentType = scanResult.DetectedContentType,
                        FileSizeBytes = stored.FileSizeBytes,
                        Sha256Hash = stored.Sha256Hash,
                        SecurityScanStatus = DocumentSecurityScanStatuses.Passed,
                        SecurityScannedAtUtc = utcNow,
                        ExpirationDate = formData.ExpirationDate,
                        SubmissionNotes = normalizedNotes,
                        UploadedByUserId = currentUser.UserId!,
                        UploadedAtUtc = utcNow,
                        IsCurrent = true,
                        RetentionExpiresAtUtc = activeRetention,
                        IsDisposed = false
                    });

                    db.CustomerDocumentReviewHistories.Add(new CustomerDocumentReviewHistory
                    {
                        CustomerDocumentId = document.CustomerDocumentId,
                        VersionNumber = nextVersion,
                        Action = CustomerDocumentHistoryActions.Replaced,
                        FromStatus = oldStatus,
                        ToStatus = CustomerDocumentStatuses.PendingReview,
                        ActorUserId = actor.UserId,
                        ActorDisplayName = actor.DisplayName,
                        ActorRole = actor.Role ?? AppRoles.Agent,
                        Notes = normalizedNotes,
                        CreatedAtUtc = utcNow
                    });

                    auditRecorder.AddWithActor(
                        db,
                        actor,
                        new AuditLogEntry(
                            Action: AuditActions.CustomerDocumentReplaced,
                            EntityType: AuditEntityTypes.CustomerDocument,
                            EntityId: document.CustomerDocumentId.ToString(CultureInfo.InvariantCulture),
                            EntityDisplayLabel: $"{document.DocumentCode} — {CustomerDocumentRules.GetDisplayLabel(document.DocumentType)}",
                            Description: $"Replaced document '{document.DocumentCode}' (v{oldVersion} -> v{nextVersion}) and resubmitted for review.",
                            OldValues: new Dictionary<string, object?>
                            {
                                ["VersionNumber"] = oldVersion,
                                ["Status"] = oldStatus
                            },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["VersionNumber"] = nextVersion,
                                ["Status"] = CustomerDocumentStatuses.PendingReview,
                                ["ExpirationDate"] = formData.ExpirationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                            }));

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    var detail = await LoadDocumentDetailAsync(
                        db,
                        masterDb,
                        document.CustomerDocumentId,
                        todayUtc,
                        ct);

                    storedKeyForCleanup = null;
                    return Results.Ok(detail);
                }, SerializableTransactionConfig, cancellationToken);

                if (storedKeyForCleanup is not null)
                {
                    await TryCleanupStoredFileAsync(storageService, companyId, companyDatabaseId, storedKeyForCleanup);
                }

                return result;
            }
            catch
            {
                if (storedKeyForCleanup is not null)
                {
                    await TryCleanupStoredFileAsync(storageService, companyId, companyDatabaseId, storedKeyForCleanup);
                }

                throw;
            }
        }).RequireAuthorization(AuthPolicies.AgentOnly).DisableAntiforgery();

        // 4. Get Customer documents by resolving Customer.LeadId (zero duplication after Lead conversion)
        tenantGroup.MapGet("/customers/{customerId:int}/documents", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and customerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var customer = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

            var accessDecision = LeadConversionRules.EvaluateCustomerReadAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId);

            if (!accessDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(accessDecision);
            }

            customer!.Lead.Customer = customer;
            var response = await BuildLeadChecklistResponseAsync(
                db,
                masterDb,
                customer.Lead,
                propertyIdFilter: null,
                DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
                cancellationToken);

            return Results.Ok(response);
        });

        // 5. Get Property-specific Seller verification checklist & readiness
        tenantGroup.MapGet("/properties/{propertyId:int}/documents", async (
            int companyId,
            int companyDatabaseId,
            int propertyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || propertyId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and propertyId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var property = await db.Properties
                .AsNoTracking()
                .Include(p => p.SellerLead)
                .FirstOrDefaultAsync(p => p.PropertyId == propertyId, cancellationToken);

            if (property is null)
            {
                return Results.NotFound(new { message = $"Property with ID {propertyId} does not exist." });
            }

            if (currentUser.IsAgent)
            {
                bool isAssignedToProperty = string.Equals(property.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal);
                bool isAssignedToSellerLead = property.SellerLead is not null &&
                    string.Equals(property.SellerLead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal);

                if (!isAssignedToProperty && !isAssignedToSellerLead)
                {
                    return CompanyAgentAccessHelper.Forbidden(
                        "Forbidden: you do not have permission to view documents for this property.");
                }
            }

            var todayUtc = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var response = await BuildPropertyChecklistResponseAsync(db, masterDb, property, todayUtc, cancellationToken);
            return Results.Ok(response);
        });

        // 6. Admin-only Document Review Queue (paginated, filtered, deterministic order)
        tenantGroup.MapGet("/documents/review-queue", async (
            int companyId,
            int companyDatabaseId,
            int? page,
            int? pageSize,
            string? status,
            string? leadType,
            string? documentType,
            string? assignedAgentUserId,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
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

            var (queryFilter, errors) = CustomerDocumentRules.ValidateReviewQueueQuery(
                page,
                pageSize,
                status,
                leadType,
                documentType,
                assignedAgentUserId,
                search);

            if (errors.Count > 0 || queryFilter is null)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.CustomerDocuments
                .AsNoTracking()
                .Include(d => d.Lead)
                    .ThenInclude(l => l.Customer)
                .Include(d => d.Property)
                .AsQueryable();

            if (!string.IsNullOrEmpty(queryFilter.Status))
            {
                query = query.Where(d => d.Status == queryFilter.Status);
            }

            if (!string.IsNullOrEmpty(queryFilter.LeadType))
            {
                query = query.Where(d => d.Lead.LeadType == queryFilter.LeadType);
            }

            if (!string.IsNullOrEmpty(queryFilter.DocumentType))
            {
                query = query.Where(d => d.DocumentType == queryFilter.DocumentType);
            }

            if (!string.IsNullOrEmpty(queryFilter.AssignedAgentUserId))
            {
                query = query.Where(d => d.Lead.AssignedAgentUserId == queryFilter.AssignedAgentUserId);
            }

            if (!string.IsNullOrEmpty(queryFilter.Search))
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(queryFilter.Search)}%";
                query = query.Where(d =>
                    EF.Functions.Like(d.DocumentCode, pattern, "\\") ||
                    EF.Functions.Like(d.OriginalFileName, pattern, "\\") ||
                    EF.Functions.Like(d.Lead.LeadCode, pattern, "\\") ||
                    EF.Functions.Like(d.Lead.FirstName, pattern, "\\") ||
                    EF.Functions.Like(d.Lead.LastName, pattern, "\\") ||
                    EF.Functions.Like(d.Lead.FirstName + " " + d.Lead.LastName, pattern, "\\") ||
                    (d.Property != null && (
                        EF.Functions.Like(d.Property.PropertyCode, pattern, "\\") ||
                        EF.Functions.Like(d.Property.PropertyName, pattern, "\\"))));
            }

            int totalCount = await query.CountAsync(cancellationToken);
            int totalPages = totalCount == 0
                ? 0
                : (int)Math.Ceiling(totalCount / (double)queryFilter.PageSize);

            var rows = await query
                .OrderByDescending(d => d.UploadedAtUtc)
                .ThenByDescending(d => d.CustomerDocumentId)
                .Skip((queryFilter.Page - 1) * queryFilter.PageSize)
                .Take(queryFilter.PageSize)
                .ToListAsync(cancellationToken);

            var userNames = await ResolveUserDisplayNamesAsync(
                masterDb,
                CollectUserIds(rows),
                cancellationToken);

            var todayUtc = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var items = rows
                .Select(d => ToSummaryDto(d, userNames, todayUtc))
                .ToList();

            return Results.Ok(new DocumentReviewQueueResponse
            {
                Page = queryFilter.Page,
                PageSize = queryFilter.PageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                Items = items
            });
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 7. Get single CustomerDocument detail with version list & review history (CompanyMember)
        tenantGroup.MapGet("/documents/{documentId:int}", async (
            int companyId,
            int companyDatabaseId,
            int documentId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || documentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and documentId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadOwner = await db.CustomerDocuments
                .AsNoTracking()
                .Where(d => d.CustomerDocumentId == documentId)
                .Select(d => new { d.CustomerDocumentId, d.Lead.AssignedAgentUserId })
                .FirstOrDefaultAsync(cancellationToken);

            if (leadOwner is null)
            {
                return Results.NotFound(new { message = $"Customer document with ID {documentId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(leadOwner.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden(
                    "Forbidden: you can only view documents belonging to leads assigned to you.");
            }

            var detail = await LoadDocumentDetailAsync(
                db,
                masterDb,
                documentId,
                DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
                cancellationToken);

            return detail is null
                ? Results.NotFound(new { message = $"Customer document with ID {documentId} does not exist." })
                : Results.Ok(detail);
        });

        // 8. Authenticated preview / download stream (CompanyMember; blocks unscanned, expired-retention, or disposed documents)
        tenantGroup.MapGet("/documents/{documentId:int}/content", async (
            int companyId,
            int companyDatabaseId,
            int documentId,
            bool? download,
            int? version,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            ITenantDocumentStorageService storageService,
            IOptions<DocumentStorageOptions> storageOptions,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || documentId <= 0 || (version.HasValue && version.Value <= 0))
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, documentId, and optional version must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var doc = await db.CustomerDocuments
                .AsNoTracking()
                .Include(d => d.Lead)
                .Include(d => d.Versions)
                .FirstOrDefaultAsync(d => d.CustomerDocumentId == documentId, cancellationToken);

            if (doc is null)
            {
                return Results.NotFound(new { message = $"Customer document with ID {documentId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(doc.Lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden(
                    "Forbidden: you can only download or preview documents belonging to leads assigned to you.");
            }

            int targetVersionNumber = version ?? doc.CurrentVersionNumber;
            var targetVersion = doc.Versions.FirstOrDefault(v => v.VersionNumber == targetVersionNumber);
            if (targetVersion is null)
            {
                return Results.NotFound(new
                {
                    message = $"Document version v{targetVersionNumber} does not exist for document {documentId}."
                });
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var contentAccess = CustomerDocumentRules.EvaluateContentAccess(
                targetVersion.SecurityScanStatus,
                targetVersion.IsDisposed,
                targetVersion.RetentionExpiresAtUtc,
                storageOptions.Value.EncryptAtRest,
                targetVersion.WrappedEncryptionKey,
                utcNow);

            if (!contentAccess.IsAllowed)
            {
                return Results.Json(
                    new { message = contentAccess.ErrorMessage },
                    statusCode: contentAccess.HttpStatusCode);
            }

            try
            {
                var contentStream = await storageService.OpenReadAsync(
                    companyId,
                    companyDatabaseId,
                    targetVersion.StoredFileKey,
                    targetVersion.WrappedEncryptionKey,
                    cancellationToken);

                httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
                httpContext.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, private";
                httpContext.Response.Headers["Pragma"] = "no-cache";

                var safeDownloadName = CustomerDocumentRules.SanitizeOriginalFileName(targetVersion.OriginalFileName);
                bool isAttachment = download ?? false;
                if (isAttachment)
                {
                    return Results.File(
                        contentStream,
                        contentType: targetVersion.ContentType,
                        fileDownloadName: safeDownloadName,
                        enableRangeProcessing: false);
                }

                httpContext.Response.Headers["Content-Disposition"] = $"inline; filename=\"{safeDownloadName}\"";
                return Results.Stream(
                    contentStream,
                    contentType: targetVersion.ContentType,
                    enableRangeProcessing: false);
            }
            catch (CryptographicException)
            {
                return Results.Json(
                    new { message = "This document version is no longer decryptable or has been cryptographically disposed." },
                    statusCode: StatusCodes.Status410Gone);
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound(new
                {
                    message = "The stored document payload could not be found."
                });
            }
        });

        // 9. Admin Approve current document version (AdminOnly; ExpectedVersionNumber concurrency check; blocks expired)
        tenantGroup.MapPatch("/documents/{documentId:int}/approve", async (
            int companyId,
            int companyDatabaseId,
            int documentId,
            ApproveCustomerDocumentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IOptions<DocumentStorageOptions> storageOptions,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            return await ExecuteAdminReviewDecisionAsync(
                companyId,
                companyDatabaseId,
                documentId,
                targetStatus: CustomerDocumentStatuses.Approved,
                historyAction: CustomerDocumentHistoryActions.Approved,
                auditAction: AuditActions.CustomerDocumentApproved,
                expectedVersionNumber: request?.ExpectedVersionNumber,
                rawReason: null,
                requireReason: false,
                allowApprovedSource: false,
                rawReviewNotes: request?.ReviewNotes,
                currentUser,
                masterDb,
                tenantDbContextFactory,
                storageOptions.Value,
                auditRecorder,
                timeProvider,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 10. Admin Reject current document version (AdminOnly; ExpectedVersionNumber concurrency check; mandatory Reason)
        tenantGroup.MapPatch("/documents/{documentId:int}/reject", async (
            int companyId,
            int companyDatabaseId,
            int documentId,
            RejectCustomerDocumentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IOptions<DocumentStorageOptions> storageOptions,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            return await ExecuteAdminReviewDecisionAsync(
                companyId,
                companyDatabaseId,
                documentId,
                targetStatus: CustomerDocumentStatuses.Rejected,
                historyAction: CustomerDocumentHistoryActions.Rejected,
                auditAction: AuditActions.CustomerDocumentRejected,
                expectedVersionNumber: request?.ExpectedVersionNumber,
                rawReason: request?.Reason,
                requireReason: true,
                allowApprovedSource: false,
                rawReviewNotes: request?.ReviewNotes,
                currentUser,
                masterDb,
                tenantDbContextFactory,
                storageOptions.Value,
                auditRecorder,
                timeProvider,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 11. Admin Request Replacement (AdminOnly; ExpectedVersionNumber concurrency check; mandatory Reason)
        tenantGroup.MapPatch("/documents/{documentId:int}/request-replacement", async (
            int companyId,
            int companyDatabaseId,
            int documentId,
            RequestDocumentReplacementRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IOptions<DocumentStorageOptions> storageOptions,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            return await ExecuteAdminReviewDecisionAsync(
                companyId,
                companyDatabaseId,
                documentId,
                targetStatus: CustomerDocumentStatuses.ReplacementRequired,
                historyAction: CustomerDocumentHistoryActions.ReplacementRequested,
                auditAction: AuditActions.CustomerDocumentReplacementRequested,
                expectedVersionNumber: request?.ExpectedVersionNumber,
                rawReason: request?.Reason,
                requireReason: true,
                allowApprovedSource: true,
                rawReviewNotes: request?.ReviewNotes,
                currentUser,
                masterDb,
                tenantDbContextFactory,
                storageOptions.Value,
                auditRecorder,
                timeProvider,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 12. Admin-only idempotent retention disposal trigger (deletes local files + clears per-version keys; logs counts only)
        tenantGroup.MapPost("/documents/retention/purge-expired", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IDocumentRetentionService retentionService,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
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

            var adminError = await ValidateAdminReviewerEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                cancellationToken,
                timeProvider);
            if (adminError is not null)
            {
                return adminError;
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var actor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);
            var executedAtUtc = timeProvider.GetUtcNow().UtcDateTime;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var purge = await retentionService.PurgeExpiredVersionsAsync(
                    db,
                    companyId,
                    companyDatabaseId,
                    ct);

                auditRecorder.AddWithActor(
                    db,
                    actor,
                    new AuditLogEntry(
                        Action: AuditActions.CustomerDocumentDisposed,
                        EntityType: AuditEntityTypes.CustomerDocument,
                        EntityId: "retention-purge",
                        EntityDisplayLabel: "Customer Document Retention Purge",
                        Description: $"Executed customer document retention purge: disposed {purge.DisposedVersionCount} version(s) and {purge.DisposedCurrentDocumentCount} current document(s).",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["DisposedVersionCount"] = purge.DisposedVersionCount,
                            ["DisposedCurrentDocumentCount"] = purge.DisposedCurrentDocumentCount
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(new DocumentRetentionPurgeResponse
                {
                    DisposedVersionCount = purge.DisposedVersionCount,
                    DisposedCurrentDocumentCount = purge.DisposedCurrentDocumentCount,
                    ExecutedAtUtc = SpecifyUtc(executedAtUtc)
                });
            }, SerializableTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        return app;
    }

    private static async Task<IResult> ExecuteAdminReviewDecisionAsync(
        int companyId,
        int companyDatabaseId,
        int documentId,
        string targetStatus,
        string historyAction,
        string auditAction,
        int? expectedVersionNumber,
        string? rawReason,
        bool requireReason,
        bool allowApprovedSource,
        string? rawReviewNotes,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        ITenantDbContextFactory tenantDbContextFactory,
        DocumentStorageOptions storageOptions,
        IAuditLogRecorder auditRecorder,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var accessError = VerifyAdminAccess(currentUser, companyId);
        if (accessError is not null)
        {
            return accessError;
        }

        if (companyId <= 0 || companyDatabaseId <= 0 || documentId <= 0)
        {
            return Results.BadRequest(new
            {
                message = "companyId, companyDatabaseId, and documentId must be positive integers."
            });
        }

        var adminError = await ValidateAdminReviewerEligibilityAsync(
            masterDb,
            companyId,
            currentUser.UserId!,
            cancellationToken,
            timeProvider);
        if (adminError is not null)
        {
            return adminError;
        }

        var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
            tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
        if (tenantError is not null)
        {
            return tenantError;
        }

        await using var db = tenantDb!;
        var actor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var todayUtc = DateOnly.FromDateTime(utcNow);

        return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
        {
            var document = await db.CustomerDocuments
                .Include(d => d.Lead)
                .Include(d => d.Versions)
                .FirstOrDefaultAsync(d => d.CustomerDocumentId == documentId, ct);

            if (document is null)
            {
                await transaction.RollbackAsync(ct);
                return Results.NotFound(new
                {
                    message = $"Customer document with ID {documentId} does not exist."
                });
            }

            var decision = CustomerDocumentRules.ValidateVersionPinnedDecision(
                expectedVersionNumber,
                document.CurrentVersionNumber,
                document.Status,
                allowApprovedSource,
                rawReason,
                requireReason,
                rawReviewNotes,
                out var trimmedReason,
                out var trimmedReviewNotes);

            if (!decision.IsAllowed)
            {
                await transaction.RollbackAsync(ct);
                return decision.HttpStatusCode == StatusCodes.Status400BadRequest
                    ? Results.BadRequest(new { message = decision.ErrorMessage, errors = decision.FieldErrors })
                    : Results.Conflict(new { message = decision.ErrorMessage });
            }

            if (string.Equals(targetStatus, CustomerDocumentStatuses.Approved, StringComparison.Ordinal))
            {
                if (document.IsDisposed || !string.Equals(document.SecurityScanStatus, DocumentSecurityScanStatuses.Passed, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = "Cannot approve a document that is disposed or has not passed security inspection."
                    });
                }

                if (CustomerDocumentRules.IsExpired(document.ExpirationDate, todayUtc))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Cannot approve document '{document.DocumentCode}' because its ExpirationDate ({document.ExpirationDate!.Value:yyyy-MM-dd}) has already passed."
                    });
                }
            }

            var oldStatus = document.Status;
            var oldReason = document.ReviewReason;
            var oldNotes = document.ReviewNotes;

            document.Status = targetStatus;
            document.ReviewedByUserId = currentUser.UserId!;
            document.ReviewedAtUtc = utcNow;
            document.ReviewReason = trimmedReason;
            document.ReviewNotes = trimmedReviewNotes;
            document.UpdatedAtUtc = utcNow;

            if (string.Equals(targetStatus, CustomerDocumentStatuses.Rejected, StringComparison.Ordinal))
            {
                var shorterRetention = ComputeRetentionExpiry(
                    utcNow,
                    storageOptions.SupersededOrRejectedRetentionDays,
                    DocumentStorageOptions.DefaultSupersededOrRejectedRetentionDays);

                if (document.RetentionExpiresAtUtc > shorterRetention)
                {
                    document.RetentionExpiresAtUtc = shorterRetention;
                }

                foreach (var currentVer in document.Versions.Where(v => v.VersionNumber == document.CurrentVersionNumber))
                {
                    if (currentVer.RetentionExpiresAtUtc > shorterRetention)
                    {
                        currentVer.RetentionExpiresAtUtc = shorterRetention;
                    }
                }
            }

            db.CustomerDocumentReviewHistories.Add(new CustomerDocumentReviewHistory
            {
                CustomerDocumentId = document.CustomerDocumentId,
                VersionNumber = document.CurrentVersionNumber,
                Action = historyAction,
                FromStatus = oldStatus,
                ToStatus = targetStatus,
                ActorUserId = actor.UserId,
                ActorDisplayName = actor.DisplayName,
                ActorRole = actor.Role ?? AppRoles.Admin,
                Reason = trimmedReason,
                Notes = trimmedReviewNotes,
                CreatedAtUtc = utcNow
            });

            auditRecorder.AddWithActor(
                db,
                actor,
                new AuditLogEntry(
                    Action: auditAction,
                    EntityType: AuditEntityTypes.CustomerDocument,
                    EntityId: document.CustomerDocumentId.ToString(CultureInfo.InvariantCulture),
                    EntityDisplayLabel: $"{document.DocumentCode} — {CustomerDocumentRules.GetDisplayLabel(document.DocumentType)}",
                    Description: BuildReviewAuditDescription(targetStatus, document.DocumentCode, document.CurrentVersionNumber, trimmedReason),
                    OldValues: new Dictionary<string, object?>
                    {
                        ["Status"] = oldStatus,
                        ["ReviewReason"] = oldReason,
                        ["ReviewNotes"] = oldNotes
                    },
                    NewValues: new Dictionary<string, object?>
                    {
                        ["Status"] = targetStatus,
                        ["VersionNumber"] = document.CurrentVersionNumber,
                        ["ReviewReason"] = trimmedReason,
                        ["ReviewNotes"] = trimmedReviewNotes
                    }));

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            var detail = await LoadDocumentDetailAsync(db, masterDb, document.CustomerDocumentId, todayUtc, ct);
            return Results.Ok(detail);
        }, SerializableTransactionConfig, cancellationToken);
    }

    private sealed record UploadFormPayload(
        string? DocumentType,
        int? PropertyId,
        DateOnly? ExpirationDate,
        string? SubmissionNotes,
        string OriginalFileName,
        string? DeclaredContentType,
        byte[] FileBytes);

    private static async Task<(UploadFormPayload? Payload, IResult? Error)> ReadUploadFormAsync(
        HttpRequest request,
        bool requireDocumentType,
        DocumentStorageOptions storageOptions,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            return (null, Results.BadRequest(new
            {
                message = "Content-Type must be multipart/form-data."
            }));
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return (null, Results.BadRequest(new
            {
                message = "Invalid multipart/form-data upload payload."
            }));
        }
        catch (IOException)
        {
            return (null, Results.BadRequest(new
            {
                message = "Unable to read the uploaded document payload."
            }));
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        string? rawDocType = form.TryGetValue("documentType", out var docTypeValues)
            ? docTypeValues.FirstOrDefault()
            : null;
        if (requireDocumentType && string.IsNullOrWhiteSpace(rawDocType))
        {
            errors["DocumentType"] = "DocumentType is required.";
        }

        int? propertyId = null;
        if (form.TryGetValue("propertyId", out var propertyIdValues))
        {
            var rawPropertyId = propertyIdValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(rawPropertyId))
            {
                if (!int.TryParse(rawPropertyId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPropId) || parsedPropId <= 0)
                {
                    errors["PropertyId"] = "PropertyId must be a positive integer.";
                }
                else
                {
                    propertyId = parsedPropId;
                }
            }
        }

        DateOnly? expirationDate = null;
        if (form.TryGetValue("expirationDate", out var expValues))
        {
            var rawExp = expValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(rawExp))
            {
                if (!DateOnly.TryParseExact(rawExp, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedExp))
                {
                    errors["ExpirationDate"] = "ExpirationDate must be a valid date in 'yyyy-MM-dd' format.";
                }
                else
                {
                    expirationDate = parsedExp;
                }
            }
        }

        string? submissionNotes = form.TryGetValue("submissionNotes", out var notesValues)
            ? notesValues.FirstOrDefault()
            : null;

        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
        {
            errors["File"] = "A non-empty document file is required.";
        }

        long maxBytes = ResolveMaxFileSize(storageOptions);
        if (file is not null && file.Length > maxBytes)
        {
            errors["File"] = $"Uploaded file exceeds the maximum allowed size of {maxBytes / (1024 * 1024)} MB.";
        }

        if (errors.Count > 0)
        {
            return (null, Results.BadRequest(new { message = "Validation failed.", errors }));
        }

        await using var stream = file!.OpenReadStream();
        using var ms = new MemoryStream((int)Math.Min(file.Length, maxBytes));
        var buffer = new byte[81920];
        long totalRead = 0;
        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            totalRead += bytesRead;
            if (totalRead > maxBytes)
            {
                return (null, Results.BadRequest(new
                {
                    message = $"Uploaded file exceeds the maximum allowed size of {maxBytes / (1024 * 1024)} MB."
                }));
            }

            ms.Write(buffer, 0, bytesRead);
        }

        return (new UploadFormPayload(
            rawDocType,
            propertyId,
            expirationDate,
            submissionNotes,
            file.FileName,
            file.ContentType,
            ms.ToArray()), null);
    }

    private static async Task<CustomerDocumentChecklistResponse> BuildLeadChecklistResponseAsync(
        TenantCRMdbContext db,
        MasterCRMdbContext masterDb,
        Lead lead,
        int? propertyIdFilter,
        DateOnly todayUtc,
        CancellationToken cancellationToken)
    {
        var docs = await db.CustomerDocuments
            .AsNoTracking()
            .Include(d => d.Property)
            .Where(d => d.LeadId == lead.LeadId)
            .OrderBy(d => d.PropertyId.HasValue ? 1 : 0)
            .ThenBy(d => d.PropertyId)
            .ThenBy(d => d.DocumentType)
            .ToListAsync(cancellationToken);

        foreach (var d in docs)
        {
            d.Lead = lead;
        }

        var sellerProperties = string.Equals(lead.LeadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase)
            ? await db.Properties
                .AsNoTracking()
                .Where(p => p.SellerLeadId == lead.LeadId && (!propertyIdFilter.HasValue || p.PropertyId == propertyIdFilter.Value))
                .OrderBy(p => p.PropertyId)
                .ToListAsync(cancellationToken)
            : new List<Property>();

        var userNames = await ResolveUserDisplayNamesAsync(
            masterDb,
            CollectUserIds(docs, extraAgentId: lead.AssignedAgentUserId),
            cancellationToken);

        var checklist = new List<CustomerDocumentChecklistItemDto>();

        // 1. Lead-scoped matrix
        foreach (var spec in CustomerDocumentRules.GetLeadMatrixSpecs(lead.LeadType))
        {
            var doc = docs.FirstOrDefault(d =>
                d.PropertyId is null &&
                string.Equals(d.DocumentType, spec.DocumentType, StringComparison.OrdinalIgnoreCase));

            checklist.Add(new CustomerDocumentChecklistItemDto
            {
                DocumentType = spec.DocumentType,
                DocumentTypeLabel = spec.DisplayLabel,
                IsPropertyScoped = false,
                PropertyId = null,
                PropertyCode = null,
                PropertyName = null,
                RequirementLevel = spec.RequirementLevel,
                RequirementReason = spec.RequirementReason,
                SupportsExpiration = spec.SupportsExpiration,
                HasSubmission = doc is not null,
                Document = doc is null ? null : ToSummaryDto(doc, userNames, todayUtc)
            });
        }

        // 2. Property-scoped matrix per Seller-linked Property
        var propertyReadiness = new List<PropertyVerificationReadinessDto>();
        foreach (var prop in sellerProperties)
        {
            foreach (var spec in CustomerDocumentRules.GetPropertyMatrixSpecs(prop.RequiresRepresentativeAuthorization))
            {
                var doc = docs.FirstOrDefault(d =>
                    d.PropertyId == prop.PropertyId &&
                    string.Equals(d.DocumentType, spec.DocumentType, StringComparison.OrdinalIgnoreCase));

                checklist.Add(new CustomerDocumentChecklistItemDto
                {
                    DocumentType = spec.DocumentType,
                    DocumentTypeLabel = spec.DisplayLabel,
                    IsPropertyScoped = true,
                    PropertyId = prop.PropertyId,
                    PropertyCode = prop.PropertyCode,
                    PropertyName = prop.PropertyName,
                    RequirementLevel = spec.RequirementLevel,
                    RequirementReason = spec.RequirementReason,
                    SupportsExpiration = spec.SupportsExpiration,
                    HasSubmission = doc is not null,
                    Document = doc is null ? null : ToSummaryDto(doc, userNames, todayUtc)
                });
            }

            var gate = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
                prop.PropertyId,
                prop.SellerLeadId,
                prop.RequiresRepresentativeAuthorization,
                lead,
                docs,
                todayUtc);

            propertyReadiness.Add(new PropertyVerificationReadinessDto
            {
                PropertyId = prop.PropertyId,
                PropertyCode = prop.PropertyCode,
                PropertyName = prop.PropertyName,
                RequiresRepresentativeAuthorization = prop.RequiresRepresentativeAuthorization,
                IsReadyForListingApprovalAndPublication = gate.IsSatisfied,
                MissingOrUnmetRequirements = gate.MissingOrUnmetRequirements
            });
        }

        var requiredItems = checklist
            .Where(i => string.Equals(i.RequirementLevel, CustomerDocumentRules.RequirementLevels.Required, StringComparison.Ordinal))
            .ToList();

        int approvedRequired = requiredItems.Count(i =>
            i.Document is not null &&
            string.Equals(i.Document.Status, CustomerDocumentStatuses.Approved, StringComparison.Ordinal) &&
            !i.Document.IsExpired);

        int pendingCount = checklist.Count(i =>
            i.Document is not null &&
            string.Equals(i.Document.Status, CustomerDocumentStatuses.PendingReview, StringComparison.Ordinal));

        int rejectedOrReplaceCount = checklist.Count(i =>
            i.Document is not null &&
            CustomerDocumentRules.CanAgentReplace(i.Document.Status));

        int expiredApprovedCount = checklist.Count(i =>
            i.Document is not null &&
            string.Equals(i.Document.Status, CustomerDocumentStatuses.Approved, StringComparison.Ordinal) &&
            i.Document.IsExpired);

        string summaryText = BuildSummaryMessage(
            requiredItems.Count,
            approvedRequired,
            pendingCount,
            rejectedOrReplaceCount,
            expiredApprovedCount);

        return new CustomerDocumentChecklistResponse
        {
            LeadId = lead.LeadId,
            LeadCode = lead.LeadCode,
            LeadType = lead.LeadType,
            CustomerId = lead.Customer?.CustomerId,
            CustomerCode = lead.Customer?.CustomerCode,
            CustomerOrLeadName = PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName),
            RequiredCount = requiredItems.Count,
            ApprovedRequiredCount = approvedRequired,
            PendingReviewCount = pendingCount,
            RejectedOrReplacementCount = rejectedOrReplaceCount,
            ExpiredApprovedCount = expiredApprovedCount,
            VerificationSummary = summaryText,
            SellerPropertyReadiness = propertyReadiness,
            Items = checklist
        };
    }

    private static async Task<PropertyDocumentChecklistResponse> BuildPropertyChecklistResponseAsync(
        TenantCRMdbContext db,
        MasterCRMdbContext masterDb,
        Property property,
        DateOnly todayUtc,
        CancellationToken cancellationToken)
    {
        var sellerLead = property.SellerLead;
        var docs = sellerLead is null
            ? new List<CustomerDocument>()
            : await db.CustomerDocuments
                .AsNoTracking()
                .Include(d => d.Property)
                .Where(d =>
                    d.LeadId == sellerLead.LeadId &&
                    (d.PropertyId == null || d.PropertyId == property.PropertyId))
                .OrderBy(d => d.PropertyId.HasValue ? 1 : 0)
                .ThenBy(d => d.DocumentType)
                .ToListAsync(cancellationToken);

        foreach (var d in docs)
        {
            d.Lead = sellerLead!;
        }

        var userNames = await ResolveUserDisplayNamesAsync(
            masterDb,
            CollectUserIds(docs, extraAgentId: sellerLead?.AssignedAgentUserId),
            cancellationToken);

        var items = new List<CustomerDocumentChecklistItemDto>();
        if (sellerLead is not null)
        {
            foreach (var spec in CustomerDocumentRules.GetLeadMatrixSpecs(sellerLead.LeadType))
            {
                var doc = docs.FirstOrDefault(d =>
                    d.PropertyId is null &&
                    string.Equals(d.DocumentType, spec.DocumentType, StringComparison.OrdinalIgnoreCase));

                items.Add(new CustomerDocumentChecklistItemDto
                {
                    DocumentType = spec.DocumentType,
                    DocumentTypeLabel = spec.DisplayLabel,
                    IsPropertyScoped = false,
                    PropertyId = null,
                    PropertyCode = null,
                    PropertyName = null,
                    RequirementLevel = spec.RequirementLevel,
                    RequirementReason = spec.RequirementReason,
                    SupportsExpiration = spec.SupportsExpiration,
                    HasSubmission = doc is not null,
                    Document = doc is null ? null : ToSummaryDto(doc, userNames, todayUtc)
                });
            }
        }

        foreach (var spec in CustomerDocumentRules.GetPropertyMatrixSpecs(property.RequiresRepresentativeAuthorization))
        {
            var doc = docs.FirstOrDefault(d =>
                d.PropertyId == property.PropertyId &&
                string.Equals(d.DocumentType, spec.DocumentType, StringComparison.OrdinalIgnoreCase));

            items.Add(new CustomerDocumentChecklistItemDto
            {
                DocumentType = spec.DocumentType,
                DocumentTypeLabel = spec.DisplayLabel,
                IsPropertyScoped = true,
                PropertyId = property.PropertyId,
                PropertyCode = property.PropertyCode,
                PropertyName = property.PropertyName,
                RequirementLevel = spec.RequirementLevel,
                RequirementReason = spec.RequirementReason,
                SupportsExpiration = spec.SupportsExpiration,
                HasSubmission = doc is not null,
                Document = doc is null ? null : ToSummaryDto(doc, userNames, todayUtc)
            });
        }

        var gate = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            property.PropertyId,
            property.SellerLeadId,
            property.RequiresRepresentativeAuthorization,
            sellerLead,
            docs,
            todayUtc);

        return new PropertyDocumentChecklistResponse
        {
            PropertyId = property.PropertyId,
            PropertyCode = property.PropertyCode,
            PropertyName = property.PropertyName,
            SellerLeadId = property.SellerLeadId,
            SellerLeadCode = sellerLead?.LeadCode,
            SellerName = sellerLead is null
                ? null
                : PersonNameFormatter.FormatFullName(sellerLead.FirstName, sellerLead.MiddleName, sellerLead.LastName),
            RequiresRepresentativeAuthorization = property.RequiresRepresentativeAuthorization,
            IsReadyForListingApprovalAndPublication = gate.IsSatisfied,
            MissingOrUnmetRequirements = gate.MissingOrUnmetRequirements,
            Items = items
        };
    }

    private static async Task<CustomerDocumentDetailResponse?> LoadDocumentDetailAsync(
        TenantCRMdbContext db,
        MasterCRMdbContext masterDb,
        int documentId,
        DateOnly todayUtc,
        CancellationToken cancellationToken)
    {
        var doc = await db.CustomerDocuments
            .AsNoTracking()
            .Include(d => d.Lead)
                .ThenInclude(l => l.Customer)
            .Include(d => d.Property)
            .Include(d => d.Versions)
            .Include(d => d.ReviewHistory)
            .FirstOrDefaultAsync(d => d.CustomerDocumentId == documentId, cancellationToken);

        if (doc is null)
        {
            return null;
        }

        var userIds = CollectUserIds(new[] { doc });
        foreach (var v in doc.Versions)
        {
            if (!string.IsNullOrWhiteSpace(v.UploadedByUserId))
            {
                userIds.Add(v.UploadedByUserId);
            }
        }

        var userNames = await ResolveUserDisplayNamesAsync(masterDb, userIds, cancellationToken);

        return new CustomerDocumentDetailResponse
        {
            Document = ToSummaryDto(doc, userNames, todayUtc),
            Versions = doc.Versions
                .OrderByDescending(v => v.VersionNumber)
                .Select(v => new CustomerDocumentVersionDto
                {
                    VersionNumber = v.VersionNumber,
                    OriginalFileName = v.OriginalFileName,
                    ContentType = v.ContentType,
                    FileSizeBytes = v.FileSizeBytes,
                    SecurityScanStatus = v.SecurityScanStatus,
                    ExpirationDate = v.ExpirationDate,
                    SubmissionNotes = v.SubmissionNotes,
                    UploadedByUserId = v.UploadedByUserId,
                    UploadedByDisplayName = ResolveName(userNames, v.UploadedByUserId),
                    UploadedAtUtc = SpecifyUtc(v.UploadedAtUtc),
                    IsCurrent = v.IsCurrent,
                    SupersededAtUtc = SpecifyUtc(v.SupersededAtUtc),
                    RetentionExpiresAtUtc = SpecifyUtc(v.RetentionExpiresAtUtc),
                    IsDisposed = v.IsDisposed,
                    DisposedAtUtc = SpecifyUtc(v.DisposedAtUtc)
                })
                .ToList(),
            ReviewHistory = doc.ReviewHistory
                .OrderByDescending(h => h.CreatedAtUtc)
                .ThenByDescending(h => h.CustomerDocumentReviewHistoryId)
                .Select(h => new CustomerDocumentReviewHistoryDto
                {
                    HistoryId = h.CustomerDocumentReviewHistoryId,
                    VersionNumber = h.VersionNumber,
                    Action = h.Action,
                    FromStatus = h.FromStatus,
                    ToStatus = h.ToStatus,
                    ActorUserId = h.ActorUserId,
                    ActorDisplayName = h.ActorDisplayName,
                    ActorRole = h.ActorRole,
                    Reason = h.Reason,
                    Notes = h.Notes,
                    CreatedAtUtc = SpecifyUtc(h.CreatedAtUtc)
                })
                .ToList()
        };
    }

    private static CustomerDocumentSummaryDto ToSummaryDto(
        CustomerDocument doc,
        IReadOnlyDictionary<string, string> userNames,
        DateOnly todayUtc)
    {
        var spec = CustomerDocumentRules.FindSpec(doc.DocumentType);
        string reqLevel = spec?.RequirementLevel ?? CustomerDocumentRules.RequirementLevels.Optional;
        if (string.Equals(doc.DocumentType, CustomerDocumentTypes.SpaOrCorporateAuthorization, StringComparison.Ordinal) &&
            doc.Property?.RequiresRepresentativeAuthorization == true)
        {
            reqLevel = CustomerDocumentRules.RequirementLevels.Required;
        }

        return new CustomerDocumentSummaryDto
        {
            CustomerDocumentId = doc.CustomerDocumentId,
            DocumentCode = doc.DocumentCode,
            LeadId = doc.LeadId,
            LeadCode = doc.Lead.LeadCode,
            LeadType = doc.Lead.LeadType,
            CustomerId = doc.Lead.Customer?.CustomerId,
            CustomerCode = doc.Lead.Customer?.CustomerCode,
            CustomerOrLeadName = PersonNameFormatter.FormatFullName(
                doc.Lead.FirstName,
                doc.Lead.MiddleName,
                doc.Lead.LastName),
            PropertyId = doc.PropertyId,
            PropertyCode = doc.Property?.PropertyCode,
            PropertyName = doc.Property?.PropertyName,
            DocumentType = doc.DocumentType,
            DocumentTypeLabel = CustomerDocumentRules.GetDisplayLabel(doc.DocumentType),
            IsPropertyScoped = doc.PropertyId.HasValue,
            RequirementLevel = reqLevel,
            Status = doc.Status,
            CurrentVersionNumber = doc.CurrentVersionNumber,
            OriginalFileName = doc.OriginalFileName,
            ContentType = doc.ContentType,
            FileSizeBytes = doc.FileSizeBytes,
            SecurityScanStatus = doc.SecurityScanStatus,
            ExpirationDate = doc.ExpirationDate,
            IsExpired = CustomerDocumentRules.IsExpired(doc.ExpirationDate, todayUtc),
            SubmissionNotes = doc.SubmissionNotes,
            UploadedByUserId = doc.UploadedByUserId,
            UploadedByDisplayName = ResolveName(userNames, doc.UploadedByUserId),
            UploadedAtUtc = SpecifyUtc(doc.UploadedAtUtc),
            ReviewedByUserId = doc.ReviewedByUserId,
            ReviewedByDisplayName = string.IsNullOrWhiteSpace(doc.ReviewedByUserId)
                ? null
                : ResolveName(userNames, doc.ReviewedByUserId),
            ReviewedAtUtc = SpecifyUtc(doc.ReviewedAtUtc),
            ReviewReason = doc.ReviewReason,
            ReviewNotes = doc.ReviewNotes,
            AssignedAgentUserId = doc.Lead.AssignedAgentUserId,
            AssignedAgentDisplayName = string.IsNullOrWhiteSpace(doc.Lead.AssignedAgentUserId)
                ? null
                : ResolveName(userNames, doc.Lead.AssignedAgentUserId),
            RetentionExpiresAtUtc = SpecifyUtc(doc.RetentionExpiresAtUtc),
            IsDisposed = doc.IsDisposed,
            DisposedAtUtc = SpecifyUtc(doc.DisposedAtUtc)
        };
    }

    private static HashSet<string> CollectUserIds(
        IEnumerable<CustomerDocument> docs,
        string? extraAgentId = null)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(extraAgentId))
        {
            ids.Add(extraAgentId);
        }

        foreach (var d in docs)
        {
            if (!string.IsNullOrWhiteSpace(d.UploadedByUserId))
            {
                ids.Add(d.UploadedByUserId);
            }

            if (!string.IsNullOrWhiteSpace(d.ReviewedByUserId))
            {
                ids.Add(d.ReviewedByUserId);
            }

            if (!string.IsNullOrWhiteSpace(d.Lead?.AssignedAgentUserId))
            {
                ids.Add(d.Lead.AssignedAgentUserId);
            }
        }

        return ids;
    }

    private static async Task<Dictionary<string, string>> ResolveUserDisplayNamesAsync(
        MasterCRMdbContext masterDb,
        IReadOnlyCollection<string> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var rows = await masterDb.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email
            })
            .ToListAsync(cancellationToken);

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var u in rows)
        {
            var fullName = PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName);
            map[u.Id] = AuditLogRules.ResolveActorFallbackName(fullName, u.Email, u.Id);
        }

        return map;
    }

    private static string ResolveName(IReadOnlyDictionary<string, string> lookup, string userId) =>
        lookup.TryGetValue(userId, out var name) ? name : userId;

    private static string BuildSummaryMessage(
        int requiredCount,
        int approvedRequired,
        int pendingCount,
        int rejectedOrReplaceCount,
        int expiredApprovedCount)
    {
        if (requiredCount == 0 && pendingCount == 0 && rejectedOrReplaceCount == 0)
        {
            return "No required documents pending.";
        }

        if (rejectedOrReplaceCount > 0)
        {
            return $"{approvedRequired} of {requiredCount} required documents approved — {rejectedOrReplaceCount} document(s) require attention.";
        }

        if (expiredApprovedCount > 0)
        {
            return $"{approvedRequired} of {requiredCount} required documents approved — {expiredApprovedCount} approved document(s) expired.";
        }

        if (pendingCount > 0)
        {
            return $"{approvedRequired} of {requiredCount} required documents approved — {pendingCount} pending Admin review.";
        }

        if (approvedRequired == requiredCount)
        {
            return $"{approvedRequired} of {requiredCount} required documents approved — Verification complete.";
        }

        return $"{approvedRequired} of {requiredCount} required documents approved.";
    }

    private static string BuildReviewAuditDescription(
        string targetStatus,
        string documentCode,
        int versionNumber,
        string? reason)
    {
        return targetStatus switch
        {
            CustomerDocumentStatuses.Approved =>
                $"Approved customer document '{documentCode}' (v{versionNumber}).",
            CustomerDocumentStatuses.Rejected =>
                $"Rejected customer document '{documentCode}' (v{versionNumber}): {reason}",
            CustomerDocumentStatuses.ReplacementRequired =>
                $"Requested replacement for customer document '{documentCode}' (v{versionNumber}): {reason}",
            _ => $"Reviewed customer document '{documentCode}' (v{versionNumber})."
        };
    }

    private static long ResolveMaxFileSize(DocumentStorageOptions options) =>
        options.MaxFileSizeBytes > 0
            ? options.MaxFileSizeBytes
            : DocumentStorageOptions.DefaultMaxFileSizeBytes;

    private static DateTime ComputeRetentionExpiry(DateTime utcNow, int configuredDays, int fallbackDays)
    {
        int days = configuredDays > 0 ? configuredDays : fallbackDays;
        return utcNow.AddDays(days);
    }

    private static async Task TryCleanupStoredFileAsync(
        ITenantDocumentStorageService storageService,
        int companyId,
        int companyDatabaseId,
        string storedFileKey)
    {
        try
        {
            await storageService.DeleteStoredFileAsync(companyId, companyDatabaseId, storedFileKey, CancellationToken.None);
        }
        catch
        {
            // Best-effort cleanup if DB transaction failed after file write.
        }
    }

    private static IResult? VerifyAdminAccess(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        var memberError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, routeCompanyId);
        if (memberError is not null)
        {
            return memberError;
        }

        if (!currentUser!.IsAdmin)
        {
            return CompanyAgentAccessHelper.Forbidden(
                "Forbidden: only company Administrators can review or verify customer documents.");
        }

        return null;
    }

    private static async Task<IResult?> ValidateAdminReviewerEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string adminUserId,
        CancellationToken cancellationToken,
        TimeProvider timeProvider)
    {
        var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();
        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == adminUserId)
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
                        (r.NormalizedName == normalizedAdminRole || r.Name == AppRoles.Admin)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Results.NotFound(new { message = $"Reviewer user with ID '{adminUserId}' does not exist." });
        }

        if (user.CompanyId != companyId || !user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"Reviewer user '{adminUserId}' is not active in Company {companyId}."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > timeProvider.GetUtcNow())
        {
            return Results.BadRequest(new
            {
                message = $"Reviewer user '{adminUserId}' is currently locked out."
            });
        }

        if (!user.HasAdminRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{adminUserId}' must hold the '{AppRoles.Admin}' role."
            });
        }

        return null;
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        utcValue.Kind == DateTimeKind.Utc ? utcValue : DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? SpecifyUtc(utcValue.Value) : null;
}
