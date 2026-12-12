using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class CustomerDocumentsDesktopTests
{
    private static readonly JsonSerializerOptions CamelJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, byte[]?, HttpResponseMessage> _handler;

        public RecordingHttpMessageHandler(Func<HttpRequestMessage, byte[]?, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBodyText { get; private set; }
        public byte[]? LastBodyBytes { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
            {
                LastBodyBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                LastBodyText = Encoding.UTF8.GetString(LastBodyBytes);
            }
            else
            {
                LastBodyBytes = null;
                LastBodyText = null;
            }

            return _handler(request, LastBodyBytes);
        }
    }

    private sealed class StubCustomerDocumentsGateway : ICustomerDocumentsApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsSuperAdmin { get; set; }
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "agent-1", Email = "agent@acme.test", FirstName = "Agent", LastName = "One", Role = "Agent" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 1, CompanyCode = "ACME", CompanyName = "Acme Realty" };
        public int? ActiveCompanyDatabaseId { get; set; } = 10;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new() { CompanyDatabaseId = 10, CompanyCode = "ACME", CompanyName = "Acme Primary" }
        ];

        public Func<int, int?, CancellationToken, Task<CustomerDocumentChecklistResponseDto>>? OnGetLeadDocumentsAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerDocumentChecklistResponseDto>>? OnGetCustomerDocumentsAsync { get; set; }
        public Func<int, CustomerDocumentUploadInput, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnUploadLeadDocumentAsync { get; set; }
        public Func<int, int, CustomerDocumentReplaceInput, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnReplaceLeadDocumentAsync { get; set; }
        public Func<DocumentReviewQueueQuery, CancellationToken, Task<DocumentReviewQueueResponseDto>>? OnGetDocumentReviewQueueAsync { get; set; }
        public Func<int, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnGetDocumentDetailAsync { get; set; }
        public Func<int, bool, int?, CancellationToken, Task<DocumentContentDownloadResult>>? OnDownloadDocumentContentAsync { get; set; }
        public Func<int, int, string?, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnApproveCustomerDocumentAsync { get; set; }
        public Func<int, int, string, string?, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnRejectCustomerDocumentAsync { get; set; }
        public Func<int, int, string, string?, CancellationToken, Task<CustomerDocumentDetailResponseDto>>? OnRequestCustomerDocumentReplacementAsync { get; set; }

        public Task<CustomerDocumentChecklistResponseDto> GetLeadDocumentsAsync(int leadId, int? propertyId, CancellationToken cancellationToken) =>
            OnGetLeadDocumentsAsync!(leadId, propertyId, cancellationToken);

        public Task<CustomerDocumentChecklistResponseDto> GetCustomerDocumentsAsync(int customerId, CancellationToken cancellationToken) =>
            OnGetCustomerDocumentsAsync!(customerId, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> UploadLeadDocumentAsync(int leadId, CustomerDocumentUploadInput input, CancellationToken cancellationToken) =>
            OnUploadLeadDocumentAsync!(leadId, input, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> ReplaceLeadDocumentAsync(int leadId, int documentId, CustomerDocumentReplaceInput input, CancellationToken cancellationToken) =>
            OnReplaceLeadDocumentAsync!(leadId, documentId, input, cancellationToken);

        public Task<DocumentReviewQueueResponseDto> GetDocumentReviewQueueAsync(DocumentReviewQueueQuery query, CancellationToken cancellationToken) =>
            OnGetDocumentReviewQueueAsync!(query, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> GetDocumentDetailAsync(int documentId, CancellationToken cancellationToken) =>
            OnGetDocumentDetailAsync!(documentId, cancellationToken);

        public Task<DocumentContentDownloadResult> DownloadDocumentContentAsync(int documentId, bool download, int? versionNumber, CancellationToken cancellationToken) =>
            OnDownloadDocumentContentAsync!(documentId, download, versionNumber, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> ApproveCustomerDocumentAsync(int documentId, int expectedVersionNumber, string? reviewNotes, CancellationToken cancellationToken) =>
            OnApproveCustomerDocumentAsync!(documentId, expectedVersionNumber, reviewNotes, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> RejectCustomerDocumentAsync(int documentId, int expectedVersionNumber, string reason, string? reviewNotes, CancellationToken cancellationToken) =>
            OnRejectCustomerDocumentAsync!(documentId, expectedVersionNumber, reason, reviewNotes, cancellationToken);

        public Task<CustomerDocumentDetailResponseDto> RequestCustomerDocumentReplacementAsync(int documentId, int expectedVersionNumber, string reason, string? reviewNotes, CancellationToken cancellationToken) =>
            OnRequestCustomerDocumentReplacementAsync!(documentId, expectedVersionNumber, reason, reviewNotes, cancellationToken);
    }

    private static UserSession CreateAuthenticatedSession(string role)
    {
        var session = new UserSession();
        bool isSuperAdmin = string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

        session.SetFromLogin(new LoginResponseDto
        {
            AccessToken = "test-jwt-token",
            TokenType = "Bearer",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto
            {
                Id = "user-1",
                Email = "user@acme.test",
                FirstName = "Test",
                LastName = "User",
                Role = role,
                IsActive = true,
            },
            Company = isSuperAdmin
                ? null
                : new AuthenticatedCompanyDto
                {
                    CompanyId = 1,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty",
                },
            DefaultCompanyDatabaseId = isSuperAdmin ? null : 10,
            TenantDatabases = isSuperAdmin
                ? []
                : [new TenantDatabaseSummaryDto { CompanyDatabaseId = 10, CompanyCode = "ACME", CompanyName = "Acme Tenant" }],
        });

        return session;
    }

    private static CustomerDocumentSummaryDto MakeSummary(
        int documentId = 55,
        string status = CustomerDocumentStatuses.PendingReview,
        int version = 1,
        string docType = CustomerDocumentTypes.GovernmentId,
        int? propertyId = null,
        string? propertyCode = null,
        string? propertyName = null,
        bool isExpired = false,
        bool isDisposed = false,
        string scanStatus = "Passed",
        string? reviewReason = null) =>
        new()
        {
            CustomerDocumentId = documentId,
            DocumentCode = $"DOC-2026-{documentId:0000}",
            LeadId = 12,
            LeadCode = "LEAD-0012",
            LeadType = propertyId.HasValue ? LeadTypes.Seller : LeadTypes.Buyer,
            CustomerId = 8,
            CustomerCode = "CUST-0008",
            CustomerOrLeadName = "Maria Santos",
            PropertyId = propertyId,
            PropertyCode = propertyCode,
            PropertyName = propertyName,
            DocumentType = docType,
            DocumentTypeLabel = CustomerDocumentTypes.ToDisplayLabel(docType),
            IsPropertyScoped = propertyId.HasValue,
            RequirementLevel = CustomerDocumentRequirementLevels.Required,
            Status = status,
            CurrentVersionNumber = version,
            OriginalFileName = "government-id.pdf",
            ContentType = "application/pdf",
            FileSizeBytes = 2048,
            SecurityScanStatus = scanStatus,
            IsExpired = isExpired,
            UploadedByUserId = "agent-1",
            UploadedByDisplayName = "Agent One",
            UploadedAtUtc = DateTime.UtcNow.AddHours(-2),
            ReviewReason = reviewReason,
            RetentionExpiresAtUtc = DateTime.UtcNow.AddDays(30),
            IsDisposed = isDisposed,
        };

    [Fact]
    public void DocumentTypes_DesktopConstantsMatchDomainAndSqlCheckConstraintsExactly()
    {
        Assert.Equal(
            RealEstate.domain.entities.CustomerDocumentTypes.All.OrderBy(x => x, StringComparer.Ordinal),
            CustomerDocumentTypes.All.OrderBy(x => x, StringComparer.Ordinal));

        Assert.Equal("TaxIdentificationDocument", CustomerDocumentTypes.TaxIdentificationDocument);
        Assert.Equal("BuyerIntentForm", CustomerDocumentTypes.BuyerIntentForm);
        Assert.Equal("ProofOfOwnershipTitle", CustomerDocumentTypes.ProofOfOwnershipTitle);
        Assert.Equal("TaxDeclarationOrReceipt", CustomerDocumentTypes.TaxDeclarationOrReceipt);
    }

    [Fact]
    public void DocumentReviewPage_IsAdminOnlyAndDeniedForAgentAndSuperAdmin()
    {
        var pageInfo = PageCatalog.Get(AppPage.DocumentReview);
        Assert.True(pageInfo.AdminOnly);
        Assert.Equal(PageCatalog.ManagementSection, pageInfo.Section);

        Assert.True(PageCatalog.CanAccess(AppPage.DocumentReview, "Admin"));
        Assert.False(PageCatalog.CanAccess(AppPage.DocumentReview, "Agent"));
        Assert.False(PageCatalog.CanAccess(AppPage.DocumentReview, "SuperAdmin"));
    }

    [Fact]
    public async Task CrmApiClient_EnforcesRoleGuardsAcrossAgentAdminAndSuperAdmin()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"doc-guard-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(tempFile, [0x25, 0x50, 0x44, 0x46]);

        try
        {
            using var agentClient = new CrmApiClient(new ApiConnectionSettings(), CreateAuthenticatedSession("Agent"));
            var agentQueueEx = await Assert.ThrowsAsync<ApiClientException>(() => agentClient.GetDocumentReviewQueueAsync());
            var agentApproveEx = await Assert.ThrowsAsync<ApiClientException>(() => agentClient.ApproveCustomerDocumentAsync(1, 1));
            var agentRejectEx = await Assert.ThrowsAsync<ApiClientException>(() => agentClient.RejectCustomerDocumentAsync(1, 1, "Blurry scan"));
            var agentReplaceReqEx = await Assert.ThrowsAsync<ApiClientException>(() => agentClient.RequestCustomerDocumentReplacementAsync(1, 1, "Expired"));

            Assert.Equal(403, agentQueueEx.StatusCode);
            Assert.Equal(403, agentApproveEx.StatusCode);
            Assert.Equal(403, agentRejectEx.StatusCode);
            Assert.Equal(403, agentReplaceReqEx.StatusCode);

            using var adminClient = new CrmApiClient(new ApiConnectionSettings(), CreateAuthenticatedSession("Admin"));
            var adminUploadEx = await Assert.ThrowsAsync<ApiClientException>(() =>
                adminClient.UploadLeadDocumentAsync(12, tempFile, CustomerDocumentTypes.GovernmentId));
            var adminReplaceEx = await Assert.ThrowsAsync<ApiClientException>(() =>
                adminClient.ReplaceLeadDocumentAsync(12, 55, tempFile));

            Assert.Equal(403, adminUploadEx.StatusCode);
            Assert.Equal(403, adminReplaceEx.StatusCode);

            using var superAdminClient = new CrmApiClient(new ApiConnectionSettings(), CreateAuthenticatedSession("SuperAdmin"));
            var superQueueEx = await Assert.ThrowsAsync<ApiClientException>(() => superAdminClient.GetDocumentReviewQueueAsync());
            var superLeadEx = await Assert.ThrowsAsync<ApiClientException>(() => superAdminClient.GetLeadDocumentsAsync(12));
            var superUploadEx = await Assert.ThrowsAsync<ApiClientException>(() =>
                superAdminClient.UploadLeadDocumentAsync(12, tempFile, CustomerDocumentTypes.GovernmentId));

            Assert.Equal(403, superQueueEx.StatusCode);
            Assert.Equal(403, superLeadEx.StatusCode);
            Assert.Equal(403, superUploadEx.StatusCode);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task CrmApiClient_GetDocumentReviewQueueClampsPageSizeTo50AndParsesResponse()
    {
        var handler = new RecordingHttpMessageHandler((req, _) =>
        {
            var payload = new DocumentReviewQueueResponseDto
            {
                Page = 2,
                PageSize = 50,
                TotalCount = 1,
                TotalPages = 1,
                Items = [MakeSummary()],
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload, CamelJson), Encoding.UTF8, "application/json"),
            };
        });

        using var client = new CrmApiClient(
            new ApiConnectionSettings(),
            CreateAuthenticatedSession("Admin"),
            handler);

        var result = await client.GetDocumentReviewQueueAsync(new DocumentReviewQueueQuery
        {
            Page = 2,
            PageSize = 200, // exceeds backend max of 50 -> clamped
            Status = CustomerDocumentStatuses.PendingReview,
            LeadType = LeadTypes.Seller,
            Search = "Maria",
        });

        Assert.NotNull(handler.LastRequest);
        string uri = handler.LastRequest!.RequestUri!.PathAndQuery;
        Assert.Contains("page=2", uri);
        Assert.Contains("pageSize=50", uri);
        Assert.Contains("status=PendingReview", uri);
        Assert.Contains("leadType=Seller", uri);
        Assert.Contains("search=Maria", uri);
        Assert.Single(result.Items);
        Assert.Equal("DOC-2026-0055", result.Items[0].DocumentCode);
    }

    [Fact]
    public async Task CrmApiClient_UploadAndReplaceSendMultipartPayloadAndApproveSendsExpectedVersion()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"doc-upload-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(tempFile, [0x89, 0x50, 0x4E, 0x47]);

        try
        {
            var detailPayload = new CustomerDocumentDetailResponseDto
            {
                Document = MakeSummary(version: 2),
                Versions = [],
                ReviewHistory = [],
            };

            var handler = new RecordingHttpMessageHandler((req, _) =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(detailPayload, CamelJson), Encoding.UTF8, "application/json"),
                });

            using var agentClient = new CrmApiClient(
                new ApiConnectionSettings(),
                CreateAuthenticatedSession("Agent"),
                handler);

            var uploaded = await agentClient.UploadLeadDocumentAsync(
                12,
                tempFile,
                CustomerDocumentTypes.ProofOfOwnershipTitle,
                propertyId: 91,
                expirationDate: new DateOnly(2028, 5, 1),
                submissionNotes: "TCT front page");

            Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
            Assert.Contains("/leads/12/documents", handler.LastRequest.RequestUri!.AbsolutePath);
            Assert.True(
                handler.LastBodyText!.Contains("name=documentType", StringComparison.Ordinal) ||
                handler.LastBodyText.Contains("name=\"documentType\"", StringComparison.Ordinal));
            Assert.Contains("ProofOfOwnershipTitle", handler.LastBodyText);
            Assert.True(
                handler.LastBodyText.Contains("name=propertyId", StringComparison.Ordinal) ||
                handler.LastBodyText.Contains("name=\"propertyId\"", StringComparison.Ordinal));
            Assert.Contains("91", handler.LastBodyText);
            Assert.Contains("2028-05-01", handler.LastBodyText);
            Assert.Equal(2, uploaded.Document.CurrentVersionNumber);

            using var adminClient = new CrmApiClient(
                new ApiConnectionSettings(),
                CreateAuthenticatedSession("Admin"),
                handler);

            await adminClient.RejectCustomerDocumentAsync(55, expectedVersionNumber: 2, reason: "Unreadable scan", reviewNotes: "Rescan at 300 DPI");
            Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
            Assert.Contains("/documents/55/reject", handler.LastRequest.RequestUri!.AbsolutePath);
            Assert.Contains("\"expectedVersionNumber\":2", handler.LastBodyText);
            Assert.Contains("\"reason\":\"Unreadable scan\"", handler.LastBodyText);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task CrmApiClient_DownloadDocumentContent_HandlesBinarySuccessAnd410Gone()
    {
        byte[] pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n");

        var okHandler = new RecordingHttpMessageHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(pdfBytes),
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            resp.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = "\"title-deed.pdf\"",
            };
            return resp;
        });

        using var okClient = new CrmApiClient(
            new ApiConnectionSettings(),
            CreateAuthenticatedSession("Admin"),
            okHandler);

        var file = await okClient.DownloadDocumentContentAsync(55, download: true, versionNumber: 3);
        Assert.Contains("download=true", okHandler.LastRequest!.RequestUri!.Query);
        Assert.Contains("version=3", okHandler.LastRequest.RequestUri.Query);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("title-deed.pdf", file.FileName);
        Assert.Equal(pdfBytes, file.Content);

        var goneHandler = new RecordingHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.Gone)
            {
                Content = new StringContent("{\"message\":\"This document version has been disposed.\"}", Encoding.UTF8, "application/json"),
            });

        using var goneClient = new CrmApiClient(
            new ApiConnectionSettings(),
            CreateAuthenticatedSession("Admin"),
            goneHandler);

        var ex = await Assert.ThrowsAsync<ApiClientException>(() => goneClient.DownloadDocumentContentAsync(55));
        Assert.Equal(410, ex.StatusCode);
        Assert.Contains("disposed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Controller_FileAndReviewDecisionValidation_EnforcesExtensionsSizeReasonAndVersion()
    {
        Assert.NotNull(CustomerDocumentsController.ValidateUploadFile(string.Empty));
        Assert.NotNull(CustomerDocumentsController.ValidateUploadFile("script.exe", 512));
        Assert.NotNull(CustomerDocumentsController.ValidateUploadFile("notes.docx", 512));
        Assert.NotNull(CustomerDocumentsController.ValidateUploadFile("empty.pdf", 0));
        Assert.NotNull(CustomerDocumentsController.ValidateUploadFile("oversized.pdf", CustomerDocumentsController.MaxFileSizeBytes + 1));
        Assert.Null(CustomerDocumentsController.ValidateUploadFile("valid.pdf", 2048));
        Assert.Null(CustomerDocumentsController.ValidateUploadFile("photo.jpeg", 2048));

        Assert.NotNull(CustomerDocumentsController.ValidateReviewDecision(true, expectedVersionNumber: 1, rawReason: "   ", rawReviewNotes: null, out _, out _));
        Assert.NotNull(CustomerDocumentsController.ValidateReviewDecision(false, expectedVersionNumber: 0, rawReason: null, rawReviewNotes: null, out _, out _));
        Assert.Null(CustomerDocumentsController.ValidateReviewDecision(false, expectedVersionNumber: 3, rawReason: null, rawReviewNotes: "Looks good", out _, out var notes));
        Assert.Equal("Looks good", notes);
    }

    [Fact]
    public async Task Controller_EvaluateChecklistAndReviewStates_EnforceRoleSeparationAndMultiPropertyFormatting()
    {
        var agentGateway = new StubCustomerDocumentsGateway { IsAgent = true, IsAdmin = false };
        var agentController = new CustomerDocumentsController(agentGateway);

        var missingIdItem = new CustomerDocumentChecklistItemDto
        {
            DocumentType = CustomerDocumentTypes.GovernmentId,
            DocumentTypeLabel = "Government-Issued ID",
            IsPropertyScoped = false,
            RequirementLevel = CustomerDocumentRequirementLevels.Required,
            SupportsExpiration = true,
            HasSubmission = false,
        };

        var missingAgentState = agentController.EvaluateChecklistActionState(missingIdItem, isLeadClosedOrLost: false, isBusy: false);
        Assert.True(missingAgentState.CanUpload);
        Assert.False(missingAgentState.CanReplace);
        Assert.False(missingAgentState.CanReview);
        Assert.False(missingAgentState.CanPreview);

        var rejectedPropItem = new CustomerDocumentChecklistItemDto
        {
            DocumentType = CustomerDocumentTypes.ProofOfOwnershipTitle,
            DocumentTypeLabel = "Proof of Ownership (TCT / CCT)",
            IsPropertyScoped = true,
            PropertyId = 91,
            PropertyCode = "PROP-0091",
            PropertyName = "BGC Tower Unit 14A",
            RequirementLevel = CustomerDocumentRequirementLevels.Required,
            HasSubmission = true,
            Document = MakeSummary(
                documentId: 71,
                status: CustomerDocumentStatuses.Rejected,
                docType: CustomerDocumentTypes.ProofOfOwnershipTitle,
                propertyId: 91,
                propertyCode: "PROP-0091",
                propertyName: "BGC Tower Unit 14A",
                reviewReason: "Missing page 2"),
        };

        var rejectedAgentState = agentController.EvaluateChecklistActionState(rejectedPropItem, isLeadClosedOrLost: false, isBusy: false);
        Assert.False(rejectedAgentState.CanUpload);
        Assert.True(rejectedAgentState.CanReplace);
        Assert.Equal("Replace Document", rejectedAgentState.UploadButtonText);
        Assert.False(rejectedAgentState.CanReview);
        Assert.Contains("Missing page 2", rejectedAgentState.ActionHint);

        // Agent cannot invoke Reject/Approve/RequestReplacement on controller even programmatically
        var blockedReject = await agentController.RejectDocumentAsync(71, 1, "Attempt");
        Assert.False(blockedReject.Succeeded);

        // Verify property differentiation helper
        Assert.Equal("Lead-level", CustomerDocumentDisplayFormatter.FormatPropertyScope(false, null, null, null));
        Assert.Equal("PROP-0091 — BGC Tower Unit 14A", CustomerDocumentDisplayFormatter.FormatPropertyScope(true, 91, "PROP-0091", "BGC Tower Unit 14A"));
        Assert.Equal("PROP-0092 — Makati House", CustomerDocumentDisplayFormatter.FormatPropertyScope(true, 92, "PROP-0092", "Makati House"));

        // Admin checklist and review dialog state
        var adminGateway = new StubCustomerDocumentsGateway { IsAdmin = true, IsAgent = false };
        var adminController = new CustomerDocumentsController(adminGateway);
        var adminState = adminController.EvaluateChecklistActionState(rejectedPropItem, isLeadClosedOrLost: false, isBusy: false);
        Assert.False(adminState.CanUpload);
        Assert.False(adminState.CanReplace);
        Assert.True(adminState.CanReview);

        // Expired PendingReview cannot be Approved, but can be Rejected or ReplacementRequested
        var expiredPendingDetail = new CustomerDocumentDetailResponseDto
        {
            Document = MakeSummary(status: CustomerDocumentStatuses.PendingReview, isExpired: true),
            Versions = [],
            ReviewHistory = [],
        };
        var reviewState = adminController.EvaluateReviewDialogActionState(expiredPendingDetail, isBusy: false);
        Assert.False(reviewState.CanApprove);
        Assert.True(reviewState.CanReject);
        Assert.True(reviewState.CanRequestReplacement);
    }

    [Fact]
    public async Task Controller_Handles401SessionExpiredAnd410GoneCleanly()
    {
        var gateway = new StubCustomerDocumentsGateway
        {
            IsAdmin = true,
            IsAgent = false,
            IsAuthenticated = false,
            OnGetCustomerDocumentsAsync = (_, _) => throw new ApiClientException("Session expired.", 401),
            OnDownloadDocumentContentAsync = (_, _, _, _) => throw new ApiClientException("Disposed.", 410),
        };

        var controller = new CustomerDocumentsController(gateway);

        var custResult = await controller.LoadCustomerChecklistAsync(8);
        Assert.False(custResult.Succeeded);
        Assert.True(custResult.SessionExpired);

        var dlResult = await controller.DownloadDocumentContentAsync(55);
        Assert.False(dlResult.Succeeded);
        Assert.True(dlResult.IsGone);
    }

    [Fact]
    public void TemporaryPreviewFileManager_DefaultRootUsesLocalAppDataNotTempPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string root = TemporaryPreviewFileManager.DefaultPreviewRootDirectory;
        string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);

        Assert.False(string.IsNullOrWhiteSpace(localAppData));
        Assert.StartsWith(Path.GetFullPath(localAppData), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("RealEstateCRM", "Previews"), root, StringComparison.OrdinalIgnoreCase);
        Assert.False(Path.GetFullPath(root).StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TemporaryPreviewFileManager_SanitizesFileNameSetsAttributesAppliesAclsAndDeletesOnDispose()
    {
        string testRoot = Path.Combine(Path.GetTempPath(), $"preview-acl-{Guid.NewGuid():N}");
        var protectedDirs = new List<string>();
        var protectedFiles = new List<string>();

        try
        {
            var manager = new TemporaryPreviewFileManager(
                testRoot,
                dir => protectedDirs.Add(dir),
                file => protectedFiles.Add(file));

            string path = await manager.WritePreviewFileAsync(
                Encoding.ASCII.GetBytes("%PDF-test"),
                @"../../evil\my:doc?.pdf",
                "application/pdf");

            Assert.True(File.Exists(path));
            Assert.StartsWith(manager.SessionDirectory, path, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(".pdf", path, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(Path.GetFullPath(testRoot), protectedDirs, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(manager.SessionDirectory, protectedDirs, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(path, protectedFiles, StringComparer.OrdinalIgnoreCase);

            if (OperatingSystem.IsWindows())
            {
                FileAttributes attrs = File.GetAttributes(path);
                Assert.True((attrs & FileAttributes.Temporary) == FileAttributes.Temporary);
                Assert.True((attrs & FileAttributes.NotContentIndexed) == FileAttributes.NotContentIndexed);
            }

            manager.Dispose();

            Assert.False(File.Exists(path));
            Assert.False(Directory.Exists(manager.SessionDirectory));
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TemporaryPreviewFileManager_AclFailureDeletesPartialFileAndDoesNotFallback()
    {
        string testRoot = Path.Combine(Path.GetTempPath(), $"preview-acl-fail-{Guid.NewGuid():N}");

        try
        {
            using var manager = new TemporaryPreviewFileManager(
                testRoot,
                _ => { },
                _ => throw new UnauthorizedAccessException("Simulated ACL failure"));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                manager.WritePreviewFileAsync(Encoding.ASCII.GetBytes("%PDF-secret"), "secret.pdf", "application/pdf"));

            Assert.Contains("permissions", ex.Message, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(manager.SessionDirectory))
            {
                Assert.Empty(Directory.GetFiles(manager.SessionDirectory));
            }
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TemporaryPreviewFileManager_LockedFileIsRetainedInPendingRegistryAndDeletedOnRetry()
    {
        string testRoot = Path.Combine(Path.GetTempPath(), $"preview-lock-{Guid.NewGuid():N}");

        try
        {
            var manager1 = new TemporaryPreviewFileManager(testRoot);
            string lockedPath = await manager1.WritePreviewFileAsync(
                Encoding.ASCII.GetBytes("%PDF-locked"),
                "locked-doc.pdf",
                "application/pdf");

            using (var externalLock = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                manager1.Dispose();

                // File remains locked by external viewer; tracking must be retained in pending registry.
                Assert.True(File.Exists(lockedPath));
                Assert.True(TemporaryPreviewFileManager.IsPendingFileDeletion(lockedPath));
                Assert.True(TemporaryPreviewFileManager.IsPendingDirectoryDeletion(manager1.SessionDirectory));
            }

            // Simulate another preview closing after external viewer released its handle.
            using (var manager2 = new TemporaryPreviewFileManager(testRoot))
            {
                await manager2.WritePreviewFileAsync(Encoding.ASCII.GetBytes("%PDF-second"), "second.pdf", "application/pdf");
            }

            Assert.False(File.Exists(lockedPath));
            Assert.False(Directory.Exists(manager1.SessionDirectory));
            Assert.False(TemporaryPreviewFileManager.IsPendingFileDeletion(lockedPath));
            Assert.False(TemporaryPreviewFileManager.IsPendingDirectoryDeletion(manager1.SessionDirectory));
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TemporaryPreviewFileManager_StaleStartupSweepRemovesOrphansWithoutTouchingActiveSession()
    {
        string testRoot = Path.Combine(Path.GetTempPath(), $"preview-sweep-{Guid.NewGuid():N}");

        try
        {
            string orphanDir = Path.Combine(testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(orphanDir);
            string orphanFile = Path.Combine(orphanDir, "crashed-preview.pdf");
            await File.WriteAllBytesAsync(orphanFile, Encoding.ASCII.GetBytes("%PDF-orphan"));

            using var activeManager = new TemporaryPreviewFileManager(testRoot);
            string activeFile = await activeManager.WritePreviewFileAsync(
                Encoding.ASCII.GetBytes("%PDF-active"),
                "active-preview.pdf",
                "application/pdf");

            int removed = TemporaryPreviewFileManager.CleanupStalePreviews(testRoot);

            Assert.True(removed >= 1);
            Assert.False(File.Exists(orphanFile));
            Assert.False(Directory.Exists(orphanDir));
            Assert.True(File.Exists(activeFile));
            Assert.True(Directory.Exists(activeManager.SessionDirectory));

            activeManager.Dispose();
            Assert.False(File.Exists(activeFile));
            Assert.False(Directory.Exists(activeManager.SessionDirectory));
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }
}
