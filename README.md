# AI Organization Platform

This repository is an early development prototype for a planned modular .NET
platform for orchestrating AI software-development agents with role-based
responsibilities and policy-driven governance. A limited agent workflow,
delegation path, OpenAI adapter, usage tracking, and estimated-cost components
are implemented; the broader organizational platform remains planned.

**The platform is not production-ready. Live provider requests and API
expenditure are not authorized (authorized external API expenditure: $0.00).
Do not use provider-backed workflows or deploy this application to production
unless separate authorization is granted.** The current target configuration is
OpenAI `gpt-6-luna` with requested processing tier `Standard`; see the
[pricing approval](docs/research/gpt-6-luna-pricing-approval.md), which approves
pricing for estimated accounting and does not authorize provider execution.

## Current implementation status

The Web API prototype currently includes an incident-investigation workflow,
CTO delegation, keyed agent chat clients, and development-only workflow and
usage-inspection endpoints. Usage records and the model-pricing catalog are
in-memory. The financial components capture provider usage metadata, select
pricing by provider/model/processing tier and effective date, calculate
token-derived USD amounts, and aggregate calculated, estimated, and unknown
costs. These amounts are estimates only; they are not invoices, complete
provider charges, conservative request-cost bounds, or settlement evidence.
The calculator omits unsupported billing dimensions, and the platform does not
provide a durable financial ledger, budget enforcement, or production
settlement. Approval timestamp verification and independent implementation
verification remain pending.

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

## Continuous integration

GitHub Actions restores and builds the complete solution, discovers tests, and
runs the synthetic test suite with a fixed seed. Discovery and test execution use
a Linux network namespace with only loopback enabled; no provider credentials
are supplied. Restore and build require network access and are not covered by
this test-execution isolation. The existing synthetic transport guards remain
an additional protection, not permission to make live requests.

The regression baseline is rerun from the pull request base commit. For push
and manual runs, it is the most recent successful push run of this workflow whose
commit is an ancestor of, and different from, the checked-out commit. A missing
baseline fails the run. Previously passing individual test cases must still pass,
so intentional removals or renames require an explicit baseline-policy change.
Baseline failures also fail CI. The workflow
publishes discovery, test output, CTRF and TRX results, the baseline commit and
comparison, and checked-in evaluation documents as a 30-day artifact, including
on failure when available.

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

## Planned directory structure

The following tree illustrates intended boundaries and is not a map of the
current repository layout:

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
