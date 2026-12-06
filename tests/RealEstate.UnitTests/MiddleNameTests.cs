using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using RealEstate.api.Endpoints;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class MiddleNameTests
{
    [Theory]
    [InlineData("Juan", "Santos", "Reyes", "Juan Santos Reyes")]
    [InlineData("Juan", null, "Reyes", "Juan Reyes")]
    [InlineData("Juan", "", "Reyes", "Juan Reyes")]
    [InlineData("Juan", "   ", "Reyes", "Juan Reyes")]
    [InlineData("  Ana ", " Maria  ", " De Leon ", "Ana Maria De Leon")]
    public void PersonNameFormatter_FormatFullName_HandlesOptionalMiddleNameWithoutExtraSpaces(
        string? first,
        string? middle,
        string? last,
        string expected)
    {
        Assert.Equal(expected, PersonNameFormatter.FormatFullName(first, middle, last));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Santos  ", "Santos")]
    public void PersonNameFormatter_NormalizeOptionalName_TrimsOrReturnsNull(string? raw, string? expected)
    {
        Assert.Equal(expected, PersonNameFormatter.NormalizeOptionalName(raw));
    }

    [Fact]
    public void MasterCrmModel_ConfiguresApplicationUserMiddleNameAsNullableMax100()
    {
        var options = new DbContextOptionsBuilder<MasterCRMdbContext>()
            .UseSqlServer("Server=localhost;Database=ModelInspectionOnly;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        using var db = new MasterCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;
        var userEntity = designModel.FindEntityType(typeof(ApplicationUser));
        Assert.NotNull(userEntity);

        var prop = userEntity!.FindProperty(nameof(ApplicationUser.MiddleName));
        Assert.NotNull(prop);
        Assert.True(prop!.IsNullable);
        Assert.Equal(100, prop.GetMaxLength());
    }

    [Fact]
    public void TenantCrmModel_ConfiguresLeadAndCustomerMiddleNameAsNullableMax100()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=localhost;Database=ModelInspectionOnly;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var designModel = db.GetService<IDesignTimeModel>().Model;

        foreach (var entityType in new[] { typeof(Lead), typeof(Customer) })
        {
            var meta = designModel.FindEntityType(entityType);
            Assert.NotNull(meta);

            var prop = meta!.FindProperty("MiddleName");
            Assert.NotNull(prop);
            Assert.True(prop!.IsNullable);
            Assert.Equal(100, prop.GetMaxLength());
        }
    }

    [Fact]
    public void UserEndpoints_ValidateProfileAndRoleFields_NormalizesAndValidatesMiddleName()
    {
        var method = typeof(UserEndpoints).GetMethod(
            "ValidateProfileAndRoleFields",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        // Blank MiddleName normalizes to null without error.
        object?[] validArgs = ["Juan", "   ", "Reyes", "juan@example.com", null, AppRoles.Agent, null, null, null, null, null, null];
        var blankErrors = Assert.IsType<Dictionary<string, string>>(method!.Invoke(null, validArgs));
        Assert.Empty(blankErrors);
        Assert.Null(validArgs[7]);

        // Trimmed MiddleName is preserved.
        object?[] trimmedArgs = ["Juan", "  Santos ", "Reyes", "juan@example.com", null, AppRoles.Agent, null, null, null, null, null, null];
        var trimmedErrors = Assert.IsType<Dictionary<string, string>>(method.Invoke(null, trimmedArgs));
        Assert.Empty(trimmedErrors);
        Assert.Equal("Santos", trimmedArgs[7]);

        // Over 100 chars fails validation on MiddleName.
        object?[] tooLongArgs = ["Juan", new string('M', 101), "Reyes", "juan@example.com", null, AppRoles.Agent, null, null, null, null, null, null];
        var tooLongErrors = Assert.IsType<Dictionary<string, string>>(method.Invoke(null, tooLongArgs));
        Assert.True(tooLongErrors.ContainsKey("MiddleName"));
    }

    [Fact]
    public void LeadEndpoints_ValidateLeadInput_NormalizesAndValidatesMiddleName()
    {
        var method = typeof(LeadEndpoints).GetMethod(
            "ValidateLeadInput",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        // Blank MiddleName normalizes to null cleanly.
        var (blankInput, blankErrors) = InvokeValidateLeadInput(method!, "   ");
        Assert.Empty(blankErrors);
        Assert.NotNull(blankInput);
        var middleProp = blankInput!.GetType().GetProperty("MiddleName");
        Assert.NotNull(middleProp);
        Assert.Null(middleProp!.GetValue(blankInput));

        // Valid trimmed MiddleName is preserved.
        var (validInput, validErrors) = InvokeValidateLeadInput(method!, "  Mercado  ");
        Assert.Empty(validErrors);
        Assert.NotNull(validInput);
        Assert.Equal("Mercado", middleProp.GetValue(validInput));

        // Over 100 chars fails validation on MiddleName.
        var (badInput, badErrors) = InvokeValidateLeadInput(method!, new string('L', 101));
        Assert.Null(badInput);
        Assert.True(badErrors.ContainsKey("MiddleName"));
    }

    private static (object? Input, Dictionary<string, string> Errors) InvokeValidateLeadInput(
        MethodInfo method,
        string? rawMiddleName)
    {
        object? result = method.Invoke(null, new object?[]
        {
            LeadTypes.Buyer,
            "Clarissa",
            rawMiddleName,
            "Villanueva",
            "clarissa@example.test",
            null,
            LeadStatuses.New,
            null,
            null,
            "agent-01"
        });

        Assert.NotNull(result);
        var input = result!.GetType().GetField("Item1")!.GetValue(result);
        var errors = (Dictionary<string, string>)result.GetType().GetField("Item2")!.GetValue(result)!;
        return (input, errors);
    }
}
