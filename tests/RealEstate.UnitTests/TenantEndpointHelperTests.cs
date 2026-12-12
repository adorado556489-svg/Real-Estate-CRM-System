using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public class TenantEndpointHelperTests
{
    [Fact]
    public async Task ConstructorAndStaticMethod_NullFactory_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new TenantEndpointHelper(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            TenantEndpointHelper.CreateTenantDbAsync(null!, 1, 1));
    }

    [Fact]
    public async Task CreateTenantDbAsync_WhenFactorySucceeds_ReturnsTenantDbAndForwardsArguments()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>().Options;
        await using var fakeContext = new TenantCRMdbContext(options);

        var factory = new FakeTenantDbContextFactory { ContextToReturn = fakeContext };
        var helper = new TenantEndpointHelper(factory);
        using var cts = new CancellationTokenSource();

        var (instanceDb, instanceError) = await helper.CreateTenantDbAsync(12, 34, cts.Token);
        Assert.Same(fakeContext, instanceDb);
        Assert.Null(instanceError);
        Assert.Equal(12, factory.LastCompanyId);
        Assert.Equal(34, factory.LastCompanyDatabaseId);
        Assert.Equal(cts.Token, factory.LastCancellationToken);

        var (staticDb, staticError) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 56, 78, cts.Token);
        Assert.Same(fakeContext, staticDb);
        Assert.Null(staticError);
        Assert.Equal(56, factory.LastCompanyId);
        Assert.Equal(78, factory.LastCompanyDatabaseId);
    }

    [Fact]
    public async Task CreateTenantDbAsync_TenantAuthenticationRequiredException_Returns401()
    {
        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new TenantAuthenticationRequiredException("Authentication required."),
        };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 1);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, _) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status401Unauthorized, statusCode);
    }

    [Fact]
    public async Task CreateTenantDbAsync_TenantAccessForbiddenException_Returns403WithStandardMessage()
    {
        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new TenantAccessForbiddenException(requestedCompanyId: 2, authenticatedCompanyId: 1),
        };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 2);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, message) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status403Forbidden, statusCode);
        Assert.Equal(
            "Forbidden: you do not have permission to access resources belonging to another company.",
            message);
    }

    [Fact]
    public async Task CreateTenantDbAsync_NoActiveRegistration_Returns404()
    {
        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new InvalidOperationException("No active tenant database registration found for company 1."),
        };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 99);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, message) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status404NotFound, statusCode);
        Assert.Equal(
            "The requested tenant database registration does not exist or is inactive.",
            message);
    }

    [Fact]
    public async Task CreateTenantDbAsync_MultipleActiveRegistrations_Returns400()
    {
        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new InvalidOperationException("Multiple active tenant database registrations exist."),
        };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 0);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, message) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status400BadRequest, statusCode);
        Assert.Equal(
            "Multiple active tenant database registrations exist for this company. Specify an explicit companyDatabaseId.",
            message);
    }

    [Theory]
    [InlineData("conf")]
    [InlineData("Connection string is not configured under TenantDb")]
    [InlineData("ServerName is missing on tenant database registration #4")]
    public async Task CreateTenantDbAsync_ConfigurationFailures_Return500(string exceptionKind)
    {
        Exception ex = exceptionKind == "conf"
            ? new TenantConfigurationException("Missing credentials.")
            : new InvalidOperationException(exceptionKind);

        var factory = new FakeTenantDbContextFactory { ExceptionToThrow = ex };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 1);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, message) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status500InternalServerError, statusCode);
        Assert.Equal(
            "Tenant database configuration is incomplete or unavailable.",
            message);
    }

    [Fact]
    public async Task CreateTenantDbAsync_OtherInvalidOperationException_Returns400()
    {
        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new InvalidOperationException("CompanyId must be a positive integer."),
        };

        var (db, error) = await TenantEndpointHelper.CreateTenantDbAsync(factory, 0, 1);

        Assert.Null(db);
        Assert.NotNull(error);
        var (statusCode, message) = await ExecuteResultAsync(error!);
        Assert.Equal(StatusCodes.Status400BadRequest, statusCode);
        Assert.Equal("Unable to resolve the target tenant database request.", message);
    }

    [Fact]
    public async Task CreateTenantDbAsync_OperationCanceledException_PropagatesWithoutTranslation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var factory = new FakeTenantDbContextFactory
        {
            ExceptionToThrow = new OperationCanceledException(cts.Token),
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TenantEndpointHelper.CreateTenantDbAsync(factory, 1, 1, cts.Token));
    }

    private static async Task<(int StatusCode, string? Message)> ExecuteResultAsync(IResult result)
    {
        using var provider = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider,
        };
        await using var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;

        await result.ExecuteAsync(httpContext);

        bodyStream.Position = 0;
        string? message = null;
        if (bodyStream.Length > 0)
        {
            using var doc = await JsonDocument.ParseAsync(bodyStream);
            if (doc.RootElement.TryGetProperty("message", out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                message = prop.GetString();
            }
        }

        return (httpContext.Response.StatusCode, message);
    }

    private sealed class FakeTenantDbContextFactory : ITenantDbContextFactory
    {
        public TenantCRMdbContext? ContextToReturn { get; set; }
        public Exception? ExceptionToThrow { get; set; }
        public int? LastCompanyId { get; private set; }
        public int? LastCompanyDatabaseId { get; private set; }
        public CancellationToken LastCancellationToken { get; private set; }

        public Task<TenantCRMdbContext> CreateDbContextAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default)
        {
            LastCompanyId = companyId;
            LastCompanyDatabaseId = companyDatabaseId;
            LastCancellationToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.FromResult(ContextToReturn!);
        }
    }
}
