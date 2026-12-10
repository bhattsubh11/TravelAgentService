using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Persistence;
using CoupleTravel.DatabaseService.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace CoupleTravel.DatabaseService.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute() { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES"))) Skip = "Set COUPLETRAVEL_TEST_POSTGRES to a dedicated, disposable PostgreSQL database."; }
}
[CollectionDefinition("Postgres", DisableParallelization = true)] public sealed class PostgresCollection;
[Collection("Postgres")]
public sealed class DatabaseTests : IAsyncLifetime
{
    private readonly FakeClock clock = new();
    private DbContextOptions<TravelDbContext> Options => new DbContextOptionsBuilder<TravelDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES")!).Options;
    private TravelDbContext Context() => new(Options);
    private static ResearchRequest Request => new() { Country = "ID", Destination = "Bali", Budget = 2000, DurationDays = 7, Preferences = ["beach"] };
    private JobRepository Repository(TravelDbContext db) => new(db, clock);
    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES") is null) return;
        await using var db = Context();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "ResearchJobs" CASCADE""");
    }
    public Task DisposeAsync() => Task.CompletedTask;
    private async Task<JobView> Create(Guid? key = null)
    {
        await using var db = Context();
        return await Repository(db).CreateAsync(new(Request, "test-correlation", key ?? Guid.NewGuid()), default);
    }
    private async Task<JobLease?> Claim()
    {
        await using var db = Context();
        return await Repository(db).ClaimAsync(new("test-worker", 10), default);
    }
    [PostgresFact]
    public async Task CompetingWorkersNeverClaimSameJob()
    {
        for (var i = 0; i < 8; i++) await Create();
        var claims = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Claim()));
        var owned = claims.Where(c => c is not null).Select(c => c!.Job.JobId).ToList();
        Assert.Equal(8, owned.Count);
        Assert.Equal(8, owned.Distinct().Count());
    }
    [PostgresFact]
    public async Task ConcurrentCreationIsIdempotent()
    {
        var key = Guid.NewGuid();
        var created = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Create(key)));
        Assert.Single(created.Select(j => j.JobId).Distinct());
    }
    [PostgresFact]
    public async Task ExpiredLeaseIsRecoveredAndOldOwnerIsFenced()
    {
        await Create();
        var first = (await Claim())!;
        clock.Advance(TimeSpan.FromSeconds(11));
        var second = (await Claim())!;
        Assert.Equal(first.Job.JobId, second.Job.JobId);
        Assert.NotEqual(first.LeaseToken, second.LeaseToken);
        Assert.Equal(2, second.Job.Attempt);
        await using var db = Context();
        var error = await Assert.ThrowsAsync<ApiException>(() => Repository(db).TransitionAsync(first.Job.JobId,
            new(first.LeaseToken, JobStatus.DiscoveringDestinations), default));
        Assert.Equal(409, error.StatusCode);
    }
    [PostgresFact]
    public async Task CancellationRevokesLeaseAndIsDurable()
    {
        var job = await Create();
        var lease = (await Claim())!;
        await using (var db = Context()) await Repository(db).CancelAsync(job.JobId, default);
        await using (var db = Context())
        {
            var repository = Repository(db);
            Assert.Equal(JobStatus.Cancelled, (await repository.GetAsync(job.JobId, default))!.Status);
            await Assert.ThrowsAsync<ApiException>(() => repository.RenewAsync(job.JobId, new(lease.LeaseToken), default));
        }
        Assert.Null(await Claim());
    }
    [PostgresFact]
    public async Task ResultsAndCompletionCommitTogetherAndCancellationCannotBeOverwritten()
    {
        var job = await Create(); var lease = (await Claim())!;
        async Task Stage(JobStatus status) { await using var context = Context(); await Repository(context).TransitionAsync(job.JobId, new(lease.LeaseToken, status), default); }
        await Stage(JobStatus.DiscoveringDestinations); await Stage(JobStatus.CollectingSources); await Stage(JobStatus.EvaluatingSources);
        var source = new SourceEvidence(Guid.NewGuid(), "Ubud", "Mock", "https://example.com/mock", "Mock", clock.GetUtcNow(), true, new(1, 1, 1, 1, 1));
        var candidate = new CandidateDestination("Ubud", 1000, "USD", new(1, 1, 1, 1, 1), [source.Id], true);
        await using (var db = Context()) await Repository(db).EvidenceAsync(job.JobId, new(lease.LeaseToken, [source], [candidate]), default);
        await Stage(JobStatus.RankingDestinations);
        var results = new ResearchResults(job.JobId, [new(1, "Ubud", 1000, "USD", 100, candidate.Scores, new("Mock", ["Highlight"], "Limitations"), [source], true)], [], true);
        await using (var db = Context()) await Repository(db).CompleteAsync(job.JobId, new(lease.LeaseToken, results), default);
        await using (var db = Context())
        {
            await Repository(db).CompleteAsync(job.JobId, new(lease.LeaseToken, results), default);
            Assert.Equal(JobStatus.Completed, (await Repository(db).GetAsync(job.JobId, default))!.Status);
            Assert.Single((await Repository(db).ResultsAsync(job.JobId, default)).Destinations);
            await Assert.ThrowsAsync<ApiException>(() => Repository(db).CancelAsync(job.JobId, default));
        }
    }
    [PostgresFact]
    public async Task RepeatedCrashesEventuallyFailInsteadOfRequeueingForever()
    {
        var job = await Create();
        for (var i = 0; i < 3; i++) { Assert.NotNull(await Claim()); clock.Advance(TimeSpan.FromSeconds(11)); }
        Assert.Null(await Claim());
        await using var db = Context();
        Assert.Equal(JobStatus.Failed, (await Repository(db).GetAsync(job.JobId, default))!.Status);
    }
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}

