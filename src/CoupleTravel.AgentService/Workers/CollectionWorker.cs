using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Collection;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Workers;

// Asks at intervals for the weekly run. The Database Service decides whether it is due, so a restart starts no extra run.
public sealed class CollectionWorker(IServiceScopeFactory scopes, IOptions<CollectionOptions> options,
    ILogger<CollectionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.CheckMinutes));
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<Collector>()
                        .RunAsync(CollectionTrigger.Weekly, options.Value.Countries, stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                { logger.LogWarning("Weekly collection failed: {ErrorType}", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
