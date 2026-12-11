using Organization.Application.Services.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class OutputTokenLimitPolicyTests
{
    private const int HostMaximum = 2048;

    private readonly OutputTokenLimitPolicy _policy =
        new(HostMaximum);

    [Fact]
    public void BND2B_001_PolicyExposesApprovedMaximum()
    {
        Assert.Equal(
            HostMaximum,
            _policy.MaximumOutputTokens);
    }

    [Fact]
    public void BND2B_002_MissingCallerLimitUsesHostMaximum()
    {
        var result = _policy.Resolve(null);

        Assert.Equal(HostMaximum, result);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(512)]
    [InlineData(1024)]
    [InlineData(2047)]
    [InlineData(2048)]
    public void BND2B_003_ValidCallerLimitIsPreserved(
        int requested)
    {
        var result = _policy.Resolve(requested);

        Assert.Equal(requested, result);
    }

    [Theory]
    [InlineData(2049)]
    [InlineData(4096)]
    [InlineData(int.MaxValue)]
    public void BND2B_004_ExcessiveCallerLimitIsRejected(
        int requested)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _policy.Resolve(requested));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void BND2B_005_NonPositiveCallerLimitIsRejected(
        int requested)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _policy.Resolve(requested));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void BND2B_006_InvalidHostLimitIsRejected(
        int maximum)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new OutputTokenLimitPolicy(maximum));
    }

    [Fact]
    public void BND2B_007_LowerCallerLimitDoesNotMutatePolicy()
    {
        Assert.Equal(512, _policy.Resolve(512));

        Assert.Equal(
            HostMaximum,
            _policy.MaximumOutputTokens);

        Assert.Equal(
            HostMaximum,
            _policy.Resolve(null));
    }

    [Fact]
    public async Task BND2B_008_ConcurrentRequestsAreIndependent()
    {
        var requestedLimits = Enumerable
            .Range(1, HostMaximum)
            .ToArray();

        var tasks = requestedLimits
            .Select(requested =>
                Task.Run(
                    () => _policy.Resolve(requested),
                    TestContext.Current.CancellationToken))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(requestedLimits, results);

        Assert.Equal(
            HostMaximum,
            _policy.MaximumOutputTokens);
    }

    [Fact]
    public void BND2B_009_PolicyIsProviderIndependent()
    {
        var policy = new OutputTokenLimitPolicy(100);

        Assert.Equal(100, policy.Resolve(null));
        Assert.Equal(50, policy.Resolve(50));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => policy.Resolve(101));
    }
}