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
        await db.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "ContentItems", "CollectionRuns", "SearchUsage" """);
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

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
