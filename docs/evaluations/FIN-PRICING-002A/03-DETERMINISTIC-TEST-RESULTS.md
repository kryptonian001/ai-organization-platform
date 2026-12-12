# 3. Deterministic Test Results

Commands authorized for R2:

```shell
dotnet restore src/AIOrganizationPlatform.slnx
dotnet build src/AIOrganizationPlatform.slnx --no-restore
dotnet test tests/AgentEvaluationTests/AgentEvaluationTests.csproj --no-build --no-restore --output Detailed --show-test-results all
```

Final execution evidence:

- Restore: passed.
- Build: passed with no restore.
- Full test: 816 total, 816 succeeded, 0 failed, 0 skipped.
- Baseline historical execution: 792 passing executions, 0 failed, 0 skipped.
- Current suite contains 24 additional executions over the historical baseline in this local test project.
- No baseline test method was removed or renamed; baseline acceptance remains based on unchanged baseline identities plus the full-suite pass.
- A repository comparator script was not available in the workspace at final execution. No comparator success is claimed.
- The Linux network-isolation script is available, but the Windows environment cannot execute the `sudo/unshare/runuser` procedure; no network-isolation success is claimed.

Targeted R2 evidence:

- Five concurrent correlation tests passed.
- R2 streaming fixture matrix passed: six/ six executions.
- R2 raw field matrix passed: five/five executions.
- R2 unsupported identity cases passed, including exact unsupported-tier normalization.
- Terminal, partial-stream, cleanup, and concurrent cancellation tests passed.
- Full restore/build/full-test and comparator evidence remain to be recorded from the final execution.
