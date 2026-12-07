namespace Organization.Application.Exceptions;

public sealed class UsageRecordingException(
    string message,
    Exception innerException)
    : Exception(message, innerException);