using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Expenses;

/// <summary>
/// Which claims a user may read. A null property means "no restriction on this column".
/// The list query and the single-claim check both use it, so they cannot drift apart.
/// </summary>
public sealed record ClaimReadScope(Guid? SubmittedByUserId, Guid? DepartmentId)
{
    public static ClaimReadScope For(Actor actor) => actor.Role switch
    {
        UserRole.FinanceAdmin => new(null, null),
        UserRole.Manager => new(null, actor.DepartmentId),
        _ => new(actor.UserId, null),
    };

    public bool Includes(Guid submittedByUserId, Guid departmentId) =>
        (SubmittedByUserId is null || SubmittedByUserId == submittedByUserId) &&
        (DepartmentId is null || DepartmentId == departmentId);
}
