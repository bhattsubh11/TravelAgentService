using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Workers;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Collection;

// One collection run: search, remove repeats, save. The Database Service deletes old items after a successful run.
// Use one instance (one scope) for each run, so the tool limits apply to that run.
public sealed class Collector(ICollectionStore store, AgentToolHarness tools, IOptions<CollectionOptions> options,
    TimeProvider clock, ILogger<Collector> logger)
{
    private const int MaxFailuresInRow = 3;

    // Returns null when the store does not start a run (not due, or another run is active).
    public async Task<CollectionRunView?> RunAsync(CollectionTrigger trigger, IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        var lease = await store.StartAsync(new(trigger, countries.Select(c => c.Code).ToList()), ct);
        if (lease is null) return null;
        var previous = JobCorrelationHandler.Current.Value;
        JobCorrelationHandler.Current.Value = new() { CorrelationId = lease.RunId.ToString("N") };
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CollectionRunId"] = lease.RunId });
        try
        {
            var error = await CollectAsync(lease, countries, ct);
            var run = await store.FinishAsync(lease.RunId, new(lease.Token, error is null, error), ct);
            logger.LogInformation("Collection run {RunId} finished {Status}: {Searches} searches, {Added} new items, {Deleted} deleted",
                run.RunId, run.Status, run.Searches, run.ItemsAdded, run.ItemsDeleted);
            return run;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Collection run {RunId} stopped: {ErrorType}", lease.RunId, e.GetType().Name);
            // When this also fails, the lease ends and the next start marks the run as failed. Nothing is deleted.
            return await store.FinishAsync(lease.RunId, new(lease.Token, false, "collection_failed"), ct);
        }
        finally { JobCorrelationHandler.Current.Value = previous; }
    }

    // Returns null on success, else an error code.
    private async Task<string?> CollectAsync(CollectionLease lease, IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        var year = clock.GetUtcNow().Year;
        var questions = countries.Select(c => (c.Code, Questions: TrendQuestions.For(c.Name, year))).ToList();
        // Question by question, so each country gets searches when the run limit cuts the list.
        var searches = Enumerable.Range(0, questions.Max(q => q.Questions.Count))
            .SelectMany(i => questions.Where(q => i < q.Questions.Count).Select(q => (q.Code, Query: q.Questions[i])))
            .Take(options.Value.MaxSearchesPerRun);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var failures = 0;
        var failed = false;
        foreach (var (country, query) in searches)
        {
            WebSearchResponse response;
            try
            {
                response = await tools.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search",
                    new(query, options.Value.ResultsPerSearch), ct);
            }
            catch (ToolFailureException e) when (e.Code == "search_budget") { return e.Code; }
            catch (Exception e) when (e is ToolFailureException or ApiException or HttpRequestException)
            {
                logger.LogWarning("Collection search failed for {Country}: {ErrorType}", country, e.GetType().Name);
                failed = true;
                if (++failures == MaxFailuresInRow) break;
                continue;
            }
            failures = 0;
            var items = SearchHits.ToItems(response.Hits);
            await store.SaveAsync(lease.RunId, new(lease.Token, country, query, items), ct);
            if (items.Count > 0) found.Add(country);
        }
        if (failed) return "search_failed";
        return countries.All(c => found.Contains(c.Code)) ? null : "too_little_content";
    }
}
