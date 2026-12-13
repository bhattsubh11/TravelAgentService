using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Collection;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Ranking;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class CollectorTests
{
    private static readonly CountryInfo[] Two = [new("TH", "Thailand"), new("NP", "Nepal")];

    [Fact]
    public async Task RunStoresItemsAndSucceeds()
    {
        var store = new Store();
        var search = new Search();
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal(CollectionStatus.Succeeded, run!.Status);
        Assert.Equal(10, store.Saved.Count);
        Assert.Equal(["TH", "NP"], store.Saved.Take(2).Select(s => s.Country));
        Assert.All(store.Saved, s => Assert.NotEmpty(s.Items));
        // Mock searches are given back, so they do not count for the month.
        Assert.Equal((10, 10), (search.Reserved, search.Released));
    }

    [Fact]
    public async Task FailedSearchesFailTheRunAndStopAfterThreeInARow()
    {
        var store = new Store();
        var search = new Search { Fail = true };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal(CollectionStatus.Failed, run!.Status);
        Assert.Equal("search_failed", run.ErrorCode);
        Assert.Equal(3, search.Calls);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task UsedUpMonthStopsTheRunBeforeTheProviderCall()
    {
        var search = new Search { Limit = 2, Live = true };
        var run = await Collector(new Store(), search).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal("search_budget", run!.ErrorCode);
        Assert.Equal(2, search.Calls);
        Assert.Equal(0, search.Released);
    }

    [Fact]
    public async Task CountryWithoutContentFailsTheRun()
    {
        var search = new Search { EmptyFor = "Nepal" };
        var run = await Collector(new Store(), search).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal("too_little_content", run!.ErrorCode);
    }

    [Fact]
    public async Task RunLimitCapsTheSearchesAndStillReachesEachCountry()
    {
        var store = new Store();
        await Collector(store, new Search(), maxSearches: 3).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal(["TH", "NP", "TH"], store.Saved.Select(s => s.Country));
    }

    [Fact]
    public async Task NoRunMeansNoSearch()
    {
        var search = new Search();
        Assert.Null(await Collector(new Store { Due = false }, search).RunAsync(CollectionTrigger.Weekly, Two, default));
        Assert.Equal(0, search.Calls);
    }

    [Fact]
    public void RepeatsAndFeedPagesAreRemoved()
    {
        WebSearchHit Hit(string url, string title = "Ten quiet places to visit in Thailand") => new(title, url, "text", null, false);
        var items = SearchHits.ToItems(
        [
            Hit("https://www.example.org/thailand/?utm_source=x&b=2&a=1#top"),
            Hit("http://example.org/thailand?a=1&b=2"),
            Hit("https://example.org/copy-of-the-same-article"),
            Hit("https://example.org/thailand/comments/feed/", "Comments on Thailand"),
            Hit("https://example.org/sitemap.xml", "Sitemap"),
            Hit("ftp://example.org/file", "File"),
            Hit("https://example.org/one", "Home"),
            Hit("https://example.org/two", "Home"),
            Hit("https://other.example/thailand")
        ]);
        Assert.Equal(["https://www.example.org/thailand/?b=2&a=1", "https://example.org/one", "https://example.org/two",
            "https://other.example/thailand"], items.Select(i => i.Url));
        Assert.Equal("example.org/thailand?a=1&b=2", items[0].UrlKey);
        Assert.Null(items[1].TitleKey);
    }

    [Fact]
    public void WeeklyGroupIsPartOfTheCountryListAndHasNoExcludedCountry()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CoupleTravel.sln"))) root = root.Parent;
        JsonElement Read(string service) => JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root!.FullName, "src", service, "appsettings.json"))).RootElement;
        static List<string> Codes(JsonElement list) => list.EnumerateArray().Select(c => c.GetProperty("Code").GetString()!).ToList();
        var business = Read("CoupleTravel.BusinessService").GetProperty("Countries");
        var weekly = Codes(Read("CoupleTravel.AgentService").GetProperty("Collection").GetProperty("Countries"));
        var excluded = business.GetProperty("Excluded").EnumerateArray().Select(c => c.GetString()!).ToList();
        Assert.Equal(["IN", "TH", "AE", "MY", "SG", "VN", "MV", "LK", "JP", "ID", "NP"], weekly);
        Assert.Empty(weekly.Except(Codes(business.GetProperty("Collectable"))));
        Assert.Empty(Codes(business.GetProperty("Collectable")).Intersect(excluded));
        Assert.Equal(11, excluded.Count);
        // The Agent Service can name each country that the website offers.
        var other = Codes(Read("CoupleTravel.AgentService").GetProperty("Collection").GetProperty("OtherCountries"));
        Assert.Equal(Codes(business.GetProperty("Collectable")).Order(), weekly.Concat(other).Order());
    }

    [Fact]
    public async Task ManualRunEndpointRunsTheNamedCountryAndRefusesOthers()
    {
        var store = new Store();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Worker:Enabled"] = "false" }));
            var search = new Search();
            b.ConfigureTestServices(s => s.AddSingleton<ICollectionStore>(store)
                .AddSingleton<ISearchBudget>(search).AddSingleton<IExternalGatewayClient>(search));
        });
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/internal/v1/collection/runs", new ManualCollectionRequest(["TH"]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(5, store.Saved.Count);
        Assert.All(store.Saved, s => Assert.Equal("TH", s.Country));
        var unknown = await client.PostAsJsonAsync("/internal/v1/collection/runs", new ManualCollectionRequest(["FR"]));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        store.Due = false;
        var busy = await client.PostAsJsonAsync("/internal/v1/collection/runs", new ManualCollectionRequest());
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
    }

    private static Collector Collector(Store store, Search search, int maxSearches = 100, decimal maxUsd = 0.50m)
    {
        var budget = new AiBudget(Options.Create(new AiOptions { MaxUsdPerRun = maxUsd }));
        var harness = new AgentToolHarness(
            [
                new WebSearchTool(new WebResearchService(search, search)),
                new LlmTool("llm.guard", "test", search, budget),
                new LlmTool("llm.plan", "test", search, budget),
                new LlmTool("llm.extract", "test", search, budget)
            ],
            Options.Create(new ToolOptions()), Options.Create(new AgentConcurrency()), NullLogger<AgentToolHarness>.Instance);
        return new(store, harness, new GatekeeperAgent(harness, NullLogger<GatekeeperAgent>.Instance),
            new NoteExtractorAgent(harness, NullLogger<NoteExtractorAgent>.Instance), new SearchPlannerAgent(harness, TimeProvider.System),
            budget, Options.Create(new CollectionOptions { MaxSearchesPerRun = maxSearches }),
            TimeProvider.System, NullLogger<Collector>.Instance);
    }

    [Fact]
    public async Task NotesPointToStoredItemsAndInventedPlacesAreRejected()
    {
        var store = new Store();
        // "question" stands in each result title. "Atlantis" stands in none.
        var search = new Search { Notes = r => Note(r, "Question", "Atlantis", "Thailand") };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two[..1], default);
        Assert.Equal(CollectionStatus.Succeeded, run!.Status);
        Assert.Equal(5, store.Notes.Count);
        Assert.Equal(5, store.Notes.Select(n => n.ItemId).Distinct().Count());
        Assert.All(store.Notes, n =>
        {
            Assert.Equal(("Question", "question", 0.8, 40m), (n.Place, n.PlaceKey, n.Romance, n.DailyCostUsd));
            Assert.Equal(["beach"], n.Tags);
            Assert.Equal([1, 12], n.Months);
            Assert.True(n.IsMock);
        });
        Assert.Equal(0, store.Unread);
    }

    [Fact]
    public async Task BlockedPagesNeverReachTheNoteReader()
    {
        var store = new Store();
        var search = new Search { Verdicts = r => Verdict(r, text => !text.Contains("number 1 ", StringComparison.Ordinal)) };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two[..1], default);
        Assert.Equal(CollectionStatus.Succeeded, run!.Status);
        Assert.Single(store.Blocked);
        var read = search.AiCalls.Where(c => c.Schema!.Name == "place_notes").ToList();
        Assert.NotEmpty(read);
        Assert.All(read, c => Assert.DoesNotContain("number 1 ", c.Prompt));
    }

    [Fact]
    public async Task PlannedQuestionsAreCheckedOnceAndSearched()
    {
        var store = new Store { PastQuestions = { "Old question about Thailand" } };
        var search = new Search
        {
            Questions =
            [
                "Costs on Thailand islands", "Old question about Thailand", "Best pizza in Rome",
                "Nepal and Thailand www.example.com", "Thailand food for vegetarians", "Thailand weapons guide"
            ],
            Verdicts = r => Verdict(r, text => !text.Contains("weapons", StringComparison.Ordinal))
        };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two[..1], default);
        Assert.Equal(CollectionStatus.Succeeded, run!.Status);
        // The planner gives at most four questions. The past one, the off-topic one, and the link one go out.
        Assert.Equal(["Costs on Thailand islands", "Thailand food for vegetarians"],
            store.Saved.Where(s => s.Planned).Select(s => s.Query));
        Assert.Equal(1, search.AiCalls.Count(c => c.Prompt.Contains("\"kind\":\"question\"", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AiWithoutAnAnswerFailsTheRunAndLeavesItemsUnread()
    {
        var store = new Store();
        var search = new Search { Verdicts = _ => throw new HttpRequestException("down") };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal((CollectionStatus.Failed, "ai_failed"), (run!.Status, run.ErrorCode));
        Assert.Equal(10, store.Saved.Count);
        Assert.Equal(10, store.Unread);
        Assert.Equal(0, search.CallsFor("place_notes"));
    }

    [Fact]
    public async Task CostLimitStopsTheAiCallsAndTheRunReportsItsCost()
    {
        var store = new Store();
        var search = new Search();
        var run = await Collector(store, search, maxUsd: 0).RunAsync(CollectionTrigger.Manual, Two, default);
        Assert.Equal("ai_budget", run!.ErrorCode);
        Assert.Empty(search.AiCalls);
        var live = new Store();
        var paid = new Search { LiveAi = true, Live = true };
        var cost = await Collector(live, paid).RunAsync(CollectionTrigger.Manual, Two[..1], default);
        // Listed prices: 0.10 USD input and 0.50 USD output for each million tokens.
        Assert.Equal(Math.Ceiling(paid.AiCalls.Count * 0.00015m * 10000) / 10000, cost!.AiCostUsd);
    }

    [Fact]
    public async Task MockModelDoesNotReadLiveItemsOrSpendLiveSearches()
    {
        var store = new Store();
        var search = new Search { Live = true, Questions = ["Costs on Thailand islands"], Notes = r => Note(r, "Question") };
        var run = await Collector(store, search).RunAsync(CollectionTrigger.Manual, Two[..1], default);
        Assert.Equal(CollectionStatus.Succeeded, run!.Status);
        Assert.Empty(store.Notes);
        Assert.Equal(5, store.Unread);
        Assert.Equal(5, search.Calls);
    }

    [Theory]
    [InlineData("Koh Samui", true)]
    [InlineData("koh  SAMUI", true)]
    [InlineData("Hoi An", true)]
    [InlineData("Samu", false)]
    [InlineData("Koh Phangan", false)]
    [InlineData("Thailand", false)]
    [InlineData("samui.com", false)]
    [InlineData("<Koh Samui>", false)]
    public async Task OnlyAPlaceThatTheTextNamesIsKept(string place, bool kept)
    {
        var search = new Search { Notes = r => Note(r, place) };
        var harness = new AgentToolHarness([new LlmTool("llm.extract", "test", search, new AiBudget(Options.Create(new AiOptions())))],
            Options.Create(new ToolOptions()), Options.Create(new AgentConcurrency()), NullLogger<AgentToolHarness>.Instance);
        var item = new StoredItem(Guid.NewGuid(), "https://example.org/a", "Thailand: Koh Samui guide", "Day trips to H\u1ed9i An. samui.com", null, false);
        var result = await new NoteExtractorAgent(harness, NullLogger<NoteExtractorAgent>.Instance)
            .ReadAsync(new("TH", "Thailand"), [item], default);
        Assert.Equal(kept ? 1 : 0, result.Notes.Count);
    }

    [Fact]
    public void TrendValuePrefersRecentGrowthAndUserSearches()
    {
        var now = DateTimeOffset.UtcNow;
        KnownPlace Place(string name, int recent, int earlier, int searches = 0) => new(name,
            Enumerable.Repeat(now.AddDays(-1), recent).Concat(Enumerable.Repeat(now.AddDays(-90), earlier)).ToList(), searches);
        Assert.Equal(["Rising", "Searched", "Steady"], TrendValue.Choose(
            [Place("Fading", 1, 9), Place("Steady", 3, 3), Place("Rising", 4, 0), Place("Searched", 1, 1, 20)], now, 3));
    }

    private sealed class Search : IExternalGatewayClient, ISearchBudget
    {
        public int Calls, Reserved, Released;
        public int Limit { get; init; } = 1000;
        public bool Fail { get; init; }
        public bool Live { get; init; }
        public string? EmptyFor { get; init; }
        public Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct)
        {
            var call = ++Calls;
            if (Fail) throw new HttpRequestException("down");
            if (EmptyFor is not null && request.Query.Contains(EmptyFor, StringComparison.Ordinal)) return Task.FromResult(new WebSearchResponse([]));
            return Task.FromResult(new WebSearchResponse(
                [new($"Result number {call} for a travel question", $"https://example.com/{call}", "text", null, !Live)]));
        }
        public Task<SearchReservation> ReserveAsync(CancellationToken ct) =>
            Task.FromResult(new SearchReservation(Reserved - Released < Limit && ++Reserved > 0, Reserved - Released, Limit));
        public Task ReleaseAsync(CancellationToken ct) { Released++; return Task.CompletedTask; }

        // The model. A test replaces an answer by its schema name.
        public List<LlmRequest> AiCalls { get; } = [];
        public bool LiveAi { get; init; }
        public Func<LlmRequest, string>? Verdicts { get; init; }
        public Func<LlmRequest, string>? Notes { get; init; }
        public string[] Questions { get; init; } = [];
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct)
        {
            AiCalls.Add(request);
            var text = request.Schema!.Name switch
            {
                "batch_verdict" => (Verdicts ?? AllowAll)(request),
                "place_notes" => Notes?.Invoke(request) ?? """{"notes":[]}""",
                "search_plan" => JsonSerializer.Serialize(new { questions = Questions }),
                _ => throw new NotSupportedException()
            };
            return Task.FromResult(new LlmResponse(text, "stub", !LiveAi, LiveAi ? 1000 : 0, LiveAi ? 100 : 0));
        }
        public int CallsFor(string schema) => AiCalls.Count(c => c.Schema!.Name == schema);
    }

    private static string AllowAll(LlmRequest request) => Verdict(request, _ => true);
    private static string Verdict(LlmRequest request, Func<string, bool> allow)
    {
        using var input = JsonDocument.Parse(request.Prompt);
        return JsonSerializer.Serialize(new
        {
            items = input.RootElement.GetProperty("items").EnumerateArray().Select(i => new
            { id = i.GetProperty("id").GetInt32(), allowed = allow(i.GetProperty("text").GetString()!), reason = "harmful" })
        });
    }
    // One note for the named place on each item of the prompt.
    private static string Note(LlmRequest request, params string[] places)
    {
        using var input = JsonDocument.Parse(request.Prompt);
        return JsonSerializer.Serialize(new
        {
            notes = input.RootElement.GetProperty("items").EnumerateArray().SelectMany(i => places.Select(place => new
            { item = i.GetProperty("id").GetInt32(), place, tags = new[] { "beach", "unknown" }, romance = 8, dailyCostUsd = 40, months = new[] { 12, 1, 13 } }))
        });
    }

    // Keeps what a run sends. The storage rules are tested with PostgreSQL in the Database Service tests.
    private sealed class Store : ICollectionStore
    {
        private readonly CollectionLease lease = new(Guid.NewGuid(), Guid.NewGuid());
        public bool Due { get; set; } = true;
        public List<SaveCollectedItems> Saved { get; } = [];
        public Task<CollectionLease?> StartAsync(StartCollectionRun request, CancellationToken ct) => Task.FromResult(Due ? lease : null);
        public Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems request, CancellationToken ct)
        {
            Saved.Add(request);
            unread.AddRange(request.Items.Select(i => (request.Country,
                new StoredItem(Guid.NewGuid(), i.Url, i.Title, i.Snippet, i.PublishedAt, i.IsMock))));
            return Task.FromResult(new SavedItems(request.Items.Count, 0));
        }
        private readonly List<(string Country, StoredItem Item)> unread = [];
        public List<PlaceNote> Notes { get; } = [];
        public List<Guid> Blocked { get; } = [];
        public List<string> PastQuestions { get; } = [];
        public int Unread => unread.Count;
        public FinishCollectionRun? Finished { get; private set; }
        public Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredItem>>(unread.Where(u => u.Country == country).Select(u => u.Item).Take(limit).ToList());
        public Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes request, CancellationToken ct)
        {
            unread.RemoveAll(u => request.ReadItemIds.Contains(u.Item.ItemId) || request.BlockedItemIds.Contains(u.Item.ItemId));
            Notes.AddRange(request.Notes);
            Blocked.AddRange(request.BlockedItemIds);
            return Task.FromResult(new SavedNotes(request.Notes.Count));
        }
        public Task<CountryDataPlan> CountryDataAsync(CountryDataRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CountryContent> ContentAsync(string country, CancellationToken ct) => throw new NotSupportedException();
        public Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct) => Task.FromResult(new CountryKnowledge(
            Notes.GroupBy(n => n.Place).Select(g => new KnownPlace(g.Key, [DateTimeOffset.UtcNow], 0)).ToList(), PastQuestions));
        public Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun request, CancellationToken ct)
        {
            Finished = request;
            return Task.FromResult(new CollectionRunView(runId, CollectionTrigger.Manual,
                request.Succeeded ? CollectionStatus.Succeeded : CollectionStatus.Failed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                Saved.Count, Saved.Sum(s => s.Items.Count), 0, 0, request.ErrorCode, Notes.Count, request.AiCostUsd));
        }
    }
}
