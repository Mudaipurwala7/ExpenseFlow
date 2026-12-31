using System.Text.Json;
using FluentValidation;

namespace ExpenseFlow.Application.Common;

internal static class ValidationExtensions
{
    /// <summary>
    /// Runs the validator and returns null when valid, otherwise an error keyed by JSON field
    /// path, e.g. <c>lineItems[0].amount</c>.
    /// </summary>
    public static async Task<Error?> CheckAsync<T>(this IValidator<T> validator, T instance, CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(instance, cancellationToken);
        if (result.IsValid) return null;

        return Error.Validation(result.Errors
            .GroupBy(e => ToJsonPath(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()));
    }

    private static string ToJsonPath(string propertyPath) =>
        string.Join('.', propertyPath.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
}
