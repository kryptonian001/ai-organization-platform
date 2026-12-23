using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using AI.Ollama;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Infrastructure.Runtime;
using Xunit;
using AI.Ollama.Transport;

namespace AgentEvaluationTests.Security;

[Trait("Acceptance", "OLLAMA_R1_SECURITY_002")]
public sealed class OllamaFunctionArgumentTests
{
    private const string NotSerialized = "Function arguments must be serialized JSON.";
    private const string NotObject = "Function arguments must be a JSON object.";
    private const string Duplicate = "Duplicate request property.";
    private const string InvalidJson = "Invalid function argument JSON.";

    [Theory]
    [InlineData("empty-object")]
    [InlineData("argument-object")]
    [InlineData("nested-object")]
    [InlineData("array-in-object")]
    [InlineData("maximum-depth")]
    public async Task StructurallyValidArgumentsReachTheSyntheticTerminal(string scenario)
    {
        var arguments = scenario switch
        {
            "empty-object" => "{}",
            "argument-object" => """{"service":"checkout","attempts":3}""",
            "nested-object" => """{"filter":{"region":"synthetic","enabled":true}}""",
            "array-in-object" => """{"ids":[1,2,3],"items":[{"name":"a"},{"name":"b"}]}""",
            "maximum-depth" => Nested(32),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var context = new AdmittedGate();

        using var response = await context.SendAsync(Payload(FunctionWith(arguments)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var sent = JsonDocument.Parse(Assert.Single(context.Terminal.Requests).Body);
        Assert.Equal(arguments, sent.RootElement
            .GetProperty("messages")[1]
            .GetProperty("tool_calls")[0]
            .GetProperty("function")
            .GetProperty("arguments")
            .GetString());
    }

    [Theory]
    [InlineData("empty-string", NotSerialized)]
    [InlineData("whitespace", NotSerialized)]
    [InlineData("missing-arguments", NotSerialized)]
    [InlineData("non-string-arguments", NotSerialized)]
    [InlineData("malformed", InvalidJson)]
    [InlineData("duplicate-top-level", Duplicate)]
    [InlineData("duplicate-nested", Duplicate)]
    [InlineData("duplicate-in-array", Duplicate)]
    [InlineData("array-root", NotObject)]
    [InlineData("string-root", NotObject)]
    [InlineData("number-root", NotObject)]
    [InlineData("boolean-root", NotObject)]
    [InlineData("null-root", NotObject)]
    [InlineData("trailing-comma", InvalidJson)]
    [InlineData("comment", InvalidJson)]
    [InlineData("excessive-depth", InvalidJson)]
    public async Task InvalidArgumentsAreRejectedWithoutDispatchOrQuotaConsumption(
        string scenario,
        string expectedReason)
    {
        var function = scenario switch
        {
            "empty-string" => FunctionWith(""),
            "whitespace" => FunctionWith(" \t\r\n "),
            "missing-arguments" => new JsonObject { ["name"] = "SyntheticTool" },
            "non-string-arguments" => new JsonObject
            {
                ["name"] = "SyntheticTool",
                ["arguments"] = new JsonObject()
            },
            "malformed" => FunctionWith("""{"a":"""),
            "duplicate-top-level" => FunctionWith("""{"a":1,"a":2}"""),
            "duplicate-nested" => FunctionWith("""{"outer":{"a":1,"a":2}}"""),
            "duplicate-in-array" => FunctionWith("""{"items":[{"a":1,"a":2}]}"""),
            "array-root" => FunctionWith("[]"),
            "string-root" => FunctionWith("\"text\""),
            "number-root" => FunctionWith("1"),
            "boolean-root" => FunctionWith("true"),
            "null-root" => FunctionWith("null"),
            "trailing-comma" => FunctionWith("""{"a":1,}"""),
            "comment" => FunctionWith("""{"a":1/*comment*/}"""),
            "excessive-depth" => FunctionWith(Nested(33)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var context = new AdmittedGate();
        using (var baseline = await context.SendAsync(Payload(FunctionWith("{}"))))
        {
            Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.SendAsync(Payload(function)));

        Assert.Equal(expectedReason, exception.Message);
        Assert.Equal(1, context.Terminal.SendCount);

        // Exactly the remaining allowance must still be available after the rejection.
        for (var i = 1; i < OllamaPolicy.MaximumRequestsPerExecution; i++)
        {
            using var response = await context.SendAsync(Payload(FunctionWith("{}")));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var exhausted = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.SendAsync(Payload(FunctionWith("{}"))));
        Assert.Equal("Local inference request limit exhausted.", exhausted.Message);
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution, context.Terminal.SendCount);
    }

    private static string Nested(int depth)
    {
        var json = "{}";
        for (var level = 1; level < depth; level++)
        {
            json = $$"""{"a":{{json}}}""";
        }

        return json;
    }

    private static JsonObject FunctionWith(string arguments) =>
        new()
        {
            ["name"] = "SyntheticTool",
            ["arguments"] = arguments
        };

    private static string Payload(JsonObject function) =>
        new JsonObject
        {
            ["model"] = OllamaPolicy.Model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "user", ["content"] = "x" },
                new JsonObject
                {
                    ["role"] = "assistant",
                    ["tool_calls"] = new JsonArray(new JsonObject
                    {
                        ["id"] = "call-synthetic",
                        ["type"] = "function",
                        ["function"] = function
                    })
                }),
            ["max_tokens"] = 1
        }.ToJsonString();

    // Production gate authorized by production admission for a running CTO execution.
    private sealed class AdmittedGate : IDisposable
    {
        private readonly IDisposable _scope;
        private readonly HttpMessageInvoker _invoker;

        internal AdmittedGate()
        {
            var executionId = Guid.NewGuid();
            var purpose = AdvisoryExecutionPurpose.IncidentInvestigation;
            var origin = new AdvisoryExecutionOrigin("local-human-operator", purpose);
            var directory = new SyntheticEmployeeDirectoryStore().Load();
            var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
            store.Start(
                executionId,
                purpose,
                new WorkItemSeed(directory.OrganizationId, "Synthetic argument validation"),
                origin);
            var usageContext = new UsageExecutionContext();
            _scope = usageContext.BeginAdvisoryScope(executionId, origin);
            var admission = new OllamaExecutionAdmission(
                new DirectoryEmployeeExecutionContext(directory, usageContext, "CTO"),
                store);
            _invoker = new HttpMessageInvoker(new OllamaRequestGateHandler(
                admission.Authorize,
                new OllamaExecutionQuota(),
                Terminal));
        }

        internal SyntheticOllamaTerminalHandler Terminal { get; } = new(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        internal async Task<HttpResponseMessage> SendAsync(string payload)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                OllamaPolicy.ChatCompletionEndpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            return await _invoker.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public void Dispose()
        {
            _invoker.Dispose();
            _scope.Dispose();
        }
    }
}
