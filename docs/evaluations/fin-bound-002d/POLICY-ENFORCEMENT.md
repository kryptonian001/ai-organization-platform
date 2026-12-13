# FIN-BOUND-002D Policy Enforcement

## Trusted Policy Load

`ProviderRequestPolicyConfiguration.Load` requires:

- `Security:ProviderRequestPolicy` section
- Provider
- Model
- Processing tier
- Maximum output tokens
- Maximum authorization lifetime seconds
- Streaming allowance
- Non-streaming allowance

It rejects missing, malformed, mismatched, and excessive values at startup.

## Enforcement Points

1. **Startup composition**: `ProviderRequestPolicy` is loaded once and registered as a singleton.
2. **Evaluator construction**: `ProviderRequestPolicyEvaluator` receives the policy and `TimeProvider` and retains them.
3. **Authorization scope creation**: `ProviderRequestAuthorizationContext.BeginScope` calls evaluator validation before installing state.
4. **Transport gate**: `OpenAIRequestGateHandler.SendAsync` validates the current authorization before payload processing and again after serialization.
5. **Consumption**: `TryConsume` is atomic and occurs only after independent policy, payload, and availability checks.

## Boundaries

- Approved maximum output tokens: 2048
- Approved maximum authorization lifetime: 120 seconds
- Approved provider: OpenAI
- Policy model and tier must match runtime configuration
- Streaming and non-streaming restrictions are independently enforced

## Verified Behavior

Policy tests and transport tests passed, including exact boundaries, one-tick-beyond lifetime, unauthorized payload/provider/model/tier combinations, narrow output limits, mode restrictions, and zero terminal sends.
