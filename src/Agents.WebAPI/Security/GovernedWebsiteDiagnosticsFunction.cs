using System.Text.Json;

using Microsoft.Extensions.AI;

using Organization.Application.Security;
using Organization.Application.Services.Security;

namespace Agents.WebAPI.Security;

internal sealed class GovernedWebsiteDiagnosticsFunction(
    ResourceReadGateway gateway,
    string approvedWebsiteId)
    : AIFunction
{
    private static readonly JsonElement Schema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "type": "object",
              "properties": {},
              "additionalProperties": false
            }
            """);

    public override string Name =>
        "ReadWebsiteDiagnostics";

    public override string Description =>
        "Reads monitoring evidence for the approved website. "
        + "The result is an observed condition, not proof of root cause.";

    public override JsonElement JsonSchema => Schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        var request = new ResourceReadRequest(
            ResourceReadOperation.ReadWebsiteDiagnostics,
            arguments.Count == 0
                ? approvedWebsiteId
                : string.Empty);

        return await gateway.ReadAsync(
            request,
            cancellationToken);
    }
}