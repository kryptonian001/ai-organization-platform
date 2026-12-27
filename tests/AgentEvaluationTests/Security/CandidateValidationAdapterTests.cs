using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class CandidateValidationAdapterTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task ValidCandidateProducesCorrelatedReceiptAndDigest()
    {
        var fixture = new Fixture();
        var result = await fixture.Adapter.ExecuteAsync(
            fixture.Plan(), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(fixture.Report.ExitCode, result.ExitCode);
        Assert.Equal(64, result.EvidenceSha256.Length);
        Assert.NotNull(fixture.Adapter.Receipt);
        Assert.Equal(fixture.Employee.AssignmentId, fixture.Adapter.Receipt.Evidence.QaAssignmentId);
        Assert.Equal(fixture.Employee.EmployeeId, fixture.Adapter.Receipt.Evidence.QaEmployeeId);
        Assert.Equal(fixture.Request.WorkspaceId, fixture.Adapter.Receipt.Evidence.QaWorkspaceId);
        Assert.Equal(fixture.Plan().InvocationId, fixture.Adapter.Receipt.Evidence.ValidationInvocationId);
        Assert.Equal(fixture.Report.Criteria, fixture.Adapter.Receipt.Report.Criteria);
        Assert.Equal(result.EvidenceSha256, fixture.Adapter.Receipt.Evidence.Target.EvidenceSha256);
        Assert.Equal(fixture.Report.MaterializedRevision,
            fixture.Adapter.Receipt.Evidence.Target.CandidateRevision);
        Assert.Equal(fixture.Candidate.Data.AfterSha256,
            fixture.Adapter.Receipt.Report.MaterializedContentSha256);
        Assert.Equal(1, fixture.Terminal.Calls);
    }

    [Theory]
    [InlineData("employee")]
    [InlineData("request")]
    [InlineData("operation")]
    [InlineData("invocation")]
    [InlineData("duplicate")]
    public async Task IncorrectBindingOrDuplicateInvocationIsDenied(string variant)
    {
        var fixture = new Fixture();
        var plan = fixture.Plan();
        if (variant == "employee")
        {
            plan = CreatePlan(plan.InvocationId, fixture.Employee with { EmployeeId = "wrong-employee" }, plan.Request);
        }
        else if (variant == "request")
        {
            plan = CreatePlan(plan.InvocationId, plan.Employee,
                new WorkspaceCheckRequest(plan.Request.Operation, "wrong-workspace", plan.Request.Revision));
        }
        else if (variant == "operation")
        {
            plan = CreatePlan(plan.InvocationId, plan.Employee,
                new WorkspaceCheckRequest(WorkspaceCheckOperation.TestImplementation,
                    plan.Request.WorkspaceId, plan.Request.Revision));
        }
        else if (variant == "invocation")
        {
            plan = CreatePlan(Guid.Empty, plan.Employee, plan.Request);
        }

        if (variant == "duplicate")
        {
            await fixture.Adapter.ExecuteAsync(plan, TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Adapter.ExecuteAsync(plan, TestContext.Current.CancellationToken));
        Assert.Equal(variant == "duplicate" ? 1 : 0, fixture.Terminal.Calls);
    }

    [Theory]
    [InlineData("evidence-digest")]
    [InlineData("materialized-digest")]
    [InlineData("exit-negative")]
    [InlineData("exit-oversized")]
    [InlineData("log-missing")]
    [InlineData("log-malformed")]
    [InlineData("log-oversized")]
    [InlineData("criteria-missing")]
    [InlineData("criteria-duplicate")]
    [InlineData("criteria-mismatch")]
    [InlineData("revision-unchanged")]
    [InlineData("revision-fabricated")]
    public async Task InvalidTerminalOrRevisionEvidenceIsRejected(string variant)
    {
        var fixture = new Fixture();
        var report = fixture.Report;
        report = variant switch
        {
            "evidence-digest" => report with { CandidateEvidenceSha256 = new('f', 64) },
            "materialized-digest" => report with { MaterializedContentSha256 = new('f', 64) },
            "exit-negative" => report with { ExitCode = -1 },
            "exit-oversized" => report with { ExitCode = 256 },
            "log-missing" => report with { ValidationLog = "" },
            "log-malformed" => report with { ValidationLog = "bad\0log" },
            "log-oversized" => report with { ValidationLog = new string('x', 65_537) },
            "criteria-missing" => report with { Criteria = ImmutableArray<CriterionEvidence>.Empty },
            "criteria-duplicate" => report with { Criteria = ImmutableArray.Create(report.Criteria[0], report.Criteria[0]) },
            "criteria-mismatch" => report with { Criteria = ImmutableArray.Create(report.Criteria[0] with
            { CriterionText = "different synthetic criterion" }) },
            "revision-unchanged" => report with { MaterializedRevision = fixture.Candidate.Data.BaseRevision },
            "revision-fabricated" => report with { MaterializedRevision = fixture.Candidate.Data.AfterSha256 },
            _ => report
        };
        fixture.Terminal.Report = report;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Adapter.ExecuteAsync(fixture.Plan(), TestContext.Current.CancellationToken));
        Assert.Null(fixture.Adapter.Receipt);
        Assert.Equal(1, fixture.Terminal.Calls);
    }

    [Theory]
    [InlineData(CriterionVerificationOutcome.Failed)]
    [InlineData(CriterionVerificationOutcome.Unverified)]
    [InlineData(CriterionVerificationOutcome.Passed)]
    public async Task ExplicitOutcomeIsPreservedWithoutFabrication(CriterionVerificationOutcome outcome)
    {
        var fixture = new Fixture();
        var criteria = fixture.Criteria.Select(item => item with { Outcome = outcome }).ToImmutableArray();
        fixture.Terminal.Report = fixture.Report with { Criteria = criteria };

        var result = await fixture.Adapter.ExecuteAsync(
            fixture.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(outcome, fixture.Adapter.Receipt!.Evidence.Criteria[0].Outcome);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task PreCancellationAndTerminalCancellationPreventReceipt()
    {
        var fixture = new Fixture();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Adapter.ExecuteAsync(fixture.Plan(), cancelled.Token));

        fixture.Terminal.Cancelled = true;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Adapter.ExecuteAsync(fixture.Plan(), TestContext.Current.CancellationToken));
        Assert.Null(fixture.Adapter.Receipt);
    }

    private static WorkspaceCheckPlan CreatePlan(
        Guid invocationId,
        EmployeeExecutionSnapshot employee,
        WorkspaceCheckRequest request)
    {
        var constructor = typeof(WorkspaceCheckPlan).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Guid), typeof(EmployeeExecutionSnapshot), typeof(WorkspaceCheckRequest)],
            modifiers: null);
        Assert.NotNull(constructor);
        return Assert.IsType<WorkspaceCheckPlan>(constructor.Invoke(
            [invocationId, employee, request]));
    }

    private sealed class Fixture
    {
        internal EmployeeExecutionSnapshot Employee { get; }
        internal WorkspaceCheckRequest Request { get; }
        internal EngineeringCandidate Candidate { get; }
        internal ImmutableArray<CriterionEvidence> Criteria { get; }
        internal CandidateValidationReport Report { get; }
        internal SyntheticTerminal Terminal { get; }
        internal CandidateValidationAdapter Adapter { get; }

        internal Fixture()
        {
            var executionId = Guid.Parse("b1000000-0000-0000-0000-000000000001");
            var assignmentId = Guid.Parse("b2000000-0000-0000-0000-000000000001");
            var origin = new AdvisoryExecutionOrigin("synthetic-operator", AdvisoryExecutionPurpose.Delegation);
            var scope = new ExecutionScopeSnapshot(
                new UsageExecutionContextSnapshot(executionId, assignmentId), origin);
            Employee = new EmployeeExecutionSnapshot(
                OrganizationId, "synthetic-employee-qa", "QAEngineer", scope);
            Request = new WorkspaceCheckRequest(
                WorkspaceCheckOperation.RunIndependentValidation,
                "synthetic-qa-workspace",
                Revision);

            var resourceScope = new PilotResourceScope(
                OrganizationId, "synthetic-site", "synthetic-repository",
                Revision, "synthetic-engineering-workspace", "synthetic-qa-workspace");
            var file = new ApprovedEngineeringFile(
                resourceScope, "src/Synthetic.cs", "class S { string X = \"old\"; }\n",
                EngineeringCandidatePolicy.HashText("class S { string X = \"old\"; }\n"));
            Candidate = EngineeringCandidatePolicy.Create(
                file,
                new EngineeringReplacement(file.ContentSha256, "old", "new"),
                Guid.Parse("b3000000-0000-0000-0000-000000000001"),
                executionId,
                Guid.Parse("b4000000-0000-0000-0000-000000000001"),
                "synthetic-employee-software");

            Criteria = ImmutableArray.Create(new CriterionEvidence(
                assignmentId, 0, "synthetic criterion", CriterionVerificationOutcome.Unverified));
            var candidateRevision = new string('3', 64);
            Report = new CandidateValidationReport(
                candidateRevision,
                Candidate.EvidenceSha256,
                Candidate.Data.AfterSha256,
                0,
                "deterministic synthetic terminal output",
                Criteria);
            Terminal = new SyntheticTerminal(Report);
            Adapter = new CandidateValidationAdapter(
                Terminal, Employee, Request, Candidate, Criteria);
        }

        internal WorkspaceCheckPlan Plan() => CreatePlan(
            Guid.Parse("b5000000-0000-0000-0000-000000000001"), Employee, Request);
    }

    private sealed class SyntheticTerminal(CandidateValidationReport report)
        : ICandidateValidationTerminal
    {
        internal CandidateValidationReport Report { get; set; } = report;
        internal int Calls { get; private set; }
        internal bool Cancelled { get; set; }

        public async Task<CandidateValidationReport> ExecuteAsync(
            CandidateValidationPlan plan,
            CancellationToken cancellationToken)
        {
            Calls++;
            if (Cancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            await Task.Yield();
            return Report;
        }
    }
}
