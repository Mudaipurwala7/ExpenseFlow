namespace ExpenseFlow.Domain.Exceptions;

/// <summary>Thrown when an operation would violate a domain invariant.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>The claim's current status does not allow the requested transition.</summary>
public sealed class InvalidStateTransitionException(string message) : DomainException(message);

/// <summary>The acting user is not allowed to perform this action on this claim.</summary>
public sealed class ForbiddenActionException(string message) : DomainException(message);
