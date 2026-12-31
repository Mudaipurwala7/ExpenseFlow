using ExpenseFlow.Domain.Enums;
using FluentValidation;

namespace ExpenseFlow.Application.Expenses;

public sealed class CreateExpenseClaimValidator : AbstractValidator<CreateExpenseClaimRequest>
{
    public const int MaxLineItems = 100;

    public CreateExpenseClaimValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.Title).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Title is required.")
            .Must(t => t!.Trim().Length <= 200).WithMessage("Title must be 200 characters or fewer.");

        RuleFor(x => x.Currency).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Currency is required.")
            .Must(c => c!.Trim() is { Length: 3 } code && code.All(char.IsAsciiLetter))
            .WithMessage("Currency must be a 3-letter ISO 4217 code, e.g. USD.");

        RuleFor(x => x.LineItems).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("At least one line item is required.")
            .Must(items => items!.Count <= MaxLineItems)
            .WithMessage($"A claim can have at most {MaxLineItems} line items.");

        // No CascadeMode.Stop here: on a collection it would stop at the first invalid item.
        RuleForEach(x => x.LineItems!)
            .NotNull().WithMessage("Line item cannot be null.")
            .SetValidator(new CreateExpenseLineItemValidator(timeProvider))
            .When(x => x.LineItems is { Count: <= MaxLineItems });
    }
}

public sealed class CreateExpenseLineItemValidator : AbstractValidator<CreateExpenseLineItemRequest>
{
    private const decimal MaxAmount = 1_000_000_000m;

    public CreateExpenseLineItemValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.Category).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Category is required.")
            .Must(c => Enum.IsDefined(c!.Value)).WithMessage("Category is not recognised.");

        RuleFor(x => x.Description).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Description is required.")
            .Must(d => d!.Trim().Length <= 500).WithMessage("Description must be 500 characters or fewer.");

        RuleFor(x => x.Amount).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Amount must be greater than zero.")
            .LessThanOrEqualTo(MaxAmount).WithMessage("Amount must not exceed 1,000,000,000.")
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Amount can have at most 2 decimal places.");

        // One day of slack: clients ahead of UTC may legitimately already be on "tomorrow".
        RuleFor(x => x.ExpenseDate).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Expense date is required.")
            .Must(d => d!.Value <= DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime).AddDays(1))
            .WithMessage("Expense date cannot be in the future.");
    }
}

public sealed class ApproveClaimValidator : AbstractValidator<ApproveClaimRequest>
{
    public ApproveClaimValidator()
    {
        RuleFor(x => x.RowVersion).ValidRowVersion();
        RuleFor(x => x.Comment).MaximumLength(1000).WithMessage("Comment must be 1000 characters or fewer.");
    }
}

public sealed class RejectClaimValidator : AbstractValidator<RejectClaimRequest>
{
    public RejectClaimValidator()
    {
        RuleFor(x => x.RowVersion).ValidRowVersion();
        RuleFor(x => x.Comment).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("A comment is required when rejecting a claim.")
            .MaximumLength(1000).WithMessage("Comment must be 1000 characters or fewer.");
    }
}

internal static class RowVersionRules
{
    private const int RowVersionBytes = 8;

    public static void ValidRowVersion<T>(this IRuleBuilderInitial<T, string?> rule) => rule
        .Cascade(CascadeMode.Stop)
        .NotEmpty().WithMessage("Row version is required.")
        .Must(IsRowVersion).WithMessage("Row version must be the base64 value returned with the claim.");

    private static bool IsRowVersion(string? value)
    {
        Span<byte> buffer = stackalloc byte[RowVersionBytes];
        return Convert.TryFromBase64String(value!, buffer, out var written) && written == RowVersionBytes;
    }
}
