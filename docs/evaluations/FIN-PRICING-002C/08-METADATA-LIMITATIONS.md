# FIN-PRICING-002C - Metadata Limitations

## Unavailable SDK fields

- Typed cache-write count.
- Cache-write tokens by retention category.
- Streaming provider request ID typed property.
- Complete terminal streaming metadata in all SDK paths.
- Typed explicit-null versus absent usage in MEAI `UsageDetails`.

## Streaming

A successful stream enumeration sets `StreamCompletedSuccessfully` to true but is not evidence that provider billing is complete. Failed, cancelled and incomplete streams set it to false; non-streaming requests use null. `StreamingTerminalStatus` remains `Unavailable` in all cases. `[DONE]`, finish reason, and usage can be independent. Missing usage is unknown. Early disposal and cancellation remain incomplete/cancelled with unknown exposure unless usage was observed.

## Raw metadata

MEAI native raw representation does not provide a verified transport-header mechanism to the usage tracker. The synthetic cache-write fields demonstrate raw/fixture presence only and are not official OpenAI billing schema. No custom raw SSE parser or response-stream interception was added.

## Header propagation

Non-streaming and streaming `x-request-id` propagation exists through the existing authorized gate and request-scoped context. Direct synthetic MEAI clients outside the gate cannot provide verified header evidence. Provider request IDs are never synthesized from internal GUIDs.

## Unknown exposure

Provider failure or cancellation with no usage produces unknown financial exposure. A missing request ID or header does not establish non-transmission. Terminal invocation does not prove provider receipt. Repeated conflicting streaming usage reports produce ambiguous evidence. Missing usage remains nullable and is never converted to zero.

The 30-minute cache-write pricing category is approved, but actual cache-write usage and retention have not been established by verified provider billing metadata and must remain unknown. Twelve-hour cache-write pricing remains unauthorized.

## Remaining limitations

Controlled concurrent streaming and its interruption variants have actual-recorder tests. Structured marker routing and its unmatched/ambiguous cases have deterministic tests; document 06 maps all 100 requirements with remaining limitations explicitly classified. Official cache-write/retention support, streaming provider request ID in direct adapter paths, live provider evidence, and durable exactly-once guarantees remain unavailable or outside scope. The registered real-MAF/independent employee overlap also has a deterministic test.
