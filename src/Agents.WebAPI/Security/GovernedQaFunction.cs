using System.Text.Json;

using Microsoft.Extensions.AI;

using Organization.Application.Services.Security;

namespace Agents.WebAPI.Security;

internal sealed class GovernedQaFunction(
    string toolName,
    IndependentQaService qa)
    : AIFunction
{
    public const string ReadName =
        "ReadIndependentCandidate";

    public const string ValidateName =
        "RunIndependentCandidateValidation";

    private static readonly JsonElement Schema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
                "type": "object",
                "properties": {},
                "additionalProperties": false
            }
            """);

    public override string Name => toolName;

    public override string Description =>
        toolName switch
        {
            ReadName =>
                "Reads the authorized remediation candidate.",

            ValidateName =>
                "Executes governed independent validation " +
                "against the authorized candidate.",

            _ => "Unsupported QA operation."
        };

    public override JsonElement JsonSchema => Schema;

    protected override async ValueTask<object?>
        InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
    {
        return toolName switch
        {
            ReadName => qa.ReadCandidate(
                arguments.Count == 0,
                cancellationToken),

            ValidateName => await qa.ValidateAsync(
                arguments.Count == 0,
                cancellationToken),

            _ => throw new InvalidOperationException(
                "Unsupported QA operation.")
        };
    }
}