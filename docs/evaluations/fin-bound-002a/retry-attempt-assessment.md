# FIN-BOUND-002A — Retry and attempt assessment

**Verified:** 2026-12-10. Synthetic transport only; zero provider calls.

## Installed retry API and default

`OpenAIClientOptions` (OpenAI 2.14.0) inherits `System.ClientModel.Primitives.ClientPipelineOptions` (System.ClientModel 1.15.0). Reflection against the installed assemblies confirms:

```csharp
public PipelinePolicy RetryPolicy { get; set; } // ClientPipelineOptions
public ClientRetryPolicy(int maxRetries);       // System.ClientModel.Primitives
```

The SDK default pipeline uses `ClientRetryPolicy.Default`. The default retry limit is three retries **in addition to** the first transport send. Isolated synthetic responses with HTTP 500 produced four handler sends with default options; `new ClientRetryPolicy(2)` produced three sends; `new ClientRetryPolicy(0)` produced one send. No internet endpoint was used. This confirms attempts to the configured `HttpMessageHandler`, not how many OpenAI-side executions were accepted/billed.

Set the client-wide option when constructing the OpenAI client:

```csharp
var options = new OpenAIClientOptions
{
    RetryPolicy = new ClientRetryPolicy(0),
    // Transport = the host-controlled, redirect-disabled transport
};
```

That is the minimal installed API configuration for one SDK transport try per high-level call. `OpenAIServiceCollectionExtensions` currently installs default `OpenAIClientOptions` without setting `RetryPolicy` (`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:38-40`), so current SDK behavior is four possible sends for retryable failures. The `RetryPolicy` property is client/pipeline scoped; `ChatCompletionOptions` contains no retry property, and reflection of public `ChatClient` overloads found no per-request high-level retry setting. The SDK's `BinaryContent` overload accepts `RequestOptions`, but it is a separate raw-body path and does not expose a per-request retry count.

## Layers and count semantics

| Unit | Present meaning / consequence |
|---|---|
| Logical agent execution | May contain multiple model calls due to tool/function iterations and/or multiple agents. No execution-wide model-call ceiling is registered in `Program.cs`. |
| One `IChatClient` invocation | One entry to `GetResponseAsync` or `GetStreamingResponseAsync`; the adapter makes one corresponding SDK call. |
| One underlying SDK model request | Can be resent by `System.ClientModel` on retryable HTTP/service failures. Default three retries means up to four transport sends for that call. |
| One HTTP transport attempt | One actual send observed by the injected handler. Redirects can add further network exchanges depending on concrete `HttpClient`/handler configuration. Default production redirect behavior was not verified against the installed pipeline configuration. |
| One potentially billable provider execution | Unknown from a local attempt count. A request may have been accepted and billed even if the response was lost; replay may cause another execution. Do not equate transport error with zero provider work or rely on undocumented idempotency. |

M.E.AI's exact-version adapter calls the SDK once for each `IChatClient` invocation and has no retry loop. `UsageTrackingChatClient` invokes its inner client once per invocation; it records failures/cancellations but does not retry (`src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:26-90,117-145`). `OpenAIProcessingTierChatClient` likewise delegates once per invocation (`src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:26-35,56-68`). These layers therefore add no automatic retries.

Microsoft Agent Framework 1.28.0 function calling is a distinct invocation loop: checked-in test `ProcessingTierCompositionIntegrationTests.FIN_MAF_003_FunctionLoopEnforcesEveryRequest` executes one tool and captures two HTTP model requests/usage records (`:116-130`). The sequential workflow test captures four agent model requests (`:133-145`). These are evidence of multiple logical requests, not SDK retries. No finite global maximum is configured by these registrations.

## Redirects and custom transport

A transport/handler can follow a redirect and issue a second network request independently of SDK retry accounting. `OpenAIClientOptions.Transport` is injectable and tests already use `HttpClientPipelineTransport(new HttpClient(handler))` (`SyntheticIntegrationTestHost.cs:70-78`). To claim a strict one-send attempt ceiling, use a host-owned HTTP handler/transport with automatic redirects disabled, reject 3xx instead of following it, and instrument the final transport. Do not infer the effective redirect setting from the custom synthetic handler: that handler does not implement redirects. Explicit proxy, handler retry, and transport-specific retry behavior must also be prohibited or included in the observed count.

## Defensible bound to implement

1. Set `RetryPolicy = new ClientRetryPolicy(0)` in the host-owned singleton `OpenAIClientOptions`.
2. Configure a transport that does not automatically redirect and does not retry; test the actual selected transport.
3. Put an atomic attempt gate immediately before each HTTP send. Charge/consume the attempt before sending because a cancelled/lost response may follow provider acceptance. The gate must refuse attempts beyond the approved allowance.
4. Separately cap `IChatClient` calls across a complete logical agent execution, including tool-loop iterations and every agent in a workflow. `ClientRetryPolicy(0)` alone does not bound that count.
5. For streaming, consume the attempt budget when enumeration causes the request to be sent, before forwarding bytes. A stream abandoned after send remains consumed; cancellation does not refund it.
6. Treat each transport attempt as potentially billable unless the provider guarantees otherwise. Calculator `MaximumAttempts` must cover these actual attempts, not just invocations.

`RequestCostBoundPolicy.MaximumSupportedAttempts` and `RequestCostBoundInput.MaximumAttempts` describe numbers but are not attached to any request middleware today. The calculator requires a verified attempt limit (`RequestCostBoundCalculator.cs:95-107`); current default retries make an assumption of one incorrect.

## Evidence classification

- **Verified against installed SDK:** retry property/base type, public signatures, client-level scope, SDK adapter invocation pattern.
- **Verified through synthetic transport:** default = 3 retries plus initial send (4), configured 2 = 3 sends, configured 0 = 1.
- **Inferred:** lost-response retries can generate multiple billable provider executions; bounded by each outgoing send if all downstream retry/redirect paths are disabled.
- **Unverified:** production default transport redirect behavior and provider billing/idempotency behavior on retries or rejected requests.
- **Blocked today:** a finite logical agent/workflow attempt maximum and exact cost-per-transport-attempt policy.

## Sources

- Installed System.ClientModel 1.15.0 XML: `ClientPipelineOptions.RetryPolicy`, `ClientRetryPolicy` and constructor members under `C:\Users\josep\.nuget\packages\system.clientmodel\1.15.0\lib\net10.0\System.ClientModel.xml`.
- API reference (current docs, package page may show a newer package): https://learn.microsoft.com/en-us/dotnet/api/system.clientmodel.primitives.clientretrypolicy?view=azure-dotnet (checked 2026-12-10).
- Exact adapter source v10.11.0: https://github.com/dotnet/extensions/blob/v10.11.0/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIChatClient.cs.
- OpenAI SDK retry description: https://github.com/openai/openai-dotnet (checked 2026-12-10); exact installed retry behavior independently measured using synthetic HTTP.
