using RealEstate.api.Endpoints;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class PaginationAndSearchHelperTests
{
    [Fact]
    public void TryValidateAgendaPagination_UsesDefaults_WhenParametersAreOmitted()
    {
        var errors = new Dictionary<string, string>();

        var ok = FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page: null,
            pageSize: null,
            out var effectivePage,
            out var effectivePageSize,
            out var skipCount,
            errors);

        Assert.True(ok);
        Assert.Empty(errors);
        Assert.Equal(1, effectivePage);
        Assert.Equal(25, effectivePageSize);
        Assert.Equal(0, skipCount);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(1, 100, 0)]
    [InlineData(2, 25, 25)]
    [InlineData(5, 100, 400)]
    [InlineData(21_474_837, 100, 2_147_483_600)]
    public void TryValidateAgendaPagination_ComputesExpectedSkipWithinIntBounds(
        int page,
        int pageSize,
        int expectedSkip)
    {
        var errors = new Dictionary<string, string>();

        var ok = FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page,
            pageSize,
            out var effectivePage,
            out var effectivePageSize,
            out var skipCount,
            errors);

        Assert.True(ok);
        Assert.Empty(errors);
        Assert.Equal(page, effectivePage);
        Assert.Equal(pageSize, effectivePageSize);
        Assert.Equal(expectedSkip, skipCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void TryValidateAgendaPagination_RejectsInvalidPageValues(int page)
    {
        var errors = new Dictionary<string, string>();

        var ok = FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page,
            pageSize: 25,
            out _,
            out _,
            out var skipCount,
            errors);

        Assert.False(ok);
        Assert.Equal(0, skipCount);
        Assert.True(errors.ContainsKey("page"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(101)]
    [InlineData(int.MaxValue)]
    public void TryValidateAgendaPagination_RejectsInvalidOrOverMaxPageSize(int pageSize)
    {
        var errors = new Dictionary<string, string>();

        var ok = FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page: 1,
            pageSize,
            out _,
            out _,
            out var skipCount,
            errors);

        Assert.False(ok);
        Assert.Equal(0, skipCount);
        Assert.True(errors.ContainsKey("pageSize"));
    }

    [Theory]
    [InlineData(21_474_838, 100)]
    [InlineData(int.MaxValue, 2)]
    [InlineData(int.MaxValue, 25)]
    [InlineData(int.MaxValue, 100)]
    public void TryValidateAgendaPagination_Rejects64BitSkipOverflowAboveIntMaxValue(
        int page,
        int pageSize)
    {
        var errors = new Dictionary<string, string>();

        var ok = FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page,
            pageSize,
            out _,
            out _,
            out var skipCount,
            errors);

        Assert.False(ok);
        Assert.Equal(0, skipCount);
        Assert.True(errors.TryGetValue("page", out var pageError));
        Assert.Contains("too large", pageError, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0, 25, 0)]
    [InlineData(1, 25, 1)]
    [InlineData(25, 25, 1)]
    [InlineData(26, 25, 2)]
    [InlineData(100, 25, 4)]
    [InlineData(int.MaxValue, 1, int.MaxValue)]
    [InlineData(int.MaxValue, 25, 85_899_346)]
    [InlineData(int.MaxValue, 100, 21_474_837)]
    public void CalculateTotalPages_ComputesExactCountsWithoutAdditionOverflow(
        int totalCount,
        int pageSize,
        int expectedTotalPages)
    {
        var result = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, pageSize);

        Assert.Equal(expectedTotalPages, result);
    }

    [Theory]
    [InlineData("Alice", "Alice")]
    [InlineData("a%b", "a\\%b")]
    [InlineData("a_b", "a\\_b")]
    [InlineData("a[b]", "a\\[b]")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData(@"50%_off\[tag]", @"50\%\_off\\\[tag]")]
    public void EscapeLikePattern_EscapesSqlServerLikeWildcardCharacters(string raw, string expected)
    {
        var escaped = UserEndpoints.EscapeLikePattern(raw);

        Assert.Equal(expected, escaped);
    }
}
