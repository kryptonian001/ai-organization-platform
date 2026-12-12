# FIN-PRICING-002C - Baseline and SDK Verification

- Starting branch: `feature/FIN-PRICING-002C`
- Starting/current commit: `a1f32f3328700cd1d74bbdd7bf5c195a3b747ab7`
- HEAD is the accepted predecessor and is exactly the accepted commit.
- The worktree was clean before implementation.
- Accepted baseline: 895 passing, 0 failed, 0 skipped.
- Starting clean baseline build: 34 warnings, 0 errors.
- Final incremental build: successful, 0 warnings, 0 errors.
- Final full test execution: 895 total, 895 passed, 0 failed, 0 skipped.

## R1 verification

R1 started on `feature/FIN-PRICING-002C` at `338f865d93dad04b0880f70c4bc7555b7ec95471` with a clean worktree; both implementation and accepted predecessor commits were ancestors. The installed SDK was 11.0.101 and the test target was net10.0. The R1 clean build had 34 warnings and no errors. The 895 results above are historical, not R1 results.

## Dependencies

Verified project references match the approved baseline: .NET 10, Microsoft.Agents.AI 1.28.0, Microsoft.Extensions.AI.Abstractions 11.0.1, Microsoft.Extensions.AI.OpenAI 10.11.0, OpenAI 2.14.0, and xUnit.v3 4.0.4. Moq is 4.21.0. System.ClientModel is resolved through OpenAI 2.14.0 and was 1.15.0 in the predecessor assessment. No dependency was upgraded.

## Architecture

The implementation reuses `UsageTrackingChatClient`, `StreamingUsageAccumulator`, `InMemoryUsageRecorder`, `UsageExecutionContext`, `OpenAIProcessingTierChatClient`, `OpenAIRequestGateHandler`, `OpenAITransportFactory`, and the existing authorization scope. No persistence, event bus, or alternate provider client was introduced.

## Verified SDK capabilities

The native SDK exposes input, output, total, cached input, reasoning, reported model, and reported service tier in non-streaming and streaming usage/update types. Response-header `x-request-id` is accessible only through the verified transport response. The SDK type exposes no typed provider request-ID property on `ChatCompletion` or `StreamingChatCompletionUpdate`. Cache-write and retention fields are absent from typed SDK properties. Streaming terminal evidence is not sufficient to distinguish all successful enumeration/no-finish-marker cases.

## Adapter and runtime boundaries

MEAI preserves native usage and model/tier fields where supported. It collapses explicit-null and absent usage into null in the observable usage abstraction. `RawRepresentation` remains available for native OpenAI types. Streaming repeated usage reports remain ambiguous in `SingleReportOnly` mode. The synthetic terminal transport fails closed and cannot fall back to a real provider; this does not establish operating-system network isolation for the full test process.
