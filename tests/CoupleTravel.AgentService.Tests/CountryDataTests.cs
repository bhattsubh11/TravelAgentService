using System.Text.Json;
using CoupleTravel.AgentService.Application;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

// Research on demand. The storage decisions are tested with PostgreSQL in the Database Service tests.
public sealed class CountryDataTests
{
    [Fact]
    public async Task TwoJobsShareOneCollectionAndTheNextSearchDoesNotWait()
    {
        var fakes = new Fakes();
        using var factory = Factory(fakes);
        var waits = 0;
        var first = Ensure(factory, "MN", () => waits++);
        var second = Ensure(factory, "MN", () => waits++);
        await fakes.SearchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(first.IsCompleted || second.IsCompleted);
        fakes.Release.SetResult();
        Assert.Null(await first.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null(await second.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((2, 1), (waits, fakes.Runs));
        // Five fixed questions for one new country, with its name.
        Assert.Equal(5, fakes.Queries.Count);
        Assert.All(fakes.Queries, q => Assert.Contains("Mongolia", q));
        Assert.Null(await Ensure(factory, "MN", () => waits++));
        Assert.Equal((2, 1), (waits, fakes.Runs));
    }

    [Fact]
    public async Task ACancelledJobDoesNotStopTheCollection()
    {
        var fakes = new Fakes();
        using var factory = Factory(fakes);
        using var cancel = new CancellationTokenSource();
        var job = Ensure(factory, "MN", () => { }, cancel.Token);
        await fakes.SearchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
        fakes.Release.SetResult();
        var finished = await fakes.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(finished.Succeeded);
    }

    [Theory]
    [InlineData(CountryDataState.Recent, "too_little_content")]
    [InlineData(CountryDataState.DailyLimit, "new_country_limit")]
    [InlineData(CountryDataState.SearchBudget, "search_budget")]
    public async Task NoCollectionMeansNoWaitAndAClearReason(CountryDataState state, string code)
    {
        var fakes = new Fakes { Refused = state };
        using var factory = Factory(fakes);
        var waits = 0;
        Assert.Equal(code, await Ensure(factory, "MN", () => waits++));
        Assert.Equal((0, 0), (waits, fakes.Runs));
    }

    private static WebApplicationFactory<Program> Factory(Fakes fakes) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Research:Mode", "Stored").UseSetting("Worker:Enabled", "false").UseSetting("Collection:PlannedSearchesPerCountry", "0");
        b.ConfigureTestServices(s => s.AddSingleton<ICollectionStore>(fakes)
            .AddSingleton<ISearchBudget>(fakes).AddSingleton<IExternalGatewayClient>(fakes));
    });

    private static async Task<string?> Ensure(WebApplicationFactory<Program> factory, string country, Action onWait,
        CancellationToken ct = default)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICountryData>()
            .EnsureAsync(country, () => { onWait(); return Task.CompletedTask; }, ct);
    }

    private sealed class Fakes : ICollectionStore, ISearchBudget, IExternalGatewayClient
    {
        private readonly Lock gate = new();
        private bool running, fresh;
        public CountryDataState? Refused { get; init; }
        public int Runs;
        public List<string> Queries { get; } = [];
        public TaskCompletionSource SearchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<FinishCollectionRun> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<CountryDataPlan> CountryDataAsync(CountryDataRequest request, CancellationToken ct)
        {
            lock (gate)
            {
                if (Refused is { } state) return Task.FromResult(new CountryDataPlan(state));
                if (running) return Task.FromResult(new CountryDataPlan(CountryDataState.Running));
                if (fresh) return Task.FromResult(new CountryDataPlan(CountryDataState.Fresh));
                if (!request.Start) return Task.FromResult(new CountryDataPlan(CountryDataState.Start));
                running = true; Runs++;
                return Task.FromResult(new CountryDataPlan(CountryDataState.Start, new(Guid.NewGuid(), Guid.NewGuid())));
            }
        }
        public async Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct)
        {
            lock (gate) Queries.Add(request.Query);
            SearchStarted.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return new([new($"A travel result for {request.Query}", $"https://example.com/{Guid.NewGuid()}", "text", null, true)]);
        }
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<SearchReservation> ReserveAsync(CancellationToken ct) => Task.FromResult(new SearchReservation(true, 0, 1000));
        public Task ReleaseAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<CollectionLease?> StartAsync(StartCollectionRun request, CancellationToken ct) => throw new NotSupportedException();
        public Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems request, CancellationToken ct) =>
            Task.FromResult(new SavedItems(request.Items.Count, 0));
        public Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredItem>>([]);
        public Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes request, CancellationToken ct) => Task.FromResult(new SavedNotes(0));
        public Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct) => throw new NotSupportedException();
        public Task<CountryContent> ContentAsync(string country, CancellationToken ct) => throw new NotSupportedException();
        public Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun request, CancellationToken ct)
        {
            lock (gate) { running = false; fresh = request.Succeeded; }
            Finished.TrySetResult(request);
            return Task.FromResult(new CollectionRunView(runId, CollectionTrigger.OnDemand,
                request.Succeeded ? CollectionStatus.Succeeded : CollectionStatus.Failed, DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow, Queries.Count, Queries.Count, 0, 0, request.ErrorCode));
        }
    }
}
