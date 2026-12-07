# FIN-CATALOG-003 — Independent Evaluation

**Result:** Pricing approval and checked-in configuration are substantially verified; closure is **not complete**. During review, the AI.OpenAI files moved to the requested flat location, but solution/project references were not updated. The current solution build fails. The earlier 249-case test pass was against the pre-move build and is not evidence that the current worktree builds or passes. Provider-specific packages are not fully isolated, and historical case-by-case regression preservation is not established by the available baseline evidence.

## Pricing approval and catalog

`docs/research/gpt-6-luna-pricing-approval.md` contains approval reference `FIN-CATALOG-003-APPROVAL-001`, approver `OWNER-0001`, the owner's approval statement, and the expected recorded timestamp and organization-effective date (`2026-12-07T02:21:26.8985364+00:00`). It describes `VerifiedAt=2026-12-06T08:00:00.0000000+00:00` as a conservative migration marker, not an observed verification timestamp. It records provider-effective date as unknown and says `ProviderEffectiveFrom` remains null. This unknown date is an accepted documented limitation, not a functional failure.

Both checked-in `Financial:Pricing:Entries` in `src/Agents.WebAPI/appsettings.json` match the approved definitions:

| Tier | Pricing ID | Input / cached input / output (USD per 1M tokens) | Input limit | Additional reconciliation |
|---|---|---|---:|---|
| Standard | `65ed2e8c-2a81-48d3-82b8-1598e3d811e1` | $0.10 / $0.01 / $0.50 | 272,000 | Required |
| Fast | `4af914ba-e551-489a-87e8-ccfb40bcba32` | $0.20 / $0.02 / $1.00 | 272,000 | Required |

Both entries include provider, model, currency, billing profile, source, verification marker, approver, approval timestamp/reference, and organization-effective date. `ProviderEffectiveFrom` is omitted intentionally and parses as null. No provider-effective date was inferred or fabricated.

## Configuration and repository findings

- Checked-in application settings target `OpenAI:Model=gpt-6-luna` and `OpenAI:ProcessingTier=Standard`. The checked-in launch profiles contain no model or tier overrides. Runtime settings reject non-Standard tiers. Standard is the only authorized requested tier.
- `FIN_CLOSE_009` starts the actual `Program` composition with configuration sources cleared, the copied checked-in appsettings JSON loaded, and only `OpenAI:ApiKey=synthetic-test-key` added. A SHA-256 comparison confirmed the copied JSON is byte-identical to `src/Agents.WebAPI/appsettings.json`. Startup successfully resolves the catalog without external pricing metadata overrides.
- No checked-in runtime model override was found. However, `OpenAIRuntimeSettings.Load` accepts the configured model value rather than pinning it to GPT-6 Luna; ASP.NET configuration can supply overrides. The application requires matching effective pricing at startup, and this evaluation did not inspect external environment values or secrets. Thus the checked-in target is verified, but a deployed runtime target is not proven.
- The adapter project contains the OpenAI client dependency, but provider-specific package references also remain in `src/Organization.Application/Organization.Application.csproj` (`Microsoft.Agents.AI.Hosting.OpenAI` and `Microsoft.Agents.AI.OpenAI`) and `src/Agents.WebAPI/Agents.WebAPI.csproj`. Provider-specific dependency isolation is therefore incomplete.
- The adapter files are now at `src/AI.OpenAI/AI.OpenAI.csproj` and `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`, but `src/AIOrganizationPlatform.slnx` and `src/Agents.WebAPI/Agents.WebAPI.csproj` still reference the removed nested path. Obsolete nested project references remain and prevent the current solution from building.
- The reviewed project-file diff only adds a `None` item to copy checked-in appsettings into the test output. No package version upgrades or dependency reference changes were present in the reviewed diff.
- Both README files describe the prototype, its non-production status, estimated-cost limitations, and the `$0.00`/no-live-provider-execution restriction. Their `gpt-4o-mini` mention is explicitly labeled as the template default and contrasted with the checked-in GPT-6 Luna target. However, both still say independent implementation verification is pending; that status is stale after this evaluation. Internal approval-document links resolve.

## Deterministic build and test results

- Before the project move observed during this review, `dotnet build src\AIOrganizationPlatform.slnx --no-restore --verbosity:minimal` succeeded with 0 warnings and 0 errors. Discovery listed 241 test nodes. The full MTP execution exited 0 with 249 passed, 0 failed, 0 skipped; observed duration was 1.295 seconds. All 15 `FIN_CLOSE_001`–`FIN_CLOSE_011` execution cases passed on that pre-move build.
- After the move, a fresh build of the current worktree fails: MSB3202 reports the removed nested `AI.OpenAI/AI.OpenAI/AI.OpenAI.csproj`; the WebAPI project also warns that its nested project reference is missing and fails with CS0246 for namespace `AI`. No current-source test run can be claimed from the earlier execution. Tests were not rerun with `--no-build` against stale binaries.
- Named evidence: [independent discovery inventory](independent-discovered-tests.txt) and [independent TRX execution report](independent-test-execution.trx). Both record the pre-move test assembly; they are retained as evidence of that run, not as verification of the current broken build.

For that pre-move MTP run, discovery listed `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` once, with no row parameters. The source `InvalidPlans()` yields nine rows (`DEL-VAL-001` through `DEL-VAL-009`), and the TRX has nine separate passing results for that method. This explains the eight-case difference in that run: 241 discovered nodes versus 249 executed cases. The developer-reported prior execution count of 234 plus these 15 new executions equals 249.

The discrepancy is reconciled for the pre-move test assembly, not newly validated against the current source after the move. This also does not establish historical case-by-case preservation: no named pre-change inventory of the previous 234 cases was available.

## Startup-test safety inspection

`CheckedInPricingWebApplicationFactory` uses `WebApplicationFactory<Program>`, clears external configuration sources, loads the real copied appsettings, and adds only a synthetic API key. It otherwise retains application composition. It replaces `OpenAIClientOptions` transport with a `HttpClient` backed only by a handler that increments a counter and throws; the handler has no forwarding path. `FIN_CLOSE_011` verifies an exception and that the request reached the rejecting handler. The other startup and client-resolution tests assert the handler count remains zero. All four keyed employee clients resolve as `UsageTrackingChatClient` instances.

This transport arrangement prevents requests through that configured provider transport; it is **not** a process-wide network sandbox. No externally accessible application listener or live provider request was started by this evaluation. No external API expenditure occurred.

## Deficiency disposition

| Deficiency | Disposition |
|---|---|
| CAT-DEF-005 — Human approval evidence | **Resolved for this evaluation.** The approval artifact records the supplied human authorization, identity, reference, and timestamp. The `VerifiedAt` marker is explicitly not an observed timestamp. |
| CAT-DEF-006 — Provider-effective date | **Accepted limitation.** Unknown/null is documented and preserved; not a functional failure. |
| CAT-DEF-007 — Model migration | **Resolved for checked-in configuration.** GPT-6 Luna is the target; external runtime overrides remain possible and were not inspected. |
| CAT-DEF-008 — Test inventory reconciliation | **Pre-move reconciliation verified; current-source execution unverified.** The nine-row deferred theory explains the count delta in the captured run. No prior named 234-case inventory was available. |
| TIER-DEF-001 — Incomplete pricing metadata | **Resolved.** Both checked-in entries load with complete required metadata; provider-effective date remains null intentionally. |
| TIER-DEF-002 — Obsolete README model reference | **Partially resolved.** The old model is identified as the template default, not the current app target. README statements that independent verification remains pending are stale. |
| TIER-DEF-006 — Nested provider project | **Open; move incomplete.** Source files are flat, but the solution and WebAPI references still point to the missing nested path; current build fails. |
| TIER-DEF-007 — Runtime model override | **Partially resolved.** No checked-in local override exists, but runtime model configuration is not pinned to GPT-6 Luna. |
| TIER-DEF-008 — Historical regression inventory | **Open/unverified.** Current named inventory is saved, but prior case-by-case regression equivalence is not evidenced. |

