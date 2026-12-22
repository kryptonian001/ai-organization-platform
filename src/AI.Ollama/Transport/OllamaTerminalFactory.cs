namespace AI.Ollama.Transport;

public class OllamaTerminalFactory
{
    public virtual HttpMessageHandler Create()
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