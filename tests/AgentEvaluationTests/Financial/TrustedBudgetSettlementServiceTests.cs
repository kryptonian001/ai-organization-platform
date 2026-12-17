using Moq;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Financial;

public sealed class TrustedBudgetSettlementServiceTests
{
    [Theory]
    [InlineData(0, BudgetSettlementDisposition.KnownZero, 0)]
    [InlineData(100, BudgetSettlementDisposition.Settled, 0.0001)]
    [InlineData(1500, BudgetSettlementDisposition.OverBoundIncident, 0.0015)]
    public void QualifiedOriginalUsageSettlesAndReplayDoesNotRepost(int input,
        BudgetSettlementDisposition expected, double amount)
    {
        var fixture = new Fixture();
        fixture.Recorder.Record(fixture.Usage(input));
        var result = fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId);
        Assert.Equal(expected, result.Disposition);
        Assert.Equal((decimal)amount, result.AcceptedActualAmount);
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate,
            fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        var account = fixture.Data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal((decimal)amount, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, account.EmployeeExposure.CurrentOutstanding);
        if (expected == BudgetSettlementDisposition.OverBoundIncident)
        {
            Assert.True(account.OrganizationSuspended);
            Assert.True(account.EmployeeSuspended);
            Assert.NotNull(result.IncidentId);
            Assert.Equal(BudgetReservationDisposition.SuspendedScope,
                fixture.Data.Store.TryReserve(fixture.Data.CreateRequest()).Disposition);
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("ambiguous")]
    [InlineData("unsupported")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("incomplete")]
    [InlineData("identity")]
    [InlineData("chronology")]
    public void UnqualifiedEvidenceRetainsFullReservation(string scenario)
    {
        var fixture = new Fixture();
        var usage = fixture.Usage(100);
        usage = scenario switch
        {
            "unsupported" => usage with { MetadataEvidence = BillingMetadataEvidence.Unknown(BillingEvidenceSource.Unavailable) },
            "failed" => usage with { Status = UsageExecutionStatus.Failed },
            "cancelled" => usage with { Status = UsageExecutionStatus.Cancelled },
            "incomplete" => usage with { Status = UsageExecutionStatus.Incomplete },
            "identity" => usage with { EmployeeIdentity = "employee-2" },
            "chronology" => usage with { CompletedAt = usage.StartedAt },
            _ => usage
        };
        if (scenario != "missing") fixture.Recorder.Record(usage);
        if (scenario == "ambiguous") fixture.Recorder.Record(usage);
        var result = fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId);
        Assert.Equal(BudgetSettlementDisposition.Unresolved, result.Disposition);
        var reservation = fixture.Data.Store.FindByRequestId(fixture.Owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Unresolved, reservation.Status);
        Assert.Equal(fixture.Data.BoundAmount, reservation.CurrentOutstanding);
        Assert.Null(reservation.AcceptedActual);
    }

    [Fact]
    public void CorrelatedQualifiedConflictUsesExistingStoreProtection()
    {
        var fixture = new Fixture();
        var current = fixture.Usage(100);
        var recorder = new Mock<IUsageRecorder>();
        recorder.Setup(x => x.GetRecords()).Returns(() => new[] { current });
        var service = new TrustedBudgetSettlementService(fixture.Data.Store, recorder.Object,
            fixture.Calculator, fixture.Data.PolicyCollection, fixture.Data.Clock);
        Assert.Equal(BudgetSettlementDisposition.Settled, service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        current = fixture.Usage(1500);
        var conflict = service.SettleRecordedUsage(fixture.Owner.RequestId);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, conflict.Disposition);
        Assert.Equal(0.0001m, conflict.AcceptedActualAmount);
        Assert.Equal(0.0015m, conflict.DisputeProtectionAmount);
        var account = fixture.Data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay,
            service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
    }

    [Fact]
    public void AppendedConflictingUsageProtectsAcceptedSettlementAndReplayIsDeduplicated()
    {
        var fixture = new Fixture();
        var original = fixture.Usage(100);
        fixture.Recorder.Record(original);
        Assert.Equal(BudgetSettlementDisposition.Settled, fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        fixture.Recorder.Record(original);
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        Assert.Empty(fixture.Data.Store.FindByRequestId(fixture.Owner.RequestId)!.Conflicts);

        fixture.Recorder.Record(fixture.Usage(1500));
        var conflict = fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, conflict.Disposition);
        Assert.Equal(0.0001m, conflict.AcceptedActualAmount);
        Assert.Equal(0.0015m, conflict.DisputeProtectionAmount);
        var reservation = fixture.Data.Store.FindByRequestId(fixture.Owner.RequestId)!;
        Assert.Equal(0.0001m, reservation.AcceptedActual!.AuthoritativeTotal);
        Assert.Single(reservation.Conflicts);
        var account = fixture.Data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0001m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0.0015m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);

        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay,
            fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        var afterReplay = fixture.Data.Store.FindByRequestId(fixture.Owner.RequestId)!;
        Assert.Single(afterReplay.Conflicts);
        Assert.Equal(0.0015m, afterReplay.DisputeExposure);
        Assert.Equal(0.0001m, afterReplay.AcceptedActual!.AuthoritativeTotal);

        fixture.Recorder.Record(fixture.Usage(2000) with { EmployeeIdentity = "employee-2" });
        Assert.Equal(BudgetSettlementDisposition.Rejected, fixture.Service.SettleRecordedUsage(fixture.Owner.RequestId).Disposition);
        var afterUnqualified = fixture.Data.Store.FindByRequestId(fixture.Owner.RequestId)!;
        Assert.Single(afterUnqualified.Conflicts);
        Assert.Equal(0.0015m, afterUnqualified.DisputeExposure);
        Assert.Equal(0.0001m, afterUnqualified.AcceptedActual!.AuthoritativeTotal);
    }

    private sealed class Fixture
    {
        public BudgetReservationStoreTestData Data { get; } = new();
        public InMemoryUsageRecorder Recorder { get; } = new();
        public BudgetReservationHandle Owner { get; }
        public ActualUsageCostCalculator Calculator { get; }
        public TrustedBudgetSettlementService Service { get; }

        public Fixture()
        {
            Owner = Data.Store.TryReserve(Data.CreateRequest(requestedRegion: "Global", processingTier: ProcessingTiers.Standard)).OwnerHandle!;
            Assert.NotNull(Owner);
            Assert.True(Data.Store.RecordAuthorizationConsumption(Owner, Data.CreateConsumption(Owner)));
            Assert.True(Data.Store.AuthorizeFirstDispatch(Owner).MayTransmit);
            var effective = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var snapshot = new ModelPricingSnapshot(Guid.NewGuid(), "SyntheticProvider", "synthetic-model", ProcessingTiers.Standard,
                "Global", "USD", effective, null, null, 0, null, null, 1m, 1m, 1m,
                [new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, 1m)],
                PricingBillingProfile.StandardTextTokens, PricingRegionEligibility.Supported, PricingAuthorization.ExecutionApproved,
                "https://example.invalid/pricing", effective.AddDays(-2), "Synthetic approver", effective.AddDays(-1), "synthetic-approval");
            Calculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], [snapshot]));
            Service = new TrustedBudgetSettlementService(Data.Store, Recorder, Calculator, Data.PolicyCollection, Data.Clock);
        }

        public TokenUsageRecord Usage(long input)
        {
            var correlation = Data.Store.FindByRequestId(Owner.RequestId)!.Correlation;
            var source = BillingEvidenceSource.MicrosoftExtensionsAi;
            var evidence = new BillingMetadataEvidence(
                new(input, BillingEvidenceStatus.Available, source), new(0, BillingEvidenceStatus.Available, source),
                new(input, BillingEvidenceStatus.Available, source), new(0, BillingEvidenceStatus.Available, source),
                new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse), null,
                BillingEvidenceStatus.Available, BillingEvidenceStatus.Unavailable, false, true, true, source);
            return new TokenUsageRecord(Owner.RequestId, correlation.ExecutionId, correlation.AssignmentId,
                "CTO", "SyntheticProvider", "synthetic-model", "synthetic-model", input, 0, input, 0,
                correlation.RequestOccurredAtUtc, Data.Clock.GetUtcNow(), TimeSpan.FromSeconds(60),
                UsageExecutionStatus.Completed, null, false, ProcessingTiers.Standard, ProcessingTiers.Standard, null, null, null, 0,
                evidence, "employee-1", "Global", "USD", "org-1");
        }
    }
}
