using System.Data;
using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Endpoints;

/// <summary>
/// Platform-level SuperAdmin endpoints operating exclusively on safe MasterCRM metadata.
/// Strictly protected by <see cref="AuthPolicies.SuperAdminOnly"/> and never exposes secrets
/// such as database credentials, CredentialKey values, connection strings, password hashes,
/// or security stamps.
/// </summary>
public static class PlatformEndpoints
{
    public const int RecentAuditEventsLimit = 20;

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var platform = app.MapGroup("/platform")
            .WithTags("Platform Administration")
            .RequireAuthorization(AuthPolicies.SuperAdminOnly);

        platform.MapGet("/companies", async (
            string? status,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (!PlatformCompanyRules.TryNormalizeStatusFilter(status, out var isActiveFilter, out var statusError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["status"] = statusError!
                    }
                });
            }

            string? trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            if (trimmedSearch is not null && trimmedSearch.Length > PlatformCompanyRules.MaxSearchLength)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["search"] = $"search cannot exceed {PlatformCompanyRules.MaxSearchLength} characters."
                    }
                });
            }

            var response = await GetCompaniesSummaryAsync(
                masterDb,
                configuration,
                isActiveFilter,
                trimmedSearch,
                cancellationToken);
            return Results.Ok(response);
        });

        platform.MapGet("/companies/{companyId:int}", async (
            int companyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            var detail = await GetCompanyDetailAsync(masterDb, configuration, companyId, cancellationToken);
            return detail is null
                ? Results.NotFound(new { message = $"Company with ID {companyId} does not exist." })
                : Results.Ok(detail);
        });

        platform.MapPost("/companies", async (
            RegisterCompanyRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            IPlatformAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var errors = PlatformCompanyRules.ValidateRegistrationInput(
                request.CompanyCode,
                request.CompanyName,
                out string normalizedCode,
                out string trimmedName);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            try
            {
                await using var transaction = masterDb.Database.IsRelational()
                    ? await masterDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    : null;

                bool duplicateExists = await masterDb.Companies
                    .AsNoTracking()
                    .AnyAsync(c => c.CompanyCode.ToUpper() == normalizedCode, cancellationToken);

                if (duplicateExists)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.Conflict(new
                    {
                        message = $"A company with CompanyCode '{normalizedCode}' already exists.",
                        errors = new Dictionary<string, string>
                        {
                            ["CompanyCode"] = $"CompanyCode '{normalizedCode}' is already registered."
                        }
                    });
                }

                // Newly registered companies always begin inactive until at least one active, valid tenant DB exists.
                var company = new Company
                {
                    CompanyCode = normalizedCode,
                    CompanyName = trimmedName,
                    isActive = false,
                    CreatedAt = DateTime.UtcNow
                };

                masterDb.Companies.Add(company);
                await masterDb.SaveChangesAsync(cancellationToken);

                await auditRecorder.StageAsync(
                    masterDb,
                    currentUser,
                    new PlatformAuditLogEntry(
                        Action: PlatformAuditActions.CompanyRegistered,
                        EntityType: PlatformAuditEntityTypes.Company,
                        EntityId: company.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        TargetCompanyId: company.CompanyId,
                        EntityDisplayLabel: $"{company.CompanyCode} — {company.CompanyName}",
                        Description: $"Registered new inactive company '{company.CompanyCode}' ({company.CompanyName}).",
                        OldValues: null,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["CompanyId"] = company.CompanyId,
                            ["CompanyCode"] = company.CompanyCode,
                            ["CompanyName"] = company.CompanyName,
                            ["IsActive"] = false
                        }),
                    cancellationToken);

                await masterDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var detail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                return Results.Created($"/platform/companies/{company.CompanyId}", detail);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = $"A company with CompanyCode '{normalizedCode}' already exists.",
                    errors = new Dictionary<string, string>
                    {
                        ["CompanyCode"] = $"CompanyCode '{normalizedCode}' is already registered."
                    }
                });
            }
        });

        platform.MapPatch("/companies/{companyId:int}/activate", async (
            int companyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            IPlatformAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            try
            {
                await using var transaction = masterDb.Database.IsRelational()
                    ? await masterDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    : null;

                var company = await masterDb.Companies
                    .FirstOrDefaultAsync(c => c.CompanyId == companyId, cancellationToken);

                if (company is null)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.NotFound(new { message = $"Company with ID {companyId} does not exist." });
                }

                if (company.isActive)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    var currentDetail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                    return Results.Ok(currentDetail);
                }

                var companyDatabases = await masterDb.CompanyDatabases
                    .AsNoTracking()
                    .Where(cd => cd.CompanyId == company.CompanyId)
                    .Select(cd => new
                    {
                        cd.ServerName,
                        cd.DatabaseName,
                        cd.CredentialKey,
                        cd.IsActive
                    })
                    .ToListAsync(cancellationToken);

                var readinessItems = companyDatabases
                    .Select(cd => PlatformCompanyRules.EvaluateDatabaseRegistration(
                        cd.ServerName,
                        cd.DatabaseName,
                        cd.CredentialKey,
                        cd.IsActive,
                        configuration))
                    .ToList();

                var summary = PlatformCompanyRules.EvaluateCompanyReadiness(readinessItems, companyIsActive: false);
                if (!summary.CanActivate)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.Conflict(new
                    {
                        message = summary.ActivationBlockedReason
                            ?? "Company cannot be activated until at least one active valid tenant database is configured."
                    });
                }

                company.isActive = true;

                await auditRecorder.StageAsync(
                    masterDb,
                    currentUser,
                    new PlatformAuditLogEntry(
                        Action: PlatformAuditActions.CompanyActivated,
                        EntityType: PlatformAuditEntityTypes.Company,
                        EntityId: company.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        TargetCompanyId: company.CompanyId,
                        EntityDisplayLabel: $"{company.CompanyCode.Trim()} — {company.CompanyName.Trim()}",
                        Description: $"Activated company '{company.CompanyCode.Trim()}' ({company.CompanyName.Trim()}) with {summary.ValidActiveDatabaseCount} valid active tenant database(s).",
                        OldValues: new Dictionary<string, object?>
                        {
                            ["IsActive"] = false
                        },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["IsActive"] = true,
                            ["ValidActiveDatabaseCount"] = summary.ValidActiveDatabaseCount
                        }),
                    cancellationToken);

                await masterDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var updatedDetail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                return Results.Ok(updatedDetail);
            }
            catch (DbUpdateConcurrencyException)
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the company record was modified concurrently. Please retry."
                });
            }
        });

        platform.MapPatch("/companies/{companyId:int}/deactivate", async (
            int companyId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            UserManager<ApplicationUser> userManager,
            IConfiguration configuration,
            IPlatformAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            try
            {
                await using var transaction = masterDb.Database.IsRelational()
                    ? await masterDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    : null;

                var company = await masterDb.Companies
                    .FirstOrDefaultAsync(c => c.CompanyId == companyId, cancellationToken);

                if (company is null)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.NotFound(new { message = $"Company with ID {companyId} does not exist." });
                }

                if (!company.isActive)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    var currentDetail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                    return Results.Ok(currentDetail);
                }

                // Set ONLY Company.isActive = false; preserve ApplicationUser.IsActive and CompanyDatabase.IsActive.
                company.isActive = false;

                // Rotate SecurityStamp for every user belonging to this company so all active JWTs remain revoked
                // permanently even if the company is reactivated later.
                var companyUsers = await userManager.Users
                    .Where(u => u.CompanyId == companyId)
                    .ToListAsync(cancellationToken);

                foreach (var user in companyUsers)
                {
                    string? previousStamp = user.SecurityStamp;
                    var stampResult = await userManager.UpdateSecurityStampAsync(user);
                    if (!stampResult.Succeeded)
                    {
                        if (transaction is not null)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                        }

                        if (stampResult.Errors.Any(e =>
                                string.Equals(e.Code, "ConcurrencyFailure", StringComparison.OrdinalIgnoreCase)))
                        {
                            return Results.Conflict(new
                            {
                                message = "Concurrency conflict: a company user account was modified concurrently. Please retry."
                            });
                        }

                        return Results.Json(
                            new { message = "Unable to rotate security stamps while deactivating company." },
                            statusCode: StatusCodes.Status500InternalServerError);
                    }

                    if (string.IsNullOrWhiteSpace(user.SecurityStamp) ||
                        string.Equals(user.SecurityStamp, previousStamp, StringComparison.Ordinal))
                    {
                        if (transaction is not null)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                        }

                        return Results.Json(
                            new { message = "Security stamp rotation verification failed while deactivating company." },
                            statusCode: StatusCodes.Status500InternalServerError);
                    }
                }

                await auditRecorder.StageAsync(
                    masterDb,
                    currentUser,
                    new PlatformAuditLogEntry(
                        Action: PlatformAuditActions.CompanyDeactivated,
                        EntityType: PlatformAuditEntityTypes.Company,
                        EntityId: company.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        TargetCompanyId: company.CompanyId,
                        EntityDisplayLabel: $"{company.CompanyCode.Trim()} — {company.CompanyName.Trim()}",
                        Description: $"Deactivated company '{company.CompanyCode.Trim()}' ({company.CompanyName.Trim()}) and rotated security stamps for {companyUsers.Count} company user(s).",
                        OldValues: new Dictionary<string, object?>
                        {
                            ["IsActive"] = true
                        },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["IsActive"] = false,
                            ["RotatedUserCount"] = companyUsers.Count
                        }),
                    cancellationToken);

                await masterDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var updatedDetail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                return Results.Ok(updatedDetail);
            }
            catch (DbUpdateConcurrencyException)
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the company or one of its user accounts was modified concurrently. Please retry."
                });
            }
        });

        platform.MapPost("/companies/{companyId:int}/databases", async (
            int companyId,
            RegisterCompanyDatabaseRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            IPlatformAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0)
            {
                return Results.BadRequest(new { message = "companyId must be a positive integer." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var errors = PlatformCompanyRules.ValidateDatabaseRegistrationInput(
                request.ServerName,
                request.DatabaseName,
                request.CredentialKey,
                configuration,
                out string trimmedServerName,
                out string trimmedDatabaseName,
                out string trimmedCredentialKey);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            try
            {
                await using var transaction = masterDb.Database.IsRelational()
                    ? await masterDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    : null;

                var company = await masterDb.Companies
                    .AsNoTracking()
                    .Where(c => c.CompanyId == companyId)
                    .Select(c => new
                    {
                        c.CompanyId,
                        c.CompanyCode,
                        c.CompanyName
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (company is null)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.NotFound(new { message = $"Company with ID {companyId} does not exist." });
                }

                var existingDatabases = await masterDb.CompanyDatabases
                    .AsNoTracking()
                    .Select(cd => new
                    {
                        cd.ServerName,
                        cd.DatabaseName,
                        cd.CredentialKey
                    })
                    .ToListAsync(cancellationToken);

                var (conflictField, conflictMessage) = PlatformCompanyRules.EvaluateDatabaseUniquenessConflict(
                    trimmedServerName,
                    trimmedDatabaseName,
                    trimmedCredentialKey,
                    existingDatabases.Select(x => ((string?)x.ServerName, (string?)x.DatabaseName, (string?)x.CredentialKey)));

                if (conflictField is not null && conflictMessage is not null)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.Conflict(new
                    {
                        message = conflictMessage,
                        errors = new Dictionary<string, string>
                        {
                            [conflictField] = conflictMessage
                        }
                    });
                }

                var companyCode = company.CompanyCode.Trim();
                var companyName = company.CompanyName.Trim();

                var companyDatabase = new CompanyDatabase
                {
                    CompanyId = company.CompanyId,
                    CompanyCode = companyCode,
                    CompanyName = companyName,
                    ServerName = trimmedServerName,
                    DatabaseName = trimmedDatabaseName,
                    CredentialKey = trimmedCredentialKey,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                masterDb.CompanyDatabases.Add(companyDatabase);
                await masterDb.SaveChangesAsync(cancellationToken);

                // Never include CredentialKey or credentials in audit descriptions or snapshots.
                await auditRecorder.StageAsync(
                    masterDb,
                    currentUser,
                    new PlatformAuditLogEntry(
                        Action: PlatformAuditActions.CompanyDatabaseRegistered,
                        EntityType: PlatformAuditEntityTypes.CompanyDatabase,
                        EntityId: companyDatabase.Id.ToString(CultureInfo.InvariantCulture),
                        TargetCompanyId: company.CompanyId,
                        EntityDisplayLabel: $"{companyCode} — {trimmedDatabaseName}",
                        Description: $"Registered active tenant database '{trimmedDatabaseName}' on server '{trimmedServerName}' for company '{companyCode}'.",
                        OldValues: null,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["CompanyDatabaseId"] = companyDatabase.Id,
                            ["CompanyId"] = company.CompanyId,
                            ["ServerName"] = trimmedServerName,
                            ["DatabaseName"] = trimmedDatabaseName,
                            ["IsActive"] = true
                        }),
                    cancellationToken);

                await masterDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var detail = await GetCompanyDetailAsync(masterDb, configuration, company.CompanyId, cancellationToken);
                return Results.Created($"/platform/companies/{company.CompanyId}", detail);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "A tenant database registration with the same CredentialKey or server/database already exists."
                });
            }
        });

        platform.MapPatch("/companies/{companyId:int}/databases/{companyDatabaseId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            UpdateCompanyDatabaseStatusRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IConfiguration configuration,
            IPlatformAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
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

            bool requestedIsActive = request.IsActive.Value;

            try
            {
                await using var transaction = masterDb.Database.IsRelational()
                    ? await masterDb.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    : null;

                var company = await masterDb.Companies
                    .AsNoTracking()
                    .Where(c => c.CompanyId == companyId)
                    .Select(c => new
                    {
                        c.CompanyId,
                        c.CompanyCode,
                        c.isActive
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (company is null)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.NotFound(new { message = $"Company with ID {companyId} does not exist." });
                }

                var companyDatabases = await masterDb.CompanyDatabases
                    .Where(cd => cd.CompanyId == companyId)
                    .ToListAsync(cancellationToken);

                var readinessPairs = companyDatabases
                    .Select(cd => (
                        cd.Id,
                        PlatformCompanyRules.EvaluateDatabaseRegistration(
                            cd.ServerName,
                            cd.DatabaseName,
                            cd.CredentialKey,
                            cd.IsActive,
                            configuration)))
                    .ToList();

                var evaluation = PlatformCompanyRules.EvaluateDatabaseStatusChange(
                    company.isActive,
                    companyDatabaseId,
                    requestedIsActive,
                    readinessPairs);

                if (!evaluation.Found)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.NotFound(new
                    {
                        message = $"Tenant database registration with ID {companyDatabaseId} was not found for Company {companyId}."
                    });
                }

                if (evaluation.IsNoOp)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    var currentDetail = await GetCompanyDetailAsync(masterDb, configuration, companyId, cancellationToken);
                    return Results.Ok(currentDetail);
                }

                if (evaluation.IsBlocked)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    return Results.Conflict(new
                    {
                        message = evaluation.BlockedReason
                            ?? "Cannot disable this tenant database while the company is Active."
                    });
                }

                var targetDb = companyDatabases.First(cd => cd.Id == companyDatabaseId);
                bool previousIsActive = targetDb.IsActive;
                targetDb.IsActive = requestedIsActive;

                string dbNameLabel = string.IsNullOrWhiteSpace(targetDb.DatabaseName)
                    ? $"#{targetDb.Id}"
                    : targetDb.DatabaseName.Trim();
                string companyCode = company.CompanyCode.Trim();

                await auditRecorder.StageAsync(
                    masterDb,
                    currentUser,
                    new PlatformAuditLogEntry(
                        Action: requestedIsActive
                            ? PlatformAuditActions.CompanyDatabaseActivated
                            : PlatformAuditActions.CompanyDatabaseDeactivated,
                        EntityType: PlatformAuditEntityTypes.CompanyDatabase,
                        EntityId: targetDb.Id.ToString(CultureInfo.InvariantCulture),
                        TargetCompanyId: companyId,
                        EntityDisplayLabel: $"{companyCode} — {dbNameLabel}",
                        Description: requestedIsActive
                            ? $"Enabled tenant database '{dbNameLabel}' for company '{companyCode}'."
                            : $"Disabled tenant database '{dbNameLabel}' for company '{companyCode}'.",
                        OldValues: new Dictionary<string, object?>
                        {
                            ["CompanyDatabaseId"] = targetDb.Id,
                            ["DatabaseName"] = dbNameLabel,
                            ["IsActive"] = previousIsActive
                        },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["CompanyDatabaseId"] = targetDb.Id,
                            ["DatabaseName"] = dbNameLabel,
                            ["IsActive"] = requestedIsActive
                        }),
                    cancellationToken);

                await masterDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var updatedDetail = await GetCompanyDetailAsync(masterDb, configuration, companyId, cancellationToken);
                return Results.Ok(updatedDetail);
            }
            catch (DbUpdateConcurrencyException)
            {
                masterDb.ChangeTracker.Clear();
                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the tenant database registration was modified concurrently. Please retry."
                });
            }
        });

        platform.MapPost("/companies/{companyId:int}/databases/{companyDatabaseId:int}/test-connection", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            IPlatformDatabaseConnectionTester connectionTester,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            bool companyExists = await masterDb.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == companyId, cancellationToken);

            if (!companyExists)
            {
                return Results.NotFound(new { message = $"Company with ID {companyId} does not exist." });
            }

            var targetDb = await masterDb.CompanyDatabases
                .AsNoTracking()
                .Where(cd => cd.CompanyId == companyId && cd.Id == companyDatabaseId)
                .Select(cd => new
                {
                    cd.Id,
                    cd.ServerName,
                    cd.DatabaseName,
                    cd.CredentialKey
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (targetDb is null)
            {
                return Results.NotFound(new
                {
                    message = $"Tenant database registration with ID {companyDatabaseId} was not found for Company {companyId}."
                });
            }

            var result = await connectionTester.TestConnectionAsync(
                targetDb.Id,
                targetDb.ServerName,
                targetDb.DatabaseName,
                targetDb.CredentialKey,
                cancellationToken);

            return Results.Ok(result);
        });

        platform.MapGet("/audit-logs", async (
            int? page,
            int? pageSize,
            int? companyId,
            string? action,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            CancellationToken cancellationToken) =>
        {
            if (!IsSuperAdminActor(currentUser))
            {
                return Results.Forbid();
            }

            var (validatedQuery, errors) = PlatformCompanyRules.ValidateAuditLogQuery(
                page,
                pageSize,
                companyId,
                action,
                dateFrom,
                dateTo,
                search);

            if (errors.Count > 0 || validatedQuery is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var response = await GetPlatformAuditLogsAsync(masterDb, validatedQuery, cancellationToken);
            return Results.Ok(response);
        });

        return app;
    }

    internal static async Task<PlatformCompaniesResponse> GetCompaniesSummaryAsync(
        MasterCRMdbContext masterDb,
        IConfiguration configuration,
        bool? isActiveFilter = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(configuration);

        var companies = await masterDb.Companies
            .AsNoTracking()
            .OrderBy(c => c.CompanyId)
            .Select(c => new
            {
                c.CompanyId,
                c.CompanyCode,
                c.CompanyName,
                c.isActive,
                c.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var databases = await masterDb.CompanyDatabases
            .AsNoTracking()
            .OrderBy(cd => cd.CompanyId)
            .ThenBy(cd => cd.Id)
            .Select(cd => new
            {
                cd.Id,
                cd.CompanyId,
                cd.ServerName,
                cd.DatabaseName,
                cd.CredentialKey,
                cd.IsActive,
                cd.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var userCountsByCompany = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId.HasValue)
            .GroupBy(u => u.CompanyId!.Value)
            .Select(g => new
            {
                CompanyId = g.Key,
                TotalUsers = g.Count(),
                ActiveUsers = g.Count(u => u.IsActive)
            })
            .ToDictionaryAsync(x => x.CompanyId, cancellationToken);

        var databasesByCompany = databases
            .GroupBy(cd => cd.CompanyId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var allSummaries = companies
            .Select(c =>
            {
                var companyDbs = databasesByCompany.TryGetValue(c.CompanyId, out var rawDbs)
                    ? rawDbs
                    : [];

                var readinessItems = new List<PlatformCompanyRules.DatabaseReadinessResult>(companyDbs.Count);
                var directoryDbs = new List<PlatformCompanyDirectoryDatabaseSummaryDto>(companyDbs.Count);

                foreach (var db in companyDbs)
                {
                    var eval = PlatformCompanyRules.EvaluateDatabaseRegistration(
                        db.ServerName,
                        db.DatabaseName,
                        db.CredentialKey,
                        db.IsActive,
                        configuration);
                    readinessItems.Add(eval);

                    directoryDbs.Add(new PlatformCompanyDirectoryDatabaseSummaryDto
                    {
                        CompanyDatabaseId = db.Id,
                        DatabaseName = (db.DatabaseName ?? string.Empty).Trim(),
                        IsActive = db.IsActive,
                        IsValidForActivation = eval.IsValidForActivation,
                        IsRuntimeConfigured = eval.HasRuntimeCredentials,
                        CreatedAt = SpecifyUtc(db.CreatedAt)
                    });
                }

                var readiness = PlatformCompanyRules.EvaluateCompanyReadiness(readinessItems, c.isActive);
                userCountsByCompany.TryGetValue(c.CompanyId, out var counts);

                return new PlatformCompanySummaryDto
                {
                    CompanyId = c.CompanyId,
                    CompanyCode = c.CompanyCode.Trim(),
                    CompanyName = c.CompanyName.Trim(),
                    IsActive = c.isActive,
                    CreatedAt = SpecifyUtc(c.CreatedAt),
                    UserCount = counts?.TotalUsers ?? 0,
                    ActiveUserCount = counts?.ActiveUsers ?? 0,
                    TotalDatabaseCount = readiness.TotalDatabaseCount,
                    ActiveDatabaseCount = readiness.ActiveDatabaseCount,
                    ValidActiveDatabaseCount = readiness.ValidActiveDatabaseCount,
                    DatabaseRegistrationStatus = readiness.DatabaseRegistrationStatus,
                    CanActivate = readiness.CanActivate,
                    ActivationBlockedReason = readiness.ActivationBlockedReason,
                    Databases = directoryDbs
                };
            })
            .ToList();

        IEnumerable<PlatformCompanySummaryDto> filtered = allSummaries;
        if (isActiveFilter.HasValue)
        {
            filtered = filtered.Where(c => c.IsActive == isActiveFilter.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            filtered = filtered.Where(c =>
                c.CompanyCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                c.CompanyName.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        var aggregates = PlatformCompanyRules.ComputeDashboardAggregates(allSummaries);

        var recentAuditEvents = await masterDb.PlatformAuditLogs
            .AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.PlatformAuditLogId)
            .Take(PlatformCompanyRules.RecentDashboardAuditEventsLimit)
            .Select(a => new PlatformCompanyAuditEntryDto
            {
                PlatformAuditLogId = a.PlatformAuditLogId,
                Action = a.Action,
                TargetCompanyId = a.TargetCompanyId,
                EntityDisplayLabel = a.EntityDisplayLabel,
                ActorDisplayName = a.ActorDisplayName,
                ActorEmail = a.ActorEmail,
                Description = a.Description,
                OldValues = a.OldValues,
                NewValues = a.NewValues,
                CreatedAtUtc = SpecifyUtc(a.CreatedAtUtc)
            })
            .ToListAsync(cancellationToken);

        return new PlatformCompaniesResponse
        {
            TotalCompanies = aggregates.TotalCompanies,
            ActiveCompanies = aggregates.ActiveCompanies,
            InactiveCompanies = aggregates.InactiveCompanies,
            CompaniesWithDatabases = aggregates.CompaniesWithDatabases,
            CompaniesReadyForActivation = aggregates.CompaniesReadyForActivation,
            TotalDatabases = aggregates.TotalDatabases,
            TotalUsers = aggregates.TotalUsers,
            ActiveUsers = aggregates.ActiveUsers,
            RecentAuditEvents = recentAuditEvents,
            Items = filtered.ToList()
        };
    }

    internal static async Task<PlatformAuditLogListResponse> GetPlatformAuditLogsAsync(
        MasterCRMdbContext masterDb,
        PlatformCompanyRules.ValidatedPlatformAuditLogQuery validatedQuery,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(validatedQuery);

        var query = masterDb.PlatformAuditLogs.AsNoTracking();

        if (validatedQuery.CompanyId.HasValue)
        {
            query = query.Where(a => a.TargetCompanyId == validatedQuery.CompanyId.Value);
        }

        if (!string.IsNullOrEmpty(validatedQuery.Action))
        {
            query = query.Where(a => a.Action == validatedQuery.Action);
        }

        if (validatedQuery.UtcStart.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc >= validatedQuery.UtcStart.Value);
        }

        if (validatedQuery.UtcEndExclusive.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc < validatedQuery.UtcEndExclusive.Value);
        }

        if (!string.IsNullOrEmpty(validatedQuery.Search))
        {
            string pattern = $"%{UserEndpoints.EscapeLikePattern(validatedQuery.Search)}%";
            query = query.Where(a =>
                EF.Functions.Like(a.ActorDisplayName, pattern, "\\") ||
                (a.ActorEmail != null && EF.Functions.Like(a.ActorEmail, pattern, "\\")) ||
                (a.EntityDisplayLabel != null && EF.Functions.Like(a.EntityDisplayLabel, pattern, "\\")) ||
                EF.Functions.Like(a.Description, pattern, "\\") ||
                EF.Functions.Like(a.EntityId, pattern, "\\"));
        }

        int totalCount = await query.CountAsync(cancellationToken);
        int totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)validatedQuery.PageSize);

        var rows = await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.PlatformAuditLogId)
            .Skip((validatedQuery.Page - 1) * validatedQuery.PageSize)
            .Take(validatedQuery.PageSize)
            .Select(a => new
            {
                a.PlatformAuditLogId,
                a.Action,
                a.EntityType,
                a.EntityId,
                a.TargetCompanyId,
                a.EntityDisplayLabel,
                a.ActorUserId,
                a.ActorDisplayName,
                a.ActorEmail,
                a.ActorRole,
                a.Description,
                a.OldValues,
                a.NewValues,
                a.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        var targetCompanyIds = rows
            .Where(r => r.TargetCompanyId.HasValue)
            .Select(r => r.TargetCompanyId!.Value)
            .Distinct()
            .ToList();

        var companyLookup = targetCompanyIds.Count == 0
            ? new Dictionary<int, (string CompanyCode, string CompanyName)>()
            : (await masterDb.Companies
                .AsNoTracking()
                .Where(c => targetCompanyIds.Contains(c.CompanyId))
                .Select(c => new
                {
                    c.CompanyId,
                    c.CompanyCode,
                    c.CompanyName
                })
                .ToListAsync(cancellationToken))
                .ToDictionary(
                    c => c.CompanyId,
                    c => (c.CompanyCode.Trim(), c.CompanyName.Trim()));

        var items = rows.Select(a =>
        {
            (string CompanyCode, string CompanyName)? companyInfo =
                a.TargetCompanyId.HasValue && companyLookup.TryGetValue(a.TargetCompanyId.Value, out var found)
                    ? found
                    : ((string CompanyCode, string CompanyName)?)null;

            return new PlatformAuditLogListItemDto
            {
                PlatformAuditLogId = a.PlatformAuditLogId,
                Action = a.Action,
                EntityType = a.EntityType,
                EntityId = a.EntityId,
                TargetCompanyId = a.TargetCompanyId,
                CompanyCode = companyInfo?.CompanyCode,
                CompanyName = companyInfo?.CompanyName,
                EntityDisplayLabel = a.EntityDisplayLabel,
                ActorUserId = a.ActorUserId,
                ActorDisplayName = a.ActorDisplayName,
                ActorEmail = a.ActorEmail,
                ActorRole = a.ActorRole,
                Description = a.Description,
                OldValues = a.OldValues,
                NewValues = a.NewValues,
                CreatedAtUtc = SpecifyUtc(a.CreatedAtUtc)
            };
        }).ToList();

        return new PlatformAuditLogListResponse
        {
            Page = validatedQuery.Page,
            PageSize = validatedQuery.PageSize,
            TotalCount = totalCount,
            TotalPages = totalPages,
            Items = items
        };
    }

    internal static async Task<PlatformCompanyDetailDto?> GetCompanyDetailAsync(
        MasterCRMdbContext masterDb,
        IConfiguration configuration,
        int companyId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(configuration);

        var company = await masterDb.Companies
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new
            {
                c.CompanyId,
                c.CompanyCode,
                c.CompanyName,
                c.isActive,
                c.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (company is null)
        {
            return null;
        }

        var rawDatabases = await masterDb.CompanyDatabases
            .AsNoTracking()
            .Where(cd => cd.CompanyId == companyId)
            .OrderBy(cd => cd.Id)
            .Select(cd => new
            {
                cd.Id,
                cd.ServerName,
                cd.DatabaseName,
                cd.CredentialKey,
                cd.IsActive,
                cd.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var readinessItems = new List<PlatformCompanyRules.DatabaseReadinessResult>(rawDatabases.Count);
        var detailDatabases = new List<PlatformCompanyDetailDatabaseDto>(rawDatabases.Count);

        foreach (var db in rawDatabases)
        {
            var eval = PlatformCompanyRules.EvaluateDatabaseRegistration(
                db.ServerName,
                db.DatabaseName,
                db.CredentialKey,
                db.IsActive,
                configuration);
            readinessItems.Add(eval);

            detailDatabases.Add(new PlatformCompanyDetailDatabaseDto
            {
                CompanyDatabaseId = db.Id,
                ServerName = (db.ServerName ?? string.Empty).Trim(),
                DatabaseName = (db.DatabaseName ?? string.Empty).Trim(),
                IsActive = db.IsActive,
                IsValidForActivation = eval.IsValidForActivation,
                IsRuntimeConfigured = eval.HasRuntimeCredentials,
                CreatedAt = SpecifyUtc(db.CreatedAt)
            });
        }

        var readiness = PlatformCompanyRules.EvaluateCompanyReadiness(readinessItems, company.isActive);

        var userStats = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalUsers = g.Count(),
                ActiveUsers = g.Count(u => u.IsActive)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var rolePairs = await (
            from u in masterDb.Users.AsNoTracking()
            where u.CompanyId == companyId
            join ur in masterDb.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select new { u.Id, r.Name }
        ).ToListAsync(cancellationToken);

        int adminCount = rolePairs
            .Where(x => string.Equals(x.Name, AppRoles.Admin, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id)
            .Distinct(StringComparer.Ordinal)
            .Count();

        int agentCount = rolePairs
            .Where(x => string.Equals(x.Name, AppRoles.Agent, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id)
            .Distinct(StringComparer.Ordinal)
            .Count();

        int deviceCount = await masterDb.Devices
            .AsNoTracking()
            .CountAsync(d => d.CompanyId == companyId, cancellationToken);

        var recentAuditEvents = await masterDb.PlatformAuditLogs
            .AsNoTracking()
            .Where(a => a.TargetCompanyId == companyId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.PlatformAuditLogId)
            .Take(RecentAuditEventsLimit)
            .Select(a => new PlatformCompanyAuditEntryDto
            {
                PlatformAuditLogId = a.PlatformAuditLogId,
                Action = a.Action,
                TargetCompanyId = a.TargetCompanyId,
                EntityDisplayLabel = a.EntityDisplayLabel,
                ActorDisplayName = a.ActorDisplayName,
                ActorEmail = a.ActorEmail,
                Description = a.Description,
                OldValues = a.OldValues,
                NewValues = a.NewValues,
                CreatedAtUtc = SpecifyUtc(a.CreatedAtUtc)
            })
            .ToListAsync(cancellationToken);

        return new PlatformCompanyDetailDto
        {
            CompanyId = company.CompanyId,
            CompanyCode = company.CompanyCode.Trim(),
            CompanyName = company.CompanyName.Trim(),
            IsActive = company.isActive,
            CreatedAt = SpecifyUtc(company.CreatedAt),
            UserCount = userStats?.TotalUsers ?? 0,
            ActiveUserCount = userStats?.ActiveUsers ?? 0,
            AdminCount = adminCount,
            AgentCount = agentCount,
            DeviceCount = deviceCount,
            TotalDatabaseCount = readiness.TotalDatabaseCount,
            ActiveDatabaseCount = readiness.ActiveDatabaseCount,
            ValidActiveDatabaseCount = readiness.ValidActiveDatabaseCount,
            DatabaseRegistrationStatus = readiness.DatabaseRegistrationStatus,
            CanActivate = readiness.CanActivate,
            ActivationBlockedReason = readiness.ActivationBlockedReason,
            Databases = detailDatabases,
            RecentAuditEvents = recentAuditEvents
        };
    }

    private static bool IsSuperAdminActor(IAuthenticatedUserAccessor currentUser) =>
        currentUser.IsAuthenticated &&
        currentUser.IsSuperAdmin &&
        !currentUser.CompanyId.HasValue;

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    private static DateTime SpecifyUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
