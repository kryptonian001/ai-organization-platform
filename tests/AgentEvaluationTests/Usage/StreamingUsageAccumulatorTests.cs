using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class StreamingUsageAccumulatorTests
{
    [Theory]
    [InlineData(
        StreamingUsageAggregationMode.Incremental,
        270L)]
    [InlineData(
        StreamingUsageAggregationMode.Cumulative,
        150L)]
    [InlineData(
        StreamingUsageAggregationMode.SingleReportOnly,
        null)]
    public void USGH_013_AggregatesUsingConfiguredPolicy(
        StreamingUsageAggregationMode mode,
        long? expectedTotal)
    {
        var accumulator =
            new StreamingUsageAccumulator(mode);

        accumulator.Add(
            new UsageDetails
            {
                InputTokenCount = 100,
                OutputTokenCount = 20,
                TotalTokenCount = 120
            });

        accumulator.Add(
            new UsageDetails
            {
                InputTokenCount = 100,
                OutputTokenCount = 50,
                TotalTokenCount = 150
            });

        Assert.Equal(
            expectedTotal,
            accumulator.Usage?.TotalTokenCount);

        Assert.Equal(
            mode ==
                StreamingUsageAggregationMode.SingleReportOnly,
            accumulator.IsAmbiguous);
    }
}