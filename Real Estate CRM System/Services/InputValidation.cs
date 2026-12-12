using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RealEstate.desktop.Services;

/// <summary>
/// Shared, UI-independent client-side input validation and sanitization helpers aligned with
/// RealEstate.api endpoint validation rules and SQL Server schema constraints.
/// </summary>
internal static partial class InputValidation
{
    public const decimal MaxMoneyDecimal18_2 = 9_999_999_999_999_999.99m;
    public const int MaxPasswordLength = 128;
    public const int MinIdentityPasswordLength = 6;
    public const int MaxEmailLength = 256;
    public const int MaxPhoneLength = 30;

    private const string IdentityAllowedUserNameChars =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+";

    private static readonly EmailAddressAttribute EmailValidator = new();

    [GeneratedRegex(@"^[+-]?(?:\d+(?:\.\d+)?|\.\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CleanDecimalRegex();

    public static bool HasDisallowedControlChars(string value, bool allowMultiline = false)
    {
        foreach (char c in value)
        {
            if (allowMultiline && (c == '\r' || c == '\n' || c == '\t'))
            {
                continue;
            }

            if (c < 0x20 || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    public static bool ValidateRequiredText(
        string? raw,
        string fieldLabel,
        int maxLength,
        out string trimmed,
        out string? error,
        bool allowMultiline = false)
    {
        trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            error = $"{fieldLabel} is required.";
            return false;
        }

        if (HasDisallowedControlChars(trimmed, allowMultiline))
        {
            error = $"{fieldLabel} contains invalid control characters.";
            return false;
        }

        if (trimmed.Length > maxLength)
        {
            error = $"{fieldLabel} cannot exceed {maxLength} characters.";
            return false;
        }

        error = null;
        return true;
    }


    public static bool ValidateOptionalText(
        string? raw,
        string fieldLabel,
        int maxLength,
        out string? trimmedOrNull,
        out string? error,
        bool allowMultiline = false)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            trimmedOrNull = null;
            error = null;
            return true;
        }

        if (HasDisallowedControlChars(trimmed, allowMultiline))
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} contains invalid control characters.";
            return false;
        }

        if (trimmed.Length > maxLength)
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} cannot exceed {maxLength} characters.";
            return false;
        }

        trimmedOrNull = trimmed;
        error = null;
        return true;
    }


    public static bool ValidatePersonName(
        string? raw,
        string fieldLabel,
        int maxLength,
        out string trimmed,
        out string? error)
    {
        if (!ValidateRequiredText(raw, fieldLabel, maxLength, out trimmed, out error, allowMultiline: false))
        {
            return false;
        }

        bool hasLetter = false;
        foreach (char c in trimmed)
        {
            if (char.IsLetter(c))
            {
                hasLetter = true;
                continue;
            }

            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
            {
                continue;
            }

            if (c is ' ' or '-' or '\'' or '\u2019' or '.')
            {
                continue;
            }

            error = $"{fieldLabel} contains invalid characters. Use letters, spaces, hyphens, apostrophes, or periods only.";
            return false;
        }

        if (!hasLetter)
        {
            error = $"{fieldLabel} must include at least one letter.";
            return false;
        }

        error = null;
        return true;
    }

    public static bool ValidateOptionalPersonName(
        string? raw,
        string fieldLabel,
        int maxLength,
        out string? trimmedOrNull,
        out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            trimmedOrNull = null;
            error = null;
            return true;
        }

        if (!ValidatePersonName(raw, fieldLabel, maxLength, out string validated, out error))
        {
            trimmedOrNull = null;
            return false;
        }

        trimmedOrNull = validated;
        return true;
    }

    public static string FormatFullName(string? firstName, string? middleName, string? lastName)
    {
        string? first = string.IsNullOrWhiteSpace(firstName) ? null : firstName.Trim();
        string? middle = string.IsNullOrWhiteSpace(middleName) ? null : middleName.Trim();
        string? last = string.IsNullOrWhiteSpace(lastName) ? null : lastName.Trim();

        return string.Join(' ', new[] { first, middle, last }.Where(part => part is not null));
    }

    public static bool ValidateEmail(
        string? raw,
        string fieldLabel,
        bool required,
        out string? trimmedOrNull,
        out string? error,
        bool forIdentityUsername = false)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            trimmedOrNull = null;
            if (required)
            {
                error = $"{fieldLabel} is required.";
                return false;
            }

            error = null;
            return true;
        }

        if (HasDisallowedControlChars(trimmed) || trimmed.Any(char.IsWhiteSpace))
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} cannot contain spaces or control characters.";
            return false;
        }

        if (trimmed.Length > MaxEmailLength)
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} cannot exceed {MaxEmailLength} characters.";
            return false;
        }

        int atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex == trimmed.Length - 1)
        {
            trimmedOrNull = null;
            error = $"Enter a valid {fieldLabel.ToLowerInvariant()} (for example, name@company.com).";
            return false;
        }

        string localPart = trimmed[..atIndex];
        string domainPart = trimmed[(atIndex + 1)..];
        if (localPart.Length > 64 ||
            localPart.StartsWith('.') ||
            localPart.EndsWith('.') ||
            localPart.Contains("..", StringComparison.Ordinal))
        {
            trimmedOrNull = null;
            error = $"Enter a valid {fieldLabel.ToLowerInvariant()} (for example, name@company.com).";
            return false;
        }

        if (!IsValidEmailDomain(domainPart) || !EmailValidator.IsValid(trimmed))
        {
            trimmedOrNull = null;
            error = $"Enter a valid {fieldLabel.ToLowerInvariant()} (for example, name@company.com).";
            return false;
        }

        if (forIdentityUsername && trimmed.Any(c => !IdentityAllowedUserNameChars.Contains(c)))
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} can only use letters, digits, and - . _ @ + characters for sign-in.";
            return false;
        }

        trimmedOrNull = trimmed;
        error = null;
        return true;
    }


    private static bool IsValidEmailDomain(string domain)
    {
        if (domain.Length is < 3 or > 255 || !domain.Contains('.'))
        {
            return false;
        }

        string[] labels = domain.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        foreach (string label in labels)
        {
            if (label.Length is < 1 or > 63)
            {
                return false;
            }

            if (!char.IsAsciiLetterOrDigit(label[0]) || !char.IsAsciiLetterOrDigit(label[^1]))
            {
                return false;
            }

            foreach (char ch in label)
            {
                if (!char.IsAsciiLetterOrDigit(ch) && ch != '-')
                {
                    return false;
                }
            }
        }

        string tld = labels[^1];
        return tld.Length >= 2 && tld.All(char.IsAsciiLetter);
    }

    public static bool ValidateOptionalPhone(
        string? raw,
        string fieldLabel,
        int maxLength,
        out string? trimmedOrNull,
        out string? error)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            trimmedOrNull = null;
            error = null;
            return true;
        }

        if (HasDisallowedControlChars(trimmed))
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} contains invalid control characters.";
            return false;
        }

        if (trimmed.Length > maxLength)
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} cannot exceed {maxLength} characters.";
            return false;
        }

        int digitCount = 0;
        int openParens = 0;
        bool digitsInCurrentParen = false;

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsAsciiDigit(c))
            {
                digitCount++;
                if (openParens > 0) digitsInCurrentParen = true;
                continue;
            }

            if (c == '+')
            {
                if (i != 0)
                {
                    trimmedOrNull = null;
                    error = $"{fieldLabel} may only include '+' at the beginning.";
                    return false;
                }
                continue;
            }

            if (c == '(')
            {
                if (openParens > 0)
                {
                    trimmedOrNull = null;
                    error = $"Enter a valid {fieldLabel.ToLowerInvariant()} (for example, +63 917 555 0199).";
                    return false;
                }
                openParens++;
                digitsInCurrentParen = false;
                continue;
            }

            if (c == ')')
            {
                if (openParens == 0 || !digitsInCurrentParen)
                {
                    trimmedOrNull = null;
                    error = $"Enter a valid {fieldLabel.ToLowerInvariant()} (for example, +63 917 555 0199).";
                    return false;
                }
                openParens--;
                continue;
            }

            if (c is ' ' or '-' or '.')
            {
                continue;
            }

            trimmedOrNull = null;
            error = $"{fieldLabel} may only contain digits, spaces, +, -, parentheses, or periods.";
            return false;
        }

        if (openParens != 0 || digitCount < 7 || digitCount > 15)
        {
            trimmedOrNull = null;
            error = $"{fieldLabel} must contain between 7 and 15 digits (for example, +63 917 555 0199).";
            return false;
        }

        trimmedOrNull = trimmed;
        error = null;
        return true;
    }


    public static bool ValidateLoginPassword(string? raw, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Password is required.";
            return false;
        }

        if (raw.Length > MaxPasswordLength)
        {
            error = $"Password cannot exceed {MaxPasswordLength} characters.";
            return false;
        }

        error = null;
        return true;
    }


    public static bool ValidateIdentityPassword(
        string? password,
        string? confirmPassword,
        string fieldLabel,
        out string? passwordError,
        out string? confirmError)
    {
        passwordError = null;
        confirmError = null;

        if (string.IsNullOrWhiteSpace(password))
        {
            passwordError = $"{fieldLabel} is required.";
            return false;
        }

        if (password.Length > MaxPasswordLength)
        {
            passwordError = $"{fieldLabel} cannot exceed {MaxPasswordLength} characters.";
            return false;
        }

        var missing = new List<string>();
        if (password.Length < MinIdentityPasswordLength)
        {
            missing.Add($"at least {MinIdentityPasswordLength} characters");
        }
        if (!password.Any(char.IsUpper))
        {
            missing.Add("an uppercase letter");
        }
        if (!password.Any(char.IsLower))
        {
            missing.Add("a lowercase letter");
        }
        if (!password.Any(char.IsDigit))
        {
            missing.Add("a digit");
        }
        if (!password.Any(c => !char.IsLetterOrDigit(c)))
        {
            missing.Add("a symbol");
        }

        if (missing.Count > 0)
        {
            passwordError = $"{fieldLabel} must include {string.Join(", ", missing)}.";
            return false;
        }

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            confirmError = "Password confirmation does not match.";
            return false;
        }

        return true;
    }

    public static bool TryParsePositiveMoney(
        string? raw,
        string fieldLabel,
        bool required,
        out decimal? value,
        out string? error,
        decimal? maxAllowed = null)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            value = null;
            if (required)
            {
                error = $"{fieldLabel} is required.";
                return false;
            }

            error = null;
            return true;
        }

        if (HasDisallowedControlChars(trimmed))
        {
            value = null;
            error = $"{fieldLabel} contains invalid characters.";
            return false;
        }

        string cleaned = StripCurrencyPrefix(trimmed);
        if (cleaned.Length == 0)
        {
            value = null;
            error = $"{fieldLabel} must be a valid positive number.";
            return false;
        }

        if (cleaned.Any(char.IsWhiteSpace))
        {
            value = null;
            error = $"{fieldLabel} cannot contain spaces inside the number.";
            return false;
        }

        string normalized = cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        if (!CleanDecimalRegex().IsMatch(normalized) ||
            !decimal.TryParse(
                normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal parsed))
        {
            value = null;
            error = $"{fieldLabel} must be a valid numeric amount (for example, 250000 or 250000.00).";
            return false;
        }

        if (parsed <= 0m)
        {
            value = null;
            error = $"{fieldLabel} must be greater than 0.";
            return false;
        }

        if (parsed > MaxMoneyDecimal18_2)
        {
            value = null;
            error = $"{fieldLabel} must not exceed {MaxMoneyDecimal18_2:N2}.";
            return false;
        }

        if (decimal.Round(parsed, 2, MidpointRounding.AwayFromZero) != parsed)
        {
            value = null;
            error = $"{fieldLabel} cannot have more than 2 decimal places.";
            return false;
        }

        if (maxAllowed.HasValue && parsed > maxAllowed.Value)
        {
            value = null;
            error = $"{fieldLabel} ({parsed:N2}) cannot exceed {maxAllowed.Value:N2}.";
            return false;
        }

        value = parsed;
        error = null;
        return true;
    }


    private static string StripCurrencyPrefix(string value)
    {
        string s = value.Trim();
        if (s.StartsWith("PHP", StringComparison.OrdinalIgnoreCase))
        {
            s = s[3..].TrimStart();
        }
        else if (s.StartsWith('₱'))
        {
            s = s[1..].TrimStart();
        }

        return s;
    }

    public static bool TryParseCommissionRatePercent(
        string? raw,
        string fieldLabel,
        out decimal value,
        out string? error)
    {
        value = 0m;
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.EndsWith('%'))
        {
            trimmed = trimmed[..^1].TrimEnd();
        }

        if (trimmed.Length == 0)
        {
            error = $"{fieldLabel} is required.";
            return false;
        }

        if (HasDisallowedControlChars(trimmed) || trimmed.Any(char.IsWhiteSpace))
        {
            error = $"{fieldLabel} must be a valid percentage without spaces (for example, 3.5).";
            return false;
        }

        if (trimmed.Contains(',', StringComparison.Ordinal))
        {
            error = $"{fieldLabel} must use a decimal point instead of commas (for example, 3.5).";
            return false;
        }

        if (!CleanDecimalRegex().IsMatch(trimmed) ||
            !decimal.TryParse(
                trimmed,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal parsed))
        {
            error = $"{fieldLabel} must be a valid numeric percentage (for example, 3.5).";
            return false;
        }

        if (parsed <= 0m || parsed > 100m)
        {
            error = $"{fieldLabel} must be greater than 0 and at most 100.";
            return false;
        }

        if (decimal.Round(parsed, 4, MidpointRounding.AwayFromZero) != parsed)
        {
            error = $"{fieldLabel} cannot have more than 4 decimal places.";
            return false;
        }

        value = parsed;
        error = null;
        return true;
    }


    public static bool ValidateDateOrder(
        DateOnly? start,
        DateOnly? end,
        string startLabel,
        string endLabel,
        out string? error)
    {
        if (start.HasValue && end.HasValue && end.Value < start.Value)
        {
            error = $"{endLabel} must be on or after {startLabel}.";
            return false;
        }

        error = null;
        return true;
    }


    public static bool ValidateDateRange(
        DateOnly value,
        DateOnly? minDate,
        DateOnly? maxDate,
        string fieldLabel,
        out string? error,
        string? minDescription = null,
        string? maxDescription = null)
    {
        if (minDate.HasValue && value < minDate.Value)
        {
            error = minDescription is null
                ? $"{fieldLabel} cannot be earlier than {minDate.Value:MMM d, yyyy}."
                : $"{fieldLabel} cannot be earlier than {minDescription}.";
            return false;
        }

        if (maxDate.HasValue && value > maxDate.Value)
        {
            error = maxDescription is null
                ? $"{fieldLabel} cannot be later than {maxDate.Value:MMM d, yyyy}."
                : $"{fieldLabel} cannot be later than {maxDescription}.";
            return false;
        }

        error = null;
        return true;
    }


    public static bool ValidateNonFutureUtc(
        DateTime pickerLocalValue,
        string fieldLabel,
        out DateTime utcResult,
        out string? error)
    {
        if (pickerLocalValue.Year < 1900)
        {
            utcResult = default;
            error = $"{fieldLabel} cannot be earlier than year 1900.";
            return false;
        }

        DateTime utc = DateTime.SpecifyKind(pickerLocalValue, DateTimeKind.Local).ToUniversalTime();
        DateTime now = DateTime.UtcNow;
        if (utc > now.AddSeconds(5))
        {
            utcResult = default;
            error = $"{fieldLabel} cannot be in the future.";
            return false;
        }

        utcResult = utc > now ? now : utc;
        error = null;
        return true;
    }


    public static DateTime SafeDateTimeForPicker(DateTime candidate, DateTime? min = null, DateTime? max = null)
    {
        DateTime floor = min ?? new DateTime(1753, 1, 1);
        DateTime ceiling = max ?? new DateTime(9998, 12, 31, 23, 59, 59);
        if (candidate < floor) return floor;
        if (candidate > ceiling) return ceiling;
        return candidate;
    }

    public static string FriendlyUnexpectedSaveError(string actionDescription = "saving your changes") =>
        $"An unexpected error occurred while {actionDescription}. Please try again. If the problem continues, contact your administrator.";

    public static string FriendlyUnexpectedLoadError(string subject = "data") =>
        $"Unable to load {subject} right now. Please try again.";
}
