using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RealEstate.api.Contracts;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Services;

public interface IPlatformDatabaseConnectionTester
{
    Task<PlatformDatabaseConnectionTestResponse> TestConnectionAsync(
        int companyDatabaseId,
        string? serverName,
        string? databaseName,
        string? credentialKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Performs safe, read-only SQL Server connectivity checks for MasterCRM tenant database
/// registrations using server-side <c>TenantCredentials:&lt;CredentialKey&gt;</c> without ever
/// exposing credentials, connection strings, CredentialKey values, or raw SQL errors.
/// </summary>
internal sealed class PlatformDatabaseConnectionTester : IPlatformDatabaseConnectionTester
{
    public const int ConnectionTimeoutSeconds = 5;

    private readonly IConfiguration _configuration;
    private readonly ILogger<PlatformDatabaseConnectionTester> _logger;
    private readonly Func<string, CancellationToken, Task<bool>> _probeAsync;

    public PlatformDatabaseConnectionTester(
        IConfiguration configuration,
        ILogger<PlatformDatabaseConnectionTester> logger)
        : this(configuration, logger, ProbeSqlServerAsync)
    {
    }

    internal PlatformDatabaseConnectionTester(
        IConfiguration configuration,
        ILogger<PlatformDatabaseConnectionTester> logger,
        Func<string, CancellationToken, Task<bool>> probeAsync)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _probeAsync = probeAsync ?? throw new ArgumentNullException(nameof(probeAsync));
    }

    public async Task<PlatformDatabaseConnectionTestResponse> TestConnectionAsync(
        int companyDatabaseId,
        string? serverName,
        string? databaseName,
        string? credentialKey,
        CancellationToken cancellationToken = default)
    {
        if (!TryBuildSafeConnectionString(
                _configuration,
                serverName,
                databaseName,
                credentialKey,
                out var connectionString))
        {
            return new PlatformDatabaseConnectionTestResponse
            {
                CompanyDatabaseId = companyDatabaseId,
                ConfigurationValid = false,
                DatabaseConnected = false,
                Message = "Tenant database configuration or server-side runtime credentials are incomplete or invalid."
            };
        }

        try
        {
            bool connected = await _probeAsync(connectionString, cancellationToken);

            return new PlatformDatabaseConnectionTestResponse
            {
                CompanyDatabaseId = companyDatabaseId,
                ConfigurationValid = true,
                DatabaseConnected = connected,
                Message = connected
                    ? "Successfully connected to the target tenant database."
                    : "Unable to connect to the target tenant database."
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException ex)
        {
            _logger.LogWarning(
                "Tenant database connectivity test failed for CompanyDatabaseId {CompanyDatabaseId} with SQL error {SqlErrorNumber}.",
                companyDatabaseId,
                ex.Number);

            return new PlatformDatabaseConnectionTestResponse
            {
                CompanyDatabaseId = companyDatabaseId,
                ConfigurationValid = true,
                DatabaseConnected = false,
                Message = "Unable to connect to the target tenant database. Verify server availability, database name, and configured credentials."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Tenant database connectivity test failed for CompanyDatabaseId {CompanyDatabaseId} ({ExceptionType}).",
                companyDatabaseId,
                ex.GetType().Name);

            return new PlatformDatabaseConnectionTestResponse
            {
                CompanyDatabaseId = companyDatabaseId,
                ConfigurationValid = true,
                DatabaseConnected = false,
                Message = "Unable to connect to the target tenant database. Verify server availability, database name, and configured credentials."
            };
        }
    }

    internal static bool TryBuildSafeConnectionString(
        IConfiguration configuration,
        string? serverName,
        string? databaseName,
        string? credentialKey,
        out string connectionString)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        connectionString = string.Empty;

        string? trimmedServer = string.IsNullOrWhiteSpace(serverName) ? null : serverName.Trim();
        string? trimmedDatabase = string.IsNullOrWhiteSpace(databaseName) ? null : databaseName.Trim();
        string? trimmedKey = string.IsNullOrWhiteSpace(credentialKey) ? null : credentialKey.Trim();

        if (trimmedServer is null ||
            trimmedDatabase is null ||
            trimmedKey is null ||
            trimmedServer.IndexOfAny(['\r', '\n', '\0', ';']) >= 0 ||
            trimmedDatabase.IndexOfAny(['\r', '\n', '\0', ';']) >= 0 ||
            !TenantCredentialKeyValidator.IsValid(trimmedKey))
        {
            return false;
        }

        string credentialSectionPath = $"TenantCredentials:{trimmedKey}";
        string? userId = configuration[$"{credentialSectionPath}:UserId"];
        string? password = configuration[$"{credentialSectionPath}:Password"];

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(password))
        {
            return false;
        }

        bool encrypt = !bool.TryParse(configuration[$"{credentialSectionPath}:Encrypt"], out var parsedEncrypt)
            || parsedEncrypt;
        bool trustServerCertificate =
            bool.TryParse(
                configuration[$"{credentialSectionPath}:TrustServerCertificate"],
                out var parsedTrustCert)
            && parsedTrustCert;

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = trimmedServer,
            InitialCatalog = trimmedDatabase,
            UserID = userId,
            Password = password,
            IntegratedSecurity = false,
            Encrypt = encrypt,
            TrustServerCertificate = trustServerCertificate,
            ConnectTimeout = ConnectionTimeoutSeconds,
            Pooling = false
        };

        connectionString = builder.ConnectionString;
        return true;
    }

    private static async Task<bool> ProbeSqlServerAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        command.CommandTimeout = ConnectionTimeoutSeconds;

        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is not null && Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture) == 1;
    }
}
