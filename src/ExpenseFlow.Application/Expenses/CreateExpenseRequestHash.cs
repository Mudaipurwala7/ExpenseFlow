using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace ExpenseFlow.Application.Expenses;

/// <summary>
/// Fingerprint of a validated create request, built from the values that would be stored. JSON
/// formatting, currency case and trailing zeros do not change it; line item order does.
/// </summary>
internal static class CreateExpenseRequestHash
{
    public static string Compute(CreateExpenseClaimRequest request)
    {
        var canonical = new
        {
            Version = 1,
            Title = request.Title!.Trim(),
            Currency = request.Currency!.Trim().ToUpperInvariant(),
            LineItems = request.LineItems!.Select(i => new
            {
                Category = i.Category!.Value.ToString(),
                Description = i.Description!.Trim(),
                Amount = i.Amount.ToString("0.##", CultureInfo.InvariantCulture),
                ExpenseDate = i.ExpenseDate!.Value.ToString("O", CultureInfo.InvariantCulture),
            }),
        };

        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }
}
