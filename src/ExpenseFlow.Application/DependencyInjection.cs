using ExpenseFlow.Application.Auth;
using ExpenseFlow.Application.Expenses;
using ExpenseFlow.Application.Idempotency;
using ExpenseFlow.Application.Reports;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseFlow.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IExpenseClaimService, ExpenseClaimService>();
        services.AddScoped<IdempotencyExecutor>();
        services.AddScoped<IReportService, ReportService>();
        return services;
    }
}
