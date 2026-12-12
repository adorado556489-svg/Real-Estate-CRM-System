using Microsoft.EntityFrameworkCore;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

public sealed record PlatformAuditLogEntry(
    string Action,
    string EntityType,
    string EntityId,
    int? TargetCompanyId,
    string? EntityDisplayLabel,
    string Description,
    IReadOnlyDictionary<string, object?>? OldValues = null,
    IReadOnlyDictionary<string, object?>? NewValues = null);

public interface IPlatformAuditLogRecorder
{
    Task<PlatformAuditLog> StageAsync(
        MasterCRMdbContext masterDb,
        IAuthenticatedUserAccessor currentUser,
        PlatformAuditLogEntry entry,
        CancellationToken cancellationToken = default);
}

public sealed class PlatformAuditLogRecorder : IPlatformAuditLogRecorder
{
    public async Task<PlatformAuditLog> StageAsync(
        MasterCRMdbContext masterDb,
        IAuthenticatedUserAccessor currentUser,
        PlatformAuditLogEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(entry);

        string? userId = currentUser.UserId?.Trim();
        if (!currentUser.IsAuthenticated ||
            !currentUser.IsSuperAdmin ||
            currentUser.CompanyId.HasValue ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidOperationException(
                "Cannot record a platform audit log without an authenticated platform SuperAdmin actor.");
        }

        var userRow = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email
            })
            .FirstOrDefaultAsync(cancellationToken);

        string? fullName = userRow is null
            ? null
            : PersonNameFormatter.FormatFullName(userRow.FirstName, userRow.MiddleName, userRow.LastName);
        string? email = string.IsNullOrWhiteSpace(userRow?.Email) ? null : userRow.Email.Trim();
        string displayName = AuditLogRules.Truncate(
            AuditLogRules.ResolveActorFallbackName(fullName, email, userId),
            200);

        var (oldJson, newJson) = AuditLogRules.BuildChangedSnapshots(entry.OldValues, entry.NewValues);

        var record = new PlatformAuditLog
        {
            ActorUserId = AuditLogRules.Truncate(userId, 450),
            ActorDisplayName = displayName,
            ActorEmail = email is null ? null : AuditLogRules.Truncate(email, 256),
            ActorRole = AppRoles.SuperAdmin,
            Action = AuditLogRules.Truncate(entry.Action.Trim(), 60),
            EntityType = AuditLogRules.Truncate(entry.EntityType.Trim(), 50),
            EntityId = AuditLogRules.Truncate(entry.EntityId.Trim(), 100),
            TargetCompanyId = entry.TargetCompanyId,
            EntityDisplayLabel = string.IsNullOrWhiteSpace(entry.EntityDisplayLabel)
                ? null
                : AuditLogRules.Truncate(entry.EntityDisplayLabel.Trim(), 200),
            Description = AuditLogRules.Truncate(entry.Description.Trim(), 500),
            OldValues = oldJson,
            NewValues = newJson,
            CreatedAtUtc = DateTime.UtcNow
        };

        masterDb.PlatformAuditLogs.Add(record);
        return record;
    }
}
