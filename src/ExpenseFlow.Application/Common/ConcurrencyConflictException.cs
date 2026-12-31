namespace ExpenseFlow.Application.Common;

/// <summary>A row changed between being read by the caller and being saved.</summary>
public sealed class ConcurrencyConflictException(Exception innerException)
    : Exception("The record was changed by someone else.", innerException);
