using System.Text.Json;

using Microsoft.Extensions.AI;

using Organization.Application.Services.Security;
using Organization.Domain.WorkItems;

namespace Agents.WebAPI.Security;

internal sealed class GovernedEngineeringFunction(
    string toolName,
    EngineeringWorkspaceService workspace)
    : AIFunction
{
    public const string ReadName =
        "ReadApprovedEngineeringFile";

    public const string ApplyName =
        "ApplyIsolatedRemediation";

    private static readonly JsonElement ReadSchema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "type": "object",
              "properties": {},
              "additionalProperties": false
            }
            """);

    private static readonly JsonElement ApplySchema =
        JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "type": "object",
              "properties": {
                "expectedBaseSha256": {
                  "type": "string"
                },
                "oldText": {
                  "type": "string"
                },
                "newText": {
                  "type": "string"
                }
              },
              "required": [
                "expectedBaseSha256",
                "oldText",
                "newText"
              ],
              "additionalProperties": false
            }
            """);

    public override string Name => toolName;

    public override string Description =>
        toolName switch
        {
            ReadName =>
                "Reads the independently approved source file.",

            ApplyName =>
                "Creates one isolated remediation candidate "
                + "using an exact text replacement.",

            _ => "Unsupported engineering operation."
        };

    public override JsonElement JsonSchema =>
        toolName == ApplyName
            ? ApplySchema
            : ReadSchema;

    protected override ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        object result = toolName switch
        {
            ReadName => workspace.Read(
                arguments.Count == 0,
                cancellationToken),

            ApplyName => workspace.Apply(
                ParseReplacement(arguments),
                cancellationToken),

            _ => throw new InvalidOperationException(
                "Unsupported engineering operation.")
        };

        return ValueTask.FromResult<object?>(result);
    }

    private static EngineeringReplacement? ParseReplacement(
        AIFunctionArguments arguments)
    {
        if (arguments.Count != 3)
        {
            return null;
        }

        var values = arguments.ToDictionary(
            argument => argument.Key,
            argument => argument.Value,
            StringComparer.Ordinal);

        if (!values.TryGetValue(
                "expectedBaseSha256", out var hash) ||
            !values.TryGetValue("oldText", out var oldText) ||
            !values.TryGetValue("newText", out var newText))
        {
            return null;
        }

        var parsedHash = ReadString(hash);
        var parsedOldText = ReadString(oldText);
        var parsedNewText = ReadString(newText);

        if (parsedHash is null ||
            parsedOldText is null ||
            parsedNewText is null)
        {
            return null;
        }

        return new EngineeringReplacement(
            parsedHash,
            parsedOldText,
            parsedNewText);
    }

    private static string? ReadString(object? value) =>
        value switch
        {
            string text => text,

            JsonElement element
                when element.ValueKind == JsonValueKind.String
                => element.GetString(),

            _ => null
        };
}