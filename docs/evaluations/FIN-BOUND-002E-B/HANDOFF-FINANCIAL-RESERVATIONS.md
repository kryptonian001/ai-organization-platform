# Handoff: Financial Reservations

## Accepted Assessment

The evaluator accepts verified assessments in both modes and estimated assessments only in `AllowEstimates`. In production, startup rejects `AllowEstimates`, so estimates cannot authorize inference and remain a future reservation-integration input.

## Future Integration Location

Add mandatory monetary reservation enforcement at the existing accepted-assessment point in `OpenAIRequestGateHandler`, after `Evaluate` succeeds and before authorization consumption and terminal transmission.

## Estimated vs. Verified Semantics

Cost calculations must preserve that estimated tokens are estimates and never verified bounds. Only verified assessments may retain verified-bound behavior. Estimated values must not be substituted for actual usage or reported as actual provider spending.

## Reconciliation

Future reservation accounting must reconcile estimates against actual usage returned by the provider and adjust or release reservations accordingly. Unknown actual usage must remain null.

## Startup Replacement

Replace the temporary `AllowEstimates` startup rejection in `InputTokenEstimationPolicyConfiguration` only when implemented monetary reservation enforcement is present and mandatory. Do not add environment bypasses or configuration switches permitting unbudgeted inference.

## Outstanding Work

- Verify pricing for cache writes and actual billing semantics.
- Complete live calibration of the estimation heuristic.
- Verify provider-certified pricing and cache-write behavior.
- Establish provider spending-limit enforcement.

## 12,902-Byte Effective Ceiling

Under the checked-in default, 12,902 serialized bytes estimate to 16,384 tokens. Larger serialized payloads may estimate above the 16,384-token ceiling and are operationally rejected. This is an effective payload ceiling for the current engineering policy, not a verified provider token bound.
