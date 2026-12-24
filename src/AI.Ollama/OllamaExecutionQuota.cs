namespace AI.Ollama;

public sealed class OllamaExecutionQuota
{
    private readonly object _sync = new();

    private readonly Dictionary<Guid, int> _requests = new();

    public void ReserveRequest(Guid executionId)
    {
        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution identity is required.",
                nameof(executionId));
        }

        lock (_sync)
        {
            _requests.TryGetValue(executionId, out var current);

            if (current >=
                OllamaPolicy.MaximumRequestsPerExecution)
            {
                throw new InvalidOperationException("Local inference request limit exhausted.");
            }

            _requests[executionId] = current + 1;
        }
    }
}