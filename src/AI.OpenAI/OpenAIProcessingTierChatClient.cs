using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Application.Services.Financial;

using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace AI.OpenAI.Middleware;

public sealed class OpenAIProcessingTierChatClient
    : DelegatingChatClient
{
    private readonly string _configuredModel;
    private readonly OutputTokenLimitPolicy _outputTokenLimitPolicy;

    public OpenAIProcessingTierChatClient(
        IChatClient innerClient,
        string configuredModel,
        OutputTokenLimitPolicy outputTokenLimitPolicy)
        : base(innerClient)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            configuredModel);

        _configuredModel = configuredModel;
        _outputTokenLimitPolicy = outputTokenLimitPolicy;
    }

    public override object? GetService(
    Type serviceType,
    object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return serviceKey is null &&
            serviceType.IsInstanceOfType(this)
                ? this
                : null;
    }

    public override async Task<ChatResponse>
        GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(
            messages,
            ConfigureOptions(options),
            cancellationToken);

        response.AdditionalProperties ??=
            new AdditionalPropertiesDictionary();

        response.AdditionalProperties.Remove(
            ProviderUsageMetadata.ActualProcessingTier);

        var tier = ReadResponseTier(
            response.RawRepresentation);

        if (tier is not null)
        {
            response.AdditionalProperties[
                ProviderUsageMetadata.ActualProcessingTier]
                = tier;
        }

        var completionId = ReadCompletionId(response.RawRepresentation);
        if (!string.IsNullOrWhiteSpace(completionId))
        {
            response.AdditionalProperties[
                ProviderUsageMetadata.ProviderCompletionId]
                = completionId;
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        await foreach (var update in
            base.GetStreamingResponseAsync(
                messages,
                ConfigureOptions(options),
                cancellationToken)
            .WithCancellation(cancellationToken))
        {
            update.AdditionalProperties ??=
                new AdditionalPropertiesDictionary();

            update.AdditionalProperties.Remove(
                ProviderUsageMetadata.ActualProcessingTier);

            var tier = ReadResponseTier(
                update.RawRepresentation);

            if (tier is not null)
            {
                update.AdditionalProperties[
                    ProviderUsageMetadata.ActualProcessingTier]
                    = tier;
            }

            var completionId = ReadCompletionId(update.RawRepresentation);
            if (!string.IsNullOrWhiteSpace(completionId))
            {
                update.AdditionalProperties[
                    ProviderUsageMetadata.ProviderCompletionId]
                    = completionId;
            }

            yield return update;
        }
    }

    private ChatOptions ConfigureOptions(
        ChatOptions? original)
    {
        var options =
            original?.Clone() ?? new ChatOptions();

        if (!string.IsNullOrWhiteSpace(options.ModelId)
            && !string.Equals(
                options.ModelId,
                _configuredModel,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Overriding the approved OpenAI model is forbidden.");
        }

        options.ModelId = _configuredModel;

        // Do not permit arbitrary native request factories
        // to introduce unapproved provider options.
        if (options.RawRepresentationFactory is not null)
        {
            throw new InvalidOperationException(
                "Caller-supplied native OpenAI options are forbidden.");
        }

        var effectiveMaximumOutputTokens =
            _outputTokenLimitPolicy.Resolve(options.MaxOutputTokens);

        options.MaxOutputTokens = effectiveMaximumOutputTokens;

        options.RawRepresentationFactory = _ =>
            CreateNativeOptions(effectiveMaximumOutputTokens);

        return options;
    }

#pragma warning disable OPENAI001
#pragma warning disable SCME0001

    private static ChatCompletionOptions CreateNativeOptions(int maximumOutputTokens)
    {
        var options = new ChatCompletionOptions
        {
            ServiceTier = ChatServiceTier.Default,
            MaxOutputTokenCount = maximumOutputTokens
        };

        // GPT-6 Luna requires reasoning_effort=none
        // for Chat Completions function calling.
        options.Patch.Set(
            "$.reasoning_effort"u8,
            "none");

        return options;
    }

    private static string? ReadCompletionId(
        object? rawRepresentation)
    {
        return rawRepresentation switch
        {
            ChatCompletion completion => completion.Id,
            _ => null
        };
    }

    private static string? ReadResponseTier(
        object? rawRepresentation)
    {
        var nativeTier = rawRepresentation switch
        {
            ChatCompletion completion =>
                completion.ServiceTier?.ToString(),

            StreamingChatCompletionUpdate update =>
                update.ServiceTier?.ToString(),

            _ => null
        };

        return nativeTier switch
        {
            "default" => ProcessingTiers.Standard,
            "priority" => ProcessingTiers.Fast,
            "fast" => ProcessingTiers.Fast,

            null or "" => null,

            _ => $"Unsupported:{nativeTier}"
        };
    }

#pragma warning restore SCME0001
#pragma warning restore OPENAI001
}