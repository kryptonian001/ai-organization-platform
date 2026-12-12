# FIN-PRICING-002B baseline and architecture assessment

## Baseline

- Branch: `feature/FIN-PRICING-002B`.
- Initial HEAD: `725c47f60434494d03456f96ff34c2231371ac88`.
- Accepted R2 commit: `0464eedb86c6585aae22827d3b42f43b055c4959`, verified as an ancestor. Its entire tracked tree is identical to initial HEAD (`git diff --quiet` exited 0).
- Initial tracked working tree: clean according to `git status --short`. Evaluation documents are ignored by repository policy and are not represented in that status.
- SDK: 11.0.101, resolved from the 11.0.100 latest-patch policy in `global.json`; target framework: net10.0.
- Key resolved packages: xunit.v3 4.0.4, Microsoft.Testing.Platform 2.5.3, Microsoft.NET.Test.Sdk 18.12.0, Microsoft.Agents.AI 1.28.0, Microsoft.Extensions.AI.Abstractions 11.0.1, OpenAI 2.14.0, and System.ClientModel 1.15.0. The complete package inventory is in the session artifact `files/fin-pricing-002b-packages.log`.
- `dotnet restore src\AIOrganizationPlatform.slnx`: passed.
- `dotnet build src\AIOrganizationPlatform.slnx --no-restore`: passed with 34 pre-existing analyzer warnings and no errors.
- Detailed full-suite baseline: 816 passed, zero failed, zero skipped. Named and parameterized executions are captured in session artifacts `files/baseline.ctrf.json` and `files/fin-pricing-002b-baseline.log`.

The CLI execution is the authoritative execution count; the Visual Studio Test Explorer query returned a different, stale discovery count of 808 and was not used as a regression measure. The local R2 report did not claim an executable accepted-result comparator or network-isolation artifact. The later [owner closure comment](https://github.com/kryptonian001/ai-organization-platform/issues/109#issuecomment-7658812980) reports independent CI confirmation of both at accepted commit 0464eed, with 816 passing. CI run 49018424048 exposes an evidence artifact, but its CTRF report has not been downloaded and compared in this evaluation. The identical tracked tree and current 816-execution baseline are evidence of source and execution preservation, not an independently reconstructed accepted CTRF report.

## Existing architecture

The existing positional `ModelPricing` record is consumed by `IModelPricingCatalog.Find`, `UsageCostCalculator`, catalog configuration, and application startup. `InMemoryModelPricingCatalog` snapshots its input array, validates basic identity, pricing and approval fields, and selects the latest effective price. Provider matching in the legacy lookup is case-insensitive; model and tier are ordinal. Startup forces catalog construction and requires a current legacy price.

`UsageCostCalculator` validates that actual input is known before pricing and rejects usage above `MaximumSupportedInputTokens`; it has no cache-write metadata or pricing formula. The request-bound calculator has its own existing policy and does not resolve catalog prices. The separate provider request policy and input-estimation activation interlock remain authoritative for request authorization.

Important compatibility constraints include accepted tests that expect two checked-in pricing entries, the original Standard/Fast identifiers and rates, a 272,000-token legacy maximum, a context-free legacy lookup, and case-insensitive legacy provider matching. These constraints cannot justify assuming unknown input usage is zero in a new context-aware lookup.

## Owner evidence

The owner approved D01-D14 and the Standard context-band schedule in the [controlling issue comment](https://github.com/kryptonian001/ai-organization-platform/issues/107#issuecomment-7646883723), created 2026-12-12T07:03:05Z. It distinguishes pricing approval from production activation and states that historical provider-effective dates remain unresolved. The earlier configuration's approval and verification timestamps do not independently establish a precise source-verification timestamp for newly researched rates.

The public [model documentation](https://developers.openai.com/api/docs/models/gpt-6-luna.md) was retrieved again at 2026-12-12T20:15:56.2395285Z and the public [pricing page](https://developers.openai.com/api/docs/pricing.md) at 2026-12-12T20:16:00.5845382Z. These are actual retrieval completion times, not provider-effective dates. The captured files are session artifacts. The pricing table confirms the approved Standard short and long rates and 30-minute category; the model page gives a 922,000 maximum input-token count. Public documentation retrieval is not provider inference.

The captured model-page SHA-256 is `1D7C38089BC23937DF0393A39C23B5D4A0A0D3005D414FACA6387246D6B1BD38`; the captured pricing-page SHA-256 is `2301E924118D49F37BC8260114BDE9BEF306E20BA1676746F84F9AC4D80BEBDE`.

## Isolation limitation

The repository isolation script uses Linux `sudo unshare --net`. The available Windows host's WSL environment has `unshare` and `ip`, but not `dotnet` or `sudo`; the network-namespace procedure was not executed. The baseline run used a synthetic API credential and a loopback proxy setting, but this is not equivalent to verified network namespace isolation and must not be reported as such.
