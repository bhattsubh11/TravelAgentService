using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Persistence;
using CoupleTravel.DatabaseService.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.DatabaseService.Tests;

[Collection("Postgres")]
public sealed class CollectionTests : IAsyncLifetime
{
    private readonly FakeClock clock = new();
    private static TravelDbContext Context() => new(new DbContextOptionsBuilder<TravelDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES")!).Options);
    private CollectionRepository Repository(TravelDbContext db, int limit = 1000) =>
        new(db, clock, Options.Create(new CollectionStorageOptions { MonthlySearchLimit = limit }));
    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES") is null) return;
        await using var db = Context();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "ContentItems", "CollectionRuns", "SearchUsage", "CollectionQuestions", "ResearchJobs" CASCADE""");
    }
    public Task DisposeAsync() => Task.CompletedTask;

    private static CollectedItem Item(string name, bool mock = false, string? titleKey = null) => new(
        $"https://example.org/{name}", $"example.org/{name}", titleKey, name, "text", null, mock);
    private async Task<CollectionLease?> Start(CollectionTrigger trigger = CollectionTrigger.Manual)
    {
        await using var db = Context();
        return await Repository(db).StartAsync(new(trigger, ["TH"]), default);
    }
    private async Task<SavedItems> Save(CollectionLease lease, params CollectedItem[] items)
    {
        await using var db = Context();
        return await Repository(db).SaveAsync(lease.RunId, new(lease.Token, "TH", "question", items), default);
    }
    private async Task<CollectionRunView> Finish(CollectionLease lease, bool succeeded)
    {
        await using var db = Context();
        return await Repository(db).FinishAsync(lease.RunId, new(lease.Token, succeeded, succeeded ? null : "search_failed"), default);
    }
    private async Task<List<string>> Titles()
    {
        await using var db = Context();
        return await db.ContentItems.OrderBy(x => x.Title).Select(x => x.Title).ToListAsync();
    }
    // One run with one item, 200 days before the next step.
    private async Task StoreOldItem(string name, bool mock)
    {
        var lease = (await Start())!;
        await Save(lease, Item(name, mock));
        await Finish(lease, true);
        clock.Advance(TimeSpan.FromDays(200));
    }

    [PostgresFact]
    public async Task RunStoresItemsAndCountsRepeats()
    {
        var lease = (await Start())!;
        Assert.Equal(new SavedItems(2, 0), await Save(lease, Item("a", titleKey: "same-title"), Item("b")));
        Assert.Equal(new SavedItems(1, 2), await Save(lease, Item("b"), Item("copy-of-a", titleKey: "same-title"), Item("c")));
        var run = await Finish(lease, true);
        Assert.Equal((CollectionStatus.Succeeded, 2, 3, 2), (run.Status, run.Searches, run.ItemsAdded, run.ItemsRepeated));
        Assert.Equal(["a", "b", "c"], await Titles());
    }

    [PostgresFact]
    public async Task OnlyASuccessfulRunDeletesOldItems()
    {
        await StoreOldItem("old", mock: false);
        var failed = (await Start())!;
        await Save(failed, Item("new"));
        Assert.Equal(0, (await Finish(failed, false)).ItemsDeleted);
        Assert.Equal(["new", "old"], await Titles());
        var succeeded = (await Start())!;
        await Save(succeeded, Item("new"));
        Assert.Equal(1, (await Finish(succeeded, true)).ItemsDeleted);
        Assert.Equal(["new"], await Titles());
    }

    [PostgresFact]
    public async Task MockRunKeepsOldRealData()
    {
        await StoreOldItem("real", mock: false);
        await StoreOldItem("mock", mock: true);
        var lease = (await Start())!;
        await Save(lease, Item("new-mock", mock: true));
        Assert.Equal(1, (await Finish(lease, true)).ItemsDeleted);
        Assert.Equal(["new-mock", "real"], await Titles());
    }

    [PostgresFact]
    public async Task OneRunAtATimeAndAStaleRunIsFencedOff()
    {
        var starts = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Start()));
        var first = Assert.Single(starts, s => s is not null)!;
        clock.Advance(TimeSpan.FromSeconds(301));
        var second = (await Start())!;
        Assert.Equal("lease_lost", (await Assert.ThrowsAsync<ApiException>(() => Save(first, Item("late")))).Code);
        await Assert.ThrowsAsync<ApiException>(() => Finish(first, true));
        await using var db = Context();
        var stale = (await Repository(db).GetAsync(first.RunId, default))!;
        Assert.Equal((CollectionStatus.Failed, "abandoned"), (stale.Status, stale.ErrorCode));
        await Save(second, Item("ok"));
    }

    [PostgresFact]
    public async Task WeeklyRunIsDueOnceInSevenDaysAlsoAfterAFailure()
    {
        await Finish((await Start(CollectionTrigger.Weekly))!, false);
        clock.Advance(TimeSpan.FromDays(6));
        Assert.Null(await Start(CollectionTrigger.Weekly));
        await Finish((await Start(CollectionTrigger.Manual))!, true);
        clock.Advance(TimeSpan.FromDays(2));
        Assert.NotNull(await Start(CollectionTrigger.Weekly));
    }

    [PostgresFact]
    public async Task ParallelSearchesStopAtTheMonthlyLimit()
    {
        async Task<SearchReservation> Reserve() { await using var db = Context(); return await Repository(db, 5).ReserveSearchAsync(default); }
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Reserve()));
        Assert.Equal(5, results.Count(r => r.Granted));
        await using (var db = Context()) await Repository(db, 5).ReleaseSearchAsync(default);
        Assert.Equal(new SearchReservation(true, 5, 5), await Reserve());
        clock.Advance(TimeSpan.FromDays(32));
        Assert.Equal(new SearchReservation(true, 1, 5), await Reserve());
    }

    private static PlaceNote Note(Guid item, string place, bool mock = false) =>
        new(item, place, place.ToLowerInvariant(), ["beach"], 0.8, 40m, [11, 12], mock);
    private async Task<IReadOnlyList<StoredItem>> Unread()
    {
        await using var db = Context();
        return await Repository(db).UnreadAsync("TH", 100, default);
    }
    private async Task<SavedNotes> SaveNotes(CollectionLease lease, Guid[] read, Guid[] blocked, params PlaceNote[] notes)
    {
        await using var db = Context();
        return await Repository(db).SaveNotesAsync(lease.RunId, new(lease.Token, "TH", read, blocked, notes), default);
    }
    private async Task<CountryKnowledge> Knowledge()
    {
        await using var db = Context();
        return await Repository(db).KnowledgeAsync("TH", default);
    }

    [PostgresFact]
    public async Task EachNotePointsToAStoredItemAndGoesWithIt()
    {
        var lease = (await Start())!;
        await Save(lease, Item("a"), Item("b"), Item("c"));
        var items = (await Unread()).ToDictionary(i => i.Title, i => i.ItemId);
        // A note for an item that is not stored, or that is not listed as read, is refused.
        var unknown = Guid.NewGuid();
        Assert.Equal("invalid_collection", (await Assert.ThrowsAsync<ApiException>(() =>
            SaveNotes(lease, [unknown], [], Note(unknown, "Krabi")))).Code);
        await Assert.ThrowsAsync<ApiException>(() => SaveNotes(lease, [items["a"]], [], Note(items["b"], "Krabi")));
        Assert.Equal(3, (await Unread()).Count);

        await using (var db = Context())
            await new JobRepository(db, clock).CreateAsync(new(new()
            { Country = "TH", Destination = " krabi ", Budget = 1000, DurationDays = 5, Preferences = ["beach"] }, "test", Guid.NewGuid()), default);
        Assert.Equal(new SavedNotes(2), await SaveNotes(lease, [items["a"], items["b"]], [items["c"]],
            Note(items["a"], "Krabi"), Note(items["b"], "Krabi")));
        Assert.Empty(await Unread());
        var knowledge = await Knowledge();
        var place = Assert.Single(knowledge.Places);
        Assert.Equal(("Krabi", 2, 1), (place.Name, place.Mentions.Count, place.UserSearches));
        Assert.Equal(["question"], knowledge.PastQuestions);
        Assert.Equal(2, (await Finish(lease, true)).NotesAdded);

        clock.Advance(TimeSpan.FromDays(200));
        var next = (await Start())!;
        await Save(next, Item("d", mock: false));
        Assert.Equal(3, (await Finish(next, true)).ItemsDeleted);
        await using var after = Context();
        Assert.Empty(await after.PlaceNotes.ToListAsync());
    }

    [PostgresFact]
    public async Task RankingContentHoldsNoMockData()
    {
        var lease = (await Start())!;
        await Save(lease, Item("real"), Item("fake", mock: true), Item("unread"));
        var items = (await Unread()).ToDictionary(i => i.Title, i => i.ItemId);
        await SaveNotes(lease, [items["real"], items["fake"]], [],
            Note(items["real"], "Krabi"), Note(items["fake"], "Krabi", mock: true));
        await using var db = Context();
        var content = await Repository(db).ContentAsync("TH", default);
        Assert.Equal("real", Assert.Single(content.Items).Title);
        var note = Assert.Single(content.Notes);
        Assert.Equal(("Krabi", 40m), (note.Place, note.DailyCostUsd));
        Assert.Equal(["beach"], note.Tags);
        Assert.Equal([11, 12], note.Months);
        Assert.Empty((await Repository(db).ContentAsync("JP", default)).Notes);
    }

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
