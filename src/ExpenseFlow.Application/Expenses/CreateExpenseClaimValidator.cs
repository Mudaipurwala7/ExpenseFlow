namespace ExpenseFlow.Application.Expenses;

/// <summary>Field-level validation for <see cref="CreateExpenseClaimRequest"/>.</summary>
public static class CreateExpenseClaimValidator
{
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 500;
    public const int MaxLineItems = 100;
    public const decimal MaxLineItemAmount = 1_000_000_000m;

    /// <summary>Returns errors keyed by JSON field path; empty when the request is valid.</summary>
    public static Dictionary<string, string[]> Validate(CreateExpenseClaimRequest request, DateOnly todayUtc)
    {
        var errors = new Dictionary<string, List<string>>();
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list)) errors[field] = list = [];
            list.Add(message);
        }

        if (request.SubmittedByUserId == Guid.Empty)
            Add("submittedByUserId", "Submitting user is required.");

        if (string.IsNullOrWhiteSpace(request.Title))
            Add("title", "Title is required.");
        else if (request.Title.Trim().Length > MaxTitleLength)
            Add("title", $"Title must be {MaxTitleLength} characters or fewer.");

        var currency = request.Currency?.Trim();
        if (string.IsNullOrEmpty(currency))
            Add("currency", "Currency is required.");
        else if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
            Add("currency", "Currency must be a 3-letter ISO 4217 code, e.g. USD.");

        var items = request.LineItems;
        if (items is null || items.Count == 0)
        {
            Add("lineItems", "At least one line item is required.");
        }
        else if (items.Count > MaxLineItems)
        {
            Add("lineItems", $"A claim can have at most {MaxLineItems} line items.");
        }
        else
        {
            // Clients ahead of UTC may legitimately be on "tomorrow".
            var latestAllowedDate = todayUtc.AddDays(1);

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var prefix = $"lineItems[{i}]";

                if (item is null)
                {
                    Add(prefix, "Line item cannot be null.");
                    continue;
                }

                if (item.Category is null)
                    Add($"{prefix}.category", "Category is required.");
                else if (!Enum.IsDefined(item.Category.Value))
                    Add($"{prefix}.category", "Category is not recognised.");

                if (string.IsNullOrWhiteSpace(item.Description))
                    Add($"{prefix}.description", "Description is required.");
                else if (item.Description.Trim().Length > MaxDescriptionLength)
                    Add($"{prefix}.description", $"Description must be {MaxDescriptionLength} characters or fewer.");

                if (item.Amount <= 0)
                    Add($"{prefix}.amount", "Amount must be greater than zero.");
                else if (item.Amount > MaxLineItemAmount)
                    Add($"{prefix}.amount", $"Amount must not exceed {MaxLineItemAmount:N0}.");
                else if (decimal.Round(item.Amount, 2) != item.Amount)
                    Add($"{prefix}.amount", "Amount can have at most 2 decimal places.");

                if (item.ExpenseDate is null)
                    Add($"{prefix}.expenseDate", "Expense date is required.");
                else if (item.ExpenseDate.Value > latestAllowedDate)
                    Add($"{prefix}.expenseDate", "Expense date cannot be in the future.");
            }
        }

        return errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }
}
