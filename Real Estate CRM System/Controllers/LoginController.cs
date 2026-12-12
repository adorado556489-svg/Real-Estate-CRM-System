using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public enum LoginInputField
{
    None,
    Email,
    Password,
}

public sealed record LoginValidationResult(
    bool IsValid,
    string? ValidatedEmail,
    LoginInputField InvalidField,
    string? ErrorMessage);

public sealed record LoginSubmissionResult(
    bool Succeeded,
    bool WasCanceled,
    LoginInputField InvalidField,
    LoginInputField FocusField,
    bool SelectPasswordText,
    DesktopShellTarget PostLoginTarget,
    string? ErrorMessage);

internal interface ILoginApiGateway
{
    Task<LoginResponseDto> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken);

    void SetSessionFromLogin(LoginResponseDto loginResponse);

    DesktopShellTarget DeterminePostLoginTarget();
}

internal sealed class LoginApiGateway : ILoginApiGateway
{
    private readonly CrmApiClient _api;
    private readonly UserSession _session;

    public LoginApiGateway(CrmApiClient api, UserSession session)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<LoginResponseDto> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken) =>
        _api.LoginAsync(email, password, cancellationToken);

    public void SetSessionFromLogin(LoginResponseDto loginResponse) =>
        _session.SetFromLogin(loginResponse);

    public DesktopShellTarget DeterminePostLoginTarget() =>
        UserSession.DeterminePostLoginTarget(_session);
}

/// <summary>
/// WinForms MVC controller coordinating credential validation, login submission,
/// error mapping, and strictly in-memory <see cref="UserSession"/> initialization
/// between <see cref="ILoginApiGateway"/> and <see cref="Forms.LoginForm"/>.
/// </summary>
public sealed class LoginController
{
    private readonly ILoginApiGateway _gateway;

    public LoginController(CrmApiClient api, UserSession session)
        : this(new LoginApiGateway(
            api ?? throw new ArgumentNullException(nameof(api)),
            session ?? throw new ArgumentNullException(nameof(session))))
    {
    }

    internal LoginController(ILoginApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsSubmitting { get; private set; }

    public LoginValidationResult ValidateCredentials(string? rawEmail, string? rawPassword)
    {
        if (!InputValidation.ValidateEmail(
                rawEmail,
                "Email address",
                required: true,
                out string? validatedEmail,
                out string? emailError) ||
            validatedEmail is null)
        {
            return new LoginValidationResult(
                IsValid: false,
                ValidatedEmail: null,
                InvalidField: LoginInputField.Email,
                ErrorMessage: emailError ?? "Please enter a valid email address.");
        }

        // Do not trim password so intentional leading/trailing characters are preserved.
        string password = rawPassword ?? string.Empty;
        if (!InputValidation.ValidateLoginPassword(password, out string? passwordError))
        {
            return new LoginValidationResult(
                IsValid: false,
                ValidatedEmail: validatedEmail,
                InvalidField: LoginInputField.Password,
                ErrorMessage: passwordError ?? "Please enter your password.");
        }

        return new LoginValidationResult(
            IsValid: true,
            ValidatedEmail: validatedEmail,
            InvalidField: LoginInputField.None,
            ErrorMessage: null);
    }

    public async Task<LoginSubmissionResult> SignInAsync(
        string? rawEmail,
        string? rawPassword,
        CancellationToken cancellationToken = default)
    {
        if (IsSubmitting)
        {
            return new LoginSubmissionResult(
                Succeeded: false,
                WasCanceled: true,
                InvalidField: LoginInputField.None,
                FocusField: LoginInputField.None,
                SelectPasswordText: false,
                PostLoginTarget: DesktopShellTarget.Login,
                ErrorMessage: null);
        }

        var validation = ValidateCredentials(rawEmail, rawPassword);
        if (!validation.IsValid)
        {
            return new LoginSubmissionResult(
                Succeeded: false,
                WasCanceled: false,
                InvalidField: validation.InvalidField,
                FocusField: validation.InvalidField,
                SelectPasswordText: false,
                PostLoginTarget: DesktopShellTarget.Login,
                ErrorMessage: validation.ErrorMessage);
        }

        IsSubmitting = true;
        try
        {
            var response = await _gateway.LoginAsync(
                validation.ValidatedEmail!,
                rawPassword ?? string.Empty,
                cancellationToken);

            if (response is null || string.IsNullOrWhiteSpace(response.AccessToken))
            {
                return new LoginSubmissionResult(
                    Succeeded: false,
                    WasCanceled: false,
                    InvalidField: LoginInputField.None,
                    FocusField: LoginInputField.None,
                    SelectPasswordText: false,
                    PostLoginTarget: DesktopShellTarget.Login,
                    ErrorMessage: "The server returned an incomplete authentication response.");
            }

            _gateway.SetSessionFromLogin(response);
            var target = _gateway.DeterminePostLoginTarget();

            return new LoginSubmissionResult(
                Succeeded: true,
                WasCanceled: false,
                InvalidField: LoginInputField.None,
                FocusField: LoginInputField.None,
                SelectPasswordText: false,
                PostLoginTarget: target,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LoginSubmissionResult(
                Succeeded: false,
                WasCanceled: true,
                InvalidField: LoginInputField.None,
                FocusField: LoginInputField.None,
                SelectPasswordText: false,
                PostLoginTarget: DesktopShellTarget.Login,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            return new LoginSubmissionResult(
                Succeeded: false,
                WasCanceled: false,
                InvalidField: LoginInputField.None,
                FocusField: LoginInputField.Password,
                SelectPasswordText: true,
                PostLoginTarget: DesktopShellTarget.Login,
                ErrorMessage: MapFriendlyLoginError(ex));
        }
        catch (Exception)
        {
            return new LoginSubmissionResult(
                Succeeded: false,
                WasCanceled: false,
                InvalidField: LoginInputField.None,
                FocusField: LoginInputField.None,
                SelectPasswordText: false,
                PostLoginTarget: DesktopShellTarget.Login,
                ErrorMessage: "An unexpected error occurred while signing in. Please try again.");
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    internal static string MapFriendlyLoginError(ApiClientException ex)
    {
        if (ex.IsUnauthorized)
        {
            return string.IsNullOrWhiteSpace(ex.Message)
                ? "Invalid email or password."
                : ex.Message;
        }

        if (ex.IsForbidden)
        {
            return string.IsNullOrWhiteSpace(ex.Message)
                ? "Your account cannot sign in at this time. Contact your administrator."
                : ex.Message;
        }

        if (ex.IsRateLimited)
        {
            return string.IsNullOrWhiteSpace(ex.Message)
                ? "Too many login attempts. Please wait a moment and try again."
                : ex.Message;
        }

        if (ex.IsNetworkError)
        {
            return ex.Message;
        }

        return string.IsNullOrWhiteSpace(ex.Message)
            ? "Sign in failed. Please check your credentials and try again."
            : ex.Message;
    }
}
