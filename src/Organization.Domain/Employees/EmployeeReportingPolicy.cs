using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Domain.Employees;

public static class EmployeeReportingPolicy
{
    public static EmployeeReportingRelationship? GetRelationship(
        EmployeeDirectory? directory,
        string? organizationId,
        string? employeeId)
    {
        if(directory is null ||
            string.IsNullOrWhiteSpace(organizationId) ||
            string.IsNullOrWhiteSpace(employeeId))
        {
            return null;
        }

        if (!StringComparer.Ordinal.Equals(
            directory.OrganizationId,
            organizationId))
        {
            return null;
        }

        var employee = directory.Employees
                        .SingleOrDefault(e =>
                        StringComparer.Ordinal.Equals(
                            e.Id,
                            employeeId));

        if (employee is null)
        {
            return null;
        }

        if(employee.Role == EmployeeRole.CTO)
        {
            return new EmployeeReportingRelationship(
                directory.OrganizationId,
                employee.Id,
                ReportingAuthorityKind.HumanOwner,
                SupervisorEmployeeId: null);
        }

        if (employee.Role is not
            (EmployeeRole.SRE or
            EmployeeRole.SoftwareEngineer or
            EmployeeRole.QAEngineer))
        {
            return null;
        }

        var supervisor = directory.Employees
                         .SingleOrDefault(e =>
                         e.Role == EmployeeRole.CTO);

        if (supervisor is null)
        {
            return null;
        }

        return new EmployeeReportingRelationship(
                directory.OrganizationId,
                employee.Id,
                ReportingAuthorityKind.Employee,
                supervisor.Id);
    }

    public static bool IsDelegationEligible(
        EmployeeDirectory? directory,
        string? organizationId,
        string? delegatorEmployeeId,
        string? delegatorAgentKey,
        string? recipientEmployeeId,
        string? recipientAgentKey)
    {
        if (directory is null ||
            string.IsNullOrWhiteSpace(recipientEmployeeId) ||
            string.IsNullOrWhiteSpace(recipientAgentKey))
        {
            return false;
        }

        if (StringComparer.Ordinal.Equals(
        delegatorEmployeeId,
        recipientEmployeeId))
        {
            return false;
        }

        if (!EmployeeCapabilityPolicy.IsEligible(
                directory,
                organizationId,
                delegatorEmployeeId,
                delegatorAgentKey,
                EmployeeCapability.ProposeAssignments))
        {
            return false;
        }

        var recipient = directory.Employees
            .SingleOrDefault(e =>
                StringComparer.Ordinal.Equals(
                    e.Id,
                    recipientEmployeeId) &&
                StringComparer.Ordinal.Equals(
                    e.AgentKey,
                    recipientAgentKey));

        if (recipient is null ||
            !recipient.IsActive ||
            recipient.ConfiguredCapabilities.Count == 0)
        {
            return false;
        }

        var relationship = GetRelationship(
                            directory,
                            organizationId,
                            recipient.Id);

        return relationship is not null &&
               relationship.AuthorityKind ==
                   ReportingAuthorityKind.Employee &&
               StringComparer.Ordinal.Equals(
                   relationship.SupervisorEmployeeId,
                   delegatorEmployeeId);
    }
}
