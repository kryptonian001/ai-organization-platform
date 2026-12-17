using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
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
    private readonly IBudgetReservationService _budgetReservationService;
    private readonly IUsageExecutionContext _executionContext;

    public OpenAIRequestGateHandler(
        IProviderRequestAuthorizationContext authorizationContext,
        OpenAIRequestValidator validator,
        HttpMessageHandler innerHandler,
        IProviderRequestPolicyEvaluator policyEvaluator,
        InputTokenBoundPolicyEvaluator inputTokenBoundPolicyEvaluator,
        IBudgetReservationService budgetReservationService,
        IUsageExecutionContext executionContext)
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
        ArgumentNullException.ThrowIfNull(budgetReservationService);
        ArgumentNullException.ThrowIfNull(executionContext);

        _authorizationContext = authorizationContext;
        _validator = validator;
        _policyEvaluator = policyEvaluator;
        _inputTokenBoundPolicyEvaluator = inputTokenBoundPolicyEvaluator;
        _budgetReservationService = budgetReservationService;
        _executionContext = executionContext;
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
        if (!acceptedInputTokenBound.IsVerified ||
            acceptedInputTokenBound.MaximumInputTokens is not > 0)
        {
            throw new ProviderRequestRejectedException(
                "A verified positive input-token maximum is required.");
        }

        var execution = _executionContext.GetCurrentSnapshot();
        cancellationToken.ThrowIfCancellationRequested();
        _policyEvaluator.Validate(authorization);
        if (_authorizationContext.Current != authorization)
        {
            throw new ProviderRequestRejectedException(
                "Request authorization is no longer active.");
        }

        var reservation = _budgetReservationService.Reserve(
            authorization,
            acceptedInputTokenBound,
            execution);
        if (!reservation.Created || reservation.OwnerHandle is null)
        {
            throw new ProviderRequestRejectedException(
                "Financial reservation was not created.");
        }

        var owner = reservation.OwnerHandle;
        owner.EnsureValid();
        if (owner.RequestId != authorization.RequestId ||
            reservation.ReservationId != owner.ReservationId)
        {
            throw new ProviderRequestRejectedException(
                "Financial reservation ownership does not match the request.");
        }

        var consumptionAttempted = false;
        var consumptionRecorded = false;
        var dispatchAuthorizationAttempted = false;
        var dispatchCommitted = false;
        var terminalInvocationEntered = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _policyEvaluator.Validate(authorization);
            if (_authorizationContext.Current != authorization)
            {
                throw new ProviderRequestRejectedException(
                    "Request authorization is no longer active.");
            }

            if (!_budgetReservationService.BindAuthorizationToReservation(
                authorization.RequestId,
                owner))
            {
                throw new ProviderRequestRejectedException(
                    "Reservation owner could not be bound to authorization.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            _policyEvaluator.Validate(authorization);
            consumptionAttempted = true;
            if (!_budgetReservationService.ConsumeAuthorization(
                authorization.RequestId,
                owner))
            {
                throw new ProviderRequestRejectedException(
                    "Reservation-bound authorization consumption was not committed.");
            }
            consumptionRecorded = true;

            cancellationToken.ThrowIfCancellationRequested();
            _policyEvaluator.Validate(authorization);
            dispatchAuthorizationAttempted = true;
            var dispatch = _budgetReservationService.AuthorizeFirstDispatch(owner);
            dispatchCommitted = dispatch.MayTransmit;
            if (!dispatch.MayTransmit ||
                dispatch.RequestId != authorization.RequestId ||
                dispatch.ReservationId != owner.ReservationId)
            {
                throw new ProviderRequestRejectedException(
                    "Committed first-dispatch authorization is unavailable.");
            }

            terminalInvocationEntered = true;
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
        catch (Exception exception)
        {
            if (!dispatchAuthorizationAttempted &&
                !dispatchCommitted &&
                !terminalInvocationEntered &&
                (!consumptionAttempted || consumptionRecorded))
            {
                var phase = consumptionRecorded
                    ? "after-consumption-before-dispatch"
                    : "before-consumption";
                try
                {
                    var release = _budgetReservationService.ReleaseConfirmedNoDispatch(
                        owner,
                        $"provider-gate:{phase}:confirmed-no-send");
                    if (!release.Succeeded)
                    {
                        Trace.TraceError(
                            "Pre-dispatch reservation release failed for request {0}; disposition {1}.",
                            authorization.RequestId,
                            release.Disposition);
                    }
                }
                catch (Exception cleanupException)
                {
                    Trace.TraceError(
                        "Pre-dispatch reservation cleanup failed for request {0}; primary {1}; cleanup {2}.",
                        authorization.RequestId,
                        exception.GetType().Name,
                        cleanupException.GetType().Name);
                }
            }

            throw;
        }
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