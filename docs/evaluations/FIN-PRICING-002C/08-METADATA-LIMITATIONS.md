# FIN-PRICING-002C - Metadata Limitations

## Unavailable SDK fields

- Typed cache-write count.
- Cache-write tokens by retention category.
- Streaming provider request ID typed property.
- Complete terminal streaming metadata in all SDK paths.
- Typed explicit-null versus absent usage in MEAI `UsageDetails`.

## Streaming

A successful stream enumeration is not evidence that provider billing is complete. `[DONE]`, finish reason, and usage can be independent. Missing usage is unknown. Early disposal and cancellation remain incomplete/cancelled with unknown exposure unless usage was observed.

## Raw metadata

MEAI native raw representation does not provide a verified transport-header mechanism to the usage tracker. The synthetic cache-write fields demonstrate raw/fixture presence only and are not official OpenAI billing schema. No custom raw SSE parser or response-stream interception was added.

## Header propagation

Non-streaming and streaming `x-request-id` propagation exists through the existing authorized gate and request-scoped context. Direct synthetic MEAI clients outside the gate cannot provide verified header evidence. Provider request IDs are never synthesized from internal GUIDs.

## Unknown exposure

Provider failure or cancellation with no usage produces unknown financial exposure. Repeated conflicting streaming usage reports produce ambiguous evidence. Missing usage remains nullable and is never converted to zero.

## Remaining transferred findings

The following remain partially or fully deferred: single-test concurrent real-MAF/independent employee overlap, official cache-write/retention support, streaming provider request ID in direct adapter paths, live provider evidence, and durable exactly-once guarantees.
