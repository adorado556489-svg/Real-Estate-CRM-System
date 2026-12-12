using System.Data;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using Xunit;

namespace RealEstate.UnitTests;

public class SerializableTransactionExecutorTests
{
    [Fact]
    public async Task Guards_InvalidArguments_ThrowExpectedExceptions()
    {
        var dbOptions = new DbContextOptionsBuilder<TenantCRMdbContext>().Options;
        await using var db = new TenantCRMdbContext(dbOptions);
        var options = SerializableTransactionOptions.ForEntity("buyer inquiry");
        var executor = new SerializableTransactionExecutor();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            executor.ExecuteAsync(null!, (_, _) => Task.FromResult(Results.Ok()), options));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            executor.ExecuteAsync(db, null!, options));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            executor.ExecuteAsync(db, (_, _) => Task.FromResult(Results.Ok()), null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            SerializableTransactionExecutor.ExecuteSerializableAsync(
                null!,
                (_, _) => Task.FromResult(Results.Ok()),
                options));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                null!,
                () => Task.CompletedTask,
                () => { },
                (_, _) => Task.FromResult(Results.Ok()),
                options));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                null!,
                () => { },
                (_, _) => Task.FromResult(Results.Ok()),
                options));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                null!,
                (_, _) => Task.FromResult(Results.Ok()),
                options));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) => Task.FromResult(Results.Ok()),
                options with { MaxRetries = 0 }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) => Task.FromResult(Results.Ok()),
                options with { RetryDelayStepMs = -1 }));

        Assert.Throws<ArgumentException>(() => SerializableTransactionOptions.ForEntity(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => SerializableTransactionOptions.ForEntity("lead", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SerializableTransactionOptions.ForHighContention(0));
    }

    [Fact]
    public async Task ExecuteCoreAsync_SuccessfulOperation_UsesSerializableIsolationAndDisposesOnce()
    {
        var events = new List<string>();
        var createdTransactions = new List<FakeDbContextTransaction>();
        var delays = new List<TimeSpan>();
        var isolationLevels = new List<IsolationLevel>();
        var closeCount = 0;
        var clearCount = 0;

        var options = SerializableTransactionOptions.ForEntity("buyer inquiry");

        var result = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (isolation, _) =>
            {
                isolationLevels.Add(isolation);
                var tx = new FakeDbContextTransaction(events, createdTransactions.Count + 1);
                createdTransactions.Add(tx);
                events.Add($"Begin:{tx.Id}");
                return Task.FromResult<IDbContextTransaction>(tx);
            },
            () =>
            {
                closeCount++;
                events.Add("CloseConnection");
                return Task.CompletedTask;
            },
            () =>
            {
                clearCount++;
                events.Add("ClearChangeTracker");
            },
            async (tx, ct) =>
            {
                events.Add("Operation");
                await tx.CommitAsync(ct);
                return Results.Ok(new { message = "saved" });
            },
            options,
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });

        var (statusCode, message) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status200OK, statusCode);
        Assert.Equal("saved", message);
        Assert.Equal([IsolationLevel.Serializable], isolationLevels);
        Assert.Single(createdTransactions);
        Assert.Equal(0, createdTransactions[0].RollbackCount);
        Assert.Equal(1, createdTransactions[0].DisposeCount);
        Assert.Equal(0, closeCount);
        Assert.Equal(0, clearCount);
        Assert.Empty(delays);
        Assert.Equal(["Begin:1", "Operation", "Commit:1", "Dispose:1"], events);

        var (genericValue, genericResult) = await SerializableTransactionExecutor.ExecuteCoreAsync<string>(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) => Task.FromResult<(string?, IResult?)>(("ok-value", null)),
            options);

        Assert.Equal("ok-value", genericValue);
        Assert.Null(genericResult);
    }

    [Fact]
    public async Task ExecuteCoreAsync_TransientSqlDeadlock_RetriesWithLinearBackoffAndSucceeds()
    {
        var attempts = 0;
        var clearCount = 0;
        var closeCount = 0;
        var delays = new List<TimeSpan>();
        var transactions = new List<FakeDbContextTransaction>();
        var events = new List<string>();

        var options = SerializableTransactionOptions.ForEntity("customer interaction");

        var result = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) =>
            {
                attempts++;
                var tx = new FakeDbContextTransaction(events, attempts);
                transactions.Add(tx);
                events.Add($"Begin:{attempts}");
                return Task.FromResult<IDbContextTransaction>(tx);
            },
            () =>
            {
                closeCount++;
                events.Add("CloseConnection");
                return Task.CompletedTask;
            },
            () =>
            {
                clearCount++;
                events.Add("ClearChangeTracker");
            },
            (_, _) =>
            {
                events.Add($"Operation:{attempts}");
                if (attempts == 1)
                {
                    throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber, "Deadlock victim");
                }

                if (attempts == 2)
                {
                    throw new DbUpdateException(
                        "Deadlock wrapped in DbUpdateException",
                        CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber, "Deadlock victim"));
                }

                return Task.FromResult(Results.Ok(new { message = "recovered" }));
            },
            options,
            (delay, _) =>
            {
                delays.Add(delay);
                events.Add($"Delay:{(int)delay.TotalMilliseconds}");
                return Task.CompletedTask;
            });

        var (statusCode, message) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status200OK, statusCode);
        Assert.Equal("recovered", message);
        Assert.Equal(3, attempts);
        Assert.Equal(2, clearCount);
        Assert.Equal(2, closeCount);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], delays);
        Assert.All(transactions, tx => Assert.Equal(1, tx.DisposeCount));
        Assert.Equal(1, transactions[0].RollbackCount);
        Assert.Equal(1, transactions[1].RollbackCount);
        Assert.Equal(0, transactions[2].RollbackCount);
    }

    [Fact]
    public async Task ExecuteCoreAsync_TransientRetriesExhausted_ReturnsConfiguredConflictWithoutFinalDelay()
    {
        var entityAttempts = 0;
        var entityDelays = new List<TimeSpan>();
        var buyerInquiryOptions = SerializableTransactionOptions.ForEntity("buyer inquiry");

        var entityResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                entityAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
            },
            buyerInquiryOptions,
            (delay, _) =>
            {
                entityDelays.Add(delay);
                return Task.CompletedTask;
            });

        var (entityStatus, entityMessage) = await ExecuteResultAsync(entityResult);
        Assert.Equal(StatusCodes.Status409Conflict, entityStatus);
        Assert.Equal(
            "Concurrency conflict: another concurrent update modified the buyer inquiry or related records. Please retry.",
            entityMessage);
        Assert.Equal(3, entityAttempts);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], entityDelays);

        var highContentionAttempts = 0;
        var highContentionDelays = new List<TimeSpan>();
        var highContentionOptions = SerializableTransactionOptions.ForHighContention();

        var highContentionResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                highContentionAttempts++;
                if (highContentionAttempts <= 2)
                {
                    throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
                }

                throw new RecordCodeLockConcurrencyException(
                    "RecordCodeSeq:1:LEAD:2026",
                    RecordCodeLockConcurrencyException.AppLockTimeoutCode);
            },
            highContentionOptions,
            (delay, _) =>
            {
                highContentionDelays.Add(delay);
                return Task.CompletedTask;
            });

        var (hcStatus, hcMessage) = await ExecuteResultAsync(highContentionResult);
        Assert.Equal(StatusCodes.Status409Conflict, hcStatus);
        Assert.Equal(SerializableTransactionExecutor.DefaultTransientConflictMessage, hcMessage);
        Assert.Equal(5, highContentionAttempts);
        Assert.Equal(
            [
                TimeSpan.FromMilliseconds(25),
                TimeSpan.FromMilliseconds(50),
                TimeSpan.FromMilliseconds(75),
                TimeSpan.FromMilliseconds(100)
            ],
            highContentionDelays);

        var customExhaustedOptions = SerializableTransactionOptions.ForHighContention(maxRetries: 2) with
        {
            OnRetriesExhaustedAsync = _ => Task.FromResult<IResult?>(
                Results.Conflict(new { message = "Custom exhausted fallback reached." }))
        };

        var customResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) => throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber),
            customExhaustedOptions,
            (_, _) => Task.CompletedTask);

        var (customStatus, customMessage) = await ExecuteResultAsync(customResult);
        Assert.Equal(StatusCodes.Status409Conflict, customStatus);
        Assert.Equal("Custom exhausted fallback reached.", customMessage);
    }

    [Fact]
    public async Task ExecuteCoreAsync_CancellationRequested_RollsBackDisposesAndPropagatesWithoutRetry()
    {
        using var operationCts = new CancellationTokenSource();
        var operationEvents = new List<string>();
        var operationDelays = 0;
        var closeCount = 0;
        var clearCount = 0;

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) =>
                {
                    var tx = new FakeDbContextTransaction(operationEvents, 1);
                    operationEvents.Add("Begin:1");
                    return Task.FromResult<IDbContextTransaction>(tx);
                },
                () =>
                {
                    closeCount++;
                    return Task.CompletedTask;
                },
                () => clearCount++,
                (_, _) =>
                {
                    operationEvents.Add("CancelInOperation");
                    operationCts.Cancel();
                    throw new OperationCanceledException(operationCts.Token);
                },
                SerializableTransactionOptions.ForEntity("buyer inquiry"),
                (_, _) =>
                {
                    operationDelays++;
                    return Task.CompletedTask;
                },
                operationCts.Token));

        Assert.Equal(["Begin:1", "CancelInOperation", "Rollback:1", "Dispose:1"], operationEvents);
        Assert.Equal(0, operationDelays);
        Assert.Equal(0, closeCount);
        Assert.Equal(0, clearCount);

        using var delayCts = new CancellationTokenSource();
        var attemptsDuringDelayCancel = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) =>
                {
                    attemptsDuringDelayCancel++;
                    return Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([]));
                },
                () => Task.CompletedTask,
                () => { },
                (_, _) => throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber),
                SerializableTransactionOptions.ForEntity("buyer inquiry"),
                (_, ct) =>
                {
                    delayCts.Cancel();
                    return Task.FromCanceled(ct);
                },
                delayCts.Token));

        Assert.Equal(1, attemptsDuringDelayCancel);
    }

    [Fact]
    public async Task ExecuteCoreAsync_CleanupOrderAndFaultTolerance_SwallowsRollbackDisposeAndCloseErrors()
    {
        var events = new List<string>();
        var transactions = new List<FakeDbContextTransaction>();
        var attempts = 0;

        var result = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) =>
            {
                attempts++;
                var tx = new FakeDbContextTransaction(events, attempts)
                {
                    ThrowOnRollback = attempts == 1,
                    ThrowOnDispose = attempts == 1
                };
                transactions.Add(tx);
                events.Add($"Begin:{attempts}");
                return Task.FromResult<IDbContextTransaction>(tx);
            },
            () =>
            {
                events.Add("CloseConnection");
                if (attempts == 1)
                {
                    throw new InvalidOperationException("Simulated connection close failure");
                }

                return Task.CompletedTask;
            },
            () => events.Add("ClearChangeTracker"),
            (_, _) =>
            {
                events.Add($"Operation:{attempts}");
                if (attempts == 1)
                {
                    throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
                }

                return Task.FromResult(Results.Ok(new { message = "done" }));
            },
            SerializableTransactionOptions.ForEntity("buyer inquiry"),
            (delay, _) =>
            {
                events.Add($"Delay:{(int)delay.TotalMilliseconds}");
                return Task.CompletedTask;
            });

        // Verify SafeCloseConnectionAsync(DbContext) also swallows provider/connection failures
        // and null helpers are safe no-ops.
        await using var unconfiguredDb = new TenantCRMdbContext(
            new DbContextOptionsBuilder<TenantCRMdbContext>().Options);
        await SerializableTransactionExecutor.SafeRollbackAsync(null);
        await SerializableTransactionExecutor.SafeDisposeTransactionAsync(null);
        await SerializableTransactionExecutor.SafeCloseConnectionAsync(null);
        await SerializableTransactionExecutor.SafeCloseConnectionAsync(unconfiguredDb);

        var (statusCode, message) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status200OK, statusCode);
        Assert.Equal("done", message);
        Assert.Equal(1, transactions[0].DisposeCount);
        Assert.Equal(1, transactions[1].DisposeCount);
        Assert.Equal(
            [
                "Begin:1",
                "Operation:1",
                "Rollback:1",
                "Dispose:1",
                "CloseConnection",
                "ClearChangeTracker",
                "Delay:25",
                "Begin:2",
                "Operation:2",
                "Dispose:2"
            ],
            events);
    }

    [Fact]
    public async Task EndpointSpecificConfiguration_PreservesConflictMessagesDetectionAndOptions()
    {
        var buyerConfig = SerializableTransactionOptions.ForEntity("buyer inquiry");
        var interactionConfig = SerializableTransactionOptions.ForEntity("customer interaction");

        // DbUpdateConcurrencyException messages match per-entity wording
        var buyerConcurrency = await ExecuteWithSingleFailureAsync(
            new DbUpdateConcurrencyException("concurrency"),
            buyerConfig);
        Assert.Equal(
            (StatusCodes.Status409Conflict, "Concurrency conflict: the buyer inquiry was modified concurrently."),
            await ExecuteResultAsync(buyerConcurrency));

        var interactionConcurrency = await ExecuteWithSingleFailureAsync(
            new DbUpdateConcurrencyException("concurrency"),
            interactionConfig);
        Assert.Equal(
            (StatusCodes.Status409Conflict, "Concurrency conflict: the customer interaction was modified concurrently."),
            await ExecuteResultAsync(interactionConcurrency));

        // Constraint conflict messages match per-entity wording for 547 / 2601 / 2627
        foreach (var sqlErrorNumber in new[]
                 {
                     SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber
                 })
        {
            var buyerConstraint = await ExecuteWithSingleFailureAsync(
                new DbUpdateException("constraint", CreateSqlException(sqlErrorNumber)),
                buyerConfig);
            Assert.Equal(
                (StatusCodes.Status409Conflict, "Unable to save the buyer inquiry update due to a database constraint conflict."),
                await ExecuteResultAsync(buyerConstraint));

            var interactionConstraint = await ExecuteWithSingleFailureAsync(
                new DbUpdateException("constraint", CreateSqlException(sqlErrorNumber)),
                interactionConfig);
            Assert.Equal(
                (StatusCodes.Status409Conflict, "Unable to save the customer interaction update due to a database constraint conflict."),
                await ExecuteResultAsync(interactionConstraint));
        }

        // Standard entity config does NOT swallow lock timeout (1222), applock exception, or non-transient SQL errors
        await Assert.ThrowsAsync<SqlException>(() =>
            ExecuteWithSingleFailureAsync(
                CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber),
                buyerConfig));

        await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
            ExecuteWithSingleFailureAsync(
                new RecordCodeLockConcurrencyException("RecordCodeSeq:1:INQ:2026", RecordCodeLockConcurrencyException.AppLockTimeoutCode),
                buyerConfig));

        await Assert.ThrowsAsync<SqlException>(() =>
            ExecuteWithSingleFailureAsync(CreateSqlException(50000), buyerConfig));

        // High-contention config (Commission/CustomerPayment) does NOT catch DbUpdateConcurrencyException or constraint DbUpdateException
        var highContentionConfig = SerializableTransactionOptions.ForHighContention();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("concurrency"), highContentionConfig));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            ExecuteWithSingleFailureAsync(
                new DbUpdateException("constraint", CreateSqlException(SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber)),
                highContentionConfig));

        // CloseConnectionOnTransientRetry = false skips closeConnectionAsync
        var closeCalled = false;
        var retryNoCloseAttempts = 0;
        var noCloseResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () =>
            {
                closeCalled = true;
                return Task.CompletedTask;
            },
            () => { },
            (_, _) =>
            {
                retryNoCloseAttempts++;
                if (retryNoCloseAttempts == 1)
                {
                    throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
                }

                return Task.FromResult(Results.Ok(new { message = "ok" }));
            },
            buyerConfig with { CloseConnectionOnTransientRetry = false },
            (_, _) => Task.CompletedTask);

        Assert.False(closeCalled);
        Assert.Equal((StatusCodes.Status200OK, "ok"), await ExecuteResultAsync(noCloseResult));

        // Custom ConstraintConflictResult mapper preserves endpoint-specific unique index messages
        var customConstraintConfig = buyerConfig with
        {
            ConstraintConflictResult = ex =>
            {
                var sqlMessage = (ex.InnerException as SqlException)?.Message ?? string.Empty;
                return sqlMessage.Contains("UX_Custom_Index", StringComparison.OrdinalIgnoreCase)
                    ? Results.Conflict(new { message = "Custom index conflict message." })
                    : Results.Conflict(new { message = "Fallback constraint conflict." });
            }
        };
        var customConstraintResult = await ExecuteWithSingleFailureAsync(
            new DbUpdateException(
                "unique index",
                CreateSqlException(
                    SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                    "Cannot insert duplicate key row in object with unique index 'UX_Custom_Index'.")),
            customConstraintConfig);
        Assert.Equal(
            (StatusCodes.Status409Conflict, "Custom index conflict message."),
            await ExecuteResultAsync(customConstraintResult));

        // Classification helpers
        var nestedTimeout = new InvalidOperationException(
            "outer",
            new DbUpdateException("mid", CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber)));
        Assert.True(SerializableTransactionExecutor.ContainsSqlError(
            nestedTimeout,
            SerializableTransactionExecutor.SqlLockTimeoutErrorNumber));
        Assert.False(SerializableTransactionExecutor.IsTransientSerializationDeadlock(nestedTimeout));
        Assert.True(SerializableTransactionExecutor.IsTransientSerializationConflict(nestedTimeout));
        Assert.True(SerializableTransactionExecutor.IsConstraintConflict(
            new DbUpdateException("fk", CreateSqlException(SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber))));
        Assert.False(SerializableTransactionExecutor.IsConstraintConflict(
            new DbUpdateException("generic", new InvalidOperationException("inner"))));
    }

    [Fact]
    public async Task ForEntity_PropertySubmissionAndFollowUpActivity_PreservesExactConflictMessagesAndRetryBehavior()
    {
        var cases = new[]
        {
            (EntityName: "property submission", Options: SerializableTransactionOptions.ForEntity("property submission")),
            (EntityName: "follow-up activity", Options: SerializableTransactionOptions.ForEntity("follow-up activity"))
        };

        foreach (var (entityName, options) in cases)
        {
            // 1. Deadlock retry exhaustion (3 attempts, 25ms + 50ms backoff)
            var attempts = 0;
            var delays = new List<TimeSpan>();
            var deadlockResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    attempts++;
                    throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
                },
                options,
                (delay, _) =>
                {
                    delays.Add(delay);
                    return Task.CompletedTask;
                });

            Assert.Equal(3, attempts);
            Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], delays);
            Assert.Equal(
                (StatusCodes.Status409Conflict, $"Concurrency conflict: another concurrent update modified the {entityName} or related records. Please retry."),
                await ExecuteResultAsync(deadlockResult));

            // 2. DbUpdateConcurrencyException
            var concurrencyResult = await ExecuteWithSingleFailureAsync(
                new DbUpdateConcurrencyException("concurrency"),
                options);
            Assert.Equal(
                (StatusCodes.Status409Conflict, $"Concurrency conflict: the {entityName} was modified concurrently."),
                await ExecuteResultAsync(concurrencyResult));

            // 3. Constraint DbUpdateException (547 / 2601 / 2627)
            foreach (var sqlErrorNumber in new[]
                     {
                         SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber,
                         SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                         SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber
                     })
            {
                var constraintResult = await ExecuteWithSingleFailureAsync(
                    new DbUpdateException("constraint", CreateSqlException(sqlErrorNumber)),
                    options);
                Assert.Equal(
                    (StatusCodes.Status409Conflict, $"Unable to save the {entityName} update due to a database constraint conflict."),
                    await ExecuteResultAsync(constraintResult));
            }

            // 4. Fallback conflict message
            Assert.Equal(
                (StatusCodes.Status409Conflict, $"Concurrency conflict: unable to complete the {entityName} update due to concurrent modifications."),
                await ExecuteResultAsync(options.FallbackConflictResult!()));

            // 5. Lock timeout (1222) and applock conflict propagate after 1 attempt
            var lockTimeoutAttempts = 0;
            await Assert.ThrowsAsync<SqlException>(() =>
                SerializableTransactionExecutor.ExecuteCoreAsync(
                    (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                    () => Task.CompletedTask,
                    () => { },
                    (_, _) =>
                    {
                        lockTimeoutAttempts++;
                        throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
                    },
                    options,
                    (_, _) => Task.CompletedTask));
            Assert.Equal(1, lockTimeoutAttempts);

            var appLockAttempts = 0;
            await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
                SerializableTransactionExecutor.ExecuteCoreAsync(
                    (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                    () => Task.CompletedTask,
                    () => { },
                    (_, _) =>
                    {
                        appLockAttempts++;
                        throw new RecordCodeLockConcurrencyException(
                            "RecordCodeSeq:1:SUB:2026",
                            RecordCodeLockConcurrencyException.AppLockTimeoutCode);
                    },
                    options,
                    (_, _) => Task.CompletedTask));
            Assert.Equal(1, appLockAttempts);
        }
    }

    [Fact]
    public async Task ViewingAppointmentSchedulingConfig_PreservesExactConflictMessagesAndRetryBehavior()
    {
        var config = ViewingAppointmentEndpoints.SerializableSchedulingConfig;

        Assert.Equal(3, config.MaxRetries);
        Assert.Equal(IsolationLevel.Serializable, config.IsolationLevel);
        Assert.Equal(25, config.RetryDelayStepMs);
        Assert.False(config.IncludeSqlLockTimeout);
        Assert.False(config.IncludeRecordCodeLockConflicts);
        Assert.False(config.WalkFullExceptionChainForDeadlock);
        Assert.True(config.CloseConnectionOnTransientRetry);
        Assert.True(config.CatchDbUpdateConcurrencyException);
        Assert.True(config.CatchConstraintConflict);
        Assert.False(config.WalkFullExceptionChainForConstraintConflict);

        // 1. Deadlock retry exhaustion (3 attempts, 25ms + 50ms delays, ChangeTracker cleared per failure)
        var exhaustedAttempts = 0;
        var exhaustedClearCount = 0;
        var exhaustedDelays = new List<TimeSpan>();
        var exhaustedResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => exhaustedClearCount++,
            (_, _) =>
            {
                exhaustedAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
            },
            config,
            (delay, _) =>
            {
                exhaustedDelays.Add(delay);
                return Task.CompletedTask;
            });

        Assert.Equal(3, exhaustedAttempts);
        Assert.Equal(3, exhaustedClearCount);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], exhaustedDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Scheduling conflict: another concurrent booking modified the same property or agent schedule. Please retry."),
            await ExecuteResultAsync(exhaustedResult));

        // 2. Transient deadlock recovery (fails on attempt 1 with SQL 1205, recovers on attempt 2)
        var recoveryAttempts = 0;
        var recoveryDelays = new List<TimeSpan>();
        var recoveryResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                recoveryAttempts++;
                if (recoveryAttempts == 1)
                {
                    throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
                }

                return Task.FromResult(Results.Ok(new { message = "scheduled" }));
            },
            config,
            (delay, _) =>
            {
                recoveryDelays.Add(delay);
                return Task.CompletedTask;
            });

        Assert.Equal(2, recoveryAttempts);
        Assert.Equal([TimeSpan.FromMilliseconds(25)], recoveryDelays);
        Assert.Equal((StatusCodes.Status200OK, "scheduled"), await ExecuteResultAsync(recoveryResult));

        // 3. DbUpdateConcurrencyException
        var concurrencyEvents = new List<string>();
        var concurrencyClears = 0;
        var concurrencyResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction(concurrencyEvents, 1)),
            () => Task.CompletedTask,
            () => concurrencyClears++,
            (_, _) => throw new DbUpdateConcurrencyException("concurrency"),
            config,
            (_, _) => Task.CompletedTask);

        Assert.Equal(1, concurrencyClears);
        Assert.Equal(["Rollback:1", "Dispose:1"], concurrencyEvents);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Scheduling conflict: the viewing appointment was modified concurrently."),
            await ExecuteResultAsync(concurrencyResult));

        // 4. Constraint DbUpdateException (547 / 2601 / 2627)
        foreach (var sqlErrorNumber in new[]
                 {
                     SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber
                 })
        {
            var constraintResult = await ExecuteWithSingleFailureAsync(
                new DbUpdateException("constraint", CreateSqlException(sqlErrorNumber)),
                config);
            Assert.Equal(
                (StatusCodes.Status409Conflict,
                 "Unable to save the viewing appointment due to a database constraint conflict."),
                await ExecuteResultAsync(constraintResult));
        }

        // 5. Fallback conflict result
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Scheduling conflict: unable to complete the booking due to concurrent updates."),
            await ExecuteResultAsync(config.FallbackConflictResult!()));

        // 6. Non-1205 errors (1222 lock timeout, RecordCodeLockConcurrencyException, 50000) propagate after 1 attempt
        var lockTimeoutAttempts = 0;
        await Assert.ThrowsAsync<SqlException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    lockTimeoutAttempts++;
                    throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, lockTimeoutAttempts);

        var appLockAttempts = 0;
        await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    appLockAttempts++;
                    throw new RecordCodeLockConcurrencyException(
                        "RecordCodeSeq:1:APT:2026",
                        RecordCodeLockConcurrencyException.AppLockTimeoutCode);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, appLockAttempts);

        var otherSqlAttempts = 0;
        await Assert.ThrowsAsync<SqlException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    otherSqlAttempts++;
                    throw CreateSqlException(50000);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, otherSqlAttempts);

        // 7. Cancellation propagates without retry after rollback + dispose
        using var cts = new CancellationTokenSource();
        var cancelEvents = new List<string>();
        var cancelDelays = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction(cancelEvents, 1)),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    cts.Cancel();
                    throw new OperationCanceledException(cts.Token);
                },
                config,
                (_, _) =>
                {
                    cancelDelays++;
                    return Task.CompletedTask;
                },
                cts.Token));

        Assert.Equal(["Rollback:1", "Dispose:1"], cancelEvents);
        Assert.Equal(0, cancelDelays);
    }

    [Fact]
    public async Task PropertyTransactionConfig_AndDuplicateKeyHandling_PreserveExactMessagesAndRetryBehavior()
    {
        var config = PropertyEndpoints.SerializableTransactionConfig;

        Assert.Equal(3, config.MaxRetries);
        Assert.Equal(IsolationLevel.Serializable, config.IsolationLevel);
        Assert.Equal(25, config.RetryDelayStepMs);
        Assert.False(config.IncludeSqlLockTimeout);
        Assert.False(config.IncludeRecordCodeLockConflicts);
        Assert.False(config.WalkFullExceptionChainForDeadlock);
        Assert.True(config.CloseConnectionOnTransientRetry);
        Assert.True(config.CatchDbUpdateConcurrencyException);
        Assert.True(config.CatchConstraintConflict);
        Assert.False(config.WalkFullExceptionChainForConstraintConflict);

        // 1. Deadlock retry exhaustion (3 attempts, 25ms + 50ms delays, ChangeTracker cleared per failure)
        var exhaustedAttempts = 0;
        var exhaustedClearCount = 0;
        var exhaustedDelays = new List<TimeSpan>();
        var exhaustedResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => exhaustedClearCount++,
            (_, _) =>
            {
                exhaustedAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
            },
            config,
            (delay, _) =>
            {
                exhaustedDelays.Add(delay);
                return Task.CompletedTask;
            });

        Assert.Equal(3, exhaustedAttempts);
        Assert.Equal(3, exhaustedClearCount);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], exhaustedDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent update modified the property or related records. Please retry."),
            await ExecuteResultAsync(exhaustedResult));

        // 2. DbUpdateConcurrencyException
        var concurrencyEvents = new List<string>();
        var concurrencyClears = 0;
        var concurrencyResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction(concurrencyEvents, 1)),
            () => Task.CompletedTask,
            () => concurrencyClears++,
            (_, _) => throw new DbUpdateConcurrencyException("concurrency"),
            config,
            (_, _) => Task.CompletedTask);

        Assert.Equal(1, concurrencyClears);
        Assert.Equal(["Rollback:1", "Dispose:1"], concurrencyEvents);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: the property was modified concurrently."),
            await ExecuteResultAsync(concurrencyResult));

        // 3. Outer Constraint DbUpdateException (547 / 2601 / 2627)
        foreach (var sqlErrorNumber in new[]
                 {
                     SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                     SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber
                 })
        {
            var constraintResult = await ExecuteWithSingleFailureAsync(
                new DbUpdateException("constraint", CreateSqlException(sqlErrorNumber)),
                config);
            Assert.Equal(
                (StatusCodes.Status409Conflict,
                 "Unable to save the property update due to a database constraint conflict."),
                await ExecuteResultAsync(constraintResult));
        }

        // 4. Fallback conflict result
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: unable to complete the property update due to concurrent modifications."),
            await ExecuteResultAsync(config.FallbackConflictResult!()));

        // 5. Non-1205 errors (1222 lock timeout, RecordCodeLockConcurrencyException, 50000) propagate after 1 attempt
        var lockTimeoutAttempts = 0;
        await Assert.ThrowsAsync<SqlException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    lockTimeoutAttempts++;
                    throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, lockTimeoutAttempts);

        var appLockAttempts = 0;
        await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    appLockAttempts++;
                    throw new RecordCodeLockConcurrencyException(
                        "RecordCodeSeq:1:PROP:2026",
                        RecordCodeLockConcurrencyException.AppLockTimeoutCode);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, appLockAttempts);

        var otherSqlAttempts = 0;
        await Assert.ThrowsAsync<SqlException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    otherSqlAttempts++;
                    throw CreateSqlException(50000);
                },
                config,
                (_, _) => Task.CompletedTask));
        Assert.Equal(1, otherSqlAttempts);

        // 6. Cancellation propagates without retry after rollback + dispose
        using var cts = new CancellationTokenSource();
        var cancelEvents = new List<string>();
        var cancelDelays = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction(cancelEvents, 1)),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    cts.Cancel();
                    throw new OperationCanceledException(cts.Token);
                },
                config,
                (_, _) =>
                {
                    cancelDelays++;
                    return Task.CompletedTask;
                },
                cts.Token));

        Assert.Equal(["Rollback:1", "Dispose:1"], cancelEvents);
        Assert.Equal(0, cancelDelays);

        // 7. PropertyEndpoints.IsDuplicateKeyError predicate & inner duplicate-code catch compatibility
        Assert.True(PropertyEndpoints.IsDuplicateKeyError(
            new DbUpdateException("idx", CreateSqlException(SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber))));
        Assert.True(PropertyEndpoints.IsDuplicateKeyError(
            new DbUpdateException("uq", CreateSqlException(SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber))));
        Assert.False(PropertyEndpoints.IsDuplicateKeyError(
            new DbUpdateException("fk", CreateSqlException(SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber))));
        Assert.False(PropertyEndpoints.IsDuplicateKeyError(
            new DbUpdateException("dl", CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber))));
        Assert.False(PropertyEndpoints.IsDuplicateKeyError(
            new DbUpdateException("other", new InvalidOperationException("inner"))));

        var dupEvents = new List<string>();
        var dupTx = new FakeDbContextTransaction(dupEvents, 1);
        var dupOuterClears = 0;
        var dupInnerCleared = false;
        var dupResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(dupTx),
            () => Task.CompletedTask,
            () => dupOuterClears++,
            async (tx, ct) =>
            {
                try
                {
                    throw new DbUpdateException(
                        "duplicate PropertyCode",
                        CreateSqlException(SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber));
                }
                catch (DbUpdateException ex) when (PropertyEndpoints.IsDuplicateKeyError(ex))
                {
                    await tx.RollbackAsync(ct);
                    dupInnerCleared = true;
                    return Results.Conflict(new
                    {
                        message = "A property with PropertyCode 'PROP-2026-000001' already exists."
                    });
                }
            },
            config,
            (_, _) => Task.CompletedTask);

        Assert.True(dupInnerCleared);
        Assert.Equal(0, dupOuterClears);
        Assert.Equal(["Rollback:1", "Dispose:1"], dupEvents);
        Assert.Equal(1, dupTx.DisposeCount);
        Assert.Equal(
            (StatusCodes.Status409Conflict, "A property with PropertyCode 'PROP-2026-000001' already exists."),
            await ExecuteResultAsync(dupResult));
    }

    [Fact]
    public async Task OfferAndSalesOpportunityConfigs_PreserveUniqueIndexConflictMessagesAndRetryBehavior()
    {
        var offerConfig = OfferEndpoints.SerializableTransactionConfig;
        var salesOppConfig = SalesOpportunityEndpoints.SerializableTransactionConfig;

        foreach (var cfg in new[] { offerConfig, salesOppConfig })
        {
            Assert.Equal(3, cfg.MaxRetries);
            Assert.Equal(IsolationLevel.Serializable, cfg.IsolationLevel);
            Assert.Equal(25, cfg.RetryDelayStepMs);
            Assert.False(cfg.IncludeSqlLockTimeout);
            Assert.False(cfg.IncludeRecordCodeLockConflicts);
            Assert.False(cfg.WalkFullExceptionChainForDeadlock);
            Assert.True(cfg.CloseConnectionOnTransientRetry);
            Assert.True(cfg.CatchDbUpdateConcurrencyException);
            Assert.True(cfg.CatchConstraintConflict);
            Assert.False(cfg.WalkFullExceptionChainForConstraintConflict);

            // Non-1205 lock timeout (1222) and applock conflict propagate after 1 attempt
            var timeoutAttempts = 0;
            await Assert.ThrowsAsync<SqlException>(() =>
                SerializableTransactionExecutor.ExecuteCoreAsync(
                    (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                    () => Task.CompletedTask,
                    () => { },
                    (_, _) =>
                    {
                        timeoutAttempts++;
                        throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
                    },
                    cfg,
                    (_, _) => Task.CompletedTask));
            Assert.Equal(1, timeoutAttempts);

            var appLockAttempts = 0;
            await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
                SerializableTransactionExecutor.ExecuteCoreAsync(
                    (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                    () => Task.CompletedTask,
                    () => { },
                    (_, _) =>
                    {
                        appLockAttempts++;
                        throw new RecordCodeLockConcurrencyException(
                            "RecordCodeSeq:1:OFR:2026",
                            RecordCodeLockConcurrencyException.AppLockTimeoutCode);
                    },
                    cfg,
                    (_, _) => Task.CompletedTask));
            Assert.Equal(1, appLockAttempts);
        }

        // Offer deadlock exhaustion (3 attempts, [25ms, 50ms]), concurrency, fallback, and 3 unique indexes
        var offerAttempts = 0;
        var offerDelays = new List<TimeSpan>();
        var offerDeadlock = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                offerAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
            },
            offerConfig,
            (d, _) =>
            {
                offerDelays.Add(d);
                return Task.CompletedTask;
            });
        Assert.Equal(3, offerAttempts);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], offerDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent transaction modified the same offer, opportunity, or property. Please retry."),
            await ExecuteResultAsync(offerDeadlock));

        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: the offer or sales opportunity was modified concurrently."),
            await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("c"), offerConfig)));

        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: unable to complete the offer operation due to concurrent updates."),
            await ExecuteResultAsync(offerConfig.FallbackConflictResult!()));

        foreach (var (indexMessage, expectedMessage) in new[]
                 {
                     ("Cannot insert duplicate key row with unique index 'UX_SalesOpportunities_Property_Won'.",
                      "Cannot accept the offer because the property already has an active Won sales opportunity."),
                     ("Cannot insert duplicate key row with unique index 'UX_Offers_SalesOpportunity_Submitted'.",
                      "This sales opportunity already has an active Submitted offer."),
                     ("Cannot insert duplicate key row with unique index 'UX_Offers_SalesOpportunity_Accepted'.",
                      "This sales opportunity already has an active Accepted offer."),
                     ("Foreign key conflict on generic constraint",
                      "Unable to save the offer update due to a database constraint conflict.")
                 })
        {
            var res = await ExecuteWithSingleFailureAsync(
                new DbUpdateException(
                    "constraint",
                    CreateSqlException(SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber, indexMessage)),
                offerConfig);
            Assert.Equal((StatusCodes.Status409Conflict, expectedMessage), await ExecuteResultAsync(res));
        }

        // SalesOpportunity deadlock exhaustion (3 attempts, [25ms, 50ms]), concurrency, fallback, and 2 unique indexes
        var oppAttempts = 0;
        var oppDelays = new List<TimeSpan>();
        var oppDeadlock = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                oppAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber);
            },
            salesOppConfig,
            (d, _) =>
            {
                oppDelays.Add(d);
                return Task.CompletedTask;
            });
        Assert.Equal(3, oppAttempts);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], oppDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent update modified the sales opportunity or its offers. Please retry."),
            await ExecuteResultAsync(oppDeadlock));

        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: the sales opportunity was modified concurrently."),
            await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("c"), salesOppConfig)));

        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: unable to complete the sales opportunity update due to concurrent modifications."),
            await ExecuteResultAsync(salesOppConfig.FallbackConflictResult!()));

        foreach (var (indexMessage, expectedMessage) in new[]
                 {
                     ("Cannot insert duplicate key row with unique index 'UX_SalesOpportunities_Lead_Property_Open'.",
                      "An active open sales opportunity already exists for this Lead and Property."),
                     ("Cannot insert duplicate key row with unique index 'UX_SalesOpportunities_Property_Won'.",
                      "This Property already has an active Won sales opportunity."),
                     ("Constraint conflict on generic FK",
                      "Unable to save the sales opportunity update due to a database constraint conflict.")
                 })
        {
            var res = await ExecuteWithSingleFailureAsync(
                new DbUpdateException(
                    "constraint",
                    CreateSqlException(SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber, indexMessage)),
                salesOppConfig);
            Assert.Equal((StatusCodes.Status409Conflict, expectedMessage), await ExecuteResultAsync(res));
        }
    }

    [Fact]
    public async Task HighContentionEndpoints_CustomerPaymentCommissionAndLead_PreserveFiveRetryAndCompatibilityBehavior()
    {
        var paymentConfig = CustomerPaymentEndpoints.SerializableTransactionConfig;
        var commissionConfig = CommissionEndpoints.SerializableTransactionConfig;

        foreach (var cfg in new[] { paymentConfig, commissionConfig })
        {
            Assert.Equal(5, cfg.MaxRetries);
            Assert.Equal(IsolationLevel.Serializable, cfg.IsolationLevel);
            Assert.Equal(25, cfg.RetryDelayStepMs);
            Assert.True(cfg.IncludeSqlLockTimeout);
            Assert.True(cfg.IncludeRecordCodeLockConflicts);
            Assert.True(cfg.WalkFullExceptionChainForDeadlock);
            Assert.True(cfg.CloseConnectionOnTransientRetry);
            Assert.False(cfg.CatchDbUpdateConcurrencyException);
            Assert.False(cfg.CatchConstraintConflict);

            // 5 attempts with [25, 50, 75, 100]ms backoff across 1205, 1222 (wrapped), and RecordCodeLockConcurrencyException
            var attempts = 0;
            var delays = new List<TimeSpan>();
            var exhaustedResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
                (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
                () => Task.CompletedTask,
                () => { },
                (_, _) =>
                {
                    attempts++;
                    return attempts switch
                    {
                        1 => throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber),
                        2 => throw new InvalidOperationException(
                            "wrapped timeout",
                            CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber)),
                        _ => throw new RecordCodeLockConcurrencyException(
                            "RecordCodeSeq:1:PAY:2026",
                            RecordCodeLockConcurrencyException.AppLockDeadlockVictimCode)
                    };
                },
                cfg,
                (d, _) =>
                {
                    delays.Add(d);
                    return Task.CompletedTask;
                });

            Assert.Equal(5, attempts);
            Assert.Equal(
                [
                    TimeSpan.FromMilliseconds(25),
                    TimeSpan.FromMilliseconds(50),
                    TimeSpan.FromMilliseconds(75),
                    TimeSpan.FromMilliseconds(100)
                ],
                delays);
            Assert.Equal(
                (StatusCodes.Status409Conflict, SerializableTransactionExecutor.DefaultTransientConflictMessage),
                await ExecuteResultAsync(exhaustedResult));

            // DbUpdateConcurrencyException and constraint DbUpdateException propagate (not swallowed)
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("concurrency"), cfg));
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                ExecuteWithSingleFailureAsync(
                    new DbUpdateException("uq", CreateSqlException(SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber)),
                    cfg));
        }

        // CommissionEndpoints generic <T> tuple execution path
        var (tupleId, tupleError) = await SerializableTransactionExecutor.ExecuteCoreAsync<int>(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) => Task.FromResult<(int, IResult?)>((42, null)),
            commissionConfig);
        Assert.Equal(42, tupleId);
        Assert.Null(tupleError);

        // LeadEndpoints 5-retry + concurrency/nested-constraint 409 + OnRetriesExhaustedAsync + compatibility wrapper
        var leadConfig = LeadEndpoints.SerializableTransactionConfig;
        Assert.Equal(5, leadConfig.MaxRetries);
        Assert.True(leadConfig.IncludeSqlLockTimeout);
        Assert.True(leadConfig.IncludeRecordCodeLockConflicts);
        Assert.True(leadConfig.WalkFullExceptionChainForDeadlock);
        Assert.True(leadConfig.CatchDbUpdateConcurrencyException);
        Assert.True(leadConfig.CatchConstraintConflict);
        Assert.True(leadConfig.WalkFullExceptionChainForConstraintConflict);

        var leadAttempts = 0;
        var leadDelays = new List<TimeSpan>();
        var leadDeadlock = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                leadAttempts++;
                throw CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber);
            },
            leadConfig,
            (d, _) =>
            {
                leadDelays.Add(d);
                return Task.CompletedTask;
            });
        Assert.Equal(5, leadAttempts);
        Assert.Equal(4, leadDelays.Count);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent update modified the lead or related records. Please retry."),
            await ExecuteResultAsync(leadDeadlock));

        var leadExhaustedOverride = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) => throw CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber),
            leadConfig with
            {
                OnRetriesExhaustedAsync = _ => Task.FromResult<IResult?>(
                    Results.Conflict(new { message = "Lead with ID 99 has already been converted to a customer." }))
            },
            (_, _) => Task.CompletedTask);
        Assert.Equal(
            (StatusCodes.Status409Conflict, "Lead with ID 99 has already been converted to a customer."),
            await ExecuteResultAsync(leadExhaustedOverride));

        Assert.Equal(
            (StatusCodes.Status409Conflict, "Concurrency conflict: the lead was modified concurrently."),
            await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("c"), leadConfig)));

        var nestedConstraint = new DbUpdateException(
            "outer",
            new InvalidOperationException(
                "mid",
                CreateSqlException(SerializableTransactionExecutor.SqlForeignKeyViolationErrorNumber)));
        Assert.Equal(
            (StatusCodes.Status409Conflict, "Unable to save the lead update due to a database constraint conflict."),
            await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(nestedConstraint, leadConfig)));

        Assert.Equal(
            (StatusCodes.Status409Conflict, "Concurrency conflict: unable to complete the lead update due to concurrent modifications."),
            await ExecuteResultAsync(leadConfig.FallbackConflictResult!()));

        Assert.True(LeadEndpoints.IsTransientSerializationConflict(
            CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber)));
        Assert.True(LeadEndpoints.IsTransientSerializationConflict(
            CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber)));
        Assert.False(LeadEndpoints.IsTransientSerializationConflict(new InvalidOperationException("non-transient")));
    }

    [Fact]
    public async Task UserEndpointsIdentityConfigs_PreserveReadCommittedOneAttemptAndSerializableThreeAttemptBehavior()
    {
        var readCommitted = UserEndpoints.IdentityReadCommittedConfig;
        var serializable = UserEndpoints.IdentitySerializableConfig;

        Assert.Equal(1, readCommitted.MaxRetries);
        Assert.Equal(IsolationLevel.ReadCommitted, readCommitted.IsolationLevel);
        Assert.True(readCommitted.WalkFullExceptionChainForDeadlock);
        Assert.False(readCommitted.IncludeSqlLockTimeout);
        Assert.False(readCommitted.IncludeRecordCodeLockConflicts);
        Assert.True(readCommitted.CatchDbUpdateConcurrencyException);
        Assert.True(readCommitted.CatchConstraintConflict);
        Assert.False(readCommitted.WalkFullExceptionChainForConstraintConflict);

        Assert.Equal(3, serializable.MaxRetries);
        Assert.Equal(IsolationLevel.Serializable, serializable.IsolationLevel);
        Assert.True(serializable.WalkFullExceptionChainForDeadlock);
        Assert.False(serializable.IncludeSqlLockTimeout);
        Assert.False(serializable.IncludeRecordCodeLockConflicts);

        // Deep inner-exception SQL 1205 deadlock: ReadCommitted does 1 attempt with 0 delays
        var rcAttempts = 0;
        var rcDelays = new List<TimeSpan>();
        var rcIsoLevels = new List<IsolationLevel>();
        var deepDeadlock = new InvalidOperationException(
            "outer",
            new InvalidOperationException(
                "middle",
                CreateSqlException(SerializableTransactionExecutor.SqlDeadlockErrorNumber)));

        var rcDeadlockResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (iso, _) =>
            {
                rcIsoLevels.Add(iso);
                return Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([]));
            },
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                rcAttempts++;
                throw deepDeadlock;
            },
            readCommitted,
            (d, _) =>
            {
                rcDelays.Add(d);
                return Task.CompletedTask;
            });

        Assert.Equal([IsolationLevel.ReadCommitted], rcIsoLevels);
        Assert.Equal(1, rcAttempts);
        Assert.Empty(rcDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent update modified a company user or role assignment. Please retry."),
            await ExecuteResultAsync(rcDeadlockResult));

        // Deep inner-exception SQL 1205 deadlock: Serializable does 3 attempts with [25ms, 50ms] delays
        var serAttempts = 0;
        var serDelays = new List<TimeSpan>();
        var serIsoLevels = new List<IsolationLevel>();
        var serDeadlockResult = await SerializableTransactionExecutor.ExecuteCoreAsync(
            (iso, _) =>
            {
                serIsoLevels.Add(iso);
                return Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([]));
            },
            () => Task.CompletedTask,
            () => { },
            (_, _) =>
            {
                serAttempts++;
                throw deepDeadlock;
            },
            serializable,
            (d, _) =>
            {
                serDelays.Add(d);
                return Task.CompletedTask;
            });

        Assert.Equal([IsolationLevel.Serializable, IsolationLevel.Serializable, IsolationLevel.Serializable], serIsoLevels);
        Assert.Equal(3, serAttempts);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)], serDelays);
        Assert.Equal(
            (StatusCodes.Status409Conflict,
             "Concurrency conflict: another concurrent update modified a company user or role assignment. Please retry."),
            await ExecuteResultAsync(serDeadlockResult));

        // Concurrency, constraint (547/2601/2627), and fallback conflict messages
        foreach (var cfg in new[] { readCommitted, serializable })
        {
            Assert.Equal(
                (StatusCodes.Status409Conflict,
                 "Concurrency conflict: the user account or role membership was modified concurrently. Please retry."),
                await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(new DbUpdateConcurrencyException("c"), cfg)));

            Assert.Equal(
                (StatusCodes.Status409Conflict,
                 "Unable to save the user update due to a database constraint conflict."),
                await ExecuteResultAsync(await ExecuteWithSingleFailureAsync(
                    new DbUpdateException("uq", CreateSqlException(SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber)),
                    cfg)));

            Assert.Equal(
                (StatusCodes.Status409Conflict,
                 "Concurrency conflict: the user account or role membership was modified concurrently. Please retry."),
                await ExecuteResultAsync(cfg.FallbackConflictResult!()));

            // Lock timeout 1222 and RecordCodeLockConcurrencyException propagate without retry
            await Assert.ThrowsAsync<SqlException>(() =>
                ExecuteWithSingleFailureAsync(
                    CreateSqlException(SerializableTransactionExecutor.SqlLockTimeoutErrorNumber),
                    cfg));
            await Assert.ThrowsAsync<RecordCodeLockConcurrencyException>(() =>
                ExecuteWithSingleFailureAsync(
                    new RecordCodeLockConcurrencyException("RecordCodeSeq:1:USR:2026", RecordCodeLockConcurrencyException.AppLockTimeoutCode),
                    cfg));
        }
    }

    private static Task<IResult> ExecuteWithSingleFailureAsync(
        Exception exceptionToThrow,
        SerializableTransactionOptions options) =>
        SerializableTransactionExecutor.ExecuteCoreAsync(
            (_, _) => Task.FromResult<IDbContextTransaction>(new FakeDbContextTransaction([])),
            () => Task.CompletedTask,
            () => { },
            (_, _) => throw exceptionToThrow,
            options,
            (_, _) => Task.CompletedTask);

    private static async Task<(int StatusCode, string? Message)> ExecuteResultAsync(IResult result)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider()
        };
        context.Response.Body = new MemoryStream();

        await result.ExecuteAsync(context);

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        string? message = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var messageElement))
            {
                message = messageElement.GetString();
            }
        }

        return (context.Response.StatusCode, message);
    }

    private static SqlException CreateSqlException(int errorNumber, string message = "Simulated SQL failure")
    {
        var sqlError = CreateSqlError(errorNumber, message);
        var collectionCtor = typeof(SqlErrorCollection).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            Type.EmptyTypes,
            modifiers: null)
            ?? throw new InvalidOperationException("Unable to locate SqlErrorCollection internal constructor.");

        var errorCollection = (SqlErrorCollection)collectionCtor.Invoke(null);
        var addMethod = typeof(SqlErrorCollection).GetMethod(
            "Add",
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(SqlError)],
            modifiers: null)
            ?? throw new InvalidOperationException("Unable to locate SqlErrorCollection.Add(SqlError).");

        addMethod.Invoke(errorCollection, [sqlError]);

        var createException = typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .FirstOrDefault(m =>
            {
                if (!string.Equals(m.Name, "CreateException", StringComparison.Ordinal))
                {
                    return false;
                }

                var parameters = m.GetParameters();
                return parameters.Length == 2 &&
                       parameters[0].ParameterType == typeof(SqlErrorCollection) &&
                       parameters[1].ParameterType == typeof(string);
            })
            ?? throw new InvalidOperationException("Unable to locate SqlException.CreateException(SqlErrorCollection, string).");

        var exception = (SqlException)createException.Invoke(null, [errorCollection, "16.0.0"])!;
        Assert.Equal(errorNumber, exception.Number);
        return exception;
    }

    private static SqlError CreateSqlError(int errorNumber, string message)
    {
        var constructors = typeof(SqlError)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .OrderByDescending(c => c.GetParameters().Length);

        foreach (var ctor in constructors)
        {
            var parameters = ctor.GetParameters();
            if (parameters.Length < 7 || parameters[0].ParameterType != typeof(int))
            {
                continue;
            }

            var args = new object?[parameters.Length];
            args[0] = errorNumber;
            args[1] = (byte)1;
            args[2] = (byte)16;
            args[3] = "localhost";
            args[4] = message;
            args[5] = "proc";
            args[6] = 1;

            for (var i = 7; i < parameters.Length; i++)
            {
                var paramType = parameters[i].ParameterType;
                args[i] = paramType == typeof(Exception)
                    ? null
                    : paramType.IsValueType
                        ? Activator.CreateInstance(paramType)
                        : null;
            }

            return (SqlError)ctor.Invoke(args);
        }

        throw new InvalidOperationException("Unable to locate compatible SqlError internal constructor.");
    }

    private sealed class FakeDbContextTransaction : IDbContextTransaction
    {
        private readonly List<string> _events;

        public FakeDbContextTransaction(List<string> events, int id = 1)
        {
            _events = events;
            Id = id;
        }

        public int Id { get; }
        public Guid TransactionId { get; } = Guid.NewGuid();
        public int RollbackCount { get; private set; }
        public int DisposeCount { get; private set; }
        public bool ThrowOnRollback { get; init; }
        public bool ThrowOnDispose { get; init; }

        public void Commit() => _events.Add($"Commit:{Id}");

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            _events.Add($"Commit:{Id}");
            return Task.CompletedTask;
        }

        public void Rollback() => RollbackAsync(CancellationToken.None).GetAwaiter().GetResult();

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            RollbackCount++;
            _events.Add($"Rollback:{Id}");
            if (ThrowOnRollback)
            {
                throw new InvalidOperationException("Simulated zombied transaction rollback failure.");
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            DisposeCount++;
            _events.Add($"Dispose:{Id}");
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            _events.Add($"Dispose:{Id}");
            if (ThrowOnDispose)
            {
                throw new InvalidOperationException("Simulated transaction dispose failure.");
            }

            return ValueTask.CompletedTask;
        }
    }
}
