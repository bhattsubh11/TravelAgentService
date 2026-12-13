using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Workers;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Collection;

// Mock research reads no stored content, so it never waits.
public sealed class FixtureCountryData : ICountryData
{
    public Task<string?> EnsureAsync(string country, Func<Task> onWait, CancellationToken ct) => Task.FromResult<string?>(null);
}

// Stored research: a country with no data, or old data, is collected before the job ranks it.
public sealed class StoredCountryData(ICollectionStore store, CountryCollections collections, JobContext job,
    IOptions<CollectionOptions> options) : ICountryData
{
    public async Task<string?> EnsureAsync(string country, Func<Task> onWait, CancellationToken ct)
    {
        var info = options.Value.AllCountries.FirstOrDefault(c => c.Code == country);
        if (info is null) return null;
        var plan = await store.CountryDataAsync(new(country), ct);
        if (plan.State is not (CountryDataState.Start or CountryDataState.Running)) return CountryCollections.Failure(plan.State);
        await onWait();
        job.StartWait();
        // A cancelled job stops its wait. The collection continues.
        try { return await collections.CollectAsync(info).WaitAsync(ct); }
        finally { job.EndWait(); }
    }
}
