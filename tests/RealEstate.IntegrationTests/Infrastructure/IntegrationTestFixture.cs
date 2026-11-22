using System.Runtime.ExceptionServices;
using Xunit;

namespace RealEstate.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture>
{
    public const string Name = "LocalSqlServerIntegrationCollection";
}

/// <summary>
/// Coordinates isolated SQL Server creation, EF migrations, WebApplicationFactory startup,
/// synthetic seeding, and tracked-only database teardown for a single test run.
/// </summary>
public sealed class IntegrationTestFixture : IAsyncLifetime
{
    public SqlServerTestEnvironment Environment { get; } = new();

    public CrmWebApplicationFactory Factory { get; private set; } = null!;

    public SeededTestData SeededData { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        try
        {
            await Environment.InitializeAsync();

            Factory = new CrmWebApplicationFactory(Environment);

            // Force host creation so IdentityRoleSeeder runs against the isolated test MasterCRM DB.
            _ = Factory.Services;

            SeededData = await TestDataSeeder.SeedAsync(Factory.Services, Environment);
        }
        catch
        {
            try
            {
                await DisposeAsync();
            }
            catch (Exception cleanupEx)
            {
                await Console.Error.WriteLineAsync(
                    $"Test fixture rollback cleanup failed with {cleanupEx.GetType().Name}.");
            }

            throw;
        }
    }

    public async Task DisposeAsync()
    {
        List<Exception>? cleanupExceptions = null;

        var factory = Factory;
        Factory = null!;
        if (factory is not null)
        {
            try
            {
                await factory.DisposeAsync();
            }
            catch (Exception ex)
            {
                cleanupExceptions ??= new List<Exception>();
                cleanupExceptions.Add(ex);
            }
        }

        try
        {
            await Environment.DisposeAsync();
        }
        catch (Exception ex)
        {
            cleanupExceptions ??= new List<Exception>();
            cleanupExceptions.Add(ex);
        }

        if (cleanupExceptions is null)
        {
            return;
        }

        if (cleanupExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(cleanupExceptions[0]).Throw();
        }

        throw new AggregateException(
            "One or more errors occurred while disposing integration test fixture resources.",
            cleanupExceptions);
    }
}
