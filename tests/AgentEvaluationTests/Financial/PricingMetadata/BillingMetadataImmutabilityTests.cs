using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataImmutabilityTests
{
    [Fact]
    public void R1_IMM_RetentionEvidenceIsAnImmutableSnapshotAcrossRecordCopies()
    {
        var originalEvidence = new BillingTokenEvidence(42, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi);
        var replacement = new BillingTokenEvidence(7, BillingEvidenceStatus.Invalid, BillingEvidenceSource.Unavailable);
        var source = new Dictionary<string, BillingTokenEvidence> { ["30m"] = originalEvidence };
        var now = DateTimeOffset.UtcNow;
        var record = new TokenUsageRecord(
            Guid.NewGuid(), null, null, "CTO", "OpenAI", "gpt-6-luna", null,
            null, null, null, null, now, now, TimeSpan.Zero,
            UsageExecutionStatus.Completed, null, false)
        {
            CacheWriteRetentionTokens = source
        };
        var copied = record with { RequestId = Guid.NewGuid() };
        var separate = record with { CacheWriteRetentionTokens = source };

        source["30m"] = replacement;
        Assert.Equal(originalEvidence, record.CacheWriteRetentionTokens["30m"]);
        source.Clear();
        Assert.Equal(originalEvidence, record.CacheWriteRetentionTokens["30m"]);
        Assert.Equal(originalEvidence, copied.CacheWriteRetentionTokens["30m"]);
        Assert.Equal(originalEvidence, separate.CacheWriteRetentionTokens["30m"]);

        var exposed = Assert.IsAssignableFrom<IDictionary<string, BillingTokenEvidence>>(record.CacheWriteRetentionTokens);
        Assert.Throws<NotSupportedException>(() => exposed["30m"] = replacement);
        Assert.Throws<NotSupportedException>(() => exposed.Clear());
        Assert.Equal(originalEvidence, record.CacheWriteRetentionTokens["30m"]);
        Assert.Equal(originalEvidence, copied.CacheWriteRetentionTokens["30m"]);
    }
}
