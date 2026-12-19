using AgentEvaluationTests.Infrastructure;
using System;
using System.Collections.Generic;
using System.Text;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeeDirectoryTests
{
    [Theory]
    [InlineData("CTO", "synthetic-employee-cto")]
    [InlineData("SRE", "synthetic-employee-sre")]
    [InlineData("SoftwareEngineer","synthetic-employee-software")]
    [InlineData("QAEngineer", "synthetic-employee-qa")]
    public void FixedEmployeesResolveByTrustedKey(
    string key,
    string expectedId)
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        var employee = directory.RequireActive(key);

        Assert.Equal(expectedId, employee.Id);
        Assert.True(employee.IsActive);
    }

    [Theory]
    [InlineData("CEO")]
    [InlineData("cto")]
    [InlineData("UnknownEmployee")]
    public void UnknownKeysAreRejected(string key)
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        Assert.Throws<InvalidOperationException>(
            () => directory.RequireActive(key));
    }
}
