using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.IntegrationTests.Infrastructure;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Isolated SQL Server integration tests for the durable loyalty outbox (<see cref="CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore"/>,
/// ExecuteUpdateAsync leasing, ClaimToken fencing, SQL 2601 Superseded handling, single active TenantAll serialization,
/// T-SQL check constraints, and non-deadlocking RowVersion concurrency retries).
/// Executes strictly against ephemeral databases on localhost\CRMINTEGTEST when the integration DB gate is enabled.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class CustomerLoyaltyOutboxIntegrationTests
{
    private sealed class OneShotSaveChangesInterceptor : SaveChangesInterceptor
    {
        private readonly Func<CancellationToken, Task> _beforeFirstSaveAsync;
        private int _fired;

        public OneShotSaveChangesInterceptor(Func<CancellationToken, Task> beforeFirstSaveAsync)
        {
            _beforeFirstSaveAsync = beforeFirstSaveAsync;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _fired, 1) == 0)
            {
                await _beforeFirstSaveAsync(cancellationToken);
            }

            return result;
        }
    }

    private readonly IntegrationTestFixture _fixture;

    public CustomerLoyaltyOutboxIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private TenantCRMdbContext CreateTenantADbContext(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(_fixture.Environment.BuildTenantAConnectionString());

        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        return new TenantCRMdbContext(builder.Options);
    }

    private async Task<int> SeedBuyerCustomerAsync(string tag)
    {
        await using var db = CreateTenantADbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var lead = new Lead
        {
            LeadCode = $"LD-LYT-{tag}-{suffix}",
            FirstName = "Loyalty",
            LastName = $"Test{suffix}",
            Email = $"loyalty.{suffix}@test.invalid",
            LeadType = LeadTypes.Buyer,
            Status = LeadStatuses.Qualified,
            AssignedAgentUserId = _fixture.SeededData.CompanyAAgent.UserId,
            AssignedAt = now,
            IsActive = true,
            CreatedAt = now
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();

        var customer = new Customer
        {
            LeadId = lead.LeadId,
            CustomerCode = $"CUST-LYT-{tag}-{suffix}",
            CustomerType = CustomerTypes.Buyer,
            FirstName = lead.FirstName,
            LastName = lead.LastName,
            Email = lead.Email,
            AssignedAgentUserId = _fixture.SeededData.CompanyAAgent.UserId,
            ConvertedByUserId = _fixture.SeededData.CompanyAAgent.UserId,
            ConvertedAt = now,
            Status = CustomerStatuses.Active,
            CreatedAt = now
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        return customer.CustomerId;
    }

    [Fact]
    public async Task ConcurrentClaims_ExecuteUpdateAsync_AllowsExactlyOneWinnerAcrossParallelSqlConnections()
    {
        int customerId = await SeedBuyerCustomerAsync("CLM");
        long requestId;

        await using (var setupDb = CreateTenantADbContext())
        {
            var req = new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null),
                Status = LoyaltyRecalculationRequestStatuses.Pending,
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                RequestedAt = DateTime.UtcNow
            };
            setupDb.LoyaltyRecalculationRequests.Add(req);
            await setupDb.SaveChangesAsync();
            requestId = req.LoyaltyRecalculationRequestId;
        }

        var now = DateTime.UtcNow;
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var db = CreateTenantADbContext();
            var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
            return await store.TryClaimAsync(requestId, Guid.NewGuid(), now, now.AddMinutes(2), CancellationToken.None);
        }));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(5, results.Count(r => !r));
    }

    [Fact]
    public async Task LeaseRenewalAndCompletion_FencedByClaimToken_RejectStaleTokens()
    {
        int customerId = await SeedBuyerCustomerAsync("RNW");
        long requestId;
        var token1 = Guid.NewGuid();
        var t0 = DateTime.UtcNow;

        await using var db = CreateTenantADbContext();
        var req = new LoyaltyRecalculationRequest
        {
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = customerId,
            DedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null),
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
            RequestedAt = t0
        };
        db.LoyaltyRecalculationRequests.Add(req);
        await db.SaveChangesAsync();
        requestId = req.LoyaltyRecalculationRequestId;

        var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
        Assert.True(await store.TryClaimAsync(requestId, token1, t0, t0.AddMinutes(2), CancellationToken.None));
        Assert.True(await store.TryRenewLeaseAsync(requestId, token1, t0.AddMinutes(10), CancellationToken.None));
        Assert.False(await store.TryRenewLeaseAsync(requestId, Guid.NewGuid(), t0.AddMinutes(15), CancellationToken.None));
        Assert.False(await store.TryCompleteAsync(requestId, Guid.NewGuid(), t0.AddMinutes(1), CancellationToken.None));
        Assert.True(await store.TryCompleteAsync(requestId, token1, t0.AddMinutes(1), CancellationToken.None));

        var saved = await db.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == requestId);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, saved.Status);
        Assert.NotNull(saved.CompletedAt);
        Assert.Null(saved.ClaimToken);
        Assert.Null(saved.LockedUntilUtc);
    }

    [Fact]
    public async Task TryFailAsync_WithNoNewerOpenRow_TransitionsProcessingToFailedAndClearsLease()
    {
        int customerId = await SeedBuyerCustomerAsync("FAIL");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        var t0 = DateTime.UtcNow;
        var token1 = Guid.NewGuid();
        long requestId;

        await using var db = CreateTenantADbContext();
        var req = new LoyaltyRecalculationRequest
        {
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = customerId,
            DedupKey = dedupKey,
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
            Notes = "Preserve initial notes on failure",
            RequestedAt = t0
        };
        db.LoyaltyRecalculationRequests.Add(req);
        await db.SaveChangesAsync();
        requestId = req.LoyaltyRecalculationRequestId;

        var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
        Assert.True(await store.TryClaimAsync(requestId, token1, t0, t0.AddMinutes(2), CancellationToken.None));

        var outcome = await store.TryFailAsync(requestId, dedupKey, token1, t0.AddSeconds(5), "TimeoutException: test failure", CancellationToken.None);
        Assert.Equal(FailTransitionOutcome.MarkedFailed, outcome);

        var saved = await db.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == requestId);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Failed, saved.Status);
        Assert.Null(saved.CompletedAt);
        Assert.Null(saved.ClaimToken);
        Assert.Null(saved.LockedUntilUtc);
        Assert.Equal("Preserve initial notes on failure", saved.Notes);
        Assert.Contains("TimeoutException", saved.LastError);
    }

    [Fact]
    public async Task TryFailAsync_WithNewerPendingRow_HitsSql2601AndTransitionsToSupersededPreservingNotes()
    {
        int customerId = await SeedBuyerCustomerAsync("SUP");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        var t0 = DateTime.UtcNow;
        var token1 = Guid.NewGuid();
        long req1Id;
        long req2Id;

        await using var db = CreateTenantADbContext();
        var req1 = new LoyaltyRecalculationRequest
        {
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = customerId,
            DedupKey = dedupKey,
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
            Notes = "Preserve original customer note",
            RequestedAt = t0
        };
        db.LoyaltyRecalculationRequests.Add(req1);
        await db.SaveChangesAsync();
        req1Id = req1.LoyaltyRecalculationRequestId;

        var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
        Assert.True(await store.TryClaimAsync(req1Id, token1, t0, t0.AddMinutes(2), CancellationToken.None));

        var req2 = new LoyaltyRecalculationRequest
        {
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = customerId,
            DedupKey = dedupKey,
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = LoyaltyTriggerSources.PaymentRefunded,
            RequestedAt = t0.AddSeconds(5)
        };
        db.LoyaltyRecalculationRequests.Add(req2);
        await db.SaveChangesAsync();
        req2Id = req2.LoyaltyRecalculationRequestId;

        var failOutcome = await store.TryFailAsync(req1Id, dedupKey, token1, t0.AddSeconds(10), "TimeoutException: test", CancellationToken.None);
        Assert.Equal(FailTransitionOutcome.MarkedSuperseded, failOutcome);

        var saved1 = await db.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == req1Id);
        var saved2 = await db.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == req2Id);

        Assert.Equal(LoyaltyRecalculationRequestStatuses.Superseded, saved1.Status);
        Assert.Null(saved1.CompletedAt);
        Assert.Null(saved1.ClaimToken);
        Assert.Null(saved1.LockedUntilUtc);
        Assert.Equal("Preserve original customer note", saved1.Notes);
        Assert.Contains("TimeoutException", saved1.LastError);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, saved2.Status);
    }

    [Fact]
    public async Task TryClaimAsync_ExpiredProcessingLease_CanBeReclaimedWithNewClaimToken()
    {
        int customerId = await SeedBuyerCustomerAsync("EXP");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        var t0 = DateTime.UtcNow;
        var token1 = Guid.NewGuid();
        var token2 = Guid.NewGuid();
        long requestId;

        await using var db = CreateTenantADbContext();
        var req = new LoyaltyRecalculationRequest
        {
            Scope = LoyaltyRecalculationScopes.Customer,
            CustomerId = customerId,
            DedupKey = dedupKey,
            Status = LoyaltyRecalculationRequestStatuses.Pending,
            TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
            RequestedAt = t0
        };
        db.LoyaltyRecalculationRequests.Add(req);
        await db.SaveChangesAsync();
        requestId = req.LoyaltyRecalculationRequestId;

        var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
        Assert.True(await store.TryClaimAsync(requestId, token1, t0, t0.AddMinutes(2), CancellationToken.None));

        // Active lease cannot be reclaimed before expiry
        Assert.False(await store.TryClaimAsync(requestId, Guid.NewGuid(), t0.AddMinutes(1), t0.AddMinutes(3), CancellationToken.None));

        // After lease expires, reclaim succeeds with new ClaimToken and increments AttemptCount
        Assert.True(await store.TryClaimAsync(requestId, token2, t0.AddMinutes(2).AddSeconds(1), t0.AddMinutes(4), CancellationToken.None));
        Assert.False(await store.TryCompleteAsync(requestId, token1, t0.AddMinutes(2).AddSeconds(2), CancellationToken.None));
        Assert.True(await store.TryCompleteAsync(requestId, token2, t0.AddMinutes(2).AddSeconds(3), CancellationToken.None));

        var saved = await db.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == requestId);
        Assert.Equal(LoyaltyRecalculationRequestStatuses.Completed, saved.Status);
        Assert.Equal(2, saved.AttemptCount);
    }

    [Fact]
    public async Task UpsertOpenRequestAsync_HandlesConcurrentRowVersionConflictViaRetry_WithoutSelfDeadlockOrDuplicateAudit()
    {
        int customerId = await SeedBuyerCustomerAsync("RV");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        long seededRequestId;

        await using (var setupDb = CreateTenantADbContext())
        {
            var initial = new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = dedupKey,
                Status = LoyaltyRecalculationRequestStatuses.Pending,
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                Notes = "Initial pending note",
                RequestedAt = DateTime.UtcNow.AddSeconds(-10)
            };
            setupDb.LoyaltyRecalculationRequests.Add(initial);
            await setupDb.SaveChangesAsync();
            seededRequestId = initial.LoyaltyRecalculationRequestId;
        }

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var tenantFactory = scope.ServiceProvider.GetRequiredService<ITenantDbContextFactory>();
        var loyaltyService = new CustomerLoyaltyEvaluationService(
            tenantFactory,
            masterDb,
            TimeProvider.System,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance);

        var markerEntityId = $"rv-test-{Guid.NewGuid():N}";

        // Limitation / scope note (T-2b): Uses ReadCommitted with OneShotSaveChangesInterceptor so
        // FirstOrDefaultAsync inside UpsertOpenRequestAsync releases its shared lock before otherDb
        // bumps RowVersion, deterministically triggering a genuine SQL Server DbUpdateConcurrencyException
        // without single-process self-deadlock. Does NOT test Serializable range locking (covered in
        // UpsertOpenRequestAsync_MultiConnectionSerializableContention_RetriesWithoutDuplicateAuditOrOutboxRows).
        var interceptor = new OneShotSaveChangesInterceptor(async ct =>
        {
            await using var otherDb = CreateTenantADbContext();
            await otherDb.LoyaltyRecalculationRequests
                .Where(r => r.LoyaltyRecalculationRequestId == seededRequestId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Notes, "Concurrent bump"), ct);
        });

        await using var txDb = CreateTenantADbContext(interceptor);
        int attempts = 0;

        var result = await SerializableTransactionExecutor.ExecuteSerializableAsync(
            txDb,
            async (tx, ct) =>
            {
                attempts++;
                txDb.AuditLogs.Add(new AuditLog
                {
                    ActorUserId = _fixture.SeededData.CompanyAAgent.UserId,
                    ActorDisplayName = "Test Agent",
                    Action = "LoyaltyRowVersionTest",
                    EntityType = "LoyaltyRecalculationRequest",
                    EntityId = markerEntityId,
                    Description = "Should commit exactly once across concurrency retry.",
                    CreatedAtUtc = DateTime.UtcNow
                });

                await loyaltyService.UpsertOpenRequestAsync(
                    txDb,
                    LoyaltyRecalculationScopes.Customer,
                    customerId,
                    leadId: null,
                    LoyaltyTriggerSources.PaymentRefunded,
                    "PAY-RV",
                    _fixture.SeededData.CompanyAAgent.UserId,
                    notes: "Retried enqueue",
                    ct);

                await tx.CommitAsync(ct);
                return Microsoft.AspNetCore.Http.Results.Ok();
            },
            CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig with { IsolationLevel = IsolationLevel.ReadCommitted },
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, attempts);

        await using var verifyDb = CreateTenantADbContext();
        var finalRow = await verifyDb.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.DedupKey == dedupKey);
        Assert.Equal("Retried enqueue", finalRow.Notes);

        int auditCount = await verifyDb.AuditLogs.AsNoTracking().CountAsync(a => a.EntityId == markerEntityId);
        Assert.Equal(1, auditCount);
    }

    [Fact]
    public async Task UpsertOpenRequestAsync_ActiveDedupUniqueIndexCollision_RetriesCleanlyViaSerializableExecutor()
    {
        int customerId = await SeedBuyerCustomerAsync("UNIQ");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        var markerEntityId = $"uniq-test-{Guid.NewGuid():N}";

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var tenantFactory = scope.ServiceProvider.GetRequiredService<ITenantDbContextFactory>();
        var loyaltyService = new CustomerLoyaltyEvaluationService(
            tenantFactory,
            masterDb,
            TimeProvider.System,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance);

        // Limitation / scope note (T-2b): Uses ReadCommitted + OneShotSaveChangesInterceptor so txDb
        // inserts after otherDb commits, deterministically forcing SQL Server 2601 on
        // UX_LoyaltyRecalculationRequests_ActiveDedupKey without single-process self-deadlock. Does NOT
        // test Serializable range-lock contention (covered in the dedicated multi-connection Serializable test below).
        var interceptor = new OneShotSaveChangesInterceptor(async ct =>
        {
            await using var otherDb = CreateTenantADbContext();
            otherDb.LoyaltyRecalculationRequests.Add(new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = dedupKey,
                Status = LoyaltyRecalculationRequestStatuses.Pending,
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                Notes = "Inserted concurrently before attempt 1",
                RequestedAt = DateTime.UtcNow.AddSeconds(-1)
            });
            await otherDb.SaveChangesAsync(ct);
        });

        await using var txDb = CreateTenantADbContext(interceptor);
        int attempts = 0;

        var result = await SerializableTransactionExecutor.ExecuteSerializableAsync(
            txDb,
            async (tx, ct) =>
            {
                attempts++;
                txDb.AuditLogs.Add(new AuditLog
                {
                    ActorUserId = _fixture.SeededData.CompanyAAgent.UserId,
                    ActorDisplayName = "Test Agent",
                    Action = "LoyaltyUniqueCollisionTest",
                    EntityType = "LoyaltyRecalculationRequest",
                    EntityId = markerEntityId,
                    Description = "Should commit once after SQL 2601 retry.",
                    CreatedAtUtc = DateTime.UtcNow
                });

                await loyaltyService.UpsertOpenRequestAsync(
                    txDb,
                    LoyaltyRecalculationScopes.Customer,
                    customerId,
                    leadId: null,
                    LoyaltyTriggerSources.PaymentRefunded,
                    "PAY-COLLIDE",
                    _fixture.SeededData.CompanyAAgent.UserId,
                    notes: "Coalesced after 2601 retry",
                    ct);

                await tx.CommitAsync(ct);
                return Microsoft.AspNetCore.Http.Results.Ok();
            },
            CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig with { IsolationLevel = IsolationLevel.ReadCommitted },
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, attempts);

        await using var verifyDb = CreateTenantADbContext();
        var rows = await verifyDb.LoyaltyRecalculationRequests.AsNoTracking().Where(r => r.DedupKey == dedupKey).ToListAsync();
        Assert.Single(rows);
        Assert.Equal("Coalesced after 2601 retry", rows[0].Notes);
        Assert.Equal(1, await verifyDb.AuditLogs.AsNoTracking().CountAsync(a => a.EntityId == markerEntityId));
    }

    [Fact]
    public async Task UpsertOpenRequestAsync_MultiConnectionSerializableContention_RetriesWithoutDuplicateAuditOrOutboxRows()
    {
        int customerId = await SeedBuyerCustomerAsync("SER");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);
        var markerA = $"ser-a-{Guid.NewGuid():N}";
        var markerB = $"ser-b-{Guid.NewGuid():N}";

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var tenantFactory = scope.ServiceProvider.GetRequiredService<ITenantDbContextFactory>();
        var loyaltyService = new CustomerLoyaltyEvaluationService(
            tenantFactory,
            masterDb,
            TimeProvider.System,
            NullLogger<CustomerLoyaltyEvaluationService>.Instance);

        using var initialBarrier = new Barrier(2);
        int barrierUsedA = 0;
        int barrierUsedB = 0;

        async Task<IResult> RunWorkerAsync(string markerId, string paymentRef, int attemptFlag)
        {
            await using var db = CreateTenantADbContext();
            int localUsed = attemptFlag == 0
                ? Interlocked.Exchange(ref barrierUsedA, 1)
                : Interlocked.Exchange(ref barrierUsedB, 1);
            bool syncFirstAttempt = localUsed == 0;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (tx, ct) =>
                {
                    if (syncFirstAttempt)
                    {
                        syncFirstAttempt = false;
                        // Hold shared Serializable range lock before competing INSERT to provoke genuine 1205/2601 contention
                        _ = await db.LoyaltyRecalculationRequests
                            .AnyAsync(r => r.DedupKey == dedupKey, ct);
                        initialBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
                    }

                    db.AuditLogs.Add(new AuditLog
                    {
                        ActorUserId = _fixture.SeededData.CompanyAAgent.UserId,
                        ActorDisplayName = "Concurrent Agent",
                        Action = "LoyaltySerializableContentionTest",
                        EntityType = "LoyaltyRecalculationRequest",
                        EntityId = markerId,
                        Description = $"Serializable contention test for {paymentRef}.",
                        CreatedAtUtc = DateTime.UtcNow
                    });

                    await loyaltyService.UpsertOpenRequestAsync(
                        db,
                        LoyaltyRecalculationScopes.Customer,
                        customerId,
                        leadId: null,
                        LoyaltyTriggerSources.PaymentCompleted,
                        paymentRef,
                        _fixture.SeededData.CompanyAAgent.UserId,
                        notes: $"Concurrent {paymentRef}",
                        ct);

                    await tx.CommitAsync(ct);
                    return Results.Ok();
                },
                CustomerLoyaltyEvaluationService.LoyaltyTransactionConfig,
                CancellationToken.None);
        }

        var results = await Task.WhenAll(
            RunWorkerAsync(markerA, "PAY-SER-A", 0),
            RunWorkerAsync(markerB, "PAY-SER-B", 1));

        foreach (var res in results)
        {
            var statusResult = Assert.IsAssignableFrom<IStatusCodeHttpResult>(res);
            Assert.Equal(StatusCodes.Status200OK, statusResult.StatusCode);
        }

        await using var verifyDb = CreateTenantADbContext();
        var openRows = await verifyDb.LoyaltyRecalculationRequests
            .AsNoTracking()
            .Where(r => r.DedupKey == dedupKey &&
                        (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                         r.Status == LoyaltyRecalculationRequestStatuses.Failed))
            .ToListAsync();
        Assert.Single(openRows);
        Assert.Equal(1, await verifyDb.AuditLogs.AsNoTracking().CountAsync(a => a.EntityId == markerA));
        Assert.Equal(1, await verifyDb.AuditLogs.AsNoTracking().CountAsync(a => a.EntityId == markerB));
    }

    [Fact]
    public async Task LoyaltyOutboxCheckConstraints_EnforcedBySqlServer()
    {
        int customerId = await SeedBuyerCustomerAsync("CHK");
        var dedupKey = CustomerLoyaltyRules.BuildDedupKey(LoyaltyRecalculationScopes.Customer, customerId, null);

        await using var db = CreateTenantADbContext();

        // 1. Invalid Status rejected by CK_LoyaltyRecalculationRequests_Status
        var invalidStatusEx = await Assert.ThrowsAsync<DbUpdateException>(() =>
        {
            db.LoyaltyRecalculationRequests.Add(new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = dedupKey,
                Status = "Bogus",
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                RequestedAt = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        Assert.True(SerializableTransactionExecutor.ContainsSqlError(invalidStatusEx, 547));
        db.ChangeTracker.Clear();

        // 2. Customer scope with non-null LeadId rejected by CK_LoyaltyRecalculationRequests_Target
        var invalidTargetEx = await Assert.ThrowsAsync<DbUpdateException>(() =>
        {
            db.LoyaltyRecalculationRequests.Add(new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                LeadId = 999999,
                DedupKey = dedupKey,
                Status = LoyaltyRecalculationRequestStatuses.Pending,
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                RequestedAt = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        Assert.True(SerializableTransactionExecutor.ContainsSqlError(invalidTargetEx, 547));
        db.ChangeTracker.Clear();

        // 3. Pending with non-null ClaimToken rejected by CK_LoyaltyRecalculationRequests_ProcessingLease
        var invalidLeaseEx = await Assert.ThrowsAsync<DbUpdateException>(() =>
        {
            db.LoyaltyRecalculationRequests.Add(new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = dedupKey,
                Status = LoyaltyRecalculationRequestStatuses.Pending,
                ClaimToken = Guid.NewGuid(),
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                RequestedAt = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        Assert.True(SerializableTransactionExecutor.ContainsSqlError(invalidLeaseEx, 547));
        db.ChangeTracker.Clear();

        // 4. Superseded with non-null CompletedAt rejected by CK_LoyaltyRecalculationRequests_CompletedAt
        var invalidCompletedAtEx = await Assert.ThrowsAsync<DbUpdateException>(() =>
        {
            db.LoyaltyRecalculationRequests.Add(new LoyaltyRecalculationRequest
            {
                Scope = LoyaltyRecalculationScopes.Customer,
                CustomerId = customerId,
                DedupKey = dedupKey,
                Status = LoyaltyRecalculationRequestStatuses.Superseded,
                TriggerSource = LoyaltyTriggerSources.PaymentCompleted,
                CompletedAt = DateTime.UtcNow,
                RequestedAt = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        Assert.True(SerializableTransactionExecutor.ContainsSqlError(invalidCompletedAtEx, 547));
    }

    [Fact]
    public async Task ConcurrentTenantAllClaims_FilteredUniqueIndex_AllowsOnlyOneActiveProcessingLease()
    {
        var t0 = DateTime.UtcNow;
        long? r1Id = null;
        long? r2Id = null;
        var token1 = Guid.NewGuid();
        var token2 = Guid.NewGuid();

        try
        {
            await using (var setupDb = CreateTenantADbContext())
            {
                var r1 = new LoyaltyRecalculationRequest
                {
                    Scope = LoyaltyRecalculationScopes.TenantAll,
                    DedupKey = LoyaltyRecalculationScopes.TenantAll,
                    Status = LoyaltyRecalculationRequestStatuses.Pending,
                    TriggerSource = LoyaltyTriggerSources.TierConfigUpdated,
                    TriggerReferenceId = "Silver",
                    RequestedAt = t0
                };
                setupDb.LoyaltyRecalculationRequests.Add(r1);
                await setupDb.SaveChangesAsync();
                r1Id = r1.LoyaltyRecalculationRequestId;

                var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(setupDb);
                Assert.True(await store.TryClaimAsync(r1Id.Value, token1, t0, t0.AddMinutes(5), CancellationToken.None));

                // Concurrent second TierConfigUpdated inserts a second Pending TenantAll row while R1 is Processing
                var r2 = new LoyaltyRecalculationRequest
                {
                    Scope = LoyaltyRecalculationScopes.TenantAll,
                    DedupKey = LoyaltyRecalculationScopes.TenantAll,
                    Status = LoyaltyRecalculationRequestStatuses.Pending,
                    TriggerSource = LoyaltyTriggerSources.TierConfigUpdated,
                    TriggerReferenceId = "Gold",
                    RequestedAt = t0.AddSeconds(1)
                };
                setupDb.LoyaltyRecalculationRequests.Add(r2);
                await setupDb.SaveChangesAsync();
                r2Id = r2.LoyaltyRecalculationRequestId;
            }

            // Attempts to claim R2 while R1 holds active Processing lease must all hit SQL 2601 cleanly and return false
            var claimR2Attempts = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                await using var db = CreateTenantADbContext();
                var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(db);
                return await store.TryClaimAsync(r2Id.Value, Guid.NewGuid(), t0.AddSeconds(2), t0.AddMinutes(5), CancellationToken.None);
            }));
            Assert.All(claimR2Attempts, won => Assert.False(won));

            await using (var verifyDb = CreateTenantADbContext())
            {
                var r2Saved = await verifyDb.LoyaltyRecalculationRequests.AsNoTracking().SingleAsync(r => r.LoyaltyRecalculationRequestId == r2Id.Value);
                Assert.Equal(LoyaltyRecalculationRequestStatuses.Pending, r2Saved.Status);
                Assert.Equal(0, r2Saved.AttemptCount);

                var store = new CustomerLoyaltyEvaluationService.EfLoyaltyRecalculationQueueStore(verifyDb);
                // Complete R1, then R2 claims and completes cleanly
                Assert.True(await store.TryCompleteAsync(r1Id.Value, token1, t0.AddSeconds(10), CancellationToken.None));
                Assert.True(await store.TryClaimAsync(r2Id.Value, token2, t0.AddSeconds(11), t0.AddMinutes(6), CancellationToken.None));
                Assert.True(await store.TryCompleteAsync(r2Id.Value, token2, t0.AddSeconds(12), CancellationToken.None));
            }
        }
        finally
        {
            var cleanupIds = new[] { r1Id, r2Id }.Where(id => id.HasValue).Select(id => id!.Value).ToArray();
            if (cleanupIds.Length > 0)
            {
                try
                {
                    await using var cleanupDb = CreateTenantADbContext();
                    await cleanupDb.LoyaltyRecalculationRequests
                        .Where(r => cleanupIds.Contains(r.LoyaltyRecalculationRequestId))
                        .ExecuteDeleteAsync(CancellationToken.None);
                }
                catch
                {
                    // Best-effort cleanup so tenant-wide TenantAll test rows never leak across assertions or failures.
                }
            }
        }
    }
}
