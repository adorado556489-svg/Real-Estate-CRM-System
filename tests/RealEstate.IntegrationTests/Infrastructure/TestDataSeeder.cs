using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.IntegrationTests.Infrastructure;

public sealed record SeededTestUser(
    string UserId,
    string Email,
    int CompanyId,
    string Role,
    string SecurityStamp);

public sealed record SeededPlatformSuperAdmin(
    string UserId,
    string Email,
    string Role,
    string SecurityStamp);

public sealed class SeededTestData
{
    public required SeededPlatformSuperAdmin SuperAdmin { get; init; }

    public required int CompanyAId { get; init; }
    public required int CompanyADatabaseId { get; init; }
    public required string CompanyACode { get; init; }

    public required int CompanyBId { get; init; }
    public required int CompanyBDatabaseId { get; init; }
    public required string CompanyBCode { get; init; }

    public required SeededTestUser CompanyAAdmin { get; init; }
    public required SeededTestUser CompanyAAgent { get; init; }
    public required SeededTestUser CompanyBAdmin { get; init; }
    public required SeededTestUser CompanyBAgent { get; init; }
}

/// <summary>
/// Seeds synthetic companies, tenant database registrations, and Identity users into an initialized
/// ephemeral MasterCRM test database using the real Identity services.
/// </summary>
public static class TestDataSeeder
{
    public static async Task<SeededTestData> SeedAsync(
        IServiceProvider services,
        SqlServerTestEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.IsInitialized)
        {
            throw new InvalidOperationException(
                "Refusing to seed test records before SqlServerTestEnvironment has passed safety checks and initialized.");
        }

        await using var scope = services.CreateAsyncScope();
        var masterDb = scope.ServiceProvider.GetRequiredService<MasterCRMdbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                throw new InvalidOperationException(
                    $"Expected Identity role '{role}' was not seeded into the test MasterCRM database.");
            }
        }

        var suffix = environment.RunId.Replace("_", string.Empty, StringComparison.Ordinal)[..12];

        var companyA = new Company
        {
            CompanyCode = $"TST_A_{suffix}",
            CompanyName = "Synthetic Test Realty A",
            isActive = true,
            CreatedAt = DateTime.UtcNow
        };

        var companyB = new Company
        {
            CompanyCode = $"TST_B_{suffix}",
            CompanyName = "Synthetic Test Realty B",
            isActive = true,
            CreatedAt = DateTime.UtcNow
        };

        masterDb.Companies.AddRange(companyA, companyB);
        await masterDb.SaveChangesAsync(cancellationToken);

        var tenantDbA = new CompanyDatabase
        {
            CompanyId = companyA.CompanyId,
            CompanyCode = companyA.CompanyCode,
            CompanyName = companyA.CompanyName,
            ServerName = environment.ServerName,
            DatabaseName = environment.TenantADatabaseName,
            CredentialKey = environment.TenantACredentialKey,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        var tenantDbB = new CompanyDatabase
        {
            CompanyId = companyB.CompanyId,
            CompanyCode = companyB.CompanyCode,
            CompanyName = companyB.CompanyName,
            ServerName = environment.ServerName,
            DatabaseName = environment.TenantBDatabaseName,
            CredentialKey = environment.TenantBCredentialKey,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        masterDb.CompanyDatabases.AddRange(tenantDbA, tenantDbB);
        await masterDb.SaveChangesAsync(cancellationToken);

        var companyAAdmin = await CreateSyntheticUserAsync(
            userManager, companyA.CompanyId, $"admin.a.{suffix}@test.invalid", "Alice", "AdminA", AppRoles.Admin);
        var companyAAgent = await CreateSyntheticUserAsync(
            userManager, companyA.CompanyId, $"agent.a.{suffix}@test.invalid", "Aaron", "AgentA", AppRoles.Agent);
        var companyBAdmin = await CreateSyntheticUserAsync(
            userManager, companyB.CompanyId, $"admin.b.{suffix}@test.invalid", "Bella", "AdminB", AppRoles.Admin);
        var companyBAgent = await CreateSyntheticUserAsync(
            userManager, companyB.CompanyId, $"agent.b.{suffix}@test.invalid", "Blake", "AgentB", AppRoles.Agent);
        var superAdmin = await CreateSyntheticSuperAdminAsync(
            userManager, $"superadmin.{suffix}@test.invalid", "Platform", "SuperAdmin");

        return new SeededTestData
        {
            SuperAdmin = superAdmin,
            CompanyAId = companyA.CompanyId,
            CompanyADatabaseId = tenantDbA.Id,
            CompanyACode = companyA.CompanyCode,
            CompanyBId = companyB.CompanyId,
            CompanyBDatabaseId = tenantDbB.Id,
            CompanyBCode = companyB.CompanyCode,
            CompanyAAdmin = companyAAdmin,
            CompanyAAgent = companyAAgent,
            CompanyBAdmin = companyBAdmin,
            CompanyBAgent = companyBAgent
        };
    }

    private static async Task<SeededTestUser> CreateSyntheticUserAsync(
        UserManager<ApplicationUser> userManager,
        int companyId,
        string email,
        string firstName,
        string lastName,
        string role)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            CompanyId = companyId,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        // Ephemeral per-user synthetic password generated only for test Identity creation.
        var syntheticPassword = $"SynTest!9aB_{Guid.NewGuid():N}";

        var createResult = await userManager.CreateAsync(user, syntheticPassword);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to create synthetic test user '{email}': {errors}");
        }

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to assign role '{role}' to test user '{email}': {errors}");
        }

        var stamp = await userManager.GetSecurityStampAsync(user);
        if (string.IsNullOrWhiteSpace(stamp))
        {
            throw new InvalidOperationException($"Synthetic test user '{email}' was created without a SecurityStamp.");
        }

        return new SeededTestUser(user.Id, email, companyId, role, stamp);
    }

    private static async Task<SeededPlatformSuperAdmin> CreateSyntheticSuperAdminAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        string firstName,
        string lastName)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            CompanyId = null,
            IsActive = true,
            EmailConfirmed = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        var syntheticPassword = $"SynTest!9aB_{Guid.NewGuid():N}";
        var createResult = await userManager.CreateAsync(user, syntheticPassword);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to create synthetic test SuperAdmin '{email}': {errors}");
        }

        var roleResult = await userManager.AddToRoleAsync(user, AppRoles.SuperAdmin);
        if (!roleResult.Succeeded)
        {
            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to assign role '{AppRoles.SuperAdmin}' to test user '{email}': {errors}");
        }

        var stamp = await userManager.GetSecurityStampAsync(user);
        if (string.IsNullOrWhiteSpace(stamp))
        {
            throw new InvalidOperationException($"Synthetic test SuperAdmin '{email}' was created without a SecurityStamp.");
        }

        return new SeededPlatformSuperAdmin(user.Id, email, AppRoles.SuperAdmin, stamp);
    }
}
