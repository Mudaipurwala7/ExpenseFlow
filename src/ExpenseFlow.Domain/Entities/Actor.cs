using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Domain.Entities;

/// <summary>The user performing an action, reduced to what authorization rules need.</summary>
public readonly record struct Actor(Guid UserId, UserRole Role, Guid DepartmentId);
