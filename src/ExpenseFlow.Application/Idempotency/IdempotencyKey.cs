using ExpenseFlow.Application.Common;

namespace ExpenseFlow.Application.Idempotency;

/// <summary>Rules for the <c>Idempotency-Key</c> request header.</summary>
public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotency-Replayed";
    public const int MaxLength = 128;

    /// <summary>Returns the trimmed key, or a field-keyed validation error.</summary>
    public static Result<string> Parse(IReadOnlyList<string?> headerValues)
    {
        if (headerValues.Count > 1)
            return Error.Validation(HeaderName, "Send the Idempotency-Key header only once.");

        var key = headerValues.Count == 0 ? "" : headerValues[0]?.Trim() ?? "";

        return key.Length is > 0 and <= MaxLength
            ? key
            : Error.Validation(HeaderName, $"Idempotency-Key must be 1 to {MaxLength} characters and not blank.");
    }
}
