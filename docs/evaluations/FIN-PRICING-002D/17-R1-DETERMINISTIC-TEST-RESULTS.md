# FIN-PRICING-002D-R1 - Deterministic Test Results

## Repository and baseline state

- Branch: `feature/FIN-PRICING-002D`
- R1 working baseline commit before changes: `09f8f8a14a7f6b592f86b577b1a4b156a519af21`
- Original predecessor baseline: `3906e8286cc4c3f4dc627c71adaa3c11b21f031f`
- No branch was created and no commit or push was made.

Both baseline commits were tested from detached worktrees using the existing `AgentEvaluationTests` project. The current R1 suite ran in the working tree. Test reports were CTRF output from deterministic test executions (`--seed 12345`).

| Run | Discovered test nodes | Executions | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|---:|
| Original predecessor `3906e828` | 958 | 966 | 966 | 0 | 0 |
| Pre-R1 `09f8f8a` | 1,026 | 1,034 | 1,034 | 0 | 0 |
| R1 current | 1,053 | 1,061 | 1,061 | 0 | 0 |

The exact-name, multiplicity-aware comparison of passing CTRF cases found no missing or nonpassing baseline identities against either baseline. The original combined dimension-filter test identity was restored alongside new independent dimension tests before this final comparison.

The repository's `.github/scripts/compare_test_results.py` is Python-based. A Python interpreter was unavailable in this Windows session, so that script itself could not be invoked. The same baseline passing-name multiset rule was applied directly to the generated CTRF reports with PowerShell; both comparisons returned zero regressions. Do not describe the repository Python script as having run.

## Build and environment

- Full solution rebuild: `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild` succeeded with 34 warnings and 0 errors after removing the one new analyzer warning introduced during R1 work.
- Relevant tests: the full `AgentEvaluationTests` project passed 1,061/1,061, with 0 skipped.
- Local execution used synthetic transports, in-memory recorders and mocks. No live OpenAI request was made; authorized API spend was $0.00.
- Process-wide network isolation was not available/verified locally. No R1 isolated CI run or CI artifact is claimed.

## Added or strengthened R1 evidence

- Billing evidence source/status/count contradictions, optional reasoning validation, and canonical retention validation.
- Structural record equality using independently constructed retention dictionaries, including reversed insertion order; concurrent identical and conflicting submissions.
- Monetary category-total consistency, status/amount invariants, overflow rejection and request/result identity matching.
- Usage-authoritative coverage for missing, invalid, conflicted and mismatched financial results; preservation of known subtotals; empty-store incompleteness.
- Legacy context-free calculator estimates only; legacy aggregate retains separated estimates and cannot claim complete exposure.
- Independent organization, employee, execution, assignment, provider, model and processing-tier filtering; time boundaries and currency-separated subtotals.
- Endpoint behavior mapping in document 15 and registered workflow/delegation evidence in document 16.

## Evidence limits

Passing tests and local comparison do not establish official provider billing schema, invoice reconciliation, complete provider expenditure, durable or cross-instance accounting, or approval of proposed deferments. Historical documents 01-12 remain unchanged and retain their original disposition.
