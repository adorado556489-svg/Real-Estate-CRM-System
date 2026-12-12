using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;

namespace RealEstate.api.Services;

/// <summary>
/// Pure formatting and parsing utilities for standardized CRM business codes (<c>PREFIX-YYYY-NNNNNN</c>).
/// </summary>
public static class RecordCodeFormatter
{
    public const int MinYear = 2000;
    public const int MaxYear = 9999;
    public const int SequenceDigits = 6;

    public static string Format(string modulePrefix, int year, int sequenceNumber)
    {
        var normalizedPrefix = RecordCodePrefixes.Normalize(modulePrefix);
        if (year < MinYear || year > MaxYear)
        {
            throw new ArgumentOutOfRangeException(
                nameof(year),
                year,
                $"Record code year must be between {MinYear} and {MaxYear}.");
        }

        if (sequenceNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequenceNumber),
                sequenceNumber,
                "Sequence number must be a positive integer.");
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}-{1:D4}-{2:D6}",
            normalizedPrefix,
            year,
            sequenceNumber);
    }

    /// <summary>
    /// Attempts to extract the positive integer sequence suffix from a standard code (<c>PREFIX-YYYY-NNNNNN</c>).
    /// Safely returns <c>false</c> for legacy codes (such as <c>DEV-PROP-01</c> or <c>PAY-00001</c>)
    /// or codes belonging to another prefix or year.
    /// </summary>
    public static bool TryParseSequence(
        string? code,
        string expectedPrefix,
        int expectedYear,
        out int sequenceNumber)
    {
        sequenceNumber = 0;
        if (string.IsNullOrWhiteSpace(code) || !RecordCodePrefixes.IsValid(expectedPrefix))
        {
            return false;
        }

        if (expectedYear < MinYear || expectedYear > MaxYear)
        {
            return false;
        }

        var normalizedPrefix = RecordCodePrefixes.Normalize(expectedPrefix);
        var trimmed = code.Trim();
        var head = string.Format(CultureInfo.InvariantCulture, "{0}-{1:D4}-", normalizedPrefix, expectedYear);
        if (!trimmed.StartsWith(head, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var suffix = trimmed.AsSpan(head.Length);
        if (suffix.Length < SequenceDigits)
        {
            return false;
        }

        for (var i = 0; i < suffix.Length; i++)
        {
            if (suffix[i] < '0' || suffix[i] > '9')
            {
                return false;
            }
        }

        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
        {
            return false;
        }

        sequenceNumber = parsed;
        return true;
    }

    public static bool IsFormattedCode(string? code, string expectedPrefix)
    {
        if (string.IsNullOrWhiteSpace(code) || !RecordCodePrefixes.IsValid(expectedPrefix))
        {
            return false;
        }

        var normalizedPrefix = RecordCodePrefixes.Normalize(expectedPrefix);
        var trimmed = code.Trim();
        var expectedHead = normalizedPrefix + "-";
        if (!trimmed.StartsWith(expectedHead, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = trimmed.AsSpan(expectedHead.Length);
        if (rest.Length < 4 + 1 + SequenceDigits)
        {
            return false;
        }

        if (rest[4] != '-')
        {
            return false;
        }

        if (!int.TryParse(rest[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return false;
        }

        return TryParseSequence(trimmed, normalizedPrefix, year, out _);
    }
}

public interface IRecordCodeGenerator
{
    Task AcquireSequenceLockAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        string modulePrefix,
        CancellationToken cancellationToken = default);

    Task<string> GenerateNextCodeAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        string modulePrefix,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Exception thrown when <c>sp_getapplock</c> reports a transient concurrency condition
/// such as a deadlock victim (<c>-3</c>) or lock timeout (<c>-1</c>).
/// </summary>
public sealed class RecordCodeLockConcurrencyException : Exception
{
    public const int AppLockTimeoutCode = -1;
    public const int AppLockCanceledCode = -2;
    public const int AppLockDeadlockVictimCode = -3;

    public RecordCodeLockConcurrencyException(
        string lockResource,
        int appLockResultCode,
        Exception? innerException = null)
        : base(
            $"Transient concurrency conflict acquiring transaction application lock '{lockResource}' (sp_getapplock returned {appLockResultCode}).",
            innerException)
    {
        LockResource = lockResource;
        AppLockResultCode = appLockResultCode;
    }

    public string LockResource { get; }

    public int AppLockResultCode { get; }

    public bool IsDeadlockVictim => AppLockResultCode == AppLockDeadlockVictimCode;

    public bool IsTimeout => AppLockResultCode == AppLockTimeoutCode;

    public static bool IsTransientAppLockResultCode(int resultCode) =>
        resultCode is AppLockDeadlockVictimCode or AppLockTimeoutCode;

    public static bool IsTransientException(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is RecordCodeLockConcurrencyException)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Generates concurrency-safe, tenant-scoped, module-isolated, annual-resetting codes (<c>PREFIX-YYYY-NNNNNN</c>)
/// inside an active <see cref="TenantCRMdbContext"/> SQL Server transaction.
/// </summary>
public sealed class RecordCodeGenerator : IRecordCodeGenerator
{
    /// <summary>
    /// Reserved positive sentinel <c>CompanyId</c> seeded by migration SQL to record the maximum
    /// existing or backfilled <c>PREFIX-YYYY-NNNNNN</c> sequence per module and year before any tenant
    /// creates new post-migration records, preventing reuse even if the highest record is deleted.
    /// </summary>
    public const int MigrationBaselineCompanyId = int.MaxValue;

    private const int AppLockTimeoutMs = 15000;
    private readonly TimeProvider _timeProvider;

    public RecordCodeGenerator(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task AcquireSequenceLockAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        string modulePrefix,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPrefix, currentTransaction, _, sequenceYear) = ValidateCallAndResolveContext(
            tenantDb,
            companyId,
            modulePrefix);

        var (connection, dbTransaction) = await OpenConnectionAndGetTransactionAsync(
            tenantDb,
            currentTransaction,
            cancellationToken);

        var lockResource = BuildLockResource(companyId, normalizedPrefix, sequenceYear);
        await AcquireTransactionAppLockAsync(connection, dbTransaction, lockResource, cancellationToken);
    }

    public async Task<string> GenerateNextCodeAsync(
        TenantCRMdbContext tenantDb,
        int companyId,
        string modulePrefix,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPrefix, currentTransaction, utcNow, sequenceYear) = ValidateCallAndResolveContext(
            tenantDb,
            companyId,
            modulePrefix);

        var (connection, dbTransaction) = await OpenConnectionAndGetTransactionAsync(
            tenantDb,
            currentTransaction,
            cancellationToken);

        // Acquire a transaction-scoped exclusive SQL Server lock keyed by (CompanyId, ModulePrefix, Year)
        // so concurrent creates queue cleanly without lock escalation deadlocks or duplicate sequence allocation.
        var lockResource = BuildLockResource(companyId, normalizedPrefix, sequenceYear);

        await AcquireTransactionAppLockAsync(connection, dbTransaction, lockResource, cancellationToken);

        var existingLastNumber = await ReadExistingSequenceNumberAsync(
            connection,
            dbTransaction,
            companyId,
            normalizedPrefix,
            sequenceYear,
            cancellationToken);

        int nextNumber;
        if (existingLastNumber.HasValue)
        {
            nextNumber = checked(existingLastNumber.Value + 1);
            await UpdateSequenceRowAsync(
                connection,
                dbTransaction,
                companyId,
                normalizedPrefix,
                sequenceYear,
                nextNumber,
                utcNow,
                cancellationToken);
        }
        else
        {
            var migrationBaselineLastNumber = await ReadExistingSequenceNumberAsync(
                connection,
                dbTransaction,
                MigrationBaselineCompanyId,
                normalizedPrefix,
                sequenceYear,
                cancellationToken);

            var maxExisting = await GetMaxExistingSequenceAsync(
                tenantDb,
                normalizedPrefix,
                sequenceYear,
                cancellationToken);

            nextNumber = ComputeInitialNextNumber(migrationBaselineLastNumber, maxExisting);

            await InsertSequenceRowAsync(
                connection,
                dbTransaction,
                companyId,
                normalizedPrefix,
                sequenceYear,
                nextNumber,
                utcNow,
                cancellationToken);
        }

        return RecordCodeFormatter.Format(normalizedPrefix, sequenceYear, nextNumber);
    }

    internal static int ComputeInitialNextNumber(
        int? migrationBaselineLastNumber,
        int maxExistingTableSequence)
    {
        if (migrationBaselineLastNumber is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(migrationBaselineLastNumber),
                migrationBaselineLastNumber,
                "Migration baseline sequence number cannot be negative.");
        }

        if (maxExistingTableSequence < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExistingTableSequence),
                maxExistingTableSequence,
                "Maximum existing table sequence cannot be negative.");
        }

        return checked(Math.Max(migrationBaselineLastNumber ?? 0, maxExistingTableSequence) + 1);
    }

    private (string NormalizedPrefix, IDbContextTransaction CurrentTransaction, DateTime UtcNow, int SequenceYear)
        ValidateCallAndResolveContext(
            TenantCRMdbContext tenantDb,
            int companyId,
            string modulePrefix)
    {
        ArgumentNullException.ThrowIfNull(tenantDb);
        if (companyId <= 0 || companyId == MigrationBaselineCompanyId)
        {
            throw new ArgumentOutOfRangeException(
                nameof(companyId),
                companyId,
                "CompanyId must be a positive integer distinct from the reserved baseline key.");
        }

        var normalizedPrefix = RecordCodePrefixes.Normalize(modulePrefix);
        var currentTransaction = tenantDb.Database.CurrentTransaction
            ?? throw new InvalidOperationException(
                "Record code generation must execute inside an active TenantCRM database transaction.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var sequenceYear = utcNow.Year;
        if (sequenceYear < RecordCodeFormatter.MinYear || sequenceYear > RecordCodeFormatter.MaxYear)
        {
            throw new InvalidOperationException($"System UTC year {sequenceYear} is outside supported range.");
        }

        return (normalizedPrefix, currentTransaction, utcNow, sequenceYear);
    }

    private static async Task<(DbConnection Connection, DbTransaction DbTransaction)>
        OpenConnectionAndGetTransactionAsync(
            TenantCRMdbContext tenantDb,
            IDbContextTransaction currentTransaction,
            CancellationToken cancellationToken)
    {
        var connection = tenantDb.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var dbTransaction = currentTransaction.GetDbTransaction();
        return (connection, dbTransaction);
    }

    private static string BuildLockResource(int companyId, string normalizedPrefix, int sequenceYear) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "RecordCodeSeq:{0}:{1}:{2}",
            companyId,
            normalizedPrefix,
            sequenceYear);

    private static async Task AcquireTransactionAppLockAsync(
        DbConnection connection,
        DbTransaction transaction,
        string lockResource,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.CommandText = "sp_getapplock";

        AddParameter(cmd, "@Resource", DbType.String, lockResource, size: 255);
        AddParameter(cmd, "@LockMode", DbType.String, "Exclusive", size: 32);
        AddParameter(cmd, "@LockOwner", DbType.String, "Transaction", size: 32);
        AddParameter(cmd, "@LockTimeout", DbType.Int32, AppLockTimeoutMs);

        var returnParam = cmd.CreateParameter();
        returnParam.Direction = ParameterDirection.ReturnValue;
        returnParam.DbType = DbType.Int32;
        cmd.Parameters.Add(returnParam);

        await cmd.ExecuteNonQueryAsync(cancellationToken);

        var resultCode = returnParam.Value is null || returnParam.Value == DBNull.Value
            ? -999
            : Convert.ToInt32(returnParam.Value, CultureInfo.InvariantCulture);

        EnsureAppLockAcquired(lockResource, resultCode, cancellationToken);
    }

    internal static void EnsureAppLockAcquired(
        string lockResource,
        int resultCode,
        CancellationToken cancellationToken = default)
    {
        if (resultCode >= 0)
        {
            return;
        }

        if (resultCode == RecordCodeLockConcurrencyException.AppLockCanceledCode &&
            cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (RecordCodeLockConcurrencyException.IsTransientAppLockResultCode(resultCode))
        {
            throw new RecordCodeLockConcurrencyException(lockResource, resultCode);
        }

        throw new InvalidOperationException(
            $"Failed to acquire transaction application lock '{lockResource}' (sp_getapplock returned {resultCode}).");
    }

    private static async Task<int?> ReadExistingSequenceNumberAsync(
        DbConnection connection,
        DbTransaction transaction,
        int companyId,
        string modulePrefix,
        int sequenceYear,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = @"
SELECT [LastNumber]
FROM [RecordCodeSequences] WITH (UPDLOCK, HOLDLOCK)
WHERE [CompanyId] = @CompanyId
  AND [ModulePrefix] = @ModulePrefix
  AND [SequenceYear] = @SequenceYear;";

        AddParameter(cmd, "@CompanyId", DbType.Int32, companyId);
        AddParameter(cmd, "@ModulePrefix", DbType.String, modulePrefix, size: 20);
        AddParameter(cmd, "@SequenceYear", DbType.Int32, sequenceYear);

        var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        if (scalar is null || scalar == DBNull.Value)
        {
            return null;
        }

        return Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    private static async Task UpdateSequenceRowAsync(
        DbConnection connection,
        DbTransaction transaction,
        int companyId,
        string modulePrefix,
        int sequenceYear,
        int nextNumber,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = @"
UPDATE [RecordCodeSequences]
SET [LastNumber] = @LastNumber,
    [UpdatedAtUtc] = @UpdatedAtUtc
WHERE [CompanyId] = @CompanyId
  AND [ModulePrefix] = @ModulePrefix
  AND [SequenceYear] = @SequenceYear;";

        AddParameter(cmd, "@LastNumber", DbType.Int32, nextNumber);
        AddParameter(cmd, "@UpdatedAtUtc", DbType.DateTime2, updatedAtUtc);
        AddParameter(cmd, "@CompanyId", DbType.Int32, companyId);
        AddParameter(cmd, "@ModulePrefix", DbType.String, modulePrefix, size: 20);
        AddParameter(cmd, "@SequenceYear", DbType.Int32, sequenceYear);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertSequenceRowAsync(
        DbConnection connection,
        DbTransaction transaction,
        int companyId,
        string modulePrefix,
        int sequenceYear,
        int initialNumber,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = @"
INSERT INTO [RecordCodeSequences] ([CompanyId], [ModulePrefix], [SequenceYear], [LastNumber], [UpdatedAtUtc])
VALUES (@CompanyId, @ModulePrefix, @SequenceYear, @LastNumber, @UpdatedAtUtc);";

        AddParameter(cmd, "@CompanyId", DbType.Int32, companyId);
        AddParameter(cmd, "@ModulePrefix", DbType.String, modulePrefix, size: 20);
        AddParameter(cmd, "@SequenceYear", DbType.Int32, sequenceYear);
        AddParameter(cmd, "@LastNumber", DbType.Int32, initialNumber);
        AddParameter(cmd, "@UpdatedAtUtc", DbType.DateTime2, updatedAtUtc);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> GetMaxExistingSequenceAsync(
        TenantCRMdbContext tenantDb,
        string normalizedPrefix,
        int sequenceYear,
        CancellationToken cancellationToken)
    {
        var likePattern = string.Format(CultureInfo.InvariantCulture, "{0}-{1:D4}-%", normalizedPrefix, sequenceYear);

        List<string> matchingCodes = normalizedPrefix switch
        {
            RecordCodePrefixes.Property => await tenantDb.Properties
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.PropertyCode, likePattern))
                .Select(x => x.PropertyCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Lead => await tenantDb.Leads
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.LeadCode, likePattern))
                .Select(x => x.LeadCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.BuyerInquiry => await tenantDb.BuyerInquiries
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.InquiryCode, likePattern))
                .Select(x => x.InquiryCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.PropertySubmission => await tenantDb.PropertySubmissions
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.SubmissionCode, likePattern))
                .Select(x => x.SubmissionCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.ViewingAppointment => await tenantDb.ViewingAppointments
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.AppointmentCode, likePattern))
                .Select(x => x.AppointmentCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.SalesOpportunity => await tenantDb.SalesOpportunities
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.OpportunityCode, likePattern))
                .Select(x => x.OpportunityCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Offer => await tenantDb.Offers
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.OfferCode, likePattern))
                .Select(x => x.OfferCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Payment => await tenantDb.CustomerPayments
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.PaymentCode, likePattern))
                .Select(x => x.PaymentCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Commission => await tenantDb.AgentCommissions
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.CommissionCode, likePattern))
                .Select(x => x.CommissionCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Customer => await tenantDb.Customers
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.CustomerCode, likePattern))
                .Select(x => x.CustomerCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.CommissionRule => await tenantDb.CommissionRules
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.RuleCode, likePattern))
                .Select(x => x.RuleCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.CustomerDocument => await tenantDb.CustomerDocuments
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.DocumentCode, likePattern))
                .Select(x => x.DocumentCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.LoyaltyBenefit => await tenantDb.LoyaltyTierBenefits
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.BenefitCode, likePattern))
                .Select(x => x.BenefitCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.Promotion => await tenantDb.Promotions
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.PromotionCode, likePattern))
                .Select(x => x.PromotionCode)
                .ToListAsync(cancellationToken),

            RecordCodePrefixes.BenefitRedemption => await tenantDb.CustomerBenefitRedemptions
                .AsNoTracking()
                .Where(x => EF.Functions.Like(x.RedemptionCode, likePattern))
                .Select(x => x.RedemptionCode)
                .ToListAsync(cancellationToken),

            _ => throw new ArgumentOutOfRangeException(nameof(normalizedPrefix), normalizedPrefix, null)
        };

        var maxSequence = 0;
        foreach (var code in matchingCodes)
        {
            if (RecordCodeFormatter.TryParseSequence(code, normalizedPrefix, sequenceYear, out var parsed)
                && parsed > maxSequence)
            {
                maxSequence = parsed;
            }
        }

        return maxSequence;
    }

    private static void AddParameter(
        DbCommand cmd,
        string name,
        DbType dbType,
        object value,
        int? size = null)
    {
        var param = cmd.CreateParameter();
        param.ParameterName = name;
        param.DbType = dbType;
        param.Value = value;
        if (size.HasValue)
        {
            param.Size = size.Value;
        }

        cmd.Parameters.Add(param);
    }
}
