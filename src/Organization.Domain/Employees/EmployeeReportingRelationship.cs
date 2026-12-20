using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Domain.Employees;

public sealed record EmployeeReportingRelationship(
    string OrganizationId,
    string EmployeeId,
    ReportingAuthorityKind AuthorityKind,
    string? SupervisorEmployeeId);