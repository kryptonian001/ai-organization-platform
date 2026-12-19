using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using System.ClientModel.Primitives;
using Organization.Application.Services.Security;

namespace AI.OpenAI.Transport;

public sealed class OpenAITransportFactory : IDisposable
{
    private readonly HttpClient _httpClient;

    public OpenAITransportFactory(
        IProviderRequestAuthorizationContext authorizationContext,
        OpenAIRequestValidator validator,
        HttpMessageHandler terminalHandler,
        IProviderRequestPolicyEvaluator policyEvaluator,
        InputTokenBoundPolicyEvaluator inputTokenBoundPolicyEvaluator,
        IBudgetReservationService budgetReservationService,
        IUsageExecutionContext executionContext)
    {
        var gate = new OpenAIRequestGateHandler(
            authorizationContext,
            validator,
            terminalHandler,
            policyEvaluator,
            inputTokenBoundPolicyEvaluator,
            budgetReservationService,
            executionContext);

        _httpClient = new HttpClient(gate)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public HttpClientPipelineTransport CreateTransport()
    {
        return new HttpClientPipelineTransport(_httpClient);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}