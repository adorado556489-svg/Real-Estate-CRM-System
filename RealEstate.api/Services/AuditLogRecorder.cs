using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Services;

public sealed record AuditActorInfo(
    string UserId,
    string DisplayName,
    string? Email,
    string? Role);

public sealed record AuditLogEntry(
    string Action,
    string EntityType,
    string EntityId,
    string? EntityDisplayLabel,
    string Description,
    IReadOnlyDictionary<string, object?>? OldValues = null,
    IReadOnlyDictionary<string, object?>? NewValues = null);

public interface IAuditLogRecorder
{
    Task<AuditActorInfo> ResolveActorAsync(
        IAuthenticatedUserAccessor currentUser,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        TenantCRMdbContext tenantDb,
        IAuthenticatedUserAccessor currentUser,
        AuditLogEntry entry,
        CancellationToken cancellationToken = default);

    void AddWithActor(
        TenantCRMdbContext tenantDb,
        AuditActorInfo actor,
        AuditLogEntry entry);

    Task SaveEntityWithCreateAuditAsync(
        TenantCRMdbContext tenantDb,
        IAuthenticatedUserAccessor currentUser,
        Func<AuditLogEntry> entryFactory,
        CancellationToken cancellationToken = default);

    Task RecordForMasterUserChangeAsync(
        int companyId,
        int? preferredCompanyDatabaseId,
        IAuthenticatedUserAccessor currentUser,
        AuditLogEntry entry,
        CancellationToken cancellationToken = default);
}

public sealed class AuditLogRecorder : IAuditLogRecorder
{
    public const string CompanyDatabaseHeaderName = "X-Company-Database-Id";

    private readonly MasterCRMdbContext _masterDb;
    private readonly ITenantDatabaseResolver _tenantDatabaseResolver;
    private readonly ITenantDbContextFactory _tenantDbContextFactory;

    public AuditLogRecorder(
        MasterCRMdbContext masterDb,
        ITenantDatabaseResolver tenantDatabaseResolver,
        ITenantDbContextFactory tenantDbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(tenantDatabaseResolver);
        ArgumentNullException.ThrowIfNull(tenantDbContextFactory);

        _masterDb = masterDb;
        _tenantDatabaseResolver = tenantDatabaseResolver;
        _tenantDbContextFactory = tenantDbContextFactory;
    }

    public async Task<AuditActorInfo> ResolveActorAsync(
        IAuthenticatedUserAccessor currentUser,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentUser);

        string? userId = currentUser.UserId?.Trim();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidOperationException("Cannot record an audit log without an authenticated actor.");
        }

        var userRow = await _masterDb.Users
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
        string displayName = AuditLogRules.ResolveActorFallbackName(fullName, email, userId);

        return new AuditActorInfo(
            UserId: AuditLogRules.Truncate(userId, 450),
            DisplayName: displayName,
            Email: email is null ? null : AuditLogRules.Truncate(email, 256),
            Role: string.IsNullOrWhiteSpace(currentUser.Role) ? null : AuditLogRules.Truncate(currentUser.Role.Trim(), 50));
    }

    public async Task AddAsync(
        TenantCRMdbContext tenantDb,
        IAuthenticatedUserAccessor currentUser,
        AuditLogEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantDb);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(entry);

        AuditActorInfo actor = await ResolveActorAsync(currentUser, cancellationToken);
        AuditLog record = CreateEntity(actor, entry);
        tenantDb.AuditLogs.Add(record);
    }

    public void AddWithActor(
        TenantCRMdbContext tenantDb,
        AuditActorInfo actor,
        AuditLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(tenantDb);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(entry);

        tenantDb.AuditLogs.Add(CreateEntity(actor, entry));
    }

    public async Task SaveEntityWithCreateAuditAsync(
        TenantCRMdbContext tenantDb,
        IAuthenticatedUserAccessor currentUser,
        Func<AuditLogEntry> entryFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantDb);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(entryFactory);

        AuditActorInfo actor = await ResolveActorAsync(currentUser, cancellationToken);

        bool ownsTransaction = tenantDb.Database.IsRelational() && tenantDb.Database.CurrentTransaction is null;
        if (!ownsTransaction)
        {
            await tenantDb.SaveChangesAsync(cancellationToken);
            tenantDb.AuditLogs.Add(CreateEntity(actor, entryFactory()));
            await tenantDb.SaveChangesAsync(cancellationToken);
            return;
        }

        await using var transaction = await tenantDb.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await tenantDb.SaveChangesAsync(cancellationToken);
        tenantDb.AuditLogs.Add(CreateEntity(actor, entryFactory()));
        await tenantDb.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RecordForMasterUserChangeAsync(
        int companyId,
        int? preferredCompanyDatabaseId,
        IAuthenticatedUserAccessor currentUser,
        AuditLogEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(entry);

        if (companyId <= 0)
        {
            throw new InvalidOperationException("CompanyId must be a positive integer when recording user audit logs.");
        }

        IReadOnlyList<TenantDatabaseSummary> databases = await _tenantDatabaseResolver
            .GetActiveTenantDatabasesAsync(companyId, cancellationToken);
        if (databases.Count == 0)
        {
            throw new InvalidOperationException(
                $"No active tenant database is configured for CompanyId {companyId} to persist audit logs.");
        }

        int targetDatabaseId = preferredCompanyDatabaseId.HasValue &&
                               databases.Any(db => db.CompanyDatabaseId == preferredCompanyDatabaseId.Value)
            ? preferredCompanyDatabaseId.Value
            : databases[0].CompanyDatabaseId;

        AuditActorInfo actor = await ResolveActorAsync(currentUser, cancellationToken);

        await using var tenantDb = await _tenantDbContextFactory.CreateDbContextAsync(
            companyId,
            targetDatabaseId,
            cancellationToken);

        tenantDb.AuditLogs.Add(CreateEntity(actor, entry));
        await tenantDb.SaveChangesAsync(cancellationToken);
    }

    public static int? TryReadPreferredDatabaseId(HttpContext? httpContext)
    {
        if (httpContext is null ||
            !httpContext.Request.Headers.TryGetValue(CompanyDatabaseHeaderName, out var rawHeader))
        {
            return null;
        }

        string? value = rawHeader.FirstOrDefault()?.Trim();
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > 0
            ? id
            : null;
    }

    private static AuditLog CreateEntity(AuditActorInfo actor, AuditLogEntry entry)
    {
        var (oldJson, newJson) = AuditLogRules.BuildChangedSnapshots(entry.OldValues, entry.NewValues);

        return new AuditLog
        {
            ActorUserId = actor.UserId,
            ActorDisplayName = actor.DisplayName,
            ActorEmail = actor.Email,
            ActorRole = actor.Role,
            Action = AuditLogRules.Truncate(entry.Action.Trim(), 60),
            EntityType = AuditLogRules.Truncate(entry.EntityType.Trim(), 50),
            EntityId = AuditLogRules.Truncate(entry.EntityId.Trim(), 100),
            EntityDisplayLabel = string.IsNullOrWhiteSpace(entry.EntityDisplayLabel)
                ? null
                : AuditLogRules.Truncate(entry.EntityDisplayLabel.Trim(), 200),
            Description = AuditLogRules.Truncate(entry.Description.Trim(), 500),
            OldValues = oldJson,
            NewValues = newJson,
            CreatedAtUtc = DateTime.UtcNow
        };
    }
}
