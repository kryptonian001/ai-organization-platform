# FIN-BUDGET-001E — Independent review brief

**Issue:** #123 (parent #20 remains open)  
**Branch:** `feature/FIN-BUDGET-001`  
**Evaluated executable reference:** `397fe815843ef8830d92e7db0626041619ea52ed`  
**Accepted starting reference:** `2b9eaf3724c0e716ae1eaa06ec7451925d3ae720` (descendant containing the D final-acceptance document only)  
**Requested review:** BUD-CF-007; minimum enforceable financial boundary, mandatory gate, concurrency, security, and actual application composition.

## Review evidence

Read `01-INTEGRATION-EVALUATION.md` for the grouped evidence matrix, accepted qualifications, execution results, and exact gap. At the executable reference, the branch worktree was clean. The full local deterministic suite passed 1,305/1,305 with no failures or skips; the unchanged repository comparator matched all 1,305 passing identities from CI #69. A non-incremental solution build completed with zero errors and 34 warnings. CI #69 independently passed and used the repository's isolated network-namespace test wrapper. Local test execution was not represented as network-isolated.

Existing tests were executed rather than duplicated. Store contention/failure and rollover tests establish atomic behavior at the store layer. Gate integration tests assert the required pre-terminal committed transition and rejection send counts. Settlement tests use complete synthetic original usage and the genuine calculator where authoritative settlement is qualified. WebAPI tests use actual `Program` composition with synthetic provider transport for keyed calls, identity attribution, unresolved exposure and tool loops.

## Targeted independent review points

1. Confirm the application chain in `Program.cs`, `OpenAIServiceCollectionExtensions.cs`, `OpenAITransportFactory.cs`, `OpenAIRequestGateHandler.cs`, `UsageTrackingChatClient.cs`, and the reservation/settlement services. Distinguish this source trace and actual WebAPI calls from `FinancialCompositionTests`, whose factory replaces keyed chat clients with mocks.
2. Confirm that existing isolated store tests and isolated gate tests prove their respective invariants; do not infer actual keyed shared-capacity execution merely from resolving a singleton.
3. Evaluate the specific **PARTIAL** finding: current actual-host tests do not assert cross-keyed organization contention, same-employee exhaustion through the composed client, a committed reservation at the actual terminal-send seam, or a reservation for each model request in the tool loop. Decide whether the minimal additional synthetic actual-Program assertions described in the evaluation are required for acceptance, or whether the owner accepts this evidence qualification.
4. Preserve D's accepted unresolved-billing and unqualified-conflict qualifications and B's process-local/non-durable scope. Do not reopen accepted architecture or require live-provider settlement readiness, distributed persistence, production activation, or invoice reconciliation.

## Review boundary and requested disposition

No material implementation defect was demonstrated, but the actual-composition evidence gap remains. The implementer made no production or test changes and does not claim independent acceptance. The independent reviewer should either require the localized additional deterministic application test(s) before recommending **FIN-BUDGET-001E — READY FOR INDEPENDENT ACCEPTANCE**, or explicitly record owner acceptance of the stated evidence qualification. Do not initiate FIN-BUDGET-001F or close #123/#20 in this review.