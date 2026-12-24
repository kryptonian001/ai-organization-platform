using System.Reflection;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Domain.WorkItems;
using Xunit;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationRecursionBoundaryTests
{
    [Fact]
    public async Task NestedDelegationDuringCtoPlanningIsRejected()
    {
        await using var fixture = new AgentTestFixture();
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"));
        IDelegationService service = null!;

        fixture.RegisterAgent("CTO", async (_, _, ct) =>
        {
            var calls = fixture.Tracker.Count("CTO");
            if (calls == 1)
            {
                var execution = Assert.Single(fixture.LifecycleStore.GetAll());
                var before = fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId);
                Assert.NotNull(before);

                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.ExecuteAsync(
                        new DelegationRequest("Nested planning request."),
                        new AdvisoryExecutionOrigin(
                            "fabricated-alternate-operator",
                            AdvisoryExecutionPurpose.Delegation),
                        ct));

                Assert.Equal("Nested delegation is prohibited.", error.Message);
                Assert.Equal(1, fixture.Tracker.Count("CTO"));
                Assert.Single(fixture.LifecycleStore.GetAll());
                Assert.Equal(before,
                    fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId));

                return MockChatClientFactory.CreateResponse(
                    JsonSerializer.Serialize(plan));
            }

            return MockChatClientFactory.CreateResponse(
                "Executive assessment completed.");
        });
        DelegationTestData.RegisterEmployees(fixture);
        service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Completed", result.Status);
        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count("SRE"));
    }

    [Theory]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task NestedDelegationDuringEmployeeExecutionIsRejected(
        string employeeRole)
    {
        await using var fixture = new AgentTestFixture();
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, employeeRole));
        DelegationTestData.RegisterCto(fixture, plan);
        IDelegationService service = null!;

        fixture.RegisterAgent(employeeRole, async (_, _, ct) =>
        {
            var execution = Assert.Single(fixture.LifecycleStore.GetAll());
            var before = fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId);
            Assert.NotNull(before);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Nested employee request."),
                    new AdvisoryExecutionOrigin(
                        LocalOperatorAuthenticationHandlerValue,
                        AdvisoryExecutionPurpose.Delegation),
                    ct));

            Assert.Equal("Nested delegation is prohibited.", error.Message);
            Assert.Equal(1, fixture.Tracker.Count(employeeRole));
            Assert.Equal(1, fixture.Tracker.Count("CTO"));
            Assert.Single(fixture.LifecycleStore.GetAll());
            Assert.Equal(before,
                fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId));

            return MockChatClientFactory.CreateResponse(
                $"{employeeRole} completed.");
        });

        if (!employeeRole.Equals("SRE", StringComparison.Ordinal))
        {
            fixture.RegisterTextAgent("SRE", "SRE completed.");
        }

        service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Completed", result.Status);
        Assert.Equal("Completed", Assert.Single(result.Results).Status);
        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count(employeeRole));
    }

    [Fact]
    public async Task NestedDelegationDuringCtoFinalAssessmentIsRejected()
    {
        await using var fixture = new AgentTestFixture();
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"));
        IDelegationService service = null!;

        fixture.RegisterAgent("CTO", async (_, _, ct) =>
        {
            var calls = fixture.Tracker.Count("CTO");
            if (calls == 1)
            {
                return MockChatClientFactory.CreateResponse(
                    JsonSerializer.Serialize(plan));
            }

            var execution = Assert.Single(fixture.LifecycleStore.GetAll());
            var before = fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId);
            Assert.NotNull(before);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Nested final assessment request."),
                    ct));

            Assert.Equal("Nested delegation is prohibited.", error.Message);
            Assert.Equal(2, fixture.Tracker.Count("CTO"));
            Assert.Single(fixture.LifecycleStore.GetAll());
            Assert.Equal(before,
                fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId));

            return MockChatClientFactory.CreateResponse(
                "Executive assessment completed.");
        });
        DelegationTestData.RegisterEmployees(fixture);
        service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Completed", result.Status);
        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count("SRE"));
    }

    [Fact]
    public async Task NestedDelegationDuringActiveIncidentExecutionIsRejected()
    {
        await using var fixture = new AgentTestFixture();
        DelegationTestData.RegisterCto(
            fixture,
            DelegationTestData.CreatePlan(
                DelegationTestData.CreateAssignment(1, "SRE")));
        DelegationTestData.RegisterEmployees(fixture);
        var service = fixture.Build();

        var provider = GetProvider(fixture);
        var lifecycle = fixture.LifecycleStore;
        var context = provider.GetRequiredService<UsageExecutionContext>();
        var executionId = Guid.NewGuid();
        var incidentOrigin = new AdvisoryExecutionOrigin(
            "local-human-operator",
            AdvisoryExecutionPurpose.IncidentInvestigation);

        lifecycle.Start(
            executionId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new WorkItemSeed(
                "synthetic-organization",
                "Synthetic active incident"),
            incidentOrigin);

        var before = lifecycle.GetWorkItem(executionId);
        Assert.NotNull(before);

        using (context.BeginAdvisoryScope(executionId, incidentOrigin))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Nested incident request."),
                    TestContext.Current.CancellationToken));

            Assert.Equal("Nested delegation is prohibited.", error.Message);
        }

        Assert.Single(lifecycle.GetAll());
        Assert.Equal(before, lifecycle.GetWorkItem(executionId));
        Assert.Equal(0, fixture.Tracker.Count("CTO"));
        Assert.Equal(0, fixture.Tracker.TotalCount);
    }

    private const string LocalOperatorAuthenticationHandlerValue =
        "local-human-operator";

    private static IServiceProvider GetProvider(AgentTestFixture fixture)
    {
        var field = typeof(AgentTestFixture).GetField(
            "_provider",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsAssignableFrom<IServiceProvider>(field!.GetValue(fixture));
    }
}
