using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstate.api.Contracts;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

/// <summary>
/// Unit tests for durable loyalty outbox orchestration, atomic claiming, ClaimToken fencing,
/// lease renewal, Superseded failure semantics, RowVersion retry predicates, and production
/// ExecuteTierUpdatePostCommitAsync paths.
///
/// NOTE ON TEST BOUNDARIES (T-1):
/// - Tests using <see cref="InMemoryFencedQueueStore"/> test production orchestration
///   (<see cref="CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync"/>,
///   <see cref="CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync"/>,
///   <see cref="CustomerLoyaltyEvaluationService.ExecuteTierUpdatePostCommitAsync"/>) and rules,
///   NOT EF Core ExecuteUpdateAsync SQL translation or SQL Server locking.
/// - Actual SQL Server concurrency, filtered unique index 2601 collisions, RowVersion updates,
///   and ExecuteUpdateAsync transitions are covered in RealEstate.IntegrationTests
///   (CustomerLoyaltyOutboxIntegrationTests) against an isolated test SQL instance.
/// </summary>
public sealed class CustomerLoyaltyOutboxConcurrencyTests
{
    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTime utcNow)
        {
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class FakeDbTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public void Commit() { }
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public void Rollback() { }
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NonConnectingTenantDbFactory : ITenantDbContextFactory
    {
        private readonly DbContextOptions<TenantCRMdbContext> _options =
            new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=UnitTest_NoConnect;Trusted_Connection=True;")
                .Options;

        public Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantCRMdbContext(_options));
    }

    /// <summary>
    /// Thread-safe test double mirroring <see cref="ILoyaltyRecalculationQueueStore"/> semantics
    /// (fenced ClaimToken, lease expiry, lease renewal, Superseded failure transition) purely in memory.
    /// Does NOT prove SQL Server ExecuteUpdateAsync translation or physical locking.
    /// </summary>
    private sealed class InMemoryFencedQueueStore : ILoyaltyRecalculationQueueStore
    {
        private readonly object _gate = new();
        private readonly List<LoyaltyRecalculationRequest> _rows = new();
        private long _nextId = 1;

        public bool ForceNextTryCompleteReturnsFalse { get; set; }
        public bool ForceNextTryFailThrowsPersistenceError { get; set; }
        public Action<long>? OnTryFailCollisionBeforeRecheck { get; set; }
        public int RenewLeaseCallCount { get; private set; }

        public LoyaltyRecalculationRequest Enqueue(
            string scope,
            int? customerId,
            int? leadId,
            string triggerSource,
            string? triggerRef,
            DateTime utcNow,
            string? notes = null)
        {
            lock (_gate)
            {
                var dedupKey = CustomerLoyaltyRules.BuildDedupKey(scope, customerId, leadId);
                var existingOpen = _rows.FirstOrDefault(r =>
                    r.DedupKey == dedupKey &&
                    (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                     r.Status == LoyaltyRecalculationRequestStatuses.Failed));

                var (request, isNew) = CustomerLoyaltyRules.ApplyEnqueuedRequest(
                    existingOpen,
                    scope,
                    customerId,
                    leadId,
                    triggerSource,
                    triggerRef,
                    actorUserId: "user-1",
                    notes: notes,
                    utcNow);

                if (isNew)
                {
                    request.LoyaltyRecalculationRequestId = _nextId++;
                    _rows.Add(request);
                }

                return Clone(request);
            }
        }

        public LoyaltyRecalculationRequest? GetRaw(long id)
        {
            lock (_gate)
            {
                var found = _rows.FirstOrDefault(r => r.LoyaltyRecalculationRequestId == id);
                return found is null ? null : Clone(found);
            }
        }

        public IReadOnlyList<LoyaltyRecalculationRequest> GetAllByDedupKey(string dedupKey)
        {
            lock (_gate)
            {
                return _rows.Where(r => r.DedupKey == dedupKey).Select(Clone).ToList();
            }
        }

        public Task<IReadOnlyList<long>> ListClaimableRequestIdsAsync(
            long? specificRequestId,
            DateTime utcNow,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<long> ids = _rows
                    .Where(r => (!specificRequestId.HasValue || r.LoyaltyRecalculationRequestId == specificRequestId.Value) &&
                                (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                                 r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                                 (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                  r.LockedUntilUtc.HasValue &&
                                  r.LockedUntilUtc.Value <= utcNow)))
                    .OrderByDescending(r => r.Scope == LoyaltyRecalculationScopes.TenantAll)
                    .ThenBy(r => r.RequestedAt)
                    .ThenBy(r => r.LoyaltyRecalculationRequestId)
                    .Select(r => r.LoyaltyRecalculationRequestId)
                    .ToList();
                return Task.FromResult(ids);
            }
        }

        public Task<bool> TryClaimAsync(
            long requestId,
            Guid claimToken,
            DateTime utcNow,
            DateTime lockedUntilUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var row = _rows.FirstOrDefault(r =>
                    r.LoyaltyRecalculationRequestId == requestId &&
                    (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                     r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                     (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                      r.LockedUntilUtc.HasValue &&
                      r.LockedUntilUtc.Value <= utcNow)));

                if (row is null)
                {
                    return Task.FromResult(false);
                }

                // Mirror UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll: at most one
                // TenantAll row may be Processing concurrently (excluding self-reclaim when expired).
                if (string.Equals(row.Scope, LoyaltyRecalculationScopes.TenantAll, StringComparison.Ordinal) &&
                    _rows.Any(other =>
                        other.LoyaltyRecalculationRequestId != row.LoyaltyRecalculationRequestId &&
                        string.Equals(other.Scope, LoyaltyRecalculationScopes.TenantAll, StringComparison.Ordinal) &&
                        string.Equals(other.Status, LoyaltyRecalculationRequestStatuses.Processing, StringComparison.Ordinal)))
                {
                    return Task.FromResult(false);
                }

                row.Status = LoyaltyRecalculationRequestStatuses.Processing;
                row.ClaimToken = claimToken;
                row.LockedUntilUtc = lockedUntilUtc;
                row.AttemptCount++;
                row.LastAttemptedAt = utcNow;
                row.LastError = null;
                return Task.FromResult(true);
            }
        }

        public Task<bool> TryRenewLeaseAsync(
            long requestId,
            Guid claimToken,
            DateTime newLockedUntilUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                RenewLeaseCallCount++;
                var row = _rows.FirstOrDefault(r =>
                    r.LoyaltyRecalculationRequestId == requestId &&
                    r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                    r.ClaimToken == claimToken);

                if (row is null)
                {
                    return Task.FromResult(false);
                }

                row.LockedUntilUtc = newLockedUntilUtc;
                return Task.FromResult(true);
            }
        }

        public Task<LoyaltyRecalculationRequestSnapshot?> GetSnapshotNoTrackingAsync(
            long requestId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var row = _rows.FirstOrDefault(r => r.LoyaltyRecalculationRequestId == requestId);
                return Task.FromResult(row is null
                    ? null
                    : new LoyaltyRecalculationRequestSnapshot(
                        row.LoyaltyRecalculationRequestId,
                        row.Scope,
                        row.CustomerId,
                        row.LeadId,
                        row.DedupKey,
                        row.TriggerSource,
                        row.TriggerReferenceId,
                        row.RequestedByUserId,
                        row.Notes,
                        row.RequestedAt));
            }
        }

        public Task<string?> GetStatusNoTrackingAsync(long requestId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_rows.FirstOrDefault(r => r.LoyaltyRecalculationRequestId == requestId)?.Status);
            }
        }

        public Task<bool> TryCompleteAsync(
            long requestId,
            Guid claimToken,
            DateTime completedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (ForceNextTryCompleteReturnsFalse)
                {
                    ForceNextTryCompleteReturnsFalse = false;
                    return Task.FromResult(false);
                }

                var row = _rows.FirstOrDefault(r =>
                    r.LoyaltyRecalculationRequestId == requestId &&
                    r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                    r.ClaimToken == claimToken);

                if (row is null)
                {
                    return Task.FromResult(false);
                }

                row.Status = LoyaltyRecalculationRequestStatuses.Completed;
                row.ClaimToken = null;
                row.LockedUntilUtc = null;
                row.CompletedAt = completedAtUtc;
                row.LastError = null;
                return Task.FromResult(true);
            }
        }

        public Task<FailTransitionOutcome> TryFailAsync(
            long requestId,
            string dedupKey,
            Guid claimToken,
            DateTime failedAtUtc,
            string sanitizedError,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (ForceNextTryFailThrowsPersistenceError)
                {
                    ForceNextTryFailThrowsPersistenceError = false;
                    throw new InvalidOperationException("Simulated secondary queue persistence error");
                }

                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    var row = _rows.FirstOrDefault(r =>
                        r.LoyaltyRecalculationRequestId == requestId &&
                        r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                        r.ClaimToken == claimToken);

                    if (row is null)
                    {
                        return Task.FromResult(FailTransitionOutcome.NotMatched);
                    }

                    bool hasOpenCollision = _rows.Any(r =>
                        r.LoyaltyRecalculationRequestId != requestId &&
                        r.DedupKey == dedupKey &&
                        (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                         r.Status == LoyaltyRecalculationRequestStatuses.Failed));

                    if (!hasOpenCollision)
                    {
                        row.Status = LoyaltyRecalculationRequestStatuses.Failed;
                        row.ClaimToken = null;
                        row.LockedUntilUtc = null;
                        row.CompletedAt = null;
                        row.LastAttemptedAt = failedAtUtc;
                        row.LastError = sanitizedError;
                        return Task.FromResult(FailTransitionOutcome.MarkedFailed);
                    }

                    // Mirror race where competing open row disappears right between 2601 exception and recheck
                    if (attempt == 1 && OnTryFailCollisionBeforeRecheck is not null)
                    {
                        var hook = OnTryFailCollisionBeforeRecheck;
                        OnTryFailCollisionBeforeRecheck = null;
                        hook(requestId);
                    }

                    bool stillHasOpenCollision = _rows.Any(r =>
                        r.LoyaltyRecalculationRequestId != requestId &&
                        r.DedupKey == dedupKey &&
                        (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                         r.Status == LoyaltyRecalculationRequestStatuses.Failed));

                    if (stillHasOpenCollision)
                    {
                        row.Status = LoyaltyRecalculationRequestStatuses.Superseded;
                        row.ClaimToken = null;
                        row.LockedUntilUtc = null;
                        row.CompletedAt = null;
                        row.LastAttemptedAt = failedAtUtc;
                        row.LastError = sanitizedError;
                        return Task.FromResult(FailTransitionOutcome.MarkedSuperseded);
                    }

                    if (attempt == 1)
                    {
                        continue;
                    }
                }

                return Task.FromResult(FailTransitionOutcome.NotMatched);
            }
        }

        public Task<int> CountRemainingOpenAsync(DateTime utcNow, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                int count = _rows.Count(r =>
                    r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                    r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                    (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                     r.LockedUntilUtc.HasValue &&
                     r.LockedUntilUtc.Value <= utcNow));
                return Task.FromResult(count);
            }
        }

        public Task<IReadOnlyList<LoyaltyRecalculationRequest>> LoadRequestsByIdsNoTrackingAsync(
            IReadOnlyCollection<long> requestIds,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<LoyaltyRecalculationRequest> items = _rows
                    .Where(r => requestIds.Contains(r.LoyaltyRecalculationRequestId))
                    .OrderByDescending(r => r.Scope == LoyaltyRecalculationScopes.TenantAll)
                    .ThenBy(r => r.RequestedAt)
                    .ThenBy(r => r.LoyaltyRecalculationRequestId)
                    .Select(Clone)
                    .ToList();
                return Task.FromResult(items);
            }
        }

        public void ForceMarkClaimedOutOfBand(long requestId, Guid newClaimToken, DateTime utcNow)
        {
            lock (_gate)
            {
                var row = _rows.Single(r => r.LoyaltyRecalculationRequestId == requestId);
                row.Status = LoyaltyRecalculationRequestStatuses.Processing;
                row.ClaimToken = newClaimToken;
                row.LockedUntilUtc = utcNow.AddMinutes(5);
            }
        }

        private static LoyaltyRecalculationRequest Clone(LoyaltyRecalculationRequest r) => new()
        {
            LoyaltyRecalculationRequestId = r.LoyaltyRecalculationRequestId,
            Scope = r.Scope,
            CustomerId = r.CustomerId,
            LeadId = r.LeadId,
            DedupKey = r.DedupKey,
            Status = r.Status,
            TriggerSource = r.TriggerSource,
            TriggerReferenceId = r.TriggerReferenceId,
            RequestedByUserId = r.RequestedByUserId,
            Notes = r.Notes,
            AttemptCount = r.AttemptCount,
            LastError = r.LastError,
            ClaimToken = r.ClaimToken,
            LockedUntilUtc = r.LockedUntilUtc,
            RequestedAt = r.RequestedAt,
            LastAttemptedAt = r.LastAttemptedAt,
            CompletedAt = r.CompletedAt
        };
    }

    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    // =====================================================================
    // A. InMemoryFencedQueueStore Protocol & Orchestration Tests
    // =====================================================================

    [Fact]
    public async Task Test1_FakeStore_ProcessingRequest_AllowsNewPendingRequestWithSameDedupKey()
    {
        var store = new InMemoryFencedQueueStore();
        var req1 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 42, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-1", T0);

        var claim1 = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req1.LoyaltyRecalculationRequestId, claim1, T0, T0.AddMinutes(2), CancellationToken.None));

        var req2 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 42, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-2", T0.AddSeconds(5));
        Assert.NotEqual(req1.LoyaltyRecalculationRequestId, req2.LoyaltyRecalculationRequestId);

        var rows = store.GetAllByDedupKey("Customer:42");
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.LoyaltyRecalculationRequestId == req1.LoyaltyRecalculationRequestId && r.Status == LoyaltyRecalculationRequestStatuses.Processing);
        Assert.Contains(rows, r => r.LoyaltyRecalculationRequestId == req2.LoyaltyRecalculationRequestId && r.Status == LoyaltyRecalculationRequestStatuses.Pending);
    }

    [Fact]
    public async Task Test2_FakeStore_ConcurrentClaimAttempts_ResultInExactlyOneSuccessfulClaim()
    {
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 15, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-15", T0);

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => store.TryClaimAsync(req.LoyaltyRecalculationRequestId, Guid.NewGuid(), T0, T0.AddMinutes(2), CancellationToken.None))));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(7, results.Count(r => !r));
        var stored = store.GetRaw(req.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Processing, stored.Status);
        Assert.Equal(1, stored.AttemptCount);
    }

    [Fact]
    public async Task Test3_FakeStore_ExpiredLease_CanBeReclaimedWithNewClaimToken_WhileActiveLeaseIsRejected()
    {
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 20, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-20", T0);

        var token1 = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, token1, T0, T0.AddMinutes(2), CancellationToken.None));

        Assert.False(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, Guid.NewGuid(), T0.AddMinutes(1), T0.AddMinutes(3), CancellationToken.None));

        var token2 = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, token2, T0.AddMinutes(2).AddSeconds(1), T0.AddMinutes(4), CancellationToken.None));

        var current = store.GetRaw(req.LoyaltyRecalculationRequestId)!;
        Assert.Equal(token2, current.ClaimToken);
        Assert.Equal(2, current.AttemptCount);
    }

    [Fact]
    public async Task Test4_FakeStore_OldClaimToken_CannotCompleteRequestAfterNewerClaim()
    {
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 21, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-21", T0);

        var oldToken = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, oldToken, T0, T0.AddMinutes(2), CancellationToken.None));

        var newToken = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, newToken, T0.AddMinutes(3), T0.AddMinutes(5), CancellationToken.None));

        Assert.False(await store.TryCompleteAsync(req.LoyaltyRecalculationRequestId, oldToken, T0.AddMinutes(3), CancellationToken.None));
        var stillNew = store.GetRaw(req.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Processing, stillNew.Status);
        Assert.Equal(newToken, stillNew.ClaimToken);

        Assert.True(await store.TryCompleteAsync(req.LoyaltyRecalculationRequestId, newToken, T0.AddMinutes(3), CancellationToken.None));
    }

    [Fact]
    public async Task Test5_FakeStore_OldClaimToken_CannotFailOrSupersedeNewerClaim()
    {
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 22, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-22", T0, "Original notes");

        var oldToken = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, oldToken, T0, T0.AddMinutes(2), CancellationToken.None));

        var newToken = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, newToken, T0.AddMinutes(3), T0.AddMinutes(5), CancellationToken.None));

        // Even with a newer Pending row present, stale oldToken must NOT fail or supersede the new claim
        store.Enqueue(LoyaltyRecalculationScopes.Customer, 22, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-22R", T0.AddMinutes(3).AddSeconds(5));
        var failOutcome = await store.TryFailAsync(req.LoyaltyRecalculationRequestId, "Customer:22", oldToken, T0.AddMinutes(3).AddSeconds(10), "Old worker error", CancellationToken.None);
        Assert.Equal(FailTransitionOutcome.NotMatched, failOutcome);

        var current = store.GetRaw(req.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Processing, current.Status);
        Assert.Equal(newToken, current.ClaimToken);
        Assert.Null(current.LastError);
        Assert.Equal("Original notes", current.Notes);
    }

    [Fact]
    public async Task Test6_ProductionOrchestrator_NewRefundPendingRequest_RemainsPendingWhileOlderPaymentCompletes()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var payReq = store.Enqueue(LoyaltyRecalculationScopes.Customer, 30, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-30", T0);
        long? refundReqId = null;

        var outcome = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            payReq.LoyaltyRecalculationRequestId,
            "agent-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) =>
            {
                time.Advance(TimeSpan.FromSeconds(10));
                refundReqId = store.Enqueue(LoyaltyRecalculationScopes.Customer, 30, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-30-REFUND", time.GetUtcNow().UtcDateTime)
                    .LoyaltyRecalculationRequestId;
                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(30, true, false, true, "Standard", "Silver", 1, 10_000_000m, "Eligible", true));
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Equal(ClaimedProcessingOutcome.Completed, outcome);
        Assert.NotNull(refundReqId);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(payReq.LoyaltyRecalculationRequestId)!.Status);
        var refundRow = store.GetRaw(refundReqId!.Value)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, refundRow.Status);
        Assert.Equal(LoyaltyTriggerSources.PaymentRefunded, refundRow.TriggerSource);
    }

    // =====================================================================
    // B. C1-A Regression Tests: TenantAll Must Never Auto-Complete Customer/Lead Requests
    // =====================================================================

    [Fact]
    public async Task Test7_C1A_TenantAll_LeavesPreStartDuringAndPostBulkCustomerRequestsOpen_AndSubsequentRetryCompletesThem()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();

        // 1. Pre-bulk customer request (simulates business tx that stamped RequestedAt before bulk start & committed concurrently)
        var preStartCustomerReq = store.Enqueue(LoyaltyRecalculationScopes.Customer, 55, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-55R", T0.AddSeconds(-5));
        var tenantReq1 = store.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        long? duringBulkCustomerReqId = null;
        long? newerTenantReqId = null;

        var outcome = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            tenantReq1.LoyaltyRecalculationRequestId,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) => Task.FromResult<SingleCustomerEvaluationResult?>(null),
            (_, _, _, _) =>
            {
                time.Advance(TimeSpan.FromSeconds(5));
                duringBulkCustomerReqId = store.Enqueue(LoyaltyRecalculationScopes.Customer, 56, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-56", time.GetUtcNow().UtcDateTime)
                    .LoyaltyRecalculationRequestId;
                newerTenantReqId = store.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Platinum", time.GetUtcNow().UtcDateTime)
                    .LoyaltyRecalculationRequestId;
                return Task.FromResult(new BulkLoyaltyRecalculationResult(10, 1, 1, 1, 1, 0, 8, time.GetUtcNow().UtcDateTime));
            },
            CancellationToken.None);

        time.Advance(TimeSpan.FromSeconds(2));
        var postBulkCustomerReq = store.Enqueue(LoyaltyRecalculationScopes.Customer, 57, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-57", time.GetUtcNow().UtcDateTime);

        Assert.Equal(ClaimedProcessingOutcome.Completed, outcome);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(tenantReq1.LoyaltyRecalculationRequestId)!.Status);

        // C1-A: All individual customer requests & newer TenantAll MUST remain Pending (never auto-completed)
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, store.GetRaw(preStartCustomerReq.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, store.GetRaw(duringBulkCustomerReqId!.Value)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, store.GetRaw(postBulkCustomerReq.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, store.GetRaw(newerTenantReqId!.Value)!.Status);

        // Normal subsequent queue retry processes and completes all of them cleanly
        var evaluatedCustomers = new List<int>();
        var retryResult = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: null,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (custId, _, _, _) =>
            {
                evaluatedCustomers.Add(custId);
                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(custId, false, false, false, "Standard", "Standard", 0, 0m, "Eligible", true));
            },
            (_, _, _, _) => Task.FromResult(new BulkLoyaltyRecalculationResult(10, 0, 0, 0, 0, 0, 10, time.GetUtcNow().UtcDateTime)),
            CancellationToken.None);

        Assert.Equal(4, retryResult.ProcessedCount);
        Assert.Equal(4, retryResult.SucceededCount);
        Assert.Equal(0, retryResult.FailedCount);
        Assert.Equal(0, retryResult.RemainingOpenCount);
        Assert.Equal([55, 56, 57], evaluatedCustomers);
    }

    // =====================================================================
    // C. C2 Tests: Orchestrator Independence From DbContext ChangeTracker
    // =====================================================================

    [Fact]
    public async Task Test8_C2_CompletionPersistsEvenAfterEvaluationTriggersChangeTrackerClear()
    {
        using var db = new TenantCRMdbContext(
            new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=NoConnect_Test8;Trusted_Connection=True;")
                .Options);

        var sentinel = new LoyaltyTierConfig { LoyaltyTierConfigId = 99, TierCode = "Silver", TierName = "Silver", TierRank = 1 };
        db.Attach(sentinel);
        Assert.NotEmpty(db.ChangeTracker.Entries());

        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 40, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-40", T0);

        var outcome = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            req.LoyaltyRecalculationRequestId,
            "agent-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) =>
            {
                db.ChangeTracker.Clear();
                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(40, false, false, false, "Silver", "Silver", 1, 10_000_000m, "Eligible", true));
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(ClaimedProcessingOutcome.Completed, outcome);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(req.LoyaltyRecalculationRequestId)!.Status);
    }

    [Fact]
    public async Task Test9_C2_FailedBatchItemWithChangeTrackerClear_DoesNotDetachSubsequentRequests()
    {
        using var db = new TenantCRMdbContext(
            new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=NoConnect_Test9;Trusted_Connection=True;")
                .Options);

        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req1 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 1, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-1", T0);
        var req2 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 2, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-2", T0.AddSeconds(1));
        var req3 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 3, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-3", T0.AddSeconds(2));

        var response = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: null,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (customerId, _, _, _) =>
            {
                if (customerId == 1)
                {
                    db.ChangeTracker.Clear();
                    throw new InvalidOperationException("Transient item #1 failure");
                }

                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(customerId, true, false, true, "Standard", "Silver", 1, 10_000_000m, "Eligible", true));
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Equal(3, response.ProcessedCount);
        Assert.Equal(2, response.SucceededCount);
        Assert.Equal(1, response.FailedCount);
        Assert.Equal(0, response.SupersededCount);
        Assert.Equal(1, response.RemainingOpenCount);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Failed, store.GetRaw(req1.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(req2.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(req3.LoyaltyRecalculationRequestId)!.Status);
    }

    // =====================================================================
    // D. H1-A & H2 Tests: Unique-Index + Narrow RowVersion Concurrency Retries
    // =====================================================================

    [Fact]
    public async Task Test10_H2_AllBusinessTransactionConfigs_RetryOutboxUniqueIndexCollisionsCleanly()
    {
        var configs = new (string Name, SerializableTransactionOptions Config)[]
        {
            ("CustomerPaymentEndpoints", CustomerPaymentEndpoints.SerializableTransactionConfig),
            ("OfferEndpoints", OfferEndpoints.SerializableTransactionConfig),
            ("SalesOpportunityEndpoints", SalesOpportunityEndpoints.SerializableTransactionConfig),
            ("LeadEndpoints", LeadEndpoints.SerializableTransactionConfig),
            ("CustomerLoyaltyEndpoints", CustomerLoyaltyEndpoints.SerializableTransactionConfig)
        };

        foreach (var (name, config) in configs)
        {
            Assert.NotNull(config.CustomTransientConflictPredicate);
            var uniqueViolation = new DbUpdateException(
                "Duplicate outbox key",
                new Exception($"Cannot insert duplicate key row in object 'dbo.LoyaltyRecalculationRequests' with unique index 'UX_LoyaltyRecalculationRequests_ActiveDedupKey' for {name}."));

            Assert.True(config.CustomTransientConflictPredicate!(uniqueViolation), $"{name} should retry UX_LoyaltyRecalculationRequests_ActiveDedupKey collisions.");

            int attempts = 0;
            var result = await SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbTransaction()),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    attempts++;
                    if (attempts == 1)
                    {
                        throw uniqueViolation;
                    }
                    return Task.FromResult(Microsoft.AspNetCore.Http.Results.Ok(new { retried = true }));
                },
                config with { RetryDelayStepMs = 0 },
                delayAsync: null,
                CancellationToken.None);

            Assert.Equal(2, attempts);
            Assert.NotNull(result);
        }
    }

    [Fact]
    public void H1A_RowVersionConcurrencyRetry_OnlyMatchesLoyaltyRecalculationRequestEntries()
    {
        using var db = new TenantCRMdbContext(
            new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=NoConnect_H1A;Trusted_Connection=True;")
                .Options);

#pragma warning disable EF1001
        IUpdateEntry outboxEntry = db.Entry(new LoyaltyRecalculationRequest
        {
            LoyaltyRecalculationRequestId = 1,
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = 10,
            DedupKey = "Customer:10",
            TriggerSource = LoyaltyTriggerSources.PaymentCompleted
        }).GetInfrastructure();

        IUpdateEntry unrelatedLeadEntry = db.Entry(new Lead
        {
            LeadId = 5,
            LeadCode = "LD-5",
            FirstName = "Test",
            LastName = "Lead",
            LeadType = LeadTypes.Buyer,
            Status = LeadStatuses.Qualified
        }).GetInfrastructure();
#pragma warning restore EF1001

        var outboxConcurrencyEx = new DbUpdateConcurrencyException(
            "Outbox row version mismatch",
            [outboxEntry]);
        var unrelatedConcurrencyEx = new DbUpdateConcurrencyException(
            "Lead row version mismatch",
            [unrelatedLeadEntry]);
        var mixedConcurrencyEx = new DbUpdateConcurrencyException(
            "Mixed entries",
            [outboxEntry, unrelatedLeadEntry]);
        var emptyEntriesEx = new DbUpdateConcurrencyException("Empty entries", Array.Empty<IUpdateEntry>());

        Assert.True(CustomerLoyaltyEvaluationService.IsLoyaltyRequestConcurrencyConflict(outboxConcurrencyEx));
        Assert.False(CustomerLoyaltyEvaluationService.IsLoyaltyRequestConcurrencyConflict(unrelatedConcurrencyEx));
        Assert.False(CustomerLoyaltyEvaluationService.IsLoyaltyRequestConcurrencyConflict(mixedConcurrencyEx));
        Assert.False(CustomerLoyaltyEvaluationService.IsLoyaltyRequestConcurrencyConflict(emptyEntriesEx));

        Assert.True(CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig.CustomTransientConflictPredicate!(outboxConcurrencyEx));
        Assert.False(CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig.CustomTransientConflictPredicate!(unrelatedConcurrencyEx));

        // Verify WithLoyaltyOutboxRetry preserves pre-existing custom predicates
        var composed = CustomerLoyaltyEvaluationService.WithLoyaltyOutboxRetry(new SerializableTransactionOptions
        {
            CustomTransientConflictPredicate = ex => ex is InvalidOperationException
        });
        Assert.True(composed.CustomTransientConflictPredicate!(new InvalidOperationException("prior predicate")));
        Assert.True(composed.CustomTransientConflictPredicate!(outboxConcurrencyEx));
        Assert.False(composed.CustomTransientConflictPredicate!(unrelatedConcurrencyEx));
    }

    // =====================================================================
    // E. C1-B Tests: Failed Evaluations Are Failed or Superseded, Never Completed
    // =====================================================================

    [Fact]
    public async Task Test11_C1B_FailedEvaluation_MarksFailedOrSupersededWithNullCompletedAt_NeverCompleted()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req1 = store.Enqueue(
            LoyaltyRecalculationScopes.Customer,
            60,
            null,
            LoyaltyTriggerSources.PaymentCompleted,
            "PAY-60",
            T0,
            notes: "Initial payment recalculation note");

        // Case 1: Failure with no newer request -> Failed, CompletedAt = NULL, Notes preserved
        var outcome1 = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            req1.LoyaltyRecalculationRequestId,
            "agent-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) => throw new TimeoutException("SQL Server connection timeout during evaluation"),
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Equal(ClaimedProcessingOutcome.Failed, outcome1);
        var failedRow = store.GetRaw(req1.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Failed, failedRow.Status);
        Assert.Null(failedRow.ClaimToken);
        Assert.Null(failedRow.LockedUntilUtc);
        Assert.Null(failedRow.CompletedAt);
        Assert.Equal("Initial payment recalculation note", failedRow.Notes);
        Assert.Contains("TimeoutException", failedRow.LastError);

        // Case 2: Reclaim req1; newer Pending req2 arrives during Processing; evaluation fails -> req1 marked Superseded (CompletedAt = NULL, Notes preserved), never Completed
        long? req2Id = null;
        var retryOutcome = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: req1.LoyaltyRecalculationRequestId,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) =>
            {
                req2Id = store.Enqueue(LoyaltyRecalculationScopes.Customer, 60, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-60-REF", T0.AddMinutes(1))
                    .LoyaltyRecalculationRequestId;
                throw new TimeoutException("Timeout while newer request is Pending");
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.NotNull(req2Id);
        Assert.Equal(1, retryOutcome.ProcessedCount);
        Assert.Equal(0, retryOutcome.SucceededCount);
        Assert.Equal(1, retryOutcome.FailedCount);
        Assert.Equal(1, retryOutcome.SupersededCount);

        var supersededRow = store.GetRaw(req1.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Superseded, supersededRow.Status);
        Assert.Null(supersededRow.CompletedAt);
        Assert.Null(supersededRow.ClaimToken);
        Assert.Null(supersededRow.LockedUntilUtc);
        Assert.Equal("Initial payment recalculation note", supersededRow.Notes);
        Assert.Contains("TimeoutException", supersededRow.LastError);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, store.GetRaw(req2Id!.Value)!.Status);
    }

    [Fact]
    public async Task C1B_NewerRequestClaimedBetweenCollisionAndRecheck_RetriesFailedWithoutAbortingBatch()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req1 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 61, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-61", T0);
        var reqFollowUp = store.Enqueue(LoyaltyRecalculationScopes.Customer, 62, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-62", T0.AddSeconds(1));

        long? req1NewId = null;
        store.OnTryFailCollisionBeforeRecheck = _ =>
        {
            // Simulate concurrent worker claiming req1New between 2601 collision and newerOpenExists check
            if (req1NewId.HasValue)
            {
                store.ForceMarkClaimedOutOfBand(req1NewId.Value, Guid.NewGuid(), time.GetUtcNow().UtcDateTime);
            }
        };

        var retryResponse = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: null,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (customerId, _, _, _) =>
            {
                if (customerId == 61)
                {
                    req1NewId = store.Enqueue(LoyaltyRecalculationScopes.Customer, 61, null, LoyaltyTriggerSources.PaymentRefunded, "PAY-61-REF", T0.AddSeconds(5))
                        .LoyaltyRecalculationRequestId;
                    throw new InvalidOperationException("Trigger TryFailAsync collision race");
                }

                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(customerId, true, false, true, "Standard", "Silver", 1, 10_000_000m, "Eligible", true));
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        // Batch completed without throwing, req1 transitioned cleanly to Failed, reqFollowUp succeeded
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Failed, store.GetRaw(req1.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(reqFollowUp.LoyaltyRecalculationRequestId)!.Status);
        Assert.Equal(1, retryResponse.SucceededCount);
        Assert.Equal(1, retryResponse.FailedCount);
    }

    [Fact]
    public async Task C1B_SecondaryTryFailPersistenceFailure_DoesNotAbortSubsequentQueueItems()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore { ForceNextTryFailThrowsPersistenceError = true };
        var req1 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 63, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-63", T0);
        var req2 = store.Enqueue(LoyaltyRecalculationScopes.Customer, 64, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-64", T0.AddSeconds(1));

        var response = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: null,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (customerId, _, _, _) =>
            {
                if (customerId == 63)
                {
                    throw new InvalidOperationException("Primary evaluation failure");
                }

                return Task.FromResult<SingleCustomerEvaluationResult?>(
                    new SingleCustomerEvaluationResult(customerId, true, false, true, "Standard", "Silver", 1, 10_000_000m, "Eligible", true));
            },
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Equal(2, response.ProcessedCount);
        Assert.Equal(1, response.SucceededCount);
        Assert.Equal(1, response.FailedCount);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(req2.LoyaltyRecalculationRequestId)!.Status);
        _ = req1;
    }

    [Fact]
    public async Task Test12_ProductionOrchestrator_IncrementsSucceededCountOnlyWhenFencedCompleteReturnsTrue()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.Customer, 70, null, LoyaltyTriggerSources.PaymentCompleted, "PAY-70", T0);

        store.ForceNextTryCompleteReturnsFalse = true;

        var response = await CustomerLoyaltyEvaluationService.RetryOpenQueueCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            specificRequestId: req.LoyaltyRecalculationRequestId,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) => Task.FromResult<SingleCustomerEvaluationResult?>(
                new SingleCustomerEvaluationResult(70, true, false, true, "Standard", "Silver", 1, 10_000_000m, "Eligible", true)),
            (_, _, _, _) => throw new InvalidOperationException("Not TenantAll"),
            CancellationToken.None);

        Assert.Equal(1, response.ProcessedCount);
        Assert.Equal(0, response.SucceededCount);
        Assert.Equal(1, response.FailedCount);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Processing, store.GetRaw(req.LoyaltyRecalculationRequestId)!.Status);
    }

    // =====================================================================
    // F. H1-B Tests: Lease Renewal, Stale Token Rejection & Safe Stop
    // =====================================================================

    [Fact]
    public async Task H1B_BulkLeaseRenewal_ExtendsPastInitial5MinLease_AndRejectsStaleTokenOrStolenLease()
    {
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var tenantReq = store.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);

        // Long bulk run taking 8 minutes total (> 5 min TenantLeaseDuration), renewing between 3 batches
        var outcome = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            tenantReq.LoyaltyRecalculationRequestId,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) => Task.FromResult<SingleCustomerEvaluationResult?>(null),
            async (_, _, renewLeaseAsync, ct) =>
            {
                time.Advance(TimeSpan.FromMinutes(3));
                Assert.True(await renewLeaseAsync(ct));
                time.Advance(TimeSpan.FromMinutes(3));
                Assert.True(await renewLeaseAsync(ct));
                time.Advance(TimeSpan.FromMinutes(2));
                Assert.True(await renewLeaseAsync(ct));
                return new BulkLoyaltyRecalculationResult(150, 10, 20, 5, 5, 0, 120, time.GetUtcNow().UtcDateTime);
            },
            CancellationToken.None);

        Assert.Equal(ClaimedProcessingOutcome.Completed, outcome);
        Assert.Equal(3, store.RenewLeaseCallCount);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, store.GetRaw(tenantReq.LoyaltyRecalculationRequestId)!.Status);

        // Stale ClaimToken or stolen lease stops worker safely with LeaseLost (neither Completed nor Failed)
        var tenantReq2 = store.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Platinum", T0.AddMinutes(10));
        var stealingToken = Guid.NewGuid();
        int batchCountCompleted = 0;

        var lostOutcome = await CustomerLoyaltyEvaluationService.ProcessClaimedRequestCoreAsync(
            store,
            time,
            NullLogger.Instance,
            companyId: 1,
            tenantReq2.LoyaltyRecalculationRequestId,
            "admin-1",
            (_, _) => Task.FromResult<int?>(null),
            (_, _, _, _) => Task.FromResult<SingleCustomerEvaluationResult?>(null),
            async (_, _, renewLeaseAsync, ct) =>
            {
                batchCountCompleted++;
                store.ForceMarkClaimedOutOfBand(tenantReq2.LoyaltyRecalculationRequestId, stealingToken, time.GetUtcNow().UtcDateTime);
                if (!await renewLeaseAsync(ct))
                {
                    throw new LoyaltyLeaseLostException(tenantReq2.LoyaltyRecalculationRequestId);
                }

                batchCountCompleted++;
                return new BulkLoyaltyRecalculationResult(0, 0, 0, 0, 0, 0, 0, time.GetUtcNow().UtcDateTime);
            },
            CancellationToken.None);

        Assert.Equal(ClaimedProcessingOutcome.LeaseLost, lostOutcome);
        Assert.Equal(1, batchCountCompleted);
        var stolenRow = store.GetRaw(tenantReq2.LoyaltyRecalculationRequestId)!;
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Processing, stolenRow.Status);
        Assert.Equal(stealingToken, stolenRow.ClaimToken);
        Assert.False(await store.TryRenewLeaseAsync(tenantReq2.LoyaltyRecalculationRequestId, Guid.NewGuid(), T0.AddMinutes(20), CancellationToken.None));
    }

    // =====================================================================
    // G. Production ExecuteTierUpdatePostCommitAsync Regression Tests (6I, H1-B, H1-C)
    // =====================================================================

    [Fact]
    public async Task ExecuteTierUpdatePostCommitAsync_ExercisesRealProductionMethod_ForSmallInlineDeferredLargeAndNotClaimed()
    {
        var tierDto = new LoyaltyTierConfigDto
        {
            LoyaltyTierConfigId = 2,
            TierCode = LoyaltyTierCodes.Gold,
            TierName = "Gold",
            TierRank = 2,
            MinimumCompletedPurchases = 2,
            MinimumVerifiedTransactionValue = 20_000_000m,
            IsActive = true,
            CreatedAt = T0
        };

        var time = new MutableTimeProvider(T0);
        using var masterDb = new MasterCRMdbContext(
            new DbContextOptionsBuilder<MasterCRMdbContext>()
                .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=NoConnect_Master;Trusted_Connection=True;")
                .Options);
        var dbFactory = new NonConnectingTenantDbFactory();

        // 1. Large tenant (> inline threshold) stays durably Pending without waiting/timing out on 30s inline limit
        var largeStore = new InMemoryFencedQueueStore();
        var largeReq = largeStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        bool bulkInvokedForLargeTenant = false;

        var largeService = new CustomerLoyaltyEvaluationService(
            dbFactory,
            masterDb,
            time,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance,
            _ => largeStore,
            (_, _) => Task.FromResult(CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers + 1),
            (_, _, _, _, _) =>
            {
                bulkInvokedForLargeTenant = true;
                throw new InvalidOperationException("Should not run inline when customer count exceeds InlineTierUpdateMaxCustomers");
            },
            inlineTierUpdateMaxCustomers: CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers);

        var largeResponse = await largeService.ExecuteTierUpdatePostCommitAsync(1, 1, tierDto, largeReq.LoyaltyRecalculationRequestId, "admin-1");
        Assert.False(bulkInvokedForLargeTenant);
        Assert.True(largeResponse.TierUpdated);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, largeResponse.RecalculationStatus);
        Assert.DoesNotContain("POST /loyalty/recalculate", largeResponse.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("POST /loyalty/recalculation-requests/retry", largeResponse.Message, StringComparison.Ordinal);

        // 2. Small tenant executes inline (even if client's HTTP CancellationToken was already canceled)
        //    and completes with Recalculation summary
        var smallStore = new InMemoryFencedQueueStore();
        var smallReq = smallStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        var smallService = new CustomerLoyaltyEvaluationService(
            dbFactory,
            masterDb,
            time,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance,
            _ => smallStore,
            (_, _) => Task.FromResult(25),
            (_, _, _, _, _) => Task.FromResult(new BulkLoyaltyRecalculationResult(25, 2, 5, 3, 2, 1, 18, T0)),
            inlineTierUpdateMaxCustomers: CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers);

        using var disconnectedHttpCts = new CancellationTokenSource();
        disconnectedHttpCts.Cancel();
        var smallResponse = await smallService.ExecuteTierUpdatePostCommitAsync(
            1, 1, tierDto, smallReq.LoyaltyRecalculationRequestId, "admin-1", disconnectedHttpCts.Token);
        Assert.True(smallResponse.TierUpdated);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, smallResponse.RecalculationStatus);
        Assert.NotNull(smallResponse.Recalculation);
        Assert.Equal(25, smallResponse.Recalculation!.EvaluatedCount);

        // 3. NotClaimed because another worker already Completed -> returns accurate Completed status (not Pending)
        var completedStore = new InMemoryFencedQueueStore();
        var completedReq = completedStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        var tok = Guid.NewGuid();
        Assert.True(await completedStore.TryClaimAsync(completedReq.LoyaltyRecalculationRequestId, tok, T0, T0.AddMinutes(5), CancellationToken.None));
        Assert.True(await completedStore.TryCompleteAsync(completedReq.LoyaltyRecalculationRequestId, tok, T0.AddSeconds(5), CancellationToken.None));

        var alreadyCompletedService = new CustomerLoyaltyEvaluationService(
            dbFactory,
            masterDb,
            time,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance,
            _ => completedStore,
            (_, _) => Task.FromResult(25),
            (_, _, _, _, _) => throw new InvalidOperationException("Already completed"),
            inlineTierUpdateMaxCustomers: CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers);

        var notClaimedResponse = await alreadyCompletedService.ExecuteTierUpdatePostCommitAsync(1, 1, tierDto, completedReq.LoyaltyRecalculationRequestId, "admin-1");
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, notClaimedResponse.RecalculationStatus);
        Assert.Null(notClaimedResponse.Recalculation);

        // 4. Failure records Failed status and references ONLY /retry (never POST /loyalty/recalculate)
        var failStore = new InMemoryFencedQueueStore();
        var failReq = failStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        var failService = new CustomerLoyaltyEvaluationService(
            dbFactory,
            masterDb,
            time,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance,
            _ => failStore,
            (_, _) => Task.FromResult(25),
            (_, _, _, _, _) => throw new TimeoutException("Simulated timeout"),
            inlineTierUpdateMaxCustomers: CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers);

        var failResponse = await failService.ExecuteTierUpdatePostCommitAsync(1, 1, tierDto, failReq.LoyaltyRecalculationRequestId, "admin-1");
        Assert.True(failResponse.TierUpdated);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Failed, failResponse.RecalculationStatus);
        Assert.Contains("POST /loyalty/recalculation-requests/retry", failResponse.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("POST /loyalty/recalculate", failResponse.Message, StringComparison.OrdinalIgnoreCase);

        // 5. Concurrent second TenantAll stays Pending when another TenantAll holds an active Processing lease
        var concurrentStore = new InMemoryFencedQueueStore();
        var firstTenantReq = concurrentStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Silver", T0);
        var activeToken = Guid.NewGuid();
        Assert.True(await concurrentStore.TryClaimAsync(firstTenantReq.LoyaltyRecalculationRequestId, activeToken, T0, T0.AddMinutes(5), CancellationToken.None));
        var secondTenantReq = concurrentStore.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0.AddSeconds(1));

        var secondTierService = new CustomerLoyaltyEvaluationService(
            dbFactory,
            masterDb,
            time,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance,
            _ => concurrentStore,
            (_, _) => Task.FromResult(25),
            (_, _, _, _, _) => throw new InvalidOperationException("Second TenantAll must not run concurrently"),
            inlineTierUpdateMaxCustomers: CustomerLoyaltyEvaluationService.InlineTierUpdateMaxCustomers);

        var serializedResponse = await secondTierService.ExecuteTierUpdatePostCommitAsync(
            1, 1, tierDto, secondTenantReq.LoyaltyRecalculationRequestId, "admin-1");
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, serializedResponse.RecalculationStatus);
        Assert.Null(serializedResponse.Recalculation);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, concurrentStore.GetRaw(secondTenantReq.LoyaltyRecalculationRequestId)!.Status);
        Assert.Contains("another full-tenant recalculation is currently active", serializedResponse.Message, StringComparison.OrdinalIgnoreCase);
    }

    // =====================================================================
    // H. Revision 3 Hardening: Intra-Batch Lease Renewal, RequestId Logging, TenantAll Serialization Predicate
    // =====================================================================

    [Fact]
    public async Task H1B1_EnsureBulkLeaseFreshAsync_RenewsEveryMinuteInsideSingle50CustomerBatch_AndThrowsExactRequestIdOnLoss()
    {
        // Production helper test: exercises CustomerLoyaltyEvaluationService.EnsureBulkLeaseFreshAsync
        // without requiring a SQL Server connection.
        var time = new MutableTimeProvider(T0);
        var store = new InMemoryFencedQueueStore();
        var req = store.Enqueue(LoyaltyRecalculationScopes.TenantAll, null, null, LoyaltyTriggerSources.TierConfigUpdated, "Gold", T0);
        var claimToken = Guid.NewGuid();
        Assert.True(await store.TryClaimAsync(req.LoyaltyRecalculationRequestId, claimToken, T0, T0.Add(CustomerLoyaltyEvaluationService.TenantLeaseDuration), CancellationToken.None));

        var lastRenewedUtc = time.GetUtcNow().UtcDateTime;

        // Force renew at batch start
        lastRenewedUtc = await CustomerLoyaltyEvaluationService.EnsureBulkLeaseFreshAsync(
            _ => store.TryRenewLeaseAsync(req.LoyaltyRecalculationRequestId, claimToken, time.GetUtcNow().UtcDateTime.Add(CustomerLoyaltyEvaluationService.TenantLeaseDuration), CancellationToken.None),
            time,
            lastRenewedUtc,
            req.LoyaltyRecalculationRequestId,
            forceRenew: true,
            CancellationToken.None);
        Assert.Equal(1, store.RenewLeaseCallCount);

        // Simulate 50 contended customers inside a single batch taking 15s each (12.5 minutes total > 5m lease)
        for (int i = 0; i < 50; i++)
        {
            time.Advance(TimeSpan.FromSeconds(15));
            lastRenewedUtc = await CustomerLoyaltyEvaluationService.EnsureBulkLeaseFreshAsync(
                _ => store.TryRenewLeaseAsync(req.LoyaltyRecalculationRequestId, claimToken, time.GetUtcNow().UtcDateTime.Add(CustomerLoyaltyEvaluationService.TenantLeaseDuration), CancellationToken.None),
                time,
                lastRenewedUtc,
                req.LoyaltyRecalculationRequestId,
                forceRenew: false,
                CancellationToken.None);
        }

        // 1 batch-start renew + 12 intra-batch renewals across 12.5 minutes (every 1 minute) = 13 total
        Assert.Equal(13, store.RenewLeaseCallCount);
        var activeRow = store.GetRaw(req.LoyaltyRecalculationRequestId)!;
        Assert.True(activeRow.LockedUntilUtc > time.GetUtcNow().UtcDateTime);

        // Simulate losing the lease mid-batch: LoyaltyLeaseLostException must carry the exact requestId (H1-B4)
        time.Advance(TimeSpan.FromMinutes(2));
        store.ForceMarkClaimedOutOfBand(req.LoyaltyRecalculationRequestId, Guid.NewGuid(), time.GetUtcNow().UtcDateTime);

        var lostEx = await Assert.ThrowsAsync<LoyaltyLeaseLostException>(() =>
            CustomerLoyaltyEvaluationService.EnsureBulkLeaseFreshAsync(
                _ => store.TryRenewLeaseAsync(req.LoyaltyRecalculationRequestId, claimToken, time.GetUtcNow().UtcDateTime.Add(CustomerLoyaltyEvaluationService.TenantLeaseDuration), CancellationToken.None),
                time,
                lastRenewedUtc,
                requestId: 777,
                forceRenew: false,
                CancellationToken.None));

        Assert.Equal(777, lostEx.RequestId);
        Assert.Contains("#777", lostEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("#0", lostEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void H1B2_IsSingleProcessingTenantAllConflict_MatchesOnlySingleProcessingTenantAllIndex()
    {
        var singleTenantCollision = new DbUpdateException(
            "Duplicate TenantAll Processing lease",
            new Exception($"Cannot insert duplicate key row in object 'dbo.LoyaltyRecalculationRequests' with unique index '{CustomerLoyaltyEvaluationService.SingleProcessingTenantAllIndexName}'."));

        var activeDedupCollision = new DbUpdateException(
            "Duplicate active dedup key",
            new Exception("Cannot insert duplicate key row in object 'dbo.LoyaltyRecalculationRequests' with unique index 'UX_LoyaltyRecalculationRequests_ActiveDedupKey'."));

        Assert.True(CustomerLoyaltyEvaluationService.IsSingleProcessingTenantAllConflict(singleTenantCollision));
        Assert.False(CustomerLoyaltyEvaluationService.IsSingleProcessingTenantAllConflict(activeDedupCollision));
        Assert.False(CustomerLoyaltyEvaluationService.IsSingleProcessingTenantAllConflict(new InvalidOperationException("Unrelated")));
        Assert.False(CustomerLoyaltyEvaluationService.IsSingleProcessingTenantAllConflict(null));

        // Ensure UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll is NOT treated as an upsert retry conflict
        Assert.False(CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig.CustomTransientConflictPredicate!(singleTenantCollision));
    }

    // =====================================================================
    // H. Offline Verification That Production EfLoyaltyRecalculationQueueStore Can Be Constructed & Configured
    // =====================================================================

    [Fact]
    public void EfLoyaltyRecalculationQueueStore_ConstructsCleanlyAgainstSqlServerModelWithoutConnecting()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=UnitTest_NoConnect_ModelCheck;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
        Assert.NotNull(store);
        Assert.NotNull(db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(LoyaltyRecalculationRequest)));
    }
}
