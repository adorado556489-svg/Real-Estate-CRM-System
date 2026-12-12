using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public class LoginControllerTests
{
    [Fact]
    public void ValidateCredentials_ValidatesEmailAndPreservesPasswordWhitespace()
    {
        var controller = new LoginController(new FakeLoginApiGateway());

        var emptyEmail = controller.ValidateCredentials("   ", "Secret1!");
        Assert.False(emptyEmail.IsValid);
        Assert.Equal(LoginInputField.Email, emptyEmail.InvalidField);
        Assert.False(string.IsNullOrWhiteSpace(emptyEmail.ErrorMessage));

        var badEmail = controller.ValidateCredentials("not-an-email", "Secret1!");
        Assert.False(badEmail.IsValid);
        Assert.Equal(LoginInputField.Email, badEmail.InvalidField);

        var emptyPassword = controller.ValidateCredentials("ada@acme.test", "");
        Assert.False(emptyPassword.IsValid);
        Assert.Equal(LoginInputField.Password, emptyPassword.InvalidField);

        var overlongPassword = controller.ValidateCredentials("ada@acme.test", new string('x', 129));
        Assert.False(overlongPassword.IsValid);
        Assert.Equal(LoginInputField.Password, overlongPassword.InvalidField);

        var valid = controller.ValidateCredentials("  ada@acme.test  ", "  Secret1!  ");
        Assert.True(valid.IsValid);
        Assert.Equal("ada@acme.test", valid.ValidatedEmail);
        Assert.Equal(LoginInputField.None, valid.InvalidField);
    }

    [Fact]
    public async Task SignInAsync_InvalidCredentialsShortCircuitBeforeGateway()
    {
        var gateway = new FakeLoginApiGateway();
        var controller = new LoginController(gateway);

        var badEmail = await controller.SignInAsync("invalid", "Secret1!");
        Assert.False(badEmail.Succeeded);
        Assert.Equal(LoginInputField.Email, badEmail.InvalidField);
        Assert.Equal(LoginInputField.Email, badEmail.FocusField);
        Assert.Equal(0, gateway.LoginCallCount);

        var badPassword = await controller.SignInAsync("ada@acme.test", "");
        Assert.False(badPassword.Succeeded);
        Assert.Equal(LoginInputField.Password, badPassword.InvalidField);
        Assert.Equal(LoginInputField.Password, badPassword.FocusField);
        Assert.Equal(0, gateway.LoginCallCount);
    }

    [Fact]
    public async Task SignInAsync_CompanyAdminSingleDatabase_InitializesSessionAndRoutesToCompanyCrm()
    {
        var gateway = new FakeLoginApiGateway
        {
            NextResponse = new LoginResponseDto
            {
                AccessToken = "jwt-admin-token",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                User = new AuthenticatedUserDto
                {
                    Id = "admin-1",
                    Email = "admin@acme.test",
                    FirstName = "Ada",
                    LastName = "Admin",
                    Role = AppRoles.Admin,
                    IsActive = true,
                },
                Company = new AuthenticatedCompanyDto
                {
                    CompanyId = 7,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty",
                },
                DefaultCompanyDatabaseId = 70,
                RequiresDatabaseSelection = false,
                TenantDatabases =
                [
                    new TenantDatabaseSummaryDto
                    {
                        CompanyDatabaseId = 70,
                        CompanyCode = "ACME",
                        CompanyName = "Acme Realty",
                    },
                ],
            },
        };
        var controller = new LoginController(gateway);

        var result = await controller.SignInAsync("  admin@acme.test ", "  Pass123! ");

        Assert.True(result.Succeeded);
        Assert.False(result.WasCanceled);
        Assert.Equal(DesktopShellTarget.CompanyCrm, result.PostLoginTarget);
        Assert.Equal("admin@acme.test", gateway.LastEmail);
        Assert.Equal("  Pass123! ", gateway.LastPassword);
        Assert.False(controller.IsSubmitting);
        Assert.True(gateway.Session.IsAuthenticated);
        Assert.True(gateway.Session.IsAdmin);
        Assert.Equal(70, gateway.Session.ActiveCompanyDatabaseId);
    }

    [Fact]
    public async Task SignInAsync_CompanyAgentMultipleDatabases_PreservesSelectionFlagAndRoutesToCompanyCrm()
    {
        var gateway = new FakeLoginApiGateway
        {
            NextResponse = new LoginResponseDto
            {
                AccessToken = "jwt-agent-token",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                User = new AuthenticatedUserDto
                {
                    Id = "agent-1",
                    Email = "agent@acme.test",
                    FirstName = "Sam",
                    LastName = "Agent",
                    Role = AppRoles.Agent,
                    IsActive = true,
                },
                Company = new AuthenticatedCompanyDto
                {
                    CompanyId = 7,
                    CompanyCode = "ACME",
                    CompanyName = "Acme Realty",
                },
                DefaultCompanyDatabaseId = null,
                RequiresDatabaseSelection = true,
                TenantDatabases =
                [
                    new TenantDatabaseSummaryDto { CompanyDatabaseId = 71, CompanyCode = "ACME-N", CompanyName = "North" },
                    new TenantDatabaseSummaryDto { CompanyDatabaseId = 72, CompanyCode = "ACME-S", CompanyName = "South" },
                ],
            },
        };
        var controller = new LoginController(gateway);

        var result = await controller.SignInAsync("agent@acme.test", "AgentPass1!");

        Assert.True(result.Succeeded);
        Assert.Equal(DesktopShellTarget.CompanyCrm, result.PostLoginTarget);
        Assert.True(gateway.Session.IsAuthenticated);
        Assert.True(gateway.Session.IsAgent);
        Assert.Equal(2, gateway.Session.TenantDatabases.Count);
        Assert.True(gateway.Session.RequiresDatabaseSelection);
        Assert.Null(gateway.Session.ActiveCompanyDatabaseId);
    }

    [Fact]
    public async Task SignInAsync_SuperAdmin_InitializesWithoutCompanyAndRoutesToSuperAdmin()
    {
        var gateway = new FakeLoginApiGateway
        {
            NextResponse = new LoginResponseDto
            {
                AccessToken = "jwt-superadmin-token",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                User = new AuthenticatedUserDto
                {
                    Id = "sa-1",
                    Email = "super@platform.test",
                    FirstName = "Root",
                    LastName = "Operator",
                    Role = AppRoles.SuperAdmin,
                    IsActive = true,
                },
                Company = null,
                TenantDatabases = [],
            },
        };
        var controller = new LoginController(gateway);

        var result = await controller.SignInAsync("super@platform.test", "SuperPass1!");

        Assert.True(result.Succeeded);
        Assert.Equal(DesktopShellTarget.SuperAdmin, result.PostLoginTarget);
        Assert.True(gateway.Session.IsAuthenticated);
        Assert.True(gateway.Session.IsSuperAdmin);
        Assert.Null(gateway.Session.Company);
        Assert.Empty(gateway.Session.TenantDatabases);
    }

    [Fact]
    public async Task SignInAsync_IncompleteOrMalformedResponse_FailsWithoutAuthenticatingSession()
    {
        var gateway = new FakeLoginApiGateway
        {
            NextResponse = new LoginResponseDto
            {
                AccessToken = "   ",
            },
        };
        var controller = new LoginController(gateway);

        var missingToken = await controller.SignInAsync("ada@acme.test", "Pass123!");
        Assert.False(missingToken.Succeeded);
        Assert.Equal("The server returned an incomplete authentication response.", missingToken.ErrorMessage);
        Assert.False(gateway.Session.IsAuthenticated);

        // Company user missing Company payload triggers ArgumentException inside UserSession.SetFromLogin
        gateway.NextResponse = new LoginResponseDto
        {
            AccessToken = "jwt-token",
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            User = new AuthenticatedUserDto { Id = "u1", Email = "ada@acme.test", Role = AppRoles.Admin },
            Company = null,
        };
        var malformed = await controller.SignInAsync("ada@acme.test", "Pass123!");
        Assert.False(malformed.Succeeded);
        Assert.Equal("An unexpected error occurred while signing in. Please try again.", malformed.ErrorMessage);
        Assert.False(gateway.Session.IsAuthenticated);
    }

    [Fact]
    public async Task SignInAsync_MapsApiFailuresAndUnexpectedExceptionsPreservingMessages()
    {
        var gateway = new FakeLoginApiGateway();
        var controller = new LoginController(gateway);

        gateway.NextException = new ApiClientException("Bad credentials.", statusCode: 401);
        var unauthCustom = await controller.SignInAsync("ada@acme.test", "WrongPass");
        Assert.False(unauthCustom.Succeeded);
        Assert.Equal("Bad credentials.", unauthCustom.ErrorMessage);
        Assert.Equal(LoginInputField.Password, unauthCustom.FocusField);
        Assert.True(unauthCustom.SelectPasswordText);

        gateway.NextException = new ApiClientException("   ", statusCode: 401);
        var unauthFallback = await controller.SignInAsync("ada@acme.test", "WrongPass");
        Assert.Equal("Invalid email or password.", unauthFallback.ErrorMessage);

        gateway.NextException = new ApiClientException("", statusCode: 403);
        var forbiddenFallback = await controller.SignInAsync("ada@acme.test", "Pass1!");
        Assert.Equal("Your account cannot sign in at this time. Contact your administrator.", forbiddenFallback.ErrorMessage);

        gateway.NextException = new ApiClientException("", statusCode: 429);
        var rateLimitFallback = await controller.SignInAsync("ada@acme.test", "Pass1!");
        Assert.Equal("Too many login attempts. Please wait a moment and try again.", rateLimitFallback.ErrorMessage);

        gateway.NextException = new ApiClientException("Cannot reach API server.", statusCode: null);
        var networkErr = await controller.SignInAsync("ada@acme.test", "Pass1!");
        Assert.Equal("Cannot reach API server.", networkErr.ErrorMessage);

        gateway.NextException = new ApiClientException("", statusCode: 500);
        var serverFallback = await controller.SignInAsync("ada@acme.test", "Pass1!");
        Assert.Equal("Sign in failed. Please check your credentials and try again.", serverFallback.ErrorMessage);

        gateway.NextException = new InvalidOperationException("Boom");
        var unexpected = await controller.SignInAsync("ada@acme.test", "Pass1!");
        Assert.False(unexpected.Succeeded);
        Assert.Equal("An unexpected error occurred while signing in. Please try again.", unexpected.ErrorMessage);
        Assert.Equal(LoginInputField.None, unexpected.FocusField);
    }

    [Fact]
    public async Task SignInAsync_WhenCanceled_ReturnsCanceledAndResetsIsSubmitting()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var gateway = new FakeLoginApiGateway
        {
            NextException = new OperationCanceledException(cts.Token),
        };
        var controller = new LoginController(gateway);

        var result = await controller.SignInAsync("ada@acme.test", "Pass1!", cts.Token);

        Assert.False(result.Succeeded);
        Assert.True(result.WasCanceled);
        Assert.Null(result.ErrorMessage);
        Assert.False(controller.IsSubmitting);
    }

    private sealed class FakeLoginApiGateway : ILoginApiGateway
    {
        public UserSession Session { get; } = new();
        public LoginResponseDto NextResponse { get; set; } = new();
        public Exception? NextException { get; set; }
        public int LoginCallCount { get; private set; }
        public string? LastEmail { get; private set; }
        public string? LastPassword { get; private set; }

        public Task<LoginResponseDto> LoginAsync(
            string email,
            string password,
            CancellationToken cancellationToken)
        {
            LoginCallCount++;
            LastEmail = email;
            LastPassword = password;

            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(NextResponse);
        }

        public void SetSessionFromLogin(LoginResponseDto loginResponse) =>
            Session.SetFromLogin(loginResponse);

        public DesktopShellTarget DeterminePostLoginTarget() =>
            UserSession.DeterminePostLoginTarget(Session);
    }
}
