# Architecture Decision: FIN-BOUND-002E-B

## Decision

- OpenAI Chat Completions remains the retained execution API.
- Responses and Conversations migration is deferred; no Responses or Conversations execution was implemented.
- Microsoft Agent Framework and `IChatClient` remain in use.
- The mandatory OpenAI transport gate remains in the send path.
- `IInputTokenBoundCalculator` remains the estimator abstraction.
- Input-token values returned as `Estimated` are local, deterministic engineering estimates, not verified or provider-certified bounds.

## Policy

The initial 125% safety percentage and 256-token framing allowance are engineering heuristics. They are not mathematical guarantees and must not be represented as verified upper bounds.

Production is permanently blocked in this implementation: the checked-in `Mode` is `VerifiedOnly`, and application startup rejects `AllowEstimates` with the required monetary-reservation reason.

## Residual Risk

Provider spending-limit enforcement and monetary reservations are delayed. For the MVP, the residual financial risk is accepted: production inference remains blocked instead of being authorized without reservation enforcement.

## Future Change Boundary

Estimated assessments may only become authorization-eligible after mandatory financial reservation enforcement is implemented. Verified semantics must remain distinct from estimates, and estimates must later be reconciled against actual provider usage.
