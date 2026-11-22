using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.IntegrationTests.Infrastructure;

/// <summary>
/// Manages strictly isolated, ephemeral per-run SQL Server test databases on a local allowlisted server.
/// Never connects to SQL Server, creates databases, or drops databases unless the explicit environment gate is enabled.
/// </summary>
public sealed partial class SqlServerTestEnvironment
{
    public const string AllowIntegrationTestsEnvVar = "REALESTATE_ALLOW_INTEGRATION_DB_TESTS";
    public const string SqlServerEnvVar = "REALESTATE_TEST_SQL_SERVER";
    public const string SqlUserEnvVar = "REALESTATE_TEST_SQL_USER";
    public const string SqlPasswordEnvVar = "REALESTATE_TEST_SQL_PASSWORD";

    public const string MasterDatabasePrefix = "RealEstateCRM_Test_Master_";
    public const string TenantADatabasePrefix = "RealEstateCRM_Test_TenantA_";
    public const string TenantBDatabasePrefix = "RealEstateCRM_Test_TenantB_";
    public const string RequiredTestDatabasePrefix = "RealEstateCRM_Test_";

    public const string DefaultTenantACredentialKey = "TestTenantA";
    public const string DefaultTenantBCredentialKey = "TestTenantB";

    private static readonly HashSet<string> AllowedLocalServers = new(StringComparer.OrdinalIgnoreCase)
    {
        "DESKTOP-GRIM7L7",
        "localhost",
        ".",
        "(local)",
        "127.0.0.1"
    };

    private static readonly HashSet<string> ProtectedDatabaseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "MasterCRM",
        "TenantCRM_A",
        "master",
        "model",
        "msdb",
        "tempdb"
    };

    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly HashSet<string> _createdDatabases = new(StringComparer.OrdinalIgnoreCase);

    private string? _serverName;
    private string? _sqlUser;
    private string? _sqlPassword;

    public SqlServerTestEnvironment(Func<string, string?>? getEnvironmentVariable = null)
    {
        _getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        RunId = CreateRunId();

        (MasterDatabaseName, TenantADatabaseName, TenantBDatabaseName) = GenerateUniqueDatabaseNames(RunId);
        ValidateTestDatabaseName(MasterDatabaseName);
        ValidateTestDatabaseName(TenantADatabaseName);
        ValidateTestDatabaseName(TenantBDatabaseName);

        if (!TenantCredentialKeyValidator.IsValid(DefaultTenantACredentialKey) ||
            !TenantCredentialKeyValidator.IsValid(DefaultTenantBCredentialKey))
        {
            throw new InvalidOperationException("Default synthetic tenant credential keys failed validation.");
        }
    }

    public string RunId { get; }

    public string MasterDatabaseName { get; }

    public string TenantADatabaseName { get; }

    public string TenantBDatabaseName { get; }

    public string TenantACredentialKey => DefaultTenantACredentialKey;

    public string TenantBCredentialKey => DefaultTenantBCredentialKey;

    public string ServerName => _serverName
        ?? throw new InvalidOperationException("SQL Server test environment has not been authorized/initialized.");

    public bool IsInitialized { get; private set; }

    public IReadOnlyCollection<string> CreatedDatabases => _createdDatabases.ToArray();

    [GeneratedRegex("^[A-Za-z0-9_]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSqlIdentifierRegex();

    public static (string MasterDatabaseName, string TenantADatabaseName, string TenantBDatabaseName)
        GenerateUniqueDatabaseNames(string? runId = null)
    {
        var effectiveRunId = string.IsNullOrWhiteSpace(runId) ? CreateRunId() : runId.Trim();
        return (
            $"{MasterDatabasePrefix}{effectiveRunId}",
            $"{TenantADatabasePrefix}{effectiveRunId}",
            $"{TenantBDatabasePrefix}{effectiveRunId}"
        );
    }

    public static bool IsAllowlistedLocalServer(string? serverName)
    {
        var trimmed = serverName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        return AllowedLocalServers.Contains(trimmed);
    }

    public static bool IsProtectedDatabaseName(string? databaseName)
    {
        var trimmed = databaseName?.Trim();
        return string.IsNullOrEmpty(trimmed) || ProtectedDatabaseNames.Contains(trimmed);
    }

    public static bool ValidateTestDatabaseName(string? databaseName, out string error)
    {
        error = string.Empty;
        var trimmed = databaseName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "Database name cannot be null or empty.";
            return false;
        }

        if (IsProtectedDatabaseName(trimmed))
        {
            error = $"Database '{trimmed}' is protected and cannot be used as an ephemeral test database.";
            return false;
        }

        if (!trimmed.StartsWith(RequiredTestDatabasePrefix, StringComparison.Ordinal))
        {
            error = $"Test database '{trimmed}' must start with '{RequiredTestDatabasePrefix}'.";
            return false;
        }

        if (!SafeSqlIdentifierRegex().IsMatch(trimmed))
        {
            error = $"Test database '{trimmed}' contains unsupported identifier characters.";
            return false;
        }

        return true;
    }

    public static void ValidateTestDatabaseName(string? databaseName)
    {
        if (!ValidateTestDatabaseName(databaseName, out var error))
        {
            throw new InvalidOperationException(error);
        }
    }

    public bool TryValidateEnvironmentGate(
        out string? serverName,
        out string? sqlUser,
        out string? sqlPassword,
        out string failureReason)
    {
        serverName = null;
        sqlUser = null;
        sqlPassword = null;

        var optIn = _getEnvironmentVariable(AllowIntegrationTestsEnvVar)?.Trim();
        if (!string.Equals(optIn, "true", StringComparison.OrdinalIgnoreCase))
        {
            failureReason =
                $"SQL Server integration tests are disabled by default. Set {AllowIntegrationTestsEnvVar}=true, " +
                $"{SqlServerEnvVar} (local allowlisted server), {SqlUserEnvVar}, and {SqlPasswordEnvVar} " +
                "explicitly for an authorized local test run.";
            return false;
        }

        var candidateServer = _getEnvironmentVariable(SqlServerEnvVar)?.Trim();
        if (!IsAllowlistedLocalServer(candidateServer))
        {
            failureReason =
                $"{SqlServerEnvVar} is missing or is not an approved local SQL Server instance " +
                $"(allowed: {string.Join(", ", AllowedLocalServers)}). Hosted and remote servers are strictly forbidden.";
            return false;
        }

        var candidateUser = _getEnvironmentVariable(SqlUserEnvVar)?.Trim();
        var candidatePassword = _getEnvironmentVariable(SqlPasswordEnvVar);
        if (string.IsNullOrWhiteSpace(candidateUser) || string.IsNullOrWhiteSpace(candidatePassword))
        {
            failureReason =
                $"Test SQL authentication credentials ({SqlUserEnvVar} and {SqlPasswordEnvVar}) must be explicitly configured. " +
                "Production credentials and Integrated Security fallbacks are disabled.";
            return false;
        }

        serverName = candidateServer!;
        sqlUser = candidateUser;
        sqlPassword = candidatePassword;
        failureReason = string.Empty;
        return true;
    }

    public bool IsAuthorizedForCleanup(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            return false;
        }

        if (!TryValidateEnvironmentGate(out _, out _, out _, out _))
        {
            return false;
        }

        if (!ValidateTestDatabaseName(databaseName, out _))
        {
            return false;
        }

        return _createdDatabases.Contains(databaseName);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsInitialized)
        {
            return;
        }

        EnsureSafetyGateSatisfied(out var serverName, out var sqlUser, out var sqlPassword);
        _serverName = serverName;
        _sqlUser = sqlUser;
        _sqlPassword = sqlPassword;

        await CreateEmptyTestDatabaseAsync(MasterDatabaseName, cancellationToken);
        await CreateEmptyTestDatabaseAsync(TenantADatabaseName, cancellationToken);
        await CreateEmptyTestDatabaseAsync(TenantBDatabaseName, cancellationToken);

        await MigrateMasterDatabaseAsync(cancellationToken);
        await MigrateTenantDatabaseAsync(BuildTenantAConnectionString(), cancellationToken);
        await MigrateTenantDatabaseAsync(BuildTenantBConnectionString(), cancellationToken);

        IsInitialized = true;
    }

    public async Task DisposeAsync()
    {
        if (_createdDatabases.Count == 0)
        {
            return;
        }

        if (!TryValidateEnvironmentGate(out var serverName, out var sqlUser, out var sqlPassword, out var reason))
        {
            throw new InvalidOperationException($"Refusing to clean up test databases safely: {reason}");
        }

        _serverName = serverName;
        _sqlUser = sqlUser;
        _sqlPassword = sqlPassword;

        SqlConnection.ClearAllPools();

        var dropErrors = new List<Exception>();
        await using var connection = new SqlConnection(BuildSqlConnectionString("master"));
        await connection.OpenAsync();

        foreach (var databaseName in _createdDatabases.ToList())
        {
            if (!IsAuthorizedForCleanup(databaseName))
            {
                continue;
            }

            try
            {
                await using var existsCommand = connection.CreateCommand();
                existsCommand.CommandText = "SELECT CASE WHEN DB_ID(@dbName) IS NULL THEN 0 ELSE 1 END;";
                existsCommand.Parameters.AddWithValue("@dbName", databaseName);
                var exists = Convert.ToInt32(await existsCommand.ExecuteScalarAsync()) == 1;

                if (exists)
                {
                    await using var dropCommand = connection.CreateCommand();
                    dropCommand.CommandText = $"""
                        ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{databaseName}];
                        """;
                    await dropCommand.ExecuteNonQueryAsync();
                }

                _createdDatabases.Remove(databaseName);
            }
            catch (Exception ex)
            {
                dropErrors.Add(new InvalidOperationException(
                    $"Failed to drop ephemeral test database '{databaseName}': {ex.Message}", ex));
            }
        }

        IsInitialized = false;

        if (dropErrors.Count > 0)
        {
            throw new AggregateException("One or more ephemeral test databases failed to clean up.", dropErrors);
        }
    }

    public string BuildMasterConnectionString() => BuildDatabaseConnectionString(MasterDatabaseName);

    public string BuildTenantAConnectionString() => BuildDatabaseConnectionString(TenantADatabaseName);

    public string BuildTenantBConnectionString() => BuildDatabaseConnectionString(TenantBDatabaseName);

    public IReadOnlyDictionary<string, string?> BuildIsolatedConfigurationEntries(string syntheticJwtSigningKey)
    {
        EnsureSafetyGateSatisfied(out _, out var sqlUser, out var sqlPassword);
        if (string.IsNullOrWhiteSpace(syntheticJwtSigningKey))
        {
            throw new ArgumentException("Synthetic JWT signing key is required.", nameof(syntheticJwtSigningKey));
        }

        var entries = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:MasterCRM"] = BuildMasterConnectionString(),
            ["Jwt:Issuer"] = "RealEstate.IntegrationTests",
            ["Jwt:Audience"] = "RealEstate.Desktop.IntegrationTests",
            ["Jwt:SigningKey"] = syntheticJwtSigningKey,
            ["Jwt:AccessTokenMinutes"] = "60",
            [$"TenantCredentials:{TenantACredentialKey}:UserId"] = sqlUser,
            [$"TenantCredentials:{TenantACredentialKey}:Password"] = sqlPassword,
            [$"TenantCredentials:{TenantACredentialKey}:Encrypt"] = "true",
            [$"TenantCredentials:{TenantACredentialKey}:TrustServerCertificate"] = "true",
            [$"TenantCredentials:{TenantBCredentialKey}:UserId"] = sqlUser,
            [$"TenantCredentials:{TenantBCredentialKey}:Password"] = sqlPassword,
            [$"TenantCredentials:{TenantBCredentialKey}:Encrypt"] = "true",
            [$"TenantCredentials:{TenantBCredentialKey}:TrustServerCertificate"] = "true"
        };

        return entries;
    }

    private string BuildDatabaseConnectionString(string databaseName)
    {
        EnsureSafetyGateSatisfied(out _, out _, out _);
        ValidateTestDatabaseName(databaseName);
        return BuildSqlConnectionString(databaseName);
    }

    private string BuildSqlConnectionString(string initialCatalog)
    {
        var serverName = _serverName ?? throw new InvalidOperationException("SQL Server name is not initialized.");
        var sqlUser = _sqlUser ?? throw new InvalidOperationException("SQL test user is not initialized.");
        var sqlPassword = _sqlPassword ?? throw new InvalidOperationException("SQL test password is not initialized.");

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = serverName,
            InitialCatalog = initialCatalog,
            UserID = sqlUser,
            Password = sqlPassword,
            IntegratedSecurity = false,
            Encrypt = true,
            TrustServerCertificate = true
        };

        return builder.ConnectionString;
    }

    private void EnsureSafetyGateSatisfied(out string serverName, out string sqlUser, out string sqlPassword)
    {
        if (!TryValidateEnvironmentGate(out var resolvedServer, out var resolvedUser, out var resolvedPassword, out var reason))
        {
            throw new InvalidOperationException(reason);
        }

        serverName = resolvedServer!;
        sqlUser = resolvedUser!;
        sqlPassword = resolvedPassword!;
        _serverName ??= serverName;
        _sqlUser ??= sqlUser;
        _sqlPassword ??= sqlPassword;
    }

    private async Task CreateEmptyTestDatabaseAsync(string databaseName, CancellationToken cancellationToken)
    {
        ValidateTestDatabaseName(databaseName);

        await using var connection = new SqlConnection(BuildSqlConnectionString("master"));
        await connection.OpenAsync(cancellationToken);

        await using var checkCommand = connection.CreateCommand();
        checkCommand.CommandText = "SELECT CASE WHEN DB_ID(@dbName) IS NULL THEN 0 ELSE 1 END;";
        checkCommand.Parameters.AddWithValue("@dbName", databaseName);

        var exists = Convert.ToInt32(await checkCommand.ExecuteScalarAsync(cancellationToken)) == 1;
        if (exists)
        {
            throw new InvalidOperationException(
                $"Test database '{databaseName}' already exists. Refusing to overwrite or reuse an existing database.");
        }

        _createdDatabases.Add(databaseName);

        await using var createCommand = connection.CreateCommand();
        createCommand.CommandText = $"CREATE DATABASE [{databaseName}];";
        await createCommand.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task MigrateMasterDatabaseAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<MasterCRMdbContext>()
            .UseSqlServer(BuildMasterConnectionString())
            .Options;

        await using var masterDb = new MasterCRMdbContext(options);
        await masterDb.Database.MigrateAsync(cancellationToken);
    }

    private async Task MigrateTenantDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer(connectionString)
            .Options;

        await using var tenantDb = new TenantCRMdbContext(options);
        await tenantDb.Database.MigrateAsync(cancellationToken);
    }

    private static string CreateRunId() =>
        $"{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..23];
}
