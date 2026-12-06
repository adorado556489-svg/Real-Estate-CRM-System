using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RealEstate.api.Seeding;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class RealisticTenantSeederTests
{
    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "RealEstate.api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData(new[] { "--seed-realistic-crm" }, true)]
    [InlineData(new[] { "--SEED-REALISTIC-CRM", "--dry-run" }, true)]
    [InlineData(new[] { "--seed-dev-tenant" }, false)]
    [InlineData(new string[0], false)]
    public void IsSeedInvocation_DetectsExplicitFlagOnly(string[] args, bool expected)
    {
        Assert.Equal(expected, RealisticTenantSeederCli.IsSeedInvocation(args));
        Assert.False(RealisticTenantSeederCli.IsSeedInvocation(null));
    }

    [Fact]
    public void TryParseAndValidateArguments_AcceptsValidFlagsWithAndWithoutDryRun()
    {
        var liveArgs = new[]
        {
            "--seed-realistic-crm",
            "--company-code", "COMP-TEST-002",
            "--database-name", "TenantCRM_A"
        };

        Assert.True(RealisticTenantSeederCli.TryParseAndValidateArguments(liveArgs, out var liveOptions, out var liveErrors));
        Assert.Empty(liveErrors);
        Assert.NotNull(liveOptions);
        Assert.Equal("COMP-TEST-002", liveOptions!.CompanyCode);
        Assert.Equal("TenantCRM_A", liveOptions.DatabaseName);
        Assert.False(liveOptions.DryRun);

        var dryArgs = new[]
        {
            "--seed-realistic-crm",
            "--company-code=COMP-TEST-002",
            "--database-name=TenantCRM_A",
            "--dry-run"
        };

        Assert.True(RealisticTenantSeederCli.TryParseAndValidateArguments(dryArgs, out var dryOptions, out var dryErrors));
        Assert.Empty(dryErrors);
        Assert.True(dryOptions!.DryRun);
    }

    [Theory]
    [InlineData("--company-code", "OTHER-COMP", "--database-name", "TenantCRM_A")]
    [InlineData("--company-code", "COMP-TEST-002", "--database-name", "MasterCRM")]
    [InlineData("--company-code", "COMP-TEST-002", "--unknown-flag", "1")]
    public void TryParseAndValidateArguments_RejectsUnsafeOrInvalidTargets(params string[] extraArgs)
    {
        var args = new[] { "--seed-realistic-crm" }.Concat(extraArgs).ToArray();
        Assert.False(RealisticTenantSeederCli.TryParseAndValidateArguments(args, out var options, out var errors));
        Assert.Null(options);
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task RunAsync_RejectsNonDevelopmentEnvironmentsAndSecretFlags(string envName)
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await RealisticTenantSeederCli.RunAsync(
            ["--seed-realistic-crm", "--company-code", "COMP-TEST-002", "--database-name", "TenantCRM_A"],
            provider,
            new FakeHostEnvironment(envName),
            stdout,
            stderr);

        Assert.Equal(1, exitCode);
        Assert.Contains("Development", stderr.ToString(), StringComparison.OrdinalIgnoreCase);

        using var secretErr = new StringWriter();
        var secretExit = await RealisticTenantSeederCli.RunAsync(
            ["--seed-realistic-crm", "--password", "plain"],
            provider,
            new FakeHostEnvironment("Development"),
            stdout,
            secretErr);

        Assert.Equal(1, secretExit);
        Assert.Contains("Security error", secretErr.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TrySelectSeedActors_SelectsEarliestFiveAgentsByCreatedAtAndId_AndLeavesSixthUntouched()
    {
        var baseUtc = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        var principals = new List<RealisticTenantSeederService.MasterPrincipalRecord>
        {
            // Out-of-order insertion to verify explicit ordering by (CreatedAt, UserId)
            new("agent-06-newest", "agent6@test.invalid", baseUtc.AddDays(4), [AppRoles.Agent]),
            new("agent-03-same-ts-b", "agent3b@test.invalid", baseUtc.AddDays(1), [AppRoles.Agent]),
            new("agent-01-earliest", "agent1@test.invalid", baseUtc.AddHours(2), [AppRoles.Agent]),
            new("admin-01", "admin@test.invalid", baseUtc, [AppRoles.Admin]),
            new("agent-04", "agent4@test.invalid", baseUtc.AddDays(2), [AppRoles.Agent]),
            new("agent-02-same-ts-a", "agent2a@test.invalid", baseUtc.AddDays(1), [AppRoles.Agent]),
            new("agent-05", "agent5@test.invalid", baseUtc.AddDays(3), [AppRoles.Agent])
        };

        var ok = RealisticTenantSeederService.TrySelectSeedActors(principals, out var selected, out var error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.NotNull(selected);
        Assert.Equal("admin-01", selected!.AdminUserId);
        Assert.Equal(6, selected.TotalActiveAgentsFound);
        Assert.Equal(5, selected.AssignedAgents.Count);
        Assert.Equal(
            [
                "agent-01-earliest",
                "agent-02-same-ts-a",
                "agent-03-same-ts-b",
                "agent-04",
                "agent-05"
            ],
            selected.AssignedAgents.Select(a => a.UserId).ToArray());
        Assert.DoesNotContain(selected.AssignedAgents, a => a.UserId == "agent-06-newest");
    }

    [Fact]
    public void TrySelectSeedActors_RejectsMissingAdminOrFewerThanFiveAgents()
    {
        var baseUtc = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        var noAdmin = Enumerable.Range(1, 5)
            .Select(i => new RealisticTenantSeederService.MasterPrincipalRecord($"agent-{i}", $"a{i}@test.invalid", baseUtc.AddHours(i), [AppRoles.Agent]))
            .ToList();

        Assert.False(RealisticTenantSeederService.TrySelectSeedActors(noAdmin, out _, out var noAdminErr));
        Assert.Contains("Admin", noAdminErr, StringComparison.OrdinalIgnoreCase);

        var fourAgents = new List<RealisticTenantSeederService.MasterPrincipalRecord>
        {
            new("admin-1", "admin@test.invalid", baseUtc, [AppRoles.Admin]),
            new("agent-1", "a1@test.invalid", baseUtc.AddHours(1), [AppRoles.Agent]),
            new("agent-2", "a2@test.invalid", baseUtc.AddHours(2), [AppRoles.Agent]),
            new("agent-3", "a3@test.invalid", baseUtc.AddHours(3), [AppRoles.Agent]),
            new("agent-4", "a4@test.invalid", baseUtc.AddHours(4), [AppRoles.Agent])
        };

        Assert.False(RealisticTenantSeederService.TrySelectSeedActors(fourAgents, out _, out var fewAgentsErr));
        Assert.Contains("Agents", fewAgentsErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateBatchState_DistinguishesNotSeeded_AlreadySeeded_AndIncompleteStates()
    {
        var (notSeededState, notSeededDiag) = RealisticTenantSeederService.EvaluateBatchState(
            new RealisticTenantSeederService.BatchMarkerSnapshot(0, 0, 0));
        Assert.Equal(RealisticTenantSeederService.BatchSeedState.NotSeeded, notSeededState);
        Assert.Empty(notSeededDiag);

        var (alreadyState, alreadyDiag) = RealisticTenantSeederService.EvaluateBatchState(
            new RealisticTenantSeederService.BatchMarkerSnapshot(
                RealisticTenantSeederService.ExpectedPaymentMarkerCount,
                RealisticTenantSeederService.ExpectedCommissionMarkerCount,
                RealisticTenantSeederService.ExpectedLeadMarkerCount));
        Assert.Equal(RealisticTenantSeederService.BatchSeedState.AlreadySeeded, alreadyState);
        Assert.Empty(alreadyDiag);

        var (partialState, partialDiag) = RealisticTenantSeederService.EvaluateBatchState(
            new RealisticTenantSeederService.BatchMarkerSnapshot(16, 0, 30));
        Assert.Equal(RealisticTenantSeederService.BatchSeedState.IncompleteOrInconsistent, partialState);
        Assert.Equal(3, partialDiag.Count);
    }
}
