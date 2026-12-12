namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Shared / Common DTOs
// ---------------------------------------------------------------------------
/// <summary>Structured exception thrown when RealEstate.api returns an error or is unreachable.</summary>
public sealed class ApiClientException : Exception
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyFieldErrors =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    public int? StatusCode { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors { get; }

    public bool IsBadRequest => StatusCode == 400;

    public bool IsUnauthorized => StatusCode == 401;

    public bool IsForbidden => StatusCode == 403;

    public bool IsNotFound => StatusCode == 404;

    public bool IsConflict => StatusCode == 409;

    public bool IsUnprocessableEntity => StatusCode == 422;

    public bool IsRateLimited => StatusCode == 429;

    public bool IsNetworkError => StatusCode is null;

    public ApiClientException(
        string message,
        int? statusCode = null,
        Exception? inner = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? fieldErrors = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
        FieldErrors = fieldErrors ?? EmptyFieldErrors;
    }
}

public sealed class AgentDirectoryItemDto
{
    public string Id { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public sealed class StatusPatchDto
{
    public string? Status { get; set; }
}
