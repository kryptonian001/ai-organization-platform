# FIN-CATALOG-002 — Installed API and Source Compatibility Inspection

**Inspection type:** read-only compatibility research  
**Inspection date:** 2026-12-05  
**Workspace:** `kryptonian001/ai-organization-platform`  
**External provider requests:** 0  
**External API expenditure:** $0.00

This document records the installed-version findings and complete relevant application/test-host source requested for developer implementation planning. It is not an implementation plan and does not implement FIN-CATALOG-002. Application source, tests, dependencies, and configuration were not modified for this inspection. The source excerpts below reproduce the inspected checkout and contain no actual credentials; synthetic test credential literals are identified as test-only values.

## 1. Exact resolved dependency versions

Versions were checked against resolved project assets and installed assemblies rather than inferred from package declarations. Installed assembly identity versions observed by reflection:

| Package / assembly | Resolved version | Evidence |
|---|---:|---|
| `OpenAI` | 2.14.0 | Installed `OpenAI.dll`; reflection reports `OpenAI, Version=2.14.0.0` in public member types. |
| `System.ClientModel` | 1.16.0 | Installed `System.ClientModel.dll`; reflection reports `Version=1.16.0.0`. |
| `Microsoft.Extensions.AI` | 10.11.0 | Installed `Microsoft.Extensions.AI.dll` from the 10.11.0 package. |
| `Microsoft.Extensions.AI.Abstractions` | 11.0.1 | Installed `Microsoft.Extensions.AI.Abstractions.dll`; reflection reports `Version=11.0.1.0`. |
| `Microsoft.Extensions.AI.OpenAI` | 10.11.0 | Installed OpenAI adapter assembly/package 10.11.0. |
| `Microsoft.Agents.AI` | 1.28.0 | Installed `Microsoft.Agents.AI.dll`; reflection reports `Version=1.28.0.0`. |
| `Microsoft.Agents.AI.OpenAI` | 1.28.0 | Resolved package/installed assembly for that exact package version. |

Source and package identity references inspected:

- OpenAI SDK 2.14.0 source commit: [`2e77b08828145f658ec04e49aec87abb1543c553`](https://github.com/openai/openai-dotnet/tree/2e77b08828145f658ec04e49aec87abb1543c553).
- System.ClientModel 1.16.0 source commit: [`dcd5b3aadd7fe3ebc73a22408cb514bd18ec3e6f`](https://github.com/Azure/azure-sdk-for-net/tree/dcd5b3aadd7fe3ebc73a22408cb514bd18ec3e6f).
- Microsoft.Extensions.AI/OpenAI adapter 10.11.0 source commit: [`25f07afa51034e37b334210642d7dc5f191c142d`](https://github.com/dotnet/extensions/tree/25f07afa51034e37b334210642d7dc5f191c142d).
- Agent Framework 1.28.0 source commit: [`924a6e50ec0336f3c965ee8b1151c54085888b6e`](https://github.com/microsoft/agent-framework/tree/924a6e50ec0336f3c965ee8b1151c54085888b6e).

The repository targets .NET 10. The projects resolving the relevant packages are `src\Agents.WebAPI\Agents.WebAPI.csproj`, `src\Agents.Runtime\Agents.Runtime.csproj`, `src\Organization.Application\Organization.Application.csproj`, and `tests\AgentEvaluationTests\AgentEvaluationTests.csproj`. Resolved identities above describe this inspection's installed artifacts, not a recommendation to upgrade or change package references.

## 2. Installed OpenAI SDK processing-tier API

Evidence: installed `OpenAI.dll` 2.14.0 reflection metadata, with exact-version SDK source at the commit above. The SDK's `OPENAI001` annotation is an experimental compiler diagnostic; consumers must account for it or suppress/propagate it using the repository's existing policy.

| Member | Installed signature/type | Access / diagnostic |
|---|---|---|
| `ChatCompletionOptions.ServiceTier` | `ChatServiceTier? ServiceTier { get; set; }` | Read/write; `[Experimental("OPENAI001")]`. |
| `ChatCompletion.ServiceTier` | `ChatServiceTier? ServiceTier { get; }` | Read-only response metadata; `[Experimental("OPENAI001")]`. |
| `StreamingChatCompletionUpdate.ServiceTier` | `ChatServiceTier? ServiceTier { get; }` | Read-only update metadata; `[Experimental("OPENAI001")]`. |
| `ChatServiceTier` | `public readonly struct`-style string-backed extensible value type; public `ChatServiceTier(string value)`, `ToString()`, equality, and implicit conversion from `string` | The type is `[Experimental("OPENAI001")]`. This is not a closed enum; arbitrary string values are representable. |

Named static tier values in this installed SDK are `ChatServiceTier.Auto`, `Default`, `Flex`, and `Scale`. There is **no named `Standard` or `Fast` constant** in this installed `ChatServiceTier` API. Do not equate `Default` with the provider's published Standard rate tier without authoritative service behavior documentation; the names alone do not prove that mapping.

The related native `Patch` properties are:

- `ref System.ClientModel.Primitives.JsonPatch ChatCompletionOptions.Patch { get; }`
- `ref System.ClientModel.Primitives.JsonPatch ChatCompletion.Patch { get; }`
- `ref System.ClientModel.Primitives.JsonPatch StreamingChatCompletionUpdate.Patch { get; }`

Each `Patch` member and `JsonPatch` is marked `[Experimental("SCME0001")]`. Reflection confirms the installed `JsonPatch` provides typed `Set`, `Append`, `Remove`, `SetNull`, `AppendNull`, JSON-value overloads, and JSON access/serialization helpers. This is the SDK's additional/unknown JSON member preservation/patch facility. It is not a `ChatOptions.AdditionalProperties` API, and using it is experimental. `ChatCompletionOptions` itself has no public `AdditionalProperties` property.

Installed `ChatClient` constructors accepting options include:

```csharp
ChatClient(string model, ApiKeyCredential credential, OpenAIClientOptions options)
ChatClient(string model, AuthenticationPolicy authenticationPolicy, OpenAIClientOptions options)
ChatClient(ClientPipeline pipeline, string model, OpenAIClientOptions options)
```

The SDK also has constructors not requiring `OpenAIClientOptions`; these can bypass the injected transport if later code chooses those overloads.

## 3. Microsoft.Extensions.AI request and response APIs

Evidence: installed `Microsoft.Extensions.AI.Abstractions` 11.0.1 and `Microsoft.Extensions.AI` 10.11.0 reflection metadata/XML docs. Exact-version copy semantics are in [`ChatOptions.cs`](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI.Abstractions/ChatCompletion/ChatOptions.cs) at commit `25f07afa51034e37b334210642d7dc5f191c142d`: its protected copy constructor assigns `RawRepresentationFactory = other.RawRepresentationFactory`, clones `AdditionalProperties`, and `Clone()` returns `new(this)`. The adapter-specific behavior is further detailed in section 4.

| API | Exact installed type/signature | Relevance |
|---|---|---|
| `ChatOptions.RawRepresentationFactory` | `Func<IChatClient, object?>? RawRepresentationFactory { get; set; }` | Provider adapter hook for producing a native options object. |
| `ChatOptions.Clone` | `public virtual ChatOptions Clone()` | Agent/decorator option copying hook. |
| `ChatOptions.AdditionalProperties` | `AdditionalPropertiesDictionary AdditionalProperties { get; set; }` | Extensible metadata dictionary; the OpenAI adapter does not generically translate arbitrary values here to `service_tier`. |
| `ChatResponse.RawRepresentation` | `object? RawRepresentation { get; set; }` | Can carry native completion. |
| `ChatResponse.AdditionalProperties` | `AdditionalPropertiesDictionary AdditionalProperties { get; set; }` | Extensible response metadata, but adapter service tier is not populated here in inspected source. |
| `ChatResponseUpdate.RawRepresentation` | `object? RawRepresentation { get; set; }` | Can carry native streaming update. |
| `ChatResponseUpdate.AdditionalProperties` | `AdditionalPropertiesDictionary AdditionalProperties { get; set; }` | Extensible update metadata; adapter service tier is not populated here in inspected source. |
| `DelegatingChatClient` | `DelegatingChatClient(IChatClient innerClient)` | Base decorator; virtual normal and streaming methods forward to the wrapped client. |
| `AsIChatClient` | `IChatClient OpenAIClientExtensions.AsIChatClient(OpenAI.Chat.ChatClient chatClient)` | Exact adapter conversion used by the app. |

`IChatClient` normal response signature (used by the application/decorators):

```csharp
Task<ChatResponse> GetResponseAsync(
	IEnumerable<ChatMessage> messages,
	ChatOptions? options = null,
	CancellationToken cancellationToken = default);
```

Streaming signature:

```csharp
IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
	IEnumerable<ChatMessage> messages,
	ChatOptions? options = null,
	CancellationToken cancellationToken = default);
```

`ChatResponse` and `ChatResponseUpdate` also expose standard response fields such as `ModelId`, `ResponseId`, `CreatedAt`, `FinishReason`, and response content; these are separate from their raw-representation properties.

## 4. Exact OpenAI adapter request/response behavior

Evidence: exact-version source files from `dotnet/extensions` commit `25f07afa51034e37b334210642d7dc5f191c142d`:

- [`OpenAIChatClient.cs`](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIChatClient.cs)
- [`OpenAIClientExtensions.cs`](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIClientExtensions.cs)

Confirmed behavior:

1. `OpenAIChatClient.GetResponseAsync` and `GetStreamingResponseAsync` both translate messages and call `ToOpenAIOptions(options)`.
2. The adapter invokes `ChatOptions.RawRepresentationFactory`. If that factory yields an `OpenAI.Chat.ChatCompletionOptions`, it starts with/uses that native options instance and maps standard `ChatOptions` fields onto it. This supports native `ChatCompletionOptions.ServiceTier` values as provider options.
3. If the factory does not yield native OpenAI chat options, the adapter creates options and maps the recognized generic fields. Arbitrary `ChatOptions.AdditionalProperties` are not copied as unknown JSON and are not converted into `service_tier` by this adapter source.
4. The same translation is used for regular and streaming requests, so the native request options (including configured service tier) are supplied for both paths.
5. Nonstreaming response conversion stores the original OpenAI `ChatCompletion` as `ChatResponse.RawRepresentation`. A caller can inspect its typed `ServiceTier` property without parsing generic additional properties.
6. Streaming conversion stores the original `StreamingChatCompletionUpdate` as each `ChatResponseUpdate.RawRepresentation`. That typed native update exposes `ServiceTier` when provided by the response stream.
7. The adapter additionally records `openai.response.service_tier` and `openai.response.system_fingerprint` as Activity tags for an eligible current chat Activity. The inspected adapter does not map service-tier metadata into `ChatResponse.AdditionalProperties` or `ChatResponseUpdate.AdditionalProperties`.

The source establishes SDK/adapter mapping and metadata retention, not whether a remote account/model will accept a tier or return it. No provider request was made.

## 5. Microsoft Agent Framework option propagation

Evidence: installed `Microsoft.Agents.AI` 1.28.0 reflection metadata and exact-version source at commit `924a6e50ec0336f3c965ee8b1151c54085888b6e`: [`ChatClientAgent.cs`](https://github.com/microsoft/agent-framework/blob/924a6e50ec0336f3c965ee8b1151c54085888b6e/dotnet/src/Microsoft.Agents.AI/ChatClient/ChatClientAgent.cs) and [`ChatClientAgentOptions.cs`](https://github.com/microsoft/agent-framework/blob/924a6e50ec0336f3c965ee8b1151c54085888b6e/dotnet/src/Microsoft.Agents.AI/ChatClient/ChatClientAgentOptions.cs). Default function-loop implementation is in exact-version [`FunctionInvokingChatClient.cs`](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI/ChatCompletion/FunctionInvokingChatClient.cs) from Extensions commit `25f07afa51034e37b334210642d7dc5f191c142d`. Reflection confirms public `ChatClientAgentOptions.ChatOptions`, `ChatClientAgentRunOptions.ChatOptions`, and `ChatClientAgentRunOptions.Clone()`.

- `ChatClientAgent` clones its mutable `ChatClientAgentOptions` at construction. Its `CreateConfiguredChatOptions` clones supplied run chat options; with both run and agent defaults present, run properties take precedence and unset properties are filled from agent options. Agent `AdditionalProperties` are merged without overwriting request properties. The agent's raw-representation factory is chained as a fallback after the run factory. `ChatOptions.Clone()` is the installed virtual copy API. These operations avoid mutating the agent's configured defaults.
- Initial non-streaming agent execution calls `IChatClient.GetResponseAsync(inputMessagesForChatClient, chatOptions, cancellationToken)` with the configured/merged options (`ChatClientAgent.RunCoreAsync`).
- Streaming execution calls `IChatClient.GetStreamingResponseAsync(inputMessagesForChatClient, chatOptions, cancellationToken)` using the same options produced by session preparation (`RunCoreStreamingAsync`).
- Agent run options may override `ResponseFormat` (structured output) after the options merge. The override mutates the per-run options object, not the agent's stored defaults, and does not clear `RawRepresentationFactory` in the inspected implementation.
- By default, `ChatClientAgent` calls `WithDefaultAgentMiddleware`, which includes `FunctionInvokingChatClient` where automatic function invocation is needed; `UseProvidedChatClientAsIs` opts out of default decorators. `FunctionInvokingChatClient.GetResponseAsync` and `GetStreamingResponseAsync` pass the same options reference to each inner call unless a loop operation must change it. `UpdateOptionsForNextIteration` clones only when it needs to mutate tool mode, conversation ID, or continuation token; `PrepareOptionsForLastIteration` clones before filtering function-declaration tools. `ChatOptions.Clone()` preserves the raw factory, so those clones retain provider-specific raw-option creation across function-calling requests. This is the exact-version behavior, rather than a blanket claim that every tool iteration clones options.
- `ChatClientAgentRunOptions.ChatClientFactory` can transform/replace the `IChatClient` at run time. A replacement client/adapter is a distinct option path and must support the same options behavior if a provider option must be enforced there.
- Application workflow source uses independent `ChatClientAgent` instances for SRE, SoftwareEngineer, QAEngineer, and CTO, assembled sequentially in that order. Sequential workflow orchestration is not itself a provider-options merger: each agent request uses that agent's own configured/run options.

The source confirms the option-forwarding mechanics, not application-level tier configuration: current application source defines no `RawRepresentationFactory`, no `ServiceTier`, and no explicit tier choice. There was no live agent/provider request.

## 6. Complete current application and test-infrastructure source

These are the current source files/equivalents requested for implementation preparation. The code blocks are complete for each named file. No real API key is present in any excerpt. The integration host's `synthetic-test-key` and `test-key` strings are fake test values.

### 6.1 `src\Agents.WebAPI\Program.cs` — production OpenAI construction/registration

```csharp
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Agents;
using Agents.WebAPI.Configuration;
using Agents.WebAPI.Extensions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Workflows;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services;
using Organization.Application.Services.Delegation;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Models;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Tools;
using Organization.Infrastructure.Financial;
using Organization.Infrastructure.Usage;
using System.ClientModel;
using System.ComponentModel;
using System.Text.Json;



var builder = WebApplication.CreateBuilder(args);

//var chatClient = new ChatClient(
//        model,
//        new ApiKeyCredential(apiKey))
//    .AsIChatClient();

string[] agentNames =
[
	"CTO",
	"SRE",
	"SoftwareEngineer",
	"QAEngineer"
];

builder.Services.AddSingleton<OpenAIClientOptions>();

foreach (var agentName in agentNames)
{
	builder.Services.AddKeyedSingleton<IChatClient>(
		agentName,
		(sp, key) =>
		{
			var (model, apiKey) = GetOpenAISettings(
				sp.GetRequiredService<IConfiguration>());
			var providerClient =
				new ChatClient(
					model,
					new ApiKeyCredential(apiKey),
					sp.GetRequiredService<OpenAIClientOptions>())
				.AsIChatClient();

			return new UsageTrackingChatClient(
				providerClient,
				sp.GetRequiredService<IUsageRecorder>(),
				sp.GetRequiredService<
					UsageExecutionContext>(),
				(string)key!,
				"OpenAI",
				model,
				sp.GetRequiredService<ILogger<UsageTrackingChatClient>>());
		});
}

builder.AddExecutiveAgents()
	   .AddIncidentWorkflowAgents()
	   .AddIncidentInvestigationWorkflow();

builder.Services.AddScoped<
	IDelegationService,
	DelegationService>();

// Register services for OpenAI responses and conversations (also required for DevUI)
//builder.Services.AddOpenAIResponses();
//builder.Services.AddOpenAIConversations();

builder.Services.AddSingleton<
	IUsageRecorder,
	InMemoryUsageRecorder>();

builder.Services.AddSingleton<
	UsageExecutionContext>();
builder.Services.AddSingleton<IUsageExecutionContext>(
	sp => sp.GetRequiredService<UsageExecutionContext>());

builder.Services.AddSingleton<IModelPricingCatalog>(sp =>
{
	var configuration =
		sp.GetRequiredService<IConfiguration>();
	var (model, _) = GetOpenAISettings(configuration);
	var catalog = new InMemoryModelPricingCatalog(
		ModelPricingConfiguration.Load(configuration));

	if (catalog.Find(
			"OpenAI",
			model,
			DateTimeOffset.UtcNow) is null)
	{
		throw new InvalidOperationException(
			$"No effective pricing definition exists " +
			$"for the configured OpenAI model '{model}'.");
	}

	return catalog;
});

builder.Services.AddSingleton<
	IUsageCostCalculator,
	UsageCostCalculator>();

builder.Services.AddSingleton<
	IUsageCostAggregator,
	UsageCostAggregator>();

var app = builder.Build();
_ = GetOpenAISettings(app.Configuration);
_ = app.Services.GetRequiredService<IModelPricingCatalog>();
app.UseHttpsRedirection();

// Map endpoints for OpenAI responses and conversations (also required for DevUI)
//app.MapOpenAIResponses();
//app.MapOpenAIConversations();


if (builder.Environment.IsDevelopment())
{
	app.MapDevelopmentEndpoints();
}

 app.Run();

static (string Model, string ApiKey) GetOpenAISettings(IConfiguration configuration)
{
	var model = configuration["OpenAI:Model"]
		?? throw new InvalidOperationException("Missing configuration: OpenAI:Model");
	var apiKey = configuration["OpenAI:ApiKey"]
		?? throw new InvalidOperationException("Missing configuration: OpenAI:ApiKey");
	return (model, apiKey);
}

[Description("Formats the story for publication, revealing its title.")]
string FormatStory(string title, string story) => $"""
	**Title**: {title}

	{story}
	""";

public partial class Program;
```

### 6.2 `src\Organization.Contracts\Financial\ModelPricing.cs`

```csharp
namespace Organization.Contracts.Financial;

public sealed record ModelPricing(
	Guid PricingId,
	string Provider,
	string Model,
	string Currency,
	decimal InputPricePerMillionTokens,
	decimal? CachedInputPricePerMillionTokens,
	decimal OutputPricePerMillionTokens,
	DateTimeOffset EffectiveFrom,
	string SourceReference,
	DateTimeOffset? VerifiedAt = null,
	string BillingProfile = "StandardTextTokens");
```

### 6.3 `src\Organization.Contracts\Usage\TokenUsageRecord.cs`

```csharp
namespace Organization.Contracts.Usage;

public sealed record TokenUsageRecord(
	Guid RequestId,
	Guid? ExecutionId,
	Guid? AssignmentId,
	string AgentName,
	string Provider,
	string RequestedModel,
	string? ActualModel,
	long? InputTokens,
	long? OutputTokens,
	long? TotalTokens,
	long? CachedInputTokens,
	DateTimeOffset StartedAt,
	DateTimeOffset CompletedAt,
	TimeSpan Duration,
	UsageExecutionStatus Status,
	string? ErrorType,
	bool IsStreaming)
{
	public bool HasUsageData =>
		InputTokens.HasValue ||
		OutputTokens.HasValue ||
		TotalTokens.HasValue ||
		CachedInputTokens.HasValue;

	public bool HasCompleteTokenCounts =>
		InputTokens.HasValue &&
		OutputTokens.HasValue &&
		TotalTokens.HasValue;
}
```

### 6.4 `src\Organization.Contracts\Financial\UsageCostRecord.cs`

```csharp
namespace Organization.Contracts.Financial;

public sealed record UsageCostRecord(
	Guid RequestId,
	Guid? ExecutionId,
	Guid? AssignmentId,
	string AgentName,
	string Provider,
	string Model,
	Guid? PricingId,
	string? Currency,
	decimal? InputCost,
	decimal? CachedInputCost,
	decimal? OutputCost,
	decimal? TotalCost,
	UsageCostStatus Status,
	string? Reason,
	DateTimeOffset CalculatedAt);
```

### 6.5 `src\Organization.Application\Interfaces\Financial\IModelPricingCatalog.cs`

```csharp
using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IModelPricingCatalog
{
	ModelPricing? Find(
		string provider,
		string model,
		DateTimeOffset effectiveAt);
}
```

### 6.6 `src\Organization.Infrastructure\Financial\InMemoryModelPricingCatalog.cs`

```csharp
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Infrastructure.Financial;

public sealed class InMemoryModelPricingCatalog
	: IModelPricingCatalog
{
	private readonly ModelPricing[] _prices;

	public InMemoryModelPricingCatalog(
		IEnumerable<ModelPricing> prices)
	{
		ArgumentNullException.ThrowIfNull(prices);

		_prices = prices.ToArray();

		foreach (var price in _prices)
		{
			Validate(price);
		}

		if (_prices
			.GroupBy(x => x.PricingId)
			.Any(group => group.Count() > 1))
		{
			throw new ArgumentException(
				"Duplicate pricing identifiers.");
		}

		if (_prices
			.GroupBy(x => (
				Provider: x.Provider.ToUpperInvariant(),
				x.Model,
				x.EffectiveFrom))
			.Any(group => group.Count() > 1))
		{
			throw new ArgumentException(
				"Duplicate effective pricing definitions.");
		}
	}

	public ModelPricing? Find(
		string provider,
		string model,
		DateTimeOffset effectiveAt)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(provider);
		ArgumentException.ThrowIfNullOrWhiteSpace(model);

		return _prices
			.Where(price =>
				string.Equals(
					price.Provider,
					provider,
					StringComparison.OrdinalIgnoreCase)
				&&
				string.Equals(
					price.Model,
					model,
					StringComparison.Ordinal)
				&&
				price.EffectiveFrom <= effectiveAt)
			.OrderByDescending(price => price.EffectiveFrom)
			.FirstOrDefault();
	}

	private static void Validate(ModelPricing price)
	{
		ArgumentNullException.ThrowIfNull(price);

		if (price.PricingId == Guid.Empty)
		{
			throw new ArgumentException(
				"PricingId is required.");
		}

		if (price.BillingProfile != "StandardTextTokens")
		{
			throw new ArgumentException(
				"Unsupported billing profile.");
		}

		ArgumentException.ThrowIfNullOrWhiteSpace(
			price.Provider);

		ArgumentException.ThrowIfNullOrWhiteSpace(
			price.Model);

		ArgumentException.ThrowIfNullOrWhiteSpace(
			price.Currency);

		ArgumentException.ThrowIfNullOrWhiteSpace(
			price.SourceReference);

		if (price.InputPricePerMillionTokens < 0 ||
			price.OutputPricePerMillionTokens < 0 ||
			price.CachedInputPricePerMillionTokens is < 0)
		{
			throw new ArgumentException(
				"Pricing rates cannot be negative.");
		}

		if (price.CachedInputPricePerMillionTokens
			> price.InputPricePerMillionTokens)
		{
			throw new ArgumentException(
				"Cached input pricing cannot exceed " +
				"standard input pricing in this catalog.");
		}
	}
}
```

### 6.7 `src\Agents.WebAPI\Configuration\ModelPricingConfiguration.cs`

```csharp
using System.Globalization;
using Organization.Contracts.Financial;

namespace Agents.WebAPI.Configuration;

public static class ModelPricingConfiguration
{
	public const string SectionPath =
		"Financial:Pricing:Entries";

	public static IReadOnlyList<ModelPricing> Load(
		IConfiguration configuration)
	{
		ArgumentNullException.ThrowIfNull(configuration);

		var entries = configuration
			.GetSection(SectionPath)
			.GetChildren()
			.Select(ParseEntry)
			.ToArray();

		if (entries.Length == 0)
		{
			throw new InvalidOperationException(
				"At least one model pricing definition is required.");
		}

		return Array.AsReadOnly(entries);
	}

	private static ModelPricing ParseEntry(
		IConfigurationSection section)
	{
		var pricingIdText = Required(section, "PricingId");

		if (!Guid.TryParse(pricingIdText, out var pricingId) ||
			pricingId == Guid.Empty)
		{
			throw Invalid(section, "PricingId");
		}

		var currency = Required(section, "Currency");

		if (!string.Equals(
				currency,
				"USD",
				StringComparison.OrdinalIgnoreCase))
		{
			throw Invalid(section, "Currency");
		}

		var billingProfile =
			Required(section, "BillingProfile");

		if (billingProfile != "StandardTextTokens")
		{
			throw Invalid(section, "BillingProfile");
		}

		var source = Required(section, "SourceReference");

		if (!Uri.TryCreate(
				source,
				UriKind.Absolute,
				out var sourceUri) ||
			sourceUri.Scheme != Uri.UriSchemeHttps)
		{
			throw Invalid(section, "SourceReference");
		}

		var effectiveFrom =
			RequiredDate(section, "EffectiveFrom");

		var verifiedAt =
			RequiredDate(section, "VerifiedAt");

		return new ModelPricing(
			PricingId: pricingId,
			Provider: Required(section, "Provider"),
			Model: Required(section, "Model"),
			Currency: currency.ToUpperInvariant(),
			InputPricePerMillionTokens:
				RequiredDecimal(
					section,
					"InputPricePerMillionTokens"),
			CachedInputPricePerMillionTokens:
				OptionalDecimal(
					section,
					"CachedInputPricePerMillionTokens"),
			OutputPricePerMillionTokens:
				RequiredDecimal(
					section,
					"OutputPricePerMillionTokens"),
			EffectiveFrom: effectiveFrom,
			SourceReference: source,
			VerifiedAt: verifiedAt,
			BillingProfile: billingProfile);
	}

	private static string Required(
		IConfigurationSection section,
		string key)
	{
		var value = section[key];

		if (string.IsNullOrWhiteSpace(value))
		{
			throw Invalid(section, key);
		}

		return value;
	}

	private static decimal RequiredDecimal(
		IConfigurationSection section,
		string key)
	{
		var value = Required(section, key);

		if (!decimal.TryParse(
				value,
				NumberStyles.AllowDecimalPoint |
				NumberStyles.AllowLeadingSign,
				CultureInfo.InvariantCulture,
				out var result))
		{
			throw Invalid(section, key);
		}

		return result;
	}

	private static decimal? OptionalDecimal(
		IConfigurationSection section,
		string key)
	{
		if (section[key] is null)
		{
			return null;
		}

		return RequiredDecimal(section, key);
	}

	private static DateTimeOffset RequiredDate(
		IConfigurationSection section,
		string key)
	{
		var value = Required(section, key);

		// Require an explicit UTC or offset designator.
		var hasOffset =
			value.EndsWith("Z", StringComparison.Ordinal) ||
			(value.Length >= 6 &&
			 value[^6] is '+' or '-' &&
			 value[^3] == ':');

		if (!hasOffset ||
			!DateTimeOffset.TryParse(
				value,
				CultureInfo.InvariantCulture,
				DateTimeStyles.None,
				out var result))
		{
			throw Invalid(section, key);
		}

		return result;
	}

	private static InvalidOperationException Invalid(
		IConfigurationSection section,
		string key)
	{
		return new InvalidOperationException(
			$"Invalid pricing configuration: " +
			$"{section.Path}:{key}.");
	}
}
```

### 6.8 `src\Organization.Application\Services\Financial\UsageCostCalculator.cs`

```csharp
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

public sealed class UsageCostCalculator(
	IModelPricingCatalog pricingCatalog)
	: IUsageCostCalculator
{
	private const decimal TokensPerMillion = 1_000_000m;

	public UsageCostRecord Calculate(
		TokenUsageRecord usage)
	{
		ArgumentNullException.ThrowIfNull(usage);

		var actualModelKnown =
			!string.IsNullOrWhiteSpace(usage.ActualModel);

		var model = actualModelKnown
			? usage.ActualModel!
			: usage.RequestedModel;

		if (string.IsNullOrWhiteSpace(model) ||
			string.IsNullOrWhiteSpace(usage.Provider))
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.InvalidUsage,
				"Provider or model is missing.");
		}

		if (usage.InputTokens is < 0 ||
			usage.OutputTokens is < 0 ||
			usage.TotalTokens is < 0 ||
			usage.CachedInputTokens is < 0)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.InvalidUsage,
				"Token counts cannot be negative.");
		}

		if (usage.InputTokens is null ||
			usage.OutputTokens is null)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.IncompleteUsage,
				"Input or output token counts are unknown.");
		}

		var inputTokens = usage.InputTokens.Value;
		var outputTokens = usage.OutputTokens.Value;

		if (usage.CachedInputTokens > inputTokens)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.InvalidUsage,
				"Cached input exceeds total input.");
		}

		if (usage.TotalTokens is long totalTokens &&
			(decimal)inputTokens + outputTokens
				!= totalTokens)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.InvalidUsage,
				"Reported total does not equal input " +
				"plus output tokens.");
		}

		var pricing = pricingCatalog.Find(
			usage.Provider,
			model,
			usage.StartedAt);

		if (pricing is null)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.MissingPricing,
				"No applicable model pricing was found.");
		}

		if (!string.Equals(
				pricing.Currency,
				"USD",
				StringComparison.OrdinalIgnoreCase))
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.UnsupportedPricing,
				"Only USD pricing is supported.",
				pricing);
		}

		var cachedTokens = usage.CachedInputTokens ?? 0;

		if (cachedTokens > 0 &&
			pricing.CachedInputPricePerMillionTokens is null)
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.UnsupportedPricing,
				"Cached input pricing is unavailable.",
				pricing);
		}

		var uncachedTokens =
			inputTokens - cachedTokens;

		var inputCost =
			uncachedTokens / TokensPerMillion
			* pricing.InputPricePerMillionTokens;

		var cachedCost =
			cachedTokens / TokensPerMillion
			* (pricing.CachedInputPricePerMillionTokens ?? 0m);

		var outputCost =
			outputTokens / TokensPerMillion
			* pricing.OutputPricePerMillionTokens;

		var totalCost =
			inputCost + cachedCost + outputCost;

		var reasons = new List<string>();

		if (!actualModelKnown)
		{
			reasons.Add(
				"Requested model used because actual " +
				"model was not reported.");
		}

		if (usage.CachedInputTokens is null &&
			inputTokens > 0)
		{
			reasons.Add(
				"Cached input count unknown; all input " +
				"priced at standard rate.");
		}

		if (usage.Status != UsageExecutionStatus.Completed)
		{
			reasons.Add(
				"Request did not complete normally; " +
				"reported usage may be incomplete.");
		}

		var status = reasons.Count == 0
			? UsageCostStatus.Calculated
			: UsageCostStatus.Estimated;

		if (pricing.BillingProfile != "StandardTextTokens")
		{
			return CreateUnpricedRecord(
				usage,
				model,
				UsageCostStatus.UnsupportedPricing,
				"The pricing billing profile is unsupported.",
				pricing);
		}

		return new UsageCostRecord(
			RequestId: usage.RequestId,
			ExecutionId: usage.ExecutionId,
			AssignmentId: usage.AssignmentId,
			AgentName: usage.AgentName,
			Provider: usage.Provider,
			Model: model,
			PricingId: pricing.PricingId,
			Currency: "USD",
			InputCost: inputCost,
			CachedInputCost: cachedCost,
			OutputCost: outputCost,
			TotalCost: totalCost,
			Status: status,
			Reason: reasons.Count == 0
				? null
				: string.Join(" ", reasons),
			CalculatedAt: DateTimeOffset.UtcNow);
	}

	private static UsageCostRecord CreateUnpricedRecord(
		TokenUsageRecord usage,
		string model,
		UsageCostStatus status,
		string reason,
		ModelPricing? pricing = null)
	{
		return new UsageCostRecord(
			RequestId: usage.RequestId,
			ExecutionId: usage.ExecutionId,
			AssignmentId: usage.AssignmentId,
			AgentName: usage.AgentName,
			Provider: usage.Provider,
			Model: model,
			PricingId: pricing?.PricingId,
			Currency: pricing?.Currency,
			InputCost: null,
			CachedInputCost: null,
			OutputCost: null,
			TotalCost: null,
			Status: status,
			Reason: reason,
			CalculatedAt: DateTimeOffset.UtcNow);
	}
}
```

### 6.9 `src\Organization.Application\Services\Financial\UsageCostAggregator.cs`

```csharp
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Application.Services.Financial;

public sealed class UsageCostAggregator
	: IUsageCostAggregator
{
	public UsageCostSummary Aggregate(
		Guid executionId,
		IEnumerable<UsageCostRecord> costs)
	{
		ArgumentNullException.ThrowIfNull(costs);

		if (executionId == Guid.Empty)
		{
			throw new ArgumentException(
				"Execution ID is required.",
				nameof(executionId));
		}

		var records = costs.ToArray();

		foreach (var record in records)
		{
			ValidateRecord(executionId, record);
		}

		if (records
			.GroupBy(x => x.RequestId)
			.Any(group => group.Count() > 1))
		{
			throw new InvalidOperationException(
				"Duplicate usage request IDs detected.");
		}

		var calculated = records
			.Where(x =>
				x.Status == UsageCostStatus.Calculated)
			.ToArray();

		var estimated = records
			.Where(x =>
				x.Status == UsageCostStatus.Estimated)
			.ToArray();

		var numeric = records
			.Where(x => x.TotalCost.HasValue)
			.ToArray();

		var currencies = numeric
			.Select(x => x.Currency!)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray();

		if (currencies.Length > 1)
		{
			throw new InvalidOperationException(
				"Cannot aggregate multiple currencies.");
		}

		var unknownCount =
			records.Length - numeric.Length;

		return new UsageCostSummary(
			ExecutionId: executionId,
			RequestCount: records.Length,
			CalculatedRequestCount: calculated.Length,
			EstimatedRequestCount: estimated.Length,
			UnknownCostRequestCount: unknownCount,
			CalculatedSubtotal: SumOrNull(calculated),
			EstimatedSubtotal: SumOrNull(estimated),
			ReportedCostSubtotal: SumOrNull(numeric),
			AllRequestsPriced:
				records.Length > 0 &&
				unknownCount == 0,
			AllRequestsCalculated:
				records.Length > 0 &&
				calculated.Length == records.Length,
			Currency: currencies.Length == 1
				? currencies[0].ToUpperInvariant()
				: null,
			Costs: Array.AsReadOnly(records));
	}

	private static decimal? SumOrNull(
		UsageCostRecord[] records)
	{
		return records.Length == 0
			? null
			: records.Sum(x => x.TotalCost!.Value);
	}

	private static void ValidateRecord(
		Guid executionId,
		UsageCostRecord record)
	{
		ArgumentNullException.ThrowIfNull(record);

		if (record.RequestId == Guid.Empty)
		{
			throw new InvalidOperationException(
				"Usage request ID is missing.");
		}

		if (record.ExecutionId != executionId)
		{
			throw new InvalidOperationException(
				"Usage record belongs to another execution.");
		}

		if (!Enum.IsDefined(record.Status))
		{
			throw new InvalidOperationException(
				"Unknown usage cost status.");
		}

		var shouldHaveCost =
			record.Status is UsageCostStatus.Calculated
				or UsageCostStatus.Estimated;

		if (shouldHaveCost != record.TotalCost.HasValue)
		{
			throw new InvalidOperationException(
				"Cost amount and status are inconsistent.");
		}

		if (record.TotalCost is < 0)
		{
			throw new InvalidOperationException(
				"Negative usage costs are unsupported.");
		}

		if (record.TotalCost.HasValue &&
			string.IsNullOrWhiteSpace(record.Currency))
		{
			throw new InvalidOperationException(
				"A numeric cost requires a currency.");
		}
	}
}
```

### 6.10 `src\Agents.Runtime\Middleware\UsageTrackingChatClient.cs`

```csharp
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Agents.Runtime.Context;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Exceptions;

namespace Agents.Runtime.Middleware;

public sealed class UsageTrackingChatClient(
	IChatClient innerClient,
	IUsageRecorder recorder,
	UsageExecutionContext executionContext,
	string agentName,
	string provider,
	string defaultModel,
	ILogger<UsageTrackingChatClient>? logger = null,
	StreamingUsageAggregationMode streamingMode = StreamingUsageAggregationMode.SingleReportOnly)
	: DelegatingChatClient(innerClient)
{
	private readonly ILogger<UsageTrackingChatClient> _logger = logger ?? NullLogger<UsageTrackingChatClient>.Instance;
	public override async Task<ChatResponse>
		GetResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default)
	{
		var requestId = Guid.NewGuid();
		var startedAt = DateTimeOffset.UtcNow;
		var stopwatch = Stopwatch.StartNew();
		var context = executionContext.Current;

		UsageDetails? usage = null;
		string? actualModel = null;
		string? errorType = null;

		var status = UsageExecutionStatus.Failed;

		try
		{
			var response = await base.GetResponseAsync(
				messages,
				options,
				cancellationToken);

			usage = response.Usage;
			actualModel = response.ModelId;

			status = UsageExecutionStatus.Completed;

			return response;
		}
		catch (OperationCanceledException exception)
		{
			status = UsageExecutionStatus.Cancelled;
			errorType = exception.GetType().Name;

			throw;
		}
		catch (Exception exception)
		{
			errorType = exception.GetType().Name;

			throw;
		}
		finally
		{
			stopwatch.Stop();

			RecordUsage(
				requestId,
				context,
				options?.ModelId ?? defaultModel,
				actualModel,
				usage,
				startedAt,
				stopwatch.Elapsed,
				status,
				errorType,
				false);
		}
	}

	public override async IAsyncEnumerable<ChatResponseUpdate>
		GetStreamingResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			[EnumeratorCancellation]
			CancellationToken cancellationToken = default)
	{
		var requestId = Guid.NewGuid();
		var startedAt = DateTimeOffset.UtcNow;
		var stopwatch = Stopwatch.StartNew();
		var context = executionContext.Current;
		var accumulator = new StreamingUsageAccumulator(streamingMode);

		UsageDetails? usage = null;
		string? actualModel = null;
		string? errorType = null;

		var status = UsageExecutionStatus.Incomplete;

		IAsyncEnumerator<ChatResponseUpdate>? enumerator
			= null;
		Exception? primaryException = null;

		try
		{
			try
			{
				enumerator = base
					.GetStreamingResponseAsync(
						messages,
						options,
						cancellationToken)
					.GetAsyncEnumerator(cancellationToken);
			}
			catch (OperationCanceledException exception)
			{
				primaryException = exception;

				status = UsageExecutionStatus.Cancelled;
				errorType = exception.GetType().Name;

				throw;
			}
			catch (Exception exception)
			{
				primaryException = exception;

				status = UsageExecutionStatus.Failed;
				errorType = exception.GetType().Name;

				throw;
			}

			while (true)
			{
				ChatResponseUpdate update;

				try
				{
					if (!await enumerator.MoveNextAsync())
					{
						status =
							UsageExecutionStatus.Completed;

						break;
					}

					update = enumerator.Current;

					actualModel =
						update.ModelId ?? actualModel;

					foreach (var content in update.Contents)
					{
						if (content is UsageContent
							usageContent)
						{
							var wasAmbiguous = accumulator.IsAmbiguous;
							accumulator.Add(usageContent.Details);
							usage = accumulator.Usage;

							if (!wasAmbiguous && accumulator.IsAmbiguous)
							{
								_logger.LogWarning(
									"Multiple streaming usage reports received in SingleReportOnly mode; usage is unknown. RequestId: {RequestId}",
									requestId);
							}
						}
					}
				}
				catch (OperationCanceledException exception)
				{
					primaryException = exception;

					status = UsageExecutionStatus.Cancelled;
					errorType = exception.GetType().Name;

					throw;
				}
				catch (Exception exception)
				{
					primaryException = exception;

					status = UsageExecutionStatus.Failed;
					errorType = exception.GetType().Name;

					throw;
				}

				yield return update;
			}
		}
		finally
		{
			try
			{
				if (enumerator is not null)
				{
					await enumerator.DisposeAsync();
				}
			}
			catch (Exception exception)
			{
				if (primaryException is not null)
				{
					_logger.LogError(
						"Stream disposal failed after a " +
						"primary provider exception. " +
						"RequestId: {RequestId}, " +
						"ErrorType: {ErrorType}",
						requestId,
						exception.GetType().Name);

					// Preserve the original exception.
				}
				else
				{
					status =
						exception is OperationCanceledException
							? UsageExecutionStatus.Cancelled
							: UsageExecutionStatus.Failed;

					errorType = exception.GetType().Name;

					throw;
				}
			}
			finally
			{
				stopwatch.Stop();

				RecordUsage(
					requestId,
					context,
					options?.ModelId ?? defaultModel,
					actualModel,
					usage,
					startedAt,
					stopwatch.Elapsed,
					status,
					errorType,
					true);
			}
		}
	}

	private void RecordUsage(
		Guid requestId,
		UsageExecutionContext.ContextState? context,
		string requestedModel,
		string? actualModel,
		UsageDetails? usage,
		DateTimeOffset startedAt,
		TimeSpan duration,
		UsageExecutionStatus status,
		string? errorType,
		bool isStreaming)
	{
		var record = new TokenUsageRecord(
			RequestId: requestId,
			ExecutionId: context?.ExecutionId,
			AssignmentId: context?.AssignmentId,
			AgentName: agentName,
			Provider: provider,
			RequestedModel: requestedModel,
			ActualModel: actualModel,
			InputTokens: usage?.InputTokenCount,
			OutputTokens: usage?.OutputTokenCount,
			TotalTokens: usage?.TotalTokenCount,
			CachedInputTokens:
				usage?.CachedInputTokenCount,
			StartedAt: startedAt,
			CompletedAt: DateTimeOffset.UtcNow,
			Duration: duration,
			Status: status,
			ErrorType: errorType,
			IsStreaming: isStreaming);

		try
		{
			recorder.Record(record);
		}
		catch (Exception exception)
		{
			_logger.LogError(
				"Usage recording failed. " +
				"RequestId: {RequestId}, " +
				"ExecutionId: {ExecutionId}, " +
				"Agent: {AgentName}, " +
				"ErrorType: {ErrorType}",
				record.RequestId,
				record.ExecutionId,
				record.AgentName,
				exception.GetType().Name);

			if (status is UsageExecutionStatus.Completed
				or UsageExecutionStatus.Incomplete)
			{
				throw new UsageRecordingException(
					"The AI request completed or ended, " +
					"but its usage could not be recorded.",
					exception);
			}

			// An existing provider failure or cancellation
			// must remain the primary exception.
		}
	}
}
```

### 6.11 `src\Agents.Runtime\Context\UsageExecutionContext.cs`

```csharp
using Organization.Application.Interfaces.Usage;

namespace Agents.Runtime.Context;

public sealed class UsageExecutionContext : IUsageExecutionContext
{
	private readonly AsyncLocal<ContextState?>
		_current = new();

	public ContextState? Current => _current.Value;

	public IDisposable BeginScope(
		Guid executionId,
		Guid? assignmentId = null)
	{
		var previous = _current.Value;

		_current.Value = new ContextState(
			executionId,
			assignmentId);

		return new ContextScope(
			() => _current.Value = previous);
	}

	public sealed record ContextState(
		Guid ExecutionId,
		Guid? AssignmentId);

	private sealed class ContextScope(
		Action restore) : IDisposable
	{
		private Action? _restore = restore;

		public void Dispose()
		{
			Interlocked.Exchange(
				ref _restore,
				null)?.Invoke();
		}
	}
}
```

### 6.12 `tests\AgentEvaluationTests\Financial\FinancialTestData.cs`

```csharp
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Financial;

internal static class FinancialTestData
{
	public static readonly DateTimeOffset EffectiveDate =
		new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

	public static ModelPricing CreatePricing(
		string provider = "Mock",
		string model = "test-model",
		decimal inputRate = 2.50m,
		decimal? cachedRate = 0.50m,
		decimal outputRate = 10.00m,
		DateTimeOffset? effectiveFrom = null)
	{
		return new ModelPricing(
			PricingId: Guid.NewGuid(),
			Provider: provider,
			Model: model,
			Currency: "USD",
			InputPricePerMillionTokens: inputRate,
			CachedInputPricePerMillionTokens: cachedRate,
			OutputPricePerMillionTokens: outputRate,
			EffectiveFrom: effectiveFrom ?? EffectiveDate,
			SourceReference: "Synthetic test pricing");
	}

	public static TokenUsageRecord CreateUsage(
		long? input = 1000,
		long? output = 500,
		long? total = 1500,
		long? cached = 200,
		string? actualModel = "test-model",
		string requestedModel = "test-model")
	{
		var startedAt = EffectiveDate.AddDays(1);

		return new TokenUsageRecord(
			RequestId: Guid.NewGuid(),
			ExecutionId: Guid.NewGuid(),
			AssignmentId: Guid.NewGuid(),
			AgentName: "CTO",
			Provider: "Mock",
			RequestedModel: requestedModel,
			ActualModel: actualModel,
			InputTokens: input,
			OutputTokens: output,
			TotalTokens: total,
			CachedInputTokens: cached,
			StartedAt: startedAt,
			CompletedAt: startedAt.AddSeconds(1),
			Duration: TimeSpan.FromSeconds(1),
			Status: UsageExecutionStatus.Completed,
			ErrorType: null,
			IsStreaming: false);
	}
}
```

### 6.13 `tests\AgentEvaluationTests\Infrastructure\FinancialWebApplicationFactory.cs`

```csharp
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace AgentEvaluationTests.Infrastructure;

public sealed class FinancialWebApplicationFactory
	: WebApplicationFactory<Program>
{
	public const string TestModel = "test-model";

	public const string PricingPrefix =
		"Financial:Pricing:Entries:0:";

	private readonly string _environment;

	private readonly IReadOnlyDictionary<string, string?>
		_configurationOverrides;

	private static readonly string[] AgentRoles =
	[
		"CTO",
		"SRE",
		"SoftwareEngineer",
		"QAEngineer"
	];

	public FinancialWebApplicationFactory(
		string environment = "Development",
		IReadOnlyDictionary<string, string?>?
			configurationOverrides = null)
	{
		_environment = environment;

		_configurationOverrides =
			configurationOverrides
			?? new Dictionary<string, string?>();
	}

	protected override void ConfigureWebHost(
		IWebHostBuilder builder)
	{
		var settings = SyntheticIntegrationTestHost
			.CreateSettings(TestModel, "synthetic-test-key");

		foreach (var entry in _configurationOverrides)
		{
			settings[entry.Key] = entry.Value;
		}

		// Supply the existing eagerly accessed OpenAI
		// settings through the host configuration.
		builder.UseSetting(
			"OpenAI:Model",
			settings["OpenAI:Model"]);

		builder.UseSetting(
			"OpenAI:ApiKey",
			settings["OpenAI:ApiKey"]);

		SyntheticIntegrationTestHost.Configure(
			builder,
			_environment,
			settings);

		builder.ConfigureTestServices(
			services =>
			{
				services.RemoveAll<IChatClient>();

				foreach (var role in AgentRoles)
				{
					services.RemoveAllKeyed<IChatClient>(
						role);

					services.AddKeyedSingleton<IChatClient>(
						role,
						(_, _) =>
							new Mock<IChatClient>(
								MockBehavior.Strict)
							.Object);
				}
							});
				}
			}
```

### 6.14 `tests\AgentEvaluationTests\Infrastructure\SyntheticIntegrationTestHost.cs` — shared builder and rejecting transport

```csharp
using System.ClientModel.Primitives;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticIntegrationTestHost
{
	internal const string PricingPrefix =
		"Financial:Pricing:Entries:0:";

	internal static Dictionary<string, string?> CreateSettings(
		string? model = "test-model",
		string? apiKey = "test-key")
	{
		return new Dictionary<string, string?>
		{
			["OpenAI:Model"] = model,
			["OpenAI:ApiKey"] = apiKey,
			[PricingPrefix + "PricingId"] =
				"d10ab7f2-1c94-48ec-b48b-5cbcd595f879",
			[PricingPrefix + "Provider"] = "OpenAI",
			[PricingPrefix + "Model"] = model,
			[PricingPrefix + "Currency"] = "USD",
			[PricingPrefix + "InputPricePerMillionTokens"] = "2.50",
			[PricingPrefix + "CachedInputPricePerMillionTokens"] = "0.50",
			[PricingPrefix + "OutputPricePerMillionTokens"] = "10.00",
			[PricingPrefix + "EffectiveFrom"] = "2026-01-01T00:00:00Z",
			[PricingPrefix + "VerifiedAt"] = "2026-01-01T00:00:00Z",
			[PricingPrefix + "BillingProfile"] = "StandardTextTokens",
			[PricingPrefix + "SourceReference"] =
				"https://example.invalid/test-pricing"
		};
	}

	internal static void Configure(
		IWebHostBuilder builder,
		string environment,
		IReadOnlyDictionary<string, string?> settings)
	{
		builder.UseEnvironment(environment);
		builder.ConfigureAppConfiguration((_, configuration) =>
		{
			configuration.Sources.Clear();
			configuration.AddInMemoryCollection(settings);
		});

		builder.ConfigureTestServices(services =>
		{
			services.RemoveAll<OpenAIClientOptions>();
			services.AddSingleton<ExternalProviderRequestGuard>();
			services.AddSingleton<OpenAIClientOptions>(sp =>
				new OpenAIClientOptions
				{
					Transport = new HttpClientPipelineTransport(
						new HttpClient(
							sp.GetRequiredService<ExternalProviderRequestGuard>(),
							disposeHandler: false))
				});
		});
	}
}

internal sealed class ExternalProviderRequestGuard : HttpMessageHandler
{
	private int _requestCount;

	internal int RequestCount => Volatile.Read(ref _requestCount);

	protected override HttpResponseMessage Send(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		throw BlockRequest();
	}

	protected override Task<HttpResponseMessage> SendAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		throw BlockRequest();
	}

	private ExternalProviderRequestBlockedException BlockRequest()
	{
		Interlocked.Increment(ref _requestCount);
		return new ExternalProviderRequestBlockedException();
	}
}

internal sealed class ExternalProviderRequestBlockedException()
	: HttpRequestException(
		"Outbound provider HTTP requests are disabled in integration tests.");
```

### 6.15 `src\Agents.WebAPI\Agents\ExecutiveAgentExtensions.cs`

```csharp
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using Organization.Contracts.Tools;

namespace Agents.WebAPI.Agents;

public static class ExecutiveAgentExtensions
{
	public static WebApplicationBuilder AddExecutiveAgents(
		this WebApplicationBuilder builder)
	{
		builder.AddAIAgent("CTO", (sp, key) => new ChatClientAgent(
			sp.GetRequiredKeyedService<IChatClient>(key),
			new ChatClientAgentOptions
			{
				Name = key,

				ChatOptions = new ChatOptions
				{
					Instructions = """
					You are the Chief Technology Officer
					of an AI software development organization.

					Use the available tools to retrieve
					organizational information before
					making organizational recommendations.

					Do not invent organizational information.

					When reviewing an incident investigation workflow:

					- Review the original incident evidence, SRE findings, Software Engineer remediation proposal and QA assessment.
					- Distinguish confirmed facts from assumptions and hypotheses.
					- Evaluate technical, operational and security risks.
					- Identify missing evidence and release blockers.
					- Determine whether additional investigation is required.
					- Recommend whether the proposed remediation should proceed to implementation.
					- Identify actions requiring human approval.
					- Preserve the original incident identifier.
					- Produce a consolidated executive incident assessment.

					Do not claim that code changes, tests, deployments or other actions have occurred unless supported by evidence.

					Do not authorize or execute production deployments.

					Your recommendations are advisory and remain subject to organizational policies and human approval.
					""",
					Tools = [
						AIFunctionFactory.Create(OrganizationTools.GetOrganizationInformation),
				AIFunctionFactory.Create(OrganizationTools.GetEmployeeInformation)
					]
				}
			}
		));

		return builder;
	}
}
```

### 6.16 `src\Agents.WebAPI\Agents\IncidentWorkflowAgents.cs`

```csharp
using Agents.WebAPI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;

public static class IncidentWorkflowAgents
{
	public static WebApplicationBuilder AddIncidentWorkflowAgents(
		this WebApplicationBuilder builder)
	{
		builder.AddAIAgent(AgentRoles.SRE.Name, (sp, name) =>
		{
			var chatClient = sp.GetRequiredKeyedService<IChatClient>(
				name);

			return new ChatClientAgent(
				chatClient,
				name: name,
				instructions: AgentRoles.SRE.Insructions);
		});

		builder.AddAIAgent(AgentRoles.QAEngineer.Name, (sp, name) =>
		{
			var chatClient = sp.GetRequiredKeyedService<IChatClient>(
				name);

			return new ChatClientAgent(
				chatClient,
				name: name,
				instructions: AgentRoles.QAEngineer.Insructions);
		});

		builder.AddAIAgent(AgentRoles.SoftwareEngineer.Name, (sp, name) =>
		{
			var chatClient = sp.GetRequiredKeyedService<IChatClient>(
				name);

			return new ChatClientAgent(
				chatClient,
				name: name,
				instructions: AgentRoles.SoftwareEngineer.Insructions);
		});

		return builder;
	}
}
```

### 6.17 `src\Agents.WebAPI\Workflows\IncidentInvestigationWorkflow.cs`

```csharp
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Workflows;

public static class IncidentInvestigationWorkflow
{
	public static WebApplicationBuilder
		AddIncidentInvestigationWorkflow(
			this WebApplicationBuilder builder)
	{
		builder.AddWorkflow(
			"incident-investigation",
			(sp, key) =>
				AgentWorkflowBuilder.BuildSequential(
					workflowName: key,
					agents:
					[
						sp.GetRequiredKeyedService<AIAgent>(
							"SRE"),

						sp.GetRequiredKeyedService<AIAgent>(
							"SoftwareEngineer"),

						sp.GetRequiredKeyedService<AIAgent>(
							"QAEngineer"),

						sp.GetRequiredKeyedService<AIAgent>(
							"CTO")
					]
				)
		).AddAsAIAgent("incident-investigation-agent");

		return builder;
	}
}
```

### 6.18 `src\Agents.WebAPI\appsettings.json` — financial pricing configuration

```json
{
  "Logging": {
	"LogLevel": {
	  "Default": "Information",
	  "Microsoft.AspNetCore": "Warning"
	}
  },
  "AllowedHosts": "*",
  "Financial": {
	"Pricing": {
	  "Entries": [
		{
		  "PricingId": "8e94d694-4937-4b98-b743-b3a75d41d85e",
		  "Provider": "OpenAI",
		  "Model": "gpt-4o-mini",
		  "Currency": "USD",
		  "InputPricePerMillionTokens": 0.25,
		  "CachedInputPricePerMillionTokens": 0.125,
		  "OutputPricePerMillionTokens": 1.00,
		  "EffectiveFrom": "2026-12-05T00:00:00Z",
		  "VerifiedAt": "2026-12-05T00:00:00Z",
		  "BillingProfile": "StandardTextTokens",
		  "SourceReference": "https://developers.openai.com/api/docs/pricing"
		}
	  ]
	}
  }
}
```

The OpenAI runtime model and API key are not specified in this checked-in JSON. `Program.cs` requires runtime `OpenAI:Model` and `OpenAI:ApiKey`; README says the application uses `gpt-4o-mini`, but an external deployment override is not provable from repository files. No credentials were exposed.

## 7. Available deterministic synthetic-response transport APIs

Evidence: installed `OpenAI.dll` 2.14.0 and `System.ClientModel.dll` 1.16.0 reflection metadata/XML docs; application use in `tests\AgentEvaluationTests\Infrastructure\SyntheticIntegrationTestHost.cs`.

`OpenAIClientOptions` derives from `ClientPipelineOptions`. The installed property is:

```csharp
System.ClientModel.Primitives.PipelineTransport Transport { get; set; }
```

Relevant transport signatures:

```csharp
public abstract class PipelineTransport : PipelinePolicy
{
	protected abstract PipelineMessage CreateMessageCore();
	protected abstract void ProcessCore(PipelineMessage message);
	protected abstract ValueTask ProcessCoreAsync(PipelineMessage message);
}

public HttpClientPipelineTransport(HttpClient client);
```

`ClientPipelineOptions` also exposes `PipelinePolicy RetryPolicy`, `PipelinePolicy MessageLoggingPolicy`, nullable `TimeSpan NetworkTimeout`, `Clone()`, `Freeze()`, and `AddPolicy(PipelinePolicy, PipelinePosition)`.

`PipelineMessage` exposes `PipelineRequest Request`, `PipelineResponse Response`, `ExtractResponse()`, and `SetProperty`/`TryGetProperty`. `PipelineRequest` exposes mutable `Method`, `Uri`, and `BinaryContent Content`, plus headers. `PipelineResponse` is abstract and has `Content`, `ContentStream`, `Headers`, `Status`, `ReasonPhrase`, `IsError`; derived implementations must provide:

```csharp
BinaryData BufferContent(CancellationToken cancellationToken);
ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken);
void Dispose();
```

Implementation route supported by installed abstractions: inject `OpenAIClientOptions.Transport = new HttpClientPipelineTransport(new HttpClient(handler))` with a custom local `HttpMessageHandler`. Its `SendAsync` can capture/read the HTTP request JSON and return a synthetic JSON `HttpResponseMessage` for ordinary completion. For streaming, the same handler can return an SSE (`text/event-stream`) body containing synthetic `data:` events and a terminating event, without contacting the network. The raw captured body allows assertions about outgoing `service_tier`; parsed response `service_tier` is available on retained native `ChatCompletion` / `StreamingChatCompletionUpdate` objects. These techniques are capabilities derived from installed APIs, **not an implementation or completed test** in this repository.

The existing guard throws from its handler; it does not exercise synthetic JSON/SSE responses, request serialization, service-tier request fields, or response metadata. A synthetic transport test remains to be authored during FIN-CATALOG-002 implementation work.

## 8. Test inventory reconciliation (170 executed)

Evidence: the compatibility inspection's default Microsoft.Testing.Platform run reported the following for `tests\AgentEvaluationTests\bin\Debug\net10.0\AgentEvaluationTests.dll`:

```text
passed [+170/x0/?0] (925ms)
Test run summary: Passed!
  total: 170
  failed: 0
  succeeded: 170
  skipped: 0
  duration: 1s 096ms
```

A separate persisted FIN-CATALOG-001 full-run record in `docs\evaluations\model-pricing\evaluation-results.json` also records 170 passed, 0 failed, 0 skipped, with 1.598 seconds duration. These are separate executions, so the recorded run durations differ. The evaluation record also documents the full solution build as passed with zero warnings and zero errors. This compatibility inspection did not rerun build/tests for its documentation-only change.

Inventory reconciliation:

- Expected category inventory: 169.
- MTP discovery listing: 162 entries.
- Execution: 170; passed 170, failed 0, skipped 0.
- `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` is a `[Theory]` using `[MemberData(nameof(InvalidPlans))]`. The discovery listing treats the theory as one entry, while `InvalidPlans()` yields nine rows; execution expands the entry to nine cases. This accounts for the eight-case difference between discovery and execution (`162 - 1 + 9 = 170`).
- The expected-to-executed difference is one (`170 - 169`). `ApplicationCompositionTests.FIN_CFG_009_ProductionCatalogLoadsConfiguredPricing` is a plausible extra because it verifies the newly added production-catalog-absence regression. However, the expected inventory does not include a per-test manifest proving whether that case was counted in its five composition cases or in the 115-test baseline. The persisted evaluation record explicitly leaves one case unreconciled; therefore this test's attribution is a candidate, not a confirmed reconciliation.

The 162-to-170 discovery/execution difference is explained by data-row expansion. The separate one-case difference between the expected and executed inventories remains unresolved without the original expected test manifest or a comparable pre-addition inventory.

## 9. Confirmed capabilities, unsupported capabilities, unresolved questions, and limits

### Confirmed

- Exact installed service-tier request/response properties and experimental diagnostics are available in OpenAI 2.14.0.
- The OpenAI adapter accepts a native `ChatCompletionOptions` via `RawRepresentationFactory` and preserves native non-streaming response and streaming update objects as raw representations.
- Agent configured/run `ChatOptions` cloning and forwarding can preserve the raw-options hook through normal, streaming, structured-output override, and automatic function invocation paths; the application uses four independent agents in a sequential workflow.
- Production client construction in `Program.cs` passes the DI-resolved `OpenAIClientOptions` to the OpenAI `ChatClient` constructor. Repository search found no other active production `new ChatClient` or OpenAI client construction; other source hits are commented or test-only. `Microsoft.Agents.AI.OpenAI` is installed but no distinct active provider construction through that package was found.
- Three test-host setups use `SyntheticIntegrationTestHost`: `FinancialWebApplicationFactory`, `ApplicationCompositionTests.CreateFactory`, and `WorkflowHttpIntegrationTests.CreateFactory`. Its configuration setup clears inherited configuration sources then adds only the supplied in-memory synthetic settings. The composition test `FIN_CFG_009` confirms the production `gpt-4o-mini` pricing record is absent from the synthetic catalog.
- The provider transport guard throws before external HTTP transmission for clients built with the injected OpenAI options. TestServer HTTP integration remains in-process and independent of that OpenAI outbound handler. The recorded full run reports no external request sent and zero expenditure.

### Unsupported / not established

- No installed OpenAI SDK static named `Standard` or `Fast` service-tier value. The SDK's named `Default` value alone does not establish a provider pricing tier.
- `ChatOptions.AdditionalProperties` is not a service-tier translation mechanism in this adapter. Service-tier request metadata is not exposed through response `AdditionalProperties` by the inspected adapter; typed tier is available on native raw objects, with optional Activity tags.
- No application-level explicit provider tier is selected, persisted in financial pricing, or recorded alongside usage. `BillingProfile = "StandardTextTokens"` is not a provider processing-tier field.
- Existing provider guard is not a process-wide network sandbox: it applies only to SDK clients configured with the injected transport. Unrelated or future direct HTTP clients, alternate SDK constructors without options, and processes outside this test host are not controlled by it.
- No synthetic-response transport has been implemented or verified. The API surface permits one; response schema/SSE behavior must be validated locally with zero network access before relying on it.
- The extra executed case against the 169 expected inventory remains unreconciled. `FIN_CFG_009` may be the addition, but no original case-level inventory establishes that conclusively.

### Unresolved questions / inspection limitations

- Runtime/deployment `OpenAI:Model` and secret source were not inspected; only the checked-in pricing model and README default are known. No secret values were read or exposed.
- The exact mapping between provider processing tiers and SDK values (`Default`, `Flex`, `Scale`, etc.), their model/account eligibility, and response-tier reporting must be confirmed from current authoritative provider documentation and deployment policy before selecting one. No assumptions are made here.
- Installed SDK reflection/source confirms raw patch API shapes, but this inspection did not execute serialization experiments for unknown-field patching or synthetic HTTP/SSE response deserialization.
- This is a read-only compatibility handoff, not a behavior test of tier acceptance or billing. It did not start a listener, make provider requests, alter pricing/configuration, change source/tests/dependencies, or implement FIN-CATALOG-002. External API expenditure remains $0.00.
