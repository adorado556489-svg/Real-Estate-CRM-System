using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Endpoints;

public static class UserEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;
    // Client-supplied fields for creating a company user.
    // Server-controlled fields (Id, CompanyId, IsActive, LockoutEnabled, CreatedAt, PasswordHash) are excluded.
    public sealed class CreateUserRequest
    {
        public string? FirstName { get; set; }

        public string? MiddleName { get; set; }

        public string? LastName { get; set; }

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Password { get; set; }

        public string? Role { get; set; }
    }

    // Client-editable profile and role fields for updating an existing company user.
    // CompanyId, CreatedAt, IsActive, and Password/PasswordHash are excluded.
    public sealed class UpdateUserRequest
    {
        public string? FirstName { get; set; }

        public string? MiddleName { get; set; }

        public string? LastName { get; set; }

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Role { get; set; }
    }

    // Dedicated status payload for activating or deactivating a user.
    public sealed class UpdateUserStatusRequest
    {
        public bool? IsActive { get; set; }
    }

    // Dedicated payload for an Administrator resetting a company user's password.
    // Password reset tokens are generated and consumed internally and never exposed.
    public sealed class AdminResetPasswordRequest
    {
        public string? NewPassword { get; set; }
    }

    // Safe outward representation of an ApplicationUser.
    // Sensitive Identity fields (PasswordHash, SecurityStamp, ConcurrencyStamp, etc.) are never included.
    public sealed class UserResponse
    {
        public required string Id { get; init; }

        public required int CompanyId { get; init; }

        public required string UserName { get; init; }

        public required string Email { get; init; }

        public string? PhoneNumber { get; init; }

        public required string FirstName { get; init; }

        public string? MiddleName { get; init; }

        public required string LastName { get; init; }

        public string? Role { get; init; }

        public required bool IsActive { get; init; }

        public required bool IsLockedOut { get; init; }

        public DateTimeOffset? LockoutEnd { get; init; }

        public required int AccessFailedCount { get; init; }

        public required DateTime CreatedAt { get; init; }
    }

    // Safe read-only directory projection for company Agents.
    // Sensitive Identity fields (PasswordHash, SecurityStamp, ConcurrencyStamp, lockout metadata, etc.) are never selected or exposed.
    public sealed class AgentDirectoryItemResponse
    {
        public required string Id { get; init; }

        public required string FirstName { get; init; }

        public string? MiddleName { get; init; }

        public required string LastName { get; init; }

        public required string FullName { get; init; }

        public required string Email { get; init; }

        public required bool IsActive { get; init; }
    }

    private sealed class ValidatedCreateUserInput
    {
        public required string FirstName { get; init; }
        public string? MiddleName { get; init; }
        public required string LastName { get; init; }
        public required string Email { get; init; }
        public string? PhoneNumber { get; init; }
        public required string Password { get; init; }
        public required string Role { get; init; }
    }

    private sealed class ValidatedUpdateUserInput
    {
        public required string FirstName { get; init; }
        public string? MiddleName { get; init; }
        public required string LastName { get; init; }
        public required string Email { get; init; }
        public string? PhoneNumber { get; init; }
        public required string Role { get; init; }
    }

    private sealed class UserProjection
    {
        public required string Id { get; init; }
        public required int CompanyId { get; init; }
        public required string UserName { get; init; }
        public required string Email { get; init; }
        public string? PhoneNumber { get; init; }
        public required string FirstName { get; init; }
        public string? MiddleName { get; init; }
        public required string LastName { get; init; }
        public required bool IsActive { get; init; }
        public required bool LockoutEnabled { get; init; }
        public DateTimeOffset? LockoutEnd { get; init; }
        public required int AccessFailedCount { get; init; }
        public required DateTime CreatedAt { get; init; }
    }

    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/companies/{companyId:int}/users")
            .RequireAuthorization(AuthPolicies.AdminOnly)
            .RequireCompanyRouteMatch();

        // 1. Create a user belonging to the specified company
        users.MapPost("/", async (
            int companyId,
            CreateUserRequest request,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateCreateInput(request);
            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var company = await masterDb.Companies
                .AsNoTracking()
                .Select(c => new { c.CompanyId, c.isActive })
                .FirstOrDefaultAsync(c => c.CompanyId == companyId, cancellationToken);

            if (company is null)
            {
                return Results.NotFound(new
                {
                    message = $"Company with ID {companyId} does not exist."
                });
            }

            if (!company.isActive)
            {
                return Results.BadRequest(new
                {
                    message = $"Company with ID {companyId} is inactive and cannot accept new users."
                });
            }

            if (!await roleManager.RoleExistsAsync(input!.Role))
            {
                return Results.BadRequest(new
                {
                    message = $"Role '{input.Role}' does not exist in Identity."
                });
            }

            var existingByEmail = await userManager.FindByEmailAsync(input.Email);
            if (existingByEmail is not null)
            {
                return Results.Conflict(new
                {
                    message = $"A user with Email '{input.Email}' already exists."
                });
            }

            var existingByName = await userManager.FindByNameAsync(input.Email);
            if (existingByName is not null)
            {
                return Results.Conflict(new
                {
                    message = $"A user with UserName '{input.Email}' already exists."
                });
            }

            return await ExecuteIdentityTransactionAsync(
                masterDb,
                IsolationLevel.ReadCommitted,
                allowDeadlockRetry: false,
                async (transaction, ct) =>
                {
                    var user = new ApplicationUser
                    {
                        UserName = input.Email,
                        Email = input.Email,
                        PhoneNumber = input.PhoneNumber,
                        FirstName = input.FirstName,
                        MiddleName = input.MiddleName,
                        LastName = input.LastName,
                        CompanyId = companyId,
                        IsActive = true,
                        LockoutEnabled = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    var createResult = await userManager.CreateAsync(user, input.Password);
                    if (!createResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapUserEmailIdentityFailure(createResult, input.Email, "Validation failed.");
                    }

                    // Guarantee LockoutEnabled = true regardless of IdentityOptions defaults.
                    if (!user.LockoutEnabled)
                    {
                        var lockoutResult = await userManager.SetLockoutEnabledAsync(user, enabled: true);
                        if (!lockoutResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);
                            return MapNonDuplicateIdentityFailure(
                                lockoutResult,
                                "Failed to enable account lockout on user.");
                        }
                    }

                    var roleResult = await userManager.AddToRoleAsync(user, input.Role);
                    if (!roleResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapNonDuplicateIdentityFailure(
                            roleResult,
                            "Failed to assign role to user.");
                    }

                    var response = ToResponse(user, input.Role, DateTimeOffset.UtcNow);
                    await auditRecorder.RecordForMasterUserChangeAsync(
                        companyId,
                        AuditLogRecorder.TryReadPreferredDatabaseId(httpContext),
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.UserCreated,
                            AuditEntityTypes.User,
                            user.Id,
                            BuildUserLabel(user),
                            $"Created user account '{BuildUserLabel(user)}' with role '{input.Role}'.",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["FullName"] = PersonNameFormatter.FormatFullName(user.FirstName, user.MiddleName, user.LastName),
                                ["Email"] = user.Email,
                                ["PhoneNumber"] = user.PhoneNumber,
                                ["Role"] = input.Role,
                                ["IsActive"] = user.IsActive,
                            }),
                        ct);

                    await transaction.CommitAsync(ct);

                    return Results.Created($"/companies/{companyId}/users/{user.Id}", response);
                },
                cancellationToken);
        });

        // 2. List users belonging to the specified company (optional filters: ?role=Agent&isActive=true)
        users.MapGet("/", async (
            int companyId,
            string? role,
            bool? isActive,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            string? matchedRole = null;
            if (!string.IsNullOrWhiteSpace(role))
            {
                matchedRole = MatchRole(role);
                if (matchedRole is null)
                {
                    return Results.BadRequest(new
                    {
                        message = "Validation failed.",
                        errors = new Dictionary<string, string>
                        {
                            ["role"] = $"Role filter must be one of: {string.Join(", ", AppRoles.All)}."
                        }
                    });
                }
            }

            var companyExists = await masterDb.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == companyId, cancellationToken);

            if (!companyExists)
            {
                return Results.NotFound(new
                {
                    message = $"Company with ID {companyId} does not exist."
                });
            }

            var usersQuery = masterDb.Users
                .AsNoTracking()
                .Where(u => u.CompanyId == companyId);

            if (isActive.HasValue)
            {
                usersQuery = usersQuery.Where(u => u.IsActive == isActive.Value);
            }

            if (matchedRole is not null)
            {
                var normalizedRole = matchedRole.ToUpperInvariant();
                usersQuery = usersQuery.Where(u =>
                    masterDb.UserRoles.Any(ur =>
                        ur.UserId == u.Id &&
                        masterDb.Roles.Any(r =>
                            r.Id == ur.RoleId &&
                            (r.NormalizedName == normalizedRole || r.Name == matchedRole))));
            }

            var projectedUsers = await usersQuery
                .OrderBy(u => u.LastName)
                .ThenBy(u => u.FirstName)
                .ThenBy(u => u.MiddleName)
                .ThenBy(u => u.Id)
                .Select(u => new UserProjection
                {
                    Id = u.Id,
                    CompanyId = u.CompanyId,
                    UserName = u.UserName ?? string.Empty,
                    Email = u.Email ?? string.Empty,
                    PhoneNumber = u.PhoneNumber,
                    FirstName = u.FirstName,
                    MiddleName = u.MiddleName,
                    LastName = u.LastName,
                    IsActive = u.IsActive,
                    LockoutEnabled = u.LockoutEnabled,
                    LockoutEnd = u.LockoutEnd,
                    AccessFailedCount = u.AccessFailedCount,
                    CreatedAt = u.CreatedAt
                })
                .ToListAsync(cancellationToken);

            if (projectedUsers.Count == 0)
            {
                return Results.Ok(Array.Empty<UserResponse>());
            }

            var userIds = projectedUsers.Select(u => u.Id).ToList();
            var userRoles = await (
                from ur in masterDb.UserRoles.AsNoTracking()
                join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId)
                select new { ur.UserId, r.Name }
            ).ToListAsync(cancellationToken);

            var roleByUserId = userRoles
                .GroupBy(x => x.UserId, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => ResolveSingleSupportedRoleOrNull(g.Select(x => x.Name).ToList()),
                    StringComparer.Ordinal);

            var utcNow = DateTimeOffset.UtcNow;
            var response = projectedUsers
                .Select(u => ToResponse(u, roleByUserId.GetValueOrDefault(u.Id), utcNow))
                .ToList();

            return Results.Ok(response);
        });

        // 3. Retrieve a single user belonging to the specified company
        users.MapGet("/{userId}", async (
            int companyId,
            string userId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedUserId = TrimOrNull(userId);
            if (trimmedUserId is null || trimmedUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "userId must be a non-empty string up to 450 characters."
                });
            }

            var projectedUser = await masterDb.Users
                .AsNoTracking()
                .Where(u => u.Id == trimmedUserId && u.CompanyId == companyId)
                .Select(u => new UserProjection
                {
                    Id = u.Id,
                    CompanyId = u.CompanyId,
                    UserName = u.UserName ?? string.Empty,
                    Email = u.Email ?? string.Empty,
                    PhoneNumber = u.PhoneNumber,
                    FirstName = u.FirstName,
                    MiddleName = u.MiddleName,
                    LastName = u.LastName,
                    IsActive = u.IsActive,
                    LockoutEnabled = u.LockoutEnabled,
                    LockoutEnd = u.LockoutEnd,
                    AccessFailedCount = u.AccessFailedCount,
                    CreatedAt = u.CreatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (projectedUser is null)
            {
                return Results.NotFound(new
                {
                    message = $"User with ID '{trimmedUserId}' does not exist in Company {companyId}."
                });
            }

            var assignedRole = await GetSingleSupportedRoleNameAsync(masterDb, projectedUser.Id, cancellationToken);
            return Results.Ok(ToResponse(projectedUser, assignedRole, DateTimeOffset.UtcNow));
        });

        // 4. Update profile details and role of a user belonging to the specified company
        users.MapPut("/{userId}", async (
            int companyId,
            string userId,
            UpdateUserRequest request,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedUserId = TrimOrNull(userId);
            if (trimmedUserId is null || trimmedUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "userId must be a non-empty string up to 450 characters."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateUpdateInput(request);
            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            // Prevent an Admin from demoting their own account out of the Admin role.
            if (string.Equals(trimmedUserId, currentUser.UserId, StringComparison.Ordinal) &&
                !string.Equals(input!.Role, AppRoles.Admin, StringComparison.Ordinal))
            {
                return Forbidden("Administrators cannot demote their own account from the 'Admin' role.");
            }

            if (!await roleManager.RoleExistsAsync(input!.Role))
            {
                return Results.BadRequest(new
                {
                    message = $"Role '{input.Role}' does not exist in Identity."
                });
            }

            return await ExecuteIdentityTransactionAsync(
                masterDb,
                IsolationLevel.Serializable,
                allowDeadlockRetry: true,
                async (transaction, ct) =>
                {
                    var user = await userManager.Users
                        .FirstOrDefaultAsync(u => u.Id == trimmedUserId && u.CompanyId == companyId, ct);

                    if (user is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"User with ID '{trimmedUserId}' does not exist in Company {companyId}."
                        });
                    }

                    var existingByEmail = await userManager.FindByEmailAsync(input.Email);
                    if (existingByEmail is not null && !string.Equals(existingByEmail.Id, user.Id, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"A user with Email '{input.Email}' already exists."
                        });
                    }

                    var existingByName = await userManager.FindByNameAsync(input.Email);
                    if (existingByName is not null && !string.Equals(existingByName.Id, user.Id, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"A user with UserName '{input.Email}' already exists."
                        });
                    }

                    var currentRoles = await userManager.GetRolesAsync(user);
                    var currentlyIsAdmin = currentRoles.Any(r =>
                        string.Equals(r, AppRoles.Admin, StringComparison.OrdinalIgnoreCase));
                    var targetRemainsAdmin = string.Equals(input.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);

                    // Prevent demoting the last active Admin in the company under concurrent requests.
                    if (user.IsActive && currentlyIsAdmin && !targetRemainsAdmin)
                    {
                        var hasOtherActiveAdmin = await HasAnotherActiveAdminAsync(masterDb, companyId, user.Id, ct);
                        if (!hasOtherActiveAdmin)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = "Cannot remove the 'Admin' role because the company must retain at least one active Administrator."
                            });
                        }
                    }

                    var oldRole = ResolveSingleSupportedRoleOrNull(currentRoles) ?? string.Empty;
                    var oldSnapshot = new Dictionary<string, object?>
                    {
                        ["FirstName"] = user.FirstName,
                        ["MiddleName"] = user.MiddleName,
                        ["LastName"] = user.LastName,
                        ["Email"] = user.Email,
                        ["PhoneNumber"] = user.PhoneNumber,
                        ["Role"] = oldRole,
                    };

                    // Update email and synchronized username via UserManager without touching PasswordHash, CompanyId, or CreatedAt.
                    if (!string.Equals(user.Email, input.Email, StringComparison.Ordinal))
                    {
                        var setEmailResult = await userManager.SetEmailAsync(user, input.Email);
                        if (!setEmailResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);
                            return MapUserEmailIdentityFailure(setEmailResult, input.Email, "Validation failed.");
                        }
                    }

                    if (!string.Equals(user.UserName, input.Email, StringComparison.Ordinal))
                    {
                        var setUserNameResult = await userManager.SetUserNameAsync(user, input.Email);
                        if (!setUserNameResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);

                            if (HasConcurrencyFailureError(setUserNameResult))
                            {
                                return ConcurrencyConflict();
                            }

                            if (HasDuplicateUserOrEmailError(setUserNameResult))
                            {
                                return Results.Conflict(new
                                {
                                    message = $"A user with UserName '{input.Email}' already exists."
                                });
                            }

                            return Results.BadRequest(new
                            {
                                message = "Validation failed.",
                                errors = MapIdentityErrors(setUserNameResult)
                            });
                        }
                    }

                    user.FirstName = input.FirstName;
                    user.MiddleName = input.MiddleName;
                    user.LastName = input.LastName;
                    user.PhoneNumber = input.PhoneNumber;

                    var updateResult = await userManager.UpdateAsync(user);
                    if (!updateResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapUserEmailIdentityFailure(updateResult, input.Email, "Validation failed.");
                    }

                    var rolesToRemove = currentRoles
                        .Where(r => !string.Equals(r, input.Role, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var roleChanged = false;

                    if (rolesToRemove.Count > 0)
                    {
                        var removeResult = await userManager.RemoveFromRolesAsync(user, rolesToRemove);
                        if (!removeResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);
                            return MapNonDuplicateIdentityFailure(removeResult, "Failed to update user role.");
                        }

                        roleChanged = true;
                    }

                    if (!currentRoles.Any(r => string.Equals(r, input.Role, StringComparison.OrdinalIgnoreCase)))
                    {
                        var addRoleResult = await userManager.AddToRoleAsync(user, input.Role);
                        if (!addRoleResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);
                            return MapNonDuplicateIdentityFailure(addRoleResult, "Failed to assign role to user.");
                        }

                        roleChanged = true;
                    }

                    // Rotate SecurityStamp whenever role membership changes so existing JWTs are invalidated immediately.
                    if (roleChanged)
                    {
                        var stampResult = await userManager.UpdateSecurityStampAsync(user);
                        if (!stampResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);

                            if (HasConcurrencyFailureError(stampResult))
                            {
                                return ConcurrencyConflict();
                            }

                            return Results.Json(
                                new { message = "Unable to rotate security stamp after role update." },
                                statusCode: StatusCodes.Status500InternalServerError);
                        }
                    }

                    var response = ToResponse(user, input.Role, DateTimeOffset.UtcNow);
                    await auditRecorder.RecordForMasterUserChangeAsync(
                        companyId,
                        AuditLogRecorder.TryReadPreferredDatabaseId(httpContext),
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.UserUpdated,
                            AuditEntityTypes.User,
                            user.Id,
                            BuildUserLabel(user),
                            $"Updated user account '{BuildUserLabel(user)}'.",
                            OldValues: oldSnapshot,
                            NewValues: new Dictionary<string, object?>
                            {
                                ["FirstName"] = user.FirstName,
                                ["MiddleName"] = user.MiddleName,
                                ["LastName"] = user.LastName,
                                ["Email"] = user.Email,
                                ["PhoneNumber"] = user.PhoneNumber,
                                ["Role"] = input.Role,
                            }),
                        ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                cancellationToken);
        });

        // 5. Activate or deactivate a user (soft status change only; users are never permanently deleted)
        users.MapPatch("/{userId}/status", async (
            int companyId,
            string userId,
            UpdateUserStatusRequest request,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedUserId = TrimOrNull(userId);
            if (trimmedUserId is null || trimmedUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "userId must be a non-empty string up to 450 characters."
                });
            }

            if (request is null || !request.IsActive.HasValue)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["IsActive"] = "IsActive is required."
                    }
                });
            }

            // Prevent an Admin from deactivating their own account.
            if (!request.IsActive.Value &&
                string.Equals(trimmedUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Administrators cannot deactivate their own account.");
            }

            return await ExecuteIdentityTransactionAsync(
                masterDb,
                IsolationLevel.Serializable,
                allowDeadlockRetry: true,
                async (transaction, ct) =>
                {
                    var user = await userManager.Users
                        .FirstOrDefaultAsync(u => u.Id == trimmedUserId && u.CompanyId == companyId, ct);

                    if (user is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"User with ID '{trimmedUserId}' does not exist in Company {companyId}."
                        });
                    }

                    var assignedRoles = await userManager.GetRolesAsync(user);
                    var assignedRole = ResolveSingleSupportedRoleOrNull(assignedRoles);

                    if (user.IsActive == request.IsActive.Value)
                    {
                        var noOpResponse = ToResponse(user, assignedRole, DateTimeOffset.UtcNow);
                        await transaction.RollbackAsync(ct);
                        return Results.Ok(noOpResponse);
                    }

                    var targetIsAdmin = assignedRoles.Any(r =>
                        string.Equals(r, AppRoles.Admin, StringComparison.OrdinalIgnoreCase));

                    // Prevent deactivating the last active Admin in the company under concurrent requests.
                    if (!request.IsActive.Value && user.IsActive && targetIsAdmin)
                    {
                        var hasOtherActiveAdmin = await HasAnotherActiveAdminAsync(masterDb, companyId, user.Id, ct);
                        if (!hasOtherActiveAdmin)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = "Cannot deactivate user because the company must retain at least one active Administrator."
                            });
                        }
                    }

                    user.IsActive = request.IsActive.Value;
                    var updateResult = await userManager.UpdateAsync(user);
                    if (!updateResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapNonDuplicateIdentityFailure(updateResult, "Failed to update user status.");
                    }

                    if (!user.IsActive)
                    {
                        var stampResult = await userManager.UpdateSecurityStampAsync(user);
                        if (!stampResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);

                            if (HasConcurrencyFailureError(stampResult))
                            {
                                return ConcurrencyConflict();
                            }

                            return Results.Json(
                                new { message = "Unable to rotate security stamp after user deactivation." },
                                statusCode: StatusCodes.Status500InternalServerError);
                        }
                    }

                    var response = ToResponse(user, assignedRole, DateTimeOffset.UtcNow);
                    await auditRecorder.RecordForMasterUserChangeAsync(
                        companyId,
                        AuditLogRecorder.TryReadPreferredDatabaseId(httpContext),
                        currentUser,
                        new AuditLogEntry(
                            user.IsActive ? AuditActions.UserActivated : AuditActions.UserDeactivated,
                            AuditEntityTypes.User,
                            user.Id,
                            BuildUserLabel(user),
                            $"{(user.IsActive ? "Activated" : "Deactivated")} user account '{BuildUserLabel(user)}'.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = !user.IsActive },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = user.IsActive }),
                        ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                cancellationToken);
        });

        // 6. Administrative password reset (reset token is generated and consumed internally; rotates SecurityStamp)
        users.MapPost("/{userId}/reset-password", async (
            int companyId,
            string userId,
            AdminResetPasswordRequest request,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedUserId = TrimOrNull(userId);
            if (trimmedUserId is null || trimmedUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "userId must be a non-empty string up to 450 characters."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            // Preserve intentional leading/trailing characters in password.
            var newPassword = request.NewPassword;
            if (string.IsNullOrWhiteSpace(newPassword))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["NewPassword"] = "NewPassword is required."
                    }
                });
            }

            if (newPassword.Length > 128)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["NewPassword"] = "NewPassword cannot exceed 128 characters."
                    }
                });
            }

            return await ExecuteIdentityTransactionAsync(
                masterDb,
                IsolationLevel.ReadCommitted,
                allowDeadlockRetry: false,
                async (transaction, ct) =>
                {
                    var user = await userManager.Users
                        .FirstOrDefaultAsync(u => u.Id == trimmedUserId && u.CompanyId == companyId, ct);

                    if (user is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"User with ID '{trimmedUserId}' does not exist in Company {companyId}."
                        });
                    }

                    var previousStamp = user.SecurityStamp;

                    // Generate and immediately consume the reset token in memory; never log or return the token.
                    var internalResetToken = await userManager.GeneratePasswordResetTokenAsync(user);
                    var resetResult = await userManager.ResetPasswordAsync(user, internalResetToken, newPassword);
                    if (!resetResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapNonDuplicateIdentityFailure(
                            resetResult,
                            "Password reset failed.",
                            MapResetPasswordErrors);
                    }

                    // Explicitly ensure SecurityStamp rotation so all existing JWTs for this user are invalidated.
                    if (string.IsNullOrWhiteSpace(user.SecurityStamp) ||
                        string.Equals(user.SecurityStamp, previousStamp, StringComparison.Ordinal))
                    {
                        var stampResult = await userManager.UpdateSecurityStampAsync(user);
                        if (!stampResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);

                            if (HasConcurrencyFailureError(stampResult))
                            {
                                return ConcurrencyConflict();
                            }

                            return Results.Json(
                                new { message = "Unable to rotate security stamp after password reset." },
                                statusCode: StatusCodes.Status500InternalServerError);
                        }
                    }

                    await auditRecorder.RecordForMasterUserChangeAsync(
                        companyId,
                        AuditLogRecorder.TryReadPreferredDatabaseId(httpContext),
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.UserPasswordReset,
                            AuditEntityTypes.User,
                            user.Id,
                            BuildUserLabel(user),
                            $"Reset password for user '{BuildUserLabel(user)}'."),
                        ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(new
                    {
                        message = "User password has been reset successfully."
                    });
                },
                cancellationToken);
        });

        // 7. Administrative unlock (clears LockoutEnd and resets AccessFailedCount)
        users.MapPatch("/{userId}/unlock", async (
            int companyId,
            string userId,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyAdminCompanyAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedUserId = TrimOrNull(userId);
            if (trimmedUserId is null || trimmedUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "userId must be a non-empty string up to 450 characters."
                });
            }

            return await ExecuteIdentityTransactionAsync(
                masterDb,
                IsolationLevel.ReadCommitted,
                allowDeadlockRetry: false,
                async (transaction, ct) =>
                {
                    var user = await userManager.Users
                        .FirstOrDefaultAsync(u => u.Id == trimmedUserId && u.CompanyId == companyId, ct);

                    if (user is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"User with ID '{trimmedUserId}' does not exist in Company {companyId}."
                        });
                    }

                    bool wasLockedOut = EvaluateLockout(user.LockoutEnabled, user.LockoutEnd, DateTimeOffset.UtcNow).IsLockedOut;

                    if (!user.LockoutEnabled)
                    {
                        var enableLockoutResult = await userManager.SetLockoutEnabledAsync(user, enabled: true);
                        if (!enableLockoutResult.Succeeded)
                        {
                            await transaction.RollbackAsync(ct);
                            return MapNonDuplicateIdentityFailure(
                                enableLockoutResult,
                                "Failed to verify lockout configuration on user.");
                        }
                    }

                    var clearEndResult = await userManager.SetLockoutEndDateAsync(user, lockoutEnd: null);
                    if (!clearEndResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapNonDuplicateIdentityFailure(
                            clearEndResult,
                            "Failed to clear user lockout end timestamp.");
                    }

                    var resetCountResult = await userManager.ResetAccessFailedCountAsync(user);
                    if (!resetCountResult.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        return MapNonDuplicateIdentityFailure(
                            resetCountResult,
                            "Failed to reset user failed sign-in count.");
                    }

                    var assignedRole = await GetSingleSupportedRoleNameAsync(masterDb, user.Id, ct);
                    var response = ToResponse(user, assignedRole, DateTimeOffset.UtcNow);
                    await auditRecorder.RecordForMasterUserChangeAsync(
                        companyId,
                        AuditLogRecorder.TryReadPreferredDatabaseId(httpContext),
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.UserUnlocked,
                            AuditEntityTypes.User,
                            user.Id,
                            BuildUserLabel(user),
                            $"Unlocked user account '{BuildUserLabel(user)}'.",
                            OldValues: new Dictionary<string, object?> { ["IsLockedOut"] = wasLockedOut },
                            NewValues: new Dictionary<string, object?> { ["IsLockedOut"] = false }),
                        ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                cancellationToken);
        });

        var agents = app.MapGroup("/companies/{companyId:int}/agents")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // Read-only company Agent directory (Admin and Agent).
        // Agents always receive active, unlocked Agents only; Admins may pass includeInactive=true for historical views.
        agents.MapGet("/", async (
            int companyId,
            bool? includeInactive,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            CancellationToken cancellationToken) =>
        {
            var authCheck = VerifyCompanyMemberAccess(currentUser, companyId);
            if (authCheck is not null)
            {
                return authCheck;
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > 256)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["search"] = "search cannot exceed 256 characters."
                    }
                });
            }

            var companyExists = await masterDb.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == companyId, cancellationToken);

            if (!companyExists)
            {
                return Results.NotFound(new
                {
                    message = $"Company with ID {companyId} does not exist."
                });
            }

            // Only Administrators can opt into seeing inactive Agents; Agents always receive active Agents only.
            var effectiveIncludeInactive = currentUser.IsAdmin && (includeInactive == true);
            var utcNow = DateTimeOffset.UtcNow;
            var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();
            var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();

            var agentsQuery = masterDb.Users
                .AsNoTracking()
                .Where(u => u.CompanyId == companyId)
                .Where(u => !u.LockoutEnabled || !u.LockoutEnd.HasValue || u.LockoutEnd.Value <= utcNow)
                .Where(u =>
                    masterDb.UserRoles.Any(ur =>
                        ur.UserId == u.Id &&
                        masterDb.Roles.Any(r =>
                            r.Id == ur.RoleId &&
                            (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent))) &&
                    !masterDb.UserRoles.Any(ur =>
                        ur.UserId == u.Id &&
                        masterDb.Roles.Any(r =>
                            r.Id == ur.RoleId &&
                            (r.NormalizedName == normalizedAdminRole || r.Name == AppRoles.Admin))));

            if (!effectiveIncludeInactive)
            {
                agentsQuery = agentsQuery.Where(u => u.IsActive);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{EscapeLikePattern(trimmedSearch)}%";
                agentsQuery = agentsQuery.Where(u =>
                    EF.Functions.Like(u.FirstName, pattern, "\\") ||
                    (u.MiddleName != null && EF.Functions.Like(u.MiddleName, pattern, "\\")) ||
                    EF.Functions.Like(u.LastName, pattern, "\\") ||
                    EF.Functions.Like(u.FirstName + " " + u.LastName, pattern, "\\") ||
                    (u.MiddleName != null && EF.Functions.Like(u.FirstName + " " + u.MiddleName + " " + u.LastName, pattern, "\\")) ||
                    EF.Functions.Like(u.LastName + ", " + u.FirstName, pattern, "\\") ||
                    (u.MiddleName != null && EF.Functions.Like(u.LastName + ", " + u.FirstName + " " + u.MiddleName, pattern, "\\")) ||
                    (u.Email != null && EF.Functions.Like(u.Email, pattern, "\\")));
            }

            var projectedAgents = await agentsQuery
                .OrderBy(u => u.LastName)
                .ThenBy(u => u.FirstName)
                .ThenBy(u => u.MiddleName)
                .ThenBy(u => u.Id)
                .Select(u => new
                {
                    u.Id,
                    u.FirstName,
                    u.MiddleName,
                    u.LastName,
                    u.Email,
                    u.IsActive
                })
                .ToListAsync(cancellationToken);

            var response = projectedAgents
                .Select(u => new AgentDirectoryItemResponse
                {
                    Id = u.Id,
                    FirstName = u.FirstName,
                    MiddleName = u.MiddleName,
                    LastName = u.LastName,
                    FullName = RealEstate.domain.PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName),
                    Email = u.Email ?? string.Empty,
                    IsActive = u.IsActive
                })
                .ToList();

            return Results.Ok(response);
        });

        return app;
    }

    private static IResult? VerifyAdminCompanyAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue)
        {
            return Results.Unauthorized();
        }

        if (!currentUser.IsAdmin || currentUser.CompanyId.Value != routeCompanyId)
        {
            return Forbidden("Forbidden: Administrator access for the target company is required.");
        }

        return null;
    }

    private static IResult? VerifyCompanyMemberAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue)
        {
            return Results.Unauthorized();
        }

        if ((!currentUser.IsAdmin && !currentUser.IsAgent) ||
            currentUser.CompanyId.Value != routeCompanyId)
        {
            return Forbidden("Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return null;
    }

    internal static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static (ValidatedCreateUserInput? Input, Dictionary<string, string> Errors) ValidateCreateInput(
        CreateUserRequest request)
    {
        var errors = ValidateProfileAndRoleFields(
            request.FirstName,
            request.MiddleName,
            request.LastName,
            request.Email,
            request.PhoneNumber,
            request.Role,
            out var firstName,
            out var middleName,
            out var lastName,
            out var email,
            out var phoneNumber,
            out var matchedRole);

        // Do not trim Password so intentional leading/trailing characters are preserved.
        var password = request.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            errors["Password"] = "Password is required.";
        }
        else if (password.Length > 128)
        {
            errors["Password"] = "Password cannot exceed 128 characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedCreateUserInput
        {
            FirstName = firstName,
            MiddleName = middleName,
            LastName = lastName,
            Email = email!,
            PhoneNumber = phoneNumber,
            Password = password!,
            Role = matchedRole!
        }, errors);
    }

    private static (ValidatedUpdateUserInput? Input, Dictionary<string, string> Errors) ValidateUpdateInput(
        UpdateUserRequest request)
    {
        var errors = ValidateProfileAndRoleFields(
            request.FirstName,
            request.MiddleName,
            request.LastName,
            request.Email,
            request.PhoneNumber,
            request.Role,
            out var firstName,
            out var middleName,
            out var lastName,
            out var email,
            out var phoneNumber,
            out var matchedRole);

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedUpdateUserInput
        {
            FirstName = firstName,
            MiddleName = middleName,
            LastName = lastName,
            Email = email!,
            PhoneNumber = phoneNumber,
            Role = matchedRole!
        }, errors);
    }

    private static Dictionary<string, string> ValidateProfileAndRoleFields(
        string? rawFirstName,
        string? rawMiddleName,
        string? rawLastName,
        string? rawEmail,
        string? rawPhoneNumber,
        string? rawRole,
        out string firstName,
        out string? middleName,
        out string lastName,
        out string? email,
        out string? phoneNumber,
        out string? matchedRole)
    {
        var errors = new Dictionary<string, string>();

        firstName = rawFirstName?.Trim() ?? string.Empty;
        middleName = TrimOrNull(rawMiddleName);
        lastName = rawLastName?.Trim() ?? string.Empty;
        email = TrimOrNull(rawEmail);
        phoneNumber = TrimOrNull(rawPhoneNumber);
        matchedRole = MatchRole(rawRole);

        if (firstName.Length == 0)
        {
            errors["FirstName"] = "FirstName is required.";
        }
        else if (firstName.Length > 100)
        {
            errors["FirstName"] = "FirstName cannot exceed 100 characters.";
        }

        if (middleName is not null && middleName.Length > 100)
        {
            errors["MiddleName"] = "MiddleName cannot exceed 100 characters.";
        }

        if (lastName.Length == 0)
        {
            errors["LastName"] = "LastName is required.";
        }
        else if (lastName.Length > 100)
        {
            errors["LastName"] = "LastName cannot exceed 100 characters.";
        }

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

        if (phoneNumber is not null && phoneNumber.Length > 30)
        {
            errors["PhoneNumber"] = "PhoneNumber cannot exceed 30 characters.";
        }

        if (matchedRole is null)
        {
            errors["Role"] = $"Role must be one of: {string.Join(", ", AppRoles.All)}.";
        }

        return errors;
    }

    private static async Task<string?> GetSingleSupportedRoleNameAsync(
        MasterCRMdbContext masterDb,
        string userId,
        CancellationToken cancellationToken)
    {
        var roleNames = await (
            from ur in masterDb.UserRoles.AsNoTracking()
            join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId
            select r.Name
        ).ToListAsync(cancellationToken);

        return ResolveSingleSupportedRoleOrNull(roleNames);
    }

    private static string? ResolveSingleSupportedRoleOrNull(IEnumerable<string?>? roleNames)
    {
        if (roleNames is null)
        {
            return null;
        }

        string? singleRole = null;
        var count = 0;

        foreach (var roleName in roleNames)
        {
            count++;
            if (count > 1)
            {
                return null;
            }

            singleRole = roleName;
        }

        return count == 1 ? MatchRole(singleRole) : null;
    }

    private static string? MatchRole(string? rawRole)
    {
        var trimmed = rawRole?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return AppRoles.All.FirstOrDefault(r =>
            string.Equals(r, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<bool> HasAnotherActiveAdminAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string excludedUserId,
        CancellationToken cancellationToken)
    {
        var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();

        return await masterDb.Users
            .AsNoTracking()
            .AnyAsync(
                u => u.CompanyId == companyId
                  && u.IsActive
                  && u.Id != excludedUserId
                  && masterDb.UserRoles.Any(ur =>
                      ur.UserId == u.Id &&
                      masterDb.Roles.Any(r =>
                          r.Id == ur.RoleId &&
                          (r.NormalizedName == normalizedAdminRole || r.Name == AppRoles.Admin))),
                cancellationToken);
    }

    private static async Task<IResult> ExecuteIdentityTransactionAsync(
        MasterCRMdbContext masterDb,
        IsolationLevel isolationLevel,
        bool allowDeadlockRetry,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        CancellationToken cancellationToken)
    {
        var maxAttempts = allowDeadlockRetry ? MaxSerializableRetries : 1;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await using var transaction = await masterDb.Database.BeginTransactionAsync(
                    isolationLevel,
                    cancellationToken);

                return await operation(transaction, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransientSqlDeadlock(ex))
            {
                masterDb.ChangeTracker.Clear();

                if (!allowDeadlockRetry || attempt == maxAttempts)
                {
                    return ConcurrencyConflict(
                        "Concurrency conflict: another concurrent update modified a company user or role assignment. Please retry.");
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                masterDb.ChangeTracker.Clear();
                return ConcurrencyConflict();
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                masterDb.ChangeTracker.Clear();
                return ConcurrencyConflict(
                    "Unable to save the user update due to a database constraint conflict.");
            }
        }

        return ConcurrencyConflict();
    }

    private static bool IsTransientSqlDeadlock(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: SqlDeadlockErrorNumber })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

    private static bool HasConcurrencyFailureError(IdentityResult result) =>
        result.Errors.Any(e =>
            string.Equals(e.Code, "ConcurrencyFailure", StringComparison.OrdinalIgnoreCase));

    private static IResult ConcurrencyConflict(string? message = null) =>
        Results.Conflict(new
        {
            message = message ?? "Concurrency conflict: the user account or role membership was modified concurrently. Please retry."
        });

    private static IResult MapNonDuplicateIdentityFailure(
        IdentityResult result,
        string defaultErrorMessage,
        Func<IdentityResult, Dictionary<string, string[]>>? mapErrors = null)
    {
        if (HasConcurrencyFailureError(result))
        {
            return ConcurrencyConflict();
        }

        return Results.BadRequest(new
        {
            message = defaultErrorMessage,
            errors = (mapErrors ?? MapIdentityErrors)(result)
        });
    }

    private static IResult MapUserEmailIdentityFailure(
        IdentityResult result,
        string email,
        string defaultErrorMessage)
    {
        if (HasConcurrencyFailureError(result))
        {
            return ConcurrencyConflict();
        }

        if (HasDuplicateUserOrEmailError(result))
        {
            return Results.Conflict(new
            {
                message = $"A user with Email '{email}' already exists."
            });
        }

        return Results.BadRequest(new
        {
            message = defaultErrorMessage,
            errors = MapIdentityErrors(result)
        });
    }

    private static bool HasDuplicateUserOrEmailError(IdentityResult result) =>
        result.Errors.Any(e =>
            string.Equals(e.Code, "DuplicateEmail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.Code, "DuplicateUserName", StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string[]> MapIdentityErrors(IdentityResult result)
    {
        return result.Errors
            .GroupBy(e => CategorizeIdentityErrorCode(e.Code), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.Description).Distinct().ToArray(),
                StringComparer.Ordinal);
    }

    private static Dictionary<string, string[]> MapResetPasswordErrors(IdentityResult result)
    {
        return result.Errors
            .Where(e => !string.Equals(e.Code, "InvalidToken", StringComparison.OrdinalIgnoreCase))
            .GroupBy(_ => "NewPassword", StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.Description).Distinct().ToArray(),
                StringComparer.Ordinal);
    }

    private static string CategorizeIdentityErrorCode(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return "Identity";
        }

        if (code.Contains("Password", StringComparison.OrdinalIgnoreCase))
        {
            return "Password";
        }

        if (code.Contains("Email", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("UserName", StringComparison.OrdinalIgnoreCase))
        {
            return "Email";
        }

        if (code.Contains("Role", StringComparison.OrdinalIgnoreCase))
        {
            return "Role";
        }

        return code;
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static (bool IsLockedOut, DateTimeOffset? ActiveLockoutEnd) EvaluateLockout(
        bool lockoutEnabled,
        DateTimeOffset? lockoutEnd,
        DateTimeOffset utcNow)
    {
        if (lockoutEnabled && lockoutEnd.HasValue && lockoutEnd.Value > utcNow)
        {
            return (true, lockoutEnd.Value.ToUniversalTime());
        }

        return (false, null);
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static UserResponse ToResponse(
        ApplicationUser user,
        string? role,
        DateTimeOffset utcNow)
    {
        var (isLockedOut, activeLockoutEnd) = EvaluateLockout(
            user.LockoutEnabled,
            user.LockoutEnd,
            utcNow);

        return new UserResponse
        {
            Id = user.Id,
            CompanyId = user.CompanyId,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            FirstName = user.FirstName,
            MiddleName = user.MiddleName,
            LastName = user.LastName,
            Role = role,
            IsActive = user.IsActive,
            IsLockedOut = isLockedOut,
            LockoutEnd = activeLockoutEnd,
            AccessFailedCount = user.AccessFailedCount,
            CreatedAt = SpecifyUtc(user.CreatedAt)
        };
    }

    private static UserResponse ToResponse(
        UserProjection user,
        string? role,
        DateTimeOffset utcNow)
    {
        var (isLockedOut, activeLockoutEnd) = EvaluateLockout(
            user.LockoutEnabled,
            user.LockoutEnd,
            utcNow);

        return new UserResponse
        {
            Id = user.Id,
            CompanyId = user.CompanyId,
            UserName = user.UserName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            FirstName = user.FirstName,
            MiddleName = user.MiddleName,
            LastName = user.LastName,
            Role = role,
            IsActive = user.IsActive,
            IsLockedOut = isLockedOut,
            LockoutEnd = activeLockoutEnd,
            AccessFailedCount = user.AccessFailedCount,
            CreatedAt = SpecifyUtc(user.CreatedAt)
        };
    }

    private static string BuildUserLabel(ApplicationUser user)
    {
        var fullName = PersonNameFormatter.FormatFullName(user.FirstName, user.MiddleName, user.LastName);
        if (!string.IsNullOrWhiteSpace(fullName) && !string.IsNullOrWhiteSpace(user.Email))
        {
            return $"{fullName} ({user.Email})";
        }

        return !string.IsNullOrWhiteSpace(fullName)
            ? fullName
            : (user.Email ?? user.Id);
    }
}
