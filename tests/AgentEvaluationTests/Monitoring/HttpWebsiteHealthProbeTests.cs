using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Organization.Application.Security;
using Organization.Infrastructure.Monitoring;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class HttpWebsiteHealthProbeTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task SendsExactApprovedGetUriAndHttp11VersionPolicy()
    {
        var approval = Approval();
        var handler = new SyntheticMessageHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(approval.Endpoint, request.RequestUri);
            Assert.Equal(HttpVersion.Version11, request.Version);
            Assert.Equal(HttpVersionPolicy.RequestVersionExact, request.VersionPolicy);
            return Task.FromResult(Response(HttpStatusCode.OK));
        });
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        Assert.Equal(200, await probe.ReadStatusAsync(approval, TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.SendCount);
    }

    [Fact]
    public async Task CallerCannotSupplyDestinationOutsideApproval()
    {
        var approval = Approval();
        var handler = new SyntheticMessageHandler((request, _) =>
        {
            var destination = request.RequestUri?.OriginalString ?? string.Empty;
            Assert.Equal("https://status.example.com/health", destination);
            Assert.DoesNotContain("caller", destination, StringComparison.OrdinalIgnoreCase);
            return Task.FromResult(Response(HttpStatusCode.Accepted));
        });
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        Assert.Equal(202, await probe.ReadStatusAsync(approval, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApprovalMismatchDeniesDispatch()
    {
        var approval = Approval();
        var mismatch = Approval("synthetic-website-other");
        var handler = new SyntheticMessageHandler((_, _) =>
            Task.FromResult(Response(HttpStatusCode.OK)));
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            probe.ReadStatusAsync(mismatch, TestContext.Current.CancellationToken));
        Assert.Equal(0, handler.SendCount);
    }

    [Fact]
    public async Task PreCanceledRequestDeniesDispatch()
    {
        var approval = Approval();
        var handler = new SyntheticMessageHandler((_, _) =>
            Task.FromResult(Response(HttpStatusCode.OK)));
        using var probe = new HttpWebsiteHealthProbe(approval, handler);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            probe.ReadStatusAsync(approval, source.Token));
        Assert.Equal(0, handler.SendCount);
    }

    [Fact]
    public async Task CancellationTokenIsPropagatedToHandler()
    {
        var approval = Approval();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new SyntheticMessageHandler(async (_, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("unreachable");
        });
        using var probe = new HttpWebsiteHealthProbe(approval, handler);
        using var source = new CancellationTokenSource();

        var read = probe.ReadStatusAsync(approval, source.Token);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(1, handler.SendCount);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(204)]
    [InlineData(301)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(599)]
    public async Task HttpStatusesAreReturnedWithoutTransportException(int status)
    {
        var approval = Approval();
        var handler = new SyntheticMessageHandler((_, _) =>
            Task.FromResult(Response((HttpStatusCode)status)));
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        Assert.Equal(status, await probe.ReadStatusAsync(approval, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResponseContentIsNotReadOrRetained()
    {
        var approval = Approval();
        var content = new NoReadHttpContent();
        var handler = new SyntheticMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content,
                RequestMessage = null
            }));
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        Assert.Equal(200, await probe.ReadStatusAsync(approval, TestContext.Current.CancellationToken));
        Assert.False(content.ReadAttempted);
        Assert.Equal(0, content.SerializeCount);
    }

    [Fact]
    public async Task RedirectResponseIsNotFollowedByAdapter()
    {
        var approval = Approval();
        var handler = new SyntheticMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("https://other.example.invalid/");
            return Task.FromResult(response);
        });
        using var probe = new HttpWebsiteHealthProbe(approval, handler);

        Assert.Equal(302, await probe.ReadStatusAsync(approval, TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.SendCount);
    }

    [Fact]
    public void HardenedHandlerDisablesRedirectsCookiesProxyAndDecompression()
    {
        using var handler = HttpWebsiteHealthProbe.CreateHardenedHandler(Approval());

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
        Assert.False(handler.Credentials is not null);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
    }

    [Fact]
    public void HardenedHandlerConstrainsConnectionsHeadersDrainAndTime()
    {
        var approval = Approval();
        using var handler = HttpWebsiteHealthProbe.CreateHardenedHandler(approval);

        Assert.Equal(1, handler.MaxConnectionsPerServer);
        Assert.Equal(16, handler.MaxResponseHeadersLength);
        Assert.Equal(0, handler.MaxResponseDrainSize);
        Assert.Equal(approval.Timeout, handler.ConnectTimeout);
        Assert.Equal(TimeSpan.Zero, handler.PooledConnectionLifetime);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public void PublicIpv4SelectionUsesSyntheticAddressDataOnly()
    {
        var allowed = HttpWebsiteHealthProbe.SelectPublicIpv4([
            IPAddress.Parse("8.8.8.8")
        ]);

        Assert.Equal(IPAddress.Parse("8.8.8.8"), allowed);
    }

    [Fact]
    public void EmptyDnsResultsAreDenied()
    {
        Assert.Throws<HttpRequestException>(() =>
            HttpWebsiteHealthProbe.SelectPublicIpv4(Array.Empty<IPAddress>()));
    }

    [Theory]
    [InlineData("8.8.8.8", "127.0.0.1")]
    [InlineData("8.8.8.8", "10.0.0.1")]
    [InlineData("8.8.8.8", "169.254.1.1")]
    [InlineData("8.8.8.8", "192.168.1.1")]
    [InlineData("8.8.8.8", "100.64.0.1")]
    [InlineData("8.8.8.8", "192.0.2.1")]
    [InlineData("8.8.8.8", "198.18.0.1")]
    [InlineData("8.8.8.8", "224.0.0.1")]
    [InlineData("8.8.8.8", "240.0.0.1")]
    public void MixedPermittedAndProhibitedAddressesAreDenied(string allowed, string denied)
    {
        Assert.Throws<HttpRequestException>(() =>
            HttpWebsiteHealthProbe.SelectPublicIpv4([
                IPAddress.Parse(allowed), IPAddress.Parse(denied)
            ]));
    }

    [Theory]
    [InlineData("0.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("198.19.0.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.88.99.0")]
    [InlineData("198.18.0.1")]
    [InlineData("169.254.1.1")]
    public void LoopbackPrivateLinkLocalCgnatDocumentationBenchmarkingMulticastAndReservedAreDenied(string address)
    {
        Assert.False(HttpWebsiteHealthProbe.IsAllowedIpv4(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("::1")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:8.8.8.8")]
    public void IPv6AndMappedIpv6AreDenied(string address)
    {
        Assert.False(HttpWebsiteHealthProbe.IsAllowedIpv4(IPAddress.Parse(address)));
        Assert.Throws<HttpRequestException>(() =>
            HttpWebsiteHealthProbe.SelectPublicIpv4([IPAddress.Parse(address)]));
    }

    private static ApprovedWebsiteMonitoring Approval(string websiteId = "synthetic-website")
    {
        var scope = new PilotResourceScope("synthetic-organization", websiteId,
            "synthetic-repository", Revision, "synthetic-engineering", "synthetic-qa");
        return new ApprovedWebsiteMonitoring(scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
    }

    private static HttpResponseMessage Response(HttpStatusCode status) =>
        new(status) { Content = new NoReadHttpContent() };

    private sealed class SyntheticMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        internal int SendCount;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref SendCount);
            return send(request, cancellationToken);
        }
    }

    private sealed class NoReadHttpContent : HttpContent
    {
        internal bool ReadAttempted;
        internal int SerializeCount;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            ReadAttempted = true;
            Interlocked.Increment(ref SerializeCount);
            throw new InvalidOperationException("Synthetic response content must not be serialized.");
        }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            ReadAttempted = true;
            Interlocked.Increment(ref SerializeCount);
            throw new InvalidOperationException("Synthetic response content must not be serialized.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return true;
        }
    }
}
