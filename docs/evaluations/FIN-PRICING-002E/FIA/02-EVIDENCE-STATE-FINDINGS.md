# FIN-PRICING-002E FIA — Billing-evidence state findings

## Findings and remediation

### FIA-R1-SRC-001 — Explicit billing evidence contradictions

The starting estimator checked value equality only when an evidence item was `Available`. Thus an explicitly `Unavailable`, `Unsupported`, or otherwise non-available item could coexist with a populated recorded count and pass that part of validation. Such input is contradictory or unsupported evidence, not merely incomplete evidence.

The estimator now rejects a populated recorded count paired with an explicit non-available token-evidence state, a mismatching available value, a null available value, a negative available value, an undefined status/source, or an unsupported authoritative source. It also rejects populated recorded usage when metadata itself explicitly reports `Missing`, `ExplicitNull`, or `Unavailable`; `Unsupported` and `Ambiguous` metadata are rejected. `ProviderUsageObserved` must not contradict populated counts. Streaming completion evidence that contradicts the recorded execution status is rejected.

### FIA-R1-SRC-002 — Missing metadata is not the same as an explicit contradiction

The policy does not infer a conflict solely from absent evidence. A null `MetadataEvidence` object and an omitted optional token-evidence item remain distinguishable from an explicit `Unavailable` item. Existing recorded-usage estimation scenarios with no metadata remain supported; omitted cached-input evidence uses the ordinary input rate and retains a structured assumption. This preserves the previously permitted incomplete-metadata case without treating an explicit unavailable/unsupported count as evidence for a populated value.

A positive cache-write count remains an exception requiring explicit evidence under the stricter category-specific rule documented in `03-CACHE-WRITE-INTEGRITY.md`. Actual-cost validation remains stricter and unchanged.

### FIA-R1-SRC-003 — Cached-input rate must follow evidence

The starting estimator selected the cached-input rate whenever `CachedInputTokens` was populated, even where no metadata item established that cached count. It now applies the cached rate only when the corresponding evidence item is `Available`; otherwise the recorded cached count remains unmodified and the estimator uses the ordinary input rate with `CachedInputPricedAtOrdinaryRate`. The source record's evidence is never rewritten to zero or to an inferred value.

### FIA-R1-SRC-004 — Positive cache-write evidence bypass

The starting positive cache-write branch did not require an overall cache-write metadata item when retention evidence was present. A positive charge could therefore be derived without the required overall raw-provider evidence. The estimator now requires a positive recorded count, matching `Available` overall evidence sourced from `VerifiedRawProviderResponse`, exactly matching verified retention evidence, canonical authorized retention, and an approved matching snapshot rate.

## Regression evidence

Focused tests in `EstimatedUsageCostCalculatorTests` cover all six usage categories (input, output, total, cached input, cache-write, reasoning), the relevant evidence statuses and values, explicit zero, undefined enum values, metadata/source consistency, and streaming consistency. The tests distinguish:

- no metadata object;
- an absent optional evidence item;
- explicit `Missing`, `ExplicitNull`, `Unavailable`, or `Unsupported` evidence;
- a populated but unsupported or contradictory value.

The initial regressions were executed against the starting implementation and failed before remediation; the pre-remediation output is retained as `targeted-red.txt` in the session baseline evidence directory. After remediation, the focused estimator class passed **18/18**. The full final suite passed **1,146/1,146**; exact baseline identity comparison found no missing or regressed starting pass.

## Boundaries

Only the modern estimator, its deterministic tests, and a composition test fixture changed. `ActualUsageCostCalculator`, its formula and evidence requirements, the recorder, the conservative request-bound calculator, pricing schedules, provider execution authorization, and runtime estimate activation were not changed. No synthetic evidence is presented as proof of official provider billing behavior.
