using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RealEstate.infrastructure.data;

namespace RealEstate.api.Seeding;

/// <summary>
/// Controlled offline Development-only CLI entry point ("--seed-retention-cohort") for additive
/// Customer Retention cohort seeding into the verified local TenantCRM_A database.
/// </summary>
public static class RetentionCohortSeederCli
{
    public const string SeedFlag = "--seed-retention-cohort";
    public const string DryRunFlag = "--dry-run";
    public const string CompanyCodeOption = "--company-code";
    public const string DatabaseNameOption = "--database-name";

    public const int ExpectedCompanyId = 1;
    public const int ExpectedCompanyDatabaseId = 1;
    public const string ExpectedCredentialKey = "localtenant";

    internal sealed class ValidatedCliOptions
    {
        public required string CompanyCode { get; init; }
        public required string DatabaseName { get; init; }
        public required bool DryRun { get; init; }
    }

    public static bool IsSeedInvocation(string[]? args)
    {
        if (EF.IsDesignTime || args is null || args.Length == 0)
        {
            return false;
        }

        return args.Any(arg =>
            string.Equals(arg?.Trim(), SeedFlag, StringComparison.OrdinalIgnoreCase));
    }

    public static Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        IHostEnvironment environment,
        CancellationToken cancellationToken = default) =>
        RunAsync(args, services, environment, Console.Out, Console.Error, cancellationToken);

    internal static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        IHostEnvironment environment,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (EF.IsDesignTime)
        {
            await stderr.WriteLineAsync("Seeder error: execution during EF Core design-time operations is not allowed.");
            return 1;
        }

        if (!IsSeedInvocation(args))
        {
            await stderr.WriteLineAsync($"Seeder error: '{SeedFlag}' flag was not supplied.");
            return 1;
        }

        if (ContainsHelpFlag(args))
        {
            WriteUsage(stdout);
            return 0;
        }

        if (DevTenantDataSeederCli.ContainsForbiddenSecretArgument(args))
        {
            await stderr.WriteLineAsync(
                "Security error: Secrets, passwords, tokens, and connection strings must never be passed as command-line arguments.");
            return 1;
        }

        if (!TryParseAndValidateArguments(args, out var options, out var argumentErrors))
        {
            await stderr.WriteLineAsync("Seeder argument validation failed:");
            foreach (var error in argumentErrors)
            {
                await stderr.WriteLineAsync($"  - {error}");
            }

            await stderr.WriteLineAsync();
            WriteUsage(stderr);
            return 1;
        }

        if (!environment.IsDevelopment())
        {
            await stderr.WriteLineAsync(
                $"Safety error: '{SeedFlag}' is permitted strictly in the Development environment (current environment: '{environment.EnvironmentName}').");
            return 1;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            if (!DevTenantDataSeederCli.TryValidateMasterConnectionString(
                    configuration,
                    out var masterDataSource,
                    out var masterConfigError))
            {
                await stderr.WriteLineAsync($"Seeder configuration check failed: {masterConfigError}");
                return 1;
            }

            var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();

            var connectedMasterCatalog = (await masterDb.Database
                .SqlQueryRaw<string>("SELECT CAST(DB_NAME() AS nvarchar(128)) AS [Value]")
                .ToListAsync(cancellationToken))
                .FirstOrDefault();

            if (!string.Equals(
                    connectedMasterCatalog?.Trim(),
                    DevTenantSeedDatasetBuilder.RequiredMasterDatabaseName,
                    StringComparison.Ordinal))
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Connected MasterCRM context is not '{DevTenantSeedDatasetBuilder.RequiredMasterDatabaseName}'. Seeding is blocked.");
                return 1;
            }

            var company = await masterDb.Companies
                .AsNoTracking()
                .Where(c => c.CompanyCode == options.CompanyCode)
                .Select(c => new
                {
                    c.CompanyId,
                    c.CompanyCode,
                    c.CompanyName,
                    c.isActive
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (company is null || !company.isActive)
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Active company '{options.CompanyCode}' does not exist in MasterCRM.");
                return 1;
            }

            if (company.CompanyId != ExpectedCompanyId)
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Verified MasterCRM CompanyId mismatch (expected {ExpectedCompanyId}, found {company.CompanyId}).");
                return 1;
            }

            var tenantRegistrations = await masterDb.CompanyDatabases
                .AsNoTracking()
                .Where(cd => cd.CompanyId == company.CompanyId &&
                             cd.IsActive &&
                             cd.DatabaseName == options.DatabaseName)
                .Select(cd => new
                {
                    cd.Id,
                    cd.ServerName,
                    cd.DatabaseName,
                    cd.CredentialKey
                })
                .Take(2)
                .ToListAsync(cancellationToken);

            if (tenantRegistrations.Count != 1)
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Expected exactly 1 active CompanyDatabase registration for '{options.DatabaseName}' under '{company.CompanyCode}' (found {tenantRegistrations.Count}).");
                return 1;
            }

            var registration = tenantRegistrations[0];
            if (registration.Id != ExpectedCompanyDatabaseId ||
                !string.Equals(registration.CredentialKey, ExpectedCredentialKey, StringComparison.Ordinal))
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Verified CompanyDatabase registration mismatch (found Id={registration.Id}, CredentialKey='{registration.CredentialKey}').");
                return 1;
            }

            if (!DevTenantDataSeederCli.BuildValidatedTenantConnectionString(
                    configuration,
                    registration.ServerName,
                    registration.DatabaseName,
                    registration.CredentialKey,
                    out var tenantConnectionString,
                    out var tenantConnectionError,
                    expectedMasterDataSource: masterDataSource))
            {
                await stderr.WriteLineAsync($"Safety error: {tenantConnectionError}");
                return 1;
            }

            var utcNow = DateTimeOffset.UtcNow;
            var rawUsers = await masterDb.Users
                .AsNoTracking()
                .Where(u => u.CompanyId == company.CompanyId &&
                            u.IsActive &&
                            (!u.LockoutEnabled || !u.LockoutEnd.HasValue || u.LockoutEnd.Value <= utcNow))
                .Select(u => new
                {
                    u.Id,
                    Email = u.Email ?? string.Empty,
                    u.CreatedAt
                })
                .ToListAsync(cancellationToken);

            var userIds = rawUsers.Select(u => u.Id).ToList();
            var rawRoles = await (
                from ur in masterDb.UserRoles.AsNoTracking()
                join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId)
                select new { ur.UserId, r.Name }
            ).ToListAsync(cancellationToken);

            var rolesByUser = rawRoles
                .GroupBy(x => x.UserId, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<string?>)g.Select(x => x.Name).ToList(),
                    StringComparer.Ordinal);

            var userRecords = rawUsers
                .Select(u => new RealisticTenantSeederService.MasterPrincipalRecord(
                    u.Id,
                    u.Email,
                    u.CreatedAt,
                    rolesByUser.TryGetValue(u.Id, out var rList) ? rList : Array.Empty<string?>()))
                .ToList();

            if (!RealisticTenantSeederService.TrySelectSeedActors(
                    userRecords,
                    out var selectedActors,
                    out var actorSelectionError) || selectedActors is null)
            {
                await stderr.WriteLineAsync($"Precondition error: {actorSelectionError}");
                return 1;
            }

            var tenantOptions = new DbContextOptionsBuilder<TenantCRMdbContext>()
                .UseSqlServer(tenantConnectionString!)
                .Options;

            await using var tenantDb = new TenantCRMdbContext(tenantOptions);

            if (!await tenantDb.Database.CanConnectAsync(cancellationToken))
            {
                await stderr.WriteLineAsync(
                    $"Database error: Unable to connect to target tenant database '{options.DatabaseName}'.");
                return 1;
            }

            var connectedTenantCatalog = (await tenantDb.Database
                .SqlQueryRaw<string>("SELECT CAST(DB_NAME() AS nvarchar(128)) AS [Value]")
                .ToListAsync(cancellationToken))
                .FirstOrDefault();

            if (!string.Equals(
                    connectedTenantCatalog?.Trim(),
                    options.DatabaseName,
                    StringComparison.Ordinal))
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Connected tenant database context is not '{options.DatabaseName}'. Seeding is blocked.");
                return 1;
            }

            var pendingMigrations = (await tenantDb.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pendingMigrations.Count > 0)
            {
                await stderr.WriteLineAsync(
                    $"Precondition error: Target database '{options.DatabaseName}' has {pendingMigrations.Count} pending migration(s). Apply migrations before seeding.");
                return 1;
            }

            var seederService = scope.ServiceProvider.GetRequiredService<RetentionCohortSeederService>();
            var result = await seederService.SeedAsync(
                tenantDb,
                company.CompanyId,
                selectedActors,
                options.DryRun,
                cancellationToken: cancellationToken);

            await WriteSummaryAsync(
                stdout,
                company.CompanyId,
                company.CompanyCode,
                company.CompanyName,
                registration.Id,
                registration.ServerName,
                registration.DatabaseName,
                registration.CredentialKey,
                result);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            await stderr.WriteLineAsync($"Seeder precondition or consistency error: {ex.Message}");
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Seeder cancelled. All tenant changes were rolled back.");
            return 1;
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync(
                $"Seeder failed ({ex.GetType().Name}): {(ex.InnerException ?? ex).Message} All tenant changes were rolled back.");
            return 1;
        }
    }

    internal static bool TryParseAndValidateArguments(
        string[] args,
        [NotNullWhen(true)] out ValidatedCliOptions? options,
        out List<string> errors)
    {
        options = null;
        errors = new List<string>();

        var valueOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sawSeedFlag = false;
        var dryRun = false;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i]?.Trim() ?? string.Empty;
            if (token.Length == 0)
            {
                continue;
            }

            if (string.Equals(token, SeedFlag, StringComparison.OrdinalIgnoreCase))
            {
                sawSeedFlag = true;
                continue;
            }

            if (string.Equals(token, DryRunFlag, StringComparison.OrdinalIgnoreCase))
            {
                if (dryRun)
                {
                    errors.Add($"Duplicate seeder option '{DryRunFlag}'.");
                }

                dryRun = true;
                continue;
            }

            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                errors.Add($"Unexpected positional argument '{token}'. All options must use '--name value' syntax.");
                continue;
            }

            string optionName;
            string? optionValue;

            var equalsIndex = token.IndexOf('=');
            if (equalsIndex > 2)
            {
                optionName = token[..equalsIndex];
                optionValue = token[(equalsIndex + 1)..];
            }
            else
            {
                optionName = token;
                if (!IsSupportedValueOption(optionName))
                {
                    errors.Add($"Unknown seeder option '{optionName}'.");
                    continue;
                }

                if (i + 1 >= args.Length || (args[i + 1]?.TrimStart().StartsWith("--", StringComparison.Ordinal) ?? false))
                {
                    errors.Add($"Option '{optionName}' requires a value.");
                    continue;
                }

                optionValue = args[++i];
            }

            if (!IsSupportedValueOption(optionName))
            {
                errors.Add($"Unknown or valueless seeder option '{optionName}'.");
                continue;
            }

            if (!valueOptions.TryAdd(optionName, optionValue ?? string.Empty))
            {
                errors.Add($"Duplicate seeder option '{optionName}'.");
            }
        }

        if (!sawSeedFlag)
        {
            errors.Add($"Missing required '{SeedFlag}' flag.");
        }

        var companyCode = valueOptions.TryGetValue(CompanyCodeOption, out var rawCompanyCode)
            ? rawCompanyCode.Trim()
            : string.Empty;

        var databaseName = valueOptions.TryGetValue(DatabaseNameOption, out var rawDatabaseName)
            ? rawDatabaseName.Trim()
            : string.Empty;

        if (companyCode.Length == 0)
        {
            errors.Add($"'{CompanyCodeOption}' is required.");
        }
        else if (!string.Equals(companyCode, DevTenantSeedDatasetBuilder.RequiredCompanyCode, StringComparison.Ordinal))
        {
            errors.Add(
                $"Safety restriction: '{CompanyCodeOption}' must be '{DevTenantSeedDatasetBuilder.RequiredCompanyCode}' (received '{companyCode}').");
        }

        if (databaseName.Length == 0)
        {
            errors.Add($"'{DatabaseNameOption}' is required.");
        }
        else if (!string.Equals(databaseName, DevTenantSeedDatasetBuilder.RequiredDatabaseName, StringComparison.Ordinal))
        {
            errors.Add(
                $"Safety restriction: '{DatabaseNameOption}' must be '{DevTenantSeedDatasetBuilder.RequiredDatabaseName}' (received '{databaseName}').");
        }

        if (errors.Count > 0)
        {
            return false;
        }

        options = new ValidatedCliOptions
        {
            CompanyCode = companyCode,
            DatabaseName = databaseName,
            DryRun = dryRun
        };

        return true;
    }

    private static bool IsSupportedValueOption(string optionName) =>
        optionName.Equals(CompanyCodeOption, StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals(DatabaseNameOption, StringComparison.OrdinalIgnoreCase);

    private static bool ContainsHelpFlag(string[] args) =>
        args.Any(arg =>
        {
            var trimmed = arg?.Trim();
            return string.Equals(trimmed, "--help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "-h", StringComparison.OrdinalIgnoreCase);
        });

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("Offline Retention Cohort CRM Seeder Usage (Development environment only):");
        writer.WriteLine($"  dotnet run --project RealEstate.api -- {SeedFlag} \\");
        writer.WriteLine($"    {CompanyCodeOption} {DevTenantSeedDatasetBuilder.RequiredCompanyCode} \\");
        writer.WriteLine($"    {DatabaseNameOption} {DevTenantSeedDatasetBuilder.RequiredDatabaseName} \\");
        writer.WriteLine($"    [{DryRunFlag}]");
    }

    private static async Task WriteSummaryAsync(
        TextWriter stdout,
        int companyId,
        string companyCode,
        string companyName,
        int companyDatabaseId,
        string serverName,
        string databaseName,
        string credentialKey,
        RetentionCohortSeederService.RetentionSeedExecutionResult result)
    {
        await stdout.WriteLineAsync($"Target Company         : {companyCode} (CompanyId={companyId}, {companyName})");
        await stdout.WriteLineAsync($"Target Database        : {databaseName} (CompanyDatabaseId={companyDatabaseId}, Server={serverName}, CredentialKey={credentialKey})");
        await stdout.WriteLineAsync($"Assigned Agents        : Earliest {result.AssignedAgentCount} of {result.TotalActiveAgentsFound} active Agents (plus 1 Admin)");
        await stdout.WriteLineAsync($"Active CommissionRule  : ID {result.ExistingActiveCommissionRuleId} ({result.ExistingActiveCommissionRuleCode})");

        if (result.AlreadySeeded)
        {
            await stdout.WriteLineAsync("Seed Status            : Already seeded (idempotent no-op, 0 records added).");
            return;
        }

        var verb = result.DryRun ? "DRY-RUN Validated & Rolled Back" : "Committed";
        await stdout.WriteLineAsync($"Seed Status            : {verb} ({result.TotalBusinessRecords} business records, {result.AuditLogCount} audit logs)");
        await stdout.WriteLineAsync($"  - Properties            : {result.Properties}");
        await stdout.WriteLineAsync($"  - Leads                 : {result.Leads}");
        await stdout.WriteLineAsync($"  - BuyerInquiries        : {result.BuyerInquiries}");
        await stdout.WriteLineAsync($"  - PropertySubmissions   : {result.PropertySubmissions}");
        await stdout.WriteLineAsync($"  - Customers             : {result.Customers}");
        await stdout.WriteLineAsync($"  - CustomerInteractions  : {result.CustomerInteractions}");
        await stdout.WriteLineAsync($"  - FollowUpActivities    : {result.FollowUpActivities}");
        await stdout.WriteLineAsync($"  - ViewingAppointments   : {result.ViewingAppointments}");
        await stdout.WriteLineAsync($"  - SalesOpportunities    : {result.SalesOpportunities}");
        await stdout.WriteLineAsync($"  - Offers                : {result.Offers}");
        await stdout.WriteLineAsync($"  - CustomerPayments      : {result.CustomerPayments}");
        await stdout.WriteLineAsync($"  - AgentCommissions      : {result.AgentCommissions}");
    }
}
