# FIN-PRICING-002C - Provider Extraction Matrix

| Field | Native SDK | MEAI | Raw/header | Streaming | Verified method | Limitation |
|---|---|---|---|---|---|---|
| Input | Available | Available | Available | Available | `UsageDetails.InputTokenCount` / typed SDK usage | None |
| Output | Available | Available | Available | Available | Typed usage | None |
| Total | Available | Available | Available | Available | Typed usage | None |
| Cached input | Available | Available | Available | Available | `InputTokenDetails.CachedTokenCount` | None |
| Reasoning | Available | Available | Available | Available | `OutputTokenDetails.ReasoningTokenCount` | No double-counting; subset of output |
| Reported model | Available | Available | Available | Available in updates | `ChatCompletion.Model` / `ChatResponseUpdate.ModelId` | Missing remains null |
| Reported tier | Available | Available through additional property | Available native raw type | Available in updates | `ChatCompletion.ServiceTier` / update raw tier | Unsupported tier remains `Unsupported:*` |
| Cache write | Unsupported typed | Unsupported | Synthetic fixture only | Not verified | No typed extraction | Official schema not established |
| Cache retention | Unsupported typed | Unsupported | Synthetic fixture only | Not verified | No typed extraction | No category authorization |
| Provider request ID | Header only | Not propagated by MEAI | `x-request-id` | Header where response headers reach gate | Existing `OpenAIRequestGateHandler` plus request-scoped metadata context | Streaming direct synthetic adapters outside the gate have no header evidence |
| Provider completion ID | `ChatCompletion.Id` | Additional property in processing-tier adapter | Native raw type | No verified typed `StreamingChatCompletionUpdate.Id` | Native non-streaming ID | Streaming remains unavailable |
| Stream terminal evidence | Partial | Partial | `[DONE]` fixture only | Unverified complete | Enumeration plus usage/finish observations | `[DONE]` or finish absence does not prove provider billing completeness |

Evidence is marked unsupported or unavailable where the SDK/adapter cannot establish official semantics. Synthetic cache-write fields are not represented as provider-supported billing evidence.
