using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RealEstate.infrastructure.data
{
    public sealed class MasterCrmDesignTimeDbContextFactory
        : IDesignTimeDbContextFactory<MasterCRMdbContext>
    {
        private const string ConnectionStringEnvVar = "MASTERCRM_DESIGNTIME_CONNECTION";

        public MasterCRMdbContext CreateDbContext(string[] args)
        {
            var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvVar);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Environment variable '{ConnectionStringEnvVar}' is not configured. " +
                    $"Set '{ConnectionStringEnvVar}' to a valid SQL Server connection string before running EF Core design-time commands for {nameof(MasterCRMdbContext)}.");
            }

            var optionsBuilder = new DbContextOptionsBuilder<MasterCRMdbContext>();
            optionsBuilder.UseSqlServer(connectionString);

            return new MasterCRMdbContext(optionsBuilder.Options);
        }
    }
}
