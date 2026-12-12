using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class RecordCodeGenerationTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc.ToUniversalTime();

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow.ToUniversalTime();
    }

    [Theory]
    [InlineData(RecordCodePrefixes.Property, 2026, 1, "PROP-2026-000001")]
    [InlineData(RecordCodePrefixes.Lead, 2026, 2, "LEAD-2026-000002")]
    [InlineData(RecordCodePrefixes.BuyerInquiry, 2026, 42, "INQ-2026-000042")]
    [InlineData(RecordCodePrefixes.PropertySubmission, 2026, 123, "SUB-2026-000123")]
    [InlineData(RecordCodePrefixes.ViewingAppointment, 2026, 999999, "VIEW-2026-999999")]
    [InlineData(RecordCodePrefixes.SalesOpportunity, 2027, 1, "SALE-2027-000001")]
    [InlineData(RecordCodePrefixes.Offer, 2026, 7, "OFR-2026-000007")]
    [InlineData(RecordCodePrefixes.Payment, 2026, 15, "PAY-2026-000015")]
    [InlineData(RecordCodePrefixes.Commission, 2026, 3, "COMM-2026-000003")]
    [InlineData(RecordCodePrefixes.Customer, 2026, 4, "CUST-2026-000004")]
    [InlineData(RecordCodePrefixes.CommissionRule, 2026, 5, "RULE-2026-000005")]
    [InlineData(RecordCodePrefixes.Property, 2026, 1_000_000, "PROP-2026-1000000")]
    public void Format_ProducesCanonicalPrefixYearSequenceCode(
        string prefix,
        int year,
        int sequence,
        string expected)
    {
        var formatted = RecordCodeFormatter.Format(prefix, year, sequence);
        Assert.Equal(expected, formatted);
        Assert.True(RecordCodeFormatter.IsFormattedCode(formatted, prefix));
    }

    [Theory]
    [InlineData("", 2026, 1)]
    [InlineData("   ", 2026, 1)]
    [InlineData("UNKNOWN", 2026, 1)]
    [InlineData(RecordCodePrefixes.Property, 1999, 1)]
    [InlineData(RecordCodePrefixes.Property, 10000, 1)]
    [InlineData(RecordCodePrefixes.Property, 2026, 0)]
    [InlineData(RecordCodePrefixes.Property, 2026, -5)]
    public void Format_RejectsInvalidInputs(string prefix, int year, int sequence)
    {
        Assert.ThrowsAny<ArgumentException>(() => RecordCodeFormatter.Format(prefix, year, sequence));
    }

    [Fact]
    public void TryParseSequence_ParsesMatchingYearAndIgnoresLegacyOrMismatchedCodes()
    {
        Assert.True(RecordCodeFormatter.TryParseSequence("PROP-2026-000001", RecordCodePrefixes.Property, 2026, out var seq1));
        Assert.Equal(1, seq1);

        Assert.True(RecordCodeFormatter.TryParseSequence(" prop-2026-000125 ", RecordCodePrefixes.Property, 2026, out var seq125));
        Assert.Equal(125, seq125);

        Assert.True(RecordCodeFormatter.TryParseSequence("PROP-2026-1000042", RecordCodePrefixes.Property, 2026, out var seqOverflow));
        Assert.Equal(1000042, seqOverflow);

        // Wrong year or wrong prefix must not match (guarantees Jan 1 reset & module independence)
        Assert.False(RecordCodeFormatter.TryParseSequence("PROP-2026-000099", RecordCodePrefixes.Property, 2027, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("LEAD-2026-000099", RecordCodePrefixes.Property, 2026, out _));

        // Legacy formats must be safely ignored without throwing or colliding
        Assert.False(RecordCodeFormatter.TryParseSequence("DEV-PROP-01", RecordCodePrefixes.Property, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("LD-0001", RecordCodePrefixes.Lead, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("PAY-00001", RecordCodePrefixes.Payment, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("CMR-00001", RecordCodePrefixes.CommissionRule, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("CUST-00012", RecordCodePrefixes.Customer, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("PROP-2026-12345", RecordCodePrefixes.Property, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence("PROP-2026-000000", RecordCodePrefixes.Property, 2026, out _));
        Assert.False(RecordCodeFormatter.TryParseSequence(null, RecordCodePrefixes.Property, 2026, out _));
    }

    [Fact]
    public void RecordCodePrefixes_AllContainsFifteenDistinctCanonicalPrefixes()
    {
        Assert.Equal(15, RecordCodePrefixes.All.Count);
        Assert.Equal(RecordCodePrefixes.All.Count, RecordCodePrefixes.All.Distinct(StringComparer.Ordinal).Count());
        foreach (var prefix in RecordCodePrefixes.All)
        {
            Assert.True(RecordCodePrefixes.IsValid(prefix));
            Assert.Equal(prefix, RecordCodePrefixes.Normalize(prefix.ToLowerInvariant()));
        }

        Assert.Contains(RecordCodePrefixes.LoyaltyBenefit, RecordCodePrefixes.All);
        Assert.Contains(RecordCodePrefixes.Promotion, RecordCodePrefixes.All);
        Assert.Contains(RecordCodePrefixes.BenefitRedemption, RecordCodePrefixes.All);
        Assert.Equal("BEN-2026-000001", RecordCodeFormatter.Format(RecordCodePrefixes.LoyaltyBenefit, 2026, 1));
        Assert.Equal("PRM-2026-000002", RecordCodeFormatter.Format(RecordCodePrefixes.Promotion, 2026, 2));
        Assert.Equal("RDM-2026-000003", RecordCodeFormatter.Format(RecordCodePrefixes.BenefitRedemption, 2026, 3));
    }

    [Fact]
    public void UtcTimeProviderBoundary_SwitchesYearAtJanuaryFirstMidnightUtc()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero));
        Assert.Equal(2026, clock.GetUtcNow().UtcDateTime.Year);
        Assert.Equal("SALE-2026-000001", RecordCodeFormatter.Format(RecordCodePrefixes.SalesOpportunity, clock.GetUtcNow().UtcDateTime.Year, 1));

        clock.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(2027, clock.GetUtcNow().UtcDateTime.Year);
        Assert.Equal("SALE-2027-000001", RecordCodeFormatter.Format(RecordCodePrefixes.SalesOpportunity, clock.GetUtcNow().UtcDateTime.Year, 1));
    }

    [Fact]
    public void TenantCrmModel_ConfiguresRecordCodeSequencesAndAllCodeConstraints()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        using var db = new TenantCRMdbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var seqEntity = model.FindEntityType(typeof(RecordCodeSequence));
        Assert.NotNull(seqEntity);
        Assert.Equal("RecordCodeSequences", seqEntity!.GetTableName());
        var pkProps = seqEntity.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray();
        Assert.Equal(["CompanyId", "ModulePrefix", "SequenceYear"], pkProps);
        Assert.Equal(20, seqEntity.FindProperty(nameof(RecordCodeSequence.ModulePrefix))!.GetMaxLength());
        Assert.False(seqEntity.FindProperty(nameof(RecordCodeSequence.ModulePrefix))!.IsNullable);

        var seqChecks = seqEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_RecordCodeSequences_CompanyId_Positive", seqChecks);
        Assert.Contains("CK_RecordCodeSequences_ModulePrefix_NotBlank", seqChecks);
        Assert.Contains("CK_RecordCodeSequences_SequenceYear_Range", seqChecks);
        Assert.Contains("CK_RecordCodeSequences_LastNumber_NonNegative", seqChecks);

        AssertCodedEntity(model, typeof(BuyerInquiry), nameof(BuyerInquiry.InquiryCode), "UX_BuyerInquiries_InquiryCode", "CK_BuyerInquiries_InquiryCode_NotBlank");
        AssertCodedEntity(model, typeof(PropertySubmission), nameof(PropertySubmission.SubmissionCode), "UX_PropertySubmissions_SubmissionCode", "CK_PropertySubmissions_SubmissionCode_NotBlank");
        AssertCodedEntity(model, typeof(ViewingAppointment), nameof(ViewingAppointment.AppointmentCode), "UX_ViewingAppointments_AppointmentCode", "CK_ViewingAppointments_AppointmentCode_NotBlank");
        AssertCodedEntity(model, typeof(Offer), nameof(Offer.OfferCode), "UX_Offers_OfferCode", "CK_Offers_OfferCode_NotBlank");
    }

    [Fact]
    public async Task GenerateNextCodeAsync_RequiresActiveTransaction()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        await using var db = new TenantCRMdbContext(options);
        var generator = new RecordCodeGenerator(TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            generator.GenerateNextCodeAsync(db, companyId: 1, RecordCodePrefixes.Property));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            generator.GenerateNextCodeAsync(db, companyId: 0, RecordCodePrefixes.Property));
    }

    [Fact]
    public async Task AcquireSequenceLockAsync_RequiresActiveTransactionAndValidCompanyId()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        await using var db = new TenantCRMdbContext(options);
        var generator = new RecordCodeGenerator(TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            generator.AcquireSequenceLockAsync(db, companyId: 1, RecordCodePrefixes.Customer));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            generator.AcquireSequenceLockAsync(db, companyId: 0, RecordCodePrefixes.Customer));
    }

    [Fact]
    public void EnsureAppLockAcquired_DistinguishesTransientConcurrencyFromUnexpectedFailures()
    {
        RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", 0);
        RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", 1);

        var deadlockEx = Assert.Throws<RecordCodeLockConcurrencyException>(() =>
            RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", RecordCodeLockConcurrencyException.AppLockDeadlockVictimCode));
        Assert.Equal(-3, deadlockEx.AppLockResultCode);
        Assert.True(deadlockEx.IsDeadlockVictim);
        Assert.False(deadlockEx.IsTimeout);

        var timeoutEx = Assert.Throws<RecordCodeLockConcurrencyException>(() =>
            RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", RecordCodeLockConcurrencyException.AppLockTimeoutCode));
        Assert.Equal(-1, timeoutEx.AppLockResultCode);
        Assert.True(timeoutEx.IsTimeout);
        Assert.False(timeoutEx.IsDeadlockVictim);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", RecordCodeLockConcurrencyException.AppLockCanceledCode, cts.Token));

        var unexpectedCanceled = Assert.Throws<InvalidOperationException>(() =>
            RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", RecordCodeLockConcurrencyException.AppLockCanceledCode));
        Assert.IsNotType<RecordCodeLockConcurrencyException>(unexpectedCanceled);

        var unexpectedError = Assert.Throws<InvalidOperationException>(() =>
            RecordCodeGenerator.EnsureAppLockAcquired("RecordCodeSeq:1:CUST:2026", -999));
        Assert.IsNotType<RecordCodeLockConcurrencyException>(unexpectedError);
    }

    [Fact]
    public async Task ReservedMigrationBaselineCompanyId_IsRejectedByGeneratorAndLockMethods()
    {
        var options = new DbContextOptionsBuilder<TenantCRMdbContext>()
            .UseSqlServer("Server=.;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;

        await using var db = new TenantCRMdbContext(options);
        var generator = new RecordCodeGenerator(TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            generator.GenerateNextCodeAsync(db, RecordCodeGenerator.MigrationBaselineCompanyId, RecordCodePrefixes.Property));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            generator.AcquireSequenceLockAsync(db, RecordCodeGenerator.MigrationBaselineCompanyId, RecordCodePrefixes.Customer));
    }

    [Theory]
    [InlineData(30, 29, 31)]
    [InlineData(30, 30, 31)]
    [InlineData(30, 35, 36)]
    [InlineData(0, 0, 1)]
    [InlineData(null, 0, 1)]
    [InlineData(null, 4, 5)]
    public void ComputeInitialNextNumber_PreservesBaselineFloorAgainstDeletedHighestRecords(
        int? migrationBaselineLastNumber,
        int maxExistingTableSequence,
        int expectedNextNumber)
    {
        var actual = RecordCodeGenerator.ComputeInitialNextNumber(
            migrationBaselineLastNumber,
            maxExistingTableSequence);

        Assert.Equal(expectedNextNumber, actual);
    }

    [Fact]
    public void ComputeInitialNextNumber_RejectsNegativeInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecordCodeGenerator.ComputeInitialNextNumber(-1, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecordCodeGenerator.ComputeInitialNextNumber(0, -1));
    }

    [Fact]
    public void RecordCodeLockConcurrencyException_IsTransientException_InspectsExceptionChain()
    {
        var direct = new RecordCodeLockConcurrencyException("RecordCodeSeq:1:CUST:2026", -3);
        var wrapped = new InvalidOperationException("Outer EF failure", direct);

        Assert.True(RecordCodeLockConcurrencyException.IsTransientException(direct));
        Assert.True(RecordCodeLockConcurrencyException.IsTransientException(wrapped));
        Assert.False(RecordCodeLockConcurrencyException.IsTransientException(new InvalidOperationException("Non-transient error")));
        Assert.False(RecordCodeLockConcurrencyException.IsTransientException(null));
    }

    private static void AssertCodedEntity(
        IModel model,
        Type entityType,
        string propertyName,
        string expectedUniqueIndex,
        string expectedNotBlankConstraint)
    {
        var entity = model.FindEntityType(entityType);
        Assert.NotNull(entity);

        var prop = entity!.FindProperty(propertyName);
        Assert.NotNull(prop);
        Assert.Equal(50, prop!.GetMaxLength());
        Assert.False(prop.IsNullable);

        Assert.Contains(entity.GetIndexes(), i => i.GetDatabaseName() == expectedUniqueIndex && i.IsUnique);
        Assert.Contains(entity.GetCheckConstraints(), c => c.Name == expectedNotBlankConstraint);
    }
}
