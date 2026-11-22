namespace RealEstate.desktop.Services;

/// <summary>Structured exception thrown when RealEstate.api returns an error or is unreachable.</summary>
public sealed class ApiClientException : Exception
{
    public int? StatusCode { get; }

    public bool IsBadRequest => StatusCode == 400;

    public bool IsUnauthorized => StatusCode == 401;

    public bool IsForbidden => StatusCode == 403;

    public bool IsNotFound => StatusCode == 404;

    public bool IsConflict => StatusCode == 409;

    public bool IsRateLimited => StatusCode == 429;

    public bool IsNetworkError => StatusCode is null;

    public ApiClientException(string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }
}

// ---------------------------------------------------------------------------
// Authentication & Session DTOs (matched to AuthEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class ChangePasswordRequestDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class ChangePasswordResponseDto
{
    public string Message { get; set; } = string.Empty;
}

public sealed class AuthenticatedUserDto
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    public string FullName => $"{FirstName} {LastName}".Trim();
}

public sealed class AuthenticatedCompanyDto
{
    public int CompanyId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

public sealed class TenantDatabaseSummaryDto
{
    public int CompanyDatabaseId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

public sealed class LoginResponseDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public AuthenticatedUserDto User { get; set; } = new();
    public AuthenticatedCompanyDto Company { get; set; } = new();
    public int? DefaultCompanyDatabaseId { get; set; }
    public bool RequiresDatabaseSelection { get; set; }
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = Array.Empty<TenantDatabaseSummaryDto>();
}

public sealed class CurrentUserResponseDto
{
    public AuthenticatedUserDto User { get; set; } = new();
    public AuthenticatedCompanyDto Company { get; set; } = new();
    public int? DefaultCompanyDatabaseId { get; set; }
    public bool RequiresDatabaseSelection { get; set; }
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = Array.Empty<TenantDatabaseSummaryDto>();
}

public sealed class TenantConnectionTestDto
{
    public int CompanyId { get; set; }
    public int CompanyDatabaseId { get; set; }
    public bool DatabaseConnected { get; set; }
    public string Message { get; set; } = string.Empty;
}

// ---------------------------------------------------------------------------
// Properties & Agent Directory
// ---------------------------------------------------------------------------
public static class PropertyListingStatuses
{
    public const string Draft = "Draft";
    public const string PendingReview = "PendingReview";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Published = "Published";
    public const string Unpublished = "Unpublished";

    public static string ToDisplayLabel(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Unknown";
        }

        string trimmed = status.Trim();
        if (Matches(trimmed, PendingReview)) return "Pending Review";
        if (Matches(trimmed, Draft)) return Draft;
        if (Matches(trimmed, Approved)) return Approved;
        if (Matches(trimmed, Rejected)) return Rejected;
        if (Matches(trimmed, Published)) return Published;
        if (Matches(trimmed, Unpublished)) return Unpublished;
        return trimmed;
    }

    public static bool CanEdit(string? status) =>
        Matches(status, Draft) ||
        Matches(status, Rejected) ||
        Matches(status, Approved) ||
        Matches(status, Unpublished);

    public static bool CanSubmitForReview(string? status) =>
        Matches(status, Draft) || Matches(status, Rejected);

    public static bool CanReview(string? status) =>
        Matches(status, PendingReview);

    public static bool CanPublish(string? status) =>
        Matches(status, Approved) || Matches(status, Unpublished);

    public static bool CanUnpublish(string? status) =>
        Matches(status, Published);

    public static bool ResetsToDraftOnEdit(string? status) =>
        Matches(status, Approved) || Matches(status, Unpublished);

    public static bool IsSchedulable(string? status) =>
        Matches(status, Published) || Matches(status, Approved);

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class PropertyDto
{
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string ListingStatus { get; set; } = string.Empty;
    public DateTime? SubmittedForReviewAt { get; set; }
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNotes { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? PublishedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SavePropertyDto
{
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public string? AssignedAgentUserId { get; set; }
}

public sealed class ApprovePropertyDto
{
    public string? ReviewNotes { get; set; }
}

public sealed class RejectPropertyDto
{
    public string RejectionReason { get; set; } = string.Empty;
    public string? ReviewNotes { get; set; }
}

public sealed class AgentDirectoryItemDto
{
    public string Id { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

// ---------------------------------------------------------------------------
// Company Users (Admin Management; matched to UserEndpoints.cs)
// ---------------------------------------------------------------------------
public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Agent = "Agent";

    public static readonly string[] All = [Admin, Agent];

    public static bool IsAdmin(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        string.Equals(role.Trim(), Admin, StringComparison.OrdinalIgnoreCase);

    public static bool IsAgent(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        string.Equals(role.Trim(), Agent, StringComparison.OrdinalIgnoreCase);
}

public sealed class CompanyUserDto
{
    public string Id { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Role { get; set; }
    public bool IsActive { get; set; }
    public bool IsLockedOut { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public int AccessFailedCount { get; set; }
    public DateTime CreatedAt { get; set; }

    public string FullName => $"{FirstName} {LastName}".Trim();

    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Email : FullName;

    public string RoleLabel => string.IsNullOrWhiteSpace(Role) ? "Unassigned" : Role!;

    public string StatusLabel => IsActive ? "Active" : "Inactive";
}

public sealed class CreateUserDto
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Password { get; set; } = string.Empty;
    public string Role { get; set; } = AppRoles.Agent;
}

public sealed class UpdateUserDto
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Role { get; set; } = AppRoles.Agent;
}

public sealed class UpdateUserStatusDto
{
    public bool IsActive { get; set; }
}

public sealed class AdminResetPasswordDto
{
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class AdminResetPasswordResponseDto
{
    public string Message { get; set; } = string.Empty;
}

public sealed class CompanyUsersQuery
{
    public string? Role { get; set; }
    public bool? IsActive { get; set; }
}

// ---------------------------------------------------------------------------
// Leads
// ---------------------------------------------------------------------------
public static class LeadTypes
{
    public const string Buyer = "Buyer";
    public const string Seller = "Seller";

    public static readonly string[] All = [Buyer, Seller];

    public static bool IsBuyer(string? type) =>
        !string.IsNullOrWhiteSpace(type) &&
        string.Equals(type.Trim(), Buyer, StringComparison.OrdinalIgnoreCase);

    public static bool IsSeller(string? type) =>
        !string.IsNullOrWhiteSpace(type) &&
        string.Equals(type.Trim(), Seller, StringComparison.OrdinalIgnoreCase);
}

public static class LeadStatuses
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string Qualified = "Qualified";
    public const string Closed = "Closed";
    public const string Lost = "Lost";

    public static readonly string[] All = [New, Contacted, Qualified, Closed, Lost];

    public static bool IsClosedOrLost(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        (string.Equals(status.Trim(), Closed, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(status.Trim(), Lost, StringComparison.OrdinalIgnoreCase));
}

public static class PropertySubmissionStatuses
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";

    public static readonly string[] All = [Pending, Accepted, Rejected];

    public static bool IsPending(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Pending, StringComparison.OrdinalIgnoreCase);

    public static bool IsTerminal(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        (string.Equals(status.Trim(), Accepted, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(status.Trim(), Rejected, StringComparison.OrdinalIgnoreCase));
}

public static class InteractionTypes
{
    public const string Call = "Call";
    public const string Email = "Email";
    public const string Meeting = "Meeting";
    public const string SiteVisit = "SiteVisit";
    public const string Message = "Message";

    public static readonly string[] All = [Call, Email, Meeting, SiteVisit, Message];

    public static string ToDisplayLabel(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return "Unknown";
        }

        string trimmed = type.Trim();
        if (string.Equals(trimmed, SiteVisit, StringComparison.OrdinalIgnoreCase)) return "Site Visit";
        if (string.Equals(trimmed, Call, StringComparison.OrdinalIgnoreCase)) return Call;
        if (string.Equals(trimmed, Email, StringComparison.OrdinalIgnoreCase)) return Email;
        if (string.Equals(trimmed, Meeting, StringComparison.OrdinalIgnoreCase)) return Meeting;
        if (string.Equals(trimmed, Message, StringComparison.OrdinalIgnoreCase)) return Message;
        return trimmed;
    }
}

public sealed class LeadDto
{
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = LeadTypes.Buyer;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = LeadStatuses.New;
    public string? Source { get; set; }
    public string? Notes { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime? AssignedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public string FullName => $"{FirstName} {LastName}".Trim();
}

public sealed class SaveLeadDto
{
    public string? LeadCode { get; set; }
    public string? LeadType { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Status { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
}

public sealed class AssignLeadDto
{
    public string AssignedAgentUserId { get; set; } = string.Empty;
}

public sealed class StatusPatchDto
{
    public string? Status { get; set; }
}

// ---------------------------------------------------------------------------
// Buyer Inquiries (Buyer Leads only)
// ---------------------------------------------------------------------------
public sealed class BuyerInquiryDto
{
    public int BuyerInquiryId { get; set; }
    public int LeadId { get; set; }
    public int? PropertyId { get; set; }
    public string? PreferredPropertyType { get; set; }
    public string? PreferredLocation { get; set; }
    public decimal? MinBudget { get; set; }
    public decimal? MaxBudget { get; set; }
    public string? Message { get; set; }
    public DateTime InquiryDate { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SaveBuyerInquiryDto
{
    public int? PropertyId { get; set; }
    public string? PreferredPropertyType { get; set; }
    public string? PreferredLocation { get; set; }
    public decimal? MinBudget { get; set; }
    public decimal? MaxBudget { get; set; }
    public string? Message { get; set; }
    public DateTime? InquiryDate { get; set; }
}

// ---------------------------------------------------------------------------
// Property Submissions (Seller Leads only)
// ---------------------------------------------------------------------------
public sealed class PropertySubmissionDto
{
    public int PropertySubmissionId { get; set; }
    public int LeadId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal AskingPrice { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = PropertySubmissionStatuses.Pending;
    public DateTime SubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SavePropertySubmissionDto
{
    public string? PropertyName { get; set; }
    public string? PropertyType { get; set; }
    public string? Address { get; set; }
    public decimal? AskingPrice { get; set; }
    public string? Description { get; set; }
    public string? Status { get; set; }
    public DateTime? SubmittedAt { get; set; }
}

// ---------------------------------------------------------------------------
// Customer Interactions (Buyer & Seller Leads)
// ---------------------------------------------------------------------------
public sealed class CustomerInteractionDto
{
    public int CustomerInteractionId { get; set; }
    public int LeadId { get; set; }
    public string InteractionType { get; set; } = InteractionTypes.Call;
    public DateTime InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string? Outcome { get; set; }
    public string? RecordedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CreateCustomerInteractionDto
{
    public string? InteractionType { get; set; }
    public DateTime? InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string? Notes { get; set; }
    public string? Outcome { get; set; }
}

public sealed class UpdateCustomerInteractionDto
{
    public string? InteractionType { get; set; }
    public DateTime? InteractionDate { get; set; }
    public string? Subject { get; set; }
    public string? Notes { get; set; }
    public string? Outcome { get; set; }
}

// ---------------------------------------------------------------------------
// Follow-up Activities (Buyer & Seller Leads + Cross-Lead Agenda)
// ---------------------------------------------------------------------------
public static class FollowUpStatuses
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, Completed, Cancelled];

    public static bool IsPending(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Pending, StringComparison.OrdinalIgnoreCase);

    public static bool IsCompleted(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Completed, StringComparison.OrdinalIgnoreCase);

    public static bool IsCancelled(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Cancelled, StringComparison.OrdinalIgnoreCase);
}

public sealed class FollowUpActivityDto
{
    public int FollowUpActivityId { get; set; }
    public int LeadId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime DueDate { get; set; }
    public string Status { get; set; } = FollowUpStatuses.Pending;
    public DateTime? CompletedAt { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SaveFollowUpActivityDto
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public DateTime? DueDate { get; set; }
    public string? Status { get; set; }
}

public sealed class FollowUpAgendaItemDto
{
    public int FollowUpActivityId { get; set; }
    public int LeadId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime DueDate { get; set; }
    public string Status { get; set; } = FollowUpStatuses.Pending;
    public DateTime? CompletedAt { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string LeadStatus { get; set; } = string.Empty;
}

public sealed class PaginatedFollowUpAgendaDto
{
    public IReadOnlyList<FollowUpAgendaItemDto> Items { get; set; } = Array.Empty<FollowUpAgendaItemDto>();
    public int Page { get; set; } = FollowUpAgendaQuery.DefaultPage;
    public int PageSize { get; set; } = FollowUpAgendaQuery.DefaultPageSize;
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class FollowUpAgendaQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    public string? Status { get; set; }
    public DateTime? DueFromUtc { get; set; }
    public DateTime? DueToUtc { get; set; }
    public bool OverdueOnly { get; set; }
    public bool TodayOnly { get; set; }
    public int? LeadId { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}

// ---------------------------------------------------------------------------
// Viewing Appointments (matched to ViewingAppointmentEndpoints.cs)
// ---------------------------------------------------------------------------
public static class ViewingAppointmentStatuses
{
    public const string Scheduled = "Scheduled";
    public const string Confirmed = "Confirmed";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";

    public static readonly string[] All = [Scheduled, Confirmed, Completed, Cancelled, NoShow];

    public static bool IsScheduled(string? status) => Matches(status, Scheduled);

    public static bool IsConfirmed(string? status) => Matches(status, Confirmed);

    public static bool IsCompleted(string? status) => Matches(status, Completed);

    public static bool IsCancelled(string? status) => Matches(status, Cancelled);

    public static bool IsNoShow(string? status) => Matches(status, NoShow);

    public static bool IsActiveSchedulingStatus(string? status) =>
        Matches(status, Scheduled) || Matches(status, Confirmed);

    public static bool IsTerminal(string? status) =>
        Matches(status, Completed) || Matches(status, Cancelled) || Matches(status, NoShow);

    public static string ToDisplayLabel(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Unknown";
        }

        string trimmed = status.Trim();
        if (Matches(trimmed, Scheduled)) return Scheduled;
        if (Matches(trimmed, Confirmed)) return Confirmed;
        if (Matches(trimmed, Completed)) return Completed;
        if (Matches(trimmed, Cancelled)) return Cancelled;
        if (Matches(trimmed, NoShow)) return "No-Show";
        return trimmed;
    }

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class ViewingAppointmentDto
{
    public int ViewingAppointmentId { get; set; }
    public int PropertyId { get; set; }
    public int LeadId { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public DateTime ScheduledStartAt { get; set; }
    public DateTime ScheduledEndAt { get; set; }
    public string Status { get; set; } = ViewingAppointmentStatuses.Scheduled;
    public string? Notes { get; set; }
    public string? OutcomeNotes { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveViewingAppointmentDto
{
    public int PropertyId { get; set; }
    public int LeadId { get; set; }
    public DateTimeOffset ScheduledStartAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public string? Notes { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class CompleteViewingAppointmentDto
{
    public string? OutcomeNotes { get; set; }
}

public sealed class CancelViewingAppointmentDto
{
    public string CancellationReason { get; set; } = string.Empty;
}

public sealed class NoShowViewingAppointmentDto
{
    public string? OutcomeNotes { get; set; }
}

public sealed class ViewingAppointmentQuery
{
    public string? Status { get; set; }
    public int? PropertyId { get; set; }
    public int? LeadId { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime? FromDateUtc { get; set; }
    public DateTime? ToDateUtc { get; set; }
}

// ---------------------------------------------------------------------------
// Sales Opportunities & Offers (matched to SalesOpportunityEndpoints.cs & OfferEndpoints.cs)
// ---------------------------------------------------------------------------
public static class SalesOpportunityStages
{
    public const string Prospecting = "Prospecting";
    public const string Qualified = "Qualified";
    public const string Viewing = "Viewing";
    public const string Negotiation = "Negotiation";
    public const string OnHold = "OnHold";
    public const string Won = "Won";
    public const string Lost = "Lost";
    public const string Cancelled = "Cancelled";

    public static readonly string[] Open = [Prospecting, Qualified, Viewing, Negotiation, OnHold];
    public static readonly string[] Terminal = [Won, Lost, Cancelled];
    public static readonly string[] All = [Prospecting, Qualified, Viewing, Negotiation, OnHold, Won, Lost, Cancelled];

    public static bool IsOpen(string? stage) =>
        !string.IsNullOrWhiteSpace(stage) &&
        Open.Any(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsTerminal(string? stage) =>
        !string.IsNullOrWhiteSpace(stage) &&
        Terminal.Any(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsWon(string? stage) => Matches(stage, Won);

    public static bool IsLost(string? stage) => Matches(stage, Lost);

    public static bool IsCancelled(string? stage) => Matches(stage, Cancelled);

    public static string ToDisplayLabel(string? stage)
    {
        if (string.IsNullOrWhiteSpace(stage))
        {
            return "Unknown";
        }

        string trimmed = stage.Trim();
        if (Matches(trimmed, Prospecting)) return Prospecting;
        if (Matches(trimmed, Qualified)) return Qualified;
        if (Matches(trimmed, Viewing)) return Viewing;
        if (Matches(trimmed, Negotiation)) return Negotiation;
        if (Matches(trimmed, OnHold)) return "On Hold";
        if (Matches(trimmed, Won)) return Won;
        if (Matches(trimmed, Lost)) return Lost;
        if (Matches(trimmed, Cancelled)) return Cancelled;
        return trimmed;
    }

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class SalesOpportunityDto
{
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadName { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public DateTime AssignedAt { get; set; }
    public string Stage { get; set; } = SalesOpportunityStages.Prospecting;
    public DateTime StageChangedAt { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
    public decimal? ClosedAmount { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? LossReason { get; set; }
    public string? OutcomeNotes { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class CreateSalesOpportunityDto
{
    public string? OpportunityCode { get; set; }
    public string? Title { get; set; }
    public int? LeadId { get; set; }
    public int? PropertyId { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class UpdateSalesOpportunityDto
{
    public string? OpportunityCode { get; set; }
    public string? Title { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class ChangeSalesOpportunityStageDto
{
    public string? Stage { get; set; }
}

public sealed class LoseSalesOpportunityDto
{
    public string? LossReason { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class CancelSalesOpportunityDto
{
    public string? CancellationReason { get; set; }
}

public sealed class SalesOpportunityQuery
{
    public string? AssignedAgentUserId { get; set; }
    public string? Stage { get; set; }
    public int? LeadId { get; set; }
    public int? PropertyId { get; set; }
    public bool? IsActive { get; set; }
    public bool OpenOnly { get; set; }
}

public static class OfferStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
    public const string Expired = "Expired";

    public static readonly string[] Terminal = [Accepted, Rejected, Withdrawn, Expired];
    public static readonly string[] All = [Draft, Submitted, Accepted, Rejected, Withdrawn, Expired];

    public static bool IsDraft(string? status) => Matches(status, Draft);

    public static bool IsSubmitted(string? status) => Matches(status, Submitted);

    public static bool IsAccepted(string? status) => Matches(status, Accepted);

    public static bool IsRejected(string? status) => Matches(status, Rejected);

    public static bool IsWithdrawn(string? status) => Matches(status, Withdrawn);

    public static bool IsExpired(string? status) => Matches(status, Expired);

    public static bool IsTerminal(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        Terminal.Any(s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool CanWithdraw(string? status) =>
        IsDraft(status) || IsSubmitted(status);

    public static bool CanArchive(string? status) =>
        IsDraft(status) || IsRejected(status) || IsWithdrawn(status) || IsExpired(status);

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class OfferDto
{
    public int OfferId { get; set; }
    public int SalesOpportunityId { get; set; }
    public decimal OfferAmount { get; set; }
    public string Status { get; set; } = OfferStatuses.Draft;
    public string? FinancingType { get; set; }
    public DateOnly? ProposedClosingDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? TermsAndConditions { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public string? DecisionNotes { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public string? WithdrawalReason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveOfferDto
{
    public decimal? OfferAmount { get; set; }
    public string? FinancingType { get; set; }
    public DateOnly? ProposedClosingDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? TermsAndConditions { get; set; }
}

public sealed class AcceptOfferDto
{
    public string? DecisionNotes { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class RejectOfferDto
{
    public string? DecisionNotes { get; set; }
}

public sealed class WithdrawOfferDto
{
    public string? WithdrawalReason { get; set; }
}

public sealed class ExpireOfferDto
{
    public string? DecisionNotes { get; set; }
}

public sealed class OfferQuery
{
    public string? Status { get; set; }
    public bool? IsActive { get; set; }
}

// ---------------------------------------------------------------------------
// Dashboard Summary DTOs (matched to DashboardEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class DashboardCategoryCountDto
{
    public string Key { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class DashboardPropertiesSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByListingStatus { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public int? PendingApprovalCount { get; set; }
}

public sealed class DashboardLeadsSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByStatus { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public IReadOnlyList<DashboardCategoryCountDto> ByType { get; set; } = Array.Empty<DashboardCategoryCountDto>();
}

public sealed class DashboardSalesOpportunitiesSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByStage { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public int WonCount { get; set; }
    public int LostCount { get; set; }
    public decimal WonTotalValue { get; set; }
}

public sealed class DashboardUpcomingAppointmentItemDto
{
    public int ViewingAppointmentId { get; set; }
    public DateTime ScheduledStartAt { get; set; }
    public DateTime ScheduledEndAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public string AssignedAgentUserId { get; set; } = string.Empty;
}

public sealed class DashboardFollowUpSummaryDto
{
    public int PendingCount { get; set; }
    public int OverduePendingCount { get; set; }
    public int DueTodayCount { get; set; }
}

public sealed class DashboardRecentInteractionItemDto
{
    public int CustomerInteractionId { get; set; }
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public DateTime InteractionDate { get; set; }
    public string InteractionType { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string? Outcome { get; set; }
}

public sealed class DashboardSummaryDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public DashboardPropertiesSummaryDto Properties { get; set; } = new();
    public DashboardLeadsSummaryDto Leads { get; set; } = new();
    public DashboardSalesOpportunitiesSummaryDto SalesOpportunities { get; set; } = new();
    public IReadOnlyList<DashboardUpcomingAppointmentItemDto> UpcomingAppointments { get; set; } = Array.Empty<DashboardUpcomingAppointmentItemDto>();
    public DashboardFollowUpSummaryDto FollowUpSummary { get; set; } = new();
    public IReadOnlyList<DashboardRecentInteractionItemDto> RecentInteractions { get; set; } = Array.Empty<DashboardRecentInteractionItemDto>();
}
