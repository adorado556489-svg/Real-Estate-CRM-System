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
/// <remarks>
/// SQL Server test-login safety, server-level scope, and isolated-instance guidance:
/// <list type="bullet">
/// <item>
/// <description>
/// <c>IntegratedSecurity = false</c> (SQL authentication) is enforced by default rather than falling back implicitly
/// to Windows Integrated Security. Windows Authentication (<c>IntegratedSecurity = true</c>) is permitted only when
/// <see cref="SqlAuthModeEnvVar"/> is explicitly set to <see cref="WindowsAuthModeValue"/> alongside the full safety gate.
/// </description>
/// </item>
/// <item>
/// <description>
/// <c>CREATE ANY DATABASE</c> is a <b>server-level</b> permission scoped to the entire SQL Server instance—not to any database
/// name prefix (<c>RealEstateCRM_Test_*</c>)—and it must not be described as restricting <c>ALTER</c>/<c>DROP</c> operations
/// solely to databases created by the login. Absence of a database-user mapping in <c>MasterCRM</c> or <c>TenantCRM_A</c>
/// does not eliminate server-level authority or instance-wide blast radius: the login can create or restore new databases
/// anywhere on the instance, exhaust shared disk/I/O/memory resources, inherit or acquire additional server-level permissions,
/// and potentially leverage privilege-escalation vectors under misconfigured server settings. Broader server-level
/// permissions and roles (<c>ALTER ANY DATABASE</c>, <c>dbcreator</c>, <c>CONTROL SERVER</c>, <c>sysadmin</c>) grant direct
/// instance-wide <c>ALTER</c>, <c>DROP</c>, and <c>RESTORE</c> authority over every database on the instance.
/// </description>
/// </item>
/// <item>
/// <description>
/// The development SQL Server instance hosting <c>MasterCRM</c> and <c>TenantCRM_A</c> must NOT be used for integration
/// tests with <c>CREATE ANY DATABASE</c> (or any broader server-level database-management permission) granted.
/// </description>
/// </item>
/// <item>
/// <description>
/// Run integration tests exclusively against a separate, dedicated local SQL Server named instance containing no <c>MasterCRM</c>,
/// <c>TenantCRM_A</c>, or other development/production databases, using either a dedicated SQL login provisioned only on that test instance
/// or explicit <c>Windows</c> auth mode on the local test instance.
/// <see cref="AllowedLocalServers"/> strictly permits only <c>localhost\CRMINTEGTEST</c> and <c>.\CRMINTEGTEST</c>, and both database
/// creation and cleanup verify connected local machine identity, <c>SERVERPROPERTY('InstanceName') == CRMINTEGTEST</c>,
/// fail-closed <c>VIEW ANY DATABASE</c> visibility, and absence of <c>MasterCRM</c> and <c>TenantCRM_A</c>.
/// </description>
/// </item>
/// </list>
/// </remarks>
public sealed partial class SqlServerTestEnvironment
{
    public const string AllowIntegrationTestsEnvVar = "REALESTATE_ALLOW_INTEGRATION_DB_TESTS";
    public const string SqlServerEnvVar = "REALESTATE_TEST_SQL_SERVER";
    public const string SqlUserEnvVar = "REALESTATE_TEST_SQL_USER";
    public const string SqlPasswordEnvVar = "REALESTATE_TEST_SQL_PASSWORD";
    public const string SqlAuthModeEnvVar = "REALESTATE_TEST_SQL_AUTH_MODE";
    public const string SqlAuthModeValue = "Sql";
    public const string WindowsAuthModeValue = "Windows";

    public const string MasterDatabasePrefix = "RealEstateCRM_Test_Master_";
    public const string TenantADatabasePrefix = "RealEstateCRM_Test_TenantA_";
    public const string TenantBDatabasePrefix = "RealEstateCRM_Test_TenantB_";
    public const string RequiredTestDatabasePrefix = "RealEstateCRM_Test_";
    public const string RequiredTestInstanceName = "CRMINTEGTEST";

    public const string DefaultTenantACredentialKey = "TestTenantA";
    public const string DefaultTenantBCredentialKey = "TestTenantB";

    private static readonly HashSet<string> AllowedLocalServers = new(StringComparer.OrdinalIgnoreCase)
    {
        @"localhost\CRMINTEGTEST",
        @".\CRMINTEGTEST"
    };

    private static readonly HashSet<string> ProtectedDatabaseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "MasterCRM",
        "TenantCRM_A",
        "TenantCRM_B",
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
    private bool _useWindowsAuth;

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

    public bool UseWindowsAuthentication
    {
        get
        {
            if (TryValidateEnvironmentGate(out _, out _, out _, out var useWindowsAuth, out _))
            {
                return useWindowsAuth;
            }

            return _useWindowsAuth;
        }
    }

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

    public static bool TryValidateSqlServerMachineIdentity(
        string? sqlServerMachineName,
        string? localMachineName,
        out string error)
    {
        var trimmedServer = sqlServerMachineName?.Trim();
        if (string.IsNullOrEmpty(trimmedServer))
        {
            error = "Unable to verify SQL Server host identity via SERVERPROPERTY('MachineName').";
            return false;
        }

        var trimmedLocal = localMachineName?.Trim();
        if (string.IsNullOrEmpty(trimmedLocal))
        {
            error = "Unable to determine local machine name for SQL Server identity verification.";
            return false;
        }

        if (!string.Equals(trimmedServer, trimmedLocal, StringComparison.OrdinalIgnoreCase))
        {
            error =
                $"Connected SQL Server machine '{trimmedServer}' does not match local machine '{trimmedLocal}'. " +
                "Refusing to run integration database operations against a non-local SQL Server instance.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool TryValidateDedicatedTestInstanceIdentity(
        string? sqlServerMachineName,
        string? sqlServerInstanceName,
        string? localMachineName,
        out string error)
    {
        if (!TryValidateSqlServerMachineIdentity(sqlServerMachineName, localMachineName, out error))
        {
            return false;
        }

        var trimmedInstance = sqlServerInstanceName?.Trim();
        if (string.IsNullOrEmpty(trimmedInstance))
        {
            error =
                "Connected SQL Server appears to be a default instance (SERVERPROPERTY('InstanceName') is empty). " +
                $"Refusing to run integration database operations outside the dedicated '{RequiredTestInstanceName}' named instance.";
            return false;
        }

        if (!string.Equals(trimmedInstance, RequiredTestInstanceName, StringComparison.OrdinalIgnoreCase))
        {
            error =
                $"Connected SQL Server instance '{trimmedInstance}' does not match required dedicated test instance '{RequiredTestInstanceName}'. " +
                "Refusing to run integration database operations.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool TryValidateNoProtectedDatabasesPresent(
        bool hasViewAnyDatabasePermission,
        bool masterCrmExists,
        bool tenantCrmAExists,
        out string error) =>
        TryValidateNoProtectedDatabasesPresent(
            hasViewAnyDatabasePermission,
            masterCrmExists,
            tenantCrmAExists,
            tenantCrmBExists: false,
            out error);

    public static bool TryValidateNoProtectedDatabasesPresent(
        bool hasViewAnyDatabasePermission,
        bool masterCrmExists,
        bool tenantCrmAExists,
        bool tenantCrmBExists,
        out string error)
    {
        if (!hasViewAnyDatabasePermission)
        {
            error =
                "Unable to verify absence of protected databases (MasterCRM, TenantCRM_A, TenantCRM_B) because the test login " +
                "lacks VIEW ANY DATABASE metadata visibility. Refusing to proceed.";
            return false;
        }

        var present = new List<string>(3);
        if (masterCrmExists)
        {
            present.Add("MasterCRM");
        }

        if (tenantCrmAExists)
        {
            present.Add("TenantCRM_A");
        }

        if (tenantCrmBExists)
        {
            present.Add("TenantCRM_B");
        }

        if (present.Count > 0)
        {
            error =
                "Refusing to run integration database operations because protected database(s) exist on the target instance: " +
                $"{string.Join(", ", present)}.";
            return false;
        }

        error = string.Empty;
        return true;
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
        return TryValidateEnvironmentGate(
            out serverName,
            out sqlUser,
            out sqlPassword,
            out _,
            out failureReason);
    }

    public bool TryValidateEnvironmentGate(
        out string? serverName,
        out string? sqlUser,
        out string? sqlPassword,
        out bool useWindowsAuth,
        out string failureReason)
    {
        serverName = null;
        sqlUser = null;
        sqlPassword = null;
        useWindowsAuth = false;

        var optIn = _getEnvironmentVariable(AllowIntegrationTestsEnvVar)?.Trim();
        if (!string.Equals(optIn, "true", StringComparison.OrdinalIgnoreCase))
        {
            failureReason =
                $"SQL Server integration tests are disabled by default. Set {AllowIntegrationTestsEnvVar}=true, " +
                $"{SqlServerEnvVar} (local allowlisted server), and either {SqlUserEnvVar}/{SqlPasswordEnvVar} " +
                $"(or {SqlAuthModeEnvVar}={WindowsAuthModeValue}) explicitly for an authorized local test run.";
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

        var rawAuthMode = _getEnvironmentVariable(SqlAuthModeEnvVar)?.Trim();
        if (string.IsNullOrEmpty(rawAuthMode) ||
            string.Equals(rawAuthMode, SqlAuthModeValue, StringComparison.OrdinalIgnoreCase))
        {
            useWindowsAuth = false;
        }
        else if (string.Equals(rawAuthMode, WindowsAuthModeValue, StringComparison.OrdinalIgnoreCase))
        {
            useWindowsAuth = true;
        }
        else
        {
            failureReason =
                $"{SqlAuthModeEnvVar} value '{rawAuthMode}' is invalid. " +
                $"Supported values are '{SqlAuthModeValue}' (default) and '{WindowsAuthModeValue}'.";
            return false;
        }

        if (!useWindowsAuth)
        {
            var candidateUser = _getEnvironmentVariable(SqlUserEnvVar)?.Trim();
            var candidatePassword = _getEnvironmentVariable(SqlPasswordEnvVar);
            if (string.IsNullOrWhiteSpace(candidateUser) || string.IsNullOrWhiteSpace(candidatePassword))
            {
                failureReason =
                    $"Test SQL authentication credentials ({SqlUserEnvVar} and {SqlPasswordEnvVar}) must be explicitly configured. " +
                    "Production credentials and Integrated Security fallbacks are disabled.";
                return false;
            }

            sqlUser = candidateUser;
            sqlPassword = candidatePassword;
        }

        serverName = candidateServer!;
        failureReason = string.Empty;
        return true;
    }

    public bool IsAuthorizedForCleanup(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            return false;
        }

        if (!TryValidateEnvironmentGate(out _, out _, out _, out _, out _))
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

        EnsureSafetyGateSatisfied(out var serverName, out var sqlUser, out var sqlPassword, out var useWindowsAuth);
        _serverName = serverName;
        _sqlUser = sqlUser;
        _sqlPassword = sqlPassword;
        _useWindowsAuth = useWindowsAuth;

        await CreateEmptyTestDatabaseAsync(MasterDatabaseName, cancellationToken);
        await CreateEmptyTestDatabaseAsync(TenantADatabaseName, cancellationToken);
        await CreateEmptyTestDatabaseAsync(TenantBDatabaseName, cancellationToken);

        await MigrateMasterDatabaseAsync(cancellationToken);
        await MigrateTenantDatabaseAsync(BuildTenantAConnectionString(), cancellationToken);
        await MigrateTenantDatabaseAsync(BuildTenantBConnectionString(), cancellationToken);

        IsInitialized = true;
    }

    /// <summary>
    /// Creates a single strictly safety-gated, tracked empty disposable database on the dedicated local test instance
    /// (for example to test migrations against populated pre-migration schemas) without modifying any existing database.
    /// </summary>
    public async Task<(string DatabaseName, string ConnectionString)> CreateDisposableEmptyTestDatabaseAsync(
        string purposeTag,
        CancellationToken cancellationToken = default)
    {
        var trimmedTag = purposeTag?.Trim();
        if (string.IsNullOrEmpty(trimmedTag) || !SafeSqlIdentifierRegex().IsMatch(trimmedTag))
        {
            throw new ArgumentException(
                "Purpose tag must contain only letters, digits, or underscores.",
                nameof(purposeTag));
        }

        EnsureSafetyGateSatisfied(out _, out _, out _, out _);

        var databaseName = $"{RequiredTestDatabasePrefix}{trimmedTag}_{CreateRunId()}";
        ValidateTestDatabaseName(databaseName);

        await CreateEmptyTestDatabaseAsync(databaseName, cancellationToken);
        return (databaseName, BuildDatabaseConnectionString(databaseName));
    }

    public async Task DisposeAsync()
    {
        if (_createdDatabases.Count == 0)
        {
            return;
        }

        if (!TryValidateEnvironmentGate(
                out var serverName,
                out var sqlUser,
                out var sqlPassword,
                out var useWindowsAuth,
                out var reason))
        {
            throw new InvalidOperationException($"Refusing to clean up test databases safely: {reason}");
        }

        _serverName = serverName;
        _sqlUser = sqlUser;
        _sqlPassword = sqlPassword;
        _useWindowsAuth = useWindowsAuth;

        SqlConnection.ClearAllPools();

        var dropErrors = new List<Exception>();
        await using var connection = new SqlConnection(BuildSqlConnectionString("master"));
        await connection.OpenAsync();
        await VerifyConnectedLocalSqlServerIdentityAsync(connection, CancellationToken.None);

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

    public string BuildConnectionStringForTestDatabase(string databaseName) => BuildDatabaseConnectionString(databaseName);

    public IReadOnlyDictionary<string, string?> BuildIsolatedConfigurationEntries(string syntheticJwtSigningKey)
    {
        EnsureSafetyGateSatisfied(out _, out var sqlUser, out var sqlPassword, out var useWindowsAuth);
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
            [$"TenantCredentials:{TenantACredentialKey}:Encrypt"] = "true",
            [$"TenantCredentials:{TenantACredentialKey}:TrustServerCertificate"] = "true",
            [$"TenantCredentials:{TenantBCredentialKey}:Encrypt"] = "true",
            [$"TenantCredentials:{TenantBCredentialKey}:TrustServerCertificate"] = "true"
        };

        if (!useWindowsAuth)
        {
            entries[$"TenantCredentials:{TenantACredentialKey}:UserId"] = sqlUser;
            entries[$"TenantCredentials:{TenantACredentialKey}:Password"] = sqlPassword;
            entries[$"TenantCredentials:{TenantBCredentialKey}:UserId"] = sqlUser;
            entries[$"TenantCredentials:{TenantBCredentialKey}:Password"] = sqlPassword;
        }

        return entries;
    }

    private string BuildDatabaseConnectionString(string databaseName)
    {
        EnsureSafetyGateSatisfied(out _, out _, out _, out _);
        ValidateTestDatabaseName(databaseName);
        return BuildSqlConnectionString(databaseName);
    }

    private string BuildSqlConnectionString(string initialCatalog)
    {
        var serverName = _serverName ?? throw new InvalidOperationException("SQL Server name is not initialized.");

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = serverName,
            InitialCatalog = initialCatalog,
            Encrypt = true,
            TrustServerCertificate = true
        };

        if (_useWindowsAuth)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            var sqlUser = _sqlUser ?? throw new InvalidOperationException("SQL test user is not initialized.");
            var sqlPassword = _sqlPassword ?? throw new InvalidOperationException("SQL test password is not initialized.");
            builder.UserID = sqlUser;
            builder.Password = sqlPassword;
            builder.IntegratedSecurity = false;
        }

        return builder.ConnectionString;
    }

    private void EnsureSafetyGateSatisfied(
        out string serverName,
        out string? sqlUser,
        out string? sqlPassword,
        out bool useWindowsAuth)
    {
        if (!TryValidateEnvironmentGate(
                out var resolvedServer,
                out var resolvedUser,
                out var resolvedPassword,
                out var resolvedUseWindowsAuth,
                out var reason))
        {
            throw new InvalidOperationException(reason);
        }

        serverName = resolvedServer!;
        sqlUser = resolvedUser;
        sqlPassword = resolvedPassword;
        useWindowsAuth = resolvedUseWindowsAuth;
        _serverName = serverName;
        _sqlUser = sqlUser;
        _sqlPassword = sqlPassword;
        _useWindowsAuth = useWindowsAuth;
    }

    private async Task CreateEmptyTestDatabaseAsync(string databaseName, CancellationToken cancellationToken)
    {
        ValidateTestDatabaseName(databaseName);

        await using var connection = new SqlConnection(BuildSqlConnectionString("master"));
        await connection.OpenAsync(cancellationToken);
        await VerifyConnectedLocalSqlServerIdentityAsync(connection, cancellationToken);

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

    private static async Task VerifyConnectedLocalSqlServerIdentityAsync(
        SqlConnection openConnection,
        CancellationToken cancellationToken)
    {
        await using var identityCommand = openConnection.CreateCommand();
        identityCommand.CommandText = """
            SELECT
                CAST(SERVERPROPERTY('MachineName') AS nvarchar(128)) AS MachineName,
                CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) AS InstanceName,
                CAST(HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DATABASE') AS int) AS CanViewAnyDatabase,
                CASE WHEN DB_ID(N'MasterCRM') IS NOT NULL THEN 1 ELSE 0 END AS HasMasterCrm,
                CASE WHEN DB_ID(N'TenantCRM_A') IS NOT NULL THEN 1 ELSE 0 END AS HasTenantCrmA,
                CASE WHEN DB_ID(N'TenantCRM_B') IS NOT NULL THEN 1 ELSE 0 END AS HasTenantCrmB;
            """;

        await using var reader = await identityCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "Unable to read SQL Server instance identity and protected-database metadata.");
        }

        var sqlServerMachineName = reader.IsDBNull(0) ? null : reader.GetString(0);
        var sqlServerInstanceName = reader.IsDBNull(1) ? null : reader.GetString(1);
        var hasViewAnyDatabasePermission = !reader.IsDBNull(2) && Convert.ToInt32(reader.GetValue(2)) == 1;
        var masterCrmExists = !reader.IsDBNull(3) && Convert.ToInt32(reader.GetValue(3)) == 1;
        var tenantCrmAExists = !reader.IsDBNull(4) && Convert.ToInt32(reader.GetValue(4)) == 1;
        var tenantCrmBExists = !reader.IsDBNull(5) && Convert.ToInt32(reader.GetValue(5)) == 1;

        if (!TryValidateDedicatedTestInstanceIdentity(
            sqlServerMachineName,
            sqlServerInstanceName,
            Environment.MachineName,
            out var identityError))
        {
            throw new InvalidOperationException(identityError);
        }

        if (!TryValidateNoProtectedDatabasesPresent(
            hasViewAnyDatabasePermission,
            masterCrmExists,
            tenantCrmAExists,
            tenantCrmBExists,
            out var protectedDbError))
        {
            throw new InvalidOperationException(protectedDbError);
        }
    }

    private static string CreateRunId() =>
        $"{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..23];
}
