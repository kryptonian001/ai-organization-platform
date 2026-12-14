# FIN-PRICING-002D - Financial Result Contracts

## Result shape

`Organization.Contracts.Financial.UsageCostRecord` is the provider-independent per-request result. It retains the internal request ID; nullable execution and assignment IDs; employee and organization identities where available; provider; requested and reported model/tier; provider request and completion IDs; request occurrence and calculation times; region/currency; immutable pricing snapshot ID and billing profile; amount and category costs; category billing evidence; reason; and reconciliation status.

The result uses nullable monetary values. A null `TotalCost` means no complete calculated amount is represented; it is not zero. `UsageCostStatus` distinguishes `Calculated`, `KnownZero`, `Unknown`, `MissingPricing`, `IncompleteUsage`, `InvalidUsage`, `UnsupportedPricing`, `UnsupportedBillingEvidence`, `UnauthorizedPricing`, `AmbiguousPricing`, `ArithmeticOverflow`, and `Estimated`. The current actual calculator does not create estimates. It does not expose a provider-confirmed invoice amount. `ReconciliationStatus` is `NotReconciled` until a separate reconciliation process exists.

Collection-valued cache-write retention evidence is defensively copied and exposed read-only by both usage and financial records. Billing evidence values are immutable records. Aggregate result collections are read-only snapshots.

## Identity semantics

- Internal `RequestId` is the accounting identity and is independent of provider IDs.
- `ProviderRequestId` is preserved separately from `ProviderCompletionId`; neither is substituted for the other.
- Requested and reported model/tier values remain distinct. The actual-cost service uses reported model and tier only.
- Missing organization, execution, employee or assignment context stays null. No identity is fabricated.
- `RequestOccurredAt` is derived from the recorded usage start time and is distinct from calculation time.

## Estimates and partial amounts

Estimated amounts remain a distinct status and subtotal in aggregate contracts; they are never added to calculated actual-cost totals. The new actual calculator does not estimate. Partial category amounts are not exposed as a supported result: when required categories are missing, complete total cost remains null and the reason identifies the limitation. Estimation or partial-amount algorithms are deferred rather than inferred.
