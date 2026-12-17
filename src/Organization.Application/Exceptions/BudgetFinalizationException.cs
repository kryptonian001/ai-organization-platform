namespace Organization.Application.Exceptions;

public sealed class BudgetFinalizationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
