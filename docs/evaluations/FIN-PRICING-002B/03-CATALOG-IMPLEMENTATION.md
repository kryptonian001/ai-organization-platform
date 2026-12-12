# FIN-PRICING-002B catalog implementation

## Implementation

`ModelPricingSnapshot` is a sealed immutable object with one ID per inclusive context band. Cache-write rates are defensively copied into a read-only dictionary; unknown and 12-hour retention resolve as unsupported, while an absent 30-minute rate is missing rather than zero. Rates are decimals and configuration rejects values whose precision cannot be represented exactly.

`IModelPricingCatalog` now exposes `FindSnapshot` and `Resolve`. The single in-memory catalog stores legacy metadata and new snapshots in one immutable entry array. New queries require exact provider, model, tier, region, currency, known input count, timestamp and purpose; they distinguish found, missing, invalid, ambiguous and unauthorized outcomes. Construction validates unique IDs, evidence, valid rates and interval boundaries. Context coverage is validated at every effective-time boundary, including `long.MaxValue` without overflow. Effective intervals are `[from, until)`.

Execution eligibility is limited to Standard Global; Fast is estimation-only. Research-only and not-authorized snapshots cannot resolve for estimation or execution. A price's eligibility never authorizes a provider request; the existing security gate and estimation activation interlock remain unchanged. Provider-effective dates are nullable, and no provider-effective timestamp was inferred.

The checked-in configuration retains the two original legacy records and adds three independently identified snapshots under `Financial:Pricing:Snapshots`. The new Standard snapshots contain the complete approved short/long schedule; the Fast short snapshot retains only the previously accepted rate categories and is estimation-only. The new snapshots are internally effective at the actual 2026-12-12T20:16:00.5845382Z source re-verification time, after the owner's approval. That timestamp is not a provider-effective date. Startup constructs the same catalog through dependency injection and unconditionally requires a complete, active Standard Global schedule. An independent code-defined policy validates both approved context bands, the 922,000-token maximum and all four exact rates in each band; generic catalog validity alone is insufficient. Policy updates require an approved code change, not a mutable configuration change.

To prevent competing rates during the compatibility period, construction rejects a legacy price and an overlapping Global snapshot when their ordinary, cached-read, output or currency values differ over the legacy-supported context range. This check also applies as legacy versions change over time. It does not supply missing cache-write usage or make the legacy lookup context-aware.

## Compatibility limitation and migration

The original `Find` still returns the latest matching legacy entry without region, currency, context or effective-until input, and matches provider case-insensitively. This is retained because accepted startup and financial tests exercise it. `UsageCostCalculator` still uses that method, rejects input above the legacy 272,000-token ceiling and cannot account for cache-write usage; it does not automatically consume the new long-context schedule. The old calculator's estimate behavior for incomplete cache metadata remains a known predecessor limitation, not evidence that missing cache-write usage is zero.

Consequently, a fully unified context-aware financial path and removal of the legacy pricing view are not complete. The smallest safe migration is to carry verified actual region/currency/context and cache-write usage through FIN-PRICING-002C, then switch the actual-cost consumer in FIN-PRICING-002D to `Resolve` and unknown/pending reconciliation semantics with an explicitly approved compatibility migration. Do not select a short-context snapshot for unknown actual input.

`RequireSnapshots` is explicitly enabled in checked-in configuration. Its absence no longer disables validation, and false or malformed values are rejected. Direct legacy catalog construction remains available for compatibility. Synthetic integration hosts explicitly replace the approved-policy validator for their synthetic rates; checked-in-configuration startup tests exercise the real validator without replacement.

ID uniqueness and conflict checks apply to each constructed catalog. Enforcing immutable ID bindings across independently created processes or future configuration changes requires durable version history or equivalent governance, neither of which is introduced here.

## Changed implementation and tests

- `src\Organization.Contracts\Financial\ModelPricingSnapshot.cs` (new)
- `src\Organization.Contracts\Financial\ModelPricingResolution.cs` (new)
- `src\Organization.Application\Interfaces\Financial\IModelPricingCatalog.cs`
- `src\Organization.Infrastructure\Financial\InMemoryModelPricingCatalog.cs`
- `src\Agents.WebAPI\Configuration\ModelPricingConfiguration.cs`
- `src\Agents.WebAPI\Program.cs`
- `src\Agents.WebAPI\appsettings.json`
- `tests\AgentEvaluationTests\Financial\ModelPricingSnapshotCatalogTests.cs` (new)
- `tests\AgentEvaluationTests\Financial\CheckedInPricingSnapshotTests.cs` (new)
