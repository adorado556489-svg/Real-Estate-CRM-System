using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

/// <summary>
/// MVC controller coordinating audit log queries, filter validation, and presentation mapping
/// between <see cref="CrmApiClient"/> and <see cref="Views.AuditLogsView"/>.
/// </summary>
public sealed class AuditLogsController
{
    private readonly CrmApiClient _apiClient;

    public AuditLogsController(CrmApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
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

        var query = new AuditLogsQuery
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

        PaginatedAuditLogsDto dto = await _apiClient.GetAuditLogsAsync(query, cancellationToken);
        return MapPage(dto);
    }

    public async Task<AuditLogDetailModel> LoadDetailAsync(
        long auditLogId,
        CancellationToken cancellationToken = default)
    {
        if (auditLogId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(auditLogId), "auditLogId must be a positive integer.");
        }

        AuditLogDetailDto dto = await _apiClient.GetAuditLogByIdAsync(auditLogId, cancellationToken);
        return MapDetail(dto);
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
}
