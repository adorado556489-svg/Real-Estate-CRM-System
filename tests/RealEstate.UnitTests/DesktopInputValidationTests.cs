using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class DesktopInputValidationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void ValidateRequiredText_RejectsBlankInput(string? raw)
    {
        bool ok = InputValidation.ValidateRequiredText(raw, "Title", 50, out _, out string? error);
        Assert.False(ok);
        Assert.Equal("Title is required.", error);
    }

    [Fact]
    public void ValidateRequiredText_RejectsControlCharsAndEnforcesMaxLength()
    {
        Assert.False(InputValidation.ValidateRequiredText("Line1\nLine2", "Title", 50, out _, out string? nlError, allowMultiline: false));
        Assert.Contains("control characters", nlError, StringComparison.OrdinalIgnoreCase);

        Assert.True(InputValidation.ValidateRequiredText("Line1\r\nLine2", "Notes", 50, out string trimmedMultiline, out _, allowMultiline: true));
        Assert.Equal("Line1\r\nLine2", trimmedMultiline);

        Assert.False(InputValidation.ValidateRequiredText("Bad\0Char", "Notes", 50, out _, out string? nullByteErr, allowMultiline: true));
        Assert.Contains("control characters", nullByteErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(InputValidation.ValidateRequiredText(new string('A', 51), "Code", 50, out _, out string? maxErr));
        Assert.Contains("cannot exceed 50 characters", maxErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateOptionalText_NormalizesWhitespaceToNull()
    {
        Assert.True(InputValidation.ValidateOptionalText("   ", "Notes", 100, out string? trimmed, out string? error, allowMultiline: true));
        Assert.Null(trimmed);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("Juan Dela Cruz", true)]
    [InlineData("O'Connor-Smith Jr.", true)]
    [InlineData("Ana Maria III", true)]
    [InlineData("Ana Maria, III", false)]
    [InlineData("", false)]
    [InlineData("John@Doe", false)]
    [InlineData("123456", false)]
    public void ValidatePersonName_ValidatesCharactersAndDigits(string raw, bool expected)
    {
        bool ok = InputValidation.ValidatePersonName(raw, "Full Name", 100, out _, out _);
        Assert.Equal(expected, ok);
    }

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("   ", true, null)]
    [InlineData("Santos", true, "Santos")]
    [InlineData("  De la Cruz ", true, "De la Cruz")]
    [InlineData("M.", true, "M.")]
    [InlineData("123", false, null)]
    [InlineData("Santos@Home", false, null)]
    public void ValidateOptionalPersonName_AllowsBlankAndValidatesProvidedValue(string? raw, bool expected, string? expectedTrimmed)
    {
        bool ok = InputValidation.ValidateOptionalPersonName(raw, "Middle Name", 100, out string? trimmed, out string? error);
        Assert.Equal(expected, ok);
        Assert.Equal(expectedTrimmed, trimmed);
        if (expected)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotNull(error);
        }
    }

    [Fact]
    public void ValidateOptionalPersonName_RejectsOverMaxLength()
    {
        bool ok = InputValidation.ValidateOptionalPersonName(new string('A', 101), "Middle Name", 100, out string? trimmed, out string? error);
        Assert.False(ok);
        Assert.Null(trimmed);
        Assert.Contains("cannot exceed 100 characters", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Juan", "Santos", "Reyes", "Juan Santos Reyes")]
    [InlineData("Juan", null, "Reyes", "Juan Reyes")]
    [InlineData("Juan", "   ", "Reyes", "Juan Reyes")]
    [InlineData("  Juan ", "  Maria ", " Dela Cruz ", "Juan Maria Dela Cruz")]
    [InlineData(null, "Middle", "Last", "Middle Last")]
    public void FormatFullName_JoinsNonBlankNamePartsWithSingleSpace(string? first, string? middle, string? last, string expected)
    {
        Assert.Equal(expected, InputValidation.FormatFullName(first, middle, last));
    }

    [Theory]
    [InlineData("agent@example.com", true)]
    [InlineData("agent.one+crm@sub.domain.ph", true)]
    [InlineData("a@b", false)]
    [InlineData("agent@@example.com", false)]
    [InlineData("agent@example..com", false)]
    [InlineData("agent @example.com", false)]
    [InlineData("agent@example.c", false)]
    [InlineData("agent@example.123", false)]
    public void ValidateEmail_RejectsMalformedAddressesAndRequiresTld(string raw, bool expected)
    {
        bool ok = InputValidation.ValidateEmail(raw, "Email", required: true, out string? normalized, out _);
        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.Equal(raw, normalized);
        }
    }

    [Fact]
    public void ValidateEmail_IdentityUsernameChecksLocalPartRules()
    {
        Assert.True(InputValidation.ValidateEmail("user!tag@example.com", "Email", required: true, out _, out _, forIdentityUsername: false));
        Assert.False(InputValidation.ValidateEmail("user!tag@example.com", "Email", required: true, out _, out _, forIdentityUsername: true));
        Assert.True(InputValidation.ValidateEmail("user.name_1+crm@example.com", "Email", required: true, out _, out _, forIdentityUsername: true));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("+63 917 123 4567", true)]
    [InlineData("+63 (917) 123-4567", true)]
    [InlineData("(02) 8123-4567", true)]
    [InlineData("n/a", false)]
    [InlineData("12345", false)]
    [InlineData("123+4567", false)]
    [InlineData("(+63) 917-123-4567", false)]
    [InlineData("() 1234567", false)]
    public void ValidateOptionalPhone_EnforcesFormatAndDigitCount(string? raw, bool expected)
    {
        bool ok = InputValidation.ValidateOptionalPhone(raw, "Phone", 30, out _, out _);
        Assert.Equal(expected, ok);
    }

    [Theory]
    [InlineData("Str0ng!Pass", true)]
    [InlineData("Abc1!", false)]
    [InlineData("lowercase1!", false)]
    [InlineData("UPPERCASE1!", false)]
    [InlineData("NoDigitsHere!", false)]
    [InlineData("NoSpecialChar1", false)]
    public void ValidateIdentityPassword_EnforcesPolicyAndConfirmation(string password, bool expected)
    {
        bool ok = InputValidation.ValidateIdentityPassword(password, password, "Password", out _, out _);
        Assert.Equal(expected, ok);

        bool mismatch = InputValidation.ValidateIdentityPassword("Str0ng!Pass", "Different1!", "Password", out _, out string? confirmErr);
        Assert.False(mismatch);
        Assert.Equal("Password confirmation does not match.", confirmErr);
    }

    [Theory]
    [InlineData("250000", true, 250000)]
    [InlineData("250,000.50", true, 250000.50)]
    [InlineData("₱ 1,500,000.25", true, 1500000.25)]
    [InlineData("PHP 4500000", true, 4500000)]
    [InlineData("0", false, 0)]
    [InlineData("-100", false, 0)]
    [InlineData("100.123", false, 0)]
    [InlineData("abc", false, 0)]
    public void TryParsePositiveMoney_ValidatesRangeFormatAndScale(string raw, bool expected, double expectedDouble)
    {
        bool ok = InputValidation.TryParsePositiveMoney(raw, "Amount", required: true, out decimal? parsed, out _);
        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.Equal((decimal)expectedDouble, parsed);
        }
    }

    [Fact]
    public void TryParsePositiveMoney_RespectsMaxDecimal18_2AndCustomMax()
    {
        Assert.False(InputValidation.TryParsePositiveMoney("99999999999999999.99", "Price", required: true, out _, out _));
        Assert.True(InputValidation.TryParsePositiveMoney("9999999999999999.99", "Price", required: true, out decimal? maxValid, out _));
        Assert.Equal(InputValidation.MaxMoneyDecimal18_2, maxValid);

        Assert.False(InputValidation.TryParsePositiveMoney("5000", "Payment", required: true, out _, out _, maxAllowed: 4000m));
    }

    [Theory]
    [InlineData("5", true, 5)]
    [InlineData("3.25%", true, 3.25)]
    [InlineData("2.1255", true, 2.1255)]
    [InlineData("100", true, 100)]
    [InlineData("0", false, 0)]
    [InlineData("100.01", false, 0)]
    [InlineData("3.12345", false, 0)]
    [InlineData("3,5", false, 0)]
    [InlineData("-1", false, 0)]
    public void TryParseCommissionRatePercent_EnforcesBoundsAndFourDecimals(string raw, bool expected, double expectedDouble)
    {
        bool ok = InputValidation.TryParseCommissionRatePercent(raw, "Commission Rate", out decimal parsed, out _);
        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.Equal((decimal)expectedDouble, parsed);
        }
    }

    [Fact]
    public void ValidateDateHelpers_ValidateOrderRangeAndNonFutureUtc()
    {
        var d1 = new DateOnly(2026, 5, 10);
        var d2 = new DateOnly(2026, 5, 5);
        Assert.False(InputValidation.ValidateDateOrder(d1, d2, "Start", "End", out _));
        Assert.True(InputValidation.ValidateDateOrder(d2, d1, "Start", "End", out _));

        Assert.False(InputValidation.ValidateDateRange(d2, d1, null, "Payout Date", out _));
        Assert.True(InputValidation.ValidateDateRange(d1, d2, d1, "Payout Date", out _));

        Assert.False(InputValidation.ValidateNonFutureUtc(new DateTime(1899, 12, 31), "Date", out _, out _));
        Assert.False(InputValidation.ValidateNonFutureUtc(DateTime.Now.AddDays(1), "Date", out _, out _));
        Assert.True(InputValidation.ValidateNonFutureUtc(DateTime.Now.AddMinutes(-5), "Date", out _, out _));

        DateTime minClamp = InputValidation.SafeDateTimeForPicker(new DateTime(1600, 1, 1));
        Assert.Equal(new DateTime(1753, 1, 1), minClamp);
    }
}
