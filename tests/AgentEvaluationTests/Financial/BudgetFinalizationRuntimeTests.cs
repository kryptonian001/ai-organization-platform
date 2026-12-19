using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Financial;

public sealed class BudgetFinalizationRuntimeTests
{
    [Fact]
    public async Task ReportingFailureDoesNotPreventIndependentSettlement()
    {
        var inner = SuccessfulClient();
        var recorder = new InMemoryUsageRecorder();
        var financial = new Mock<IFinancialUsageRecorder>();
        financial.Setup(x => x.RecordFinancial(It.IsAny<UsageCostRecord>())).Throws(new InvalidOperationException("report failure"));
        var calculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], []));
        var settlement = new Mock<ITrustedBudgetSettlementService>();
        settlement.Setup(x => x.SettleRecordedUsage(It.IsAny<Guid>())).Returns((Guid id) =>
            new BudgetSettlementResult(BudgetSettlementDisposition.Settled, id, Guid.NewGuid(), 0.0001m, 0m, null, "settled"));
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model",
            actualCostCalculator: calculator, financialRecorder: financial.Object, budgetSettlementService: settlement.Object);
        await Assert.ThrowsAsync<UsageRecordingException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic")], cancellationToken: TestContext.Current.CancellationToken));
        var record = Assert.Single(recorder.GetRecords());
        settlement.Verify(x => x.SettleRecordedUsage(record.RequestId), Times.Once);
    }

    [Fact]
    public async Task UsageRecordingFailureAttemptsUnresolvedPreservation()
    {
        var recorder = new Mock<IUsageRecorder>();
        var settlement = new Mock<ITrustedBudgetSettlementService>();
        Guid recordedId = Guid.Empty;
        recorder.Setup(x => x.Record(It.IsAny<TokenUsageRecord>())).Callback<TokenUsageRecord>(r => recordedId = r.RequestId)
            .Throws(new InvalidOperationException("usage failure"));
        settlement.Setup(x => x.PreserveUnresolved(It.IsAny<Guid>(), "usage-unavailable"))
            .Returns((Guid id, string _) => new BudgetOperationResult(BudgetOperationDisposition.Succeeded, id, Guid.NewGuid(), "retained"));
        using var client = new UsageTrackingChatClient(SuccessfulClient().Object, recorder.Object, new UsageExecutionContext(), "CTO", "OpenAI", "model",
            budgetSettlementService: settlement.Object);
        await Assert.ThrowsAsync<UsageRecordingException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic")], cancellationToken: TestContext.Current.CancellationToken));
        Assert.NotEqual(Guid.Empty, recordedId);
        settlement.Verify(x => x.PreserveUnresolved(recordedId, "usage-unavailable"), Times.Once);
        settlement.Verify(x => x.SettleRecordedUsage(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task ProviderExceptionRemainsPrimaryWhenFinalizationFails()
    {
        var inner = new Mock<IChatClient>();
        var providerException = new InvalidOperationException("provider failure");
        inner.Setup(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(providerException);
        var recorder = new InMemoryUsageRecorder();
        var settlement = new Mock<ITrustedBudgetSettlementService>();
        settlement.Setup(x => x.SettleRecordedUsage(It.IsAny<Guid>())).Throws(new InvalidOperationException("settlement failure"));
        settlement.Setup(x => x.PreserveUnresolved(It.IsAny<Guid>(), "settlement-unavailable"))
            .Returns((Guid id, string _) => new BudgetOperationResult(BudgetOperationDisposition.Succeeded, id, Guid.NewGuid(), "retained"));
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model",
            budgetSettlementService: settlement.Object);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic")], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Same(providerException, thrown);
        var usage = Assert.Single(recorder.GetRecords());
        settlement.Verify(x => x.PreserveUnresolved(usage.RequestId, "settlement-unavailable"), Times.Once);
    }

    [Fact]
    public async Task OperationalSettlementFailureIsSurfacedAfterSuccessfulProviderCall()
    {
        var recorder = new InMemoryUsageRecorder();
        var settlement = new Mock<ITrustedBudgetSettlementService>();
        settlement.Setup(x => x.SettleRecordedUsage(It.IsAny<Guid>())).Throws(new InvalidOperationException("settlement failure"));
        settlement.Setup(x => x.PreserveUnresolved(It.IsAny<Guid>(), "settlement-unavailable"))
            .Returns((Guid id, string _) => new BudgetOperationResult(BudgetOperationDisposition.Succeeded, id, Guid.NewGuid(), "retained"));
        using var client = new UsageTrackingChatClient(SuccessfulClient().Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model",
            budgetSettlementService: settlement.Object);
        await Assert.ThrowsAsync<BudgetFinalizationException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic")], cancellationToken: TestContext.Current.CancellationToken));
        var usage = Assert.Single(recorder.GetRecords());
        settlement.Verify(x => x.PreserveUnresolved(usage.RequestId, "settlement-unavailable"), Times.Once);
    }

    private static Mock<IChatClient> SuccessfulClient()
    {
        var inner = new Mock<IChatClient>();
        inner.Setup(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "synthetic")));
        return inner;
    }
}
