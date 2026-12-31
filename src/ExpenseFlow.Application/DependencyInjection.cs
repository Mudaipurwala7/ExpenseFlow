using ExpenseFlow.Application.Expenses;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseFlow.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IExpenseClaimService, ExpenseClaimService>();
        return services;
    }
}
