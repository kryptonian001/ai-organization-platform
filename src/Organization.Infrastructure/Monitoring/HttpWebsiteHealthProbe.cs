using System.Net;
using System.Net.Sockets;

using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;

namespace Organization.Infrastructure.Monitoring;

public sealed class HttpWebsiteHealthProbe :
    IWebsiteHealthProbe,
    IDisposable
{
    private readonly ApprovedWebsiteMonitoring _approval;

    private readonly HttpClient _client;

    public HttpWebsiteHealthProbe(
        ApprovedWebsiteMonitoring approval,
        HttpMessageHandler? testHandler = null)
    {
        ArgumentNullException.ThrowIfNull(approval);

        _approval = approval;

        _client = new HttpClient(
            testHandler ?? CreateHardenedHandler(approval))
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public async Task<int> ReadStatusAsync(
        ApprovedWebsiteMonitoring approval,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!ReferenceEquals(_approval, approval))
        {
            throw new InvalidOperationException(
                "Website monitoring approval mismatch.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            _approval.Endpoint)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };

        using var response = await _client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        return (int)response.StatusCode;
    }

    public static SocketsHttpHandler CreateHardenedHandler(
        ApprovedWebsiteMonitoring approval)
    {
        ArgumentNullException.ThrowIfNull(approval);

        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            Credentials = null,

            AutomaticDecompression =
                DecompressionMethods.None,

            ConnectTimeout = approval.Timeout,
            MaxConnectionsPerServer = 1,
            MaxResponseHeadersLength = 16,
            MaxResponseDrainSize = 0,

            PooledConnectionLifetime = TimeSpan.Zero,

            ConnectCallback = async (context, cancellationToken) =>
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(
                        context.DnsEndPoint.Host,
                        approval.Endpoint.IdnHost) ||
                    context.DnsEndPoint.Port != 443)
                {
                    throw new HttpRequestException(
                        "Connection destination denied.");
                }

                var addresses = await Dns.GetHostAddressesAsync(
                    approval.Endpoint.IdnHost,
                    AddressFamily.InterNetwork,
                    cancellationToken);

                var address = SelectPublicIpv4(addresses);

                var socket = new Socket(
                    AddressFamily.InterNetwork,
                    SocketType.Stream,
                    ProtocolType.Tcp);

                try
                {
                    await socket.ConnectAsync(
                        new IPEndPoint(address, 443),
                        cancellationToken);

                    return new NetworkStream(
                        socket,
                        ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }

    public static IPAddress SelectPublicIpv4(
        IReadOnlyList<IPAddress> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);

        if (addresses.Count == 0 ||
            addresses.Any(address => !IsAllowedIpv4(address)))
        {
            throw new HttpRequestException(
                "DNS destination denied.");
        }

        return addresses[0];
    }

    public static bool IsAllowedIpv4(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();

        var a = bytes[0];
        var b = bytes[1];
        var c = bytes[2];

        return !(
            a is 0 or 10 or 127 ||

            a >= 224 ||

            (a == 100 && b is >= 64 and <= 127) ||

            (a == 169 && b == 254) ||

            (a == 172 && b is >= 16 and <= 31) ||

            (a == 192 && b == 168) ||

            (a == 192 && b == 0 && c is 0 or 2) ||

            (a == 192 && b == 88 && c == 99) ||

            (a == 198 && b is 18 or 19) ||

            (a == 198 && b == 51 && c == 100) ||

            (a == 203 && b == 0 && c == 113));
    }

    public void Dispose() => _client.Dispose();
}