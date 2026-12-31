namespace ExpenseFlow.Domain.Exceptions;

/// <summary>Thrown when an operation would violate a domain invariant.</summary>
public sealed class DomainException(string message) : Exception(message);
