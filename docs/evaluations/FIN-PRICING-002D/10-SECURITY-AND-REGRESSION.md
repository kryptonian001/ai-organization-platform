# FIN-PRICING-002D - Security and Regression

## Preserved controls

- Actual cost is resolved against the existing context-aware approved catalog. The calculator has no hard-coded pricing schedule, pricing authorization does not fall back, and the startup approved-pricing validator remains registered.
- The compatibility `IUsageCostCalculator` cannot serve the development endpoint; `COST_058` removes it and installs a throwing replacement to prove the endpoint uses `IActualUsageCostCalculator`.
- Registered employee clients remain on the existing tracked and authorized `UsageTrackingChatClient`. No additional provider client or network request was introduced for financial calculation.
- Authorization rejection before transmission, strict synthetic pricing validation, and production activation restrictions remain covered by the existing application tests. They were not weakened by this change.
- Successful request accounting is synchronous. Accounting errors are logged and surfaced; a secondary accounting error does not replace a prior provider failure or cancellation.

## Regression evidence

The exact-name CTRF comparator ran successfully: 966/966 baseline tests passed, 1,034/1,034 current tests passed, with no previously passing baseline test regressed or missing. The current suite added 68 executions. Full solution builds at baseline and current each reported 34 warnings and 0 errors; the existing analyzer warnings remain nonblocking.

The local Windows run used synthetic request transports and mocks and observed no live provider call; API spend was $0.00. It did **not** provide process-wide network isolation. The Linux namespace workflow in `.github/workflows/ci.yml` and `.github/scripts/isolated-dotnet.sh` was not run, and no CI run was triggered. Do not represent isolation as passed.

No dependency manifest, pricing schedule, security policy, production activation setting or provider transport was changed.
