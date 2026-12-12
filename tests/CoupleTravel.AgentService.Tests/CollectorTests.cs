using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Collection;
using CoupleTravel.AgentService.Harness;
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

    private static Collector Collector(Store store, Search search, int maxSearches = 100)
    {
        var harness = new AgentToolHarness([new WebSearchTool(new WebResearchService(search, search))],
            Options.Create(new ToolOptions()), Options.Create(new AgentConcurrency()), NullLogger<AgentToolHarness>.Instance);
        return new(store, harness, Options.Create(new CollectionOptions { MaxSearchesPerRun = maxSearches }),
            TimeProvider.System, NullLogger<Collector>.Instance);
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
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) => throw new NotSupportedException();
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
            return Task.FromResult(new SavedItems(request.Items.Count, 0));
        }
        public Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun request, CancellationToken ct) =>
            Task.FromResult(new CollectionRunView(runId, CollectionTrigger.Manual,
                request.Succeeded ? CollectionStatus.Succeeded : CollectionStatus.Failed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                Saved.Count, Saved.Sum(s => s.Items.Count), 0, 0, request.ErrorCode));
    }
}
