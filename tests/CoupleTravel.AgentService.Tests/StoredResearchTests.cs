using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Ranking;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class StoredResearchTests
{
    private static readonly DateTimeOffset Newest = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly DestinationRankingService ranking = new(Options.Create(new RankingOptions()));

    private static RankingItem Item(string url, int ageDays = 0, string title = "guide") =>
        new(new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(url))), url, title, "text",
            Newest.AddDays(-ageDays), Newest, Newest);
    private static PlaceNote Note(RankingItem item, string place, double? romance = 0.8, decimal? cost = 40m,
        string[]? tags = null, int[]? months = null, bool mock = false) =>
        new(item.ItemId, place, place.ToLowerInvariant(), tags ?? ["beach"], romance, cost, months ?? [], mock);
    private static ResearchRequest Request(string currency = "USD", int travellers = 1, string? destination = null,
        DateOnly? departure = null, params string[] preferences) => new()
        {
            Country = "TH",
            Destination = destination,
            Budget = 1000,
            Currency = currency,
            DurationDays = 5,
            Travellers = travellers,
            DepartureDate = departure,
            Preferences = preferences.Length > 0 ? preferences : ["beach", "food"]
        };

    private async Task<ResearchResults> Run(ResearchRequest request, RankingItem[] items, PlaceNote[] notes)
    {
        var agent = new StoredResearchAgent(new Store(new(items, notes)), ranking,
            Options.Create(new CollectionOptions { Countries = [new("TH", "Thailand")] }));
        var batch = await agent.CollectAsync(request, await agent.DiscoverAsync(request, default), default);
        var ranker = new RankingAgent(ranking);
        return ranker.RankDestinations(Guid.Empty, ranker.RankSources(batch));
    }

    private static (RankingItem[] Items, PlaceNote[] Notes) TwoPlaces()
    {
        var a = Item("https://one.example.org/krabi", title: "Phuket and Krabi guide");
        var b = Item("https://two.example.net/krabi", 90);
        var c = Item("https://three.example.org/pai");
        return ([a, b, c],
        [
            Note(a, "Krabi", 1.0, 40m, ["beach"], [11, 12]), Note(b, "Krabi", 0.4, 60m, ["food"], [12]),
            Note(c, "Pai", 0.6, 30m, ["nature"])
        ]);
    }

    [Fact]
    public async Task SameDataAndInputGiveTheSameResultInAnyStorageOrder()
    {
        var (items, notes) = TwoPlaces();
        var first = await Run(Request(), items, notes);
        var second = await Run(Request(), items.Reverse().ToArray(), notes.Reverse().ToArray());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first), System.Text.Json.JsonSerializer.Serialize(second));
        Assert.Equal(["Krabi", "Pai"], first.Destinations.Select(d => d.Name));
        Assert.False(first.IsMock);
        Assert.All(first.Destinations, d => Assert.All(d.Evidence, e => Assert.False(e.IsMock)));
    }

    [Fact]
    public async Task ScorePartsComeFromTheNotes()
    {
        var (items, notes) = TwoPlaces();
        var krabi = (await Run(Request(departure: new DateOnly(2027, 12, 5)), items, notes)).Destinations[0];
        // Median of 40 and 60 USD, 5 days, one traveller. The budget covers it.
        Assert.Equal(250m, krabi.EstimatedCost);
        Assert.Equal(1, krabi.Components.Budget);
        // The older rating counts half: (1.0 + 0.4 x 0.5) / 1.5.
        Assert.Equal(0.8, krabi.Components.Romance, 6);
        Assert.Equal(1, krabi.Components.Preferences);
        Assert.Equal(0.9, krabi.Components.Season);
        Assert.Equal(0.5, krabi.Components.Convenience);
        Assert.Equal(0.4, krabi.Components.Confidence, 6);
        Assert.Equal(2, krabi.Evidence.Count);
    }

    [Fact]
    public async Task TravellersAndCurrencyChangeTheCost()
    {
        var (items, notes) = TwoPlaces();
        var group = (await Run(Request("INR", 3), items, notes)).Destinations.Single(d => d.Name == "Krabi");
        Assert.Equal(50m * 5 * 3 * 88, group.EstimatedCost);
        Assert.True(group.Components.Budget < 0.02);
        var unknown = (await Run(Request("ZZZ"), items, notes)).Destinations.Single(d => d.Name == "Krabi");
        Assert.Null(unknown.EstimatedCost);
        Assert.Equal(0.5, unknown.Components.Budget);
    }

    [Theory]
    [InlineData("Pai", "Pai")]
    [InlineData("Phuket, Thailand", "Krabi")]
    [InlineData("Thailand", "Krabi,Pai")]
    public async Task DestinationKeepsThePlacesThatItNames(string destination, string expected)
    {
        var (items, notes) = TwoPlaces();
        var results = await Run(Request(destination: destination), items, notes);
        Assert.Equal(expected, string.Join(',', results.Destinations.Select(d => d.Name)));
    }

    [Fact]
    public async Task MockNotesDoNotCountAndNoContentStopsTheJob()
    {
        var item = Item("https://example.com/a");
        await Assert.ThrowsAsync<TooLittleContentException>(() => Run(Request(), [item], [Note(item, "Krabi", mock: true)]));
        var (items, notes) = TwoPlaces();
        await Assert.ThrowsAsync<TooLittleContentException>(() => Run(Request(destination: "Chiang Mai"), items, notes));
    }

    [Fact]
    public async Task OnePageCanSupportTwoPlacesAndOnlyTenPlacesAreShown()
    {
        var items = new[] { Item("https://one.example.org/list") };
        var notes = Enumerable.Range(10, 12).Select(i => Note(items[0], $"Place {i}")).ToArray();
        var results = await Run(Request(), items, notes);
        Assert.Equal(10, results.Destinations.Count);
        Assert.Equal("Place 10", results.Destinations[0].Name);
        Assert.Equal(10, results.Destinations.SelectMany(d => d.Evidence).Select(e => e.Id).Distinct().Count());
    }

    private sealed class Store(CountryContent content) : ICollectionStore
    {
        public Task<CountryDataPlan> CountryDataAsync(CountryDataRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CountryContent> ContentAsync(string country, CancellationToken ct) => Task.FromResult(content);
        public Task<CollectionLease?> StartAsync(StartCollectionRun request, CancellationToken ct) => throw new NotSupportedException();
        public Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun request, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct) => throw new NotSupportedException();
    }
}
