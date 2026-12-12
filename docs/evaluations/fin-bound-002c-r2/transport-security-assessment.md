# FIN-BOUND-002C-R2 Transport Security Assessment

## Result and boundary

The configured OpenAI request path passed the R2 deterministic review. This assessment is confined to source behavior, installed-package metadata, and synthetic terminal-handler tests. It is not a live-provider test, process-wide isolation proof, or a full independent assessment of every provider implementation.

## Enforcement order

`OpenAIRequestValidator.ValidatePayload` validates root shape/duplicate properties, messages, then function tools (`ValidateTools`), then tool choice (`ValidateToolChoice`), followed by response format and stream options. The gate buffers content with a 4 MiB byte cap, validates a request snapshot and payload, rechecks cancellation, consumes the specific authorization, and only then calls `base.SendAsync`. Thus malformed/unsupported tool choice and invalid function declarations are rejected before authorization consumption and before terminal transmission.

The source uses `HashSet<string>(StringComparer.Ordinal)` for declared function names. Named function choices must be a nonblank JSON string and exactly present in that set. Duplicate function declaration names reject. Recursive duplicate-property detection applies to the parsed JSON tree. Choice objects allow only `type` and `function`; nested selected-function objects allow only `name`.

## R2 requirement evidence

| Requirement | Evidence/result |
|---|---|
| Omitted, `none`, `auto` accepted | Gate theory covers omitted choice, both string modes, with and without declarations. |
| `required` requires valid function tools | Positive case with a valid declaration; omitted/empty declaration cases reject. `ValidateTools` runs before choice validation. |
| Named choice is exact declared function | Exact declared choice accepted; undeclared and differently-cased name rejected. Ordinal comparison is explicit in the implementation. |
| Unsupported/hosted discriminator rejected | `web_search` and `computer_use_preview` choices reject; hosted function tool declarations are separately rejected by existing tests. |
| Invalid choice JSON kinds rejected | Unknown strings, null, booleans, numbers, arrays and empty/unsupported objects are covered with controlled reasons. |
| Missing/invalid function and name rejected | Missing, null, array and empty selected-function objects; missing, blank, whitespace and numeric names; invalid declared names all reject. |
| Unknown choice fields and duplicate JSON rejected | Choice extra field and nested function extra field reject; duplicate choice fields and duplicate nested `name` reject. Recursive duplicate checks cover the whole payload. |
| Duplicate declarations rejected | Duplicate function name declaration rejects before choice validation. |
| Rejection is gate-side and sends nothing | Direct gate tests assert exact `ProviderRequestRejectedException.Reason` and zero terminal requests. Application-level test finds the same specific exception/reason in the SDK error chain and observes zero terminal requests. |
| Authorization lifecycle | Rejected choice leaves the same authorization current. A subsequent valid request in that scope sends once and consumes it; application scope disposal leaves no current authorization. |
| Payload identity and serialization exception | Gate test compares accepted UTF-8 bytes to terminal bytes. Failing serialization test asserts the exact original exception instance, zero sends, and authorization still current. |
| Application composition and usage record | Auto choice travels through actual registered IChatClient/SDK composition with a synthetic terminal. Undeclared specific choice records failed usage with matching request/execution/assignment IDs and null token counts. |

## ChatToolMode package check

Resolved `Microsoft.Extensions.AI.Abstractions` is 11.0.1. The installed net10.0 XML documents `ChatOptions.ToolMode` and states null is treated the same as `ChatToolMode.Auto`; it documents Auto, None, RequireAny and `RequireSpecific(string)`. Integration tests compile and run against this resolved package. The Auto integration test accepts omission (the documented default-equivalent form) and, when `tool_choice` appears in the captured synthetic payload, requires the string `auto`. The application rejection test uses the installed `RequireSpecific("unknown_tool")` API and verifies gate-policy rejection. This checks application behavior and accepted wire representations without asserting that Auto must be emitted explicitly.

## Prior FIN-BOUND dispositions and regression

The complete 479-execution AgentEvaluationTests suite passed. This preserves the prior R1 dispositions:

- F002C-01: remediated.
- F002C-02: remediated within the deterministic configured path; R2 tool-choice hardening is closed.
- F002C-03: remediated within configured application path.
- F002C-04: remediated for approved scope-level semantics.
- F002C-05: remediated.
- F002C-06: remediated with bounded synthetic redirect evidence.
- F002C-07: reconciled, with historical test-count limitation retained.

Existing test families exercised mandatory transport enforcement, authorization and concurrent consumption, request snapshot identity, output-token limit, SDK retry restrictions, usage and correlation, streaming lifecycle, function calling, structured output, sequential workflows, cancellation, and exception preservation. No live provider request was made.

## Dependency, external activity, and limitations

Production and test resolved graphs contain System.ClientModel 1.15.0. Other requested versions align: .NET 10 target/runtime, Microsoft Agent Framework 1.28.0, OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, and Microsoft.Extensions.AI.Abstractions 11.0.1. No unexpected dependency change was found.

Provider requests: **0**. Provider-request attempts: **0**. API expenditure: **$0.00**. Tests use synthetic responses. The production SocketsHttpHandler test inspects redirect/cookie/proxy settings only, without sending.

No claim is made for live provider compatibility, verified input-token bounds, full billing coverage, monetary reservations, persistent financial controls, durable replay prevention, process-wide network/credential isolation, authenticated authorization issuance, employee-level function-tool authorization, or execution-wide model request limits. The 4 MiB bound is bytes, not tokens. The documented terminal-handler disposal ownership limitation is unchanged; this evaluation found no new evidence establishing a defect there.