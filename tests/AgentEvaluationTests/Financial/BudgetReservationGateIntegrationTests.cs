using System.Collections.Frozen;
using System.Net;
using System.Text;
using Agents.Runtime.Context;
using AI.OpenAI.Transport;
using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class BudgetReservationGateIntegrationTests
{
    private const string Endpoint = "https://api.openai.com/v1/chat/completions";

    [Fact]
    public async Task GateCommitsReservationConsumptionAndDispatchBeforeTerminalSend()
    {
        var fixture = CreateFixture();
        var requestId = Guid.NewGuid();
        var startedAt = fixture.Data.Clock.GetUtcNow().AddSeconds(-30);
        var authorization = CreateAuthorization(requestId, fixture, startedAt);
        using var executionScope = fixture.ExecutionContext.BeginScope(
            authorization.ExecutionId!.Value,
            authorization.AssignmentId);
        using var authorizationScope = fixture.AuthorizationContext.BeginScope(authorization);
        using var client = CreateClient(fixture, requestId);
        using var request = Request();

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, fixture.Terminal.RequestCount);
        var reservation = fixture.Store.FindByRequestId(requestId);
        Assert.NotNull(reservation);
        Assert.Equal(BudgetReservationStatus.Dispatched, reservation.Status);
        Assert.NotNull(reservation.AuthorizationConsumption);
        Assert.NotNull(reservation.DispatchAuthorizedAtUtc);
        Assert.Equal(startedAt, reservation.Correlation.RequestOccurredAtUtc);
        Assert.NotEqual(authorization.IssuedAt, reservation.Correlation.RequestOccurredAtUtc);
        Assert.Equal("employee-1", reservation.Correlation.EmployeeId);
        Assert.True(reservation.CurrentOutstanding > 0m);
    }

    [Fact]
    public async Task ConsumptionAuditFailureRetainsHoldAndDoesNotRestoreAuthorization()
    {
        var fixture = CreateFixture(failConsumptionAudit: true);
        var requestId = Guid.NewGuid();
        var authorization = CreateAuthorization(
            requestId,
            fixture,
            fixture.Data.Clock.GetUtcNow().AddSeconds(-10));
        using var executionScope = fixture.ExecutionContext.BeginScope(
            authorization.ExecutionId!.Value,
            authorization.AssignmentId);
        using var authorizationScope = fixture.AuthorizationContext.BeginScope(authorization);
        using var client = CreateClient(fixture, requestId);
        using var request = Request();

        await Assert.ThrowsAsync<Organization.Application.Exceptions.ProviderRequestRejectedException>(
            () => client.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(0, fixture.Terminal.RequestCount);
        Assert.Null(fixture.AuthorizationContext.Current);
        var reservation = fixture.Store.FindByRequestId(requestId);
        Assert.NotNull(reservation);
        Assert.Equal(BudgetReservationStatus.Reserved, reservation.Status);
        Assert.Null(reservation.AuthorizationConsumption);
        Assert.True(reservation.CurrentOutstanding > 0m);
    }

    [Fact]
    public async Task DuplicateRequestIdentityCannotReceiveAnotherDispatchOpportunity()
    {
        var fixture = CreateFixture();
        var requestId = Guid.NewGuid();
        var startedAt = fixture.Data.Clock.GetUtcNow().AddSeconds(-10);
        using var client = CreateClient(fixture, requestId);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var authorization = CreateAuthorization(requestId, fixture, startedAt);
            using var executionScope = fixture.ExecutionContext.BeginScope(
                authorization.ExecutionId!.Value,
                authorization.AssignmentId);
            using var authorizationScope = fixture.AuthorizationContext.BeginScope(authorization);
            using var request = Request();

            if (attempt == 0)
            {
                using var response = await client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            else
            {
                await Assert.ThrowsAsync<Organization.Application.Exceptions.ProviderRequestRejectedException>(
                    () => client.SendAsync(request, TestContext.Current.CancellationToken));
            }
        }

        Assert.Equal(1, fixture.Terminal.RequestCount);
    }

    private static GateFixture CreateFixture(bool failConsumptionAudit = false)
    {
        var data = new BudgetReservationStoreTestData();
        IBudgetReservationStore store = failConsumptionAudit
            ? new InMemoryBudgetReservationStore(
                data.PolicyCollection,
                data.Clock,
                new HashSet<BudgetStoreFailurePoint>
                {
                    BudgetStoreFailurePoint.BeforeConsumptionAuditPreparation
                })
            : data.Store;
        var providerPolicy = SyntheticRequestPolicy.Create();
        var authorizationContext = new ProviderRequestAuthorizationContext(
            data.Clock,
            SyntheticRequestPolicy.CreateEvaluator(data.Clock));
        var executionContext = new UsageExecutionContext();
        var boundPolicy = new RequestCostBoundPolicy(
            Guid.Parse("e329dcf9-ae52-4ec9-8c26-dfcfda9ec40b"),
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            "USD",
            500,
            500,
            1m,
            1m,
            0m,
            1,
            true,
            BudgetReservationStoreTestData.Period.StartUtc,
            BudgetReservationStoreTestData.Period.EndExclusiveUtc!.Value,
            "synthetic-bound-approval");
        var coverage = new RequestCostBoundCoverageEvidence(
            boundPolicy.PolicyId,
            boundPolicy.ApprovalReference,
            "synthetic-bound-policy-evidence",
            Enum.GetValues<BillableCostDimension>().ToFrozenSet(),
            "synthetic-coverage-evidence",
            "synthetic-coverage-review",
            data.Clock.GetUtcNow().AddMinutes(-1));
        var resolver = new RequestCostBoundPolicyResolver(
            [new TrustedRequestCostBoundPolicy(boundPolicy, coverage)],
            data.Clock);
        var service = new BudgetReservationService(
            data.PolicyCollection,
            resolver,
            new RequestCostBoundCalculator(),
            store,
            authorizationContext,
            SyntheticRequestPolicy.CreateEvaluator(data.Clock),
            data.Clock);
        var inputEvaluator = new InputTokenBoundPolicyEvaluator(
            providerPolicy,
            new SyntheticInputTokenBoundCalculator(128),
            SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        return new GateFixture(
            data,
            store,
            authorizationContext,
            executionContext,
            service,
            SyntheticRequestPolicy.CreateEvaluator(data.Clock),
            inputEvaluator);
    }

    private static ProviderRequestAuthorization CreateAuthorization(
        Guid requestId,
        GateFixture fixture,
        DateTimeOffset startedAt)
    {
        var now = fixture.Data.Clock.GetUtcNow();
        return new ProviderRequestAuthorization(
            requestId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "CTO",
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            256,
            false,
            now,
            now.AddMinutes(1),
            startedAt);
    }

    private static HttpClient CreateClient(GateFixture fixture, Guid requestId)
    {
        var terminal = new DispatchCheckingTerminalHandler(fixture.Store, requestId);
        fixture.Terminal = terminal;
        return new HttpClient(new OpenAIRequestGateHandler(
            fixture.AuthorizationContext,
            new OpenAIRequestValidator(),
            terminal,
            fixture.ProviderPolicyEvaluator,
            fixture.InputTokenBoundPolicyEvaluator,
            fixture.ReservationService,
            fixture.ExecutionContext));
    }

    private static HttpRequestMessage Request()
    {
        const string payload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":\"synthetic\"}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":256,\"stream\":false}";
        return new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
    }

    private sealed class GateFixture(
        BudgetReservationStoreTestData data,
        IBudgetReservationStore store,
        ProviderRequestAuthorizationContext authorizationContext,
        UsageExecutionContext executionContext,
        IBudgetReservationService reservationService,
        IProviderRequestPolicyEvaluator providerPolicyEvaluator,
        InputTokenBoundPolicyEvaluator inputTokenBoundPolicyEvaluator)
    {
        public BudgetReservationStoreTestData Data { get; } = data;
        public IBudgetReservationStore Store { get; } = store;
        public ProviderRequestAuthorizationContext AuthorizationContext { get; } = authorizationContext;
        public UsageExecutionContext ExecutionContext { get; } = executionContext;
        public IBudgetReservationService ReservationService { get; } = reservationService;
        public IProviderRequestPolicyEvaluator ProviderPolicyEvaluator { get; } = providerPolicyEvaluator;
        public InputTokenBoundPolicyEvaluator InputTokenBoundPolicyEvaluator { get; } = inputTokenBoundPolicyEvaluator;
        public DispatchCheckingTerminalHandler Terminal { get; set; } = null!;
    }

    private sealed class DispatchCheckingTerminalHandler(
        IBudgetReservationStore store,
        Guid requestId) : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var reservation = store.FindByRequestId(requestId);
            if (reservation is null ||
                reservation.Status != BudgetReservationStatus.Dispatched ||
                reservation.AuthorizationConsumption is null ||
                reservation.DispatchAuthorizedAtUtc is null)
                throw new InvalidOperationException("Terminal transport observed no committed dispatch evidence.");

            Interlocked.Increment(ref _requestCount);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        protected override HttpResponseMessage Send(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Synchronous synthetic provider sends are unsupported.");
    }
}
