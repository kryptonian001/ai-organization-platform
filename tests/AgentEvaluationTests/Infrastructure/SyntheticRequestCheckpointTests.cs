namespace AgentEvaluationTests.Infrastructure;

public sealed class SyntheticRequestCheckpointTests
{
    [Fact]
    public async Task R1_CheckpointSignalsEntryAndRelease()
    {
        var checkpoint = new SyntheticRequestCheckpoint();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var operation = checkpoint.EnterAndWaitAsync(timeout.Token);
        try
        {
            await checkpoint.WaitUntilEnteredAsync(timeout.Token);
            Assert.False(operation.IsCompleted);
            checkpoint.Release();
            await operation.WaitAsync(timeout.Token);
            await checkpoint.WaitUntilReleasedAsync(timeout.Token);
        }
        finally { checkpoint.Release(); timeout.Cancel(); }
    }

    [Fact]
    public async Task R1_CheckpointCancellationUnblocksWaitingOperation()
    {
        var checkpoint = new SyntheticRequestCheckpoint();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(5));
        var operation = checkpoint.EnterAndWaitAsync(cancellation.Token);
        try
        {
            await checkpoint.WaitUntilEnteredAsync(cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await operation);
        }
        finally { checkpoint.Release(); }
    }

    [Fact]
    public async Task R1_DisposalReleasesWaiterAfterFailedOperation()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        Task blocked;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            using var checkpoint = new SyntheticRequestCheckpoint();
            blocked = checkpoint.EnterAndWaitAsync(timeout.Token);
            await checkpoint.WaitUntilEnteredAsync(timeout.Token);
            try
            {
                throw new InvalidOperationException("Synthetic failed assertion or provider operation.");
            }
            finally
            {
                checkpoint.Dispose();
                await blocked.WaitAsync(timeout.Token);
            }
        });
    }

    [Fact]
    public async Task R1_TerminalFailureAfterCheckpointReleaseCompletesWithoutBlockedWaiters()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var checkpoint = new SyntheticRequestCheckpoint();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        transport.SetTerminalCheckpoint(checkpoint);
        transport.SetRawResponseFactory((_, _, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("synthetic provider failure")));
        using var client = new HttpClient(transport);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://synthetic.invalid/v1/chat/completions")
        {
            Content = new StringContent("{\"messages\":[{\"role\":\"user\",\"content\":\"failure\"}]}")
        };
        try
        {
            var operation = client.SendAsync(request, timeout.Token);
            await checkpoint.WaitUntilEnteredAsync(timeout.Token);
            Assert.False(operation.IsCompleted);
            checkpoint.Release();
            await Assert.ThrowsAsync<HttpRequestException>(async () => await operation.WaitAsync(timeout.Token));
            await checkpoint.WaitUntilReleasedAsync(timeout.Token);
            Assert.Equal(1, transport.SendCount);
        }
        finally { checkpoint.Release(); timeout.Cancel(); }
    }

    [Fact]
    public async Task R1_CheckpointWaitIsBoundedWhenNeverEntered()
    {
        var checkpoint = new SyntheticRequestCheckpoint();
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(async () =>
                await checkpoint.WaitUntilEnteredAsync(TestContext.Current.CancellationToken)
                    .WaitAsync(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken));
        }
        finally { checkpoint.Release(); }
    }

    [Theory]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"unexpected\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"assistant\",\"content\":\"marker-A\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"marker-A and marker-B\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"marker-A\"},{\"role\":\"user\",\"content\":\"marker-B\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"marker-A\"},{\"role\":\"user\",\"content\":\"marker-A\"}]}")]
    public void R1_RoutingRejectsUnexpectedOrAmbiguousUserMarkers(string body)
    {
        Assert.Throws<InvalidOperationException>(() =>
            SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-A", "marker-B"));
    }

    [Fact]
    public void R1_RoutingMatchesExactUserContent()
    {
        const string body = "{\"messages\":[{\"role\":\"assistant\",\"content\":\"marker-B\"},{\"role\":\"user\",\"content\":\"marker-A\"}]}";
        Assert.Equal("marker-A", SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-A", "marker-B"));
    }

    [Theory]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"unexpected\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"user\",\"content\":\"marker-A\"},{\"role\":\"user\",\"content\":\"marker-B\"}]}")]
    public async Task R1_UnexpectedOrAmbiguousRequestCannotFallBackToQueuedFixture(string body)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson("{\"unexpected\":true}");
        transport.SetRequestSpecificResponseFactory((_, requestBody, _) =>
        {
            var marker = SyntheticOpenAIBillingTransport.MatchUserMarker(requestBody, "marker-A", "marker-B");
            return Task.FromResult(new SyntheticBillingResponse(marker, "application/json", System.Net.HttpStatusCode.OK, "req_marker"));
        });
        using var client = new HttpClient(transport);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://synthetic.invalid/v1/chat/completions")
        {
            Content = new StringContent(body)
        };
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await client.SendAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(1, transport.SendCount);
    }
}
