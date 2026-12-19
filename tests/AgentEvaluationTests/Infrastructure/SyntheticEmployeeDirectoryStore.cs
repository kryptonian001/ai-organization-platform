using Castle.Components.DictionaryAdapter;
using Organization.Application.Interfaces.Employees;
using Organization.Domain.Employees;
using System;
using System.Collections.Generic;
using System.Text;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticEmployeeDirectoryStore : IEmployeeDirectoryStore
{
    public EmployeeDirectory Load() => 
        new ("synthetic-organization",
            [

                new Employee("synthetic-employee-cto", EmployeeRole.CTO, true),
                new Employee("synthetic-employee-sre", EmployeeRole.SRE, true),
                new Employee("synthetic-employee-software", EmployeeRole.SoftwareEngineer, true),
                new Employee("synthetic-employee-qa", EmployeeRole.QAEngineer, true)
            ]
        );
}
