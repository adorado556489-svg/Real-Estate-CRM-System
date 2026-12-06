using System.Text.Json;

namespace RealEstate.desktop.Services;

/// <summary>
/// Stores the desktop client's API Base URL and persists ONLY the Base URL under
/// %LOCALAPPDATA%\RealEstateCRM\desktop-settings.json.
/// Never stores JWT access tokens, passwords, connection strings, or tenant selection IDs.
/// </summary>
public sealed class ApiConnectionSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public const string DefaultHttpsUrl = "https://localhost:7284";
    public const string DefaultHttpUrl = "http://localhost:5068";

    public string BaseUrl { get; private set; } = DefaultHttpUrl;

    public event EventHandler? SettingsChanged;

    public static string SettingsFilePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RealEstateCRM",
            "desktop-settings.json");

    public static ApiConnectionSettings Load()
    {
        var settings = new ApiConnectionSettings();
        try
        {
            string path = SettingsFilePath;
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var persisted = JsonSerializer.Deserialize<PersistedSettings>(json, JsonOptions);
                if (persisted is not null &&
                    TryValidateBaseUrl(persisted.BaseUrl, out string normalizedUrl, out _))
                {
                    settings.BaseUrl = normalizedUrl;
                }
            }
        }
        catch
        {
            // Fall back to the default local HTTP URL if settings cannot be read.
        }

        return settings;
    }

    public static bool TryValidateBaseUrl(
        string? rawUrl,
        out string normalizedUrl,
        out string errorMessage)
    {
        normalizedUrl = string.Empty;

        string trimmed = (rawUrl ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            errorMessage = "API Base URL is required.";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            errorMessage = "Enter a valid absolute URL (for example, http://localhost:5068).";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "API Base URL must start with http:// or https://.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host) || uri.Port is < 1 or > 65535)
        {
            errorMessage = "API Base URL must include a valid host name and port.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            errorMessage = "API Base URL must not include embedded credentials.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            errorMessage = "API Base URL must not include query strings or URL fragments.";
            return false;
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        normalizedUrl = $"{uri.Scheme.ToLowerInvariant()}://{uri.Authority}{path}";
        errorMessage = string.Empty;
        return true;
    }

    public void UpdateBaseUrl(string baseUrl)
    {
        if (!TryValidateBaseUrl(baseUrl, out string normalizedUrl, out string errorMessage))
        {
            throw new ArgumentException(errorMessage, nameof(baseUrl));
        }

        BaseUrl = normalizedUrl;

        try
        {
            string path = SettingsFilePath;
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new PersistedSettings
            {
                BaseUrl = BaseUrl,
            };

            File.WriteAllText(path, JsonSerializer.Serialize(dto, JsonOptions));
        }
        catch
        {
            // Keep in-memory BaseUrl active even if local settings disk write fails.
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public static string NormalizeBaseUrl(string url)
    {
        string trimmed = (url ?? string.Empty).Trim().TrimEnd('/');
        return string.IsNullOrEmpty(trimmed) ? DefaultHttpUrl : trimmed;
    }

    private sealed class PersistedSettings
    {
        public string? BaseUrl { get; set; }
    }
}
