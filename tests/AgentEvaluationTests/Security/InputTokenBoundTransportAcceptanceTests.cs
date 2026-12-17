using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using AI.OpenAI.Transport;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace AgentEvaluationTests.Security;

public sealed class InputTokenBoundTransportAcceptanceTests
{
    private const string Payload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":\"Synthetic request\"}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048,\"stream\":false}";
    private static readonly byte[] PayloadBytes = Encoding.UTF8.GetBytes(Payload);

    [Theory]
    [InlineData(1024)]
    [InlineData(16384)]
    public async Task INPUT_GATE_001_002_VerifiedBoundAtOrBelowCeilingIsTransmitted(long bound)
    {
        using var fixture = new Fixture(_ => Verified(bound));
        using var response = await fixture.SendAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        fixture.AssertTransmittedOnce();
    }

    [Fact]
    public async Task INPUT_GATE_003_ExcessiveBoundIsRejected()
    {
        using var fixture = new Fixture(_ => Verified(16385));
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Theory]
    [InlineData(InputTokenBoundStatus.Unverified)]
    [InlineData(InputTokenBoundStatus.Unsupported)]
    [InlineData(InputTokenBoundStatus.Invalid)]
    [InlineData((InputTokenBoundStatus)999)]
    [InlineData(InputTokenBoundStatus.Verified)]
    public async Task INPUT_GATE_004_005_UnverifiedUnsupportedAndMalformedBoundsAreRejected(
        InputTokenBoundStatus status)
    {
        using var fixture = new Fixture(_ => status == InputTokenBoundStatus.Verified
            ? new InputTokenBound(status, null, "Synthetic", null, null)
            : new InputTokenBound(status, 1024, "Synthetic", "SyntheticEvidence", null));
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task INPUT_GATE_006_CalculatorReceivesExactSerializedPayload()
    {
        byte[]? received = null;
        using var fixture = new Fixture(memory =>
        {
            received = memory.ToArray();
            return Verified(1024);
        });
        using var response = await fixture.SendAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PayloadBytes, received);
        fixture.AssertTransmittedOnce();
    }

    [Fact]
    public async Task INPUT_GATE_007_CalculatorExceptionIsPreserved()
    {
        var expected = new InvalidOperationException("Synthetic calculator failure");
        using var fixture = new Fixture(_ => throw expected);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        Assert.Same(expected, actual);
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task INPUT_GATE_008_CancellationDuringCalculationPreventsConsumption()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var fixture = new Fixture(_ =>
        {
            cancellation.Cancel();
            return Verified(1024);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.SendAsync(cancellation.Token));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task INPUT_GATE_009_ExpirationDuringCalculationPreventsConsumption()
    {
        var clock = new AdjustableTimeProvider();
        using var fixture = new Fixture(_ =>
        {
            clock.Now = clock.Now.AddMinutes(2);
            return Verified(1024);
        }, clock: clock);
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task INPUT_GATE_010_CalculatorCannotMutateOutgoingValidatedBytes()
    {
        byte[]? received = null;
        using var fixture = new Fixture(memory =>
        {
            received = memory.ToArray();
            Assert.True(MemoryMarshal.TryGetArray(memory, out var segment));
            Assert.NotNull(segment.Array);
            Assert.Equal(PayloadBytes.Length, segment.Count);
            Assert.Equal(PayloadBytes.Length, segment.Array.Length);
            Array.Fill(segment.Array, (byte)'X', segment.Offset, segment.Count);
            return Verified(1024);
        });
        using var response = await fixture.SendAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PayloadBytes, received);
        Assert.Equal(PayloadBytes, fixture.Terminal.Payload);
        using var json = JsonDocument.Parse(fixture.Terminal.Payload!);
        Assert.Equal("gpt-6-luna", json.RootElement.GetProperty("model").GetString());
        Assert.Equal(2048, json.RootElement.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("default", json.RootElement.GetProperty("service_tier").GetString());
        Assert.False(json.RootElement.GetProperty("stream").GetBoolean());
        fixture.AssertTransmittedOnce();
    }

    [Fact]
    public async Task INPUT_GATE_011_NarrowerTrustedCeilingIsEnforced()
    {
        using var fixture = new Fixture(_ => Verified(513), maximumInputTokens: 512);
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(16384)]
    public async Task EstimatedAssessmentBelowOrAtCeilingIsTransmitted(long estimate)
    {
        using var fixture = new Fixture(
            _ => Estimated(estimate),
            estimationPolicy: AllowEstimates());
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task EstimatedAssessmentAboveCeilingIsRejectedWithoutConsumption()
    {
        using var fixture = new Fixture(
            _ => Estimated(16385),
            estimationPolicy: AllowEstimates());
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task MalformedEstimatedAssessmentIsRejectedWithoutConsumption()
    {
        using var fixture = new Fixture(
            _ => new InputTokenBound(
                InputTokenBoundStatus.Estimated,
                null,
                " ",
                "SyntheticEvidence",
                null,
                1024),
            estimationPolicy: AllowEstimates());
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task EstimatedCalculatorCannotMutateOutgoingValidatedBytes()
    {
        using var fixture = new Fixture(memory =>
        {
            Assert.True(MemoryMarshal.TryGetArray(memory, out var segment));
            Assert.NotNull(segment.Array);
            Array.Fill(segment.Array, (byte)'X', segment.Offset, segment.Count);
            return Verified(1024);
        });

        using var response = await fixture.SendAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PayloadBytes, fixture.Terminal.Payload);
        fixture.AssertTransmittedOnce();
    }

    [Fact]
    public async Task AuthorizationExpirationDuringEstimatePreventsTransmissionAndConsumption()
    {
        var clock = new AdjustableTimeProvider();
        using var fixture = new Fixture(_ =>
        {
            clock.Now = clock.Now.AddMinutes(2);
            return Estimated(1024);
        }, clock: clock, estimationPolicy: AllowEstimates());
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public async Task CancellationDuringEstimatePreventsTransmissionAndConsumption()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var fixture = new Fixture(_ =>
        {
            cancellation.Cancel();
            return Estimated(1024);
        }, estimationPolicy: AllowEstimates());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.SendAsync(cancellation.Token));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EstimatedRequestsPreserveStreamingMode(bool streaming)
    {
        using var fixture = new Fixture(
            _ => Estimated(1024),
            estimationPolicy: AllowEstimates(),
            streaming: streaming);
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => fixture.SendAsync(TestContext.Current.CancellationToken, streaming));
        fixture.AssertNotTransmittedOrConsumed();
    }

    [Fact]
    public void INPUT_GATE_012_MissingEvaluatorFailsConstruction()
    {
        var context = new Mock<IProviderRequestAuthorizationContext>();
        using var terminal = new RecordingTerminalHandler();
        Assert.Throws<ArgumentNullException>(() => new OpenAIRequestGateHandler(
            context.Object, new OpenAIRequestValidator(), terminal,
            SyntheticRequestPolicy.CreateEvaluator(), null!,
            new Mock<Organization.Application.Interfaces.Financial.IBudgetReservationService>().Object,
            new Agents.Runtime.Context.UsageExecutionContext()));
    }

    private static InputTokenBound Verified(long bound) =>
        new(InputTokenBoundStatus.Verified, bound, "Synthetic", "SyntheticEvidence", null);

    private static InputTokenBound Estimated(long estimate) =>
        new(InputTokenBoundStatus.Estimated, null, "Synthetic.Estimate", "SyntheticEvidence", null, estimate);

    private static InputTokenEstimationPolicy AllowEstimates() =>
        new(InputTokenAssessmentMode.AllowEstimates, 125, 256);

    private sealed class Calculator(Func<ReadOnlyMemory<byte>, InputTokenBound> calculate)
        : IInputTokenBoundCalculator
    {
        public InputTokenBound Calculate(string provider, string model, ReadOnlyMemory<byte> serializedRequest) =>
            calculate(serializedRequest);
    }

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingTerminalHandler : HttpMessageHandler
    {
        public int Count { get; private set; }
        public byte[]? Payload { get; private set; }
        public bool Streaming { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Payload = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            using var json = JsonDocument.Parse(Payload);
            Streaming = json.RootElement.GetProperty("stream").GetBoolean();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient _client;
        private readonly Mock<IProviderRequestAuthorizationContext> _context = new();
        private readonly Mock<Organization.Application.Interfaces.Financial.IBudgetReservationService> _budgetService =
            SyntheticGateReservationService.Create();
        private readonly ProviderRequestAuthorization _authorization;
        public RecordingTerminalHandler Terminal { get; } = new();

        public Fixture(
            Func<ReadOnlyMemory<byte>, InputTokenBound> calculate,
            int maximumInputTokens = 16384,
            AdjustableTimeProvider? clock = null,
            InputTokenEstimationPolicy? estimationPolicy = null,
            bool streaming = false)
        {
            clock ??= new AdjustableTimeProvider();
            var now = clock.GetUtcNow();
            _authorization = new ProviderRequestAuthorization(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                "SRE", "OpenAI", "gpt-6-luna", "Standard", 2048, streaming, now, now.AddMinutes(1), now);
            _context.SetupGet(x => x.Current).Returns(_authorization);
            _context.Setup(x => x.TryConsume(_authorization.RequestId)).Returns(true);
            var policy = SyntheticRequestPolicy.Create(maximumInputTokens: maximumInputTokens);
            _client = new HttpClient(new OpenAIRequestGateHandler(_context.Object,
                new OpenAIRequestValidator(), Terminal, new ProviderRequestPolicyEvaluator(policy, clock),
                new InputTokenBoundPolicyEvaluator(
                    policy,
                    new Calculator(calculate),
                    estimationPolicy ?? SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy()),
                _budgetService.Object,
                new Agents.Runtime.Context.UsageExecutionContext()));
        }

        public async Task<HttpResponseMessage> SendAsync(
            CancellationToken cancellationToken,
            bool streaming = false)
        {
            var payload = Payload.Replace(
                "\"stream\":false",
                $"\"stream\":{streaming.ToString().ToLowerInvariant()}",
                StringComparison.Ordinal);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            return await _client.SendAsync(request, cancellationToken);
        }

        public void AssertTransmittedOnce()
        {
            Assert.Equal(1, Terminal.Count);
            _context.Verify(x => x.TryConsume(It.IsAny<Guid>()), Times.Never);
            _budgetService.Verify(x => x.Reserve(
                _authorization,
                It.IsAny<InputTokenBound>(),
                It.IsAny<Organization.Contracts.Financial.UsageExecutionContextSnapshot>()), Times.Once);
            _budgetService.Verify(x => x.BindAuthorizationToReservation(
                _authorization.RequestId,
                It.IsAny<Organization.Contracts.Financial.BudgetReservationHandle>()), Times.Once);
            _budgetService.Verify(x => x.ConsumeAuthorization(
                _authorization.RequestId,
                It.IsAny<Organization.Contracts.Financial.BudgetReservationHandle>()), Times.Once);
            _budgetService.Verify(x => x.AuthorizeFirstDispatch(
                It.IsAny<Organization.Contracts.Financial.BudgetReservationHandle>()), Times.Once);
        }

        public void AssertNotTransmittedOrConsumed()
        {
            Assert.Equal(0, Terminal.Count);
            _context.Verify(x => x.TryConsume(It.IsAny<Guid>()), Times.Never);
            _budgetService.Verify(x => x.Reserve(
                It.IsAny<ProviderRequestAuthorization>(),
                It.IsAny<InputTokenBound>(),
                It.IsAny<Organization.Contracts.Financial.UsageExecutionContextSnapshot>()), Times.Never);
        }

        public void Dispose() => _client.Dispose();
    }
}
