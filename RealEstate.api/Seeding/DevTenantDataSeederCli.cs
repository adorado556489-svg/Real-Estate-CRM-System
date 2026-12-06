using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Seeding;

/// <summary>
/// Controlled, offline Development-only CLI seeder for populating 270 deterministic records
/// (30 per module across 9 tenant modules) into the validated local TenantCRM_A database.
/// Invoked exclusively via "--seed-dev-tenant" before Kestrel starts and never exposed over HTTP.
/// </summary>
public static partial class DevTenantDataSeederCli
{
    public const string SeedFlag = "--seed-dev-tenant";
    public const string DryRunFlag = "--dry-run";
    public const string CompanyCodeOption = "--company-code";
    public const string DatabaseNameOption = "--database-name";

    [GeneratedRegex(@"^[A-Za-z0-9_$-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSqlInstanceNameRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_$\\.-]{1,256}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeNamedPipeTailRegex();

    private readonly record struct NormalizedLocalSqlTarget(string Kind, string InstanceName, int? Port);

    private static readonly HashSet<string> ForbiddenSecretFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--password",
        "--admin-password",
        "--connection-string",
        "--secret",
        "--token",
        "-p"
    };

    internal sealed class ValidatedSeedCliOptions
    {
        public required string CompanyCode { get; init; }
        public required string DatabaseName { get; init; }
        public required bool DryRun { get; init; }
    }

    internal sealed record MasterUserRoleRecord(
        string UserId,
        string Email,
        IReadOnlyList<string?> RoleNames);

    internal sealed class ResolvedCompanyUsers
    {
        public required string AdminUserId { get; init; }
        public required IReadOnlyList<string> AgentUserIds { get; init; }
    }

    /// <summary>
    /// Returns true strictly when launched with "--seed-dev-tenant" outside EF Core design-time tooling.
    /// </summary>
    public static bool IsSeedInvocation(string[]? args)
    {
        if (EF.IsDesignTime || args is null || args.Length == 0)
        {
            return false;
        }

        return args.Any(arg =>
            string.Equals(arg?.Trim(), SeedFlag, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Executes the offline Development tenant seeding workflow and returns a process exit code
    /// (0 on success, 1 on safety-guard, validation, configuration, or database error).
    /// </summary>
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

        if (ContainsForbiddenSecretArgument(args))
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

        // Strict environment safety gate: Development only.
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

            if (!TryValidateMasterConnectionString(configuration, out var masterDataSource, out var masterConfigError))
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

            // Read-only MasterCRM validation: company + active local registration + active Admin/Agents.
            var company = await masterDb.Companies
                .AsNoTracking()
                .Where(c => c.CompanyCode == options!.CompanyCode)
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
                    $"Safety error: Active company '{options!.CompanyCode}' does not exist in MasterCRM.");
                return 1;
            }

            if (!string.Equals(
                    company.CompanyName.Trim(),
                    DevTenantSeedDatasetBuilder.RequiredCompanyName,
                    StringComparison.Ordinal))
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Company '{company.CompanyCode}' name does not match expected '{DevTenantSeedDatasetBuilder.RequiredCompanyName}'.");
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

            if (tenantRegistrations.Count == 0)
            {
                await stderr.WriteLineAsync(
                    $"Safety error: No active CompanyDatabase registration for '{options.DatabaseName}' was found under company '{company.CompanyCode}'.");
                return 1;
            }

            if (tenantRegistrations.Count > 1)
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Multiple active CompanyDatabase registrations for '{options.DatabaseName}' exist under company '{company.CompanyCode}'.");
                return 1;
            }

            var registration = tenantRegistrations[0];
            if (!BuildValidatedTenantConnectionString(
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
                    Email = u.Email ?? string.Empty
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
                .Select(u => new MasterUserRoleRecord(
                    u.Id,
                    u.Email,
                    rolesByUser.TryGetValue(u.Id, out var rList) ? rList : Array.Empty<string?>()))
                .ToList();

            if (!ValidateCompanyUsers(userRecords, out var resolvedUsers, out var userValidationError))
            {
                await stderr.WriteLineAsync($"Precondition error: {userValidationError}");
                return 1;
            }

            var dataset = DevTenantSeedDatasetBuilder.BuildAndValidate(
                resolvedUsers!.AdminUserId,
                resolvedUsers.AgentUserIds,
                DateTime.UtcNow);

            var tenantOptionsBuilder = new DbContextOptionsBuilder<TenantCRMdbContext>();
            tenantOptionsBuilder.UseSqlServer(tenantConnectionString!);

            await using var tenantDb = new TenantCRMdbContext(tenantOptionsBuilder.Options);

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
                    DevTenantSeedDatasetBuilder.RequiredDatabaseName,
                    StringComparison.Ordinal))
            {
                await stderr.WriteLineAsync(
                    $"Safety error: Connected tenant database context is not '{DevTenantSeedDatasetBuilder.RequiredDatabaseName}'. Seeding is blocked.");
                return 1;
            }

            var pendingMigrations = (await tenantDb.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pendingMigrations.Count > 0)
            {
                await stderr.WriteLineAsync(
                    $"Precondition error: Target database '{options.DatabaseName}' has {pendingMigrations.Count} pending migration(s). Apply migrations before seeding.");
                return 1;
            }

            var manualPropertyCount = await tenantDb.Properties
                .AsNoTracking()
                .CountAsync(p => !p.PropertyCode.StartsWith(DevTenantSeedDatasetBuilder.PropertyCodePrefix), cancellationToken);

            var snapshot = await CaptureExistingSeedSnapshotAsync(tenantDb, cancellationToken);
            var evaluation = DevTenantSeedDatasetBuilder.EvaluateSeedState(snapshot);

            if (evaluation.State == DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent)
            {
                await stderr.WriteLineAsync(
                    "Idempotency safety error: Incomplete or inconsistent development seed data already exists in TenantCRM_A. Aborting without changes:");
                foreach (var diag in evaluation.DiagnosticMessages)
                {
                    await stderr.WriteLineAsync($"  - {diag}");
                }
                return 1;
            }

            if (evaluation.State == DevTenantSeedDatasetBuilder.SeedStateKind.AlreadySeeded)
            {
                await WriteSummaryAsync(
                    stdout,
                    company.CompanyCode,
                    company.CompanyName,
                    options.DatabaseName,
                    manualPropertyCount,
                    insertedCount: 0,
                    dryRun: options.DryRun,
                    alreadySeeded: true);
                return 0;
            }

            // Ensure no existing manual active ViewingAppointments conflict with the planned active slots.
            var conflictMessage = await CheckExistingManualAppointmentConflictsAsync(
                tenantDb,
                dataset.ViewingAppointments,
                cancellationToken);

            if (conflictMessage is not null)
            {
                await stderr.WriteLineAsync($"Schedule conflict error: {conflictMessage}");
                return 1;
            }

            if (options.DryRun)
            {
                await WriteSummaryAsync(
                    stdout,
                    company.CompanyCode,
                    company.CompanyName,
                    options.DatabaseName,
                    manualPropertyCount,
                    insertedCount: 0,
                    dryRun: true,
                    alreadySeeded: false);
                return 0;
            }

            await using var transaction = await tenantDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            try
            {
                // Re-verify seed state inside the Serializable transaction.
                var txSnapshot = await CaptureExistingSeedSnapshotAsync(tenantDb, cancellationToken);
                var txEvaluation = DevTenantSeedDatasetBuilder.EvaluateSeedState(txSnapshot);

                if (txEvaluation.State == DevTenantSeedDatasetBuilder.SeedStateKind.AlreadySeeded)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    await WriteSummaryAsync(
                        stdout,
                        company.CompanyCode,
                        company.CompanyName,
                        options.DatabaseName,
                        manualPropertyCount,
                        insertedCount: 0,
                        dryRun: false,
                        alreadySeeded: true);
                    return 0;
                }

                if (txEvaluation.State == DevTenantSeedDatasetBuilder.SeedStateKind.IncompleteOrInconsistent)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    await stderr.WriteLineAsync(
                        "Idempotency safety error: Incomplete or inconsistent development seed data detected inside transaction. All changes rolled back:");
                    foreach (var diag in txEvaluation.DiagnosticMessages)
                    {
                        await stderr.WriteLineAsync($"  - {diag}");
                    }
                    return 1;
                }

                // Re-verify existing manual appointment conflicts inside the Serializable transaction
                // immediately before inserting records so concurrent bookings cannot overlap planned slots.
                var txConflictMessage = await CheckExistingManualAppointmentConflictsAsync(
                    tenantDb,
                    dataset.ViewingAppointments,
                    cancellationToken);

                if (txConflictMessage is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    await stderr.WriteLineAsync($"Schedule conflict error: {txConflictMessage}");
                    return 1;
                }

                // Persist strictly in FK dependency order.
                tenantDb.Properties.AddRange(dataset.Properties);
                await tenantDb.SaveChangesAsync(cancellationToken);

                tenantDb.Leads.AddRange(dataset.Leads);
                await tenantDb.SaveChangesAsync(cancellationToken);

                foreach (var inquiry in dataset.BuyerInquiries)
                {
                    inquiry.LeadId = inquiry.Lead.LeadId;
                    inquiry.PropertyId = inquiry.Property?.PropertyId;
                }
                tenantDb.BuyerInquiries.AddRange(dataset.BuyerInquiries);

                foreach (var submission in dataset.PropertySubmissions)
                {
                    submission.LeadId = submission.Lead.LeadId;
                }
                tenantDb.PropertySubmissions.AddRange(dataset.PropertySubmissions);

                foreach (var interaction in dataset.CustomerInteractions)
                {
                    interaction.LeadId = interaction.Lead.LeadId;
                }
                tenantDb.CustomerInteractions.AddRange(dataset.CustomerInteractions);

                foreach (var followUp in dataset.FollowUpActivities)
                {
                    followUp.LeadId = followUp.Lead.LeadId;
                }
                tenantDb.FollowUpActivities.AddRange(dataset.FollowUpActivities);

                foreach (var appointment in dataset.ViewingAppointments)
                {
                    appointment.PropertyId = appointment.Property.PropertyId;
                    appointment.LeadId = appointment.Lead.LeadId;
                }
                tenantDb.ViewingAppointments.AddRange(dataset.ViewingAppointments);

                foreach (var opportunity in dataset.SalesOpportunities)
                {
                    opportunity.LeadId = opportunity.Lead.LeadId;
                    opportunity.PropertyId = opportunity.Property.PropertyId;
                }
                tenantDb.SalesOpportunities.AddRange(dataset.SalesOpportunities);

                await tenantDb.SaveChangesAsync(cancellationToken);

                foreach (var offer in dataset.Offers)
                {
                    offer.SalesOpportunityId = offer.SalesOpportunity.SalesOpportunityId;
                }
                tenantDb.Offers.AddRange(dataset.Offers);

                await tenantDb.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await SafeRollbackAsync(transaction);
                await stderr.WriteLineAsync("Seeder cancelled. All tenant changes were rolled back.");
                return 1;
            }
            catch (Exception ex) when (ex is DbUpdateException or SqlException or InvalidOperationException)
            {
                await SafeRollbackAsync(transaction);
                await stderr.WriteLineAsync(
                    "Seeder failed due to a tenant database constraint or persistence error. All tenant changes were rolled back.");
                return 1;
            }

            await WriteSummaryAsync(
                stdout,
                company.CompanyCode,
                company.CompanyName,
                options.DatabaseName,
                manualPropertyCount,
                insertedCount: dataset.TotalCount,
                dryRun: false,
                alreadySeeded: false);

            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Seeder cancelled.");
            return 1;
        }
        catch (Exception ex) when (ex is DbUpdateException or SqlException or InvalidOperationException)
        {
            await stderr.WriteLineAsync("Seeder failed due to a MasterCRM or tenant database error.");
            return 1;
        }
    }

    internal static bool TryParseAndValidateArguments(
        string[] args,
        [NotNullWhen(true)] out ValidatedSeedCliOptions? options,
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

        options = new ValidatedSeedCliOptions
        {
            CompanyCode = companyCode,
            DatabaseName = databaseName,
            DryRun = dryRun
        };

        return true;
    }

    internal static bool IsLocalSqlServerTarget(string? rawServerName, string? localMachineName = null) =>
        TryNormalizeLocalSqlServerTarget(rawServerName, localMachineName, out _);

    internal static bool AreMatchingLocalSqlServerInstances(
        string? masterServerName,
        string? tenantServerName,
        string? localMachineName = null) =>
        TryNormalizeLocalSqlServerTarget(masterServerName, localMachineName, out var masterTarget) &&
        TryNormalizeLocalSqlServerTarget(tenantServerName, localMachineName, out var tenantTarget) &&
        masterTarget == tenantTarget;

    private static bool TryNormalizeLocalSqlServerTarget(
        string? rawServerName,
        string? localMachineName,
        out NormalizedLocalSqlTarget normalized)
    {
        normalized = default;

        if (string.IsNullOrWhiteSpace(rawServerName))
        {
            return false;
        }

        var server = rawServerName.Trim();

        if (server.StartsWith("np:", StringComparison.OrdinalIgnoreCase))
        {
            var pipeTarget = server[3..];
            string? pipeTail = null;
            if (pipeTarget.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase))
            {
                pipeTail = pipeTarget[@"\\.\pipe\".Length..];
            }
            else if (pipeTarget.StartsWith(@"\\localhost\pipe\", StringComparison.OrdinalIgnoreCase))
            {
                pipeTail = pipeTarget[@"\\localhost\pipe\".Length..];
            }
            else
            {
                var machinePipePrefix = ResolveSafeLocalMachineName(localMachineName);
                if (machinePipePrefix is not null)
                {
                    var expectedPrefix = $@"\\{machinePipePrefix}\pipe\";
                    if (pipeTarget.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        pipeTail = pipeTarget[expectedPrefix.Length..];
                    }
                }
            }

            if (string.IsNullOrEmpty(pipeTail) ||
                pipeTail.Contains("..", StringComparison.Ordinal) ||
                !SafeNamedPipeTailRegex().IsMatch(pipeTail))
            {
                return false;
            }

            normalized = new NormalizedLocalSqlTarget("PIPE", pipeTail.ToUpperInvariant(), null);
            return true;
        }

        if (server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            server = server[4..].Trim();
        }
        else if (server.StartsWith("lpc:", StringComparison.OrdinalIgnoreCase))
        {
            server = server[4..].Trim();
        }

        if (server.Length == 0)
        {
            return false;
        }

        if (server.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase))
        {
            if (server.Length <= "(localdb)".Length || server["(localdb)".Length] != '\\')
            {
                return false;
            }

            var localDbInstance = server[("(localdb)".Length + 1)..];
            if (localDbInstance.Length == 0 ||
                localDbInstance.Contains('.', StringComparison.Ordinal) ||
                !SafeSqlInstanceNameRegex().IsMatch(localDbInstance))
            {
                return false;
            }

            normalized = new NormalizedLocalSqlTarget("LOCALDB", localDbInstance.ToUpperInvariant(), null);
            return true;
        }

        if (string.Equals(server, "::1", StringComparison.Ordinal) ||
            string.Equals(server, "[::1]", StringComparison.Ordinal))
        {
            normalized = new NormalizedLocalSqlTarget("SQL", string.Empty, null);
            return true;
        }

        if (server.StartsWith("[::1],", StringComparison.Ordinal))
        {
            var rawIpv6Port = server["[::1],".Length..].Trim();
            if (!TryParseValidPort(rawIpv6Port, out var ipv6Port))
            {
                return false;
            }

            normalized = new NormalizedLocalSqlTarget("SQL", string.Empty, ipv6Port == 1433 ? null : ipv6Port);
            return true;
        }

        // Strip optional ",port" suffix (at most one comma).
        int? parsedPort = null;
        var commaIndex = server.IndexOf(',');
        if (commaIndex >= 0)
        {
            if (server.IndexOf(',', commaIndex + 1) >= 0)
            {
                return false;
            }

            var portPart = server[(commaIndex + 1)..].Trim();
            if (!TryParseValidPort(portPart, out var portValue))
            {
                return false;
            }

            parsedPort = portValue;
            server = server[..commaIndex].Trim();
        }

        // Strip optional "\instanceName" suffix (at most one backslash).
        var instanceName = string.Empty;
        var slashIndex = server.IndexOf('\\');
        string hostPart;
        if (slashIndex >= 0)
        {
            if (server.IndexOf('\\', slashIndex + 1) >= 0)
            {
                return false;
            }

            var instancePart = server[(slashIndex + 1)..].Trim();
            if (instancePart.Length == 0 || !SafeSqlInstanceNameRegex().IsMatch(instancePart))
            {
                return false;
            }

            instanceName = instancePart;
            hostPart = server[..slashIndex].Trim();
        }
        else
        {
            hostPart = server;
        }

        var isLocalHost =
            string.Equals(hostPart, ".", StringComparison.Ordinal) ||
            string.Equals(hostPart, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(hostPart, "(local)", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(hostPart, "127.0.0.1", StringComparison.Ordinal);

        if (!isLocalHost)
        {
            var safeLocalMachine = ResolveSafeLocalMachineName(localMachineName);
            isLocalHost = safeLocalMachine is not null &&
                          string.Equals(hostPart, safeLocalMachine, StringComparison.OrdinalIgnoreCase);
        }

        if (!isLocalHost)
        {
            return false;
        }

        int? normalizedPort = (instanceName.Length == 0 && parsedPort == 1433)
            ? null
            : parsedPort;

        normalized = new NormalizedLocalSqlTarget("SQL", instanceName.ToUpperInvariant(), normalizedPort);
        return true;
    }

    internal static string? ValidateMasterConnectionString(
        IConfiguration configuration,
        string? localMachineName = null) =>
        TryValidateMasterConnectionString(configuration, out _, out var error, localMachineName)
            ? null
            : error;

    internal static bool TryValidateMasterConnectionString(
        IConfiguration configuration,
        [NotNullWhen(true)] out string? masterDataSource,
        [NotNullWhen(false)] out string? error,
        string? localMachineName = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        masterDataSource = null;
        error = null;

        var masterConnectionString = configuration.GetConnectionString("MasterCRM");
        if (string.IsNullOrWhiteSpace(masterConnectionString))
        {
            error = "Connection string 'MasterCRM' is not configured. Configure it in User Secrets or environment variables.";
            return false;
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(masterConnectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            error = "Connection string 'MasterCRM' is malformed.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(builder.InitialCatalog))
        {
            error = "Connection string 'MasterCRM' must specify an Initial Catalog / Database.";
            return false;
        }

        if (!string.Equals(
                builder.InitialCatalog.Trim(),
                DevTenantSeedDatasetBuilder.RequiredMasterDatabaseName,
                StringComparison.Ordinal))
        {
            error = $"Safety error: MasterCRM connection must target the exact '{DevTenantSeedDatasetBuilder.RequiredMasterDatabaseName}' catalog.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(builder.FailoverPartner))
        {
            error = "Safety error: MasterCRM connection cannot configure a FailoverPartner.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            error = "Safety error: MasterCRM connection cannot configure an AttachDbFilename.";
            return false;
        }

        if (!IsLocalSqlServerTarget(builder.DataSource, localMachineName))
        {
            error = "Safety error: MasterCRM connection targets a remote or non-local SQL Server instance. Seeding is restricted strictly to local SQL Server.";
            return false;
        }

        masterDataSource = builder.DataSource.Trim();
        return true;
    }

    internal static bool BuildValidatedTenantConnectionString(
        IConfiguration configuration,
        string? serverName,
        string? databaseName,
        string? credentialKey,
        [NotNullWhen(true)] out string? connectionString,
        [NotNullWhen(false)] out string? error,
        string? localMachineName = null,
        string? expectedMasterDataSource = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        connectionString = null;
        error = null;

        var trimmedDatabase = databaseName?.Trim();
        if (!string.Equals(trimmedDatabase, DevTenantSeedDatasetBuilder.RequiredDatabaseName, StringComparison.Ordinal))
        {
            error = $"Target database must be '{DevTenantSeedDatasetBuilder.RequiredDatabaseName}'.";
            return false;
        }

        if (!IsLocalSqlServerTarget(serverName, localMachineName))
        {
            error = "Target tenant database registration points to a remote or non-local SQL Server instance. Seeding is blocked.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expectedMasterDataSource) &&
            !AreMatchingLocalSqlServerInstances(expectedMasterDataSource, serverName, localMachineName))
        {
            error = "Target tenant SQL Server instance does not match the validated local MasterCRM SQL Server instance. Seeding is blocked.";
            return false;
        }

        if (!TenantCredentialKeyValidator.IsValid(credentialKey))
        {
            error = "Tenant database registration is missing a valid CredentialKey.";
            return false;
        }

        var credentialSectionPath = $"TenantCredentials:{credentialKey}";
        var userId = configuration[$"{credentialSectionPath}:UserId"];
        var password = configuration[$"{credentialSectionPath}:Password"];

        if (string.IsNullOrWhiteSpace(userId))
        {
            error = "Tenant database UserId is missing for the registered CredentialKey.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            error = "Tenant database Password is missing for the registered CredentialKey.";
            return false;
        }

        var encrypt = !bool.TryParse(configuration[$"{credentialSectionPath}:Encrypt"], out var parsedEncrypt)
            || parsedEncrypt;
        var trustServerCertificate =
            bool.TryParse(configuration[$"{credentialSectionPath}:TrustServerCertificate"], out var parsedTrustCert)
            && parsedTrustCert;

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = serverName!.Trim(),
            InitialCatalog = trimmedDatabase!,
            UserID = userId,
            Password = password,
            IntegratedSecurity = false,
            Encrypt = encrypt,
            TrustServerCertificate = trustServerCertificate
        };

        connectionString = builder.ConnectionString;
        return true;
    }

    internal static bool ValidateCompanyUsers(
        IReadOnlyList<MasterUserRoleRecord> activeNonLockedUsers,
        [NotNullWhen(true)] out ResolvedCompanyUsers? resolved,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(activeNonLockedUsers);

        resolved = null;
        error = null;

        var adminIds = new List<string>();
        var agents = new List<(string Email, string UserId)>();

        foreach (var user in activeNonLockedUsers)
        {
            if (string.IsNullOrWhiteSpace(user.UserId))
            {
                error = "Encountered an active MasterCRM user record with a missing UserId.";
                return false;
            }

            if (user.RoleNames is null || user.RoleNames.Count != 1)
            {
                error = $"Active user '{user.Email}' must have exactly one assigned role (found {user.RoleNames?.Count ?? 0}).";
                return false;
            }

            var canonicalRole = AppRoles.All.FirstOrDefault(r =>
                string.Equals(r, user.RoleNames[0]?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (canonicalRole is null)
            {
                error = $"Active user '{user.Email}' holds unsupported role '{user.RoleNames[0]}'.";
                return false;
            }

            if (string.Equals(canonicalRole, AppRoles.Admin, StringComparison.Ordinal))
            {
                adminIds.Add(user.UserId);
            }
            else if (string.Equals(canonicalRole, AppRoles.Agent, StringComparison.Ordinal))
            {
                agents.Add((user.Email ?? string.Empty, user.UserId));
            }
        }

        if (adminIds.Count != DevTenantSeedDatasetBuilder.RequiredAdminCount)
        {
            error =
                $"Target company '{DevTenantSeedDatasetBuilder.RequiredCompanyCode}' must have exactly " +
                $"{DevTenantSeedDatasetBuilder.RequiredAdminCount} active Admin (found {adminIds.Count}).";
            return false;
        }

        if (agents.Count != DevTenantSeedDatasetBuilder.RequiredAgentCount)
        {
            error =
                $"Target company '{DevTenantSeedDatasetBuilder.RequiredCompanyCode}' must have exactly " +
                $"{DevTenantSeedDatasetBuilder.RequiredAgentCount} active Agents (found {agents.Count}).";
            return false;
        }

        var orderedAgentIds = agents
            .OrderBy(a => a.Email, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.UserId, StringComparer.Ordinal)
            .Select(a => a.UserId)
            .ToList();

        resolved = new ResolvedCompanyUsers
        {
            AdminUserId = adminIds[0],
            AgentUserIds = orderedAgentIds
        };

        return true;
    }

    private static async Task<DevTenantSeedDatasetBuilder.ExistingSeedSnapshot> CaptureExistingSeedSnapshotAsync(
        TenantCRMdbContext tenantDb,
        CancellationToken cancellationToken)
    {
        var propertyCodes = await tenantDb.Properties
            .AsNoTracking()
            .Where(p => p.PropertyCode.StartsWith(DevTenantSeedDatasetBuilder.PropertyCodePrefix))
            .Select(p => p.PropertyCode)
            .ToListAsync(cancellationToken);

        var leadCodes = await tenantDb.Leads
            .AsNoTracking()
            .Where(l => l.LeadCode.StartsWith(DevTenantSeedDatasetBuilder.LeadCodePrefix))
            .Select(l => l.LeadCode)
            .ToListAsync(cancellationToken);

        var inquiryMessages = await tenantDb.BuyerInquiries
            .AsNoTracking()
            .Where(bi => bi.Message != null && bi.Message.StartsWith(DevTenantSeedDatasetBuilder.BuyerInquiryMarkerPrefix))
            .Select(bi => bi.Message)
            .ToListAsync(cancellationToken);

        var submissionDescriptions = await tenantDb.PropertySubmissions
            .AsNoTracking()
            .Where(ps => ps.Description != null && ps.Description.StartsWith(DevTenantSeedDatasetBuilder.PropertySubmissionMarkerPrefix))
            .Select(ps => ps.Description)
            .ToListAsync(cancellationToken);

        var interactionNotes = await tenantDb.CustomerInteractions
            .AsNoTracking()
            .Where(ci => ci.Notes.StartsWith(DevTenantSeedDatasetBuilder.CustomerInteractionMarkerPrefix))
            .Select(ci => ci.Notes)
            .ToListAsync(cancellationToken);

        var followUpDescriptions = await tenantDb.FollowUpActivities
            .AsNoTracking()
            .Where(fa => fa.Description != null && fa.Description.StartsWith(DevTenantSeedDatasetBuilder.FollowUpMarkerPrefix))
            .Select(fa => fa.Description)
            .ToListAsync(cancellationToken);

        var appointmentNotes = await tenantDb.ViewingAppointments
            .AsNoTracking()
            .Where(va => va.Notes != null && va.Notes.StartsWith(DevTenantSeedDatasetBuilder.ViewingAppointmentMarkerPrefix))
            .Select(va => va.Notes)
            .ToListAsync(cancellationToken);

        var oppCodes = await tenantDb.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.OpportunityCode.StartsWith(DevTenantSeedDatasetBuilder.OpportunityCodePrefix))
            .Select(so => so.OpportunityCode)
            .ToListAsync(cancellationToken);

        var offerTerms = await tenantDb.Offers
            .AsNoTracking()
            .Where(o => o.TermsAndConditions != null && o.TermsAndConditions.StartsWith(DevTenantSeedDatasetBuilder.OfferMarkerPrefix))
            .Select(o => o.TermsAndConditions)
            .ToListAsync(cancellationToken);

        return new DevTenantSeedDatasetBuilder.ExistingSeedSnapshot
        {
            PropertyCodes = propertyCodes,
            LeadCodes = leadCodes,
            BuyerInquiryMarkers = ExtractMarkers(inquiryMessages, DevTenantSeedDatasetBuilder.BuyerInquiryMarkerPrefix),
            PropertySubmissionMarkers = ExtractMarkers(submissionDescriptions, DevTenantSeedDatasetBuilder.PropertySubmissionMarkerPrefix),
            CustomerInteractionMarkers = ExtractMarkers(interactionNotes, DevTenantSeedDatasetBuilder.CustomerInteractionMarkerPrefix),
            FollowUpMarkers = ExtractMarkers(followUpDescriptions, DevTenantSeedDatasetBuilder.FollowUpMarkerPrefix),
            ViewingAppointmentMarkers = ExtractMarkers(appointmentNotes, DevTenantSeedDatasetBuilder.ViewingAppointmentMarkerPrefix),
            OpportunityCodes = oppCodes,
            OfferMarkers = ExtractMarkers(offerTerms, DevTenantSeedDatasetBuilder.OfferMarkerPrefix)
        };
    }

    internal sealed record ExistingAppointmentSlot(
        int ViewingAppointmentId,
        string AssignedAgentUserId,
        DateTime ScheduledStartAt,
        DateTime ScheduledEndAt);

    internal static IReadOnlyList<string> ExtractMarkers(
        IEnumerable<string?> values,
        string bracketPrefix)
    {
        var markers = new List<string>();
        foreach (var value in values)
        {
            var extracted = DevTenantSeedDatasetBuilder.ExtractBracketMarker(
                value,
                bracketPrefix,
                ignoreCase: true);
            if (extracted is not null)
            {
                markers.Add(extracted);
            }
        }
        return markers;
    }

    private static async Task<string?> CheckExistingManualAppointmentConflictsAsync(
        TenantCRMdbContext tenantDb,
        IReadOnlyList<ViewingAppointment> plannedAppointments,
        CancellationToken cancellationToken)
    {
        var plannedActive = plannedAppointments
            .Where(va => va.Status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed)
            .ToList();

        if (plannedActive.Count == 0)
        {
            return null;
        }

        var minStart = plannedActive.Min(va => va.ScheduledStartAt);
        var maxEnd = plannedActive.Max(va => va.ScheduledEndAt);

        var existingActive = await tenantDb.ViewingAppointments
            .AsNoTracking()
            .Where(va =>
                (va.Status == ViewingAppointmentStatuses.Scheduled ||
                 va.Status == ViewingAppointmentStatuses.Confirmed) &&
                va.ScheduledStartAt < maxEnd &&
                va.ScheduledEndAt > minStart)
            .Select(va => new ExistingAppointmentSlot(
                va.ViewingAppointmentId,
                va.AssignedAgentUserId,
                va.ScheduledStartAt,
                va.ScheduledEndAt))
            .ToListAsync(cancellationToken);

        return FindManualAppointmentConflict(plannedActive, existingActive);
    }

    internal static string? FindManualAppointmentConflict(
        IReadOnlyList<ViewingAppointment> plannedAppointments,
        IReadOnlyList<ExistingAppointmentSlot> existingActive)
    {
        var plannedActive = plannedAppointments
            .Where(va => va.Status is ViewingAppointmentStatuses.Scheduled or ViewingAppointmentStatuses.Confirmed)
            .ToList();

        if (plannedActive.Count == 0 || existingActive.Count == 0)
        {
            return null;
        }

        foreach (var existing in existingActive)
        {
            var overlap = plannedActive.FirstOrDefault(p =>
                string.Equals(p.AssignedAgentUserId, existing.AssignedAgentUserId, StringComparison.Ordinal) &&
                p.ScheduledStartAt < existing.ScheduledEndAt &&
                p.ScheduledEndAt > existing.ScheduledStartAt);

            if (overlap is not null)
            {
                return
                    $"Existing manual ViewingAppointment ID {existing.ViewingAppointmentId} overlaps with a planned seed slot for one of the active Agents.";
            }
        }

        return null;
    }

    private static async Task WriteSummaryAsync(
        TextWriter stdout,
        string companyCode,
        string companyName,
        string databaseName,
        int manualPropertyCount,
        int insertedCount,
        bool dryRun,
        bool alreadySeeded)
    {
        await stdout.WriteLineAsync($"Target Company    : {companyCode} ({companyName})");
        await stdout.WriteLineAsync($"Target Database   : {databaseName}");
        await stdout.WriteLineAsync(
            $"Active Principals : {DevTenantSeedDatasetBuilder.RequiredAdminCount} Admin, {DevTenantSeedDatasetBuilder.RequiredAgentCount} Agents");
        await stdout.WriteLineAsync($"Manual Properties : {manualPropertyCount} preserved untouched");

        if (alreadySeeded)
        {
            await stdout.WriteLineAsync(
                $"Seed Status       : Already seeded (30 records/module, {DevTenantSeedDatasetBuilder.TotalRecordCount} total).");
            await stdout.WriteLineAsync(
                dryRun
                    ? "DRY-RUN: Already seeded. Zero records inserted or modified."
                    : "Idempotent no-op: Inserted 0 duplicate records.");
            return;
        }

        if (dryRun)
        {
            await stdout.WriteLineAsync(
                $"Planned Dataset   : {DevTenantSeedDatasetBuilder.RecordsPerModule} records x {DevTenantSeedDatasetBuilder.ModuleCount} modules = {DevTenantSeedDatasetBuilder.TotalRecordCount} records");
            await stdout.WriteLineAsync("  - Properties           : 30");
            await stdout.WriteLineAsync("  - Leads                : 30");
            await stdout.WriteLineAsync("  - BuyerInquiries       : 30");
            await stdout.WriteLineAsync("  - PropertySubmissions  : 30");
            await stdout.WriteLineAsync("  - CustomerInteractions : 30");
            await stdout.WriteLineAsync("  - FollowUpActivities   : 30");
            await stdout.WriteLineAsync("  - ViewingAppointments  : 30");
            await stdout.WriteLineAsync("  - SalesOpportunities   : 30");
            await stdout.WriteLineAsync("  - Offers               : 30");
            await stdout.WriteLineAsync(
                "DRY-RUN: All preconditions and dataset lifecycle validations passed. No database records were inserted or modified.");
            return;
        }

        await stdout.WriteLineAsync(
            $"Seed Completed    : Inserted {insertedCount} records (30 per module across {DevTenantSeedDatasetBuilder.ModuleCount} modules).");
        await stdout.WriteLineAsync("  - Properties           : 30");
        await stdout.WriteLineAsync("  - Leads                : 30");
        await stdout.WriteLineAsync("  - BuyerInquiries       : 30");
        await stdout.WriteLineAsync("  - PropertySubmissions  : 30");
        await stdout.WriteLineAsync("  - CustomerInteractions : 30");
        await stdout.WriteLineAsync("  - FollowUpActivities   : 30");
        await stdout.WriteLineAsync("  - ViewingAppointments  : 30");
        await stdout.WriteLineAsync("  - SalesOpportunities   : 30");
        await stdout.WriteLineAsync("  - Offers               : 30");
    }

    private static async Task SafeRollbackAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore secondary rollback failures when connection is already aborted.
        }
    }

    private static string? ResolveSafeLocalMachineName(string? localMachineName)
    {
        var candidate = (localMachineName ?? Environment.MachineName)?.Trim();
        if (string.IsNullOrWhiteSpace(candidate) ||
            candidate.Contains('.') ||
            candidate.Contains('\\') ||
            candidate.Contains('/'))
        {
            return null;
        }

        return candidate;
    }

    private static bool TryParseValidPort(string rawPort, out int port) =>
        int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
        port is >= 1 and <= 65535;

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

    internal static bool ContainsForbiddenSecretArgument(string[] args)
    {
        foreach (var rawArg in args)
        {
            var arg = rawArg?.Trim();
            if (string.IsNullOrEmpty(arg))
            {
                continue;
            }

            var flagPart = arg;
            var equalsIndex = arg.IndexOf('=');
            if (equalsIndex > 0)
            {
                flagPart = arg[..equalsIndex];
            }

            if (ForbiddenSecretFlags.Contains(flagPart) ||
                flagPart.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                flagPart.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                flagPart.Contains("connection", StringComparison.OrdinalIgnoreCase) ||
                flagPart.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                flagPart.Contains("credential", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("Offline Development Tenant Data Seeder Usage (Development environment only):");
        writer.WriteLine($"  dotnet run --project RealEstate.api -- {SeedFlag} \\");
        writer.WriteLine($"    {CompanyCodeOption} {DevTenantSeedDatasetBuilder.RequiredCompanyCode} \\");
        writer.WriteLine($"    {DatabaseNameOption} {DevTenantSeedDatasetBuilder.RequiredDatabaseName} \\");
        writer.WriteLine($"    [{DryRunFlag}]");
    }
}
