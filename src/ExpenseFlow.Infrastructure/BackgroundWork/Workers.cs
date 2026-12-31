using ExpenseFlow.Application.BackgroundWork;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseFlow.Infrastructure.BackgroundWork;

/// <summary>Runs a unit of work in its own scope, over and over, until the host stops.</summary>
internal abstract class PeriodicWorker(
    IServiceScopeFactory scopes,
    IOptions<BackgroundWorkerOptions> options,
    ILogger logger) : BackgroundService
{
    protected BackgroundWorkerOptions Options { get; } = options.Value;

    protected abstract TimeSpan Interval { get; }

    /// <returns>True when more work is waiting and the next run should follow immediately.</returns>
    protected abstract Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Options.Enabled)
        {
            logger.LogInformation("{Worker} is disabled.", GetType().Name);
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (!await TryRunOnceAsync(stoppingToken)) await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task<bool> TryRunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await RunOnceAsync(scope.ServiceProvider, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // An exception that escapes would stop the whole API, e.g. during a short database outage.
            logger.LogError(exception, "{Worker} failed; trying again in {Interval}.", GetType().Name, Interval);
            return false;
        }
    }
}

internal sealed class OutboxProcessorService(
    IServiceScopeFactory scopes,
    IOptions<BackgroundWorkerOptions> options,
    ILogger<OutboxProcessorService> logger) : PeriodicWorker(scopes, options, logger)
{
    protected override TimeSpan Interval => Options.Outbox.PollingInterval;

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var claimed = await services.GetRequiredService<IOutboxBatchProcessor>().ProcessNextBatchAsync(cancellationToken);
        return claimed == Options.Outbox.BatchSize;
    }
}

internal sealed class ExpiredDataCleanupService(
    IServiceScopeFactory scopes,
    IOptions<BackgroundWorkerOptions> options,
    ILogger<ExpiredDataCleanupService> logger) : PeriodicWorker(scopes, options, logger)
{
    protected override TimeSpan Interval => Options.Cleanup.Interval;

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<IExpiredDataCleaner>().CleanupOnceAsync(cancellationToken);
        return false;
    }
}
