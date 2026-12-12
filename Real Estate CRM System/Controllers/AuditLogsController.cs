using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record AuditLogPageLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsSessionInactive,
    bool IsUnauthorizedRole,
    bool CanRetry,
    AuditLogPageModel? Page,
    string? ErrorMessage);

public sealed record AuditLogDetailLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool CanRetry,
    AuditLogDetailModel? Detail,
    string? ErrorMessage);

internal interface IAuditLogsApiGateway
{
    bool IsAuthenticated { get; }

    bool IsAdmin { get; }

    AuthenticatedCompanyDto? Company { get; }

    int? ActiveCompanyDatabaseId { get; }

    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<PaginatedAuditLogsDto> GetAuditLogsAsync(
        AuditLogsQuery query,
        CancellationToken cancellationToken);

    Task<AuditLogDetailDto> GetAuditLogByIdAsync(
        long auditLogId,
        CancellationToken cancellationToken);
}

internal sealed class AuditLogsApiGateway : IAuditLogsApiGateway
{
    private readonly CrmApiClient _api;

    public AuditLogsApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAuthenticated => _api.Session.IsAuthenticated;

    public bool IsAdmin => _api.Session.IsAdmin;

    public AuthenticatedCompanyDto? Company => _api.Session.Company;

    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;

    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public Task<PaginatedAuditLogsDto> GetAuditLogsAsync(
        AuditLogsQuery query,
        CancellationToken cancellationToken) =>
        _api.GetAuditLogsAsync(query, cancellationToken);

    public Task<AuditLogDetailDto> GetAuditLogByIdAsync(
        long auditLogId,
        CancellationToken cancellationToken) =>
        _api.GetAuditLogByIdAsync(auditLogId, cancellationToken);
}

/// <summary>
/// MVC controller coordinating audit log queries, session checks, subtitle formatting,
/// filter validation, error translation, and presentation mapping between
/// <see cref="IAuditLogsApiGateway"/> and <see cref="Views.AuditLogsView"/>.
/// </summary>
public sealed class AuditLogsController
{
    private readonly IAuditLogsApiGateway _gateway;

    public AuditLogsController(CrmApiClient apiClient)
        : this(new AuditLogsApiGateway(apiClient ?? throw new ArgumentNullException(nameof(apiClient))))
    {
    }

    internal AuditLogsController(IAuditLogsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public bool IsAdmin => _gateway.IsAdmin;

    public bool HasActiveSession => _gateway.IsAuthenticated && _gateway.ActiveCompanyDatabaseId.HasValue;

    public string BuildHeaderSubtitle()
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
            : dbId.HasValue ? $"Database {dbId.Value}" : "Tenant Database";

        return $"{companyText} • {dbText} — Admin-only audit log explorer";
    }

    public IReadOnlyList<AuditLogOptionModel> GetModuleOptions() =>
        AuditLogPresentationFormatter.GetModuleOptions();

    public IReadOnlyList<AuditLogOptionModel> GetActionOptions(string? entityTypeFilter = null) =>
        AuditLogPresentationFormatter.GetActionOptions(entityTypeFilter);

    public static string? ValidateFilter(AuditLogFilterModel filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.UseDateRange &&
            filter.DateFrom.HasValue &&
            filter.DateTo.HasValue &&
            filter.DateFrom.Value > filter.DateTo.Value)
        {
            return "The 'From' date cannot be later than the 'To' date.";
        }

        return null;
    }

    public async Task<AuditLogPageModel> LoadPageAsync(
        AuditLogFilterModel filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        string? validationError = ValidateFilter(filter);
        if (validationError is not null)
        {
            throw new ArgumentException(validationError, nameof(filter));
        }

        AuditLogsQuery query = BuildQuery(filter);
        PaginatedAuditLogsDto dto = await _gateway.GetAuditLogsAsync(query, cancellationToken);
        return MapPage(dto);
    }

    public async Task<AuditLogPageLoadResult> LoadAuditLogsPageAsync(
        AuditLogFilterModel filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (!HasActiveSession)
        {
            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: true,
                IsUnauthorizedRole: false,
                CanRetry: false,
                Page: null,
                ErrorMessage: null);
        }

        if (!IsAdmin)
        {
            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: true,
                CanRetry: false,
                Page: null,
                ErrorMessage: "Audit Logs are restricted to company Administrators.");
        }

        string? validationError = ValidateFilter(filter);
        if (validationError is not null)
        {
            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: false,
                CanRetry: false,
                Page: null,
                ErrorMessage: validationError);
        }

        try
        {
            AuditLogsQuery query = BuildQuery(filter);
            PaginatedAuditLogsDto dto = await _gateway.GetAuditLogsAsync(query, cancellationToken);
            AuditLogPageModel pageModel = MapPage(dto);

            if (pageModel.TotalPages > 0 && query.Page > pageModel.TotalPages)
            {
                query.Page = pageModel.TotalPages;
                dto = await _gateway.GetAuditLogsAsync(query, cancellationToken);
                pageModel = MapPage(dto);
            }

            return new AuditLogPageLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: false,
                CanRetry: false,
                Page: pageModel,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: false,
                CanRetry: false,
                Page: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new AuditLogPageLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    IsSessionInactive: false,
                    IsUnauthorizedRole: false,
                    CanRetry: false,
                    Page: null,
                    ErrorMessage: null);
            }

            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: false,
                CanRetry: true,
                Page: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            return new AuditLogPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsSessionInactive: false,
                IsUnauthorizedRole: false,
                CanRetry: true,
                Page: null,
                ErrorMessage: $"Unexpected error while loading audit logs: {ex.Message}");
        }
    }

    public async Task<AuditLogDetailModel> LoadDetailAsync(
        long auditLogId,
        CancellationToken cancellationToken = default)
    {
        if (auditLogId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(auditLogId), "auditLogId must be a positive integer.");
        }

        AuditLogDetailDto dto = await _gateway.GetAuditLogByIdAsync(auditLogId, cancellationToken);
        return MapDetail(dto);
    }

    public async Task<AuditLogDetailLoadResult> LoadAuditLogDetailAsync(
        long auditLogId,
        CancellationToken cancellationToken = default)
    {
        if (auditLogId <= 0)
        {
            return new AuditLogDetailLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                CanRetry: false,
                Detail: null,
                ErrorMessage: "auditLogId must be a positive integer.");
        }

        try
        {
            AuditLogDetailDto dto = await _gateway.GetAuditLogByIdAsync(auditLogId, cancellationToken);
            AuditLogDetailModel detail = MapDetail(dto);
            return new AuditLogDetailLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                CanRetry: false,
                Detail: detail,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AuditLogDetailLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                CanRetry: false,
                Detail: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new AuditLogDetailLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    CanRetry: false,
                    Detail: null,
                    ErrorMessage: null);
            }

            return new AuditLogDetailLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                CanRetry: true,
                Detail: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            return new AuditLogDetailLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                CanRetry: true,
                Detail: null,
                ErrorMessage: $"Unexpected error while loading audit details: {ex.Message}");
        }
    }

    public static AuditLogPageModel MapPage(PaginatedAuditLogsDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var items = (dto.Items ?? Array.Empty<AuditLogListItemDto>())
            .Select(item => new AuditLogSummaryModel
            {
                AuditLogId = item.AuditLogId,
                CreatedAtUtc = item.CreatedAtUtc,
                TimestampDisplay = AuditLogPresentationFormatter.FormatLocalTimestamp(item.CreatedAtUtc),
                ActorUserId = item.ActorUserId,
                ActorDisplay = AuditLogPresentationFormatter.FormatActorDisplay(
                    item.ActorDisplayName,
                    item.ActorRole,
                    item.ActorUserId),
                ActorEmail = item.ActorEmail,
                ActorRole = item.ActorRole,
                ActionCode = item.Action,
                ActionLabel = AuditLogPresentationFormatter.FormatActionLabel(item.Action),
                ModuleCode = item.EntityType,
                ModuleLabel = AuditLogPresentationFormatter.FormatModuleLabel(item.EntityType),
                EntityId = item.EntityId,
                TargetDisplay = AuditLogPresentationFormatter.FormatTargetDisplay(
                    item.EntityDisplayLabel,
                    item.EntityType,
                    item.EntityId),
                Description = item.Description,
                HasFieldChanges = item.HasFieldChanges,
            })
            .ToArray();

        var actors = (dto.AvailableActors ?? Array.Empty<AuditLogActorOptionDto>())
            .Select(a => new AuditLogActorOptionModel(a.UserId, a.DisplayName, a.Email))
            .ToArray();

        return new AuditLogPageModel
        {
            Items = items,
            Page = dto.Page,
            PageSize = dto.PageSize,
            TotalCount = dto.TotalCount,
            TotalPages = dto.TotalPages,
            AvailableActors = actors,
        };
    }

    public static AuditLogDetailModel MapDetail(AuditLogDetailDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new AuditLogDetailModel
        {
            AuditLogId = dto.AuditLogId,
            CreatedAtUtc = dto.CreatedAtUtc,
            TimestampDisplay = AuditLogPresentationFormatter.FormatLocalTimestamp(dto.CreatedAtUtc),
            ActorDisplay = AuditLogPresentationFormatter.FormatActorDisplay(
                dto.ActorDisplayName,
                dto.ActorRole,
                dto.ActorUserId),
            ActorEmail = dto.ActorEmail,
            ActorRole = dto.ActorRole,
            ActionCode = dto.Action,
            ActionLabel = AuditLogPresentationFormatter.FormatActionLabel(dto.Action),
            ModuleCode = dto.EntityType,
            ModuleLabel = AuditLogPresentationFormatter.FormatModuleLabel(dto.EntityType),
            EntityId = dto.EntityId,
            TargetDisplay = AuditLogPresentationFormatter.FormatTargetDisplay(
                dto.EntityDisplayLabel,
                dto.EntityType,
                dto.EntityId),
            Description = dto.Description,
            FieldChanges = AuditLogPresentationFormatter.ParseFieldChanges(dto.OldValues, dto.NewValues),
        };
    }

    private static AuditLogsQuery BuildQuery(AuditLogFilterModel filter) => new()
    {
        Page = filter.Page <= 0 ? AuditLogFilterModel.DefaultPage : filter.Page,
        PageSize = filter.PageSize <= 0 ? AuditLogFilterModel.DefaultPageSize : filter.PageSize,
        DateFrom = filter.UseDateRange ? filter.DateFrom : null,
        DateTo = filter.UseDateRange ? filter.DateTo : null,
        ActorUserId = string.IsNullOrWhiteSpace(filter.ActorUserId) ? null : filter.ActorUserId.Trim(),
        EntityType = string.IsNullOrWhiteSpace(filter.EntityType) ? null : filter.EntityType.Trim(),
        Action = string.IsNullOrWhiteSpace(filter.Action) ? null : filter.Action.Trim(),
        Search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim(),
    };
}
