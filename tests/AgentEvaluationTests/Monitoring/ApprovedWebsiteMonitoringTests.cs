using System;
using System.Collections.Generic;
using System.Linq;
using Organization.Application.Security;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class ApprovedWebsiteMonitoringTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void ValidHttpsPublicEndpointAndTrustedScopeAreAccepted()
    {
        var scope = Scope();
        var endpoint = new Uri("https://status.example.com/health");

        var approval = Approval(scope, endpoint);

        Assert.Equal("synthetic-organization", approval.OrganizationId);
        Assert.Equal("synthetic-website", approval.WebsiteId);
        Assert.Same(endpoint, approval.Endpoint);
        Assert.Equal(TimeSpan.FromMinutes(1), approval.Interval);
        Assert.Equal(TimeSpan.FromSeconds(5), approval.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(1), approval.DegradedThreshold);
    }

    [Fact]
    public void NullScopeIsDenied()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new ApprovedWebsiteMonitoring(null!, new Uri("https://status.example.com"),
                TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void NullEndpointIsDenied() =>
        Assert.Throws<ArgumentNullException>(() =>
            new ApprovedWebsiteMonitoring(Scope(), null!,
                TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1)));

    [Theory]
    [InlineData("relative/path")]
    [InlineData("http://status.example.com")]
    [InlineData("https://status.example.com:444")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://[::1]/")]
    [InlineData("https://localhost/")]
    [InlineData("https://intranet/")]
    [InlineData("https://user:password@status.example.com/")]
    [InlineData("https://status.example.com/?probe=true")]
    [InlineData("https://status.example.com/#health")]
    [InlineData("https://status.example.com./")]
    public void InvalidOrRestrictedEndpointIsDenied(string endpoint)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            Approval(Scope(), new Uri(endpoint, UriKind.RelativeOrAbsolute)));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(901)]
    [InlineData(0)]
    [InlineData(-1)]
    public void IntervalBoundariesAreEnforced(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Approval(Scope(), interval: TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(60)]
    public void TimeoutBoundariesAreEnforced(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Approval(Scope(), timeout: TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(6)]
    public void DegradedThresholdBoundariesAreEnforced(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Approval(Scope(), degradedThreshold: TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void IntervalAndTimeoutAcceptInclusiveBoundaries()
    {
        Assert.NotNull(Approval(Scope(), interval: TimeSpan.FromSeconds(30), timeout: TimeSpan.FromSeconds(1), degradedThreshold: TimeSpan.FromMilliseconds(500)));
        Assert.NotNull(Approval(Scope(), interval: TimeSpan.FromMinutes(15), timeout: TimeSpan.FromSeconds(30), degradedThreshold: TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void OrganizationAndWebsiteBindingIsImmutable()
    {
        var scope = Scope();
        var approval = Approval(scope);

        Assert.Equal("synthetic-organization", approval.OrganizationId);
        Assert.Equal("synthetic-website", approval.WebsiteId);
        Assert.True(typeof(ApprovedWebsiteMonitoring).GetProperties()
            .Where(property => property.Name is nameof(ApprovedWebsiteMonitoring.OrganizationId)
                or nameof(ApprovedWebsiteMonitoring.WebsiteId)
                or nameof(ApprovedWebsiteMonitoring.Endpoint)
                or nameof(ApprovedWebsiteMonitoring.Interval)
                or nameof(ApprovedWebsiteMonitoring.Timeout)
                or nameof(ApprovedWebsiteMonitoring.DegradedThreshold))
            .All(property => property.SetMethod is null));
    }

    private static PilotResourceScope Scope() => new(
        "synthetic-organization",
        "synthetic-website",
        "synthetic-repository",
        Revision,
        "synthetic-engineering",
        "synthetic-qa");

    private static ApprovedWebsiteMonitoring Approval(
        PilotResourceScope scope,
        Uri? endpoint = null,
        TimeSpan? interval = null,
        TimeSpan? timeout = null,
        TimeSpan? degradedThreshold = null) => new(
            scope,
            endpoint ?? new Uri("https://status.example.com/health"),
            interval ?? TimeSpan.FromMinutes(1),
            timeout ?? TimeSpan.FromSeconds(5),
            degradedThreshold ?? TimeSpan.FromSeconds(1));
}
