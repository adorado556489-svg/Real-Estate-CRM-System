using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Auth;

/// <summary>
/// Controlled, offline one-time administrative CLI bootstrapper for provisioning a new Company,
/// its TenantCRM database registration, and its initial Admin account before Kestrel starts.
/// Invoked exclusively via the "--bootstrap-company" CLI flag and never exposed over HTTP.
/// </summary>
public static class CompanyBootstrapCli
{
    public const string BootstrapFlag = "--bootstrap-company";

    public const string AdminPasswordEnvVar = "REALESTATE_BOOTSTRAP_ADMIN_PASSWORD";

    private const int MaxPasswordLength = 128;

    private static readonly HashSet<string> ForbiddenPasswordFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--password",
        "--admin-password",
        "-p"
    };

    private sealed class ValidatedBootstrapInput
    {
        public required string CompanyCode { get; init; }
        public required string CompanyName { get; init; }
        public required string ServerName { get; init; }
        public required string DatabaseName { get; init; }
        public required string CredentialKey { get; init; }
        public required string AdminEmail { get; init; }
        public required string AdminFirstName { get; init; }
        public string? AdminMiddleName { get; init; }
        public required string AdminLastName { get; init; }
        public string? AdminPhoneNumber { get; init; }
    }

    /// <summary>
    /// Returns true strictly when the process was launched with the "--bootstrap-company" CLI flag
    /// outside EF Core design-time tooling.
    /// </summary>
    public static bool IsBootstrapInvocation(string[]? args)
    {
        if (EF.IsDesignTime || args is null || args.Length == 0)
        {
            return false;
        }

        return args.Any(arg =>
            string.Equals(arg?.Trim(), BootstrapFlag, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Executes the offline company/tenant/initial-Admin bootstrap workflow and returns a process exit code
    /// (0 on success, 1 on validation/configuration/conflict/database error) so the caller exits immediately
    /// without starting Kestrel.
    /// </summary>
    public static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);

        if (!IsBootstrapInvocation(args))
        {
            Console.Error.WriteLine($"Bootstrap error: '{BootstrapFlag}' flag was not supplied.");
            return 1;
        }

        if (ContainsHelpFlag(args))
        {
            WriteUsage(Console.Out);
            return 0;
        }

        // Security check: reject any attempt to pass a password on the command line BEFORE parsing other values.
        if (ContainsForbiddenPasswordArgument(args))
        {
            Console.Error.WriteLine(
                $"Security error: Passwords must never be passed as command-line arguments. " +
                $"Supply the initial Admin password via environment variable '{AdminPasswordEnvVar}' " +
                $"or omit it to enter the password at the masked interactive prompt.");
            return 1;
        }

        if (!TryParseAndValidateArguments(args, out var input, out var validationErrors))
        {
            Console.Error.WriteLine("Bootstrap validation failed:");
            foreach (var error in validationErrors)
            {
                Console.Error.WriteLine($"  - {error}");
            }

            Console.Error.WriteLine();
            WriteUsage(Console.Error);
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        // Validate MasterCRM and TenantCredentials configuration presence without printing or logging values.
        var configErrors = ValidateRequiredConfiguration(configuration, input!.CredentialKey);
        if (configErrors.Count > 0)
        {
            Console.Error.WriteLine("Bootstrap configuration check failed:");
            foreach (var error in configErrors)
            {
                Console.Error.WriteLine($"  - {error}");
            }

            return 1;
        }

        // Obtain the initial Admin password securely via environment variable or masked console prompt.
        var (adminPassword, passwordAcquisitionError) = ReadAdminPasswordSecurely();
        if (passwordAcquisitionError is not null || adminPassword is null)
        {
            Console.Error.WriteLine($"Bootstrap password error: {passwordAcquisitionError}");
            return 1;
        }

        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        // Pre-validate password complexity against Identity validators before opening any DB transaction.
        var previewUser = new ApplicationUser
        {
            UserName = input.AdminEmail,
            Email = input.AdminEmail,
            FirstName = input.AdminFirstName,
            MiddleName = input.AdminMiddleName,
            LastName = input.AdminLastName
        };

        var passwordErrors = await ValidatePasswordPolicyAsync(userManager, previewUser, adminPassword);
        if (passwordErrors.Count > 0)
        {
            Console.Error.WriteLine("Bootstrap Admin password does not meet Identity password requirements:");
            foreach (var err in passwordErrors)
            {
                Console.Error.WriteLine($"  - {err}");
            }

            return 1;
        }

        try
        {
            // 1. Ensure Admin and Agent roles exist in MasterCRM.
            await IdentityRoleSeeder.SeedRolesAsync(services, cancellationToken);

            // 2. Execute all MasterCRM checks and inserts inside a single Serializable transaction
            // shared by MasterCRMdbContext, UserManager, and RoleManager.
            await using var transaction = await masterDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            if (!await roleManager.RoleExistsAsync(AppRoles.Admin))
            {
                await transaction.RollbackAsync(cancellationToken);
                Console.Error.WriteLine($"Bootstrap error: Required role '{AppRoles.Admin}' does not exist in MasterCRM.");
                return 1;
            }

            var duplicateError = await CheckForDuplicatesAsync(masterDb, userManager, input, cancellationToken);
            if (duplicateError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                Console.Error.WriteLine($"Bootstrap conflict: {duplicateError}");
                return 1;
            }

            var now = DateTime.UtcNow;

            var company = new Company
            {
                CompanyCode = input.CompanyCode,
                CompanyName = input.CompanyName,
                isActive = true,
                CreatedAt = now
            };

            masterDb.Companies.Add(company);
            await masterDb.SaveChangesAsync(cancellationToken);

            var companyDatabase = new CompanyDatabase
            {
                CompanyId = company.CompanyId,
                CompanyCode = company.CompanyCode,
                CompanyName = company.CompanyName,
                ServerName = input.ServerName,
                DatabaseName = input.DatabaseName,
                CredentialKey = input.CredentialKey,
                IsActive = true,
                CreatedAt = now
            };

            masterDb.CompanyDatabases.Add(companyDatabase);
            await masterDb.SaveChangesAsync(cancellationToken);

            var adminUser = new ApplicationUser
            {
                UserName = input.AdminEmail,
                Email = input.AdminEmail,
                PhoneNumber = input.AdminPhoneNumber,
                FirstName = input.AdminFirstName,
                MiddleName = input.AdminMiddleName,
                LastName = input.AdminLastName,
                CompanyId = company.CompanyId,
                IsActive = true,
                LockoutEnabled = true,
                CreatedAt = now
            };

            var createUserResult = await userManager.CreateAsync(adminUser, adminPassword);
            if (!createUserResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                Console.Error.WriteLine("Bootstrap failed while creating initial Admin account:");
                foreach (var error in createUserResult.Errors)
                {
                    Console.Error.WriteLine($"  - [{error.Code}] {error.Description}");
                }

                return 1;
            }

            // Guarantee LockoutEnabled = true regardless of IdentityOptions.Lockout.AllowedForNewUsers defaults.
            if (!adminUser.LockoutEnabled)
            {
                var lockoutResult = await userManager.SetLockoutEnabledAsync(adminUser, enabled: true);
                if (!lockoutResult.Succeeded)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    Console.Error.WriteLine("Bootstrap failed while enabling account lockout on initial Admin account.");
                    return 1;
                }
            }

            var addRoleResult = await userManager.AddToRoleAsync(adminUser, AppRoles.Admin);
            if (!addRoleResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                Console.Error.WriteLine($"Bootstrap failed while assigning '{AppRoles.Admin}' role to initial Admin account:");
                foreach (var error in addRoleResult.Errors)
                {
                    Console.Error.WriteLine($"  - [{error.Code}] {error.Description}");
                }

                return 1;
            }

            await transaction.CommitAsync(cancellationToken);

            // Output strictly non-secret identifiers (no server names, database names, credential keys, or passwords).
            Console.Out.WriteLine("Company bootstrap completed successfully.");
            Console.Out.WriteLine($"  CompanyId        : {company.CompanyId}");
            Console.Out.WriteLine($"  CompanyCode      : {company.CompanyCode}");
            Console.Out.WriteLine($"  CompanyName      : {company.CompanyName}");
            Console.Out.WriteLine($"  CompanyDatabaseId: {companyDatabase.Id}");
            Console.Out.WriteLine($"  AdminUserId      : {adminUser.Id}");
            Console.Out.WriteLine($"  AdminEmail       : {adminUser.Email}");
            Console.Out.WriteLine($"  AssignedRole     : {AppRoles.Admin}");
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine("Bootstrap cancelled.");
            return 1;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            Console.Error.WriteLine(
                "Bootstrap conflict: A duplicate CompanyCode, CredentialKey, or Admin account already exists in MasterCRM. All changes were rolled back.");
            return 1;
        }
        catch (Exception ex) when (ex is DbUpdateException or SqlException or InvalidOperationException)
        {
            Console.Error.WriteLine(
                "Bootstrap failed due to a MasterCRM database error. All changes were rolled back.");
            return 1;
        }
    }

    private static async Task<string?> CheckForDuplicatesAsync(
        MasterCRMdbContext masterDb,
        UserManager<ApplicationUser> userManager,
        ValidatedBootstrapInput input,
        CancellationToken cancellationToken)
    {
        var companyCodeExists = await masterDb.Companies
            .AsNoTracking()
            .AnyAsync(c => c.CompanyCode == input.CompanyCode, cancellationToken);

        if (companyCodeExists)
        {
            return $"A Company with CompanyCode '{input.CompanyCode}' already exists.";
        }

        var credentialKeyExists = await masterDb.CompanyDatabases
            .AsNoTracking()
            .AnyAsync(cd => cd.CredentialKey == input.CredentialKey, cancellationToken);

        if (credentialKeyExists)
        {
            return "A CompanyDatabase registration with the specified CredentialKey already exists.";
        }

        var serverAndDbExists = await masterDb.CompanyDatabases
            .AsNoTracking()
            .AnyAsync(
                cd => cd.ServerName != null
                   && cd.DatabaseName != null
                   && cd.ServerName == input.ServerName
                   && cd.DatabaseName == input.DatabaseName,
                cancellationToken);

        if (serverAndDbExists)
        {
            return "A CompanyDatabase registration for the specified ServerName and DatabaseName combination already exists.";
        }

        var existingByEmail = await userManager.FindByEmailAsync(input.AdminEmail);
        if (existingByEmail is not null)
        {
            return $"A user account with Email '{input.AdminEmail}' already exists.";
        }

        var existingByUserName = await userManager.FindByNameAsync(input.AdminEmail);
        if (existingByUserName is not null)
        {
            return $"A user account with UserName '{input.AdminEmail}' already exists.";
        }

        return null;
    }

    private static List<string> ValidateRequiredConfiguration(
        IConfiguration configuration,
        string credentialKey)
    {
        var errors = new List<string>();

        var masterConnectionString = configuration.GetConnectionString("MasterCRM");
        if (string.IsNullOrWhiteSpace(masterConnectionString))
        {
            errors.Add(
                "Connection string 'MasterCRM' is not configured. Configure it in User Secrets or environment variables.");
        }

        if (!TenantCredentialKeyValidator.IsValid(credentialKey))
        {
            errors.Add(
                $"Specified CredentialKey is invalid. It must match {TenantCredentialKeyValidator.AllowedPattern}.");
            return errors;
        }

        var sectionPath = $"TenantCredentials:{credentialKey}";
        var tenantUserId = configuration[$"{sectionPath}:UserId"];
        var tenantPassword = configuration[$"{sectionPath}:Password"];

        if (string.IsNullOrWhiteSpace(tenantUserId))
        {
            errors.Add(
                "Tenant database UserId is missing for the specified CredentialKey under 'TenantCredentials:<CredentialKey>:UserId'.");
        }

        if (string.IsNullOrWhiteSpace(tenantPassword))
        {
            errors.Add(
                "Tenant database Password is missing for the specified CredentialKey under 'TenantCredentials:<CredentialKey>:Password'.");
        }

        return errors;
    }

    private static async Task<List<string>> ValidatePasswordPolicyAsync(
        UserManager<ApplicationUser> userManager,
        ApplicationUser user,
        string password)
    {
        var errors = new List<string>();

        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password);
            if (!result.Succeeded)
            {
                errors.AddRange(result.Errors.Select(e => e.Description));
            }
        }

        return errors;
    }

    private static bool ContainsHelpFlag(string[] args) =>
        args.Any(arg =>
        {
            var trimmed = arg?.Trim();
            return string.Equals(trimmed, "--help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "-h", StringComparison.OrdinalIgnoreCase);
        });

    private static bool ContainsForbiddenPasswordArgument(string[] args)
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

            if (ForbiddenPasswordFlags.Contains(flagPart) ||
                flagPart.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseAndValidateArguments(
        string[] args,
        out ValidatedBootstrapInput? input,
        out List<string> errors)
    {
        input = null;
        errors = new List<string>();

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sawBootstrapFlag = false;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i]?.Trim() ?? string.Empty;
            if (token.Length == 0)
            {
                continue;
            }

            if (string.Equals(token, BootstrapFlag, StringComparison.OrdinalIgnoreCase))
            {
                sawBootstrapFlag = true;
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
                if (i + 1 >= args.Length || (args[i + 1]?.TrimStart().StartsWith("--", StringComparison.Ordinal) ?? false))
                {
                    errors.Add($"Option '{optionName}' requires a value.");
                    continue;
                }

                optionValue = args[++i];
            }

            if (!IsSupportedOption(optionName))
            {
                errors.Add($"Unknown bootstrap option '{optionName}'.");
                continue;
            }

            if (!values.TryAdd(optionName, optionValue ?? string.Empty))
            {
                errors.Add($"Duplicate bootstrap option '{optionName}'.");
            }
        }

        if (!sawBootstrapFlag)
        {
            errors.Add($"Missing required '{BootstrapFlag}' flag.");
        }

        var companyCode = GetTrimmed(values, "--company-code");
        var companyName = GetTrimmed(values, "--company-name");
        var serverName = GetTrimmed(values, "--server-name");
        var databaseName = GetTrimmed(values, "--database-name");
        var credentialKey = values.TryGetValue("--credential-key", out var rawCredentialKey)
            ? rawCredentialKey
            : string.Empty;
        var adminEmail = GetTrimmed(values, "--admin-email");
        var adminFirstName = GetTrimmed(values, "--admin-first-name");
        var adminMiddleName = GetTrimmedOrNull(values, "--admin-middle-name");
        var adminLastName = GetTrimmed(values, "--admin-last-name");
        var adminPhone = GetTrimmedOrNull(values, "--admin-phone");

        ValidateRequiredString(companyCode, "--company-code", 50, errors);
        ValidateRequiredString(companyName, "--company-name", 200, errors);
        ValidateRequiredString(serverName, "--server-name", 200, errors);
        ValidateRequiredString(databaseName, "--database-name", 200, errors);
        if (!TenantCredentialKeyValidator.IsValid(credentialKey))
        {
            errors.Add(
                $"'--credential-key' is required, must not exceed {TenantCredentialKeyValidator.MaxLength} characters, and may contain only ASCII letters, digits, underscores ('_'), and hyphens ('-').");
        }
        ValidateRequiredString(adminFirstName, "--admin-first-name", 100, errors);
        if (adminMiddleName is not null && adminMiddleName.Length > 100)
        {
            errors.Add("'--admin-middle-name' cannot exceed 100 characters.");
        }
        ValidateRequiredString(adminLastName, "--admin-last-name", 100, errors);

        if (adminEmail.Length == 0)
        {
            errors.Add("'--admin-email' is required.");
        }
        else if (adminEmail.Length > 256)
        {
            errors.Add("'--admin-email' cannot exceed 256 characters.");
        }
        else if (!new EmailAddressAttribute().IsValid(adminEmail))
        {
            errors.Add("'--admin-email' is not a valid email address.");
        }

        if (adminPhone is not null && adminPhone.Length > 30)
        {
            errors.Add("'--admin-phone' cannot exceed 30 characters.");
        }

        if (errors.Count > 0)
        {
            return false;
        }

        input = new ValidatedBootstrapInput
        {
            CompanyCode = companyCode,
            CompanyName = companyName,
            ServerName = serverName,
            DatabaseName = databaseName,
            CredentialKey = credentialKey,
            AdminEmail = adminEmail,
            AdminFirstName = adminFirstName,
            AdminMiddleName = adminMiddleName,
            AdminLastName = adminLastName,
            AdminPhoneNumber = adminPhone
        };

        return true;
    }

    private static bool IsSupportedOption(string optionName) =>
        optionName.Equals("--company-code", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--company-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--server-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--database-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--credential-key", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--admin-email", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--admin-first-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--admin-middle-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--admin-last-name", StringComparison.OrdinalIgnoreCase) ||
        optionName.Equals("--admin-phone", StringComparison.OrdinalIgnoreCase);

    private static string GetTrimmed(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var raw) ? raw.Trim() : string.Empty;

    private static string? GetTrimmedOrNull(Dictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static void ValidateRequiredString(
        string value,
        string optionName,
        int maxLength,
        List<string> errors)
    {
        if (value.Length == 0)
        {
            errors.Add($"'{optionName}' is required.");
        }
        else if (value.Length > maxLength)
        {
            errors.Add($"'{optionName}' cannot exceed {maxLength} characters.");
        }
    }

    private static (string? Password, string? Error) ReadAdminPasswordSecurely()
    {
        // Do not trim password so intentional leading/trailing characters are preserved.
        var envPassword = Environment.GetEnvironmentVariable(AdminPasswordEnvVar);
        if (!string.IsNullOrEmpty(envPassword))
        {
            // Clear the process-level environment variable immediately after reading.
            Environment.SetEnvironmentVariable(AdminPasswordEnvVar, null);

            if (string.IsNullOrWhiteSpace(envPassword))
            {
                return (null, $"Environment variable '{AdminPasswordEnvVar}' cannot be whitespace-only.");
            }

            if (envPassword.Length > MaxPasswordLength)
            {
                return (null, $"Password cannot exceed {MaxPasswordLength} characters.");
            }

            return (envPassword, null);
        }

        if (Console.IsInputRedirected)
        {
            return (
                null,
                $"Console input is redirected and environment variable '{AdminPasswordEnvVar}' is not set. " +
                $"Set '{AdminPasswordEnvVar}' or run '{BootstrapFlag}' in an interactive terminal.");
        }

        var firstEntry = ReadMaskedLine("Enter initial Admin password: ");
        if (firstEntry is null)
        {
            return (null, "Password entry was cancelled.");
        }

        if (string.IsNullOrWhiteSpace(firstEntry))
        {
            return (null, "Password is required and cannot be whitespace-only.");
        }

        if (firstEntry.Length > MaxPasswordLength)
        {
            return (null, $"Password cannot exceed {MaxPasswordLength} characters.");
        }

        var confirmEntry = ReadMaskedLine("Confirm initial Admin password: ");
        if (confirmEntry is null)
        {
            return (null, "Password confirmation was cancelled.");
        }

        if (!string.Equals(firstEntry, confirmEntry, StringComparison.Ordinal))
        {
            return (null, "Passwords do not match.");
        }

        return (firstEntry, null);
    }

    private static string? ReadMaskedLine(string prompt)
    {
        Console.Out.Write(prompt);
        var builder = new StringBuilder();

        while (true)
        {
            var keyInfo = Console.ReadKey(intercept: true);

            if (keyInfo.Key == ConsoleKey.Enter)
            {
                Console.Out.WriteLine();
                return builder.ToString();
            }

            if (keyInfo.Key == ConsoleKey.Escape ||
                (keyInfo.Key == ConsoleKey.C && keyInfo.Modifiers.HasFlag(ConsoleModifiers.Control)))
            {
                builder.Clear();
                Console.Out.WriteLine();
                return null;
            }

            if (keyInfo.Key == ConsoleKey.Backspace)
            {
                if (builder.Length > 0)
                {
                    builder.Length--;
                    Console.Out.Write("\b \b");
                }

                continue;
            }

            if (!char.IsControl(keyInfo.KeyChar))
            {
                builder.Append(keyInfo.KeyChar);
                Console.Out.Write('*');
            }
        }
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("Offline Company & Initial Admin Bootstrap Usage:");
        writer.WriteLine($"  dotnet run --project RealEstate.api -- {BootstrapFlag} \\");
        writer.WriteLine("    --company-code <CODE> \\");
        writer.WriteLine("    --company-name \"<COMPANY NAME>\" \\");
        writer.WriteLine("    --server-name \"<SQL SERVER>\" \\");
        writer.WriteLine("    --database-name \"<TENANT DB NAME>\" \\");
        writer.WriteLine("    --credential-key \"<CREDENTIAL KEY>\" \\");
        writer.WriteLine("    --admin-email \"<EMAIL>\" \\");
        writer.WriteLine("    --admin-first-name \"<FIRST NAME>\" \\");
        writer.WriteLine("    [--admin-middle-name \"<MIDDLE NAME>\"] \\");
        writer.WriteLine("    --admin-last-name \"<LAST NAME>\" \\");
        writer.WriteLine("    [--admin-phone \"<PHONE>\"]");
        writer.WriteLine();
        writer.WriteLine("Password Input (never pass via CLI arguments):");
        writer.WriteLine($"  - Set environment variable '{AdminPasswordEnvVar}', OR");
        writer.WriteLine("  - Omit the variable to be prompted with masked interactive console input.");
    }
}
