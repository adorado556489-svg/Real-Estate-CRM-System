using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace RealEstate.api.Services;

internal sealed record SerializableTransactionOptions
{
    public int MaxRetries { get; init; } = SerializableTransactionExecutor.DefaultMaxRetries;
    public IsolationLevel IsolationLevel { get; init; } = IsolationLevel.Serializable;
    public int RetryDelayStepMs { get; init; } = SerializableTransactionExecutor.DefaultRetryDelayStepMs;
    public bool IncludeSqlLockTimeout { get; init; }
    public bool IncludeRecordCodeLockConflicts { get; init; }
    public bool WalkFullExceptionChainForDeadlock { get; init; }
    public bool CloseConnectionOnTransientRetry { get; init; } = true;
    public bool CatchDbUpdateConcurrencyException { get; init; } = true;
    public bool CatchConstraintConflict { get; init; } = true;
    public bool WalkFullExceptionChainForConstraintConflict { get; init; }
    public Func<Exception, bool>? CustomTransientConflictPredicate { get; init; }
    public Func<CancellationToken, Task<IResult?>>? OnRetriesExhaustedAsync { get; init; }
    public Func<IResult> TransientRetriesExhaustedResult { get; init; } = static () =>
        Results.Conflict(new { message = SerializableTransactionExecutor.DefaultTransientConflictMessage });
    public Func<DbUpdateConcurrencyException, IResult>? ConcurrencyConflictResult { get; init; }
    public Func<DbUpdateException, IResult>? ConstraintConflictResult { get; init; }
    public Func<IResult>? FallbackConflictResult { get; init; }

    public static SerializableTransactionOptions ForEntity(
        string entityDisplayName,
        int maxRetries = SerializableTransactionExecutor.DefaultMaxRetries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityDisplayName);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRetries, 1);

        var entity = entityDisplayName.Trim();

        return new SerializableTransactionOptions
        {
            MaxRetries = maxRetries,
            IsolationLevel = IsolationLevel.Serializable,
            RetryDelayStepMs = SerializableTransactionExecutor.DefaultRetryDelayStepMs,
            IncludeSqlLockTimeout = false,
            IncludeRecordCodeLockConflicts = false,
            WalkFullExceptionChainForDeadlock = false,
            CloseConnectionOnTransientRetry = true,
            CatchDbUpdateConcurrencyException = true,
            CatchConstraintConflict = true,
            WalkFullExceptionChainForConstraintConflict = false,
            TransientRetriesExhaustedResult = () => Results.Conflict(new
            {
                message = $"Concurrency conflict: another concurrent update modified the {entity} or related records. Please retry."
            }),
            ConcurrencyConflictResult = _ => Results.Conflict(new
            {
                message = $"Concurrency conflict: the {entity} was modified concurrently."
            }),
            ConstraintConflictResult = _ => Results.Conflict(new
            {
                message = $"Unable to save the {entity} update due to a database constraint conflict."
            }),
            FallbackConflictResult = () => Results.Conflict(new
            {
                message = $"Concurrency conflict: unable to complete the {entity} update due to concurrent modifications."
            })
        };
    }

    public static SerializableTransactionOptions ForHighContention(
        int maxRetries = SerializableTransactionExecutor.HighContentionMaxRetries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRetries, 1);

        return new SerializableTransactionOptions
        {
            MaxRetries = maxRetries,
            IsolationLevel = IsolationLevel.Serializable,
            RetryDelayStepMs = SerializableTransactionExecutor.DefaultRetryDelayStepMs,
            IncludeSqlLockTimeout = true,
            IncludeRecordCodeLockConflicts = true,
            WalkFullExceptionChainForDeadlock = true,
            CloseConnectionOnTransientRetry = true,
            CatchDbUpdateConcurrencyException = false,
            CatchConstraintConflict = false,
            WalkFullExceptionChainForConstraintConflict = false,
            TransientRetriesExhaustedResult = static () => Results.Conflict(new
            {
                message = SerializableTransactionExecutor.DefaultTransientConflictMessage
            })
        };
    }
}

/// <summary>
/// Centralizes retryable Serializable database transaction execution, transient SQL deadlock/lock
/// detection, and safe rollback/disposal/connection cleanup across Minimal API endpoints.
/// </summary>
internal sealed class SerializableTransactionExecutor
{
    public const int DefaultMaxRetries = 3;
    public const int HighContentionMaxRetries = 5;
    public const int DefaultRetryDelayStepMs = 25;
    public const int SqlDeadlockErrorNumber = 1205;
    public const int SqlLockTimeoutErrorNumber = 1222;
    public const int SqlForeignKeyViolationErrorNumber = 547;
    public const int SqlUniqueIndexViolationErrorNumber = 2601;
    public const int SqlUniqueConstraintViolationErrorNumber = 2627;

    public const string DefaultTransientConflictMessage =
        "The operation conflicted with a concurrent update. Please retry.";
    public const string DefaultConcurrencyConflictMessage =
        "Concurrency conflict: the record was modified concurrently.";
    public const string DefaultConstraintConflictMessage =
        "Unable to save the update due to a database constraint conflict.";

    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public SerializableTransactionExecutor()
        : this(null)
    {
    }

    internal SerializableTransactionExecutor(Func<TimeSpan, CancellationToken, Task>? delayAsync)
    {
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public Task<IResult> ExecuteAsync(
        DbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        SerializableTransactionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return ExecuteCoreAsync(
            (isolationLevel, ct) => db.Database.BeginTransactionAsync(isolationLevel, ct),
            () => SafeCloseConnectionAsync(db),
            () => db.ChangeTracker.Clear(),
            operation,
            options,
            _delayAsync,
            cancellationToken);
    }

    public Task<(T? Value, IResult? Result)> ExecuteAsync<T>(
        DbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<(T? Value, IResult? Error)>> operation,
        SerializableTransactionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return ExecuteCoreAsync(
            (isolationLevel, ct) => db.Database.BeginTransactionAsync(isolationLevel, ct),
            () => SafeCloseConnectionAsync(db),
            () => db.ChangeTracker.Clear(),
            operation,
            options,
            _delayAsync,
            cancellationToken);
    }

    public static Task<IResult> ExecuteSerializableAsync(
        DbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        SerializableTransactionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return ExecuteCoreAsync(
            (isolationLevel, ct) => db.Database.BeginTransactionAsync(isolationLevel, ct),
            () => SafeCloseConnectionAsync(db),
            () => db.ChangeTracker.Clear(),
            operation,
            options,
            delayAsync: null,
            cancellationToken);
    }

    public static Task<(T? Value, IResult? Result)> ExecuteSerializableAsync<T>(
        DbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<(T? Value, IResult? Error)>> operation,
        SerializableTransactionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return ExecuteCoreAsync(
            (isolationLevel, ct) => db.Database.BeginTransactionAsync(isolationLevel, ct),
            () => SafeCloseConnectionAsync(db),
            () => db.ChangeTracker.Clear(),
            operation,
            options,
            delayAsync: null,
            cancellationToken);
    }

    internal static async Task<IResult> ExecuteCoreAsync(
        Func<IsolationLevel, CancellationToken, Task<IDbContextTransaction>> beginTransactionAsync,
        Func<Task> closeConnectionAsync,
        Action clearChangeTracker,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        SerializableTransactionOptions options,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var (_, result) = await ExecuteCoreAsync<object?>(
            beginTransactionAsync,
            closeConnectionAsync,
            clearChangeTracker,
            async (transaction, ct) => (null, await operation(transaction, ct)),
            options,
            delayAsync,
            cancellationToken);

        return result!;
    }

    internal static async Task<(T? Value, IResult? Result)> ExecuteCoreAsync<T>(
        Func<IsolationLevel, CancellationToken, Task<IDbContextTransaction>> beginTransactionAsync,
        Func<Task> closeConnectionAsync,
        Action clearChangeTracker,
        Func<IDbContextTransaction, CancellationToken, Task<(T? Value, IResult? Error)>> operation,
        SerializableTransactionOptions options,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beginTransactionAsync);
        ArgumentNullException.ThrowIfNull(closeConnectionAsync);
        ArgumentNullException.ThrowIfNull(clearChangeTracker);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxRetries, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(options.RetryDelayStepMs);

        var delay = delayAsync ?? Task.Delay;

        for (var attempt = 1; attempt <= options.MaxRetries; attempt++)
        {
            IDbContextTransaction? transaction = null;
            try
            {
                transaction = await beginTransactionAsync(options.IsolationLevel, cancellationToken);
                return await operation(transaction, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await SafeRollbackAsync(transaction);
                throw;
            }
            catch (Exception ex) when (IsTransientConflict(ex, options))
            {
                await SafeRollbackAsync(transaction);
                await SafeDisposeTransactionAsync(transaction);
                transaction = null;

                if (options.CloseConnectionOnTransientRetry)
                {
                    try
                    {
                        await closeConnectionAsync();
                    }
                    catch
                    {
                        // Best-effort reset of pooled connection state between retry attempts.
                    }
                }

                clearChangeTracker();

                if (attempt == options.MaxRetries)
                {
                    if (options.OnRetriesExhaustedAsync is not null)
                    {
                        var exhaustedResult = await options.OnRetriesExhaustedAsync(cancellationToken);
                        if (exhaustedResult is not null)
                        {
                            return (default, exhaustedResult);
                        }
                    }

                    return (default, options.TransientRetriesExhaustedResult());
                }

                if (options.RetryDelayStepMs > 0)
                {
                    await delay(
                        TimeSpan.FromMilliseconds(options.RetryDelayStepMs * attempt),
                        cancellationToken);
                }
            }
            catch (DbUpdateConcurrencyException ex) when (options.CatchDbUpdateConcurrencyException)
            {
                await SafeRollbackAsync(transaction);
                clearChangeTracker();

                var result = options.ConcurrencyConflictResult?.Invoke(ex)
                    ?? Results.Conflict(new { message = DefaultConcurrencyConflictMessage });

                return (default, result);
            }
            catch (DbUpdateException ex) when (options.CatchConstraintConflict &&
                                               IsConstraintConflict(ex, options.WalkFullExceptionChainForConstraintConflict))
            {
                await SafeRollbackAsync(transaction);
                clearChangeTracker();

                var result = options.ConstraintConflictResult?.Invoke(ex)
                    ?? Results.Conflict(new { message = DefaultConstraintConflictMessage });

                return (default, result);
            }
            finally
            {
                if (transaction is not null)
                {
                    await SafeDisposeTransactionAsync(transaction);
                }
            }
        }

        var fallback = options.FallbackConflictResult?.Invoke()
            ?? options.TransientRetriesExhaustedResult();

        return (default, fallback);
    }

    public static async Task SafeRollbackAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore rollback errors when the transaction was already rolled back or aborted by SQL Server.
        }
    }

    public static async Task SafeDisposeTransactionAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.DisposeAsync();
        }
        catch
        {
            // Ignore dispose errors when a zombied transaction is torn down after SQL deadlock/abort.
        }
    }

    public static async Task SafeCloseConnectionAsync(DbContext? db)
    {
        if (db is null)
        {
            return;
        }

        try
        {
            await db.Database.CloseConnectionAsync();
        }
        catch
        {
            // Best-effort reset of pooled connection state between retry attempts.
        }
    }

    public static bool ContainsSqlError(Exception? exception, params int[] errorNumbers)
    {
        if (exception is null || errorNumbers is null || errorNumbers.Length == 0)
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx)
            {
                if (Array.IndexOf(errorNumbers, sqlEx.Number) >= 0)
                {
                    return true;
                }

                foreach (SqlError error in sqlEx.Errors)
                {
                    if (Array.IndexOf(errorNumbers, error.Number) >= 0)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static bool IsTransientSerializationDeadlock(Exception? ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex?.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    public static bool IsTransientSerializationConflict(Exception? ex) =>
        ex is not null &&
        (ContainsSqlError(ex, SqlDeadlockErrorNumber, SqlLockTimeoutErrorNumber) ||
         RecordCodeLockConcurrencyException.IsTransientException(ex));

    public static bool IsTransientConflict(Exception ex, SerializableTransactionOptions options)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ArgumentNullException.ThrowIfNull(options);

        var isSqlTransient = options.WalkFullExceptionChainForDeadlock || options.IncludeSqlLockTimeout
            ? (options.IncludeSqlLockTimeout
                ? ContainsSqlError(ex, SqlDeadlockErrorNumber, SqlLockTimeoutErrorNumber)
                : ContainsSqlError(ex, SqlDeadlockErrorNumber))
            : IsTransientSerializationDeadlock(ex);

        if (isSqlTransient)
        {
            return true;
        }

        if (options.IncludeRecordCodeLockConflicts &&
            RecordCodeLockConcurrencyException.IsTransientException(ex))
        {
            return true;
        }

        return options.CustomTransientConflictPredicate?.Invoke(ex) == true;
    }

    public static bool IsConstraintConflict(DbUpdateException ex, bool walkFullExceptionChain = false)
    {
        ArgumentNullException.ThrowIfNull(ex);

        if (walkFullExceptionChain)
        {
            return ContainsSqlError(
                ex,
                SqlForeignKeyViolationErrorNumber,
                SqlUniqueIndexViolationErrorNumber,
                SqlUniqueConstraintViolationErrorNumber);
        }

        return ex.InnerException is SqlException
        {
            Number: SqlForeignKeyViolationErrorNumber
                or SqlUniqueIndexViolationErrorNumber
                or SqlUniqueConstraintViolationErrorNumber
        };
    }
}
