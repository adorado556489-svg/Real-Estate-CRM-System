using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Auth;

/// <summary>
/// Controlled one-time offline CLI workflow for provisioning a platform-level SuperAdmin account
/// in MasterCRM without modifying any company or tenant database.
/// Passwords are never accepted on the command line; they must be supplied via
/// REALESTATE_BOOTSTRAP_SUPERADMIN_PASSWORD or an interactive masked console prompt.
/// </summary>
public static class SuperAdminBootstrapCli
{
    public const string BootstrapFlag = "--bootstrap-superadmin";
    public const string SuperAdminPasswordEnvVar = "REALESTATE_BOOTSTRAP_SUPERADMIN_PASSWORD";

    private const int MaxPasswordLength = 256;

    private static readonly HashSet<string> SupportedOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--email",
        "--first-name",
        "--middle-name",
        "--last-name",
        "--phone"
    };

    private static readonly HashSet<string> ForbiddenPasswordFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--password",
        "--superadmin-password",
        "--admin-password",
        "-p"
    };

    internal sealed record ValidatedSuperAdminInput(
        string Email,
        string FirstName,
        string? MiddleName,
        string LastName,
        string? Phone);

    public static bool IsBootstrapInvocation(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Any(arg => string.Equals(arg?.Trim(), BootstrapFlag, StringComparison.OrdinalIgnoreCase));
    }

    public static Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        return RunAsync(
            args,
            services,
            Environment.GetEnvironmentVariable,
            Console.Out,
            Console.Error,
            cancellationToken);
    }

    internal static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        Func<string, string?> getEnvironmentVariable,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (ContainsHelpFlag(args))
        {
            WriteUsage(stdout);
            return 0;
        }

        if (ContainsForbiddenPasswordArgument(args))
        {
            await stderr.WriteLineAsync(
                "Security policy violation: Passwords must NOT be passed as CLI arguments.");
            await stderr.WriteLineAsync(
                $"Supply the SuperAdmin password via environment variable '{SuperAdminPasswordEnvVar}' or interactive masked prompt.");
            return 1;
        }

        if (!TryParseAndValidateArguments(args, out var input, out var validationErrors))
        {
            await stderr.WriteLineAsync("SuperAdmin bootstrap argument validation failed:");
            foreach (var error in validationErrors)
            {
                await stderr.WriteLineAsync($"  - {error}");
            }

            await stderr.WriteLineAsync();
            WriteUsage(stderr);
            return 1;
        }

        using var scope = services.CreateScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();

        if (masterDb.Database.IsRelational())
        {
            var masterConnectionString = configuration.GetConnectionString("MasterCRM");
            if (string.IsNullOrWhiteSpace(masterConnectionString))
            {
                await stderr.WriteLineAsync("SuperAdmin bootstrap configuration validation failed:");
                await stderr.WriteLineAsync(
                    "  - Connection string 'MasterCRM' is not configured. Configure it in User Secrets or environment variables.");
                return 1;
            }
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        var (password, passwordError) = ResolvePassword(getEnvironmentVariable);
        if (password is null)
        {
            await stderr.WriteLineAsync($"SuperAdmin bootstrap aborted: {passwordError}");
            return 1;
        }

        var duplicateError = await CheckForDuplicatesAsync(userManager, input!, cancellationToken);
        if (duplicateError is not null)
        {
            await stderr.WriteLineAsync($"SuperAdmin bootstrap conflict: {duplicateError}");
            return 1;
        }

        var probeUser = new ApplicationUser
        {
            UserName = input!.Email,
            Email = input.Email,
            FirstName = input.FirstName,
            MiddleName = input.MiddleName,
            LastName = input.LastName,
            PhoneNumber = input.Phone,
            CompanyId = null,
            IsActive = true
        };

        var passwordPolicyErrors = await ValidatePasswordPolicyAsync(userManager, probeUser, password);
        if (passwordPolicyErrors.Count > 0)
        {
            await stderr.WriteLineAsync("SuperAdmin password does not meet ASP.NET Identity password complexity rules:");
            foreach (var error in passwordPolicyErrors)
            {
                await stderr.WriteLineAsync($"  - {error}");
            }

            return 1;
        }

        try
        {
            await using var transaction = masterDb.Database.IsRelational()
                ? await masterDb.Database.BeginTransactionAsync(cancellationToken)
                : null;

            if (!await roleManager.RoleExistsAsync(AppRoles.SuperAdmin))
            {
                var roleCreateResult = await roleManager.CreateAsync(new IdentityRole(AppRoles.SuperAdmin));
                if (!roleCreateResult.Succeeded)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    await stderr.WriteLineAsync("Failed to ensure SuperAdmin role exists in MasterCRM:");
                    foreach (var error in roleCreateResult.Errors)
                    {
                        await stderr.WriteLineAsync($"  - [{error.Code}] {error.Description}");
                    }

                    return 1;
                }
            }

            var superAdminUser = new ApplicationUser
            {
                UserName = input.Email,
                Email = input.Email,
                PhoneNumber = input.Phone,
                FirstName = input.FirstName,
                MiddleName = input.MiddleName,
                LastName = input.LastName,
                CompanyId = null,
                IsActive = true,
                EmailConfirmed = true,
                LockoutEnabled = true,
                CreatedAt = DateTime.UtcNow
            };

            var createUserResult = await userManager.CreateAsync(superAdminUser, password);
            if (!createUserResult.Succeeded)
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                await stderr.WriteLineAsync("Failed to create SuperAdmin user account in MasterCRM:");
                foreach (var error in createUserResult.Errors)
                {
                    await stderr.WriteLineAsync($"  - [{error.Code}] {error.Description}");
                }

                return 1;
            }

            var addRoleResult = await userManager.AddToRoleAsync(superAdminUser, AppRoles.SuperAdmin);
            if (!addRoleResult.Succeeded)
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                await stderr.WriteLineAsync("Failed to assign SuperAdmin role in MasterCRM:");
                foreach (var error in addRoleResult.Errors)
                {
                    await stderr.WriteLineAsync($"  - [{error.Code}] {error.Description}");
                }

                return 1;
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            await stdout.WriteLineAsync("SuperAdmin bootstrap completed successfully.");
            await stdout.WriteLineAsync($"  SuperAdminUserId : {superAdminUser.Id}");
            await stdout.WriteLineAsync($"  Email            : {superAdminUser.Email}");
            await stdout.WriteLineAsync($"  AssignedRole     : {AppRoles.SuperAdmin}");
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("SuperAdmin bootstrap cancelled.");
            return 1;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await stderr.WriteLineAsync(
                "SuperAdmin bootstrap conflict: An account with that Email or UserName already exists in MasterCRM. All changes were rolled back.");
            return 1;
        }
        catch (Exception ex) when (ex is DbUpdateException or SqlException or InvalidOperationException)
        {
            await stderr.WriteLineAsync(
                "SuperAdmin bootstrap failed due to a MasterCRM database error. All changes were rolled back.");
            return 1;
        }
    }

    internal static async Task<string?> CheckForDuplicatesAsync(
        UserManager<ApplicationUser> userManager,
        ValidatedSuperAdminInput input,
        CancellationToken cancellationToken)
    {
        var existingByEmail = await userManager.FindByEmailAsync(input.Email);
        if (existingByEmail is not null)
        {
            return $"A user account with Email '{input.Email}' already exists.";
        }

        var existingByUserName = await userManager.FindByNameAsync(input.Email);
        if (existingByUserName is not null)
        {
            return $"A user account with UserName '{input.Email}' already exists.";
        }

        return null;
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

    internal static bool ContainsHelpFlag(string[] args) =>
        args.Any(arg =>
        {
            var trimmed = arg?.Trim();
            return string.Equals(trimmed, "--help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "-h", StringComparison.OrdinalIgnoreCase);
        });

    internal static bool ContainsForbiddenPasswordArgument(string[] args)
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

    internal static bool TryParseAndValidateArguments(
        string[] args,
        out ValidatedSuperAdminInput? input,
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

            if (!SupportedOptions.Contains(optionName))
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

        var email = GetTrimmed(values, "--email");
        var firstName = GetTrimmed(values, "--first-name");
        var middleName = GetTrimmedOrNull(values, "--middle-name");
        var lastName = GetTrimmed(values, "--last-name");
        var phone = GetTrimmedOrNull(values, "--phone");

        ValidateRequiredString(firstName, "--first-name", 100, errors);
        if (middleName is not null && middleName.Length > 100)
        {
            errors.Add("'--middle-name' cannot exceed 100 characters.");
        }
        ValidateRequiredString(lastName, "--last-name", 100, errors);

        if (email.Length == 0)
        {
            errors.Add("'--email' is required.");
        }
        else if (email.Length > 256)
        {
            errors.Add("'--email' cannot exceed 256 characters.");
        }
        else if (!new EmailAddressAttribute().IsValid(email))
        {
            errors.Add("'--email' is not a valid email address.");
        }

        if (phone is not null && phone.Length > 30)
        {
            errors.Add("'--phone' cannot exceed 30 characters.");
        }

        if (errors.Count > 0)
        {
            return false;
        }

        input = new ValidatedSuperAdminInput(
            email,
            firstName,
            middleName,
            lastName,
            phone);
        return true;
    }

    private static string GetTrimmed(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var raw) ? raw.Trim() : string.Empty;

    private static string? GetTrimmedOrNull(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static void ValidateRequiredString(string value, string optionName, int maxLength, List<string> errors)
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

    internal static (string? Password, string? Error) ResolvePassword(
        Func<string, string?> getEnvironmentVariable)
    {
        var fromEnv = getEnvironmentVariable(SuperAdminPasswordEnvVar);
        if (fromEnv is not null)
        {
            if (string.IsNullOrWhiteSpace(fromEnv))
            {
                return (null, $"Environment variable '{SuperAdminPasswordEnvVar}' is set but empty or whitespace-only.");
            }

            if (fromEnv.Length > MaxPasswordLength)
            {
                return (null, $"Password cannot exceed {MaxPasswordLength} characters.");
            }

            return (fromEnv, null);
        }

        if (Console.IsInputRedirected)
        {
            return (
                null,
                $"Console input is redirected and environment variable '{SuperAdminPasswordEnvVar}' is not set. " +
                $"Set '{SuperAdminPasswordEnvVar}' or run '{BootstrapFlag}' in an interactive terminal.");
        }

        var firstEntry = ReadMaskedLine("Enter initial SuperAdmin password: ");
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

        var confirmEntry = ReadMaskedLine("Confirm initial SuperAdmin password: ");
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
        writer.WriteLine("Offline Platform SuperAdmin Bootstrap Usage:");
        writer.WriteLine($"  dotnet run --project RealEstate.api -- {BootstrapFlag} \\");
        writer.WriteLine("    --email \"<EMAIL>\" \\");
        writer.WriteLine("    --first-name \"<FIRST NAME>\" \\");
        writer.WriteLine("    [--middle-name \"<MIDDLE NAME>\"] \\");
        writer.WriteLine("    --last-name \"<LAST NAME>\" \\");
        writer.WriteLine("    [--phone \"<PHONE>\"]");
        writer.WriteLine();
        writer.WriteLine("Password Input (never pass via CLI arguments):");
        writer.WriteLine($"  - Set environment variable '{SuperAdminPasswordEnvVar}', OR");
        writer.WriteLine("  - Omit the variable to be prompted with masked interactive console input.");
    }
}
