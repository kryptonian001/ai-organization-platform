namespace AI.Ollama.Transport;

internal static class OllamaTerminalFactory
{
    internal static HttpMessageHandler Create()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,

            ConnectTimeout = TimeSpan.FromSeconds(5)
        };
    }
}