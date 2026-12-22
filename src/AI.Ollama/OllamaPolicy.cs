namespace AI.Ollama;

public static class OllamaPolicy
{
    public const string Provider = "Ollama";

    public const string Model = "qwen3:8b-q4_K_M";

    public const string Endpoint = "http://127.0.0.1:11434/v1";

    public const string ChatCompletionEndpoint = Endpoint + "/chat/completions";

    public const int MaximumOutputTokens = 2048;

    public const int MaximumRequestBytes = 65536;

    public const int MaximumRequestsPerExecution = 32;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(120);
}