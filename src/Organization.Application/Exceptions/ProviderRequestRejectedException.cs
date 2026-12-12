namespace Organization.Application.Exceptions;

public sealed class ProviderRequestRejectedException(
    string reason)
    : InvalidOperationException(
        $"Provider request rejected: {reason}")
{
    public string Reason { get; } = reason;
}