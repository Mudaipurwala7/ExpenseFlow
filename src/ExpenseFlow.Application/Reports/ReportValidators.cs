using ExpenseFlow.Domain.Enums;
using FluentValidation;

namespace ExpenseFlow.Application.Reports;

public sealed class DepartmentSpendQueryValidator : AbstractValidator<DepartmentSpendQuery>
{
    public DepartmentSpendQueryValidator()
    {
        RuleFor(x => x.Year).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Year is required.")
            .InclusiveBetween(2000, 2100).WithMessage("Year must be between 2000 and 2100.");

        RuleFor(x => x.Month).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Month is required.")
            .InclusiveBetween(1, 12).WithMessage("Month must be between 1 and 12.");

        RuleFor(x => x.Currency)
            .Must(c => c!.Trim() is { Length: 3 } code && code.All(char.IsAsciiLetter))
            .When(x => x.Currency is not null)
            .WithMessage("Currency must be a 3-letter ISO 4217 code, e.g. USD.");
    }
}

public sealed class AgingQueueQueryValidator : AbstractValidator<AgingQueueQuery>
{
    public AgingQueueQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(s => s is null or ExpenseStatus.Submitted or ExpenseStatus.ManagerApproved)
            .WithMessage("Status must be Submitted or ManagerApproved.");
    }
}
