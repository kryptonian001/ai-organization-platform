# AI Organization Platform

This repository is the foundation for a planned modular .NET platform for
orchestrating autonomous AI software development teams with role-based agents
and policy-driven governance. The directories describe intended boundaries;
no platform functionality has been implemented yet.

## Project objectives

- Establish persistent AI employees with defined roles, responsibilities,
  permissions, and reporting relationships.
- Support autonomous task delegation, execution, collaboration, and reporting.
- Monitor deployed websites, diagnose incidents, implement proposed
  remediations, and validate changes.
- Maintain human oversight for restricted and production-impacting operations.
- Support interchangeable AI providers while controlling operational costs.
- Establish a reusable organizational framework that is not limited to website
  maintenance.

## Architecture

The planned design combines Clean Architecture and Ports and Adapters to isolate
the domain and application from infrastructure and external services. It will
use Event-Driven Architecture and Asynchronous Messaging for decoupled
coordination, Configuration-Driven Design for organizational setup,
Policy-Based Authorization for enforced access decisions, and Human-in-the-Loop
governance for operations requiring oversight.

The following abstractions have distinct planned responsibilities:

- **Employee:** A persistent organizational identity with a role,
  responsibilities, permissions, and reporting relationships.
- **Agent:** The decision-making behavior acting on behalf of an employee.
- **Worker:** An execution process that hosts or performs work for agents.
- **WorkItem:** A unit of work to be delegated, executed, and tracked.
- **Tool:** A capability an agent may request to use, subject to authorization.
- **Policy:** Rules governing permissions, constraints, and required approvals.

## Planned technology stack

- C# and .NET, ASP.NET Core, and .NET Worker Services.
- Entity Framework Core, SQL Server Express, and SQLite.
- Docker and Docker Compose.
- Blazor.
- Ollama and the OpenAI API.
- GitHub Copilot, subject to verification of eligibility for unattended execution.
- Uptime Kuma and Caddy.
- GitHub Projects, Issues, and Actions.

## Infrastructure strategy

The planned local-first hybrid infrastructure uses a desktop computer as the
primary organizational execution environment, an IONOS VPS for independent
website monitoring and persistent external messaging, and optionally a Mac Mini
for secondary workloads and monitoring. The desktop will initiate HTTPS polling
to retrieve external messages; the VPS will have no direct inbound access to the
desktop or private network. Messaging is intended to provide persistent storage,
acknowledgement, retries, and duplicate detection.

## Initial organizational structure

- Human Owner / CEO.
- Chief Technology Officer Agent — the first planned AI employee.
- Engineering Manager Agent.
- Software Engineer Agent.
- Site Reliability Engineer Agent.
- Quality Assurance Engineer Agent.
- DevOps Engineer Agent.

## Security and governance

The planned platform will follow these principles:

- Least privilege and programmatically enforced permissions.
- Separation of duties and human approval for restricted operations.
- Persistent audit history and AI budget enforcement.
- Isolation of agent execution environments.
- External messages and AI-generated instructions are untrusted.
- AI models cannot grant themselves additional authority.

## Directory structure

All directories below are placeholders for planned responsibilities:

```text
/
├── src/
│   ├── Organization.Domain/          # Domain concepts and rules
│   ├── Organization.Application/     # Application use cases and orchestration
│   ├── Organization.Infrastructure/  # Persistence and external integrations
│   ├── Organization.Contracts/       # Shared contracts and messages
│   ├── Agents.Runtime/               # Reusable agent execution runtime
│   ├── Agents.Executive/             # Executive agent behaviors
│   ├── Agents.Engineering/           # Engineering agent behaviors
│   ├── Agents.Operations/            # Operations agent behaviors
│   ├── AI.Abstractions/              # Provider-independent AI interfaces
│   ├── AI.Ollama/                    # Ollama provider integration
│   ├── AI.OpenAI/                    # OpenAI provider integration
│   ├── AI.Copilot/                   # Planned Copilot integration, subject to eligibility
│   ├── Organization.API/             # HTTP API
│   ├── Organization.Worker/          # Background worker services
│   └── Organization.Portal/          # Organizational management interface
├── tests/
│   ├── UnitTests/                    # Unit tests
│   ├── IntegrationTests/             # Integration tests
│   └── AgentEvaluationTests/         # Agent behavior evaluations
└── configuration/
    ├── employees/                    # Employee configuration
    ├── policies/                     # Governance policy configuration
    └── prompts/                      # Agent prompt configuration
```

## Development roadmap

1. Employee foundation.
2. Reusable agent runtime.
3. CTO agent implementation.
4. Operational infrastructure and messaging integration.
5. Organizational management portal.
6. Security, reliability, and behavioral validation.
7. Additional employee provisioning.
