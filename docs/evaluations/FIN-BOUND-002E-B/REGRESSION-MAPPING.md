# Regression Mapping: FIN-BOUND-002E-B-R1

| Area | Baseline / Existing Coverage | R1 Additions |
|---|---|---|
| Evaluator | Verified-only and mode semantics | Estimate boundaries at 16383, 16384, 16385 and narrowed 512/513 ceilings |
| Transport gate | Envelope, payload, cancellation, expiry, exact bytes and authorization consumption | AllowEstimates acceptance/rejection, malformed result, mutation isolation, cancellation/expiry, streaming modes |
| Application composition | Production VerifiedOnly/interlock and synthetic isolation | Real calculator delegation under isolated policy override, SDK serialized length estimate, actual threshold rejection, both modalities |
| Usage accounting | Existing usage and correlation behavior | Actual usage vs estimate, unknown usage remains null, streaming aggregation, correlated employee/provider/model and no duplicate accounting |
| Tool loop | Existing synthetic tool loop | Real estimator recomputes each serialized request, including tool result |
| Failure/cancellation | Existing rejection and cancellation semantics | Estimated-path rejection has no fabricated usage; terminal cancellation remains Cancelled |
| Pricing/cost and workflows | Existing suites retained unchanged | No financial/pricing production changes |

The initial R1 run omitted four baseline test instances despite passing 744 tests. The original instances were restored unchanged. The resulting 748-test run passed, and a multiset comparison against the captured 724-test detailed baseline output found no missing passing instances; the CI CTRF comparator was not rerun locally. See `TEST-RESULTS.md` and `docs/evaluations/FIN-BOUND-002E-B-R1/REMEDIATION-REPORT.md`.
