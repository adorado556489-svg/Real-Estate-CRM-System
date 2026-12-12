using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class AgentsUsersControllerTests
{
    private sealed class FakeAgentsUsersApiGateway : IAgentsUsersApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "admin-1",
            FirstName = "Alex",
            LastName = "Reyes",
            Email = "alex@tenant.test",
            Role = AppRoles.Admin,
        };
        public AuthenticatedCompanyDto? Company { get; set; } = new()
        {
            CompanyId = 1,
            CompanyName = "TenantCRM_A",
        };

        public Func<CompanyUsersQuery?, CancellationToken, Task<List<CompanyUserDto>>>? OnGetUsersAsync { get; set; }
        public Func<string, CancellationToken, Task<CompanyUserDto>>? OnGetUserAsync { get; set; }
        public Func<CreateUserDto, CancellationToken, Task<CompanyUserDto>>? OnCreateUserAsync { get; set; }
        public Func<string, UpdateUserDto, CancellationToken, Task<CompanyUserDto>>? OnUpdateUserAsync { get; set; }
        public Func<string, bool, CancellationToken, Task<CompanyUserDto>>? OnUpdateStatusAsync { get; set; }
        public Func<string, AdminResetPasswordDto, CancellationToken, Task<AdminResetPasswordResponseDto>>? OnResetPasswordAsync { get; set; }
        public Func<string, CancellationToken, Task<CompanyUserDto>>? OnUnlockUserAsync { get; set; }
        public Func<CancellationToken, Task<CurrentUserResponseDto>>? OnGetCurrentUserAsync { get; set; }
        public Action<CurrentUserResponseDto>? OnUpdateSession { get; set; }

        public Task<List<CompanyUserDto>> GetCompanyUsersAsync(
            CompanyUsersQuery? query,
            CancellationToken cancellationToken) =>
            OnGetUsersAsync is not null
                ? OnGetUsersAsync(query, cancellationToken)
                : Task.FromResult(new List<CompanyUserDto>());

        public Task<CompanyUserDto> GetCompanyUserAsync(
            string userId,
            CancellationToken cancellationToken) =>
            OnGetUserAsync is not null
                ? OnGetUserAsync(userId, cancellationToken)
                : Task.FromResult(new CompanyUserDto { Id = userId });

        public Task<CompanyUserDto> CreateCompanyUserAsync(
            CreateUserDto request,
            CancellationToken cancellationToken) =>
            OnCreateUserAsync is not null
                ? OnCreateUserAsync(request, cancellationToken)
                : Task.FromResult(new CompanyUserDto { Id = "u-new", FirstName = request.FirstName, LastName = request.LastName, Email = request.Email, Role = request.Role, IsActive = true });

        public Task<CompanyUserDto> UpdateCompanyUserAsync(
            string userId,
            UpdateUserDto request,
            CancellationToken cancellationToken) =>
            OnUpdateUserAsync is not null
                ? OnUpdateUserAsync(userId, request, cancellationToken)
                : Task.FromResult(new CompanyUserDto { Id = userId, FirstName = request.FirstName, LastName = request.LastName, Email = request.Email, Role = request.Role, IsActive = true });

        public Task<CompanyUserDto> UpdateCompanyUserStatusAsync(
            string userId,
            bool isActive,
            CancellationToken cancellationToken) =>
            OnUpdateStatusAsync is not null
                ? OnUpdateStatusAsync(userId, isActive, cancellationToken)
                : Task.FromResult(new CompanyUserDto { Id = userId, FirstName = "Updated", LastName = "User", Email = "u@test", Role = AppRoles.Agent, IsActive = isActive });

        public Task<AdminResetPasswordResponseDto> ResetCompanyUserPasswordAsync(
            string userId,
            AdminResetPasswordDto request,
            CancellationToken cancellationToken) =>
            OnResetPasswordAsync is not null
                ? OnResetPasswordAsync(userId, request, cancellationToken)
                : Task.FromResult(new AdminResetPasswordResponseDto { Message = "Password reset complete." });

        public Task<CompanyUserDto> UnlockCompanyUserAsync(
            string userId,
            CancellationToken cancellationToken) =>
            OnUnlockUserAsync is not null
                ? OnUnlockUserAsync(userId, cancellationToken)
                : Task.FromResult(new CompanyUserDto { Id = userId, FirstName = "Unlocked", LastName = "User", Email = "u@test", Role = AppRoles.Agent, IsActive = true });

        public Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken) =>
            OnGetCurrentUserAsync is not null
                ? OnGetCurrentUserAsync(cancellationToken)
                : Task.FromResult(new CurrentUserResponseDto());

        public void UpdateSessionFromCurrentUser(CurrentUserResponseDto currentUser) =>
            OnUpdateSession?.Invoke(currentUser);
    }

    private static CompanyUserDto MakeUser(
        string id,
        string first = "Jamie",
        string last = "Cruz",
        string email = "jamie@tenant.test",
        string role = AppRoles.Agent,
        bool isActive = true,
        bool isLockedOut = false,
        int accessFailed = 0) =>
        new()
        {
            Id = id,
            CompanyId = 1,
            FirstName = first,
            LastName = last,
            Email = email,
            Role = role,
            IsActive = isActive,
            IsLockedOut = isLockedOut,
            AccessFailedCount = accessFailed,
        };

    [Fact]
    public void SubtitleFilterOptionsAndSelfDetection_ReturnExpectedValues()
    {
        var controller = new AgentsUsersController(new FakeAgentsUsersApiGateway());

        Assert.Equal("TenantCRM_A — Manage company user accounts, roles, access status, and lockouts", controller.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_A", controller.GetCompanyDisplayName());
        Assert.True(controller.IsCurrentUser("admin-1"));
        Assert.False(controller.IsCurrentUser("agent-1"));

        var roles = controller.GetRoleFilterOptions();
        Assert.Equal(3, roles.Count);
        Assert.Null(roles[0].ApiRole);
        Assert.Equal(AppRoles.Admin, roles[1].ApiRole);
        Assert.Equal(AppRoles.Agent, roles[2].ApiRole);

        var statuses = controller.GetStatusFilterOptions();
        Assert.Equal(3, statuses.Count);
        Assert.Null(statuses[0].IsActive);
        Assert.True(statuses[1].IsActive);
        Assert.False(statuses[2].IsActive);
    }

    [Fact]
    public async Task LoadUsersAsync_GuardsNonAdminFiltersSearchAndUpdatesCachedUser()
    {
        var nonAdminController = new AgentsUsersController(new FakeAgentsUsersApiGateway { IsAdmin = false });
        var denied = await nonAdminController.LoadUsersAsync();
        Assert.False(denied.Succeeded);

        CompanyUsersQuery? captured = null;
        var gateway = new FakeAgentsUsersApiGateway
        {
            IsAdmin = true,
            OnGetUsersAsync = (q, _) =>
            {
                captured = q;
                return Task.FromResult(new List<CompanyUserDto>
                {
                    MakeUser("admin-1", "Alex", "Reyes", "alex@tenant.test", AppRoles.Admin, isActive: true),
                    MakeUser("ag-1", "Locked", "Agent", "locked@tenant.test", AppRoles.Agent, isActive: true, isLockedOut: true, accessFailed: 5),
                });
            },
        };

        var controller = new AgentsUsersController(gateway);
        var loaded = await controller.LoadUsersAsync(new CompanyUsersQuery { Role = AppRoles.Agent, IsActive = true });

        Assert.True(loaded.Succeeded);
        Assert.NotNull(captured);
        Assert.Equal(AppRoles.Agent, captured!.Role);
        Assert.True(captured.IsActive);

        Assert.Single(controller.FilterUsers("Locked Out"));
        Assert.Equal(2, controller.FilterUsers(null).Count);

        var refreshedUser = MakeUser("ag-1", "Unlocked", "Agent", "locked@tenant.test", AppRoles.Agent, isActive: true, isLockedOut: false);
        Assert.True(controller.TryUpdateCachedUser(refreshedUser));
        Assert.Equal("Unlocked Agent", controller.Users[1].DisplayName);
    }

    [Fact]
    public async Task EvaluateActionStateAndMutations_EnforceSelfDeactivationLockoutAndUnlock()
    {
        var adminUser = MakeUser("admin-1", "Alex", "Reyes", "alex@tenant.test", AppRoles.Admin, isActive: true);
        var lockedAgent = MakeUser("ag-1", "Mia", "Tan", "mia@tenant.test", AppRoles.Agent, isActive: true, isLockedOut: true, accessFailed: 5);

        var gateway = new FakeAgentsUsersApiGateway
        {
            OnGetUsersAsync = (_, _) => Task.FromResult(new List<CompanyUserDto> { adminUser, lockedAgent }),
            OnUpdateStatusAsync = (id, active, _) => Task.FromResult(MakeUser(id, "Mia", "Tan", "mia@tenant.test", AppRoles.Agent, isActive: active)),
            OnUnlockUserAsync = (id, _) => Task.FromResult(MakeUser(id, "Mia", "Tan", "mia@tenant.test", AppRoles.Agent, isActive: true, isLockedOut: false, accessFailed: 0)),
        };

        var controller = new AgentsUsersController(gateway);
        await controller.LoadUsersAsync();

        var selfState = controller.EvaluateActionState(adminUser, isBusy: false, unfilteredView: true);
        Assert.False(selfState.CanDeactivate);
        Assert.Contains("self-demotion", selfState.ActionHint, StringComparison.OrdinalIgnoreCase);

        var selfDeactivate = await controller.ChangeUserStatusAsync(adminUser, activate: false);
        Assert.False(selfDeactivate.Succeeded);
        Assert.Contains("own account", selfDeactivate.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var lockedState = controller.EvaluateActionState(lockedAgent, isBusy: false);
        Assert.True(lockedState.CanDeactivate);
        Assert.True(lockedState.CanUnlock);
        Assert.True(lockedState.CanResetPassword);

        var deactivated = await controller.ChangeUserStatusAsync(lockedAgent, activate: false);
        Assert.True(deactivated.Succeeded);
        Assert.False(deactivated.User!.IsActive);

        var unlocked = await controller.UnlockUserAsync(lockedAgent);
        Assert.True(unlocked.Succeeded);
        Assert.False(unlocked.User!.IsLockedOut);
    }

    [Fact]
    public async Task CreateUpdateResetPasswordAndSelfSessionRefresh_WorkAndPropagateErrors()
    {
        bool sessionUpdated = false;
        var apiError = new ApiClientException("Duplicate email", 409);

        var gateway = new FakeAgentsUsersApiGateway
        {
            OnCreateUserAsync = (_, _) => throw apiError,
            OnUpdateUserAsync = (id, req, _) => Task.FromResult(MakeUser(id, req.FirstName, req.LastName, req.Email, req.Role)),
            OnGetCurrentUserAsync = _ => Task.FromResult(new CurrentUserResponseDto()),
            OnUpdateSession = _ => sessionUpdated = true,
            OnResetPasswordAsync = (_, req, _) => Task.FromResult(new AdminResetPasswordResponseDto
            {
                Message = $"Reset ok ({req.NewPassword.Length})",
            }),
        };

        var controller = new AgentsUsersController(gateway);

        var createFail = await controller.CreateUserAsync(new CreateUserDto { FirstName = "A", LastName = "B", Email = "dup@t.co", Password = "Password!1", Role = AppRoles.Agent });
        Assert.False(createFail.Succeeded);
        Assert.Same(apiError, createFail.ApiError);

        var updateSelf = await controller.UpdateUserAsync("admin-1", new UpdateUserDto { FirstName = "Alex", LastName = "Updated", Email = "alex@tenant.test", Role = AppRoles.Admin });
        Assert.True(updateSelf.Succeeded);

        await controller.RefreshCurrentUserSessionIfSelfAsync("admin-1");
        Assert.True(sessionUpdated);

        var reset = await controller.ResetUserPasswordAsync("ag-1", new AdminResetPasswordDto { NewPassword = "NewPassword!1" });
        Assert.True(reset.Succeeded);
        Assert.Equal("Reset ok (13)", reset.Message);

        gateway.IsAuthenticated = false;
        gateway.OnGetUserAsync = (_, _) => throw new ApiClientException("Unauthorized", 401);
        var expired = await controller.LoadUserDetailsAsync("ag-1");
        Assert.True(expired.SessionExpired);
    }
}
