using System.Collections.Concurrent;
using CoupleTravel.AgentService.Application;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Collection;

// Collections that research jobs ask for. Jobs that need the same country share one collection.
// A collection does not belong to a job: it finishes and is stored when the job is cancelled or ends.
public sealed class CountryCollections(IServiceScopeFactory scopes, IOptions<CollectionOptions> options,
    IHostApplicationLifetime lifetime, ILogger<CountryCollections> logger)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> running = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim slots = new(options.Value.MaxNewCountryRuns);

    // Null: the stored content is new enough. Else: the job error code that tells why it is not.
    public Task<string?> CollectAsync(CountryInfo country) =>
        running.GetOrAdd(country.Code, _ => new(() => Task.Run(() => RunAsync(country)))).Value;

    private async Task<string?> RunAsync(CountryInfo country)
    {
        var stop = lifetime.ApplicationStopping;
        try
        {
            while (true)
            {
                await slots.WaitAsync(stop);
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var store = scope.ServiceProvider.GetRequiredService<ICollectionStore>();
                    var plan = await store.CountryDataAsync(new(country.Code, Start: true), stop);
                    if (plan.State == CountryDataState.Start)
                    {
                        var run = await scope.ServiceProvider.GetRequiredService<Collector>()
                            .RunAsync(plan.Lease!, [country], options.Value.MaxSearchesPerNewCountry, stop);
                        return Failure(run.ErrorCode);
                    }
                    if (plan.State != CountryDataState.Running) return Failure(plan.State);
                }
                finally { slots.Release(); }
                // Another run collects this country. It does not use one of the slots.
                await Task.Delay(TimeSpan.FromSeconds(options.Value.RunningCheckSeconds), stop);
            }
        }
        catch (Exception e)
        {
            logger.LogWarning("Collection for {Country} did not finish: {ErrorType}", country.Code, e.GetType().Name);
            return "collection_failed";
        }
        finally { running.TryRemove(country.Code, out _); }
    }

    // The job error code for a state that starts no run. Fresh and Start have none.
    public static string? Failure(CountryDataState state) => state switch
    {
        // The last attempt found too little.
        CountryDataState.Recent => "too_little_content",
        CountryDataState.DailyLimit => "new_country_limit",
        CountryDataState.SearchBudget => "search_budget",
        _ => null
    };

    private static string? Failure(string? runError) => runError switch
    {
        null or "too_little_content" or "search_budget" => runError,
        _ => "collection_failed"
    };
}
