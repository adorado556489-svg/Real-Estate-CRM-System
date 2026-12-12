using System.Globalization;
using System.Text;

namespace RealEstate.desktop.Services;

/// <summary>
/// Pure C# RFC 4180 CSV encoder, formula-injection neutralizer, and value formatter
/// shared by desktop CSV exporters and unit tests.
/// </summary>
internal static class CsvExportWriter
{
    public const string PesoSign = "\u20B1";
    public const string MissingValue = "—";

    /// <summary>
    /// UTF-8 encoding with BOM so Excel on Windows recognizes Unicode characters such as ₱.
    /// </summary>
    public static readonly Encoding Utf8BomEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public static string EscapeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string safeValue = NeutralizeFormulaInjection(value);
        bool requiresQuotes =
            safeValue.Contains(',', StringComparison.Ordinal) ||
            safeValue.Contains('"', StringComparison.Ordinal) ||
            safeValue.Contains('\r', StringComparison.Ordinal) ||
            safeValue.Contains('\n', StringComparison.Ordinal) ||
            safeValue[0] == ' ' ||
            safeValue[^1] == ' ';

        if (!requiresQuotes)
        {
            return safeValue;
        }

        return $"\"{safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    public static string FormatCurrency(decimal amount)
    {
        if (amount < 0m)
        {
            return $"-{PesoSign}{Math.Abs(amount).ToString("#,##0.00", CultureInfo.InvariantCulture)}";
        }

        return $"{PesoSign}{amount.ToString("#,##0.00", CultureInfo.InvariantCulture)}";
    }

    public static string FormatPercent(decimal percent) =>
        $"{percent.ToString("0.00", CultureInfo.InvariantCulture)}%";

    public static string FormatDecimal(decimal value, int decimals = 2)
    {
        string fraction = decimals > 0 ? $".{new string('0', decimals)}" : string.Empty;
        return value.ToString($"#,##0{fraction}", CultureInfo.InvariantCulture);
    }

    public static string FormatInt(int value) =>
        value.ToString("#,##0", CultureInfo.InvariantCulture);

    public static string FormatUtcTimestamp(DateTime? timestamp)
    {
        if (!timestamp.HasValue || timestamp.Value == default)
        {
            return "Unavailable";
        }

        DateTime utc = timestamp.Value.Kind == DateTimeKind.Local
            ? timestamp.Value.ToUniversalTime()
            : timestamp.Value;

        return utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
    }

    public static string FormatTextOrMissing(string? value) =>
        string.IsNullOrWhiteSpace(value) ? MissingValue : value.Trim();

    public static string FormatAccountStatus(bool isActive) =>
        isActive ? "Active" : "Inactive";

    private static string NeutralizeFormulaInjection(string value)
    {
        if (char.IsControl(value[0]))
        {
            return "'" + value;
        }

        // Trim all Unicode whitespace (ASCII space, tab, newline, NBSP, etc.) before checking formula prefixes.
        ReadOnlySpan<char> trimmedStart = value.AsSpan().TrimStart();
        if (trimmedStart.IsEmpty)
        {
            return value;
        }

        char firstNonWhitespace = trimmedStart[0];
        if (firstNonWhitespace == '=' || firstNonWhitespace == '@' || char.IsControl(firstNonWhitespace))
        {
            return "'" + value;
        }

        if ((firstNonWhitespace == '+' || firstNonWhitespace == '-') && !IsSafeSignedNumericDisplay(trimmedStart))
        {
            return "'" + value;
        }

        return value;
    }

    private static bool IsSafeSignedNumericDisplay(ReadOnlySpan<char> trimmedStart)
    {
        ReadOnlySpan<char> trimmed = trimmedStart.TrimEnd(' ');
        if (trimmed.SequenceEqual("-".AsSpan()) || trimmed.SequenceEqual("—".AsSpan()))
        {
            return true;
        }

        // Preserve legitimate negative/signed numbers, currency values, and percentages (e.g. -123.45, -1,500.00, -₱2,500.00, -15.0%).
        var normalized = new StringBuilder(trimmed.Length);
        int startIndex = 0;
        if (trimmed[0] == '+' || trimmed[0] == '-')
        {
            startIndex = 1;
        }

        for (int i = startIndex; i < trimmed.Length; i++)
        {
            char ch = trimmed[i];
            if (ch == ',' || ch == ' ' || ch == '\u20B1' || ch == '$')
            {
                continue;
            }

            if (ch == '%' && i == trimmed.Length - 1)
            {
                continue;
            }

            if ((ch >= '0' && ch <= '9') || ch == '.')
            {
                normalized.Append(ch);
                continue;
            }

            return false;
        }

        if (normalized.Length == 0)
        {
            return false;
        }

        return decimal.TryParse(
            normalized.ToString(),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out _);
    }
}

/// <summary>
/// Builds RFC 4180 CSV documents with explicit CRLF line endings.
/// </summary>
internal sealed class CsvDocumentBuilder
{
    private readonly StringBuilder _sb = new();

    public void AppendRow(params string?[] cells) => AppendRow((IEnumerable<string?>)cells);

    public void AppendRow(IEnumerable<string?> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);

        bool first = true;
        foreach (string? cell in cells)
        {
            if (!first)
            {
                _sb.Append(',');
            }

            _sb.Append(CsvExportWriter.EscapeCell(cell));
            first = false;
        }

        _sb.Append("\r\n");
    }

    public void AppendBlankLine()
    {
        _sb.Append("\r\n");
    }

    public void AppendSectionHeader(string title) => AppendRow(title);

    public void AppendKeyValue(string label, string? value) => AppendRow(label, value);

    public override string ToString() => _sb.ToString();
}
