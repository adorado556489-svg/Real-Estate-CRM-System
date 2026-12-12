using RealEstate.api.Contracts;
using RealEstate.domain.entities;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized business, scoping, version-concurrency, requirement-matrix,
/// and transaction-milestone verification rules for Customer Documents.
/// </summary>
internal static class CustomerDocumentRules
{
    public const int MaxOriginalFileNameLength = 255;
    public const int MaxNotesLength = 1000;
    public const int MaxReasonLength = 1000;
    public const int MaxSearchLength = 200;
    public const int DefaultQueuePage = 1;
    public const int DefaultQueuePageSize = 25;
    public const int MaxQueuePageSize = 50;

    private static readonly HashSet<string> CashFinancingLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cash",
        "Spot Cash",
        "Full Cash",
        "Cash Purchase",
        "All Cash"
    };

    public sealed record DocumentRequirementSpec(
        string DocumentType,
        string DisplayLabel,
        bool IsPropertyScoped,
        string RequirementLevel,
        string RequirementReason,
        bool SupportsExpiration);

    public sealed record MilestoneVerificationResult(
        bool IsSatisfied,
        IReadOnlyList<string> MissingOrUnmetRequirements,
        string? BlockingMessage);

    public sealed record ValidatedQueueQuery(
        int Page,
        int PageSize,
        string? Status,
        string? LeadType,
        string? DocumentType,
        string? AssignedAgentUserId,
        string? Search);

    public static class RequirementLevels
    {
        public const string Required = "Required";
        public const string Conditional = "Conditional";
        public const string Optional = "Optional";
    }

    private static readonly DocumentRequirementSpec[] BuyerRequirements =
    [
        new(
            CustomerDocumentTypes.GovernmentId,
            "Valid Government-Issued ID",
            IsPropertyScoped: false,
            RequirementLevels.Required,
            "Required before transaction closing / offer acceptance.",
            SupportsExpiration: true),
        new(
            CustomerDocumentTypes.ProofOfIncomeOrFunds,
            "Proof of Income / Source of Funds",
            IsPropertyScoped: false,
            RequirementLevels.Conditional,
            "Required only when financing applies or risk-based source-of-funds due diligence is flagged.",
            SupportsExpiration: true),
        new(
            CustomerDocumentTypes.TaxIdentificationDocument,
            "TIN / Tax Identification Document",
            IsPropertyScoped: false,
            RequirementLevels.Optional,
            "Optional initially; collect when needed for transaction processing.",
            SupportsExpiration: false),
        new(
            CustomerDocumentTypes.BuyerIntentForm,
            "Buyer Intent / Reservation Form",
            IsPropertyScoped: false,
            RequirementLevels.Optional,
            "Optional initially; required at the applicable transaction stage.",
            SupportsExpiration: false),
    ];

    private static readonly DocumentRequirementSpec[] SellerLeadRequirements =
    [
        new(
            CustomerDocumentTypes.GovernmentId,
            "Valid Government-Issued ID",
            IsPropertyScoped: false,
            RequirementLevels.Required,
            "Required for Seller identity verification.",
            SupportsExpiration: true),
    ];

    private static readonly DocumentRequirementSpec[] SellerPropertyRequirements =
    [
        new(
            CustomerDocumentTypes.ProofOfOwnershipTitle,
            "Proof of Ownership (TCT / CCT / Deed)",
            IsPropertyScoped: true,
            RequirementLevels.Required,
            "Required per property before Seller listing approval and publication.",
            SupportsExpiration: false),
        new(
            CustomerDocumentTypes.AuthorityToSell,
            "Authority to Sell / Listing Agreement",
            IsPropertyScoped: true,
            RequirementLevels.Required,
            "Required per property before Seller listing approval and publication.",
            SupportsExpiration: true),
        new(
            CustomerDocumentTypes.TaxDeclarationOrReceipt,
            "Tax Declaration / RPT Receipt",
            IsPropertyScoped: true,
            RequirementLevels.Conditional,
            "Conditional based on the property and transaction.",
            SupportsExpiration: true),
        new(
            CustomerDocumentTypes.SpaOrCorporateAuthorization,
            "SPA / Corporate Authorization",
            IsPropertyScoped: true,
            RequirementLevels.Conditional,
            "Required when a representative signs or acts on behalf of an owner or corporation.",
            SupportsExpiration: true),
    ];

    public static string GetDisplayLabel(string? documentType)
    {
        var spec = FindSpec(documentType);
        return spec?.DisplayLabel ?? (documentType ?? string.Empty).Trim();
    }

    public static DocumentRequirementSpec? FindSpec(string? documentType)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return null;
        }

        var trimmed = documentType.Trim();
        return BuyerRequirements.FirstOrDefault(s => string.Equals(s.DocumentType, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? SellerPropertyRequirements.FirstOrDefault(s => string.Equals(s.DocumentType, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<DocumentRequirementSpec> GetLeadMatrixSpecs(string leadType) =>
        string.Equals(leadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase)
            ? SellerLeadRequirements
            : BuyerRequirements;

    public static IReadOnlyList<DocumentRequirementSpec> GetPropertyMatrixSpecs(bool requiresRepresentativeAuthorization)
    {
        return SellerPropertyRequirements
            .Select(spec => string.Equals(spec.DocumentType, CustomerDocumentTypes.SpaOrCorporateAuthorization, StringComparison.Ordinal) &&
                            requiresRepresentativeAuthorization
                ? spec with
                {
                    RequirementLevel = RequirementLevels.Required,
                    RequirementReason = "Required for this property because representative authorization (SPA / Corporate) applies."
                }
                : spec)
            .ToArray();
    }

    public static string SanitizeOriginalFileName(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            return "document";
        }

        var fileNameOnly = Path.GetFileName(rawFileName.Replace('\\', '/').Trim());
        var cleanedChars = fileNameOnly
            .Where(ch => !char.IsControl(ch) && ch != Path.DirectorySeparatorChar && ch != Path.AltDirectorySeparatorChar)
            .ToArray();

        var sanitized = new string(cleanedChars).Trim();
        if (sanitized.Length == 0)
        {
            return "document";
        }

        if (sanitized.Length <= MaxOriginalFileNameLength)
        {
            return sanitized;
        }

        var ext = Path.GetExtension(sanitized);
        var maxStemLength = Math.Max(1, MaxOriginalFileNameLength - ext.Length);
        return string.Concat(sanitized.AsSpan(0, maxStemLength), ext);
    }

    public static Dictionary<string, string> ValidateUploadMetadata(
        string leadType,
        string? rawDocumentType,
        int? propertyId,
        DateOnly? expirationDate,
        string? submissionNotes,
        DateOnly todayUtc,
        out string matchedDocumentType,
        out string? normalizedNotes)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        matchedDocumentType = string.Empty;
        normalizedNotes = string.IsNullOrWhiteSpace(submissionNotes) ? null : submissionNotes.Trim();

        var trimmedType = rawDocumentType?.Trim() ?? string.Empty;
        if (trimmedType.Length == 0)
        {
            errors["DocumentType"] = "DocumentType is required.";
        }
        else
        {
            var matched = CustomerDocumentTypes.All.FirstOrDefault(t =>
                string.Equals(t, trimmedType, StringComparison.OrdinalIgnoreCase));

            if (matched is null)
            {
                errors["DocumentType"] =
                    $"DocumentType must be one of: {string.Join(", ", CustomerDocumentTypes.All)}.";
            }
            else
            {
                matchedDocumentType = matched;

                var applicable = string.Equals(leadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase)
                    ? CustomerDocumentTypes.SellerApplicable
                    : CustomerDocumentTypes.BuyerApplicable;

                if (!applicable.Contains(matched, StringComparer.Ordinal))
                {
                    errors["DocumentType"] =
                        $"DocumentType '{matched}' does not apply to a '{leadType}' lead.";
                }
                else if (CustomerDocumentTypes.IsPropertyScoped(matched))
                {
                    if (!propertyId.HasValue || propertyId.Value <= 0)
                    {
                        errors["PropertyId"] =
                            $"PropertyId is required for property-specific document type '{matched}'.";
                    }
                }
                else if (propertyId.HasValue)
                {
                    errors["PropertyId"] =
                        $"PropertyId must not be supplied for Lead-scoped document type '{matched}'.";
                }
            }
        }

        if (expirationDate.HasValue)
        {
            if (expirationDate.Value < todayUtc)
            {
                errors["ExpirationDate"] = "ExpirationDate cannot already be expired at submission time.";
            }
            else if (expirationDate.Value > todayUtc.AddYears(50))
            {
                errors["ExpirationDate"] = "ExpirationDate is too far in the future.";
            }
        }

        if (normalizedNotes is not null && normalizedNotes.Length > MaxNotesLength)
        {
            errors["SubmissionNotes"] = $"SubmissionNotes cannot exceed {MaxNotesLength} characters.";
        }

        return errors;
    }

    public static bool CanAgentReplace(string? currentStatus) =>
        string.Equals(currentStatus, CustomerDocumentStatuses.Rejected, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(currentStatus, CustomerDocumentStatuses.ReplacementRequired, StringComparison.OrdinalIgnoreCase);

    public static (bool IsAllowed, int HttpStatusCode, string? ErrorMessage, Dictionary<string, string> FieldErrors)
        ValidateVersionPinnedDecision(
            int? expectedVersionNumber,
            int actualVersionNumber,
            string currentStatus,
            bool allowApprovedSource,
            string? rawReason,
            bool requireReason,
            string? rawReviewNotes,
            out string? trimmedReason,
            out string? trimmedReviewNotes)
    {
        var fieldErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        trimmedReason = string.IsNullOrWhiteSpace(rawReason) ? null : rawReason.Trim();
        trimmedReviewNotes = string.IsNullOrWhiteSpace(rawReviewNotes) ? null : rawReviewNotes.Trim();

        if (!expectedVersionNumber.HasValue || expectedVersionNumber.Value <= 0)
        {
            fieldErrors["ExpectedVersionNumber"] = "ExpectedVersionNumber must be a positive integer matching the reviewed document version.";
        }

        if (requireReason)
        {
            if (trimmedReason is null)
            {
                fieldErrors["Reason"] = "Reason is required when rejecting a document or requesting a replacement.";
            }
            else if (trimmedReason.Length > MaxReasonLength)
            {
                fieldErrors["Reason"] = $"Reason cannot exceed {MaxReasonLength} characters.";
            }
        }
        else if (trimmedReason is not null && trimmedReason.Length > MaxReasonLength)
        {
            fieldErrors["Reason"] = $"Reason cannot exceed {MaxReasonLength} characters.";
        }

        if (trimmedReviewNotes is not null && trimmedReviewNotes.Length > MaxNotesLength)
        {
            fieldErrors["ReviewNotes"] = $"ReviewNotes cannot exceed {MaxNotesLength} characters.";
        }

        if (fieldErrors.Count > 0)
        {
            return (false, StatusCodes.Status400BadRequest, "Validation failed.", fieldErrors);
        }

        if (expectedVersionNumber!.Value != actualVersionNumber)
        {
            return (
                false,
                StatusCodes.Status409Conflict,
                $"Concurrency conflict: this document was updated to version v{actualVersionNumber}. Refresh and inspect the latest submission before making a decision.",
                fieldErrors);
        }

        bool isPending = string.Equals(currentStatus, CustomerDocumentStatuses.PendingReview, StringComparison.OrdinalIgnoreCase);
        bool isApproved = string.Equals(currentStatus, CustomerDocumentStatuses.Approved, StringComparison.OrdinalIgnoreCase);

        if (!isPending && !(allowApprovedSource && isApproved))
        {
            string allowedLabel = allowApprovedSource
                ? $"{CustomerDocumentStatuses.PendingReview} or {CustomerDocumentStatuses.Approved}"
                : CustomerDocumentStatuses.PendingReview;

            return (
                false,
                StatusCodes.Status409Conflict,
                $"Cannot apply this decision because the document is currently '{currentStatus}'. Expected status: {allowedLabel}.",
                fieldErrors);
        }

        return (true, StatusCodes.Status200OK, null, fieldErrors);
    }

    public static bool IsExpired(DateOnly? expirationDate, DateOnly todayUtc) =>
        expirationDate.HasValue && expirationDate.Value < todayUtc;

    public static (bool IsAllowed, int HttpStatusCode, string? ErrorMessage) EvaluateContentAccess(
        string? securityScanStatus,
        bool isDisposed,
        DateTime retentionExpiresAtUtc,
        bool encryptAtRest,
        string? wrappedEncryptionKey,
        DateTime utcNow)
    {
        if (!string.Equals(securityScanStatus, DocumentSecurityScanStatuses.Passed, StringComparison.OrdinalIgnoreCase))
        {
            return (
                false,
                StatusCodes.Status409Conflict,
                "Document preview and download are blocked because security screening did not pass.");
        }

        if (isDisposed ||
            retentionExpiresAtUtc <= utcNow ||
            (encryptAtRest && string.IsNullOrWhiteSpace(wrappedEncryptionKey)))
        {
            return (
                false,
                StatusCodes.Status410Gone,
                "This document version has passed its retention period or has been disposed and is no longer available.");
        }

        return (true, StatusCodes.Status200OK, null);
    }

    public static bool IsApprovedAndValid(CustomerDocument doc, DateOnly todayUtc) =>
        doc is not null &&
        !doc.IsDisposed &&
        string.Equals(doc.SecurityScanStatus, DocumentSecurityScanStatuses.Passed, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(doc.Status, CustomerDocumentStatuses.Approved, StringComparison.OrdinalIgnoreCase) &&
        !IsExpired(doc.ExpirationDate, todayUtc);

    public static bool RequiresFinancingDocumentation(string? financingType)
    {
        if (string.IsNullOrWhiteSpace(financingType))
        {
            return false;
        }

        return !CashFinancingLabels.Contains(financingType.Trim());
    }

    public static IReadOnlyList<string> ParseAdditionalDocumentTypes(string? rawCsv, out Dictionary<string, string> errors)
    {
        errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rawCsv))
        {
            return Array.Empty<string>();
        }

        var parts = rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in parts)
        {
            var matched = CustomerDocumentTypes.BuyerApplicable.FirstOrDefault(t =>
                string.Equals(t, part, StringComparison.OrdinalIgnoreCase));

            if (matched is null)
            {
                errors["RequiredAdditionalDocumentTypes"] =
                    $"Unsupported buyer additional document type '{part}'. Allowed values: {string.Join(", ", CustomerDocumentTypes.BuyerApplicable)}.";
                return Array.Empty<string>();
            }

            if (seen.Add(matched))
            {
                result.Add(matched);
            }
        }

        return result;
    }

    /// <summary>
    /// Enforces transaction due diligence before accepting a Buyer offer and closing its Sales Opportunity as Won.
    /// Lead qualification and Lead-to-Customer conversion remain unrestricted.
    /// </summary>
    public static MilestoneVerificationResult EvaluateBuyerOfferAcceptanceGate(
        string? leadType,
        string? financingType,
        bool requiresSourceOfFundsVerification,
        string? requiredAdditionalDocumentTypesCsv,
        IEnumerable<CustomerDocument> leadDocuments,
        DateOnly todayUtc)
    {
        ArgumentNullException.ThrowIfNull(leadDocuments);

        if (!string.Equals(leadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return new MilestoneVerificationResult(true, Array.Empty<string>(), null);
        }

        var requiredTypes = new List<string> { CustomerDocumentTypes.GovernmentId };

        if (RequiresFinancingDocumentation(financingType) || requiresSourceOfFundsVerification)
        {
            requiredTypes.Add(CustomerDocumentTypes.ProofOfIncomeOrFunds);
        }

        var extraTypes = ParseAdditionalDocumentTypes(requiredAdditionalDocumentTypesCsv, out _);
        foreach (var extra in extraTypes)
        {
            if (!requiredTypes.Contains(extra, StringComparer.OrdinalIgnoreCase))
            {
                requiredTypes.Add(extra);
            }
        }

        var leadScopedDocs = leadDocuments
            .Where(d => d.PropertyId is null)
            .ToList();

        var missingOrUnmet = new List<string>();
        foreach (var reqType in requiredTypes)
        {
            var doc = leadScopedDocs.FirstOrDefault(d =>
                string.Equals(d.DocumentType, reqType, StringComparison.OrdinalIgnoreCase));

            var label = GetDisplayLabel(reqType);
            if (doc is null)
            {
                missingOrUnmet.Add($"{label} (Missing)");
            }
            else if (!string.Equals(doc.Status, CustomerDocumentStatuses.Approved, StringComparison.OrdinalIgnoreCase))
            {
                missingOrUnmet.Add($"{label} ({doc.Status})");
            }
            else if (IsExpired(doc.ExpirationDate, todayUtc))
            {
                missingOrUnmet.Add($"{label} (Expired on {doc.ExpirationDate!.Value:yyyy-MM-dd})");
            }
            else if (doc.IsDisposed || !string.Equals(doc.SecurityScanStatus, DocumentSecurityScanStatuses.Passed, StringComparison.OrdinalIgnoreCase))
            {
                missingOrUnmet.Add($"{label} (Unavailable or requires replacement)");
            }
        }

        if (missingOrUnmet.Count == 0)
        {
            return new MilestoneVerificationResult(true, Array.Empty<string>(), null);
        }

        return new MilestoneVerificationResult(
            IsSatisfied: false,
            MissingOrUnmetRequirements: missingOrUnmet,
            BlockingMessage:
                $"Cannot accept offer until buyer transaction due diligence documents are approved and valid: {string.Join("; ", missingOrUnmet)}.");
    }

    /// <summary>
    /// Enforces Seller identity + strictly property-specific ownership/authority verification before
    /// approving or publishing a Seller-linked property listing. Standalone company listings remain unaffected.
    /// </summary>
    public static MilestoneVerificationResult EvaluateSellerPropertyVerificationGate(
        int propertyId,
        int? sellerLeadId,
        bool requiresRepresentativeAuthorization,
        Lead? sellerLead,
        IEnumerable<CustomerDocument> sellerLeadAndPropertyDocuments,
        DateOnly todayUtc)
    {
        ArgumentNullException.ThrowIfNull(sellerLeadAndPropertyDocuments);

        if (!sellerLeadId.HasValue)
        {
            return new MilestoneVerificationResult(true, Array.Empty<string>(), null);
        }

        if (sellerLead is null ||
            sellerLead.LeadId != sellerLeadId.Value ||
            !sellerLead.IsActive ||
            !string.Equals(sellerLead.LeadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase))
        {
            return new MilestoneVerificationResult(
                IsSatisfied: false,
                MissingOrUnmetRequirements: ["Valid active Seller Lead association"],
                BlockingMessage:
                    $"Cannot approve or publish property {propertyId} because its SellerLeadId ({sellerLeadId.Value}) does not reference an active Seller lead.");
        }

        var docs = sellerLeadAndPropertyDocuments.ToList();
        var unmet = new List<string>();

        // 1. Seller Lead-scoped identity check (PropertyId == null)
        CheckRequirement(
            unmet,
            CustomerDocumentTypes.GovernmentId,
            docs.FirstOrDefault(d =>
                d.LeadId == sellerLeadId.Value &&
                d.PropertyId is null &&
                string.Equals(d.DocumentType, CustomerDocumentTypes.GovernmentId, StringComparison.OrdinalIgnoreCase)),
            todayUtc);

        // 2. Strictly Property-scoped ownership & authority checks (PropertyId == propertyId)
        CheckRequirement(
            unmet,
            CustomerDocumentTypes.ProofOfOwnershipTitle,
            docs.FirstOrDefault(d =>
                d.LeadId == sellerLeadId.Value &&
                d.PropertyId == propertyId &&
                string.Equals(d.DocumentType, CustomerDocumentTypes.ProofOfOwnershipTitle, StringComparison.OrdinalIgnoreCase)),
            todayUtc);

        CheckRequirement(
            unmet,
            CustomerDocumentTypes.AuthorityToSell,
            docs.FirstOrDefault(d =>
                d.LeadId == sellerLeadId.Value &&
                d.PropertyId == propertyId &&
                string.Equals(d.DocumentType, CustomerDocumentTypes.AuthorityToSell, StringComparison.OrdinalIgnoreCase)),
            todayUtc);

        if (requiresRepresentativeAuthorization)
        {
            CheckRequirement(
                unmet,
                CustomerDocumentTypes.SpaOrCorporateAuthorization,
                docs.FirstOrDefault(d =>
                    d.LeadId == sellerLeadId.Value &&
                    d.PropertyId == propertyId &&
                    string.Equals(d.DocumentType, CustomerDocumentTypes.SpaOrCorporateAuthorization, StringComparison.OrdinalIgnoreCase)),
                todayUtc);
        }

        if (unmet.Count == 0)
        {
            return new MilestoneVerificationResult(true, Array.Empty<string>(), null);
        }

        return new MilestoneVerificationResult(
            IsSatisfied: false,
            MissingOrUnmetRequirements: unmet,
            BlockingMessage:
                $"Cannot approve or publish Seller-linked property until required Seller and property-specific verification documents are approved and valid: {string.Join("; ", unmet)}.");
    }

    public static (ValidatedQueueQuery? Query, Dictionary<string, string> Errors) ValidateReviewQueueQuery(
        int? page,
        int? pageSize,
        string? status,
        string? leadType,
        string? documentType,
        string? assignedAgentUserId,
        string? search)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        int resolvedPage = page ?? DefaultQueuePage;
        if (resolvedPage < 1)
        {
            errors["page"] = "page must be at least 1.";
        }

        int resolvedPageSize = pageSize ?? DefaultQueuePageSize;
        if (resolvedPageSize < 1 || resolvedPageSize > MaxQueuePageSize)
        {
            errors["pageSize"] = $"pageSize must be between 1 and {MaxQueuePageSize}.";
        }

        string? matchedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmed = status.Trim();
            matchedStatus = CustomerDocumentStatuses.All.FirstOrDefault(s =>
                string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));

            if (matchedStatus is null)
            {
                errors["status"] =
                    $"status must be one of: {string.Join(", ", CustomerDocumentStatuses.All)}.";
            }
        }

        string? matchedLeadType = null;
        if (!string.IsNullOrWhiteSpace(leadType))
        {
            var trimmed = leadType.Trim();
            matchedLeadType = LeadTypes.All.FirstOrDefault(t =>
                string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));

            if (matchedLeadType is null)
            {
                errors["leadType"] = $"leadType must be one of: {string.Join(", ", LeadTypes.All)}.";
            }
        }

        string? matchedDocType = null;
        if (!string.IsNullOrWhiteSpace(documentType))
        {
            var trimmed = documentType.Trim();
            matchedDocType = CustomerDocumentTypes.All.FirstOrDefault(d =>
                string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase));

            if (matchedDocType is null)
            {
                errors["documentType"] =
                    $"documentType must be one of: {string.Join(", ", CustomerDocumentTypes.All)}.";
            }
        }

        var trimmedAgent = string.IsNullOrWhiteSpace(assignedAgentUserId) ? null : assignedAgentUserId.Trim();
        if (trimmedAgent is not null && trimmedAgent.Length > 450)
        {
            errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
        {
            errors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedQueueQuery(
            resolvedPage,
            resolvedPageSize,
            matchedStatus,
            matchedLeadType,
            matchedDocType,
            trimmedAgent,
            trimmedSearch), errors);
    }

    private static void CheckRequirement(
        List<string> unmet,
        string documentType,
        CustomerDocument? doc,
        DateOnly todayUtc)
    {
        var label = GetDisplayLabel(documentType);
        if (doc is null)
        {
            unmet.Add($"{label} (Missing)");
        }
        else if (!string.Equals(doc.Status, CustomerDocumentStatuses.Approved, StringComparison.OrdinalIgnoreCase))
        {
            unmet.Add($"{label} ({doc.Status})");
        }
        else if (IsExpired(doc.ExpirationDate, todayUtc))
        {
            unmet.Add($"{label} (Expired on {doc.ExpirationDate!.Value:yyyy-MM-dd})");
        }
        else if (doc.IsDisposed || !string.Equals(doc.SecurityScanStatus, DocumentSecurityScanStatuses.Passed, StringComparison.OrdinalIgnoreCase))
        {
            unmet.Add($"{label} (Unavailable or requires replacement)");
        }
    }
}
