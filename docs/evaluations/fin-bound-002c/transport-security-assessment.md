# FIN-BOUND-002C Transport Security Assessment

## Boundary inspected

Production `Program.cs` registers four keys (`CTO`, `SRE`, `SoftwareEngineer`, `QAEngineer`) as usage-tracked clients over keyed `OpenAIProcessingTierChatClient` instances. `AddOpenAIProviderClients` makes a new SDK client with a fixed OpenAI endpoint, a transport from `OpenAITransportFactory`, and zero retries. The factory uses `OpenAIRequestGateHandler` in front of the registered terminal handler. The API adapter rejects non-null host `OpenAIClientOptions.Transport` and noncanonical non-null `Endpoint` before constructing each provider client.

The provider-independent authorization record is in `Organization.Contracts`; `IProviderRequestAuthorizationContext` is in `Organization.Application`. `AI.OpenAI` references those projects but not `Agents.Runtime`. The runtime implementation is `AsyncLocal`-scoped and is composed by the Web API.

## Verification matrix

| Check | Source behavior | Deterministic evidence |
|---|---|---|
| Authorization required | Gate reads `Current` and throws before forwarding if absent. | GATE_010 direct gate test: specific rejection and 0 sends. |
| Expiration / single consume / atomic consume / revocation | Expiration and state status are checked; `Interlocked.CompareExchange` makes consumption single-winner; disposal marks state revoked; inherited references share state. | GATE_002 through GATE_008 cover disposed, consumed, expired, wrong ID, atomic race, separate executions, inherited revocation. |
| HTTP method | POST only. | GET, PUT, DELETE rejected with 0 sends. |
| Destination | Absolute HTTPS, `api.openai.com`, port 443, `/v1/chat/completions`, no query, fragment, or userinfo. | HTTP, foreign host, wrong path/port and query cases rejected. Fragment/userinfo are source-only. |
| Host override | Null or exact `api.openai.com` accepted (case-insensitive). | Not tested. A host value including a port is not equal and is rejected. |
| Content type / encoding | `application/json` media type required; `Content-Encoding` must be empty. | Not tested. |
| Size | `Content-Length` above 4 MiB is rejected; content is buffered with a 4 MiB cap and measured again. | No exact/over-limit or unknown-length test. Source-inspected. |
| Serialized payload | Validates provider/tier, exact model, default service tier, `reasoning_effort=none`, positive exact max output token limit and streaming mode. Rejects malformed JSON, unknown root properties and duplicates recursively. | Tests cover model/tier/reasoning/output limit, malformed/incomplete JSON, top-level duplicate model and `n:2`; nested duplicate, content/tool and explicit stream-mismatch cases absent. |
| Unsupported content/tool | Only text content parts and function tools/tool calls are accepted. | Source-inspected; no negative gate cases. |
| Payload identity | Parses a buffered byte array, then constructs new `ByteArrayContent` from those bytes for transmission. Revalidates the cloned envelope. | GATE_009 compares exact bytes observed by the terminal handler for one accepted body. Mutation/race boundary and headers are not tested. |
| Streaming | `UsageTrackingChatClient` wraps only the first enumerator advancement in the scope, clears the local authorization before awaiting, disposes scope before the first `yield`; later advances have no new scope. | Real synthetic streaming requests pass and failures/cancellation are covered elsewhere; no test observes `Current` between yielded updates or early disposal in this exact gated pipeline. |
| Retry and redirect | SDK options explicitly set `ClientRetryPolicy(0)`; production terminal handler sets `AllowAutoRedirect=false`, cookies/proxy disabled. | Retry-on-error composition test passes and confirms one synthetic send. Redirect setting only source-inspected. |
| Service discovery | Adapter's provider client surface does not return the raw `OpenAI.Chat.ChatClient` from `IChatClient.GetService`. SDK client is created internally, not registered as a DI service. | GATE_COMP_002 tests `GetService` only. No raw SDK call through factory transport and no exhaustive DI resolution assertion. |
| Host options | Non-null transport replacement and noncanonical endpoint are rejected; created client uses new options and the gated transport. The SDK endpoint option documentation says an unset endpoint uses its default; the implementation explicitly fixes the created client endpoint. | No focused hostile options DI tests. Default application composition does resolve and exercise synthetic requests. |

## Bypass and threat limits

- The configured keyed provider path has no demonstrated ungated send route. Direct adapter calls without usage authorization fail before the injected handler in current tests, but those two app-level assertions use `ThrowsAnyAsync<Exception>` and are insufficiently specific. The direct gate test uses the expected rejection type.
- The SDK `ChatClient` is not returned by the adapter service-discovery test, and it is not registered directly in the application container. A raw SDK call using the factory-provided gated transport is source-predicted to hit the same gate, but is not independently tested.
- `HttpClientPipelineTransport` remains in two standalone direct-SDK tests: `OpenAIProcessingTierTests` and `OpenAIRetryPolicyTests`. These deliberately test independent SDK compatibility/retry behavior and use synthetic handlers. They are not app-host provider paths.
- `SocketsHttpHandler.AllowAutoRedirect=false` prevents automatic redirect following on the default production terminal handler. This does not prevent code from replacing services before client creation, creating another handler/client, using reflection, or using the process's credentials/network outside this composition.
- The terminal handler is a trusted DI seam; host/test code can replace it. The gate constrains requests only when traffic traverses that configured handler chain.
- Credentials are supplied from application settings to `ApiKeyCredential`; the gate does not create process isolation or prevent other in-process code from accessing credentials. Arbitrary host/process/network bypass is out of scope.
- The in-memory authorization record has no cryptographic issuer/signature and no process-persistent used-ID ledger. The trusted application code creates fresh GUIDs, and the context atomically consumes each state once. A party able to invoke `BeginScope` can mint an in-process authorization or reuse an ID in a new state; this is not a hostile-code security boundary.
- Zero SDK retries and the `System.ClientModel` policy setting do not independently establish no lower-level connection replay in all runtime versions. No transport-level retry experiment against a real network was attempted.

## Overall assessment

**Partial assurance:** the intended application transport path is structurally gated and all applicable deterministic integration tests passed without live provider access. High-confidence claims are limited to that DI composition and the exact code paths/test cases listed above. Unsupported headers/body/tool edge cases, raw-SDK transport usage, exhaustive DI escape checks, and streaming inter-yield observation remain unverified. No process-wide or financial enforcement guarantee is claimed.
