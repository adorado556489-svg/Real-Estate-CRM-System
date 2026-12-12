using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public class SettingsControllerTests
{
    [Fact]
    public void BuildSessionState_WhenUnauthenticated_ReturnsUnauthenticatedDefaults()
    {
        var gateway = new FakeSettingsApiGateway
        {
            IsAuthenticated = false,
            CurrentUser = null,
            Company = null,
            TenantDatabases = [],
        };
        var controller = new SettingsController(gateway);

        var state = controller.BuildSessionState();

        Assert.False(state.IsAuthenticated);
        Assert.Equal("Not authenticated", state.AccountDisplay);
        Assert.Equal("No active company session", state.CompanyDisplay);
        Assert.Equal("—", state.ExpiresDisplay);
        Assert.Empty(state.DatabaseOptions);
        Assert.Equal(-1, state.SelectedDatabaseIndex);
        Assert.False(state.HasAnyDatabases);
        Assert.False(state.HasMultipleDatabases);
        Assert.Contains("No active tenant databases", state.TenantDatabaseNote);
    }

    [Fact]
    public void BuildSessionState_WithSingleAndMultipleDatabases_FormatsIdentityAndSelection()
    {
        var db1 = new TenantDatabaseSummaryDto
        {
            CompanyDatabaseId = 10,
            CompanyCode = "ACME",
            CompanyName = "Acme Realty",
        };
        var db2 = new TenantDatabaseSummaryDto
        {
            CompanyDatabaseId = 20,
            CompanyCode = "ACME-W",
            CompanyName = "Acme West",
        };

        var gateway = new FakeSettingsApiGateway
        {
            IsAuthenticated = true,
            CurrentUser = new AuthenticatedUserDto
            {
                Id = "user-1",
                Email = "ada@acme.test",
                FirstName = "Ada",
                LastName = "Lovelace",
                Role = "Admin",
            },
            Company = new AuthenticatedCompanyDto
            {
                CompanyId = 1,
                CompanyCode = "ACME",
                CompanyName = "Acme Realty",
            },
            ExpiresAtUtc = null,
            DefaultCompanyDatabaseId = 10,
            ActiveCompanyDatabaseId = 20,
            TenantDatabases = [db1, db2],
        };
        var controller = new SettingsController(gateway);

        var multiState = controller.BuildSessionState();

        Assert.True(multiState.IsAuthenticated);
        Assert.Equal("Ada Lovelace (ada@acme.test)  ·  Admin", multiState.AccountDisplay);
        Assert.Equal("Acme Realty (ACME)", multiState.CompanyDisplay);
        Assert.Equal("In-memory session", multiState.ExpiresDisplay);
        Assert.Equal(2, multiState.DatabaseOptions.Count);
        Assert.Equal(1, multiState.SelectedDatabaseIndex);
        Assert.True(multiState.HasAnyDatabases);
        Assert.True(multiState.HasMultipleDatabases);
        Assert.Equal("Acme Realty (ACME) — ID #10 [Default]", multiState.DatabaseOptions[0].ToString());
        Assert.Equal("Acme West (ACME-W) — ID #20", multiState.DatabaseOptions[1].ToString());
        Assert.Contains("Multiple active tenant databases", multiState.TenantDatabaseNote);

        gateway.TenantDatabases = [db1];
        gateway.ActiveCompanyDatabaseId = 999; // forces fallback index 0
        var singleState = controller.BuildSessionState();

        Assert.Equal(0, singleState.SelectedDatabaseIndex);
        Assert.True(singleState.HasAnyDatabases);
        Assert.False(singleState.HasMultipleDatabases);
        Assert.Contains("one active tenant database", singleState.TenantDatabaseNote);
    }

    [Fact]
    public void SwitchActiveTenantDatabase_CoversMissingSameSuccessAndException()
    {
        var db1 = new TenantDatabaseSummaryDto { CompanyDatabaseId = 10, CompanyCode = "A", CompanyName = "Alpha" };
        var db2 = new TenantDatabaseSummaryDto { CompanyDatabaseId = 20, CompanyCode = "B", CompanyName = "Beta" };
        var gateway = new FakeSettingsApiGateway
        {
            ActiveCompanyDatabaseId = 10,
            TenantDatabases = [db1, db2],
        };
        var controller = new SettingsController(gateway);

        var missing = controller.SwitchActiveTenantDatabase(null);
        Assert.False(missing.Succeeded);
        Assert.False(missing.DatabaseChanged);
        Assert.Equal(SettingsBannerTone.Error, missing.Tone);

        var option1 = new SettingsTenantDatabaseOption(db1, isDefault: true);
        var same = controller.SwitchActiveTenantDatabase(option1);
        Assert.True(same.Succeeded);
        Assert.False(same.DatabaseChanged);
        Assert.Equal(SettingsBannerTone.Info, same.Tone);

        var option2 = new SettingsTenantDatabaseOption(db2, isDefault: false);
        var switched = controller.SwitchActiveTenantDatabase(option2);
        Assert.True(switched.Succeeded);
        Assert.True(switched.DatabaseChanged);
        Assert.Equal(SettingsBannerTone.Success, switched.Tone);
        Assert.Equal(20, gateway.ActiveCompanyDatabaseId);

        gateway.SetActiveDatabaseException = new InvalidOperationException("Database not authorized.");
        var failed = controller.SwitchActiveTenantDatabase(option1);
        Assert.False(failed.Succeeded);
        Assert.False(failed.DatabaseChanged);
        Assert.Equal(SettingsBannerTone.Error, failed.Tone);
        Assert.Equal("Database not authorized.", failed.Message);
    }

    [Fact]
    public async Task TestActiveConnectionAsync_HandlesMissingConnectedDisconnectedErrorsAndCancellation()
    {
        var gateway = new FakeSettingsApiGateway
        {
            IsAuthenticated = true,
            ActiveCompanyDatabaseId = null,
        };
        var controller = new SettingsController(gateway);

        var missingResult = await controller.TestActiveConnectionAsync(null);
        Assert.False(missingResult.Succeeded);
        Assert.Equal(SettingsBannerTone.Error, missingResult.Tone);
        Assert.Equal(SettingsFailedSessionAction.None, controller.LastFailedSessionAction);

        gateway.ActiveCompanyDatabaseId = 15;
        gateway.TestConnectionResult = new TenantConnectionTestDto
        {
            CompanyId = 1,
            CompanyDatabaseId = 15,
            DatabaseConnected = true,
            Message = "Connected in 12 ms.",
        };
        var okResult = await controller.TestActiveConnectionAsync(null);
        Assert.True(okResult.Succeeded);
        Assert.True(okResult.DatabaseConnected);
        Assert.Equal(SettingsBannerTone.Success, okResult.Tone);
        Assert.Equal(SettingsFailedSessionAction.None, okResult.RetryAction);
        Assert.Equal("Tenant database #15: Connected in 12 ms.", okResult.Message);

        gateway.TestConnectionResult = new TenantConnectionTestDto
        {
            CompanyId = 1,
            CompanyDatabaseId = 15,
            DatabaseConnected = false,
            Message = "Timeout expired.",
        };
        var downResult = await controller.TestActiveConnectionAsync(null);
        Assert.False(downResult.Succeeded);
        Assert.False(downResult.DatabaseConnected);
        Assert.Equal(SettingsBannerTone.Error, downResult.Tone);
        Assert.Equal(SettingsFailedSessionAction.TestConnection, downResult.RetryAction);
        Assert.Equal(SettingsFailedSessionAction.TestConnection, controller.LastFailedSessionAction);

        gateway.TestConnectionException = new ApiClientException("Gateway unreachable.", 503);
        var apiErr = await controller.TestActiveConnectionAsync(15);
        Assert.False(apiErr.Succeeded);
        Assert.False(apiErr.SessionExpired);
        Assert.Equal(SettingsFailedSessionAction.TestConnection, apiErr.RetryAction);
        Assert.Equal("Gateway unreachable.", apiErr.Message);

        gateway.IsAuthenticated = false;
        gateway.TestConnectionException = new ApiClientException("Unauthorized", 401);
        var expiredResult = await controller.TestActiveConnectionAsync(15);
        Assert.True(expiredResult.SessionExpired);

        gateway.IsAuthenticated = true;
        gateway.TestConnectionException = new InvalidOperationException("boom");
        var unexpected = await controller.TestActiveConnectionAsync(15);
        Assert.False(unexpected.Succeeded);
        Assert.Equal(SettingsFailedSessionAction.TestConnection, unexpected.RetryAction);
        Assert.Contains("unexpected error", unexpected.Message, StringComparison.OrdinalIgnoreCase);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.TestConnectionException = new OperationCanceledException(cts.Token);
        var canceled = await controller.TestActiveConnectionAsync(15, cts.Token);
        Assert.True(canceled.WasCanceled);
    }

    [Fact]
    public async Task RefreshSessionAsync_DetectsDatabaseChangeAndHandlesErrors()
    {
        var db1 = new TenantDatabaseSummaryDto { CompanyDatabaseId = 10, CompanyCode = "A", CompanyName = "Alpha" };
        var db2 = new TenantDatabaseSummaryDto { CompanyDatabaseId = 20, CompanyCode = "B", CompanyName = "Beta" };
        var gateway = new FakeSettingsApiGateway
        {
            IsAuthenticated = true,
            ActiveCompanyDatabaseId = 10,
            TenantDatabases = [db1],
            NextRefreshedActiveDatabaseId = 20,
            CurrentUserResponse = new CurrentUserResponseDto
            {
                User = new AuthenticatedUserDto { Id = "u1", Email = "a@b.test", Role = "Admin" },
                Company = new AuthenticatedCompanyDto { CompanyId = 1, CompanyCode = "A", CompanyName = "Alpha" },
                DefaultCompanyDatabaseId = 20,
                TenantDatabases = [db2],
            },
        };
        var controller = new SettingsController(gateway);

        var switchedResult = await controller.RefreshSessionAsync();
        Assert.True(switchedResult.Succeeded);
        Assert.True(switchedResult.ActiveDatabaseChanged);
        Assert.Equal(SettingsBannerTone.Success, switchedResult.Tone);
        Assert.Equal(SettingsFailedSessionAction.None, controller.LastFailedSessionAction);

        gateway.NextRefreshedActiveDatabaseId = 20;
        var unchangedResult = await controller.RefreshSessionAsync();
        Assert.True(unchangedResult.Succeeded);
        Assert.False(unchangedResult.ActiveDatabaseChanged);

        gateway.GetCurrentUserException = new ApiClientException("Temporary error", 500);
        var apiError = await controller.RefreshSessionAsync();
        Assert.False(apiError.Succeeded);
        Assert.Equal(SettingsFailedSessionAction.RefreshSession, apiError.RetryAction);
        Assert.Equal(SettingsFailedSessionAction.RefreshSession, controller.LastFailedSessionAction);

        gateway.IsAuthenticated = false;
        gateway.GetCurrentUserException = new ApiClientException("Unauthorized", 401);
        var expired = await controller.RefreshSessionAsync();
        Assert.True(expired.SessionExpired);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.GetCurrentUserException = new OperationCanceledException(cts.Token);
        var canceled = await controller.RefreshSessionAsync(cts.Token);
        Assert.True(canceled.WasCanceled);
    }

    [Fact]
    public void EvaluateBaseUrlChange_And_ApplyBaseUrl_HandleValidationUnchangedChangedAndEvents()
    {
        var gateway = new FakeSettingsApiGateway
        {
            BaseUrl = ApiConnectionSettings.DefaultHttpUrl,
            IsAuthenticated = true,
        };
        var controller = new SettingsController(gateway);

        int sessionChangedCount = 0;
        int settingsChangedCount = 0;
        controller.SessionChanged += (_, _) => sessionChangedCount++;
        controller.SettingsChanged += (_, _) => settingsChangedCount++;
        gateway.RaiseSessionChanged();
        gateway.RaiseSettingsChanged();
        Assert.Equal(1, sessionChangedCount);
        Assert.Equal(1, settingsChangedCount);

        var invalid = controller.EvaluateBaseUrlChange("not a url");
        Assert.False(invalid.IsValid);
        Assert.NotNull(invalid.ErrorMessage);

        var unchanged = controller.EvaluateBaseUrlChange("http://localhost:5068/");
        Assert.True(unchanged.IsValid);
        Assert.True(unchanged.IsUnchanged);
        Assert.False(unchanged.RequiresConfirmation);
        Assert.False(unchanged.RequiresReauthentication);

        var unchangedSave = controller.ApplyBaseUrl("http://localhost:5068/");
        Assert.True(unchangedSave.Succeeded);
        Assert.False(unchangedSave.RequiresReauthentication);
        Assert.Equal(SettingsBannerTone.Success, unchangedSave.Tone);

        var changedAuth = controller.EvaluateBaseUrlChange("https://localhost:7284");
        Assert.True(changedAuth.IsValid);
        Assert.False(changedAuth.IsUnchanged);
        Assert.True(changedAuth.RequiresConfirmation);
        Assert.True(changedAuth.RequiresReauthentication);
        Assert.Contains("https://localhost:7284", changedAuth.ConfirmationMessage);

        var changedSave = controller.ApplyBaseUrl("https://localhost:7284/");
        Assert.True(changedSave.Succeeded);
        Assert.True(changedSave.RequiresReauthentication);
        Assert.Equal("https://localhost:7284", gateway.BaseUrl);
        Assert.Equal(3, settingsChangedCount);

        gateway.IsAuthenticated = false;
        var changedUnauth = controller.EvaluateBaseUrlChange("http://localhost:5068");
        Assert.True(changedUnauth.IsValid);
        Assert.False(changedUnauth.RequiresConfirmation);
        Assert.True(changedUnauth.RequiresReauthentication);
    }

    [Fact]
    public async Task ValidateAndChangePasswordAsync_CoversValidationWhitespaceSuccessErrorsAndCancellation()
    {
        var gateway = new FakeSettingsApiGateway { IsAuthenticated = true };
        var controller = new SettingsController(gateway);

        Assert.Equal(SettingsPasswordField.CurrentPassword, controller.ValidateChangePassword("  ", "NewPass1!", "NewPass1!").InvalidField);
        Assert.Equal(SettingsPasswordField.CurrentPassword, controller.ValidateChangePassword(new string('a', 129), "NewPass1!", "NewPass1!").InvalidField);
        Assert.Equal(SettingsPasswordField.NewPassword, controller.ValidateChangePassword("OldPass1!", "", "").InvalidField);
        Assert.Equal(SettingsPasswordField.NewPassword, controller.ValidateChangePassword("OldPass1!", new string('b', 129), new string('b', 129)).InvalidField);
        Assert.Equal(SettingsPasswordField.NewPassword, controller.ValidateChangePassword("SamePass1!", "SamePass1!", "SamePass1!").InvalidField);
        Assert.Equal(SettingsPasswordField.ConfirmPassword, controller.ValidateChangePassword("OldPass1!", "NewPass1!", "Mismatch1!").InvalidField);

        // Intentional leading/trailing whitespace must NOT be trimmed.
        gateway.ChangePasswordResult = new ChangePasswordResponseDto { Message = string.Empty };
        var okResult = await controller.ChangePasswordAsync(" OldPass1! ", " NewPass1! ", " NewPass1! ");
        Assert.True(okResult.Succeeded);
        Assert.True(okResult.RequiresReauthentication);
        Assert.Equal(" OldPass1! ", gateway.LastCurrentPassword);
        Assert.Equal(" NewPass1! ", gateway.LastNewPassword);
        Assert.Contains("Password changed successfully", okResult.Message);

        gateway.ChangePasswordException = new ApiClientException("Current password is incorrect.", 400);
        var wrongCurrent = await controller.ChangePasswordAsync("BadPass1!", "NewPass1!", "NewPass1!");
        Assert.False(wrongCurrent.Succeeded);
        Assert.Equal(SettingsPasswordField.CurrentPassword, wrongCurrent.FocusField);
        Assert.True(wrongCurrent.SelectFocusedFieldText);

        gateway.ChangePasswordException = new ApiClientException("Password lacks complexity.", 400);
        var badRequest = await controller.ChangePasswordAsync("OldPass1!", "weak", "weak");
        Assert.False(badRequest.Succeeded);
        Assert.Equal(SettingsPasswordField.NewPassword, badRequest.FocusField);
        Assert.False(badRequest.SelectFocusedFieldText);

        gateway.IsAuthenticated = false;
        gateway.ChangePasswordException = new ApiClientException("Unauthorized", 401);
        var expired = await controller.ChangePasswordAsync("OldPass1!", "NewPass1!", "NewPass1!");
        Assert.True(expired.SessionExpired);

        gateway.IsAuthenticated = true;
        gateway.ChangePasswordException = new Exception("Socket closed");
        var unexpected = await controller.ChangePasswordAsync("OldPass1!", "NewPass1!", "NewPass1!");
        Assert.False(unexpected.Succeeded);
        Assert.Contains("unexpected error", unexpected.Message, StringComparison.OrdinalIgnoreCase);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.ChangePasswordException = new OperationCanceledException(cts.Token);
        var canceled = await controller.ChangePasswordAsync("OldPass1!", "NewPass1!", "NewPass1!", cts.Token);
        Assert.True(canceled.WasCanceled);
    }

    private sealed class FakeSettingsApiGateway : ISettingsApiGateway
    {
        public event EventHandler? SessionChanged;
        public event EventHandler? SettingsChanged;

        public bool IsAuthenticated { get; set; }
        public AuthenticatedUserDto? CurrentUser { get; set; }
        public AuthenticatedCompanyDto? Company { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public int? DefaultCompanyDatabaseId { get; set; }
        public int? ActiveCompanyDatabaseId { get; set; }
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = [];
        public string BaseUrl { get; set; } = ApiConnectionSettings.DefaultHttpUrl;

        public Exception? SetActiveDatabaseException { get; set; }
        public TenantConnectionTestDto TestConnectionResult { get; set; } = new();
        public Exception? TestConnectionException { get; set; }
        public CurrentUserResponseDto CurrentUserResponse { get; set; } = new();
        public int? NextRefreshedActiveDatabaseId { get; set; }
        public Exception? GetCurrentUserException { get; set; }
        public ChangePasswordResponseDto ChangePasswordResult { get; set; } = new();
        public Exception? ChangePasswordException { get; set; }

        public string? LastCurrentPassword { get; private set; }
        public string? LastNewPassword { get; private set; }

        public void RaiseSessionChanged() => SessionChanged?.Invoke(this, EventArgs.Empty);
        public void RaiseSettingsChanged() => SettingsChanged?.Invoke(this, EventArgs.Empty);

        public void SetActiveCompanyDatabase(int companyDatabaseId)
        {
            if (SetActiveDatabaseException is not null)
            {
                throw SetActiveDatabaseException;
            }

            ActiveCompanyDatabaseId = companyDatabaseId;
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }

        public void UpdateFromCurrentUser(CurrentUserResponseDto currentUser)
        {
            CurrentUser = currentUser.User;
            Company = currentUser.Company;
            DefaultCompanyDatabaseId = currentUser.DefaultCompanyDatabaseId;
            TenantDatabases = currentUser.TenantDatabases;
            if (NextRefreshedActiveDatabaseId.HasValue)
            {
                ActiveCompanyDatabaseId = NextRefreshedActiveDatabaseId;
            }

            SessionChanged?.Invoke(this, EventArgs.Empty);
        }

        public void UpdateBaseUrl(string baseUrl)
        {
            BaseUrl = baseUrl;
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        public Task<TenantConnectionTestDto> TestTenantConnectionAsync(
            int? companyDatabaseId,
            CancellationToken cancellationToken)
        {
            if (TestConnectionException is not null)
            {
                throw TestConnectionException;
            }

            return Task.FromResult(TestConnectionResult);
        }

        public Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken)
        {
            if (GetCurrentUserException is not null)
            {
                throw GetCurrentUserException;
            }

            return Task.FromResult(CurrentUserResponse);
        }

        public Task<ChangePasswordResponseDto> ChangePasswordAsync(
            string currentPassword,
            string newPassword,
            CancellationToken cancellationToken)
        {
            LastCurrentPassword = currentPassword;
            LastNewPassword = newPassword;

            if (ChangePasswordException is not null)
            {
                throw ChangePasswordException;
            }

            return Task.FromResult(ChangePasswordResult);
        }
    }
}
