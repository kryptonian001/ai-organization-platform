using System.Text.Json;
using Microsoft.Extensions.AI;

using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Contracts.Tools;
using Organization.Domain.Employees;

namespace Agents.WebAPI.Security;

internal sealed class GovernedOrganizationFunction(
    string toolName,
    IEmployeeExecutionContext employeeContext,
    CtoToolAuthorization authorization,
    EmployeeDirectory directory,
    IToolAuditJournal journal,
    TimeProvider timeProvider)
    : AIFunction
{
    private static readonly JsonElement OrganizationSchema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "type": "object",
              "properties": {},
              "additionalProperties": false
            }
            """);

    private static readonly JsonElement EmployeeSchema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "type": "object",
              "properties": {
                "role": {
                  "type": "string",
                  "enum": [
                    "CTO",
                    "SRE",
                    "SoftwareEngineer",
                    "QAEngineer"
                  ]
                }
              },
              "required": ["role"],
              "additionalProperties": false
            }
            """);

    public override string Name => toolName;

    public override string Description =>
        toolName switch
        {
            "GetOrganizationInformation" =>
                "Retrieves current organizational information.",

            "GetEmployeeInformation" =>
                "Retrieves an employee's organizational status.",

            _ => "Unsupported tool."
        };

    public override JsonElement JsonSchema =>
        toolName == "GetEmployeeInformation"
            ? EmployeeSchema
            : OrganizationSchema;

    protected override ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        var invocationId = Guid.NewGuid();

        EmployeeExecutionSnapshot? snapshot = null;

        string? targetRole = null;
        string? resourceId = null;

        void Record(ToolAuditOutcome outcome, string reason)
        {
            journal.Append(new ToolAuditEntry(
                invocationId,
                timeProvider.GetUtcNow(),
                snapshot?.OrganizationId,
                snapshot?.EmployeeId,
                snapshot?.RegisteredAgentKey,
                snapshot?.ExecutionId,
                snapshot?.AssignmentId,
                Name,
                resourceId,
                outcome,
                reason,
                CtoToolAuthorization.PolicyVersion));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            snapshot = employeeContext.Capture();
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "InvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Denied,
                "EmployeeContextUnavailable");

            throw new InvalidOperationException(
                "Tool authorization denied.");
        }

        if (!TryValidateArguments(arguments, out targetRole))
        {
            Record(
                ToolAuditOutcome.Denied,
                "InvalidToolArguments");

            throw new InvalidOperationException(
                "Invalid tool arguments.");
        }

        var denial = authorization.GetDenialReason(
            snapshot,
            Name,
            targetRole,
            LocalOperatorAuthenticationHandler.OperatorSubject);

        if (denial is not null)
        {
            Record(ToolAuditOutcome.Denied, denial);

            throw new InvalidOperationException(
                "Tool authorization denied.");
        }

        resourceId = targetRole is null
            ? directory.OrganizationId
            : directory.Employees.Single(
                employee => employee.AgentKey == targetRole).Id;

        // Audit must succeed before the operation executes.
        Record(ToolAuditOutcome.Authorized, "PolicyAllowed");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            object result = Name switch
            {
                "GetOrganizationInformation" =>
                    new
                    {
                        Name = "AI Organization Platform",
                        OrganizationId = directory.OrganizationId,
                        EmployeeCount = directory.Employees.Count,
                        ActiveEmployees = directory.Employees
                            .Where(employee => employee.IsActive)
                            .Select(employee => employee.AgentKey)
                            .OrderBy(key => key, StringComparer.Ordinal)
                            .ToArray(),
                        ProductionDeploymentRequiresApproval = true
                    },

                "GetEmployeeInformation" =>
                    directory.Employees
                        .Where(employee => employee.AgentKey == targetRole)
                        .Select(employee => new
                        {
                            Role = employee.AgentKey,
                            employee.IsActive
                        })
                        .Single(),

                _ => throw new InvalidOperationException(
                    "Unsupported tool.")
            };

            cancellationToken.ThrowIfCancellationRequested();

            Record(ToolAuditOutcome.Completed, "ReadCompleted");

            return ValueTask.FromResult<object?>(result);
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "InvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Failed,
                "ToolExecutionFailed");

            throw;
        }
    }

    private bool TryValidateArguments(
        AIFunctionArguments arguments,
        out string? role)
    {
        role = null;

        if (Name == "GetOrganizationInformation")
        {
            return arguments.Count == 0;
        }

        if (Name != "GetEmployeeInformation" ||
            arguments.Count != 1)
        {
            return false;
        }

        var argument = arguments.Single();

        if (!StringComparer.Ordinal.Equals(
                argument.Key, "role"))
        {
            return false;
        }

        role = argument.Value switch
        {
            string value => value,

            JsonElement element
                when element.ValueKind == JsonValueKind.String
                => element.GetString(),

            _ => null
        };

        return role is
            "CTO" or "SRE" or
            "SoftwareEngineer" or "QAEngineer";
    }
}