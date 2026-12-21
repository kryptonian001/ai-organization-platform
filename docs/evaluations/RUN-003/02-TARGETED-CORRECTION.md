# RUN-003 - Targeted lifecycle admission correction

- **Status:** Submitted for independent evaluation and human approval; not an acceptance decision.
- **Starting merge:** `bda71ff851a04c04e71b63f6bc08d2043467a79b`
- **Implementation revision:** `6785e6a1483d3821da3c21e874fb1bf476161dcd`
- **Issue:** [#37](https://github.com/kryptonian001/ai-organization-platform/issues/37)

## Finding and correction

The [independent acceptance report](https://github.com/kryptonian001/ai-organization-platform/blob/671b7c9a7e93f806e28fb8239d1adee21efe6756/docs/evaluations/RUN-003/01-INDEPENDENT-ACCEPTANCE.md) identified that the public lifecycle store and runner accepted an omitted work-item seed, allowing an execution with no work item and, in the delegation case, completion without a recorded plan.

The lifecycle store interface and runner now require a `WorkItemSeed`; both implementations reject null before admission or invocation. The store constructs and validates the work item before inserting it and the lifecycle record under the existing admission lock. Duplicate identity and active-execution checks still precede insertion. Terminal transitions require the corresponding work item rather than conditionally bypassing its checks. The two existing WebAPI paths continue to supply their existing organization and objective seeds; their HTTP contracts and behavior are unchanged. Existing lifecycle tests now pass a valid seed, and tests completing a delegation record the required empty plan. Existing test names and assertions were retained.

This changes the public in-process API signature: callers must provide the seed, and runner callers must explicitly provide a cancellation token. It does not introduce durable or distributed persistence, general authorization, work acceptance, production activation, or a live-provider capability.

## Verification

- [CI #166](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50713830631) ran the first implementation revision `e9412f4d34c988909b99d27351fe612f1af8fe7f`: 1,444 passed, zero failed/skipped; the build had 35 warnings, including a new nullable warning caused by moving an existing argument expression.
- The final implementation restores the existing expression evaluation order without suppressing warnings. [CI #167](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50714189655) ran exact SHA `6785e6a1483d3821da3c21e874fb1bf476161dcd` and succeeded: **1,444 passed, zero failed, zero skipped; current build 0 errors and 34 warnings**. Its selected baseline was the first implementation revision: 1,444 passed and no lost passing identities or multiplicities.
- The unchanged repository comparator was also run on downloaded raw current CTRF reports from independently dispatched [CI #163](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50712721859), the accepted merged baseline, and CI #167. It reported **1,438 baseline passed, 1,444 current passed, and no previously passing identities or multiplicities lost**.
- Six new test executions cover null seeds for both purposes, invalid seed cleanup and subsequent admission using the same ID, duplicate ID rejection while active and after completion, refusal to complete delegation without a plan, and runner refusal before invoking the operation. Existing actual-host WebAPI, concurrency and lifecycle tests are part of the 1,444 passing executions.
- The unchanged CI workflow runs discovery and tests via a fresh network namespace with loopback only; restore and build run outside that isolation. No live provider requests or unisolated local tests were performed. CI artifacts contain CTRF, TRX, test output and comparator evidence, subject to GitHub retention.

The implementation and verification were performed by the same agent; CI success is not independent architectural acceptance. Human review, a separate independent evaluation, and any merge or issue closure remain separate decisions. Authorized external API expenditure remains $0.00.
