using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;

namespace RealEstate.api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public const int MinimumSigningKeyBytes = 32;

    public const int MinAccessTokenMinutes = 5;

    public const int MaxAccessTokenMinutes = 480;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// HMAC-SHA256 symmetric signing key (>= 32 UTF-8 bytes).
    /// Must be supplied exclusively via User Secrets or environment variables (e.g. Jwt__SigningKey).
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 60;
}

public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    private readonly IConfiguration _configuration;

    public JwtOptionsValidator(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        if (options is null)
        {
            return ValidateOptionsResult.Fail("Jwt configuration options cannot be null.");
        }

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Jwt:Audience is required.");
        }

        if (IsSigningKeyPresentInAppSettingsJson(_configuration))
        {
            failures.Add(
                "Jwt:SigningKey must not be stored in appsettings*.json. Configure it exclusively via User Secrets or environment variables (Jwt__SigningKey).");
        }

        if (string.IsNullOrWhiteSpace(options.SigningKey))
        {
            failures.Add(
                "Jwt:SigningKey is required and must be configured via User Secrets or environment variables (Jwt__SigningKey).");
        }
        else
        {
            var keyByteCount = Encoding.UTF8.GetByteCount(options.SigningKey);
            if (keyByteCount < JwtOptions.MinimumSigningKeyBytes)
            {
                failures.Add(
                    $"Jwt:SigningKey must contain at least {JwtOptions.MinimumSigningKeyBytes} UTF-8 bytes (256 bits) for HMAC-SHA256.");
            }
        }

        if (options.AccessTokenMinutes < JwtOptions.MinAccessTokenMinutes ||
            options.AccessTokenMinutes > JwtOptions.MaxAccessTokenMinutes)
        {
            failures.Add(
                $"Jwt:AccessTokenMinutes must be between {JwtOptions.MinAccessTokenMinutes} and {JwtOptions.MaxAccessTokenMinutes} minutes.");
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    private static bool IsSigningKeyPresentInAppSettingsJson(IConfiguration configuration)
    {
        if (configuration is not IConfigurationRoot root)
        {
            return false;
        }

        const string signingKeyPath = $"{JwtOptions.SectionName}:{nameof(JwtOptions.SigningKey)}";

        foreach (var provider in root.Providers)
        {
            if (provider is not JsonConfigurationProvider jsonProvider)
            {
                continue;
            }

            var sourcePath = jsonProvider.Source.Path ?? string.Empty;
            var fileName = Path.GetFileName(sourcePath);

            // Allow User Secrets (secrets.json); reject appsettings.json and appsettings.*.json.
            if (!fileName.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (jsonProvider.TryGet(signingKeyPath, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return true;
            }
        }

        return false;
    }
}
