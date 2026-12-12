using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RealEstate.api.Contracts;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Services;

internal sealed record SingleCustomerEvaluationResult(
    int CustomerId,
    bool ProfileCreated,
    bool ProfileUpdated,
    bool TierChanged,
    string FromTierCode,
    string ToTierCode,
    int CompletedPurchasesCount,
    decimal VerifiedTransactionValue,
    string EligibilityStatus,
    bool CanRedeemBenefits);

internal sealed record BulkLoyaltyRecalculationResult(
    int EvaluatedCount,
    int ProfilesCreatedCount,
    int ProfilesUpdatedCount,
    int TierChangedCount,
    int UpgradedCount,
    int DowngradedCount,
    int UnchangedCount,
    DateTime ExecutedAtUtc);

internal sealed record LoyaltyRecalculationRequestSnapshot(
    long LoyaltyRecalculationRequestId,
    string Scope,
    int? CustomerId,
    int? LeadId,
    string DedupKey,
    string TriggerSource,
    string? TriggerReferenceId,
    string? RequestedByUserId,
    string? Notes,
    DateTime RequestedAt);

internal enum ClaimedProcessingOutcome
{
    NotClaimed = 0,
    Completed = 1,
    CompletionRejectedByFencing = 2,
    Failed = 3,
    Superseded = 4,
    LeaseLost = 5
}

internal enum FailTransitionOutcome
{
    NotMatched = 0,
    MarkedFailed = 1,
    MarkedSuperseded = 2
}

internal sealed class LoyaltyLeaseLostException(long requestId)
    : Exception($"Loyalty recalculation lease was lost for request #{requestId}.")
{
    public long RequestId { get; } = requestId;
}

internal interface ILoyaltyRecalculationQueueStore
{
    Task<IReadOnlyList<long>> ListClaimableRequestIdsAsync(
        long? specificRequestId,
        DateTime utcNow,
        CancellationToken cancellationToken);

    Task<bool> TryClaimAsync(
        long requestId,
        Guid claimToken,
        DateTime utcNow,
        DateTime lockedUntilUtc,
        CancellationToken cancellationToken);

    Task<bool> TryRenewLeaseAsync(
        long requestId,
        Guid claimToken,
        DateTime newLockedUntilUtc,
        CancellationToken cancellationToken);

    Task<LoyaltyRecalculationRequestSnapshot?> GetSnapshotNoTrackingAsync(
        long requestId,
        CancellationToken cancellationToken);

    Task<string?> GetStatusNoTrackingAsync(
        long requestId,
        CancellationToken cancellationToken);

    Task<bool> TryCompleteAsync(
        long requestId,
        Guid claimToken,
        DateTime completedAtUtc,
        CancellationToken cancellationToken);

    Task<FailTransitionOutcome> TryFailAsync(
        long requestId,
        string dedupKey,
        Guid claimToken,
        DateTime failedAtUtc,
        string sanitizedError,
        CancellationToken cancellationToken);

    Task<int> CountRemainingOpenAsync(DateTime utcNow, CancellationToken cancellationToken);

    Task<IReadOnlyList<LoyaltyRecalculationRequest>> LoadRequestsByIdsNoTrackingAsync(
        IReadOnlyCollection<long> requestIds,
        CancellationToken cancellationToken);
}

internal interface ICustomerLoyaltyEvaluationService
{
    Task<(IReadOnlyList<LoyaltyTierConfig> Tiers, int InsertedCount)> EnsureDefaultTiersInitializedAsync(
        TenantCRMdbContext db,
        string? actorUserId,
        int? companyId = null,
        bool writeAuditEntry = false,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LoyaltyTierConfig>> GetTierConfigsReadOnlyAsync(
        TenantCRMdbContext db,
        CancellationToken cancellationToken = default);

    Task<LoyaltyRecalculationRequest> EnqueueCustomerRecalculationAsync(
        TenantCRMdbContext db,
        int customerId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<LoyaltyRecalculationRequest?> EnqueueLeadRecalculationAsync(
        TenantCRMdbContext db,
        int leadId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<LoyaltyRecalculationRequest> EnqueueTenantRecalculationAsync(
        TenantCRMdbContext db,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<bool> TryProcessRecalculationRequestPostCommitAsync(
        int companyId,
        int companyDatabaseId,
        long requestId,
        string? actorUserId,
        CancellationToken cancellationToken = default);

    Task<UpdateLoyaltyTierConfigResponse> ExecuteTierUpdatePostCommitAsync(
        int companyId,
        int companyDatabaseId,
        LoyaltyTierConfigDto updatedTier,
        long recalculationRequestId,
        string? actorUserId,
        CancellationToken cancellationToken = default);

    Task<RetryLoyaltyRecalculationQueueResponse> RetryOpenRecalculationRequestsAsync(
        TenantCRMdbContext db,
        int companyId,
        long? specificRequestId,
        string? actorUserId,
        CancellationToken cancellationToken = default);

    Task<SingleCustomerEvaluationResult?> EvaluateCustomerAsync(
        TenantCRMdbContext db,
        int customerId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        int? companyId = null,
        AuditLogEntry? manualAuditEntry = null,
        CancellationToken cancellationToken = default);

    Task<BulkLoyaltyRecalculationResult> RecalculateAllCustomersAsync(
        TenantCRMdbContext db,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        int? companyId = null,
        bool includeManualBulkAudit = false,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Evaluates customer loyalty qualifications from verified PaidInFull property purchases,
/// maintains 1:1 customer loyalty profiles, append-only transition history, and durable
/// outbox recalculation requests protected by atomic ClaimToken leases inside retryable
/// Serializable transactions.
/// </summary>
internal sealed class CustomerLoyaltyEvaluationService : ICustomerLoyaltyEvaluationService
{
    private const int BulkBatchSize = 50;
    internal const int InlineTierUpdateMaxCustomers = 100;
    private static readonly TimeSpan PostCommitProcessingTimeout = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan CustomerLeaseDuration = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan TenantLeaseDuration = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan TenantLeaseRenewalInterval = TimeSpan.FromMinutes(1);
    internal const string SingleProcessingTenantAllIndexName =
        "UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll";

    private static readonly string[] LoyaltyUniqueIndexNames =
    [
        "UX_CustomerLoyaltyProfiles_CustomerId",
        "UX_LoyaltyTierConfigs_TierCode",
        "UX_LoyaltyTierConfigs_TierRank",
        "UX_LoyaltyRecalculationRequests_ActiveDedupKey"
    ];

    internal static readonly SerializableTransactionOptions LoyaltyTransactionConfig = new()
    {
        MaxRetries = SerializableTransactionExecutor.HighContentionMaxRetries,
        IsolationLevel = IsolationLevel.Serializable,
        RetryDelayStepMs = SerializableTransactionExecutor.DefaultRetryDelayStepMs,
        IncludeSqlLockTimeout = true,
        IncludeRecordCodeLockConflicts = true,
        WalkFullExceptionChainForDeadlock = true,
        CloseConnectionOnTransientRetry = true,
        CatchDbUpdateConcurrencyException = false,
        CatchConstraintConflict = false,
        CustomTransientConflictPredicate = IsLoyaltyOutboxRetryableConflict
    };

    private readonly ITenantDbContextFactory _tenantDbContextFactory;
    private readonly MasterCRMdbContext _masterDb;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CustomerLoyaltyEvaluationService> _logger;
    private readonly Func<TenantCRMdbContext, ILoyaltyRecalculationQueueStore> _queueStoreFactory;
    private readonly Func<TenantCRMdbContext, CancellationToken, Task<int>> _customerCountProvider;
    private readonly Func<TenantCRMdbContext, LoyaltyRecalculationRequestSnapshot, string?, Func<CancellationToken, Task<bool>>, CancellationToken, Task<BulkLoyaltyRecalculationResult>>? _bulkExecutorOverride;
    private readonly int _inlineTierUpdateMaxCustomers;

    public CustomerLoyaltyEvaluationService(
        ITenantDbContextFactory tenantDbContextFactory,
        MasterCRMdbContext masterDb,
        TimeProvider timeProvider,
        ILogger<CustomerLoyaltyEvaluationService> logger)
        : this(
            tenantDbContextFactory,
            masterDb,
            timeProvider,
            logger,
            queueStoreFactory: null,
            customerCountProvider: null,
            bulkExecutorOverride: null,
            inlineTierUpdateMaxCustomers: InlineTierUpdateMaxCustomers)
    {
    }

    internal CustomerLoyaltyEvaluationService(
        ITenantDbContextFactory tenantDbContextFactory,
        MasterCRMdbContext masterDb,
        TimeProvider timeProvider,
        ILogger<CustomerLoyaltyEvaluationService> logger,
        Func<TenantCRMdbContext, ILoyaltyRecalculationQueueStore>? queueStoreFactory,
        Func<TenantCRMdbContext, CancellationToken, Task<int>>? customerCountProvider,
        Func<TenantCRMdbContext, LoyaltyRecalculationRequestSnapshot, string?, Func<CancellationToken, Task<bool>>, CancellationToken, Task<BulkLoyaltyRecalculationResult>>? bulkExecutorOverride,
        int inlineTierUpdateMaxCustomers = InlineTierUpdateMaxCustomers)
    {
        _tenantDbContextFactory = tenantDbContextFactory ?? throw new ArgumentNullException(nameof(tenantDbContextFactory));
        _masterDb = masterDb ?? throw new ArgumentNullException(nameof(masterDb));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _queueStoreFactory = queueStoreFactory ?? (db => new EfLoyaltyRecalculationQueueStore(db));
        _customerCountProvider = customerCountProvider ?? ((db, ct) => db.Customers.AsNoTracking().CountAsync(c => c.Lead != null, ct));
        _bulkExecutorOverride = bulkExecutorOverride;
        _inlineTierUpdateMaxCustomers = Math.Max(0, inlineTierUpdateMaxCustomers);
    }

    internal static SerializableTransactionOptions WithLoyaltyOutboxRetry(SerializableTransactionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var existingPredicate = options.CustomTransientConflictPredicate;
        return options with
        {
            CustomTransientConflictPredicate = existingPredicate is null
                ? IsLoyaltyOutboxRetryableConflict
                : ex => existingPredicate(ex) || IsLoyaltyOutboxRetryableConflict(ex)
        };
    }

    internal static bool IsLoyaltyOutboxRetryableConflict(Exception? exception) =>
        IsLoyaltyUniqueConstraintConflict(exception) ||
        IsLoyaltyRequestConcurrencyConflict(exception);

    internal static bool IsLoyaltyRequestConcurrencyConflict(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException concurrencyEx &&
                concurrencyEx.Entries.Count > 0 &&
                concurrencyEx.Entries.All(e => e.Entity is LoyaltyRecalculationRequest))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsLoyaltyUniqueConstraintConflict(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        bool hasSqlUniqueError = SerializableTransactionExecutor.ContainsSqlError(
            exception,
            SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
            SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber);

        bool hasDbUpdate = false;
        bool hasKnownIndexName = false;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateException)
            {
                hasDbUpdate = true;
            }

            if (!string.IsNullOrWhiteSpace(current.Message))
            {
                foreach (var indexName in LoyaltyUniqueIndexNames)
                {
                    if (current.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase))
                    {
                        hasKnownIndexName = true;
                        break;
                    }
                }
            }
        }

        return (hasSqlUniqueError && hasKnownIndexName) ||
               (hasDbUpdate && hasKnownIndexName);
    }

    internal static bool IsSingleProcessingTenantAllConflict(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        bool hasSqlUniqueError = SerializableTransactionExecutor.ContainsSqlError(
            exception,
            SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
            SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber);

        bool hasDbUpdate = false;
        bool hasIndexName = false;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateException)
            {
                hasDbUpdate = true;
            }

            if (!string.IsNullOrWhiteSpace(current.Message) &&
                current.Message.Contains(SingleProcessingTenantAllIndexName, StringComparison.OrdinalIgnoreCase))
            {
                hasIndexName = true;
            }
        }

        return (hasSqlUniqueError && hasIndexName) ||
               (hasDbUpdate && hasIndexName);
    }

    public async Task<IReadOnlyList<LoyaltyTierConfig>> GetTierConfigsReadOnlyAsync(
        TenantCRMdbContext db,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return await db.LoyaltyTierConfigs
            .AsNoTracking()
            .OrderBy(t => t.TierRank)
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<LoyaltyTierConfig> Tiers, int InsertedCount)> EnsureDefaultTiersInitializedAsync(
        TenantCRMdbContext db,
        string? actorUserId,
        int? companyId = null,
        bool writeAuditEntry = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var existing = await db.LoyaltyTierConfigs
            .AsNoTracking()
            .OrderBy(t => t.TierRank)
            .ToListAsync(cancellationToken);

        var existingCodes = new HashSet<string>(
            existing.Select(t => t.TierCode),
            StringComparer.OrdinalIgnoreCase);

        if (CustomerLoyaltyRules.DefaultTierSpecs.All(spec => existingCodes.Contains(spec.TierCode)))
        {
            return (existing, 0);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var cleanActorId = string.IsNullOrWhiteSpace(actorUserId)
            ? null
            : AuditLogRules.Truncate(actorUserId.Trim(), 450);
        AuditActorInfo? auditActor = writeAuditEntry
            ? await ResolveActorOrSystemAsync(actorUserId, companyId, cancellationToken)
            : null;

        return await ExecuteInTransactionIfRelationalAsync(db, async ct =>
        {
            var currentTiers = await db.LoyaltyTierConfigs
                .OrderBy(t => t.TierRank)
                .ToListAsync(ct);

            var currentCodes = new HashSet<string>(
                currentTiers.Select(t => t.TierCode),
                StringComparer.OrdinalIgnoreCase);
            var currentRanks = new HashSet<int>(currentTiers.Select(t => t.TierRank));

            int insertedCount = 0;
            foreach (var spec in CustomerLoyaltyRules.DefaultTierSpecs)
            {
                if (currentCodes.Contains(spec.TierCode) || currentRanks.Contains(spec.TierRank))
                {
                    // Never overwrite existing Admin-configured tier thresholds.
                    continue;
                }

                db.LoyaltyTierConfigs.Add(new LoyaltyTierConfig
                {
                    TierCode = spec.TierCode,
                    TierName = spec.TierName,
                    TierRank = spec.TierRank,
                    MinimumCompletedPurchases = spec.MinimumCompletedPurchases,
                    MinimumVerifiedTransactionValue = spec.MinimumVerifiedTransactionValue,
                    IsActive = true,
                    CreatedAt = utcNow,
                    CreatedByUserId = cleanActorId
                });
                insertedCount++;
            }

            if (insertedCount > 0)
            {
                if (writeAuditEntry && auditActor is not null)
                {
                    AddAuditEntry(
                        db,
                        auditActor,
                        new AuditLogEntry(
                            Action: AuditActions.LoyaltyTiersInitialized,
                            EntityType: AuditEntityTypes.LoyaltyTierConfig,
                            EntityId: "default-tiers",
                            EntityDisplayLabel: "Default Loyalty Tiers",
                            Description: $"Initialized {insertedCount} missing default loyalty tier configuration(s).",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["InitializedCount"] = insertedCount
                            }));
                }

                await db.SaveChangesAsync(ct);
            }

            var allTiers = await db.LoyaltyTierConfigs
                .AsNoTracking()
                .OrderBy(t => t.TierRank)
                .ToListAsync(ct);

            return ((IReadOnlyList<LoyaltyTierConfig>)allTiers, insertedCount);
        }, cancellationToken);
    }

    public Task<LoyaltyRecalculationRequest> EnqueueCustomerRecalculationAsync(
        TenantCRMdbContext db,
        int customerId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(customerId, 0);

        return UpsertOpenRequestAsync(
            db,
            LoyaltyRecalculationScopes.Customer,
            customerId,
            leadId: null,
            triggerSource,
            triggerReferenceId,
            actorUserId,
            notes,
            cancellationToken);
    }

    public async Task<LoyaltyRecalculationRequest?> EnqueueLeadRecalculationAsync(
        TenantCRMdbContext db,
        int leadId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (leadId <= 0)
        {
            return null;
        }

        var customerId = await db.Customers
            .AsNoTracking()
            .Where(c => c.LeadId == leadId)
            .Select(c => (int?)c.CustomerId)
            .FirstOrDefaultAsync(cancellationToken);

        if (!customerId.HasValue)
        {
            return null;
        }

        return await UpsertOpenRequestAsync(
            db,
            LoyaltyRecalculationScopes.Customer,
            customerId.Value,
            leadId: null,
            triggerSource,
            triggerReferenceId,
            actorUserId,
            notes,
            cancellationToken);
    }

    public Task<LoyaltyRecalculationRequest> EnqueueTenantRecalculationAsync(
        TenantCRMdbContext db,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return UpsertOpenRequestAsync(
            db,
            LoyaltyRecalculationScopes.TenantAll,
            customerId: null,
            leadId: null,
            triggerSource,
            triggerReferenceId,
            actorUserId,
            notes,
            cancellationToken);
    }

    internal async Task<LoyaltyRecalculationRequest> UpsertOpenRequestAsync(
        TenantCRMdbContext db,
        string scope,
        int? customerId,
        int? leadId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes,
        CancellationToken cancellationToken)
    {
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(scope, customerId, leadId);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        // Filtered index covers Pending and Failed ONLY; Processing rows are intentionally untouched
        // so concurrent events arriving mid-evaluation enqueue a separate Pending row cleanly.
        var existingOpen = await db.LoyaltyRecalculationRequests
            .FirstOrDefaultAsync(r =>
                r.DedupKey == dedupKey &&
                (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                 r.Status == LoyaltyRecalculationRequestStatuses.Failed),
                cancellationToken);

        var (request, isNew) = CustomerLoyaltyRules.ApplyEnqueuedRequest(
            existingOpen,
            scope,
            customerId,
            leadId,
            triggerSource,
            triggerReferenceId,
            actorUserId,
            notes,
            utcNow);

        if (isNew)
        {
            db.LoyaltyRecalculationRequests.Add(request);
        }

        await db.SaveChangesAsync(cancellationToken);
        return request;
    }

    public Task<bool> TryProcessRecalculationRequestPostCommitAsync(
        int companyId,
        int companyDatabaseId,
        long requestId,
        string? actorUserId,
        CancellationToken cancellationToken = default) =>
        ProcessPostCommitSafelyAsync(
            async () =>
            {
                if (companyId <= 0 || companyDatabaseId <= 0 || requestId <= 0)
                {
                    return true;
                }

                using var cts = new CancellationTokenSource(PostCommitProcessingTimeout);
                var ct = cts.Token;

                await using var db = await _tenantDbContextFactory.CreateDbContextAsync(
                    companyId,
                    companyDatabaseId,
                    ct);

                var store = new EfLoyaltyRecalculationQueueStore(db);
                var outcome = await ProcessClaimedRequestCoreAsync(
                    store,
                    _timeProvider,
                    _logger,
                    companyId,
                    requestId,
                    actorUserId,
                    resolveCustomerForLeadAsync: (leadId, innerCt) => db.Customers
                        .AsNoTracking()
                        .Where(c => c.LeadId == leadId)
                        .Select(c => (int?)c.CustomerId)
                        .FirstOrDefaultAsync(innerCt),
                    evaluateCustomerAsync: (custId, snapshot, actor, innerCt) =>
                        EvaluateCustomerAsync(
                            db,
                            custId,
                            snapshot.TriggerSource,
                            snapshot.TriggerReferenceId,
                            actor,
                            snapshot.Notes,
                            companyId,
                            manualAuditEntry: null,
                            innerCt),
                    recalculateAllAsync: (snapshot, actor, renewLeaseAsync, innerCt) =>
                        ExecuteBulkInternalAsync(
                            db,
                            snapshot.TriggerSource,
                            snapshot.TriggerReferenceId,
                            actor,
                            snapshot.Notes,
                            companyId,
                            includeManualBulkAudit: false,
                            renewLeaseAsync,
                            snapshot.LoyaltyRecalculationRequestId,
                            innerCt),
                    cancellationToken: ct);

                return outcome is ClaimedProcessingOutcome.Completed or ClaimedProcessingOutcome.NotClaimed;
            },
            "RecalculationRequest",
            requestId,
            companyId,
            companyDatabaseId,
            _logger);

    internal static async Task<bool> ProcessPostCommitSafelyAsync(
        Func<Task<bool>> processor,
        string scopeLabel,
        long? requestId,
        int companyId,
        int companyDatabaseId,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            return await processor();
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Post-commit loyalty evaluation failed for {Scope} (RequestId {RequestId}, CompanyId {CompanyId}, DatabaseId {DatabaseId}). Durable request remains queued for retry.",
                scopeLabel,
                requestId,
                companyId,
                companyDatabaseId);
            return false;
        }
    }

    public async Task<UpdateLoyaltyTierConfigResponse> ExecuteTierUpdatePostCommitAsync(
        int companyId,
        int companyDatabaseId,
        LoyaltyTierConfigDto updatedTier,
        long recalculationRequestId,
        string? actorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedTier);

        try
        {
            // H1-B3: Once the tier update has committed, decouple post-commit processing from
            // the client's HTTP CancellationToken while keeping a strict 30s upper bound so
            // client disconnects do not create spurious Failed queue entries.
            using var timeoutCts = new CancellationTokenSource(PostCommitProcessingTimeout);
            var ct = timeoutCts.Token;

            await using var recalcDb = await _tenantDbContextFactory.CreateDbContextAsync(
                companyId,
                companyDatabaseId,
                ct);

            var store = _queueStoreFactory(recalcDb);

            int totalCustomers = await _customerCountProvider(recalcDb, ct);
            if (totalCustomers > _inlineTierUpdateMaxCustomers)
            {
                var queuedStatus = await store.GetStatusNoTrackingAsync(recalculationRequestId, ct)
                    ?? LoyaltyRecalculationRequestStatuses.Pending;

                return new UpdateLoyaltyTierConfigResponse
                {
                    TierUpdated = true,
                    RecalculationStatus = queuedStatus,
                    RecalculationRequestId = recalculationRequestId,
                    Tier = updatedTier,
                    Recalculation = null,
                    Message = $"Loyalty tier '{updatedTier.TierCode}' was saved and audited. Because the tenant has {totalCustomers} customer(s) (exceeding the inline threshold of {_inlineTierUpdateMaxCustomers}), full recalculation remains durably queued (Request #{recalculationRequestId}). Trigger queue processing via POST /loyalty/recalculation-requests/retry?requestId={recalculationRequestId}."
                };
            }

            BulkLoyaltyRecalculationResult? bulkResult = null;
            var outcome = await ExecuteTierUpdateClaimCoreAsync(
                store,
                _timeProvider,
                _logger,
                companyId,
                recalculationRequestId,
                actorUserId,
                async (snapshot, actor, renewLeaseAsync, innerCt) =>
                {
                    bulkResult = _bulkExecutorOverride is not null
                        ? await _bulkExecutorOverride(recalcDb, snapshot, actor, renewLeaseAsync, innerCt)
                        : await ExecuteBulkInternalAsync(
                            recalcDb,
                            snapshot.TriggerSource,
                            snapshot.TriggerReferenceId ?? updatedTier.TierCode,
                            actor,
                            snapshot.Notes ?? $"Tier configuration '{updatedTier.TierCode}' updated.",
                            companyId,
                            includeManualBulkAudit: false,
                            renewLeaseAsync,
                            snapshot.LoyaltyRecalculationRequestId,
                            innerCt);
                    return bulkResult;
                },
                ct);

            if (outcome == ClaimedProcessingOutcome.Completed && bulkResult is not null)
            {
                return new UpdateLoyaltyTierConfigResponse
                {
                    TierUpdated = true,
                    RecalculationStatus = LoyaltyRecalculationRequestStatuses.Completed,
                    RecalculationRequestId = recalculationRequestId,
                    Tier = updatedTier,
                    Recalculation = ToRecalcResponse(bulkResult),
                    Message = "Loyalty tier configuration updated and customer loyalty standings recalculated."
                };
            }

            string currentStatus = await store.GetStatusNoTrackingAsync(recalculationRequestId, CancellationToken.None)
                ?? LoyaltyRecalculationRequestStatuses.Pending;

            if (outcome == ClaimedProcessingOutcome.NotClaimed)
            {
                string notClaimedMessage = string.Equals(currentStatus, LoyaltyRecalculationRequestStatuses.Completed, StringComparison.Ordinal)
                    ? $"Loyalty tier '{updatedTier.TierCode}' was saved and audited; recalculation request #{recalculationRequestId} was already completed by another worker."
                    : string.Equals(currentStatus, LoyaltyRecalculationRequestStatuses.Pending, StringComparison.Ordinal)
                        ? $"Loyalty tier '{updatedTier.TierCode}' was saved and audited; recalculation request #{recalculationRequestId} remains queued as Pending because another full-tenant recalculation is currently active. Retry via POST /loyalty/recalculation-requests/retry?requestId={recalculationRequestId}."
                        : $"Loyalty tier '{updatedTier.TierCode}' was saved and audited; recalculation request #{recalculationRequestId} is currently '{currentStatus}' under another worker.";

                return new UpdateLoyaltyTierConfigResponse
                {
                    TierUpdated = true,
                    RecalculationStatus = currentStatus,
                    RecalculationRequestId = recalculationRequestId,
                    Tier = updatedTier,
                    Recalculation = null,
                    Message = notClaimedMessage
                };
            }

            return new UpdateLoyaltyTierConfigResponse
            {
                TierUpdated = true,
                RecalculationStatus = currentStatus,
                RecalculationRequestId = recalculationRequestId,
                Tier = updatedTier,
                Recalculation = null,
                Message = $"Loyalty tier '{updatedTier.TierCode}' was saved and audited, but immediate recalculation did not complete (status '{currentStatus}', Request #{recalculationRequestId}). Retry via POST /loyalty/recalculation-requests/retry?requestId={recalculationRequestId}."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Tier configuration '{TierCode}' saved for CompanyId {CompanyId} DatabaseId {DatabaseId}, but immediate customer recalculation failed (RequestId {RequestId}). Request remains queued for retry.",
                updatedTier.TierCode,
                companyId,
                companyDatabaseId,
                recalculationRequestId);

            return new UpdateLoyaltyTierConfigResponse
            {
                TierUpdated = true,
                RecalculationStatus = LoyaltyRecalculationRequestStatuses.Pending,
                RecalculationRequestId = recalculationRequestId,
                Tier = updatedTier,
                Recalculation = null,
                Message = $"Loyalty tier '{updatedTier.TierCode}' was saved and audited, but immediate customer recalculation could not complete and remains queued (Request #{recalculationRequestId}). Retry via POST /loyalty/recalculation-requests/retry?requestId={recalculationRequestId}."
            };
        }
    }

    internal static Task<ClaimedProcessingOutcome> ExecuteTierUpdateClaimCoreAsync(
        ILoyaltyRecalculationQueueStore store,
        TimeProvider timeProvider,
        ILogger logger,
        int companyId,
        long requestId,
        string? actorUserId,
        Func<LoyaltyRecalculationRequestSnapshot, string?, Func<CancellationToken, Task<bool>>, CancellationToken, Task<BulkLoyaltyRecalculationResult>> runBulkRecalculation,
        CancellationToken cancellationToken) =>
        ProcessClaimedRequestCoreAsync(
            store,
            timeProvider,
            logger,
            companyId,
            requestId,
            actorUserId,
            resolveCustomerForLeadAsync: (_, _) => Task.FromResult<int?>(null),
            evaluateCustomerAsync: (_, _, _, _) => Task.FromResult<SingleCustomerEvaluationResult?>(null),
            recalculateAllAsync: runBulkRecalculation,
            cancellationToken: cancellationToken);

    public async Task<RetryLoyaltyRecalculationQueueResponse> RetryOpenRecalculationRequestsAsync(
        TenantCRMdbContext db,
        int companyId,
        long? specificRequestId,
        string? actorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var store = new EfLoyaltyRecalculationQueueStore(db);
        return await RetryOpenQueueCoreAsync(
            store,
            _timeProvider,
            _logger,
            companyId,
            specificRequestId,
            actorUserId,
            resolveCustomerForLeadAsync: (leadId, ct) => db.Customers
                .AsNoTracking()
                .Where(c => c.LeadId == leadId)
                .Select(c => (int?)c.CustomerId)
                .FirstOrDefaultAsync(ct),
            evaluateCustomerAsync: (custId, snapshot, actor, ct) =>
                EvaluateCustomerAsync(
                    db,
                    custId,
                    snapshot.TriggerSource,
                    snapshot.TriggerReferenceId,
                    actor,
                    snapshot.Notes,
                    companyId,
                    manualAuditEntry: null,
                    ct),
            recalculateAllAsync: (snapshot, actor, renewLeaseAsync, ct) =>
                ExecuteBulkInternalAsync(
                    db,
                    snapshot.TriggerSource,
                    snapshot.TriggerReferenceId,
                    actor,
                    snapshot.Notes,
                    companyId,
                    includeManualBulkAudit: false,
                    renewLeaseAsync,
                    snapshot.LoyaltyRecalculationRequestId,
                    ct),
            cancellationToken: cancellationToken);
    }

    internal static async Task<RetryLoyaltyRecalculationQueueResponse> RetryOpenQueueCoreAsync(
        ILoyaltyRecalculationQueueStore store,
        TimeProvider timeProvider,
        ILogger logger,
        int companyId,
        long? specificRequestId,
        string? actorUserId,
        Func<int, CancellationToken, Task<int?>> resolveCustomerForLeadAsync,
        Func<int, LoyaltyRecalculationRequestSnapshot, string?, CancellationToken, Task<SingleCustomerEvaluationResult?>> evaluateCustomerAsync,
        Func<LoyaltyRecalculationRequestSnapshot, string?, Func<CancellationToken, Task<bool>>, CancellationToken, Task<BulkLoyaltyRecalculationResult>> recalculateAllAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var candidateIds = await store.ListClaimableRequestIdsAsync(specificRequestId, now, cancellationToken);

        int processedCount = 0;
        int succeededCount = 0;
        int failedCount = 0;
        int supersededCount = 0;
        int skippedActiveLeaseCount = 0;
        var attemptedIds = new List<long>(candidateIds.Count);

        foreach (var requestId in candidateIds)
        {
            var outcome = await ProcessClaimedRequestCoreAsync(
                store,
                timeProvider,
                logger,
                companyId,
                requestId,
                actorUserId,
                resolveCustomerForLeadAsync,
                evaluateCustomerAsync,
                recalculateAllAsync,
                cancellationToken);

            if (outcome == ClaimedProcessingOutcome.NotClaimed)
            {
                skippedActiveLeaseCount++;
                continue;
            }

            attemptedIds.Add(requestId);
            processedCount++;

            switch (outcome)
            {
                case ClaimedProcessingOutcome.Completed:
                    succeededCount++;
                    break;
                case ClaimedProcessingOutcome.Superseded:
                    supersededCount++;
                    failedCount++;
                    break;
                case ClaimedProcessingOutcome.Failed:
                case ClaimedProcessingOutcome.CompletionRejectedByFencing:
                case ClaimedProcessingOutcome.LeaseLost:
                    failedCount++;
                    break;
            }
        }

        var checkNow = timeProvider.GetUtcNow().UtcDateTime;
        int remainingOpen = await store.CountRemainingOpenAsync(checkNow, cancellationToken);
        var refreshedItems = attemptedIds.Count == 0
            ? Array.Empty<LoyaltyRecalculationRequest>()
            : await store.LoadRequestsByIdsNoTrackingAsync(attemptedIds, cancellationToken);

        return new RetryLoyaltyRecalculationQueueResponse
        {
            ProcessedCount = processedCount,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            SupersededCount = supersededCount,
            SkippedActiveLeaseCount = skippedActiveLeaseCount,
            RemainingOpenCount = remainingOpen,
            ExecutedAtUtc = CustomerLoyaltyRules.SpecifyUtc(checkNow),
            Items = refreshedItems.Select(r => ToRequestDto(r, checkNow)).ToList()
        };
    }

    internal static async Task<ClaimedProcessingOutcome> ProcessClaimedRequestCoreAsync(
        ILoyaltyRecalculationQueueStore store,
        TimeProvider timeProvider,
        ILogger logger,
        int companyId,
        long requestId,
        string? actorUserId,
        Func<int, CancellationToken, Task<int?>> resolveCustomerForLeadAsync,
        Func<int, LoyaltyRecalculationRequestSnapshot, string?, CancellationToken, Task<SingleCustomerEvaluationResult?>> evaluateCustomerAsync,
        Func<LoyaltyRecalculationRequestSnapshot, string?, Func<CancellationToken, Task<bool>>, CancellationToken, Task<BulkLoyaltyRecalculationResult>> recalculateAllAsync,
        CancellationToken cancellationToken)
    {
        var snapshot = await store.GetSnapshotNoTrackingAsync(requestId, cancellationToken);
        if (snapshot is null)
        {
            return ClaimedProcessingOutcome.NotClaimed;
        }

        var claimToken = Guid.NewGuid();
        var claimUtc = timeProvider.GetUtcNow().UtcDateTime;
        var leaseDuration = string.Equals(snapshot.Scope, LoyaltyRecalculationScopes.TenantAll, StringComparison.Ordinal)
            ? TenantLeaseDuration
            : CustomerLeaseDuration;
        var lockedUntilUtc = claimUtc.Add(leaseDuration);

        bool claimed = await store.TryClaimAsync(
            requestId,
            claimToken,
            claimUtc,
            lockedUntilUtc,
            cancellationToken);

        if (!claimed)
        {
            return ClaimedProcessingOutcome.NotClaimed;
        }

        var effectiveActor = snapshot.RequestedByUserId ?? actorUserId;

        try
        {
            if (string.Equals(snapshot.Scope, LoyaltyRecalculationScopes.TenantAll, StringComparison.Ordinal))
            {
                Task<bool> RenewTenantLeaseAsync(CancellationToken renewCt)
                {
                    var nextLockedUntil = timeProvider.GetUtcNow().UtcDateTime.Add(TenantLeaseDuration);
                    return store.TryRenewLeaseAsync(requestId, claimToken, nextLockedUntil, CancellationToken.None);
                }

                await recalculateAllAsync(snapshot, effectiveActor, RenewTenantLeaseAsync, cancellationToken);

                var completedAt = timeProvider.GetUtcNow().UtcDateTime;
                bool completed = await store.TryCompleteAsync(
                    requestId,
                    claimToken,
                    completedAt,
                    CancellationToken.None);

                if (!completed)
                {
                    logger.LogWarning(
                        "Loyalty recalculation completion rejected by ClaimToken fencing for TenantAll RequestId {RequestId} (CompanyId {CompanyId}).",
                        requestId,
                        companyId);
                    return ClaimedProcessingOutcome.CompletionRejectedByFencing;
                }

                // Individual Customer/Lead requests are intentionally left open so they execute
                // their own idempotent evaluation without timestamp-based lost-update risk.
                return ClaimedProcessingOutcome.Completed;
            }
            else
            {
                int? customerId = snapshot.CustomerId;
                if (!customerId.HasValue && snapshot.LeadId.HasValue)
                {
                    customerId = await resolveCustomerForLeadAsync(snapshot.LeadId.Value, cancellationToken);
                }

                if (customerId.HasValue)
                {
                    await evaluateCustomerAsync(customerId.Value, snapshot, effectiveActor, cancellationToken);
                }

                var completedAt = timeProvider.GetUtcNow().UtcDateTime;
                bool completed = await store.TryCompleteAsync(
                    requestId,
                    claimToken,
                    completedAt,
                    CancellationToken.None);

                if (!completed)
                {
                    logger.LogWarning(
                        "Loyalty recalculation completion rejected by ClaimToken fencing for RequestId {RequestId} (Scope {Scope}, CompanyId {CompanyId}).",
                        requestId,
                        snapshot.Scope,
                        companyId);
                    return ClaimedProcessingOutcome.CompletionRejectedByFencing;
                }

                return ClaimedProcessingOutcome.Completed;
            }
        }
        catch (LoyaltyLeaseLostException ex)
        {
            logger.LogWarning(
                ex,
                "Stopping TenantAll loyalty recalculation cleanly because lease/ClaimToken ownership was lost for RequestId {RequestId} (CompanyId {CompanyId}).",
                requestId,
                companyId);
            return ClaimedProcessingOutcome.LeaseLost;
        }
        catch (Exception ex)
        {
            var sanitizedError = CustomerLoyaltyRules.SanitizeRecalculationError(ex);
            var failedAt = timeProvider.GetUtcNow().UtcDateTime;
            var failOutcome = FailTransitionOutcome.NotMatched;

            try
            {
                failOutcome = await store.TryFailAsync(
                    requestId,
                    snapshot.DedupKey,
                    claimToken,
                    failedAt,
                    sanitizedError,
                    CancellationToken.None);
            }
            catch (Exception persistEx)
            {
                logger.LogWarning(
                    persistEx,
                    "Unable to persist failure status for LoyaltyRecalculationRequestId {RequestId} (CompanyId {CompanyId}); continuing remaining queue processing safely.",
                    requestId,
                    companyId);
            }

            logger.LogWarning(
                ex,
                "Loyalty recalculation failed for RequestId {RequestId} (Scope: {Scope}, Trigger: {TriggerSource}, CompanyId: {CompanyId}, FailOutcome: {FailOutcome}).",
                requestId,
                snapshot.Scope,
                snapshot.TriggerSource,
                companyId,
                failOutcome);

            return failOutcome == FailTransitionOutcome.MarkedSuperseded
                ? ClaimedProcessingOutcome.Superseded
                : ClaimedProcessingOutcome.Failed;
        }
    }

    public async Task<SingleCustomerEvaluationResult?> EvaluateCustomerAsync(
        TenantCRMdbContext db,
        int customerId,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        int? companyId = null,
        AuditLogEntry? manualAuditEntry = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(triggerSource);

        if (customerId <= 0)
        {
            return null;
        }

        var actorInfo = await ResolveActorOrSystemAsync(actorUserId, companyId, cancellationToken);
        return await EvaluateCustomerCoreAsync(
            db,
            customerId,
            triggerSource,
            triggerReferenceId,
            actorInfo,
            notes,
            manualAuditEntry,
            cancellationToken);
    }

    private Task<SingleCustomerEvaluationResult?> EvaluateCustomerCoreAsync(
        TenantCRMdbContext db,
        int customerId,
        string triggerSource,
        string? triggerReferenceId,
        AuditActorInfo actorInfo,
        string? notes,
        AuditLogEntry? manualAuditEntry,
        CancellationToken cancellationToken)
    {
        var normalizedNotes = CustomerLoyaltyRules.NormalizeNotes(notes);
        var cleanTriggerRef = string.IsNullOrWhiteSpace(triggerReferenceId)
            ? null
            : AuditLogRules.Truncate(triggerReferenceId.Trim(), 100);
        var cleanTriggerSource = AuditLogRules.Truncate(triggerSource.Trim(), 50);

        return ExecuteInTransactionIfRelationalAsync(db, async ct =>
        {
            var customer = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);

            if (customer is null || customer.Lead is null)
            {
                return null;
            }

            var tiers = await db.LoyaltyTierConfigs
                .AsNoTracking()
                .OrderBy(t => t.TierRank)
                .ToListAsync(ct);
            var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);

            var existingProfile = await db.CustomerLoyaltyProfiles
                .FirstOrDefaultAsync(p => p.CustomerId == customerId, ct);

            var dealCandidates = await db.SalesOpportunities
                .AsNoTracking()
                .Where(so => so.LeadId == customer.LeadId &&
                             so.IsActive &&
                             so.Stage == SalesOpportunityStages.Won &&
                             so.ClosedAt != null)
                .Select(so => new
                {
                    so.SalesOpportunityId,
                    so.LeadId,
                    so.IsActive,
                    so.Stage,
                    so.ClosedAt,
                    so.ClosedAmount,
                    AcceptedOffer = so.Offers
                        .Where(o => o.IsActive && o.Status == OfferStatuses.Accepted)
                        .Select(o => new
                        {
                            o.OfferId,
                            o.IsActive,
                            o.Status,
                            o.OfferAmount
                        })
                        .FirstOrDefault()
                })
                .ToListAsync(ct);

            var candidates = dealCandidates
                .Select(d => new CustomerLoyaltyRules.QualifyingDealCandidate(
                    SalesOpportunityId: d.SalesOpportunityId,
                    LeadId: d.LeadId,
                    OpportunityIsActive: d.IsActive,
                    OpportunityStage: d.Stage,
                    ClosedAt: d.ClosedAt,
                    ClosedAmount: d.ClosedAmount,
                    AcceptedOfferId: d.AcceptedOffer?.OfferId,
                    OfferIsActive: d.AcceptedOffer?.IsActive ?? false,
                    OfferStatus: d.AcceptedOffer?.Status,
                    OfferAmount: d.AcceptedOffer?.OfferAmount))
                .ToList();

            var payments = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.CustomerId == customerId &&
                            p.Status == CustomerPaymentStatuses.Completed)
                .ToListAsync(ct);

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var evaluation = CustomerLoyaltyRules.EvaluateProfileTransition(
                customer,
                customer.Lead,
                existingProfile,
                tiers,
                tiersById,
                candidates,
                payments,
                utcNow);

            bool profileCreated = false;
            bool profileUpdated = false;
            bool shouldSave = manualAuditEntry is not null;

            if (existingProfile is null)
            {
                if (evaluation.ProfileChanged)
                {
                    existingProfile = new CustomerLoyaltyProfile
                    {
                        CustomerId = customerId,
                        CurrentTierConfigId = evaluation.TargetTierConfigId,
                        CompletedPurchasesCount = evaluation.CompletedPurchasesCount,
                        VerifiedTransactionValue = evaluation.VerifiedTransactionValue,
                        QualifiedAt = evaluation.QualifiedAt,
                        LastEvaluatedAt = utcNow,
                        CreatedAt = utcNow
                    };
                    db.CustomerLoyaltyProfiles.Add(existingProfile);
                    profileCreated = true;
                    shouldSave = true;
                }
            }
            else if (evaluation.ProfileChanged || evaluation.ShouldRecordHistory)
            {
                existingProfile.CurrentTierConfigId = evaluation.TargetTierConfigId;
                existingProfile.CompletedPurchasesCount = evaluation.CompletedPurchasesCount;
                existingProfile.VerifiedTransactionValue = evaluation.VerifiedTransactionValue;
                existingProfile.QualifiedAt = evaluation.QualifiedAt;
                existingProfile.LastEvaluatedAt = utcNow;
                if (evaluation.ProfileChanged)
                {
                    existingProfile.UpdatedAt = utcNow;
                    profileUpdated = true;
                }
                shouldSave = true;
            }

            if (evaluation.ShouldRecordHistory)
            {
                db.CustomerLoyaltyHistories.Add(new CustomerLoyaltyHistory
                {
                    CustomerId = customerId,
                    FromTierCode = evaluation.FromTierCode,
                    ToTierCode = evaluation.ToTierCode,
                    CompletedPurchasesCount = evaluation.CompletedPurchasesCount,
                    VerifiedTransactionValue = evaluation.VerifiedTransactionValue,
                    TriggerSource = cleanTriggerSource,
                    TriggerReferenceId = cleanTriggerRef,
                    ChangedAt = utcNow,
                    ChangedByUserId = actorInfo.UserId,
                    Notes = normalizedNotes
                });

                AddAuditEntry(
                    db,
                    actorInfo,
                    new AuditLogEntry(
                        Action: AuditActions.LoyaltyTierChanged,
                        EntityType: AuditEntityTypes.CustomerLoyalty,
                        EntityId: customerId.ToString(CultureInfo.InvariantCulture),
                        EntityDisplayLabel: $"{customer.CustomerCode} ({evaluation.FromTierCode} -> {evaluation.ToTierCode})",
                        Description: $"Customer '{customer.CustomerCode}' loyalty tier changed from '{evaluation.FromTierCode}' to '{evaluation.ToTierCode}' ({cleanTriggerSource}).",
                        OldValues: new Dictionary<string, object?> { ["TierCode"] = evaluation.FromTierCode },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["TierCode"] = evaluation.ToTierCode,
                            ["CompletedPurchasesCount"] = evaluation.CompletedPurchasesCount,
                            ["VerifiedTransactionValue"] = evaluation.VerifiedTransactionValue,
                            ["TriggerSource"] = cleanTriggerSource,
                            ["TriggerReferenceId"] = cleanTriggerRef
                        }));
                shouldSave = true;
            }

            if (manualAuditEntry is not null)
            {
                AddAuditEntry(
                    db,
                    actorInfo,
                    manualAuditEntry with
                    {
                        NewValues = new Dictionary<string, object?>
                        {
                            ["TierCode"] = evaluation.ToTierCode,
                            ["TierChanged"] = evaluation.ShouldRecordHistory,
                            ["CompletedPurchasesCount"] = evaluation.CompletedPurchasesCount,
                            ["VerifiedTransactionValue"] = evaluation.VerifiedTransactionValue
                        }
                    });
            }

            if (shouldSave)
            {
                await db.SaveChangesAsync(ct);
            }

            return new SingleCustomerEvaluationResult(
                CustomerId: customerId,
                ProfileCreated: profileCreated,
                ProfileUpdated: profileUpdated,
                TierChanged: evaluation.ShouldRecordHistory,
                FromTierCode: evaluation.FromTierCode,
                ToTierCode: evaluation.ToTierCode,
                CompletedPurchasesCount: evaluation.CompletedPurchasesCount,
                VerifiedTransactionValue: evaluation.VerifiedTransactionValue,
                EligibilityStatus: evaluation.EligibilityStatus,
                CanRedeemBenefits: evaluation.CanRedeemBenefits);
        }, cancellationToken);
    }

    public Task<BulkLoyaltyRecalculationResult> RecalculateAllCustomersAsync(
        TenantCRMdbContext db,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes = null,
        int? companyId = null,
        bool includeManualBulkAudit = false,
        CancellationToken cancellationToken = default) =>
        ExecuteBulkInternalAsync(
            db,
            triggerSource,
            triggerReferenceId,
            actorUserId,
            notes,
            companyId,
            includeManualBulkAudit,
            renewLeaseAsync: null,
            activeRequestId: null,
            cancellationToken);

    internal static async Task<DateTime> EnsureBulkLeaseFreshAsync(
        Func<CancellationToken, Task<bool>>? renewLeaseAsync,
        TimeProvider timeProvider,
        DateTime lastRenewedUtc,
        long requestId,
        bool forceRenew,
        CancellationToken cancellationToken)
    {
        if (renewLeaseAsync is null)
        {
            return lastRenewedUtc;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!forceRenew && (now - lastRenewedUtc) < TenantLeaseRenewalInterval)
        {
            return lastRenewedUtc;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Keep lease renewal itself immune to request cancellation timing and stop immediately if lost.
        bool renewed = await renewLeaseAsync(CancellationToken.None);
        if (!renewed)
        {
            throw new LoyaltyLeaseLostException(requestId);
        }

        return timeProvider.GetUtcNow().UtcDateTime;
    }

    private async Task<BulkLoyaltyRecalculationResult> ExecuteBulkInternalAsync(
        TenantCRMdbContext db,
        string triggerSource,
        string? triggerReferenceId,
        string? actorUserId,
        string? notes,
        int? companyId,
        bool includeManualBulkAudit,
        Func<CancellationToken, Task<bool>>? renewLeaseAsync,
        long? activeRequestId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(triggerSource);

        var actorInfo = await ResolveActorOrSystemAsync(actorUserId, companyId, cancellationToken);
        var normalizedNotes = CustomerLoyaltyRules.NormalizeNotes(notes);
        var cleanTriggerRef = string.IsNullOrWhiteSpace(triggerReferenceId)
            ? null
            : AuditLogRules.Truncate(triggerReferenceId.Trim(), 100);
        var cleanTriggerSource = AuditLogRules.Truncate(triggerSource.Trim(), 50);

        var allCustomerIds = await db.Customers
            .AsNoTracking()
            .Where(c => c.Lead != null)
            .OrderBy(c => c.CustomerId)
            .Select(c => c.CustomerId)
            .ToListAsync(cancellationToken);

        int evaluatedCount = 0;
        int created = 0;
        int updated = 0;
        int tierChanged = 0;
        int upgraded = 0;
        int downgraded = 0;
        int unchanged = 0;
        long effectiveRequestId = activeRequestId ?? 0;
        var lastLeaseRenewedUtc = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var batchIds in allCustomerIds.Chunk(BulkBatchSize))
        {
            lastLeaseRenewedUtc = await EnsureBulkLeaseFreshAsync(
                renewLeaseAsync,
                _timeProvider,
                lastLeaseRenewedUtc,
                effectiveRequestId,
                forceRenew: true,
                cancellationToken);

            // M1: Reload current LoyaltyTierConfigs per batch so concurrent tier edits are never skipped.
            var tiers = await db.LoyaltyTierConfigs
                .AsNoTracking()
                .OrderBy(t => t.TierRank)
                .ToListAsync(cancellationToken);
            var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);
            var tiersByCode = tiers.ToDictionary(t => t.TierCode, StringComparer.OrdinalIgnoreCase);

            var customers = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                .Where(c => batchIds.Contains(c.CustomerId))
                .OrderBy(c => c.CustomerId)
                .ToListAsync(cancellationToken);

            var batchLeadIds = customers.Select(c => c.LeadId).Distinct().ToList();

            var wonDealRows = await db.SalesOpportunities
                .AsNoTracking()
                .Where(so => batchLeadIds.Contains(so.LeadId) &&
                             so.IsActive &&
                             so.Stage == SalesOpportunityStages.Won &&
                             so.ClosedAt != null)
                .Select(so => new
                {
                    so.SalesOpportunityId,
                    so.LeadId,
                    so.IsActive,
                    so.Stage,
                    so.ClosedAt,
                    so.ClosedAmount,
                    AcceptedOffer = so.Offers
                        .Where(o => o.IsActive && o.Status == OfferStatuses.Accepted)
                        .Select(o => new
                        {
                            o.OfferId,
                            o.IsActive,
                            o.Status,
                            o.OfferAmount
                        })
                        .FirstOrDefault()
                })
                .ToListAsync(cancellationToken);

            var dealsByLeadId = wonDealRows
                .Select(d => new CustomerLoyaltyRules.QualifyingDealCandidate(
                    SalesOpportunityId: d.SalesOpportunityId,
                    LeadId: d.LeadId,
                    OpportunityIsActive: d.IsActive,
                    OpportunityStage: d.Stage,
                    ClosedAt: d.ClosedAt,
                    ClosedAmount: d.ClosedAmount,
                    AcceptedOfferId: d.AcceptedOffer?.OfferId,
                    OfferIsActive: d.AcceptedOffer?.IsActive ?? false,
                    OfferStatus: d.AcceptedOffer?.Status,
                    OfferAmount: d.AcceptedOffer?.OfferAmount))
                .GroupBy(d => d.LeadId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<CustomerLoyaltyRules.QualifyingDealCandidate>)g.ToList());

            var paymentsByCustomerId = (await db.CustomerPayments
                .AsNoTracking()
                .Where(p => batchIds.Contains(p.CustomerId) &&
                            p.Status == CustomerPaymentStatuses.Completed)
                .ToListAsync(cancellationToken))
                .GroupBy(p => p.CustomerId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<CustomerPayment>)g.ToList());

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            foreach (var customer in customers)
            {
                if (customer.Lead is null)
                {
                    continue;
                }

                if (CustomerLoyaltyRules.IsSellerCustomer(customer, customer.Lead) &&
                    customer.LoyaltyProfile is null)
                {
                    continue;
                }

                evaluatedCount++;

                IReadOnlyList<CustomerLoyaltyRules.QualifyingDealCandidate> leadDeals =
                    dealsByLeadId.TryGetValue(customer.LeadId, out var foundDeals)
                        ? foundDeals
                        : Array.Empty<CustomerLoyaltyRules.QualifyingDealCandidate>();
                IReadOnlyList<CustomerPayment> custPayments =
                    paymentsByCustomerId.TryGetValue(customer.CustomerId, out var foundPayments)
                        ? foundPayments
                        : Array.Empty<CustomerPayment>();

                var precheck = CustomerLoyaltyRules.EvaluateProfileTransition(
                    customer,
                    customer.Lead,
                    customer.LoyaltyProfile,
                    tiers,
                    tiersById,
                    leadDeals,
                    custPayments,
                    utcNow);

                if (!precheck.ProfileChanged && !precheck.ShouldRecordHistory)
                {
                    unchanged++;
                    continue;
                }

                // H1-B1: Also renew inside long/contended batches before each customer update
                // whenever elapsed time reaches TenantLeaseRenewalInterval (~1 minute).
                lastLeaseRenewedUtc = await EnsureBulkLeaseFreshAsync(
                    renewLeaseAsync,
                    _timeProvider,
                    lastLeaseRenewedUtc,
                    effectiveRequestId,
                    forceRenew: false,
                    cancellationToken);

                var singleResult = await EvaluateCustomerCoreAsync(
                    db,
                    customer.CustomerId,
                    cleanTriggerSource,
                    cleanTriggerRef,
                    actorInfo,
                    normalizedNotes,
                    manualAuditEntry: null,
                    cancellationToken);

                if (singleResult is null)
                {
                    unchanged++;
                    continue;
                }

                if (singleResult.ProfileCreated)
                {
                    created++;
                }
                else if (singleResult.ProfileUpdated)
                {
                    updated++;
                }

                if (singleResult.TierChanged)
                {
                    tierChanged++;
                    int fromRank = ResolveRankForTierCode(singleResult.FromTierCode, tiersByCode);
                    int toRank = ResolveRankForTierCode(singleResult.ToTierCode, tiersByCode);
                    if (toRank > fromRank)
                    {
                        upgraded++;
                    }
                    else if (toRank < fromRank)
                    {
                        downgraded++;
                    }
                }
                else if (!singleResult.ProfileCreated && !singleResult.ProfileUpdated)
                {
                    unchanged++;
                }
            }
        }

        if (includeManualBulkAudit)
        {
            await ExecuteInTransactionIfRelationalAsync<object?>(db, async ct =>
            {
                // Option A (H1-C): Manual recalculation is on-demand only and does not alter
                // open LoyaltyRecalculationRequests rows.
                AddAuditEntry(
                    db,
                    actorInfo,
                    new AuditLogEntry(
                        Action: AuditActions.LoyaltyBulkRecalculated,
                        EntityType: AuditEntityTypes.CustomerLoyalty,
                        EntityId: "bulk-recalculation",
                        EntityDisplayLabel: "Customer Loyalty Bulk Recalculation",
                        Description: $"Executed company-wide loyalty recalculation: evaluated {evaluatedCount} customer(s), tier changes: {tierChanged}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["EvaluatedCount"] = evaluatedCount,
                            ["ProfilesCreatedCount"] = created,
                            ["ProfilesUpdatedCount"] = updated,
                            ["TierChangedCount"] = tierChanged,
                            ["UpgradedCount"] = upgraded,
                            ["DowngradedCount"] = downgraded,
                            ["UnchangedCount"] = unchanged
                        }));

                await db.SaveChangesAsync(ct);
                return null;
            }, cancellationToken);
        }

        return new BulkLoyaltyRecalculationResult(
            EvaluatedCount: evaluatedCount,
            ProfilesCreatedCount: created,
            ProfilesUpdatedCount: updated,
            TierChangedCount: tierChanged,
            UpgradedCount: upgraded,
            DowngradedCount: downgraded,
            UnchangedCount: unchanged,
            ExecutedAtUtc: CustomerLoyaltyRules.SpecifyUtc(_timeProvider.GetUtcNow().UtcDateTime));
    }

    private async Task<T> ExecuteInTransactionIfRelationalAsync<T>(
        TenantCRMdbContext db,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        bool isRelational = false;
        try
        {
            isRelational = db.Database.IsRelational();
        }
        catch (InvalidOperationException)
        {
            isRelational = false;
        }

        if (!isRelational || db.Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        var (value, errorResult) = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (isolationLevel, ct) => db.Database.BeginTransactionAsync(isolationLevel, ct),
            () => SafeCloseConnectionAsync(db),
            () => db.ChangeTracker.Clear(),
            async (transaction, ct) =>
            {
                var result = await operation(ct);
                await transaction.CommitAsync(ct);
                return (result, (IResult?)null);
            },
            LoyaltyTransactionConfig,
            delayAsync: null,
            cancellationToken);

        if (errorResult is not null)
        {
            throw new InvalidOperationException("Unable to complete customer loyalty evaluation due to a concurrent update.");
        }

        return value!;
    }

    private static async Task SafeCloseConnectionAsync(DbContext db)
    {
        try
        {
            await db.Database.CloseConnectionAsync();
        }
        catch
        {
            // Best-effort connection cleanup between Serializable retries.
        }
    }

    private async Task<AuditActorInfo> ResolveActorOrSystemAsync(
        string? actorUserId,
        int? companyId,
        CancellationToken cancellationToken)
    {
        var trimmedId = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId.Trim();
        if (trimmedId is null)
        {
            return new AuditActorInfo(
                UserId: "system-loyalty",
                DisplayName: "Loyalty Evaluation Service",
                Email: null,
                Role: null);
        }

        var query = _masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == trimmedId);

        if (companyId is > 0)
        {
            query = query.Where(u => u.CompanyId == companyId.Value);
        }

        var userRow = await query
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
        string displayName = AuditLogRules.ResolveActorFallbackName(fullName, email, trimmedId);

        return new AuditActorInfo(
            UserId: AuditLogRules.Truncate(trimmedId, 450),
            DisplayName: displayName,
            Email: email is null ? null : AuditLogRules.Truncate(email, 256),
            Role: null);
    }

    private void AddAuditEntry(
        TenantCRMdbContext db,
        AuditActorInfo actor,
        AuditLogEntry entry)
    {
        var (oldJson, newJson) = AuditLogRules.BuildChangedSnapshots(entry.OldValues, entry.NewValues);

        db.AuditLogs.Add(new AuditLog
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
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        });
    }

    private static int ResolveRankForTierCode(
        string tierCode,
        IReadOnlyDictionary<string, LoyaltyTierConfig> tiersByCode)
    {
        if (tiersByCode.TryGetValue(tierCode, out var tier))
        {
            return tier.TierRank;
        }

        if (string.Equals(tierCode, LoyaltyTierCodes.Standard, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        return -1;
    }

    internal static LoyaltyRecalculationRequestDto ToRequestDto(
        LoyaltyRecalculationRequest request,
        DateTime utcNow) => new()
    {
        LoyaltyRecalculationRequestId = request.LoyaltyRecalculationRequestId,
        Scope = request.Scope,
        CustomerId = request.CustomerId,
        LeadId = request.LeadId,
        Status = request.Status,
        TriggerSource = request.TriggerSource,
        TriggerReferenceId = request.TriggerReferenceId,
        AttemptCount = request.AttemptCount,
        LastError = request.LastError,
        RequestedAt = CustomerLoyaltyRules.SpecifyUtc(request.RequestedAt),
        LastAttemptedAt = CustomerLoyaltyRules.SpecifyUtc(request.LastAttemptedAt),
        CompletedAt = CustomerLoyaltyRules.SpecifyUtc(request.CompletedAt),
        LockedUntilUtc = CustomerLoyaltyRules.SpecifyUtc(request.LockedUntilUtc),
        IsLeaseExpired = string.Equals(request.Status, LoyaltyRecalculationRequestStatuses.Processing, StringComparison.Ordinal) &&
                         request.LockedUntilUtc.HasValue &&
                         request.LockedUntilUtc.Value <= utcNow,
        Notes = request.Notes
    };

    private static LoyaltyRecalculationResponse ToRecalcResponse(BulkLoyaltyRecalculationResult result) => new()
    {
        EvaluatedCount = result.EvaluatedCount,
        ProfilesCreatedCount = result.ProfilesCreatedCount,
        ProfilesUpdatedCount = result.ProfilesUpdatedCount,
        TierChangedCount = result.TierChangedCount,
        UpgradedCount = result.UpgradedCount,
        DowngradedCount = result.DowngradedCount,
        UnchangedCount = result.UnchangedCount,
        ExecutedAtUtc = CustomerLoyaltyRules.SpecifyUtc(result.ExecutedAtUtc)
    };

    internal sealed class EfLoyaltyRecalculationQueueStore : ILoyaltyRecalculationQueueStore
    {
        private readonly TenantCRMdbContext _db;

        public EfLoyaltyRecalculationQueueStore(TenantCRMdbContext db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public async Task<IReadOnlyList<long>> ListClaimableRequestIdsAsync(
            long? specificRequestId,
            DateTime utcNow,
            CancellationToken cancellationToken)
        {
            var query = _db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .Where(r => r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                            r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                            (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                             r.LockedUntilUtc != null &&
                             r.LockedUntilUtc <= utcNow));

            if (specificRequestId.HasValue)
            {
                query = query.Where(r => r.LoyaltyRecalculationRequestId == specificRequestId.Value);
            }

            return await query
                .OrderByDescending(r => r.Scope == LoyaltyRecalculationScopes.TenantAll)
                .ThenBy(r => r.RequestedAt)
                .ThenBy(r => r.LoyaltyRecalculationRequestId)
                .Select(r => r.LoyaltyRecalculationRequestId)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> TryClaimAsync(
            long requestId,
            Guid claimToken,
            DateTime utcNow,
            DateTime lockedUntilUtc,
            CancellationToken cancellationToken)
        {
            try
            {
                int affected = await _db.LoyaltyRecalculationRequests
                    .Where(r => r.LoyaltyRecalculationRequestId == requestId &&
                                (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                                 r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                                 (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                  r.LockedUntilUtc != null &&
                                  r.LockedUntilUtc <= utcNow)))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(r => r.Status, LoyaltyRecalculationRequestStatuses.Processing)
                        .SetProperty(r => r.ClaimToken, claimToken)
                        .SetProperty(r => r.LockedUntilUtc, lockedUntilUtc)
                        .SetProperty(r => r.AttemptCount, r => r.AttemptCount + 1)
                        .SetProperty(r => r.LastAttemptedAt, utcNow)
                        .SetProperty(r => r.LastError, (string?)null),
                        cancellationToken);

                return affected == 1;
            }
            catch (Exception ex) when (IsSingleProcessingTenantAllConflict(ex))
            {
                // H1-B2: Database filtered unique index UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll
                // enforces at most one active Processing TenantAll row atomically. Leave this second
                // TenantAll row Pending/claimable so another worker can pick it up once the active one finishes.
                return false;
            }
        }

        public async Task<bool> TryRenewLeaseAsync(
            long requestId,
            Guid claimToken,
            DateTime newLockedUntilUtc,
            CancellationToken cancellationToken)
        {
            int affected = await _db.LoyaltyRecalculationRequests
                .Where(r => r.LoyaltyRecalculationRequestId == requestId &&
                            r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                            r.ClaimToken == claimToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.LockedUntilUtc, newLockedUntilUtc),
                    cancellationToken);

            return affected == 1;
        }

        public Task<LoyaltyRecalculationRequestSnapshot?> GetSnapshotNoTrackingAsync(
            long requestId,
            CancellationToken cancellationToken) =>
            _db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .Where(r => r.LoyaltyRecalculationRequestId == requestId)
                .Select(r => new LoyaltyRecalculationRequestSnapshot(
                    r.LoyaltyRecalculationRequestId,
                    r.Scope,
                    r.CustomerId,
                    r.LeadId,
                    r.DedupKey,
                    r.TriggerSource,
                    r.TriggerReferenceId,
                    r.RequestedByUserId,
                    r.Notes,
                    r.RequestedAt))
                .FirstOrDefaultAsync(cancellationToken);

        public Task<string?> GetStatusNoTrackingAsync(
            long requestId,
            CancellationToken cancellationToken) =>
            _db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .Where(r => r.LoyaltyRecalculationRequestId == requestId)
                .Select(r => (string?)r.Status)
                .FirstOrDefaultAsync(cancellationToken);

        public async Task<bool> TryCompleteAsync(
            long requestId,
            Guid claimToken,
            DateTime completedAtUtc,
            CancellationToken cancellationToken)
        {
            int affected = await _db.LoyaltyRecalculationRequests
                .Where(r => r.LoyaltyRecalculationRequestId == requestId &&
                            r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                            r.ClaimToken == claimToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.Status, LoyaltyRecalculationRequestStatuses.Completed)
                    .SetProperty(r => r.ClaimToken, (Guid?)null)
                    .SetProperty(r => r.LockedUntilUtc, (DateTime?)null)
                    .SetProperty(r => r.CompletedAt, completedAtUtc)
                    .SetProperty(r => r.LastError, (string?)null),
                    cancellationToken);

            return affected == 1;
        }

        public async Task<FailTransitionOutcome> TryFailAsync(
            long requestId,
            string dedupKey,
            Guid claimToken,
            DateTime failedAtUtc,
            string sanitizedError,
            CancellationToken cancellationToken)
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    int affected = await _db.LoyaltyRecalculationRequests
                        .Where(r => r.LoyaltyRecalculationRequestId == requestId &&
                                    r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                    r.ClaimToken == claimToken)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(r => r.Status, LoyaltyRecalculationRequestStatuses.Failed)
                            .SetProperty(r => r.ClaimToken, (Guid?)null)
                            .SetProperty(r => r.LockedUntilUtc, (DateTime?)null)
                            .SetProperty(r => r.CompletedAt, (DateTime?)null)
                            .SetProperty(r => r.LastAttemptedAt, failedAtUtc)
                            .SetProperty(r => r.LastError, sanitizedError),
                            cancellationToken);

                    return affected == 1
                        ? FailTransitionOutcome.MarkedFailed
                        : FailTransitionOutcome.NotMatched;
                }
                catch (Exception ex) when (IsLoyaltyUniqueConstraintConflict(ex))
                {
                    // Another Pending/Failed row with the same DedupKey may exist because it arrived
                    // while this request was Processing. Mark this failed attempt Superseded (CompletedAt = NULL)
                    // only if another open row actually exists; otherwise retry Processing -> Failed once.
                    bool newerOpenExists = await _db.LoyaltyRecalculationRequests
                        .AsNoTracking()
                        .AnyAsync(r => r.LoyaltyRecalculationRequestId != requestId &&
                                       r.DedupKey == dedupKey &&
                                       (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                                        r.Status == LoyaltyRecalculationRequestStatuses.Failed),
                            cancellationToken);

                    if (newerOpenExists)
                    {
                        int superseded = await _db.LoyaltyRecalculationRequests
                            .Where(r => r.LoyaltyRecalculationRequestId == requestId &&
                                        r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                        r.ClaimToken == claimToken)
                            .ExecuteUpdateAsync(setters => setters
                                .SetProperty(r => r.Status, LoyaltyRecalculationRequestStatuses.Superseded)
                                .SetProperty(r => r.ClaimToken, (Guid?)null)
                                .SetProperty(r => r.LockedUntilUtc, (DateTime?)null)
                                .SetProperty(r => r.CompletedAt, (DateTime?)null)
                                .SetProperty(r => r.LastAttemptedAt, failedAtUtc)
                                .SetProperty(r => r.LastError, sanitizedError),
                                cancellationToken);

                        return superseded == 1
                            ? FailTransitionOutcome.MarkedSuperseded
                            : FailTransitionOutcome.NotMatched;
                    }

                    if (attempt == 1)
                    {
                        continue;
                    }
                }
            }

            return FailTransitionOutcome.NotMatched;
        }

        public Task<int> CountRemainingOpenAsync(DateTime utcNow, CancellationToken cancellationToken) =>
            _db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                                 r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                                 (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                  r.LockedUntilUtc != null &&
                                  r.LockedUntilUtc <= utcNow),
                    cancellationToken);

        public async Task<IReadOnlyList<LoyaltyRecalculationRequest>> LoadRequestsByIdsNoTrackingAsync(
            IReadOnlyCollection<long> requestIds,
            CancellationToken cancellationToken) =>
            await _db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .Where(r => requestIds.Contains(r.LoyaltyRecalculationRequestId))
                .OrderByDescending(r => r.Scope == LoyaltyRecalculationScopes.TenantAll)
                .ThenBy(r => r.RequestedAt)
                .ThenBy(r => r.LoyaltyRecalculationRequestId)
                .ToListAsync(cancellationToken);
    }
}
