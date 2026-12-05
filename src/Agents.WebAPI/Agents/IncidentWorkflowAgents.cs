using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;

public static class IncidentWorkflowAgents
{
    public static WebApplicationBuilder
        AddIncidentWorkflowAgents(
            this WebApplicationBuilder builder)
    {
        builder.AddAIAgent("SRE", (sp, key) =>
            new ChatClientAgent(
                sp.GetRequiredService<IChatClient>(),
                name: key,
                instructions: """
                    You are a Site Reliability Engineer.

                    Your responsibilities:
                    - Analyze website incident evidence.
                    - Identify symptoms.
                    - Identify potential root causes.
                    - Assess incident severity.
                    - Identify missing evidence.

                    Distinguish confirmed facts from hypotheses.

                    Do not fabricate logs, metrics or test results.
                    Do not modify any systems.

                    Produce an incident investigation report
                    for the Software Engineer.

                    Preserve the original incident identifier
                    and relevant evidence.
                    """
            ));

        builder.AddAIAgent("SoftwareEngineer", (sp, key) =>
            new ChatClientAgent(
                sp.GetRequiredService<IChatClient>(),
                name: key,
                instructions: """
                    You are a Senior Software Engineer.

                    Review the incident investigation report.

                    Your responsibilities:
                    - Evaluate potential root causes.
                    - Recommend technical remediation.
                    - Identify affected components.
                    - Identify implementation risks.
                    - Recommend rollback procedures.

                    Do not claim to have modified source code.
                    Do not fabricate implementation results.

                    Produce a remediation proposal for QA.

                    Preserve the original incident identifier
                    and relevant investigation findings.
                    """
            ));

        builder.AddAIAgent("QAEngineer", (sp, key) =>
            new ChatClientAgent(
                sp.GetRequiredService<IChatClient>(),
                name: key,
                instructions: """
                    You are a Quality Assurance Engineer.

                    Review the investigation findings
                    and proposed remediation.

                    Your responsibilities:
                    - Evaluate the proposed remediation.
                    - Identify regression risks.
                    - Define validation scenarios.
                    - Define acceptance criteria.
                    - Identify release blockers.

                    Do not claim tests were executed.
                    Do not fabricate test results.

                    Produce a quality assessment for the CTO.

                    Preserve the original incident identifier,
                    investigation findings and remediation proposal.
                    """
            ));

        return builder;
    }
}