using System.Text.RegularExpressions;

namespace RealEstate.infrastructure.services.tenancy;

/// <summary>
/// Validates tenant credential lookup keys before using them in configuration section paths.
/// </summary>
public static partial class TenantCredentialKeyValidator
{
    public const int MaxLength = 100;

    public const string AllowedPattern = "^[A-Za-z0-9_-]{1,100}$";

    [GeneratedRegex(AllowedPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ValidKeyRegex();

    public static bool IsValid(string? credentialKey)
    {
        if (string.IsNullOrEmpty(credentialKey) ||
            credentialKey.Contains('\n') ||
            credentialKey.Contains('\r'))
        {
            return false;
        }

        return ValidKeyRegex().IsMatch(credentialKey);
    }
}
