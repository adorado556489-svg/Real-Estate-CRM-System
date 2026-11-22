using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.identity
{
    public static class IdentityRoleSeeder
    {
        public static async Task SeedRolesAsync(
            IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            if (EF.IsDesignTime)
            {
                return;
            }

            await using var scope = services.CreateAsyncScope();

            var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var masterConnectionString = configuration.GetConnectionString("MasterCRM");

            if (string.IsNullOrWhiteSpace(masterConnectionString))
            {
                throw new InvalidOperationException(
                    "Connection string 'MasterCRM' is not configured. Configure it in User Secrets or environment variables before starting the API.");
            }

            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

            foreach (var roleName in AppRoles.All)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (await roleManager.RoleExistsAsync(roleName))
                {
                    continue;
                }

                try
                {
                    var result = await roleManager.CreateAsync(new IdentityRole(roleName));
                    if (result.Succeeded)
                    {
                        continue;
                    }

                    // Safely ignore duplicate-role conflicts if another instance seeded concurrently.
                    var isDuplicate = result.Errors.All(e =>
                        string.Equals(e.Code, "DuplicateRoleName", StringComparison.OrdinalIgnoreCase));

                    if (isDuplicate || await roleManager.RoleExistsAsync(roleName))
                    {
                        continue;
                    }

                    var descriptions = string.Join("; ", result.Errors.Select(e => e.Description));
                    throw new InvalidOperationException(
                        $"Failed to seed Identity role '{roleName}': {descriptions}");
                }
                catch (DbUpdateException)
                {
                    if (!await roleManager.RoleExistsAsync(roleName))
                    {
                        throw;
                    }
                }
            }
        }
    }
}
