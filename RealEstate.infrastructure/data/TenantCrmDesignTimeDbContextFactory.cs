using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RealEstate.infrastructure.data
{
    public sealed class TenantCrmDesignTimeDbContextFactory
        : IDesignTimeDbContextFactory<TenantCRMdbContext>
    {
        private const string ConnectionStringEnvVar = "TENANTCRM_DESIGNTIME_CONNECTION";

        public TenantCRMdbContext CreateDbContext(string[] args)
        {
            var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvVar);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Environment variable '{ConnectionStringEnvVar}' is not configured. " +
                    $"Set '{ConnectionStringEnvVar}' to a valid SQL Server connection string before running EF Core design-time commands for {nameof(TenantCRMdbContext)}.");
            }

            var optionsBuilder = new DbContextOptionsBuilder<TenantCRMdbContext>();
            optionsBuilder.UseSqlServer(connectionString);

            return new TenantCRMdbContext(optionsBuilder.Options);
        }
    }
}
