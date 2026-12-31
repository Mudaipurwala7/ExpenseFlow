using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Application.Idempotency;
using ExpenseFlow.Application.Reports;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Infrastructure.BackgroundWork;
using ExpenseFlow.Infrastructure.Cleanup;
using ExpenseFlow.Infrastructure.Idempotency;
using ExpenseFlow.Infrastructure.Outbox;
using ExpenseFlow.Infrastructure.Persistence;
using ExpenseFlow.Infrastructure.Persistence.Repositories;
using ExpenseFlow.Infrastructure.Reporting;
using ExpenseFlow.Infrastructure.Security;
using ExpenseFlow.Infrastructure.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ExpenseFlow.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ExpenseFlow";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. For local development run: " +
                $"dotnet user-secrets set \"ConnectionStrings:{ConnectionStringName}\" \"<connection string>\" " +
                "--project src/ExpenseFlow.Api (see README).");
        }

        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IExpenseClaimRepository, ExpenseClaimRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IExpenseClaimReadStore, ExpenseClaimReadStore>();
        services.AddScoped<IReferenceNumberGenerator, ReferenceNumberGenerator>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddSingleton<IDbConnectionFactory>(new SqlConnectionFactory(connectionString));
        services.AddScoped<IReportingReadStore, ReportingReadStore>();
        services.AddScoped<DevDataSeeder>();

        // Checked at start-up, so a missing or short key fails there and not on the first login.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddSingleton<IPasswordService, PasswordService>();

        services.AddOptions<BackgroundWorkerOptions>()
            .Bind(configuration.GetSection(BackgroundWorkerOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IOutboxMessageDispatcher, LoggingOutboxDispatcher>();
        services.AddScoped<IOutboxBatchProcessor, OutboxBatchProcessor>();
        services.AddScoped<IExpiredDataCleaner, ExpiredDataCleaner>();
        services.AddHostedService<OutboxProcessorService>();
        services.AddHostedService<ExpiredDataCleanupService>();

        // Opens a real connection to SQL Server on every probe.
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("sqlserver");

        return services;
    }

    /// <summary>Applies pending migrations and inserts sample data. Development only.</summary>
    public static async Task MigrateAndSeedDevelopmentDataAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<DevDataSeeder>().SeedAsync(cancellationToken);
    }
}
