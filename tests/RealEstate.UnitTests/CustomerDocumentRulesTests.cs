using Microsoft.AspNetCore.Http;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerDocumentRulesTests
{
    private static CustomerDocument CreateDoc(
        string documentType,
        string status = CustomerDocumentStatuses.Approved,
        int leadId = 10,
        int? propertyId = null,
        DateOnly? expirationDate = null,
        string scanStatus = DocumentSecurityScanStatuses.Passed,
        bool isDisposed = false) =>
        new()
        {
            CustomerDocumentId = 1,
            DocumentCode = "DOC-2026-000001",
            LeadId = leadId,
            PropertyId = propertyId,
            DocumentType = documentType,
            Status = status,
            CurrentVersionNumber = 1,
            OriginalFileName = "sample.pdf",
            StoredFileKey = "company-1/db-1/lead-10/v1-abc.enc",
            ContentType = "application/pdf",
            FileSizeBytes = 1024,
            Sha256Hash = "deadbeef",
            SecurityScanStatus = scanStatus,
            ExpirationDate = expirationDate,
            IsDisposed = isDisposed
        };

    [Fact]
    public void BuyerAndSellerRequirementMatrices_FollowRevisedDecisions()
    {
        var buyerSpecs = CustomerDocumentRules.GetLeadMatrixSpecs(LeadTypes.Buyer);
        Assert.Equal(4, buyerSpecs.Count);
        Assert.Contains(buyerSpecs, s =>
            s.DocumentType == CustomerDocumentTypes.GovernmentId &&
            s.RequirementLevel == CustomerDocumentRules.RequirementLevels.Required &&
            !s.IsPropertyScoped);
        Assert.Contains(buyerSpecs, s =>
            s.DocumentType == CustomerDocumentTypes.ProofOfIncomeOrFunds &&
            s.RequirementLevel == CustomerDocumentRules.RequirementLevels.Conditional &&
            !s.IsPropertyScoped);
        Assert.Contains(buyerSpecs, s =>
            s.DocumentType == CustomerDocumentTypes.TaxIdentificationDocument &&
            s.RequirementLevel == CustomerDocumentRules.RequirementLevels.Optional);
        Assert.Contains(buyerSpecs, s =>
            s.DocumentType == CustomerDocumentTypes.BuyerIntentForm &&
            s.RequirementLevel == CustomerDocumentRules.RequirementLevels.Optional);

        var sellerLeadSpecs = CustomerDocumentRules.GetLeadMatrixSpecs(LeadTypes.Seller);
        Assert.Single(sellerLeadSpecs);
        Assert.Equal(CustomerDocumentTypes.GovernmentId, sellerLeadSpecs[0].DocumentType);
        Assert.False(sellerLeadSpecs[0].IsPropertyScoped);

        var propertyStandardSpecs = CustomerDocumentRules.GetPropertyMatrixSpecs(requiresRepresentativeAuthorization: false);
        Assert.Equal(4, propertyStandardSpecs.Count);
        Assert.All(propertyStandardSpecs, s => Assert.True(s.IsPropertyScoped));
        Assert.Equal(CustomerDocumentRules.RequirementLevels.Required,
            propertyStandardSpecs.Single(s => s.DocumentType == CustomerDocumentTypes.ProofOfOwnershipTitle).RequirementLevel);
        Assert.Equal(CustomerDocumentRules.RequirementLevels.Required,
            propertyStandardSpecs.Single(s => s.DocumentType == CustomerDocumentTypes.AuthorityToSell).RequirementLevel);
        Assert.Equal(CustomerDocumentRules.RequirementLevels.Conditional,
            propertyStandardSpecs.Single(s => s.DocumentType == CustomerDocumentTypes.TaxDeclarationOrReceipt).RequirementLevel);
        Assert.Equal(CustomerDocumentRules.RequirementLevels.Conditional,
            propertyStandardSpecs.Single(s => s.DocumentType == CustomerDocumentTypes.SpaOrCorporateAuthorization).RequirementLevel);

        var propertySpaSpecs = CustomerDocumentRules.GetPropertyMatrixSpecs(requiresRepresentativeAuthorization: true);
        Assert.Equal(CustomerDocumentRules.RequirementLevels.Required,
            propertySpaSpecs.Single(s => s.DocumentType == CustomerDocumentTypes.SpaOrCorporateAuthorization).RequirementLevel);
    }

    [Fact]
    public void ValidateUploadMetadata_EnforcesLeadTypeApplicabilityAndStrictPropertyScope()
    {
        var today = new DateOnly(2026, 12, 10);

        // Seller property-scoped doc rejected on Buyer lead
        var buyerPropErrs = CustomerDocumentRules.ValidateUploadMetadata(
            LeadTypes.Buyer,
            CustomerDocumentTypes.ProofOfOwnershipTitle,
            propertyId: 5,
            expirationDate: null,
            submissionNotes: null,
            today,
            out _,
            out _);
        Assert.Contains("DocumentType", buyerPropErrs.Keys);

        // PropertyId missing for property-scoped Seller document
        var missingPropErrs = CustomerDocumentRules.ValidateUploadMetadata(
            LeadTypes.Seller,
            CustomerDocumentTypes.AuthorityToSell,
            propertyId: null,
            expirationDate: null,
            submissionNotes: null,
            today,
            out _,
            out _);
        Assert.Contains("PropertyId", missingPropErrs.Keys);

        // PropertyId supplied for Lead-scoped GovernmentId
        var extraPropErrs = CustomerDocumentRules.ValidateUploadMetadata(
            LeadTypes.Seller,
            CustomerDocumentTypes.GovernmentId,
            propertyId: 5,
            expirationDate: null,
            submissionNotes: null,
            today,
            out _,
            out _);
        Assert.Contains("PropertyId", extraPropErrs.Keys);

        // Expired document rejected on upload
        var expiredErrs = CustomerDocumentRules.ValidateUploadMetadata(
            LeadTypes.Buyer,
            CustomerDocumentTypes.GovernmentId,
            propertyId: null,
            expirationDate: today.AddDays(-1),
            submissionNotes: null,
            today,
            out _,
            out _);
        Assert.Contains("ExpirationDate", expiredErrs.Keys);

        // Valid Property-scoped Seller submission succeeds
        var okErrs = CustomerDocumentRules.ValidateUploadMetadata(
            LeadTypes.Seller,
            CustomerDocumentTypes.ProofOfOwnershipTitle,
            propertyId: 5,
            expirationDate: null,
            submissionNotes: "TCT clean scan",
            today,
            out var matchedType,
            out var normalizedNotes);
        Assert.Empty(okErrs);
        Assert.Equal(CustomerDocumentTypes.ProofOfOwnershipTitle, matchedType);
        Assert.Equal("TCT clean scan", normalizedNotes);
    }

    [Fact]
    public void BuyerOfferAcceptanceGate_DoesNotRequireProofOfFundsForCashWithoutRiskFlag_AndEnforcesFinancingOrAdditionalDocs()
    {
        var today = new DateOnly(2026, 12, 10);
        var validIdOnly = new[]
        {
            CreateDoc(CustomerDocumentTypes.GovernmentId, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null, expirationDate: today.AddYears(1))
        };

        // 1. Pure Cash offer without source-of-funds flag succeeds with approved GovernmentId only
        var cashResult = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer,
            financingType: "Cash",
            requiresSourceOfFundsVerification: false,
            requiredAdditionalDocumentTypesCsv: null,
            validIdOnly,
            today);
        Assert.True(cashResult.IsSatisfied);

        // 2. Bank-financed offer requires ProofOfIncomeOrFunds
        var bankResultBlocked = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer,
            financingType: "Bank Financing",
            requiresSourceOfFundsVerification: false,
            requiredAdditionalDocumentTypesCsv: null,
            validIdOnly,
            today);
        Assert.False(bankResultBlocked.IsSatisfied);
        Assert.Contains(bankResultBlocked.MissingOrUnmetRequirements, m => m.Contains("Proof of Income"));

        // 3. Cash offer WITH risk-based Source-of-Funds flag requires ProofOfIncomeOrFunds
        var riskFlagBlocked = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer,
            financingType: "Spot Cash",
            requiresSourceOfFundsVerification: true,
            requiredAdditionalDocumentTypesCsv: null,
            validIdOnly,
            today);
        Assert.False(riskFlagBlocked.IsSatisfied);
        Assert.Contains(riskFlagBlocked.MissingOrUnmetRequirements, m => m.Contains("Proof of Income"));

        // 4. Additional required transaction documents are enforced when specified on the offer
        var extraRequiredBlocked = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer,
            financingType: "Cash",
            requiresSourceOfFundsVerification: false,
            requiredAdditionalDocumentTypesCsv: $"{CustomerDocumentTypes.BuyerIntentForm},{CustomerDocumentTypes.TaxIdentificationDocument}",
            validIdOnly,
            today);
        Assert.False(extraRequiredBlocked.IsSatisfied);
        Assert.Equal(2, extraRequiredBlocked.MissingOrUnmetRequirements.Count);

        // 5. All conditional & additional docs approved -> passes
        var allBuyerDocs = new[]
        {
            CreateDoc(CustomerDocumentTypes.GovernmentId, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null, expirationDate: today.AddYears(1)),
            CreateDoc(CustomerDocumentTypes.ProofOfIncomeOrFunds, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null, expirationDate: today.AddMonths(3)),
            CreateDoc(CustomerDocumentTypes.BuyerIntentForm, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null),
            CreateDoc(CustomerDocumentTypes.TaxIdentificationDocument, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null),
        };
        var fullOk = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer,
            financingType: "Bank Financing",
            requiresSourceOfFundsVerification: true,
            requiredAdditionalDocumentTypesCsv: $"{CustomerDocumentTypes.BuyerIntentForm},{CustomerDocumentTypes.TaxIdentificationDocument}",
            allBuyerDocs,
            today);
        Assert.True(fullOk.IsSatisfied);
    }

    [Fact]
    public void BuyerOfferAcceptanceGate_RejectsExpiredOrPendingGovernmentId()
    {
        var today = new DateOnly(2026, 12, 10);

        var expiredId = new[]
        {
            CreateDoc(CustomerDocumentTypes.GovernmentId, CustomerDocumentStatuses.Approved, leadId: 10, propertyId: null, expirationDate: today.AddDays(-1))
        };
        var expiredResult = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer, "Cash", false, null, expiredId, today);
        Assert.False(expiredResult.IsSatisfied);
        Assert.Contains(expiredResult.MissingOrUnmetRequirements, m => m.Contains("Expired"));

        var pendingId = new[]
        {
            CreateDoc(CustomerDocumentTypes.GovernmentId, CustomerDocumentStatuses.PendingReview, leadId: 10, propertyId: null)
        };
        var pendingResult = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
            LeadTypes.Buyer, "Cash", false, null, pendingId, today);
        Assert.False(pendingResult.IsSatisfied);
        Assert.Contains(pendingResult.MissingOrUnmetRequirements, m => m.Contains("PendingReview"));
    }

    [Fact]
    public void SellerPropertyVerificationGate_IsolatesMultiplePropertiesPerSellerLeadAndAllowsStandaloneListings()
    {
        var today = new DateOnly(2026, 12, 10);

        // 1. Standalone company-owned listing (SellerLeadId == null) is unaffected
        var standaloneResult = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            propertyId: 100,
            sellerLeadId: null,
            requiresRepresentativeAuthorization: true,
            sellerLead: null,
            Array.Empty<CustomerDocument>(),
            today);
        Assert.True(standaloneResult.IsSatisfied);

        var sellerLead = new Lead
        {
            LeadId = 20,
            LeadCode = "LEAD-2026-000020",
            LeadType = LeadTypes.Seller,
            FirstName = "Elena",
            LastName = "Reyes",
            IsActive = true
        };

        // 2. Approved ID + Property 101 Title & Authority — Property 101 passes, Property 102 MUST STILL FAIL!
        var docs = new[]
        {
            CreateDoc(CustomerDocumentTypes.GovernmentId, CustomerDocumentStatuses.Approved, leadId: 20, propertyId: null, expirationDate: today.AddYears(2)),
            CreateDoc(CustomerDocumentTypes.ProofOfOwnershipTitle, CustomerDocumentStatuses.Approved, leadId: 20, propertyId: 101),
            CreateDoc(CustomerDocumentTypes.AuthorityToSell, CustomerDocumentStatuses.Approved, leadId: 20, propertyId: 101, expirationDate: today.AddMonths(6)),
        };

        var prop101Result = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            propertyId: 101,
            sellerLeadId: 20,
            requiresRepresentativeAuthorization: false,
            sellerLead,
            docs,
            today);
        Assert.True(prop101Result.IsSatisfied);

        var prop102Result = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            propertyId: 102,
            sellerLeadId: 20,
            requiresRepresentativeAuthorization: false,
            sellerLead,
            docs,
            today);
        Assert.False(prop102Result.IsSatisfied);
        Assert.Equal(2, prop102Result.MissingOrUnmetRequirements.Count);

        // 3. Representative authorization required on Property 101 blocks until SpaOrCorporateAuthorization is approved
        var spaRequiredBlocked = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            propertyId: 101,
            sellerLeadId: 20,
            requiresRepresentativeAuthorization: true,
            sellerLead,
            docs,
            today);
        Assert.False(spaRequiredBlocked.IsSatisfied);
        Assert.Contains(spaRequiredBlocked.MissingOrUnmetRequirements, m => m.Contains("SPA"));

        var docsWithSpa = docs.Append(
            CreateDoc(CustomerDocumentTypes.SpaOrCorporateAuthorization, CustomerDocumentStatuses.Approved, leadId: 20, propertyId: 101, expirationDate: today.AddMonths(6)));

        var spaReady = CustomerDocumentRules.EvaluateSellerPropertyVerificationGate(
            propertyId: 101,
            sellerLeadId: 20,
            requiresRepresentativeAuthorization: true,
            sellerLead,
            docsWithSpa,
            today);
        Assert.True(spaReady.IsSatisfied);
    }

    [Fact]
    public void ValidateVersionPinnedDecision_EnforcesStaleVersionConflictAndMandatoryRejectionReason()
    {
        // Stale ExpectedVersionNumber -> 409 Conflict
        var stale = CustomerDocumentRules.ValidateVersionPinnedDecision(
            expectedVersionNumber: 1,
            actualVersionNumber: 2,
            currentStatus: CustomerDocumentStatuses.PendingReview,
            allowApprovedSource: false,
            rawReason: null,
            requireReason: false,
            rawReviewNotes: null,
            out _,
            out _);
        Assert.False(stale.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, stale.HttpStatusCode);

        // Missing Reason on Reject -> 400 Bad Request
        var missingReason = CustomerDocumentRules.ValidateVersionPinnedDecision(
            expectedVersionNumber: 2,
            actualVersionNumber: 2,
            currentStatus: CustomerDocumentStatuses.PendingReview,
            allowApprovedSource: false,
            rawReason: "   ",
            requireReason: true,
            rawReviewNotes: null,
            out _,
            out _);
        Assert.False(missingReason.IsAllowed);
        Assert.Equal(StatusCodes.Status400BadRequest, missingReason.HttpStatusCode);
        Assert.Contains("Reason", missingReason.FieldErrors.Keys);

        // Cannot approve an already Rejected doc directly -> 409 Conflict
        var wrongStatus = CustomerDocumentRules.ValidateVersionPinnedDecision(
            expectedVersionNumber: 2,
            actualVersionNumber: 2,
            currentStatus: CustomerDocumentStatuses.Rejected,
            allowApprovedSource: false,
            rawReason: null,
            requireReason: false,
            rawReviewNotes: null,
            out _,
            out _);
        Assert.False(wrongStatus.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, wrongStatus.HttpStatusCode);

        // RequestReplacement allowed from Approved when Reason provided
        var requestReplaceFromApproved = CustomerDocumentRules.ValidateVersionPinnedDecision(
            expectedVersionNumber: 2,
            actualVersionNumber: 2,
            currentStatus: CustomerDocumentStatuses.Approved,
            allowApprovedSource: true,
            rawReason: "ID scan is blurry; upload clearer copy.",
            requireReason: true,
            rawReviewNotes: "Please use 300 DPI.",
            out var trimmedReason,
            out var trimmedNotes);
        Assert.True(requestReplaceFromApproved.IsAllowed);
        Assert.Equal("ID scan is blurry; upload clearer copy.", trimmedReason);
        Assert.Equal("Please use 300 DPI.", trimmedNotes);

        // Agent replace permission check
        Assert.False(CustomerDocumentRules.CanAgentReplace(CustomerDocumentStatuses.PendingReview));
        Assert.False(CustomerDocumentRules.CanAgentReplace(CustomerDocumentStatuses.Approved));
        Assert.True(CustomerDocumentRules.CanAgentReplace(CustomerDocumentStatuses.Rejected));
        Assert.True(CustomerDocumentRules.CanAgentReplace(CustomerDocumentStatuses.ReplacementRequired));
    }

    [Fact]
    public void ValidateReviewQueueQuery_RespectsMaxPageSize50AndValidatesFilters()
    {
        var (_, errsTooBig) = CustomerDocumentRules.ValidateReviewQueueQuery(
            page: 1,
            pageSize: 51,
            status: null,
            leadType: null,
            documentType: null,
            assignedAgentUserId: null,
            search: null);
        Assert.Contains("pageSize", errsTooBig.Keys);

        var (valid, errsValid) = CustomerDocumentRules.ValidateReviewQueueQuery(
            page: 2,
            pageSize: 50,
            status: "pendingreview",
            leadType: "seller",
            documentType: "authoritytosell",
            assignedAgentUserId: " agent-1 ",
            search: "  Maria  ");
        Assert.Empty(errsValid);
        Assert.NotNull(valid);
        Assert.Equal(2, valid!.Page);
        Assert.Equal(50, valid.PageSize);
        Assert.Equal(CustomerDocumentStatuses.PendingReview, valid.Status);
        Assert.Equal(LeadTypes.Seller, valid.LeadType);
        Assert.Equal(CustomerDocumentTypes.AuthorityToSell, valid.DocumentType);
        Assert.Equal("agent-1", valid.AssignedAgentUserId);
        Assert.Equal("Maria", valid.Search);
    }

    [Fact]
    public void EvaluateContentAccess_BlocksUnscannedDisposedMissingKeyAndExpiredBeforePurge()
    {
        var utcNow = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        // Unscanned / rejected scan -> 409 Conflict
        var scanFailed = CustomerDocumentRules.EvaluateContentAccess(
            DocumentSecurityScanStatuses.Rejected,
            isDisposed: false,
            retentionExpiresAtUtc: utcNow.AddDays(10),
            encryptAtRest: true,
            wrappedEncryptionKey: "wrapped-key",
            utcNow: utcNow);
        Assert.False(scanFailed.IsAllowed);
        Assert.Equal(StatusCodes.Status409Conflict, scanFailed.HttpStatusCode);

        // Disposed -> 410 Gone
        var disposed = CustomerDocumentRules.EvaluateContentAccess(
            DocumentSecurityScanStatuses.Passed,
            isDisposed: true,
            retentionExpiresAtUtc: utcNow.AddDays(10),
            encryptAtRest: true,
            wrappedEncryptionKey: null,
            utcNow: utcNow);
        Assert.False(disposed.IsAllowed);
        Assert.Equal(StatusCodes.Status410Gone, disposed.HttpStatusCode);

        // Expired retention BEFORE purge runs -> 410 Gone
        var expiredBeforePurge = CustomerDocumentRules.EvaluateContentAccess(
            DocumentSecurityScanStatuses.Passed,
            isDisposed: false,
            retentionExpiresAtUtc: utcNow.AddSeconds(-1),
            encryptAtRest: true,
            wrappedEncryptionKey: "wrapped-key",
            utcNow: utcNow);
        Assert.False(expiredBeforePurge.IsAllowed);
        Assert.Equal(StatusCodes.Status410Gone, expiredBeforePurge.HttpStatusCode);

        // Missing wrapped key when EncryptAtRest is enabled -> 410 Gone
        var missingKey = CustomerDocumentRules.EvaluateContentAccess(
            DocumentSecurityScanStatuses.Passed,
            isDisposed: false,
            retentionExpiresAtUtc: utcNow.AddDays(10),
            encryptAtRest: true,
            wrappedEncryptionKey: null,
            utcNow: utcNow);
        Assert.False(missingKey.IsAllowed);
        Assert.Equal(StatusCodes.Status410Gone, missingKey.HttpStatusCode);

        // Passed, non-disposed, non-expired, key present -> 200 OK
        var ok = CustomerDocumentRules.EvaluateContentAccess(
            DocumentSecurityScanStatuses.Passed,
            isDisposed: false,
            retentionExpiresAtUtc: utcNow.AddDays(10),
            encryptAtRest: true,
            wrappedEncryptionKey: "wrapped-key",
            utcNow: utcNow);
        Assert.True(ok.IsAllowed);
        Assert.Equal(StatusCodes.Status200OK, ok.HttpStatusCode);
    }
}
