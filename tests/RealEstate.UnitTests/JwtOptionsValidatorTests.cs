using Microsoft.Extensions.Configuration;
using RealEstate.api.Auth;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class JwtOptionsValidatorTests
{
    private const string SyntheticValidKey = "synthetic-unit-test-jwt-signing-key-32+bytes";

    private static JwtOptions CreateValidOptions() => new()
    {
        Issuer = "RealEstate.UnitTests",
        Audience = "RealEstate.Desktop.Tests",
        SigningKey = SyntheticValidKey,
        AccessTokenMinutes = 60
    };

    private static IConfiguration BuildMemoryConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

    [Fact]
    public void Validate_ReturnsSuccess_ForValidConfigurationAtBounds()
    {
        var config = BuildMemoryConfig(new Dictionary<string, string?>());
        var validator = new JwtOptionsValidator(config);

        var options60 = CreateValidOptions();
        var optionsMin = CreateValidOptions();
        optionsMin.AccessTokenMinutes = JwtOptions.MinAccessTokenMinutes;
        var optionsMax = CreateValidOptions();
        optionsMax.AccessTokenMinutes = JwtOptions.MaxAccessTokenMinutes;
        var options32Bytes = CreateValidOptions();
        options32Bytes.SigningKey = new string('S', JwtOptions.MinimumSigningKeyBytes);

        Assert.True(validator.Validate(null, options60).Succeeded);
        Assert.True(validator.Validate(null, optionsMin).Succeeded);
        Assert.True(validator.Validate(null, optionsMax).Succeeded);
        Assert.True(validator.Validate(null, options32Bytes).Succeeded);
    }

    [Fact]
    public void Validate_Fails_WhenOptionsAreNull()
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));

        var result = validator.Validate(null, null!);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Fails_WhenIssuerIsMissing(string? issuer)
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));
        var options = CreateValidOptions();
        options.Issuer = issuer!;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Jwt:Issuer", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Fails_WhenAudienceIsMissing(string? audience)
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));
        var options = CreateValidOptions();
        options.Audience = audience!;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Jwt:Audience", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Fails_WhenSigningKeyIsMissing(string? signingKey)
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));
        var options = CreateValidOptions();
        options.SigningKey = signingKey!;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Jwt:SigningKey is required", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_Fails_WhenSigningKeyIsShorterThan32Utf8Bytes()
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));
        var options = CreateValidOptions();
        options.SigningKey = new string('A', JwtOptions.MinimumSigningKeyBytes - 1);

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("at least 32 UTF-8 bytes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(4)]
    [InlineData(481)]
    [InlineData(1440)]
    public void Validate_Fails_WhenAccessTokenMinutesIsOutOfRange(int minutes)
    {
        var validator = new JwtOptionsValidator(BuildMemoryConfig(new Dictionary<string, string?>()));
        var options = CreateValidOptions();
        options.AccessTokenMinutes = minutes;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Jwt:AccessTokenMinutes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    public void Validate_Fails_WhenSigningKeyIsStoredInAppSettingsJson(string fileName)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"JwtValidatorTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var appSettingsPath = Path.Combine(tempDir, fileName);
            var jsonContent = $$"""
                {
                  "Jwt": {
                    "Issuer": "RealEstate.UnitTests",
                    "Audience": "RealEstate.Desktop.Tests",
                    "SigningKey": "{{SyntheticValidKey}}",
                    "AccessTokenMinutes": 60
                  }
                }
                """;
            File.WriteAllText(appSettingsPath, jsonContent);

            var config = new ConfigurationBuilder()
                .SetBasePath(tempDir)
                .AddJsonFile(fileName, optional: false, reloadOnChange: false)
                .Build();

            var options = config.GetSection(JwtOptions.SectionName).Get<JwtOptions>()!;
            var validator = new JwtOptionsValidator(config);

            var result = validator.Validate(null, options);

            Assert.True(result.Failed);
            Assert.Contains(result.Failures!, f => f.Contains("appsettings*.json", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Validate_Succeeds_WhenSigningKeyIsStoredInNonAppSettingsSecretsJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"JwtValidatorSecretsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "appsettings.json"),
                """
                {
                  "Jwt": {
                    "Issuer": "RealEstate.UnitTests",
                    "Audience": "RealEstate.Desktop.Tests",
                    "AccessTokenMinutes": 60
                  }
                }
                """);

            File.WriteAllText(
                Path.Combine(tempDir, "secrets.json"),
                $$"""
                {
                  "Jwt": {
                    "SigningKey": "{{SyntheticValidKey}}"
                  }
                }
                """);

            var config = new ConfigurationBuilder()
                .SetBasePath(tempDir)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
                .AddJsonFile("secrets.json", optional: false, reloadOnChange: false)
                .Build();

            var options = config.GetSection(JwtOptions.SectionName).Get<JwtOptions>()!;
            var validator = new JwtOptionsValidator(config);

            var result = validator.Validate(null, options);

            Assert.True(result.Succeeded);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
