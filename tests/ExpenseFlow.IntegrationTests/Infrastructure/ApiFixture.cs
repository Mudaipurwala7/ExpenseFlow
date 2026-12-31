using System.Security.Cryptography;
using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Infrastructure.Persistence;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(ApiFixture))]

// Outbox processing and cleanup work on whole tables, and the clock is shared.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace ExpenseFlow.IntegrationTests.Infrastructure;

/// <summary>The real API on an in-memory server, with one temporary SQL Server database per run.</summary>
public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public TestDatabase Database { get; } = new();
    public TestClock Clock { get; } = new();
    public FakeDispatcher Dispatcher { get; } = new();

    public async ValueTask InitializeAsync()
    {
        try
        {
            // Starts the app, which creates, migrates and seeds the database.
            await using var scope = Services.CreateAsyncScope();
            var connected = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetDbConnection().Database;
            if (connected != Database.Name)
            {
                throw new InvalidOperationException($"The API uses database '{connected}' instead of '{Database.Name}'.");
            }
        }
        catch
        {
            await Database.DropAsync();
            throw;
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DropAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // UseSetting takes precedence over appsettings and user-secrets.
        builder.UseSetting("ConnectionStrings:ExpenseFlow", Database.ConnectionString);
        builder.UseSetting("Jwt:SigningKey", _signingKey);
        builder.UseSetting("Jwt:Issuer", "https://tests.expenseflow.local");
        builder.UseSetting("Jwt:Audience", "expenseflow-tests");
        builder.UseSetting("BackgroundWorkers:Enabled", "false");
        builder.UseSetting("BackgroundWorkers:Outbox:DispatchTimeout", "00:00:01");
        builder.UseSetting("BackgroundWorkers:Cleanup:BatchSize", "10");
        builder.UseSetting("Logging:LogLevel:Default", "Critical");
        builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Critical");
        builder.UseSetting("Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command", "Critical");

        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            services.Replace(ServiceDescriptor.Singleton<IOutboxMessageDispatcher>(Dispatcher));
        });
    }

    /// <summary>Runs an action with services from a new scope, as a request would.</summary>
    public async Task<TResult> InScopeAsync<TService, TResult>(Func<TService, Task<TResult>> action)
        where TService : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query) => InScopeAsync(query);

    /// <summary>A client signed in as the given user, without the cost of a password check.</summary>
    public ApiClient ClientFor(User user)
    {
        var token = Services.GetRequiredService<IAccessTokenIssuer>().Issue(user).Value;
        return new ApiClient(CreateClient(), token);
    }

    public ApiClient AnonymousClient() => new(CreateClient(), accessToken: null);
}
