using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class AuthEndpoints
{
    public const string LoginRateLimitPolicyName = "AuthLogin";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth");

        // 1. Authenticate user credentials, enforce lockout/active/company/role/tenant checks, and issue JWT
        auth.MapPost("/login", async (
            LoginRequest request,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ITenantDatabaseResolver tenantDatabaseResolver,
            IJwtTokenService jwtTokenService,
            CancellationToken cancellationToken) =>
        {
            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var validationErrors = ValidateLoginInput(
                request.Email,
                request.Password,
                out var email,
                out var password);

            if (validationErrors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = validationErrors
                });
            }

            var user = await userManager.FindByEmailAsync(email!);
            if (user is null)
            {
                return UnauthorizedInvalidCredentials();
            }

            // Evaluate password & lockout first so unauthenticated callers cannot probe inactive user/company state.
            var signInResult = await signInManager.CheckPasswordSignInAsync(
                user,
                password!,
                lockoutOnFailure: true);

            if (signInResult.IsLockedOut)
            {
                return Forbidden(
                    "Account is currently locked due to multiple failed sign-in attempts. Contact your company administrator or try again later.");
            }

            if (!signInResult.Succeeded)
            {
                return UnauthorizedInvalidCredentials();
            }

            if (!user.IsActive)
            {
                return Forbidden("User account is inactive. Contact your company administrator.");
            }

            var assignedRoles = await userManager.GetRolesAsync(user);
            if (!TryResolveSingleSupportedRole(assignedRoles, out var canonicalRole))
            {
                return Forbidden(
                    "User account must hold exactly one supported role ('SuperAdmin', 'Admin', or 'Agent'). Contact your administrator.");
            }

            var isSuperAdmin = string.Equals(canonicalRole, AppRoles.SuperAdmin, StringComparison.Ordinal);

            AuthenticatedCompanyDto? companyDto = null;
            IReadOnlyList<TenantDatabaseSummary> tenantDatabases = Array.Empty<TenantDatabaseSummary>();
            int? resolvedCompanyId = null;

            if (isSuperAdmin)
            {
                if (user.CompanyId.HasValue)
                {
                    return Forbidden("SuperAdmin accounts cannot belong to a company.");
                }
            }
            else
            {
                if (!user.CompanyId.HasValue || user.CompanyId.Value <= 0)
                {
                    return Forbidden("Company user account does not have a valid company assignment.");
                }

                var company = await masterDb.Companies
                    .AsNoTracking()
                    .Where(c => c.CompanyId == user.CompanyId.Value)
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
                    return Forbidden("Company account is inactive or unavailable.");
                }

                tenantDatabases = await tenantDatabaseResolver.GetActiveTenantDatabasesAsync(
                    user.CompanyId.Value,
                    cancellationToken);

                if (tenantDatabases.Count == 0)
                {
                    return Forbidden(
                        "No active tenant database is available for your company. Contact your administrator.");
                }

                resolvedCompanyId = company.CompanyId;
                companyDto = new AuthenticatedCompanyDto
                {
                    CompanyId = company.CompanyId,
                    CompanyCode = company.CompanyCode.Trim(),
                    CompanyName = company.CompanyName.Trim()
                };
            }

            if (string.IsNullOrWhiteSpace(user.SecurityStamp))
            {
                var stampResult = await userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    if (HasConcurrencyFailureError(stampResult))
                    {
                        return Results.Conflict(new
                        {
                            message = "Concurrency conflict: the user account was modified concurrently. Please retry."
                        });
                    }

                    return Results.Json(
                        new { message = "Unable to initialize account security stamp." },
                        statusCode: StatusCodes.Status500InternalServerError);
                }

                if (string.IsNullOrWhiteSpace(user.SecurityStamp))
                {
                    return Results.Json(
                        new { message = "Unable to initialize account security stamp." },
                        statusCode: StatusCodes.Status500InternalServerError);
                }
            }

            var userEmail = TrimOrNull(user.Email);
            if (userEmail is null)
            {
                return Forbidden("User account does not have a valid email address configured.");
            }

            var issuedToken = jwtTokenService.CreateAccessToken(new JwtTokenRequest(
                UserId: user.Id,
                Email: userEmail,
                CompanyId: resolvedCompanyId,
                Role: canonicalRole,
                SecurityStamp: user.SecurityStamp!));

            int? defaultDatabaseId = tenantDatabases.Count == 1
                ? tenantDatabases[0].CompanyDatabaseId
                : null;

            return Results.Ok(new LoginResponse
            {
                AccessToken = issuedToken.AccessToken,
                TokenType = "Bearer",
                ExpiresAtUtc = SpecifyUtc(issuedToken.ExpiresAtUtc),
                User = new AuthenticatedUserDto
                {
                    Id = user.Id,
                    UserName = user.UserName ?? userEmail,
                    Email = userEmail,
                    PhoneNumber = user.PhoneNumber,
                    FirstName = user.FirstName,
                    MiddleName = user.MiddleName,
                    LastName = user.LastName,
                    Role = canonicalRole,
                    IsActive = user.IsActive
                },
                Company = companyDto,
                DefaultCompanyDatabaseId = defaultDatabaseId,
                RequiresDatabaseSelection = tenantDatabases.Count > 1,
                TenantDatabases = tenantDatabases
            });
        }).AllowAnonymous().RequireRateLimiting(LoginRateLimitPolicyName);

        // 2. Retrieve current authenticated user profile, company, role, and safe tenant database summaries
        auth.MapGet("/me", async (
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDatabaseResolver tenantDatabaseResolver,
            CancellationToken cancellationToken) =>
        {
            if (!currentUser.IsAuthenticated ||
                string.IsNullOrWhiteSpace(currentUser.UserId) ||
                string.IsNullOrWhiteSpace(currentUser.Role))
            {
                return Results.Unauthorized();
            }

            var userRecord = await masterDb.Users
                .AsNoTracking()
                .Where(u => u.Id == currentUser.UserId)
                .Select(u => new
                {
                    u.Id,
                    u.UserName,
                    u.Email,
                    u.PhoneNumber,
                    u.FirstName,
                    u.MiddleName,
                    u.LastName,
                    u.CompanyId,
                    u.IsActive,
                    u.LockoutEnabled,
                    u.LockoutEnd,
                    Company = u.Company != null
                        ? new
                        {
                            u.Company.CompanyId,
                            u.Company.CompanyCode,
                            u.Company.CompanyName,
                            u.Company.isActive
                        }
                        : null
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (userRecord is null)
            {
                return Results.Unauthorized();
            }

            if (!userRecord.IsActive)
            {
                return Forbidden("User account is inactive.");
            }

            if (IsCurrentlyLockedOut(userRecord.LockoutEnabled, userRecord.LockoutEnd, DateTimeOffset.UtcNow))
            {
                return Forbidden("User account is currently locked.");
            }

            var roleNames = await (
                from ur in masterDb.UserRoles.AsNoTracking()
                join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where ur.UserId == userRecord.Id
                select r.Name
            ).ToListAsync(cancellationToken);

            if (!TryResolveSingleSupportedRole(roleNames, out var canonicalRole) ||
                !string.Equals(canonicalRole, currentUser.Role, StringComparison.Ordinal))
            {
                return Forbidden("User role assignment is invalid or has changed. Please sign in again.");
            }

            var isSuperAdmin = string.Equals(canonicalRole, AppRoles.SuperAdmin, StringComparison.Ordinal);

            AuthenticatedCompanyDto? companyDto = null;
            IReadOnlyList<TenantDatabaseSummary> tenantDatabases = Array.Empty<TenantDatabaseSummary>();

            if (isSuperAdmin)
            {
                if (currentUser.CompanyId.HasValue || userRecord.CompanyId.HasValue)
                {
                    return Forbidden("SuperAdmin accounts cannot belong to a company.");
                }
            }
            else
            {
                if (!currentUser.CompanyId.HasValue ||
                    userRecord.CompanyId != currentUser.CompanyId.Value)
                {
                    return Forbidden("Authenticated company claim does not match current account membership.");
                }

                if (userRecord.Company is null || !userRecord.Company.isActive)
                {
                    return Forbidden("Company account is inactive.");
                }

                tenantDatabases = await tenantDatabaseResolver.GetActiveTenantDatabasesAsync(
                    userRecord.CompanyId.Value,
                    cancellationToken);

                if (tenantDatabases.Count == 0)
                {
                    return Forbidden("No active tenant database is available for your company.");
                }

                companyDto = new AuthenticatedCompanyDto
                {
                    CompanyId = userRecord.Company.CompanyId,
                    CompanyCode = userRecord.Company.CompanyCode.Trim(),
                    CompanyName = userRecord.Company.CompanyName.Trim()
                };
            }

            int? defaultDatabaseId = tenantDatabases.Count == 1
                ? tenantDatabases[0].CompanyDatabaseId
                : null;

            return Results.Ok(new CurrentUserResponse
            {
                User = new AuthenticatedUserDto
                {
                    Id = userRecord.Id,
                    UserName = userRecord.UserName ?? string.Empty,
                    Email = userRecord.Email ?? string.Empty,
                    PhoneNumber = userRecord.PhoneNumber,
                    FirstName = userRecord.FirstName,
                    MiddleName = userRecord.MiddleName,
                    LastName = userRecord.LastName,
                    Role = canonicalRole,
                    IsActive = userRecord.IsActive
                },
                Company = companyDto,
                DefaultCompanyDatabaseId = defaultDatabaseId,
                RequiresDatabaseSelection = tenantDatabases.Count > 1,
                TenantDatabases = tenantDatabases
            });
        }).RequireAuthorization(AuthPolicies.AnyAuthenticatedUser);

        // 3. Authenticated self-service password change with SecurityStamp rotation
        auth.MapPost("/change-password", async (
            ChangePasswordRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            CancellationToken cancellationToken) =>
        {
            if (!currentUser.IsAuthenticated ||
                string.IsNullOrWhiteSpace(currentUser.UserId) ||
                string.IsNullOrWhiteSpace(currentUser.Role))
            {
                return Results.Unauthorized();
            }

            if (!currentUser.IsSuperAdmin && !currentUser.CompanyId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (currentUser.IsSuperAdmin && currentUser.CompanyId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var errors = ValidateChangePasswordInput(
                request.CurrentPassword,
                request.NewPassword,
                out var currentPassword,
                out var newPassword);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var user = await (currentUser.IsSuperAdmin
                ? userManager.Users.FirstOrDefaultAsync(
                    u => u.Id == currentUser.UserId && u.CompanyId == null,
                    cancellationToken)
                : userManager.Users.FirstOrDefaultAsync(
                    u => u.Id == currentUser.UserId && u.CompanyId == currentUser.CompanyId!.Value,
                    cancellationToken));

            if (user is null)
            {
                return Results.Unauthorized();
            }

            if (!user.IsActive)
            {
                return Forbidden("User account is inactive.");
            }

            if (IsCurrentlyLockedOut(user.LockoutEnabled, user.LockoutEnd, DateTimeOffset.UtcNow))
            {
                return Forbidden("User account is currently locked.");
            }

            if (!currentUser.IsSuperAdmin)
            {
                var isCompanyActive = await masterDb.Companies
                    .AsNoTracking()
                    .AnyAsync(c => c.CompanyId == user.CompanyId && c.isActive, cancellationToken);

                if (!isCompanyActive)
                {
                    return Forbidden("Company account is inactive.");
                }
            }

            try
            {
                await using var transaction = await masterDb.Database.BeginTransactionAsync(cancellationToken);

                var previousStamp = user.SecurityStamp;

                var changeResult = await userManager.ChangePasswordAsync(user, currentPassword!, newPassword!);
                if (!changeResult.Succeeded)
                {
                    await transaction.RollbackAsync(cancellationToken);

                    if (HasConcurrencyFailureError(changeResult))
                    {
                        return Results.Conflict(new
                        {
                            message = "Concurrency conflict: the user account was modified concurrently. Please retry."
                        });
                    }

                    return Results.BadRequest(new
                    {
                        message = "Password change failed.",
                        errors = MapChangePasswordErrors(changeResult)
                    });
                }

                // Ensure SecurityStamp is rotated so existing JWTs are invalidated immediately.
                if (string.IsNullOrWhiteSpace(user.SecurityStamp) ||
                    string.Equals(user.SecurityStamp, previousStamp, StringComparison.Ordinal))
                {
                    var stampResult = await userManager.UpdateSecurityStampAsync(user);
                    if (!stampResult.Succeeded)
                    {
                        await transaction.RollbackAsync(cancellationToken);

                        if (HasConcurrencyFailureError(stampResult))
                        {
                            return Results.Conflict(new
                            {
                                message = "Concurrency conflict: the user account was modified concurrently. Please retry."
                            });
                        }

                        return Results.Json(
                            new { message = "Unable to rotate security stamp after password change." },
                            statusCode: StatusCodes.Status500InternalServerError);
                    }
                }

                await transaction.CommitAsync(cancellationToken);

                return Results.Ok(new
                {
                    message = "Password changed successfully. Please sign in again with your new password."
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DbUpdateConcurrencyException)
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the user account was modified concurrently. Please retry."
                });
            }
            catch (Exception ex) when (IsTransientSqlDeadlock(ex))
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the user account was modified concurrently. Please retry."
                });
            }
        }).RequireAuthorization(AuthPolicies.AnyAuthenticatedUser);

        return app;
    }

    private static Dictionary<string, string> ValidateLoginInput(
        string? rawEmail,
        string? rawPassword,
        out string? email,
        out string? password)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        email = TrimOrNull(rawEmail);
        password = rawPassword;

        if (email is null)
        {
            errors["Email"] = "Email is required.";
        }
        else if (email.Length > 256)
        {
            errors["Email"] = "Email cannot exceed 256 characters.";
        }
        else if (!new EmailAddressAttribute().IsValid(email))
        {
            errors["Email"] = "Email is not a valid email address.";
        }

        // Do not trim password so intentional leading/trailing characters are preserved.
        if (string.IsNullOrWhiteSpace(password))
        {
            errors["Password"] = "Password is required.";
        }
        else if (password.Length > 128)
        {
            errors["Password"] = "Password cannot exceed 128 characters.";
        }

        return errors;
    }

    private static Dictionary<string, string> ValidateChangePasswordInput(
        string? rawCurrentPassword,
        string? rawNewPassword,
        out string? currentPassword,
        out string? newPassword)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        currentPassword = rawCurrentPassword;
        newPassword = rawNewPassword;

        if (string.IsNullOrWhiteSpace(currentPassword))
        {
            errors["CurrentPassword"] = "CurrentPassword is required.";
        }
        else if (currentPassword.Length > 128)
        {
            errors["CurrentPassword"] = "CurrentPassword cannot exceed 128 characters.";
        }

        if (string.IsNullOrWhiteSpace(newPassword))
        {
            errors["NewPassword"] = "NewPassword is required.";
        }
        else if (newPassword.Length > 128)
        {
            errors["NewPassword"] = "NewPassword cannot exceed 128 characters.";
        }
        else if (!string.IsNullOrWhiteSpace(currentPassword) &&
                 string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            errors["NewPassword"] = "NewPassword must be different from CurrentPassword.";
        }

        return errors;
    }

    private static bool HasConcurrencyFailureError(IdentityResult result) =>
        result.Errors.Any(e =>
            string.Equals(e.Code, "ConcurrencyFailure", StringComparison.OrdinalIgnoreCase));

    private static bool IsTransientSqlDeadlock(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 1205 })
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, string[]> MapChangePasswordErrors(IdentityResult result)
    {
        return result.Errors
            .GroupBy(
                e => string.Equals(e.Code, "PasswordMismatch", StringComparison.OrdinalIgnoreCase)
                    ? "CurrentPassword"
                    : "NewPassword",
                StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e =>
                        string.Equals(e.Code, "PasswordMismatch", StringComparison.OrdinalIgnoreCase)
                            ? "Current password is incorrect."
                            : e.Description)
                    .Distinct()
                    .ToArray(),
                StringComparer.Ordinal);
    }

    private static bool TryResolveSingleSupportedRole(
        IEnumerable<string?>? roles,
        out string canonicalRole)
    {
        canonicalRole = string.Empty;

        if (roles is null)
        {
            return false;
        }

        string? singleRawRole = null;
        var count = 0;

        foreach (var role in roles)
        {
            count++;
            if (count > 1)
            {
                return false;
            }

            singleRawRole = role;
        }

        if (count != 1)
        {
            return false;
        }

        var rawRole = singleRawRole?.Trim();
        if (string.IsNullOrEmpty(rawRole))
        {
            return false;
        }

        var matched = AppRoles.All.FirstOrDefault(r =>
            string.Equals(r, rawRole, StringComparison.OrdinalIgnoreCase));

        if (matched is null)
        {
            return false;
        }

        canonicalRole = matched;
        return true;
    }

    private static bool IsCurrentlyLockedOut(
        bool lockoutEnabled,
        DateTimeOffset? lockoutEnd,
        DateTimeOffset utcNow) =>
        lockoutEnabled && lockoutEnd.HasValue && lockoutEnd.Value > utcNow;

    private static IResult UnauthorizedInvalidCredentials() =>
        Results.Json(
            new { message = "Invalid email or password." },
            statusCode: StatusCodes.Status401Unauthorized);

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
