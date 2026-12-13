# 6. Implementation Handoff

## Verified APIs

- `ChatClient.CompleteChatAsync`
- `ChatClient.CompleteChatStreamingAsync`
- `ClientResult.GetRawResponse()`
- `native.AsIChatClient()`
- `IChatClient.GetResponseAsync`
- `IChatClient.GetStreamingResponseAsync`
- `UsageDetails`, `AdditionalProperties`, and `ChatResponse.RawRepresentation`
- `UsageTrackingChatClient`
- `InMemoryUsageRecorder`

## Unresolved capabilities

- Streaming provider request-ID extraction.
- Official cache-write provider field support.
- Provider-reported monetary expenditure.
- Invoice reconciliation.
- Durable metadata persistence.
- Production response interception.

## FIN-PRICING-002C recommended task

Implement only after provider-supported schema evidence is available. Capture provider request IDs and cache-write fields through an explicit testable transport boundary. Do not infer provider identity or prices. Preserve unknown and cancelled usage semantics.
