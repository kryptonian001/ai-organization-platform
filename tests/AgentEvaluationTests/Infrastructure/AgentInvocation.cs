using System;
using System.Collections.Generic;
using System.Text;

namespace AgentEvaluationTests.Infrastructure;
public sealed record AgentInvocation(
    long Sequence,
    string EmployeeRole,
    string[] Messages,
    DateTimeOffset InvokedAt,
    bool CancellationRequested);