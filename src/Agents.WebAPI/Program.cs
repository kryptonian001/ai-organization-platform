using Microsoft.Agents.AI;
using Microsoft.Agents.AI.DevUI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Workflows;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using Organization.Application.Services;
using Organization.Application.Services.Delegation;
using Organization.Contracts.Models;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Tools;
using System.ClientModel;
using System.ComponentModel;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// You will need to set the API key to your own value
// You can do this using Visual Studio's "Manage User Secrets" UI, or on the command line:
//   cd this-project-directory
//   dotnet user-secrets set "OpenAI:ApiKey" "your-openai-api-key-here"
var chatClient = new ChatClient(
        builder.Configuration["OpenAI:Model"],
        new ApiKeyCredential(builder.Configuration["OpenAI:ApiKey"] ?? throw new InvalidOperationException("Missing configuration: OpenAI:ApiKey")))
    .AsIChatClient();

builder.Services.AddChatClient(chatClient);


builder.AddAIAgent("CTO", (sp, key) => new ChatClientAgent(
    sp.GetRequiredService<IChatClient>(),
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

builder.AddIncidentWorkflowAgents()
       .AddIncidentInvestigationWorkflow();

builder.Services.AddScoped<
    IDelegationService,
    DelegationService>();

// Register services for OpenAI responses and conversations (also required for DevUI)
builder.Services.AddOpenAIResponses();
builder.Services.AddOpenAIConversations();

if (builder.Environment.IsDevelopment())
{
    // Register services for DevUI
    builder.Services.AddDevUI();
}

var app = builder.Build();
app.UseHttpsRedirection();

// Map endpoints for OpenAI responses and conversations (also required for DevUI)
app.MapOpenAIResponses();
app.MapOpenAIConversations();



if (builder.Environment.IsDevelopment())
{
    app.MapPost("/test/cto/delegate", async (
    DelegationRequest request,
    IDelegationService delegationService,
    CancellationToken cancellationToken) =>
    {
        try
        {
            var result = await delegationService.ExecuteAsync(
                request,
                cancellationToken);

            return Results.Ok(result);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new
            {
                Error = "Invalid delegation request."
            });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(
                title: "Delegation execution rejected or failed.",
                detail: ex.Message,
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    });

    app.MapPost("/test/workflows/incident", async (
    [FromKeyedServices("incident-investigation-agent")]
        AIAgent workflowAgent,
    IncidentTestRequest request,
    CancellationToken cancellationToken) =>
    {
        var startedAt = DateTimeOffset.UtcNow;

        var response = await workflowAgent.RunAsync(
            request.IncidentDetails,
            cancellationToken: cancellationToken);

        var completedAt = DateTimeOffset.UtcNow;

        return Results.Ok(new
        {
            Workflow = "incident-investigation",
            StartedAt = startedAt,
            CompletedAt = completedAt,
            DurationMilliseconds =
                (completedAt - startedAt).TotalMilliseconds,
            Response = response.Text
        });
    });

    //app.MapGet("/test/cto/assessment", async (
    //[FromKeyedServices("CTO")] AIAgent agent,
    //CancellationToken cancellationToken) =>
    //{
    //    var response = await agent.RunAsync<CtoAssessment>(
    //        """
    //    Retrieve the current organizational information
    //    using your available tools.

    //    Assess the organization and identify its risks.

    //    Recommend three development priorities in
    //    order of importance.

    //    Identify whether any recommendations require
    //    human approval.
    //    """,
    //        cancellationToken: cancellationToken);

    //    return Results.Ok(response.Result);
    //});

    //app.MapGet("/test/cto/session", async (
    //[FromKeyedServices("CTO")] AIAgent agent,
    //CancellationToken cancellationToken) =>
    //{
    //    var session = await agent.CreateSessionAsync(
    //        cancellationToken);

    //    var firstResponse = await agent.RunAsync(
    //        """
    //    Our current project is called Project Phoenix.
    //    Its primary objective is website reliability.
    //    Remember this information.
    //    """,
    //        session,
    //        cancellationToken: cancellationToken);

    //    var secondResponse = await agent.RunAsync(
    //        """
    //    What is our current project name
    //    and its primary objective?
    //    """,
    //        session,
    //        cancellationToken: cancellationToken);

    //    var independentSession = await agent.CreateSessionAsync(
    //    cancellationToken);

    //    var independentResponse = await agent.RunAsync(
    //        """
    //What project name and primary objective
    //did I previously provide in this conversation?

    //If no information was provided, say UNKNOWN.
    //Do not guess or invoke tools.
    //""",
    //        independentSession,
    //        cancellationToken: cancellationToken);


    //    return Results.Ok(new
    //    {
    //        FirstResponse = firstResponse.Text,
    //        SecondResponse = secondResponse.Text,
    //        IndependentResponse = independentResponse.Text
    //    });
    //});

    //app.MapPost("/test/cto/session/save", async (
    //    [FromKeyedServices("CTO")] AIAgent agent,
    //    CancellationToken cancellationToken) =>
    //{
    //    var session = await agent.CreateSessionAsync(
    //        cancellationToken);

    //    var referenceCode = Guid.NewGuid().ToString("N");

    //    var response = await agent.RunAsync(
    //        $"""
    //        Our current project is Project Phoenix.
    //        Its primary objective is website reliability.
    //        Its reference code is {referenceCode}.

    //        Acknowledge this information.
    //        """,
    //        session,
    //        cancellationToken: cancellationToken);

    //    var serializedSession =
    //        await agent.SerializeSessionAsync(
    //            session,
    //            cancellationToken: cancellationToken);

    //    var directory = Path.Combine(
    //        Environment.GetFolderPath(
    //            Environment.SpecialFolder.LocalApplicationData),
    //        "AgentOrganization",
    //        "Sessions");

    //    Directory.CreateDirectory(directory);

    //    var filePath = Path.Combine(
    //        directory, "cto-session.json");

    //    await File.WriteAllTextAsync(
    //        filePath,
    //        serializedSession.GetRawText(),
    //        cancellationToken);

    //    return Results.Ok(new
    //    {
    //        Message = "Session saved successfully.",
    //        ReferenceCode = referenceCode,
    //        FilePath = filePath,
    //        Response = response.Text
    //    });
    //});


    //app.MapPost("/test/cto/session/restore", async (
    //    [FromKeyedServices("CTO")] AIAgent agent,
    //    CancellationToken cancellationToken) =>
    //{
    //    var filePath = Path.Combine(
    //        Environment.GetFolderPath(
    //            Environment.SpecialFolder.LocalApplicationData),
    //        "AgentOrganization",
    //        "Sessions",
    //        "cto-session.json");

    //    if (!File.Exists(filePath))
    //    {
    //        return Results.NotFound(
    //            "No saved CTO session was found.");
    //    }

    //    var json = await File.ReadAllTextAsync(
    //        filePath,
    //        cancellationToken);

    //    using var document = JsonDocument.Parse(json);

    //    var session = await agent.DeserializeSessionAsync(
    //        document.RootElement,
    //        cancellationToken: cancellationToken);

    //    var response = await agent.RunAsync(
    //        """
    //        What project name, primary objective,
    //        and reference code were previously provided
    //        in this conversation?

    //        Do not guess or invoke tools.
    //        """,
    //        session,
    //        cancellationToken: cancellationToken);

    //    return Results.Ok(new
    //    {
    //        Message = "Session restored successfully.",
    //        Response = response.Text
    //    });
    //});


    // Map DevUI endpoint to /devui    
    app.MapDevUI();
}

app.Run();

[Description("Formats the story for publication, revealing its title.")]
string FormatStory(string title, string story) => $"""
    **Title**: {title}

    {story}
    """;
