# AI Agent Web API

This is an AI Agent Web API application created from the `aiagent-webapi` template. This template is currently in a preview stage. If you have feedback, please take a [brief survey](https://aka.ms/dotnet/aiagent-webapi/preview1/survey).

## Execution and pricing status

**This development application is not production-ready. Live OpenAI provider requests and API expenditure are not authorized; the authorized external API expenditure is $0.00. Do not configure a live provider credential or invoke provider-backed workflow endpoints unless separate authorization is granted.** The Development endpoints below can initiate provider requests when configured.

The only authorized runtime model is the exact, case-sensitive `OpenAI:Model=gpt-6-luna`, and `OpenAI:ProcessingTier=Standard` is the only authorized requested processing tier. Startup rejects overrides to other models or tiers even when pricing exists for them; the authorized model and tier must also have effective pricing. This model authorization does not authorize live provider execution. The provider adapter uses `service_tier=default` and `reasoning_effort=none`. Fast pricing is retained only to account for provider-reported Fast usage; Fast requests are not authorized.

The pricing approval is recorded as [FIN-CATALOG-003-APPROVAL-001](../../docs/research/gpt-6-luna-pricing-approval.md). It approves Standard and Fast short-context prices for estimated accounting, not provider execution. Approval timestamp verification and independent implementation verification remain pending. The provider-effective date is unknown; the organization-effective date is December 7, 2026 UTC.

Usage costs are token-derived estimates, not invoices, complete provider charges, request-cost upper bounds, or settlement evidence. The calculator does not cover cache-write charges, long-context pricing, regional premiums, tool fees, taxes, discounts, or other unsupported billing dimensions. If the provider does not report the actual tier, the requested tier is used and the result is marked as an estimate; missing or unsupported tiers are not priced.

## Getting Started

### Runtime configuration

`appsettings.json` sets `OpenAI:Model` to `gpt-6-luna` and `OpenAI:ProcessingTier` to `Standard`; it contains approved pricing entries with verification and approval metadata. `OpenAI:ApiKey` is required for application startup but is deliberately not documented as a setup step while live execution is unauthorized. A configured credential would not itself grant authorization to make provider requests.

### Run and test the application

The application requires a provider credential to start, and the Development workflow endpoints can make live provider calls. Do not run these endpoints or configure a live credential under the current $0.00 expenditure authorization. Development-only routes include `POST /test/workflows/incident`, `POST /test/cto/delegate`, and usage-record inspection endpoints. Use synthetic/mocked provider tests for local verification.

DevUI and OpenAI Responses and Conversations endpoint integrations are disabled.

## How It Works

The incident investigation workflow runs the SRE, SoftwareEngineer, QAEngineer, and CTO agents in sequence. Each uses a keyed usage-tracked chat client.

## Template Parameters

When creating a new project, you can customize it using template parameters:

```bash
# Specify AI service provider
dotnet new aiagent-webapi --provider azureopenai

# Specify a custom chat model
dotnet new aiagent-webapi --chat-model gpt-4o

# Use API key authentication for Azure OpenAI
dotnet new aiagent-webapi --provider azureopenai --managed-identity false

# Use Ollama with a different model
dotnet new aiagent-webapi --provider ollama --chat-model llama3.1
```

### Available Parameters

- **`--provider`**: Choose the AI service provider
  - `azureopenai` - Azure OpenAI
  - `openai` - OpenAI Platform
  - `ollama` - Ollama (local development)

- **`--chat-model`**: Specify the chat model/deployment name
  - Template default for OpenAI/Azure OpenAI: `gpt-4o-mini` (the current application configuration instead targets `gpt-6-luna`)
  - Default for Ollama: `llama3.2`

- **`--managed-identity`**: Use managed identity for Azure services (default: `true`)
  - Only applicable when `--provider azureopenai`

- **`--framework`**: Target framework (default: `net10.0`)
  - Options: `net10.0`, `net10.0`, `net9.0`, `net8.0`

## Project Structure

- `Program.cs` - Application entry point and configuration
- `appsettings.json` - Application configuration
- `Properties/launchSettings.json` - Launch profiles for development

## Learn More

- [AI apps for .NET developers](https://learn.microsoft.com/dotnet/ai)
- [Microsoft Agent Framework Documentation](https://aka.ms/dotnet/agent-framework/docs)
- [OpenAI Platform](https://platform.openai.com)

## Troubleshooting

**Problem**: Application fails with "Missing configuration: OpenAI:ApiKey"

**Solution**: The runtime requires this setting to start. Do not add a live credential under the current execution restriction; use synthetic/mocked tests unless separate provider-execution authorization is granted.

**Problem**: API requests fail with authentication errors

**Solution**: Do not troubleshoot by retrying with a live key while provider execution is unauthorized. Any future credential use requires separate authorization.

