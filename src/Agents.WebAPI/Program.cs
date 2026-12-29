using Microsoft.Extensions.AI;
using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;


using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Agents;
using Agents.WebAPI.Configuration;
using Agents.WebAPI.Extensions;
using Agents.WebAPI.Security;

using AI.OpenAI;
using AI.OpenAI.Financial;
using AI.OpenAI.Middleware;
using AI.OpenAI.Transport;

using Organization.Application.Interfaces.Employees;
using Organization.Application.Services.Employees;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Domain.Employees;
using Organization.Infrastructure.Employees;
using Organization.Infrastructure.Financial;
using Organization.Infrastructure.Usage;
using Organization.Application.Interfaces.Security;
using Organization.Contracts.Security;
using Organization.Application.Services.Security;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Services.Delegation;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Infrastructure.Runtime;
using Organization.Application.Security;
using Organization.Infrastructure.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Services.Assessment;
using Organization.Domain.WorkItems;

var builder = WebApplication.CreateBuilder(args);

var selectedProvider = builder.Configuration["Inference:Provider"] ?? "OpenAI";

var useOllama = selectedProvider switch
{
    "OpenAI" => false,
    "Ollama" => true,
    _ => throw new InvalidOperationException(
        "Unsupported inference provider.")
};

if (useOllama &&
    (!builder.Environment.IsDevelopment() ||
     !builder.Configuration.GetValue<bool>(
         "Inference:EnableLocalInference")))
{
    throw new InvalidOperationException(
        "Local inference is not authorized.");
}

builder.Services
    .AddAuthentication(
        LocalOperatorAuthenticationHandler.SchemeName)
    .AddScheme<
        AuthenticationSchemeOptions,
        LocalOperatorAuthenticationHandler>(
            LocalOperatorAuthenticationHandler.SchemeName,
            _ => { });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(
        LocalOperatorAuthenticationHandler.PolicyName,
        policy =>
        {
            policy.AddAuthenticationSchemes(
                LocalOperatorAuthenticationHandler.SchemeName);

            policy.RequireAuthenticatedUser();

            policy.RequireClaim(
                ClaimTypes.NameIdentifier,
                LocalOperatorAuthenticationHandler.OperatorSubject);
        });
});



string[] agentNames = Enum.GetNames<EmployeeRole>();

builder.Services.AddSingleton<IEmployeeDirectoryStore>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();

    var path = configuration["Organization:EmployeeManifestPath"];

    if (string.IsNullOrWhiteSpace(path))
    {
        throw new InvalidOperationException("No trusted employee manifest configured");
    }


    return new JsonEmployeeDirectoryStore(path);
});

builder.Services.AddSingleton<EmployeeDirectory>(sp =>
    sp.GetRequiredService<IEmployeeDirectoryStore>().Load());

if (!useOllama)
{
    builder.Services.AddSingleton<OpenAIRuntimeSettings>(
        sp => OpenAIRuntimeSettings.Load(
            sp.GetRequiredService<IConfiguration>()));
    builder.Services.AddSingleton<ProviderRequestPolicy>(sp =>
        ProviderRequestPolicyConfiguration.Load(
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<OpenAIRuntimeSettings>()));
    builder.Services.AddSingleton<
        IProviderRequestPolicyEvaluator,
        ProviderRequestPolicyEvaluator>();

    builder.Services.AddSingleton<InputTokenEstimationPolicy>(sp =>
        InputTokenEstimationPolicyConfiguration.Load(
            sp.GetRequiredService<IConfiguration>()));

    builder.Services.AddSingleton<
        IInputTokenBoundCalculator,
        OpenAIInputTokenBoundCalculator>();

    builder.Services.AddSingleton<
        InputTokenBoundPolicyEvaluator>();


    builder.Services.AddOpenAIProviderClients(
        agentNames,
        sp =>
        {
            var settings = sp.GetRequiredService<OpenAIRuntimeSettings>();
            return new OpenAIProviderSettings(settings.Model, settings.ApiKey);
        });

    foreach (var agentName in agentNames)
    {
        builder.Services.AddKeyedSingleton<IChatClient>(
            agentName,
            (sp, key) =>
            {
                var settings = sp.GetRequiredService<OpenAIRuntimeSettings>();
                var policies = sp.GetRequiredService<ImmutableBudgetPolicyCollection>();
                var registeredAgentKey = (string)key!;

                var directory = sp.GetRequiredService<EmployeeDirectory>();

                var employee = EmployeeIdentityBinding.ResolveActive(directory,
                                policies.IdentityMapping,
                                registeredAgentKey);

                if (!policies.IdentityMapping.AgentToEmployee.ContainsKey(registeredAgentKey) ||
                    !policies.IdentityMapping.TryResolveEmployeeId(registeredAgentKey, out var employeeId))
                    throw new InvalidOperationException($"No trusted employee mapping exists for agent '{registeredAgentKey}'.");

                if (!StringComparer.Ordinal.Equals(employee.Id, employeeId))
                {
                    throw new InvalidOperationException("Employee identity mismatch");
                }

                var providerClient = sp.GetRequiredKeyedService<
                    OpenAIProcessingTierChatClient>(key);

                return new UsageTrackingChatClient(
                    providerClient,
                    sp.GetRequiredService<IUsageRecorder>(),
                    sp.GetRequiredService<IUsageExecutionContext>(),
                    (string)key!,
                    "OpenAI",
                    settings.Model,
                    sp.GetRequiredService<
                        ILogger<UsageTrackingChatClient>>(),
                    requestedProcessingTier: settings.ProcessingTier,
                    authorizationContext:
                        sp.GetRequiredService<
                            IProviderRequestAuthorizationContext>(),
                    outputTokenLimitPolicy:
                        sp.GetRequiredService<OutputTokenLimitPolicy>(),
                    timeProvider:
                        sp.GetRequiredService<TimeProvider>(),
                    requestPolicy:
                        sp.GetRequiredService<ProviderRequestPolicy>(),
                    policyEvaluator:
                        sp.GetRequiredService<IProviderRequestPolicyEvaluator>(),
                    actualCostCalculator:
                        sp.GetRequiredService<IActualUsageCostCalculator>(),
                    financialRecorder:
                        sp.GetRequiredService<IFinancialUsageRecorder>(),
                    pricingRegion: "Global",
                    currency: "USD",
                    organizationIdentity: policies.TrustedOrganizationId,
                    employeeIdentity: employee.Id,
                    budgetSettlementService: sp.GetRequiredService<ITrustedBudgetSettlementService>(),
                    employeeExecutionContext: sp.GetRequiredKeyedService<IEmployeeExecutionContext>(registeredAgentKey));
            });

        builder.Services.AddKeyedSingleton<
        IEmployeeExecutionContext>(
            agentName,
            (sp, key) =>
            {
                var policies = sp.GetRequiredService<
                    ImmutableBudgetPolicyCollection>();

                return new EmployeeExecutionContext(
                    sp.GetRequiredService<EmployeeDirectory>(),
                    policies.IdentityMapping,
                    sp.GetRequiredService<IUsageExecutionContext>(),
                    (string)key!);
            });
    }
}
else
{
    builder.Services.AddOllamaProvider(agentNames);
}


builder.Services.AddSingleton<CtoToolAuthorization>();

builder.Services.AddSingleton<InMemoryToolAuditJournal>();
builder.Services.AddSingleton<IToolAuditJournal>(sp =>
    sp.GetRequiredService<InMemoryToolAuditJournal>());
builder.Services.AddSingleton<IToolAuditEvidenceReader>(sp =>
    sp.GetRequiredService<InMemoryToolAuditJournal>());

builder.Services.AddSingleton(new ApprovedPilotResources(Scope: null));

builder.Services.AddWebsiteMonitoring(approval: null);

builder.Services.AddSingleton<IncidentTriageService>();

builder.Services.AddSingleton<ResourceAuthorization>();

builder.Services.AddSingleton<WorkspaceExecutionAuthorization>();

builder.Services.AddSingleton<EngineeringWorkspaceService>(
    sp => new EngineeringWorkspaceService(
        sp.GetRequiredKeyedService<IEmployeeExecutionContext>(
            "SoftwareEngineer"),

        sp.GetRequiredService<ResourceAuthorization>(),

        sp.GetRequiredService<EmployeeDirectory>(),

        sp.GetRequiredService<ApprovedPilotResources>(),

        sp.GetRequiredService<IToolAuditJournal>(),

        sp.GetRequiredService<TimeProvider>(),

        LocalOperatorAuthenticationHandler.OperatorSubject,

        sp.GetService<ApprovedEngineeringFile>()));

builder.Services.AddSingleton<IndependentQaService>(
    sp => new IndependentQaService(
        sp.GetRequiredKeyedService<
            IEmployeeExecutionContext>("QAEngineer"),

        sp.GetRequiredService<
            IExecutionLifecycleStore>(),

        sp.GetRequiredService<EmployeeDirectory>(),

        sp.GetRequiredService<ApprovedPilotResources>(),

        sp.GetRequiredService<ResourceAuthorization>(),

        sp.GetRequiredService<
            WorkspaceExecutionAuthorization>(),

        sp.GetRequiredService<
            EngineeringWorkspaceService>(),

        sp.GetRequiredService<IToolAuditJournal>(),

        sp.GetRequiredService<TimeProvider>(),

        LocalOperatorAuthenticationHandler.OperatorSubject,

        sp.GetService<ApprovedEngineeringFile>(),

        sp.GetService<ICandidateValidationTerminal>()));

foreach (var agentName in agentNames)
{
    builder.Services.AddKeyedSingleton<ResourceReadGateway>(
        agentName,
        (sp, key) =>
        {
            var context = sp.GetRequiredKeyedService<
                IEmployeeExecutionContext>(key);

            var authorization =
                sp.GetRequiredService<ResourceAuthorization>();

            var approvedResources =
                sp.GetRequiredService<ApprovedPilotResources>();

            var timeProvider =
                sp.GetRequiredService<TimeProvider>();

            var reader =
                key is string role &&
                role == "SRE" &&
                approvedResources.Scope is not null
                    ? sp.GetService<IWebsiteDiagnosticEvidenceReader>()
                    : null;

            IResourceReadTerminal? terminal =
                reader is null
                    ? null
                    : new ScopedWebsiteDiagnosticsTerminal(
                        context,
                        authorization,
                        approvedResources,
                        reader,
                        timeProvider,
                        sp.GetRequiredService<IncidentPilotCoordinator>());

            return new ResourceReadGateway(
                context,
                authorization,
                sp.GetRequiredService<IToolAuditJournal>(),
                timeProvider,
                LocalOperatorAuthenticationHandler.OperatorSubject,
                terminal);
        });
}

foreach (var agentName in agentNames)
{
    builder.Services.AddKeyedSingleton<
        WorkspaceExecutionGateway>(
        agentName,
        (sp, key) => new WorkspaceExecutionGateway(
            sp.GetRequiredKeyedService<
                IEmployeeExecutionContext>(key),

            sp.GetRequiredService<
                WorkspaceExecutionAuthorization>(),

            sp.GetRequiredService<IToolAuditJournal>(),

            sp.GetRequiredService<TimeProvider>(),

            LocalOperatorAuthenticationHandler
                .OperatorSubject));
}


builder.AddExecutiveAgents()
       .AddIncidentWorkflowAgents()
       .AddIncidentInvestigationWorkflow();

builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<IDelegationService>(sp =>
    new AuthenticatedDelegationService(
        ActivatorUtilities.CreateInstance<DelegationService>(sp),
        sp.GetRequiredService<IHttpContextAccessor>()));

// Register services for OpenAI responses and conversations (also required for DevUI)
//builder.Services.AddOpenAIResponses();
//builder.Services.AddOpenAIConversations();

builder.Services.AddSingleton<InMemoryUsageRecorder>();
builder.Services.AddSingleton<IUsageRecorder>(sp =>
    sp.GetRequiredService<InMemoryUsageRecorder>());
builder.Services.AddSingleton<IFinancialUsageRecorder>(sp =>
    sp.GetRequiredService<InMemoryUsageRecorder>());

builder.Services.AddSingleton<
    UsageExecutionContext>();
builder.Services.AddSingleton<IUsageExecutionContext>(
    sp => sp.GetRequiredService<UsageExecutionContext>());

if (!useOllama)
{
    builder.Services.AddSingleton<IApprovedPricingScheduleValidator, ApprovedPricingScheduleValidator>();

    builder.Services.AddSingleton<IModelPricingCatalog>(sp =>
    {
        var configuration =
            sp.GetRequiredService<IConfiguration>();
        var settings = sp.GetRequiredService<OpenAIRuntimeSettings>();
        var snapshots = ModelPricingConfiguration.LoadSnapshots(configuration);
        var catalog = new InMemoryModelPricingCatalog(
            ModelPricingConfiguration.Load(configuration),
            snapshots);

        if (catalog.Find(
                "OpenAI",
                settings.Model,
                settings.ProcessingTier,
                DateTimeOffset.UtcNow) is null)
        {
            throw new InvalidOperationException(
                $"No effective pricing definition exists " +
                $"for the configured OpenAI model '{settings.Model}' " +
                $"and processing tier '{settings.ProcessingTier}'.");
        }

        var now = DateTimeOffset.UtcNow;
        var active = snapshots.Where(snapshot =>
            snapshot.Provider == "OpenAI" &&
            snapshot.Model == settings.Model &&
            snapshot.ProcessingTier == settings.ProcessingTier &&
            snapshot.Region == "Global" &&
            snapshot.Currency == "USD" &&
            snapshot.EffectiveFrom <= now &&
            (snapshot.EffectiveUntil is null || now < snapshot.EffectiveUntil))
            .ToArray();
        if (active.Length == 0 || active.Any(snapshot =>
            snapshot.Authorization != PricingAuthorization.ExecutionApproved ||
            snapshot.RegionEligibility != PricingRegionEligibility.Supported ||
            snapshot.CachedInputPricePerMillionTokens is null ||
            snapshot.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).Status != CacheWritePriceStatus.Found))
        {
            throw new InvalidOperationException(
                "No complete execution-eligible pricing schedule exists for the configured model and tier.");
        }

        sp.GetRequiredService<IApprovedPricingScheduleValidator>().Validate(active);

        return catalog;
    });

    builder.Services.AddSingleton<
        IUsageCostCalculator,
        UsageCostCalculator>();
    builder.Services.AddSingleton<
        IEstimatedUsageCostCalculator,
        EstimatedUsageCostCalculator>();
    builder.Services.AddSingleton<
        IActualUsageCostCalculator,
        ActualUsageCostCalculator>();

    builder.Services.AddSingleton<
        IUsageCostAggregator,
        UsageCostAggregator>();

    builder.Services.AddSingleton<
        IRequestCostBoundCalculator,
        RequestCostBoundCalculator>();
    builder.Services.AddSingleton<IRequestCostBoundPolicyResolver>(sp =>
        new RequestCostBoundPolicyResolver(
            sp.GetServices<TrustedRequestCostBoundPolicy>(),
            sp.GetRequiredService<TimeProvider>()));
    builder.Services.AddSingleton<ImmutableBudgetPolicyCollection>(_ =>
        throw new InvalidOperationException(
            "No explicitly approved organization budget policy and identity mapping are configured."));
    builder.Services.AddSingleton<IBudgetReservationStore, InMemoryBudgetReservationStore>();
    builder.Services.AddSingleton<IBudgetReservationService, BudgetReservationService>();
    builder.Services.AddSingleton<ITrustedBudgetSettlementService, TrustedBudgetSettlementService>();

    builder.Services.AddSingleton<OutputTokenLimitPolicy>(sp =>
    {
        var policy =
            sp.GetRequiredService<ProviderRequestPolicy>();

        return new OutputTokenLimitPolicy(
            policy.MaximumOutputTokens);
    });
}

builder.Services.AddSingleton<TimeProvider>(
    TimeProvider.System);

if (!useOllama)
{
    builder.Services.AddSingleton<ProviderRequestAuthorizationContext>();
    builder.Services.AddSingleton<IProviderRequestAuthorizationContext>(sp =>
        sp.GetRequiredService<ProviderRequestAuthorizationContext>());
    builder.Services.AddSingleton<IBudgetProviderRequestAuthorizationContext>(sp =>
        sp.GetRequiredService<ProviderRequestAuthorizationContext>());
}

builder.Services.AddSingleton<WorkAssessmentService>(
    sp =>
    {
        var qa =
            sp.GetRequiredService<IndependentQaService>();

        IIndependentQaEvidenceReader? evidenceReader =
                qa.IsConfigured
                ? qa
                : sp.GetService<IIndependentQaEvidenceReader>();

        return new WorkAssessmentService(
            sp.GetRequiredService<EmployeeDirectory>(),

            sp.GetRequiredService<
                IExecutionLifecycleStore>(),

            sp.GetRequiredService<
                ApprovedPilotResources>(),

            sp.GetRequiredService<
                IToolAuditEvidenceReader>(),

            LocalOperatorAuthenticationHandler.OperatorSubject,

            evidenceReader);
    });

builder.Services.AddSingleton<IncidentPilotCoordinator>(
    sp => new IncidentPilotCoordinator(
        sp.GetRequiredService<ApprovedPilotResources>(),

        sp.GetRequiredService<IncidentTriageService>(),

        sp.GetRequiredService<IExecutionLifecycleStore>(),

        sp.GetRequiredService<EngineeringWorkspaceService>(),

        sp.GetRequiredService<IndependentQaService>(),

        sp.GetRequiredService<WorkAssessmentService>(),

        sp.GetRequiredService<IToolAuditEvidenceReader>(),

        sp.GetRequiredService<TimeProvider>(),

        LocalOperatorAuthenticationHandler.OperatorSubject,

        sp.GetService<IWebsiteDiagnosticEvidenceReader>(),

        qaConfigurationPresent:
            sp.GetService<ApprovedEngineeringFile>()
                is not null ||
            sp.GetService<ICandidateValidationTerminal>()
                is not null));

builder.Services.AddSingleton<IExecutionLifecycleStore, InMemoryExecutionLifecycleStore>();

builder.Services.AddSingleton<ExecutionAuditReader>();

builder.Services.AddSingleton<SecurityAuditReportReader>();

builder.Services.AddSingleton<ExecutionLifecycleRunner>();

var app = builder.Build();

var employeeDirectory = app.Services.GetRequiredService<EmployeeDirectory>();

if (!useOllama)
{
    _ = app.Services.GetRequiredService<OpenAIRuntimeSettings>();

    _ = app.Services.GetRequiredService<ProviderRequestPolicy>();

    _ = app.Services.GetRequiredService<IProviderRequestPolicyEvaluator>();

    _ = app.Services.GetRequiredService<InputTokenEstimationPolicy>();

    _ = app.Services.GetRequiredService<IInputTokenBoundCalculator>();

    _ = app.Services.GetRequiredService<OutputTokenLimitPolicy>();

    _ = app.Services.GetRequiredService<IModelPricingCatalog>();

    _ = app.Services.GetRequiredService<InputTokenBoundPolicyEvaluator>();

    var budgetPolicies = app.Services.GetRequiredService<ImmutableBudgetPolicyCollection>();

    EmployeeIdentityBinding.Validate(employeeDirectory, budgetPolicies.IdentityMapping);

    var monetaryPolicyResolver = app.Services.GetRequiredService<IRequestCostBoundPolicyResolver>();
    var openAISettings = app.Services.GetRequiredService<OpenAIRuntimeSettings>();
    _ = monetaryPolicyResolver.Resolve(new RequestCostBoundPolicyQuery(
        "OpenAI",
        openAISettings.Model,
        openAISettings.ProcessingTier,
        "USD"));
    _ = app.Services.GetRequiredService<IBudgetReservationService>();
    _ = app.Services.GetRequiredService<ITrustedBudgetSettlementService>();
    _ = app.Services.GetRequiredService<OpenAITransportFactory>();
}

app.UseHttpsRedirection();

app.UseAuthentication();

app.UseAuthorization();

// Map endpoints for OpenAI responses and conversations (also required for DevUI)
//app.MapOpenAIResponses();
//app.MapOpenAIConversations();


if (builder.Environment.IsDevelopment())
{
    app.MapDevelopmentEndpoints(useOllama);
}

app.Run();



public partial class Program;