using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class TenantCredentialKeyValidatorTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("Z")]
    [InlineData("0")]
    [InlineData("Tenant_1")]
    [InlineData("tenant-db-01")]
    [InlineData("Company_Alpha-Prod_2026")]
    public void IsValid_ReturnsTrue_ForAllowedCharactersAndLengths(string credentialKey)
    {
        Assert.True(TenantCredentialKeyValidator.IsValid(credentialKey));
    }

    [Fact]
    public void IsValid_ReturnsTrue_AtExactMinimumAndMaximumLengths()
    {
        var minKey = "A";
        var maxKey = new string('K', TenantCredentialKeyValidator.MaxLength);

        Assert.True(TenantCredentialKeyValidator.IsValid(minKey));
        Assert.True(TenantCredentialKeyValidator.IsValid(maxKey));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("   \r\n  ")]
    public void IsValid_ReturnsFalse_ForNullEmptyOrWhitespace(string? credentialKey)
    {
        Assert.False(TenantCredentialKeyValidator.IsValid(credentialKey));
    }

    [Fact]
    public void IsValid_ReturnsFalse_WhenLengthExceedsMaximum()
    {
        var overlongKey = new string('a', TenantCredentialKeyValidator.MaxLength + 1);

        Assert.False(TenantCredentialKeyValidator.IsValid(overlongKey));
    }

    [Theory]
    [InlineData("Tenant:Key")]
    [InlineData("TenantCredentials:Company1")]
    [InlineData("Tenant.Key")]
    [InlineData("../Tenant")]
    [InlineData("Tenant/Key")]
    [InlineData("Tenant\\Key")]
    [InlineData("..\\..\\secrets")]
    [InlineData("Tenant Key")]
    [InlineData(" LeadingSpace")]
    [InlineData("TrailingSpace ")]
    [InlineData("Key\nLine2")]
    [InlineData("Key\rLine2")]
    [InlineData("Key\r\nLine2")]
    [InlineData("Key$1")]
    [InlineData("Key;Drop")]
    [InlineData("Tenánt")]
    public void IsValid_ReturnsFalse_ForPathTraversalWhitespaceAndNonAsciiOrSpecialCharacters(string credentialKey)
    {
        Assert.False(TenantCredentialKeyValidator.IsValid(credentialKey));
    }
}
