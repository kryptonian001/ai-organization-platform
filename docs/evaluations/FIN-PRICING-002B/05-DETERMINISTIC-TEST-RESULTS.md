# FIN-PRICING-002B deterministic test results

## Initial baseline

| Procedure | Result |
|---|---|
| Restore `src\AIOrganizationPlatform.slnx` | Passed |
| Build solution with `--no-restore` | Passed; 0 errors, 34 existing analyzer warnings |
| Detailed full test execution with `--no-build --no-restore` | Passed: 816/816; zero failed and zero skipped |
| Comparator unit tests | Passed: 12/12, using a session-local Python runtime because Python was not otherwise available |
| Comparator self-check on baseline CTRF | Passed: 816 named executions preserved against the same report; this is not a post-change comparison |

Baseline and detailed output are retained as session artifacts, including the complete named-execution CTRF report. The accepted R2 commit has an identical tracked tree to the branch's initial HEAD.

## Post-change evaluation

| Procedure | Result |
|---|---|
| Restore `src\AIOrganizationPlatform.slnx` | Passed |
| Build solution with `--no-restore` | Passed; 0 errors and 34 pre-existing analyzer warnings, the same count as the initial build |
| Detailed full test execution with `--no-build --no-restore --output Detailed --show-test-results all` | Passed: 848/848; zero failed and zero skipped |
| Existing named-multiset regression comparator | Passed: all 816 previously passing named executions, including parameterized instances, remain passing |

The 32 additional executions exercise the new catalog, configuration, integration and boundary behavior. A targeted financial run before the last additions passed 402 executions; the final full-suite run is the final authority. Final CTRF and detailed test output are retained in session artifacts `files/final.ctrf.json` and `files/fin-pricing-002b-final.log`; build output is `files/fin-pricing-002b-final-build.log`.

An intermediate targeted command used an unsupported internal wildcard and ran zero tests; it was corrected to the supported financial-class prefix and does not constitute a test pass. Comparing unique compiler/analyzer warning lines in the initial and final build logs found 34 in each and no differences.

## Network isolation

The repository's Linux network namespace procedure was not executed: the available WSL environment lacks .NET and `sudo`, and the Windows Docker client could not connect to a daemon. The baseline execution used synthetic credentials and loopback proxy environment variables, which are not equivalent to OS-level isolation.
