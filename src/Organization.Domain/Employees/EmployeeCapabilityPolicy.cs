using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Domain.Employees;

public static class EmployeeCapabilityPolicy
{
    public static bool IsEligible(
        EmployeeDirectory? directory,
        string? organizationId,
        string? employeeId,
        string? agentKey,
        EmployeeCapability capability)
    {
        if (directory is null ||
            string.IsNullOrWhiteSpace(organizationId) ||
            string.IsNullOrWhiteSpace(employeeId) ||
            string.IsNullOrWhiteSpace(agentKey) ||
            !Enum.IsDefined(capability))
        {
            return false;
        }

        if (!StringComparer.Ordinal.Equals(directory.OrganizationId,
                                           organizationId))
        {
            return false;
        }

        var employee = directory.Employees
                       .SingleOrDefault(e =>
                       StringComparer.Ordinal.Equals(
                           e.Id, employeeId) &&
                           StringComparer.Ordinal.Equals(
                               e.AgentKey,
                               agentKey));

        if (employee is null ||
            !employee.IsActive ||
            !Enum.IsDefined(employee.Role))
            {
            return false;
        }

        return employee.ConfiguredCapabilities.Contains(capability) &&
                IsRoleEligible(employee.Role, capability);
    }

    internal static bool IsRoleEligible(EmployeeRole role, 
                            EmployeeCapability capability)
    {
        if (!Enum.IsDefined(role) ||
            !Enum.IsDefined(capability))
        {
            return false;
        }


        if (capability is
            EmployeeCapability.ReadAssignedContext or
            EmployeeCapability.ReadAssignedEvidence or
            EmployeeCapability.RequestEscalation)
        {
            return true;
        }

        return role switch
        {
            EmployeeRole.CTO => capability is
                EmployeeCapability.ClassifyIncident or
                EmployeeCapability.ProposeAssignments or
                EmployeeCapability.AssessReleaseReadiness,

            EmployeeRole.SRE => capability is
                EmployeeCapability.ReadWebsiteDiagnostics or
                EmployeeCapability.ReportIncidentFindings,

            EmployeeRole.SoftwareEngineer => capability is
                EmployeeCapability.ReadApprovedRepositoryRevision or
                EmployeeCapability.ProposeRemediation or
                EmployeeCapability.ApplyIsolatedRemediation or
                EmployeeCapability.RunImplementationChecks,

            EmployeeRole.QAEngineer => capability is
                EmployeeCapability.ReadApprovedRepositoryRevision or
                EmployeeCapability.ReviewCandidateDiff or
                EmployeeCapability.RunIndependentValidationChecks or
                EmployeeCapability.RecordValidationEvidence,

            _ => false
        };
    }
}
