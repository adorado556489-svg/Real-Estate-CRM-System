using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class TenantDbContextFactoryTests
{
    private sealed class FakeAuthenticatedUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; } = "user-1";
        public int? CompanyId { get; init; } = 1;
        public string? Role { get; init; } = AppRoles.Admin;
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }

    private sealed class FakeTenantDatabaseResolver : ITenantDatabaseResolver
    {
        private readonly TenantDatabaseInfo _info;

        public FakeTenantDatabaseResolver(TenantDatabaseInfo info)
        {
            _info = info;
        }

        public Task<TenantDatabaseInfo> ResolveAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_info);

        public Task<IReadOnlyList<TenantDatabaseSummary>> GetActiveTenantDatabasesAsync(
            int companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TenantDatabaseSummary>>([]);
    }

    private static TenantDatabaseInfo CreateDatabaseInfo(string credentialKey = "Tenant_Alpha-1") => new()
    {
        CompanyDatabaseId = 10,
        CompanyId = 1,
        ServerName = "synthetic-sql-server.invalid",
        DatabaseName = "SyntheticTenantDb",
        CredentialKey = credentialKey
    };

    private static IConfiguration BuildCredentialConfig(
        string credentialKey,
        string? userId = "tenant_user",
        string? password = "synthetic-password-value",
        string? encrypt = null,
        string? trustServerCertificate = null)
    {
        var values = new Dictionary<string, string?>();
        if (userId is not null)
        {
            values[$"TenantCredentials:{credentialKey}:UserId"] = userId;
        }

        if (password is not null)
        {
            values[$"TenantCredentials:{credentialKey}:Password"] = password;
        }

        if (encrypt is not null)
        {
            values[$"TenantCredentials:{credentialKey}:Encrypt"] = encrypt;
        }

        if (trustServerCertificate is not null)
        {
            values[$"TenantCredentials:{credentialKey}:TrustServerCertificate"] = trustServerCertificate;
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("false")]
    [InlineData("False")]
    [InlineData("invalid-bool")]
    [InlineData("1")]
    public async Task CreateDbContextAsync_FailsClosedOnTrustServerCertificate_WhenMissingEmptyInvalidOrFalse(
        string? trustValue)
    {
        const string key = "Tenant_Alpha-1";
        var factory = new TenantDbContextFactory(
            new FakeTenantDatabaseResolver(CreateDatabaseInfo(key)),
            BuildCredentialConfig(key, trustServerCertificate: trustValue),
            new FakeAuthenticatedUserAccessor());

        await using var db = await factory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10);
        var builder = new SqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.False(builder.TrustServerCertificate);
        Assert.True(builder.Encrypt);
        Assert.False(builder.IntegratedSecurity);
        Assert.Equal("synthetic-sql-server.invalid", builder.DataSource);
        Assert.Equal("SyntheticTenantDb", builder.InitialCatalog);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public async Task CreateDbContextAsync_AllowsExplicitTrueTrustServerCertificate(string trustValue)
    {
        const string key = "Tenant_Alpha-1";
        var factory = new TenantDbContextFactory(
            new FakeTenantDatabaseResolver(CreateDatabaseInfo(key)),
            BuildCredentialConfig(key, trustServerCertificate: trustValue),
            new FakeAuthenticatedUserAccessor());

        await using var db = await factory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10);
        var builder = new SqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.True(builder.TrustServerCertificate);
        Assert.True(builder.Encrypt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-bool")]
    public async Task CreateDbContextAsync_RetainsSecureDefaultEncryptTrue_WhenMissingOrInvalid(string? encryptValue)
    {
        const string key = "Tenant_Alpha-1";
        var factory = new TenantDbContextFactory(
            new FakeTenantDatabaseResolver(CreateDatabaseInfo(key)),
            BuildCredentialConfig(key, encrypt: encryptValue),
            new FakeAuthenticatedUserAccessor());

        await using var db = await factory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10);
        var builder = new SqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.True(builder.Encrypt);
    }

    [Theory]
    [InlineData("missing-user", null, "synthetic-secret")]
    [InlineData("blank-user", "   ", "synthetic-secret")]
    [InlineData("missing-pass", "tenant_user", null)]
    [InlineData("blank-pass", "tenant_user", "  ")]
    public async Task CreateDbContextAsync_ThrowsSafeTenantConfigurationException_WhenCredentialsMissing(
        string credentialKey,
        string? userId,
        string? password)
    {
        var factory = new TenantDbContextFactory(
            new FakeTenantDatabaseResolver(CreateDatabaseInfo(credentialKey)),
            BuildCredentialConfig(credentialKey, userId: userId, password: password),
            new FakeAuthenticatedUserAccessor());

        var ex = await Assert.ThrowsAsync<TenantConfigurationException>(() =>
            factory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10));

        Assert.Equal(10, ex.CompanyDatabaseId);
        Assert.DoesNotContain(credentialKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("TenantCredentials", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-secret", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-sql-server", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Invalid:Key")]
    [InlineData("../EvilKey")]
    [InlineData("")]
    public async Task CreateDbContextAsync_RejectsInvalidCredentialKey_WithoutLeakingValue(string badKey)
    {
        var factory = new TenantDbContextFactory(
            new FakeTenantDatabaseResolver(CreateDatabaseInfo(badKey)),
            BuildCredentialConfig("Tenant_Alpha-1"),
            new FakeAuthenticatedUserAccessor());

        var ex = await Assert.ThrowsAsync<TenantConfigurationException>(() =>
            factory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10));

        if (!string.IsNullOrEmpty(badKey))
        {
            Assert.DoesNotContain(badKey, ex.Message, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("TenantCredentials", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateDbContextAsync_EnforcesAuthenticationAndCompanyMatch()
    {
        const string key = "Tenant_Alpha-1";
        var resolver = new FakeTenantDatabaseResolver(CreateDatabaseInfo(key));
        var config = BuildCredentialConfig(key);

        var unauthFactory = new TenantDbContextFactory(
            resolver,
            config,
            new FakeAuthenticatedUserAccessor { IsAuthenticated = false });

        await Assert.ThrowsAsync<TenantAuthenticationRequiredException>(() =>
            unauthFactory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10));

        var crossCompanyFactory = new TenantDbContextFactory(
            resolver,
            config,
            new FakeAuthenticatedUserAccessor { IsAuthenticated = true, CompanyId = 2 });

        await Assert.ThrowsAsync<TenantAccessForbiddenException>(() =>
            crossCompanyFactory.CreateDbContextAsync(companyId: 1, companyDatabaseId: 10));
    }
}
