using Organization.Application.Interfaces.Security;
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
        InputTokenBoundPolicyEvaluator inputTokenBoundPolicyEvaluator)
    {
        var gate = new OpenAIRequestGateHandler(
            authorizationContext,
            validator,
            terminalHandler,
            policyEvaluator,
            inputTokenBoundPolicyEvaluator);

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