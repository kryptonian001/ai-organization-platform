namespace Organization.Application.Exceptions;

public sealed class ExecutionBusyException()
    : InvalidOperationException(
        "Another organizational execution is active.");