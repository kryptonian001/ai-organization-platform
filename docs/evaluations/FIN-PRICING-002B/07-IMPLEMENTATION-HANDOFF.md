# FIN-PRICING-002B implementation handoff

## Boundaries for FIN-PRICING-002C

- Confirm provider-supported cache-write and retention metadata before implementing extraction. Existing synthetic fields are not evidence of an official Chat Completions response schema.
- Preserve absence, explicit null, explicit zero, unknown retention and known positive counts as distinct states. Do not infer missing cache writes from ordinary input, cached reads or a catalog price.
- Capture provider request IDs only at a verified transport boundary; do not fabricate them or infer provider identity, model, tier or billing amounts.
- Preserve per-request correlation in streaming, cancellation, failure, tool-loop and concurrent paths. Missing final usage or unverified billing remains unknown or pending reconciliation.
- Pass the actual input-token count and the exact observed pricing dimensions to context-aware resolution. Do not map unknown input to zero or substitute a different model, tier, currency or region.
- The application catalog now exposes `IModelPricingCatalog.Resolve` and `FindSnapshot`. The existing cost calculator still uses legacy `Find`; do not treat that compatibility path as a context-aware or cache-write-aware calculation.
- Keep pricing eligibility separate from the provider request security gate. Standard is the only authorized execution tier, Fast is estimation-only, and 12-hour cache writes, regional premiums, Flex and Batch remain unauthorized.
- Do not activate production inference or estimated input authorization. The 16,384-token request limit and existing estimation activation interlock remain unchanged.
- Actual usage-cost formulas and new request-cost estimates belong to FIN-PRICING-002D and FIN-PRICING-002E, respectively; reservations, budget enforcement, persistence, provider migration and invoice reconciliation are outside this task.

## Evidence and approval

The owner approval and approved rates are recorded in [issue #107](https://github.com/kryptonian001/ai-organization-platform/issues/107#issuecomment-7646883723). Provider-effective dates and historical supersession dates remain unknown. The source was reverified at the actual retrieval times recorded in the baseline assessment; those timestamps do not establish when the provider's prices first became effective and must not be backdated.
