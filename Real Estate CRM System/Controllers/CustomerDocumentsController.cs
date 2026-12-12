using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record DocumentChecklistLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    CustomerDocumentChecklistResponseDto? Checklist,
    string? ErrorMessage);

public sealed record DocumentDetailLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    CustomerDocumentDetailResponseDto? Detail,
    string? ErrorMessage);

public sealed record DocumentReviewQueueLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool Forbidden,
    DocumentReviewQueueResponseDto? Page,
    string? ErrorMessage);

public sealed record DocumentOperationResult<T>(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsConflict,
    bool IsGone,
    T? Data,
    string? ErrorMessage,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? FieldErrors = null);

public sealed record DocumentDownloadOperationResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsGone,
    DocumentContentDownloadResult? File,
    string? ErrorMessage);

public sealed record DocumentChecklistActionState(
    bool CanUpload,
    bool CanReplace,
    bool CanPreview,
    bool CanViewHistory,
    bool CanReview,
    string UploadButtonText,
    string ActionHint);

public sealed record DocumentReviewActionState(
    bool CanPreview,
    bool CanApprove,
    bool CanReject,
    bool CanRequestReplacement,
    string StatusHint);

public sealed record DocumentQueueActionState(
    bool CanFilter,
    bool CanRefresh,
    bool CanOpenReview,
    bool CanViewHistory,
    string ActionHint);

internal interface ICustomerDocumentsApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsSuperAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<CustomerDocumentChecklistResponseDto> GetLeadDocumentsAsync(
        int leadId,
        int? propertyId,
        CancellationToken cancellationToken);

    Task<CustomerDocumentChecklistResponseDto> GetCustomerDocumentsAsync(
        int customerId,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> UploadLeadDocumentAsync(
        int leadId,
        CustomerDocumentUploadInput input,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> ReplaceLeadDocumentAsync(
        int leadId,
        int documentId,
        CustomerDocumentReplaceInput input,
        CancellationToken cancellationToken);

    Task<DocumentReviewQueueResponseDto> GetDocumentReviewQueueAsync(
        DocumentReviewQueueQuery query,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> GetDocumentDetailAsync(
        int documentId,
        CancellationToken cancellationToken);

    Task<DocumentContentDownloadResult> DownloadDocumentContentAsync(
        int documentId,
        bool download,
        int? versionNumber,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> ApproveCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string? reviewNotes,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> RejectCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes,
        CancellationToken cancellationToken);

    Task<CustomerDocumentDetailResponseDto> RequestCustomerDocumentReplacementAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes,
        CancellationToken cancellationToken);
}

internal sealed class CrmApiClientCustomerDocumentsGateway : ICustomerDocumentsApiGateway
{
    private readonly CrmApiClient _api;

    public CrmApiClientCustomerDocumentsGateway(CrmApiClient api)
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
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public Task<CustomerDocumentChecklistResponseDto> GetLeadDocumentsAsync(
        int leadId,
        int? propertyId,
        CancellationToken cancellationToken) =>
        _api.GetLeadDocumentsAsync(leadId, propertyId, cancellationToken);

    public Task<CustomerDocumentChecklistResponseDto> GetCustomerDocumentsAsync(
        int customerId,
        CancellationToken cancellationToken) =>
        _api.GetCustomerDocumentsAsync(customerId, cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> UploadLeadDocumentAsync(
        int leadId,
        CustomerDocumentUploadInput input,
        CancellationToken cancellationToken) =>
        _api.UploadLeadDocumentAsync(
            leadId,
            input.FilePath,
            input.DocumentType,
            input.PropertyId,
            input.ExpirationDate,
            input.SubmissionNotes,
            cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> ReplaceLeadDocumentAsync(
        int leadId,
        int documentId,
        CustomerDocumentReplaceInput input,
        CancellationToken cancellationToken) =>
        _api.ReplaceLeadDocumentAsync(
            leadId,
            documentId,
            input.FilePath,
            input.ExpirationDate,
            input.SubmissionNotes,
            cancellationToken);

    public Task<DocumentReviewQueueResponseDto> GetDocumentReviewQueueAsync(
        DocumentReviewQueueQuery query,
        CancellationToken cancellationToken) =>
        _api.GetDocumentReviewQueueAsync(query, cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> GetDocumentDetailAsync(
        int documentId,
        CancellationToken cancellationToken) =>
        _api.GetDocumentDetailAsync(documentId, cancellationToken);

    public Task<DocumentContentDownloadResult> DownloadDocumentContentAsync(
        int documentId,
        bool download,
        int? versionNumber,
        CancellationToken cancellationToken) =>
        _api.DownloadDocumentContentAsync(documentId, download, versionNumber, cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> ApproveCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string? reviewNotes,
        CancellationToken cancellationToken) =>
        _api.ApproveCustomerDocumentAsync(documentId, expectedVersionNumber, reviewNotes, cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> RejectCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes,
        CancellationToken cancellationToken) =>
        _api.RejectCustomerDocumentAsync(documentId, expectedVersionNumber, reason, reviewNotes, cancellationToken);

    public Task<CustomerDocumentDetailResponseDto> RequestCustomerDocumentReplacementAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes,
        CancellationToken cancellationToken) =>
        _api.RequestCustomerDocumentReplacementAsync(documentId, expectedVersionNumber, reason, reviewNotes, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Customer Document checklists, Agent uploads/replacements,
/// authorized preview/download requests, and Admin document review queue &amp; decisions.
/// </summary>
public sealed class CustomerDocumentsController
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024;
    public const int MaxPageSize = DocumentReviewQueueQuery.MaxPageSize;
    public const int MaxReasonLength = 1000;
    public const int MaxNotesLength = 1000;

    public static readonly IReadOnlyList<string> AllowedExtensions =
    [
        ".pdf",
        ".jpg",
        ".jpeg",
        ".png",
    ];

    private readonly ICustomerDocumentsApiGateway _gateway;

    public CustomerDocumentsController(CrmApiClient api)
        : this(new CrmApiClientCustomerDocumentsGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal CustomerDocumentsController(ICustomerDocumentsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin && !_gateway.IsSuperAdmin;
    public bool IsAgent => _gateway.IsAgent && !_gateway.IsSuperAdmin;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public string BuildQueueHeaderSubtitle()
    {
        var company = _gateway.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _gateway.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _gateway.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;

        string dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : dbId.HasValue
                ? $"Database {dbId.Value}"
                : "Tenant Database";

        return $"{companyText} • {dbText} — Review, verify, and audit customer and seller-property documents";
    }

    public static string BuildDocumentsTabLabel(CustomerDocumentChecklistResponseDto? checklist, bool hasError = false)
    {
        if (checklist is null || hasError)
        {
            return "Documents";
        }

        int submitted = checklist.Items.Count(i => i.HasSubmission);
        return $"Documents ({submitted}/{checklist.Items.Count})";
    }

    public DocumentChecklistActionState EvaluateChecklistActionState(
        CustomerDocumentChecklistItemDto? selectedItem,
        bool isLeadClosedOrLost,
        bool isBusy)
    {
        if (selectedItem is null)
        {
            return new DocumentChecklistActionState(
                CanUpload: false,
                CanReplace: false,
                CanPreview: false,
                CanViewHistory: false,
                CanReview: false,
                UploadButtonText: "Upload Document",
                ActionHint: IsAgent
                    ? "Select a checklist item to upload, replace, or inspect document details and Admin feedback."
                    : "Select a submitted document to inspect review history or open the Admin review modal.");
        }

        var doc = selectedItem.Document;
        bool hasDoc = selectedItem.HasSubmission && doc is not null;
        bool canPreview = !isBusy &&
            doc is { IsDisposed: false } &&
            string.Equals(doc.SecurityScanStatus, "Passed", StringComparison.OrdinalIgnoreCase);

        if (IsAgent)
        {
            bool canUpload = !isBusy && !isLeadClosedOrLost && !hasDoc;
            bool canReplace = !isBusy && !isLeadClosedOrLost && CustomerDocumentStatuses.CanAgentReplace(doc);

            string uploadLabel = hasDoc && CustomerDocumentStatuses.CanAgentReplace(doc)
                ? "Replace Document"
                : "Upload Document";

            string hint;
            if (isLeadClosedOrLost)
            {
                hint = "Lead is Closed or Lost; document uploads and replacements are disabled.";
            }
            else if (!hasDoc)
            {
                hint = $"Click 'Upload Document' to submit {selectedItem.DocumentTypeLabel}.";
            }
            else if (canReplace)
            {
                hint = $"Admin feedback: {CustomerDocumentDisplayFormatter.FormatFeedback(doc)} — Click 'Replace Document' to upload a new version.";
            }
            else if (doc!.IsDisposed)
            {
                hint = "This document has passed retention and was disposed. Preview/download is unavailable.";
            }
            else
            {
                hint = $"'{selectedItem.DocumentTypeLabel}' (v{doc.CurrentVersionNumber}) is {CustomerDocumentStatuses.ToDisplayLabel(CustomerDocumentStatuses.ResolveEffectiveStatus(doc))}.";
            }

            return new DocumentChecklistActionState(
                CanUpload: canUpload,
                CanReplace: canReplace,
                CanPreview: canPreview,
                CanViewHistory: !isBusy && hasDoc,
                CanReview: false, // Agents can never approve, reject, or request replacement.
                UploadButtonText: uploadLabel,
                ActionHint: hint);
        }

        if (IsAdmin)
        {
            bool canReview = !isBusy && hasDoc;
            string hint = !hasDoc
                ? $"'{selectedItem.DocumentTypeLabel}' has not been uploaded by the assigned Agent yet."
                : $"Select 'Open Review' to inspect v{doc!.CurrentVersionNumber} or approve/reject this submission.";

            return new DocumentChecklistActionState(
                CanUpload: false,
                CanReplace: false,
                CanPreview: canPreview,
                CanViewHistory: !isBusy && hasDoc,
                CanReview: canReview,
                UploadButtonText: "Upload Document",
                ActionHint: hint);
        }

        return new DocumentChecklistActionState(
            CanUpload: false,
            CanReplace: false,
            CanPreview: false,
            CanViewHistory: false,
            CanReview: false,
            UploadButtonText: "Upload Document",
            ActionHint: "Document operations require a company Admin or Agent session.");
    }

    public DocumentReviewActionState EvaluateReviewDialogActionState(
        CustomerDocumentDetailResponseDto? detail,
        bool isBusy)
    {
        var doc = detail?.Document;
        if (!IsAdmin || doc is null)
        {
            return new DocumentReviewActionState(
                CanPreview: false,
                CanApprove: false,
                CanReject: false,
                CanRequestReplacement: false,
                StatusHint: "Administrator authorization is required to perform document review decisions.");
        }

        bool scanPassed = string.Equals(doc.SecurityScanStatus, "Passed", StringComparison.OrdinalIgnoreCase);
        bool canPreview = !isBusy && !doc.IsDisposed && scanPassed;
        bool isPending = string.Equals(doc.Status, CustomerDocumentStatuses.PendingReview, StringComparison.OrdinalIgnoreCase);
        bool isApproved = string.Equals(doc.Status, CustomerDocumentStatuses.Approved, StringComparison.OrdinalIgnoreCase);

        bool canApprove = !isBusy && !doc.IsDisposed && isPending && scanPassed && !doc.IsExpired;
        bool canReject = !isBusy && isPending;
        bool canRequestReplacement = !isBusy && (isPending || isApproved);

        string hint;
        if (doc.IsDisposed)
        {
            hint = "This document version has been disposed for retention compliance and cannot be previewed or approved.";
        }
        else if (isPending && doc.IsExpired)
        {
            hint = "This submission's expiration date has passed. Reject it or request a valid replacement instead of approving.";
        }
        else if (isPending)
        {
            hint = $"Reviewing exact submission v{doc.CurrentVersionNumber}. Decisions are permanently logged against this version.";
        }
        else if (isApproved)
        {
            hint = $"Currently Approved (v{doc.CurrentVersionNumber}). You may still request a replacement if updated records are required.";
        }
        else
        {
            hint = $"Current status is {CustomerDocumentStatuses.ToDisplayLabel(CustomerDocumentStatuses.ResolveEffectiveStatus(doc))}. Awaiting Agent replacement.";
        }

        return new DocumentReviewActionState(
            CanPreview: canPreview,
            CanApprove: canApprove,
            CanReject: canReject,
            CanRequestReplacement: canRequestReplacement,
            StatusHint: hint);
    }

    public DocumentQueueActionState EvaluateQueueActionState(
        CustomerDocumentSummaryDto? selected,
        bool isBusy)
    {
        bool hasSelection = selected is not null;
        string hint = selected is null
            ? "Select a customer or seller-property document submission to preview and record a review decision."
            : $"{selected.DocumentCode} ({selected.DocumentTypeLabel} • v{selected.CurrentVersionNumber}) — {CustomerDocumentStatuses.ToDisplayLabel(CustomerDocumentStatuses.ResolveEffectiveStatus(selected))}";

        return new DocumentQueueActionState(
            CanFilter: !isBusy,
            CanRefresh: !isBusy,
            CanOpenReview: !isBusy && IsAdmin && hasSelection,
            CanViewHistory: !isBusy && IsAdmin && hasSelection,
            ActionHint: hint);
    }

    public static string? ValidateUploadFile(string? filePath, long? knownFileSizeBytes = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return "Please choose a document file to upload.";
        }

        string ext = Path.GetExtension(filePath.Trim()).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return "Only PDF, JPG, JPEG, and PNG document files are allowed.";
        }

        long length;
        if (knownFileSizeBytes.HasValue)
        {
            length = knownFileSizeBytes.Value;
        }
        else
        {
            if (!File.Exists(filePath))
            {
                return "The selected file could not be found.";
            }

            length = new FileInfo(filePath).Length;
        }

        if (length <= 0)
        {
            return "The selected file is empty and cannot be uploaded.";
        }

        if (length > MaxFileSizeBytes)
        {
            return "The selected file exceeds the 10 MB maximum upload size.";
        }

        return null;
    }

    public static string? ValidateSubmissionNotes(string? submissionNotes, out string? normalized)
    {
        normalized = string.IsNullOrWhiteSpace(submissionNotes) ? null : submissionNotes.Trim();
        if (normalized is not null && normalized.Length > MaxNotesLength)
        {
            return $"Submission notes cannot exceed {MaxNotesLength} characters.";
        }

        return null;
    }

    public static string? ValidateReviewDecision(
        bool requireReason,
        int expectedVersionNumber,
        string? rawReason,
        string? rawReviewNotes,
        out string? normalizedReason,
        out string? normalizedReviewNotes)
    {
        normalizedReason = string.IsNullOrWhiteSpace(rawReason) ? null : rawReason.Trim();
        normalizedReviewNotes = string.IsNullOrWhiteSpace(rawReviewNotes) ? null : rawReviewNotes.Trim();

        if (expectedVersionNumber <= 0)
        {
            return "A valid document version number is required to submit a review decision.";
        }

        if (requireReason && string.IsNullOrWhiteSpace(normalizedReason))
        {
            return "A review reason is required when rejecting a document or requesting a replacement.";
        }

        if (normalizedReason is not null && normalizedReason.Length > MaxReasonLength)
        {
            return $"Reason cannot exceed {MaxReasonLength} characters.";
        }

        if (normalizedReviewNotes is not null && normalizedReviewNotes.Length > MaxNotesLength)
        {
            return $"Review notes cannot exceed {MaxNotesLength} characters.";
        }

        return null;
    }

    public async Task<DocumentChecklistLoadResult> LoadLeadChecklistAsync(
        int leadId,
        int? propertyId = null,
        CancellationToken cancellationToken = default)
    {
        if (leadId <= 0)
        {
            return new DocumentChecklistLoadResult(false, false, false, null, "A valid lead ID is required.");
        }

        try
        {
            var response = await _gateway.GetLeadDocumentsAsync(leadId, propertyId, cancellationToken);
            return new DocumentChecklistLoadResult(true, false, false, response, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentChecklistLoadResult(false, true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentChecklistLoadResult(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                null,
                ex.Message);
        }
    }

    public async Task<DocumentChecklistLoadResult> LoadCustomerChecklistAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0)
        {
            return new DocumentChecklistLoadResult(false, false, false, null, "A valid customer ID is required.");
        }

        try
        {
            var response = await _gateway.GetCustomerDocumentsAsync(customerId, cancellationToken);
            return new DocumentChecklistLoadResult(true, false, false, response, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentChecklistLoadResult(false, true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentChecklistLoadResult(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                null,
                ex.Message);
        }
    }

    public async Task<DocumentDetailLoadResult> LoadDocumentDetailAsync(
        int documentId,
        CancellationToken cancellationToken = default)
    {
        if (documentId <= 0)
        {
            return new DocumentDetailLoadResult(false, false, false, null, "A valid document ID is required.");
        }

        try
        {
            var response = await _gateway.GetDocumentDetailAsync(documentId, cancellationToken);
            return new DocumentDetailLoadResult(true, false, false, response, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentDetailLoadResult(false, true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentDetailLoadResult(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                null,
                ex.Message);
        }
    }

    public async Task<DocumentReviewQueueLoadResult> LoadReviewQueueAsync(
        DocumentReviewQueueQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new DocumentReviewQueueLoadResult(
                false,
                false,
                false,
                Forbidden: true,
                null,
                "Only company Administrators can access the Document Review queue.");
        }

        var normalized = new DocumentReviewQueueQuery
        {
            Page = Math.Max(1, query?.Page ?? DocumentReviewQueueQuery.DefaultPage),
            PageSize = Math.Clamp(query?.PageSize ?? DocumentReviewQueueQuery.DefaultPageSize, 1, MaxPageSize),
            Status = query?.Status,
            LeadType = query?.LeadType,
            DocumentType = query?.DocumentType,
            AssignedAgentUserId = query?.AssignedAgentUserId,
            Search = query?.Search,
        };

        try
        {
            var page = await _gateway.GetDocumentReviewQueueAsync(normalized, cancellationToken);
            return new DocumentReviewQueueLoadResult(true, false, false, false, page, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentReviewQueueLoadResult(false, true, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentReviewQueueLoadResult(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                Forbidden: ex.StatusCode == 403,
                null,
                ex.Message);
        }
    }

    public async Task<DocumentOperationResult<CustomerDocumentDetailResponseDto>> UploadLeadDocumentAsync(
        int leadId,
        CustomerDocumentUploadInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!IsAgent)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null,
                "Only assigned Agents may upload customer verification documents.");
        }

        if (ValidateUploadFile(input.FilePath) is string fileErr)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, fileErr);
        }

        if (ValidateSubmissionNotes(input.SubmissionNotes, out var normalizedNotes) is string notesErr)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, notesErr);
        }

        try
        {
            var cleanedInput = input with { SubmissionNotes = normalizedNotes };
            var detail = await _gateway.UploadLeadDocumentAsync(leadId, cleanedInput, cancellationToken);
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                true, false, false, false, false, detail, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, true, false, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsConflict: ex.StatusCode == 409,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message,
                ex.FieldErrors);
        }
    }

    public async Task<DocumentOperationResult<CustomerDocumentDetailResponseDto>> ReplaceLeadDocumentAsync(
        int leadId,
        int documentId,
        CustomerDocumentReplaceInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!IsAgent)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null,
                "Only assigned Agents may replace customer verification documents.");
        }

        if (ValidateUploadFile(input.FilePath) is string fileErr)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, fileErr);
        }

        if (ValidateSubmissionNotes(input.SubmissionNotes, out var normalizedNotes) is string notesErr)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, notesErr);
        }

        try
        {
            var cleanedInput = input with { SubmissionNotes = normalizedNotes };
            var detail = await _gateway.ReplaceLeadDocumentAsync(leadId, documentId, cleanedInput, cancellationToken);
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                true, false, false, false, false, detail, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, true, false, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsConflict: ex.StatusCode == 409,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message,
                ex.FieldErrors);
        }
    }

    public async Task<DocumentDownloadOperationResult> DownloadDocumentContentAsync(
        int documentId,
        bool download = false,
        int? versionNumber = null,
        CancellationToken cancellationToken = default)
    {
        if (documentId <= 0)
        {
            return new DocumentDownloadOperationResult(false, false, false, false, null, "A valid document ID is required.");
        }

        try
        {
            var result = await _gateway.DownloadDocumentContentAsync(documentId, download, versionNumber, cancellationToken);
            return new DocumentDownloadOperationResult(true, false, false, false, result, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentDownloadOperationResult(false, true, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentDownloadOperationResult(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message);
        }
    }

    public async Task<DocumentOperationResult<CustomerDocumentDetailResponseDto>> ApproveDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null,
                "Only company Administrators may approve documents.");
        }

        if (ValidateReviewDecision(
                requireReason: false,
                expectedVersionNumber,
                rawReason: null,
                reviewNotes,
                out _,
                out var normalizedNotes) is string err)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, err);
        }

        try
        {
            var updated = await _gateway.ApproveCustomerDocumentAsync(
                documentId,
                expectedVersionNumber,
                normalizedNotes,
                cancellationToken);
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                true, false, false, false, false, updated, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, true, false, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsConflict: ex.StatusCode == 409,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message,
                ex.FieldErrors);
        }
    }

    public async Task<DocumentOperationResult<CustomerDocumentDetailResponseDto>> RejectDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null,
                "Only company Administrators may reject documents.");
        }

        if (ValidateReviewDecision(
                requireReason: true,
                expectedVersionNumber,
                reason,
                reviewNotes,
                out var normalizedReason,
                out var normalizedNotes) is string err)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, err);
        }

        try
        {
            var updated = await _gateway.RejectCustomerDocumentAsync(
                documentId,
                expectedVersionNumber,
                normalizedReason!,
                normalizedNotes,
                cancellationToken);
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                true, false, false, false, false, updated, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, true, false, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsConflict: ex.StatusCode == 409,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message,
                ex.FieldErrors);
        }
    }

    public async Task<DocumentOperationResult<CustomerDocumentDetailResponseDto>> RequestReplacementAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null,
                "Only company Administrators may request document replacements.");
        }

        if (ValidateReviewDecision(
                requireReason: true,
                expectedVersionNumber,
                reason,
                reviewNotes,
                out var normalizedReason,
                out var normalizedNotes) is string err)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, false, false, false, false, null, err);
        }

        try
        {
            var updated = await _gateway.RequestCustomerDocumentReplacementAsync(
                documentId,
                expectedVersionNumber,
                normalizedReason!,
                normalizedNotes,
                cancellationToken);
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                true, false, false, false, false, updated, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false, true, false, false, false, null, null);
        }
        catch (ApiClientException ex)
        {
            return new DocumentOperationResult<CustomerDocumentDetailResponseDto>(
                false,
                false,
                ex.IsUnauthorized && !_gateway.IsAuthenticated,
                IsConflict: ex.StatusCode == 409,
                IsGone: ex.StatusCode == 410,
                null,
                ex.Message,
                ex.FieldErrors);
        }
    }
}
