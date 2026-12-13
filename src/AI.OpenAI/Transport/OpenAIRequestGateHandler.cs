using System.Globalization;
using System.Net.Http.Headers;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;

namespace AI.OpenAI.Transport;

public sealed class OpenAIRequestGateHandler
    : DelegatingHandler
{
    private const int MaximumRequestBytes =
        4 * 1024 * 1024;

    private readonly
        IProviderRequestAuthorizationContext _authorizationContext;

    private readonly OpenAIRequestValidator _validator;
    private readonly IProviderRequestPolicyEvaluator _policyEvaluator;

    private readonly InputTokenBoundPolicyEvaluator _inputTokenBoundPolicyEvaluator;

    public OpenAIRequestGateHandler(
        IProviderRequestAuthorizationContext authorizationContext,
        OpenAIRequestValidator validator,
        HttpMessageHandler innerHandler,
        IProviderRequestPolicyEvaluator policyEvaluator,
        InputTokenBoundPolicyEvaluator inputTokenBoundPolicyEvaluator)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(
            authorizationContext);

        ArgumentNullException.ThrowIfNull(
            validator);

        ArgumentNullException.ThrowIfNull(
            policyEvaluator);

        ArgumentNullException.ThrowIfNull(
            inputTokenBoundPolicyEvaluator);

        _authorizationContext = authorizationContext;
        _validator = validator;
        _policyEvaluator = policyEvaluator;

        _inputTokenBoundPolicyEvaluator =
            inputTokenBoundPolicyEvaluator;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var authorization = _authorizationContext.Current
            ?? throw new ProviderRequestRejectedException(
                "Missing or unavailable request authorization.");

        _policyEvaluator.Validate(authorization);

        var originalContent = request.Content
            ?? throw new ProviderRequestRejectedException(
                "Missing request content.");

        var requestHeaders = request.Headers
            .Select(header => new HeaderSnapshot(
                header.Key,
                header.Value.ToArray()))
            .ToArray();
        var contentHeaders = originalContent.Headers
            .Select(header => new HeaderSnapshot(
                header.Key,
                header.Value.ToArray()))
            .ToArray();
        var options = request.Options.ToArray();
        var declaredContentLength = ReadContentLength(
            contentHeaders);

        if (declaredContentLength > MaximumRequestBytes)
        {
            throw new ProviderRequestRejectedException(
                "Request content exceeds the permitted size.");
        }

        using var validatedRequest = new HttpRequestMessage(
            request.Method,
            request.RequestUri)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy,
            Content = new ByteArrayContent([])
        };

        CopyHeaders(
            requestHeaders,
            validatedRequest.Headers,
            "Unsupported request header.");
        CopyContentHeaders(
            contentHeaders,
            validatedRequest.Content.Headers);
        _validator.ValidateEnvelope(validatedRequest);

        foreach (var option in options)
        {
            validatedRequest.Options.Set(
                new HttpRequestOptionsKey<object?>(option.Key),
                option.Value);
        }

        var payload = await BufferPayloadAsync(
            originalContent,
            cancellationToken);

        if (declaredContentLength is not null &&
            declaredContentLength != payload.Length)
        {
            throw new ProviderRequestRejectedException(
                "Content-Length does not match the buffered request.");
        }

        validatedRequest.Content.Dispose();
        validatedRequest.Content = new ByteArrayContent(
            payload.Buffer,
            0,
            payload.Length);
        CopyContentHeaders(
            contentHeaders,
            validatedRequest.Content.Headers);

        _validator.ValidateEnvelope(validatedRequest);

        var serializedRequest =
            payload.Buffer.AsMemory(0, payload.Length);

        _validator.ValidatePayload(
            serializedRequest,
            authorization);

        cancellationToken.ThrowIfCancellationRequested();

        var acceptedInputTokenBound =
            _inputTokenBoundPolicyEvaluator.Evaluate(
                authorization,
                serializedRequest.ToArray());

        cancellationToken.ThrowIfCancellationRequested();

        _policyEvaluator.Validate(authorization);

        if (!_authorizationContext.TryConsume(
            authorization.RequestId))
        {
            throw new ProviderRequestRejectedException(
                "Request authorization is no longer available.");
        }

        var response = await base.SendAsync(
            validatedRequest,
            cancellationToken);

        if (response.Headers.TryGetValues("x-request-id", out var requestIds))
        {
            var requestIdValue = requestIds
                .Select(value => value?.Trim())
                .FirstOrDefault(value =>
                    !string.IsNullOrWhiteSpace(value));

            if (!string.IsNullOrWhiteSpace(requestIdValue) &&
                _authorizationContext is IProviderResponseMetadataContext metadataContext)
            {
                metadataContext.SetProviderResponseMetadata(
                    authorization.RequestId,
                    requestIdValue,
                    null);
            }
        }

        return response;
    }

    private static async Task<BufferedPayload> BufferPayloadAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        using var boundedStream = new BoundedRequestWriteStream(
            buffer,
            MaximumRequestBytes);

        await content.CopyToAsync(
            boundedStream,
            cancellationToken);

        return new BufferedPayload(
            buffer.GetBuffer(),
            (int)buffer.Length);
    }

    private static long? ReadContentLength(
        IEnumerable<HeaderSnapshot> headers)
    {
        var values = headers
            .Where(header => string.Equals(
                header.Name,
                "Content-Length",
                StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Values)
            .ToArray();

        if (values.Length == 0)
        {
            return null;
        }

        if (values.Length != 1 ||
            !long.TryParse(
                values[0],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var length) ||
            length < 0)
        {
            throw new ProviderRequestRejectedException(
                "Invalid Content-Length framing.");
        }

        return length;
    }

    private static void CopyHeaders(
        IEnumerable<HeaderSnapshot> headers,
        HttpRequestHeaders destination,
        string rejectionReason)
    {
        foreach (var header in headers)
        {
            if (!destination.TryAddWithoutValidation(
                header.Name,
                header.Values))
            {
                throw new ProviderRequestRejectedException(
                    rejectionReason);
            }
        }
    }

    private static void CopyContentHeaders(
        IEnumerable<HeaderSnapshot> headers,
        HttpContentHeaders destination)
    {
        foreach (var header in headers)
        {
            if (string.Equals(
                header.Name,
                "Content-Length",
                StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!destination.TryAddWithoutValidation(
                header.Name,
                header.Values))
            {
                throw new ProviderRequestRejectedException(
                    "Unsupported content header.");
            }
        }
    }

    private sealed class BoundedRequestWriteStream(
        Stream destination,
        long maximumLength) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => destination.Length;

        public override long Position
        {
            get => destination.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => destination.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            destination.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(
            byte[] buffer,
            int offset,
            int count)
        {
            EnsureCapacity(count);
            destination.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureCapacity(buffer.Length);
            destination.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            EnsureCapacity(1);
            destination.WriteByte(value);
        }

        public override Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            EnsureCapacity(count);
            return destination.WriteAsync(
                buffer,
                offset,
                count,
                cancellationToken);
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            EnsureCapacity(buffer.Length);
            return destination.WriteAsync(buffer, cancellationToken);
        }

        private void EnsureCapacity(int bytesToWrite)
        {
            if (bytesToWrite < 0 ||
                bytesToWrite > maximumLength - destination.Length)
            {
                throw new ProviderRequestRejectedException(
                    "Request content exceeds the permitted size.");
            }
        }
    }

    private sealed record HeaderSnapshot(
        string Name,
        string[] Values);

    private sealed record BufferedPayload(
        byte[] Buffer,
        int Length);

    protected override HttpResponseMessage Send(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        throw new ProviderRequestRejectedException(
            "Synchronous provider requests are unsupported.");
    }
}