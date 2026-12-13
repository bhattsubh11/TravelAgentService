using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Ranking;
using CoupleTravel.AgentService.Workers;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Collection;

// One collection run: ask the fixed questions, read the items, plan more questions, search and read again.
// The Database Service removes repeats, and deletes old items after a successful run.
// Use one instance (one scope) for each run, so the tool and cost limits apply to that run.
public sealed class Collector(ICollectionStore store, AgentToolHarness tools, IGatekeeperAgent gatekeeper,
    NoteExtractorAgent reader, SearchPlannerAgent planner, AiBudget budget, IOptions<CollectionOptions> options,
    TimeProvider clock, ILogger<Collector> logger)
{
    private const int MaxFailuresInRow = 3;
    private const int MaxPlacesPerPlan = 5;
    private const int MaxBatchItems = 8;
    private const int MaxBatchCharacters = 9000;

    // What happened in this run.
    private sealed class Run(CollectionLease lease, int searchLimit)
    {
        public int SearchLimit { get; } = searchLimit;
        public CollectionLease Lease { get; } = lease;
        public HashSet<string> Found { get; } = new(StringComparer.Ordinal);
        public int Searches;
        public bool LiveItems;
        // AiStop ends the AI steps. AiFailed marks a step that failed and was skipped.
        public string? AiStop;
        public bool AiFailed;
        public int AiFailuresInRow;
    }

    // Returns null when the store does not start a run (not due, or another run is active).
    public async Task<CollectionRunView?> RunAsync(CollectionTrigger trigger, IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        var lease = await store.StartAsync(new(trigger, countries.Select(c => c.Code).ToList()), ct);
        return lease is null ? null : await RunAsync(lease, countries, options.Value.MaxSearchesPerRun, ct);
    }

    // A run that the store already started.
    public async Task<CollectionRunView> RunAsync(CollectionLease lease, IReadOnlyList<CountryInfo> countries, int searchLimit,
        CancellationToken ct)
    {
        tools.AllowInvocations(options.Value.MaxToolCallsPerRun);
        var previous = JobCorrelationHandler.Current.Value;
        JobCorrelationHandler.Current.Value = new() { CorrelationId = lease.RunId.ToString("N") };
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CollectionRunId"] = lease.RunId });
        try
        {
            var error = await CollectAsync(new(lease, searchLimit), countries, ct);
            var run = await store.FinishAsync(lease.RunId, new(lease.Token, error is null, error, budget.SpentUsd), ct);
            logger.LogInformation("Collection run {RunId} finished {Status}: {Searches} searches, {Added} new items, {Notes} notes, {Deleted} deleted, {Cost} USD",
                run.RunId, run.Status, run.Searches, run.ItemsAdded, run.NotesAdded, run.ItemsDeleted, run.AiCostUsd);
            return run;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Collection run {RunId} stopped: {ErrorType}", lease.RunId, e.GetType().Name);
            // When this also fails, the lease ends and the next start marks the run as failed. Nothing is deleted.
            return await store.FinishAsync(lease.RunId, new(lease.Token, false, "collection_failed", budget.SpentUsd), ct);
        }
        finally { JobCorrelationHandler.Current.Value = previous; }
    }

    // Returns null on success, else an error code.
    private async Task<string?> CollectAsync(Run run, IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        var year = clock.GetUtcNow().Year;
        var fixedQuestions = countries.Select(c => (c.Code, TrendQuestions.For(c.Name, year))).ToList();
        var error = await SearchAsync(run, fixedQuestions, planned: false, ct);
        await ReadAsync(run, countries, ct);
        // After a failed search, no more searches are spent. The items are stored and read.
        if (error is null)
        {
            var planned = await PlanAsync(run, countries, ct);
            if (planned.Count > 0)
            {
                error = await SearchAsync(run, planned, planned: true, ct);
                await ReadAsync(run, countries, ct);
            }
        }
        return error ?? run.AiStop ?? (run.AiFailed ? "ai_failed" : null)
            ?? (countries.All(c => run.Found.Contains(c.Code)) ? null : "too_little_content");
    }

    private async Task<string?> SearchAsync(Run run, IReadOnlyList<(string Code, IReadOnlyList<string> Questions)> questions,
        bool planned, CancellationToken ct)
    {
        // Question by question, so each country gets searches when the run limit cuts the list.
        var searches = Enumerable.Range(0, questions.Max(q => q.Questions.Count))
            .SelectMany(i => questions.Where(q => i < q.Questions.Count).Select(q => (q.Code, Query: q.Questions[i])))
            .Take(run.SearchLimit - run.Searches);
        var failures = 0;
        var failed = false;
        foreach (var (country, query) in searches)
        {
            run.Searches++;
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
            await store.SaveAsync(run.Lease.RunId, new(run.Lease.Token, country, query, items, planned), ct);
            run.LiveItems |= items.Any(i => !i.IsMock);
            if (items.Count > 0) run.Found.Add(country);
        }
        return failed ? "search_failed" : null;
    }

    // The gatekeeper checks the page text of each batch before the note reader gets it.
    private async Task ReadAsync(Run run, IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        foreach (var country in countries)
        {
            if (run.AiStop is not null) return;
            var items = await store.UnreadAsync(country.Code, options.Value.MaxItemsReadPerCountry, ct);
            foreach (var batch in Batches(items))
            {
                if (run.AiStop is not null) return;
                SaveNotes? notes = null;
                await AiStepAsync(run, "read", country.Code, async () =>
                {
                    var allowed = await gatekeeper.CheckPagesAsync(run.Lease.RunId, batch, ct);
                    var result = allowed.Count > 0 ? await reader.ReadAsync(country, allowed, ct) : new ReadResult([], false);
                    // A mock model must not mark real items as read. A live model reads them later.
                    var read = allowed.Where(i => !result.IsMock || i.IsMock).Select(i => i.ItemId).ToList();
                    var blocked = batch.Except(allowed).Select(i => i.ItemId).ToList();
                    notes = new(run.Lease.Token, country.Code, read, blocked,
                        result.Notes.Where(n => read.Contains(n.ItemId)).ToList());
                });
                if (notes is not null) await store.SaveNotesAsync(run.Lease.RunId, notes, ct);
            }
        }
    }

    // The planner writes questions for each country. The gatekeeper checks all of them once.
    private async Task<IReadOnlyList<(string Code, IReadOnlyList<string> Questions)>> PlanAsync(Run run,
        IReadOnlyList<CountryInfo> countries, CancellationToken ct)
    {
        var perCountry = options.Value.PlannedSearchesPerCountry;
        if (perCountry == 0 || run.Searches >= run.SearchLimit) return [];
        var planned = new List<(string Code, string Question)>();
        foreach (var country in countries)
        {
            if (run.AiStop is not null) return [];
            var knowledge = await store.KnowledgeAsync(country.Code, ct);
            var places = TrendValue.Choose(knowledge.Places, clock.GetUtcNow(), MaxPlacesPerPlan);
            await AiStepAsync(run, "plan", country.Code, async () =>
            {
                var plan = await planner.PlanAsync(country, places, knowledge.PastQuestions, perCountry, ct);
                // Questions of a mock model must not use live searches.
                if (!(plan.IsMock && run.LiveItems)) planned.AddRange(plan.Questions.Select(q => (country.Code, q)));
            });
            // An empty save renews the lease of the run.
            await store.SaveNotesAsync(run.Lease.RunId, new(run.Lease.Token, country.Code, [], [], []), ct);
        }
        if (planned.Count == 0 || run.AiStop is not null) return [];
        IReadOnlyList<string> allowed = [];
        await AiStepAsync(run, "check", "all", async () =>
            allowed = await gatekeeper.CheckQuestionsAsync(run.Lease.RunId, planned.Select(p => p.Question).ToList(), ct));
        return planned.Where(p => allowed.Contains(p.Question)).GroupBy(p => p.Code)
            .Select(g => (g.Key, (IReadOnlyList<string>)g.Select(p => p.Question).ToList())).ToList();
    }

    // A failed AI step is skipped. Three in a row, or a used up limit, end the AI steps.
    private async Task AiStepAsync(Run run, string step, string country, Func<Task> action)
    {
        try { await action(); run.AiFailuresInRow = 0; }
        catch (ToolFailureException e) when (e.Code is "ai_budget" or "tool_limit")
        {
            logger.LogWarning("Collection AI steps stopped: {Reason}", e.Code);
            run.AiStop = e.Code;
        }
        catch (Exception e) when (e is ToolFailureException or ApiException or HttpRequestException or JsonException
            or ValidationException or GatekeeperUnavailableException)
        {
            logger.LogWarning("Collection AI step {Step} failed for {Country}: {ErrorType}", step, country, e.GetType().Name);
            run.AiFailed = true;
            if (++run.AiFailuresInRow == MaxFailuresInRow) run.AiStop = "ai_failed";
        }
    }

    // Small batches, so each prompt and answer stays inside its limit.
    private static IEnumerable<IReadOnlyList<StoredItem>> Batches(IReadOnlyList<StoredItem> items)
    {
        var batch = new List<StoredItem>();
        var characters = 0;
        foreach (var item in items)
        {
            var length = item.Title.Length + item.Snippet.Length;
            if (batch.Count == MaxBatchItems || batch.Count > 0 && characters + length > MaxBatchCharacters)
            {
                yield return batch;
                batch = []; characters = 0;
            }
            batch.Add(item); characters += length;
        }
        if (batch.Count > 0) yield return batch;
    }
}
