using System.Collections.Concurrent;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class WorkerTests
{
    [Fact]
    public async Task ConcurrentJobExecutionNeverExceedsConfiguredSlots()
    {
        var db = new WorkerDatabase(6);
        var agent = new TestOrchestrator(6, 50);
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 5);
        await worker.StartAsync(default);
        await agent.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Equal(2, agent.Peak);
        Assert.Equal(0, agent.Active);
        Assert.Empty(db.Failures);
    }
    [Fact]
    public async Task JobTimeoutPersistsFailure()
    {
        var db = new WorkerDatabase(1);
        var agent = new TestOrchestrator(1, 10000);
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 1);
        await worker.StartAsync(default);
        await db.Failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Equal("job_timeout", Assert.Single(db.Failures).ErrorCode);
    }
    [Theory]
    [InlineData(true, "request_rejected")]
    [InlineData(false, "downstream_unavailable")]
    public async Task GatekeeperStopIsStoredWithItsErrorCode(bool rejected, string code)
    {
        var db = new WorkerDatabase(1);
        var agent = new TestOrchestrator(1, 0)
        { Failure = rejected ? new RequestRejectedException("link") : new GatekeeperUnavailableException() };
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 5);
        await worker.StartAsync(default);
        await db.Failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Equal(code, Assert.Single(db.Failures).ErrorCode);
    }
    [Fact]
    public async Task TooLittleContentIsStoredWithItsErrorCode()
    {
        var db = new WorkerDatabase(1);
        var agent = new TestOrchestrator(1, 0) { Failure = new TooLittleContentException() };
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 5);
        await worker.StartAsync(default);
        await db.Failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Equal("too_little_content", Assert.Single(db.Failures).ErrorCode);
    }
    [Fact]
    public async Task WaitingJobsDoNotHoldSlotsAndTheWaitIsNotWorkTime()
    {
        var db = new WorkerDatabase(3);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new WaitingOrchestrator(release.Task);
        using var provider = Services(db, agent);
        using var worker = new ResearchWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkerOptions { PollMilliseconds = 10, LeaseSeconds = 10, RenewSeconds = 2, JobTimeoutSeconds = 1 }),
            Options.Create(new AgentConcurrency { MaxConcurrentResearchJobs = 1 }), NullLogger<ResearchWorker>.Instance);
        await worker.StartAsync(default);
        // One slot, but all three jobs run: each waiting job gives its slot back.
        await agent.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(1500);
        release.SetResult();
        await agent.AllDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Empty(db.Failures);
    }
    [Theory]
    [InlineData("new_country_limit")]
    [InlineData("search_budget")]
    public async Task ACountryThatCannotBeCollectedIsStoredWithItsErrorCode(string code)
    {
        var db = new WorkerDatabase(1);
        var agent = new TestOrchestrator(1, 0)
        { Failure = code == "search_budget" ? new ToolFailureException(code) : new CountryUnavailableException(code) };
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 5);
        await worker.StartAsync(default);
        await db.Failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Equal(code, Assert.Single(db.Failures).ErrorCode);
    }
    [Fact]
    public async Task LeaseRevocationCancelsExecutionWithoutOverwritingTerminalStatus()
    {
        var db = new WorkerDatabase(1) { RevokeLease = true };
        var agent = new TestOrchestrator(1, 10000);
        using var provider = Services(db, agent);
        using var worker = Worker(provider, timeout: 10, renew: 1);
        await worker.StartAsync(default);
        await agent.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(default);
        Assert.Empty(db.Failures);
        Assert.Equal(0, agent.Active);
    }
    private static ServiceProvider Services(WorkerDatabase db, ITravelAgentOrchestrator orchestrator) => new ServiceCollection()
        .AddSingleton<IDatabaseServiceClient>(db).AddSingleton<ITravelAgentOrchestrator>(orchestrator)
        .AddScoped<JobContext>().BuildServiceProvider();
    private static ResearchWorker Worker(IServiceProvider provider, int timeout, int renew = 2) => new(
        provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(new WorkerOptions { PollMilliseconds = 10, LeaseSeconds = 10, RenewSeconds = renew, JobTimeoutSeconds = timeout }),
        Options.Create(new AgentConcurrency { MaxConcurrentResearchJobs = 2 }), NullLogger<ResearchWorker>.Instance);
    // Reports a wait, as the country data service does, and then waits for the collection.
    private sealed class WaitingOrchestrator(Task collection) : ITravelAgentOrchestrator
    {
        private int started, done;
        public TaskCompletionSource AllStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllDone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ExecuteAsync(JobLease lease, CancellationToken ct)
        {
            // The job context of this scope is the one that carries this job.
            var job = JobCorrelationHandler.Current.Value!;
            job.StartWait();
            if (Interlocked.Increment(ref started) == 3) AllStarted.TrySetResult();
            await collection.WaitAsync(ct);
            job.EndWait();
            if (Interlocked.Increment(ref done) == 3) AllDone.TrySetResult();
        }
    }
    private sealed class TestOrchestrator(int total, int delay) : ITravelAgentOrchestrator
    {
        public int Active, Peak, Finished;
        public Exception? Failure { get; init; }
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ExecuteAsync(JobLease lease, CancellationToken ct)
        {
            var current = Interlocked.Increment(ref Active);
            int old; do { old = Peak; if (old >= current) break; } while (Interlocked.CompareExchange(ref Peak, current, old) != old);
            try { await Task.Delay(delay, ct); if (Failure is not null) throw Failure; }
            finally { Interlocked.Decrement(ref Active); if (Interlocked.Increment(ref Finished) == total) Done.TrySetResult(); }
        }
    }
    private sealed class WorkerDatabase : IDatabaseServiceClient
    {
        private readonly ConcurrentQueue<JobLease> jobs = new();
        public ConcurrentBag<TransitionCommand> Failures { get; } = new();
        public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool RevokeLease { get; init; }
        public WorkerDatabase(int count)
        {
            for (var i = 0; i < count; i++) jobs.Enqueue(new(new(Guid.NewGuid(), new ResearchRequest(), JobStatus.PreparingResearch,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "worker-test", 1, null, []), Guid.NewGuid()));
        }
        public Task<JobLease?> ClaimAsync(ClaimJob r, CancellationToken ct) => Task.FromResult(jobs.TryDequeue(out var lease) ? lease : null);
        public Task RenewAsync(Guid id, LeaseCommand r, CancellationToken ct) => RevokeLease ? throw new ApiException(409, "lease_lost") : Task.CompletedTask;
        public Task TransitionAsync(Guid id, TransitionCommand r, CancellationToken ct) { Failures.Add(r); Failed.TrySetResult(); return Task.CompletedTask; }
        public Task<QueueInfo> QueueAsync(CancellationToken ct) => Task.FromResult(new QueueInfo(jobs.Count, 0));
        public Task<JobView> CreateAsync(CreateJob r, CancellationToken ct) => throw new NotSupportedException();
        public Task<JobView> GetAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task EvidenceAsync(Guid id, EvidenceCommand r, CancellationToken ct) => throw new NotSupportedException();
        public Task CompleteAsync(Guid id, CompleteCommand r, CancellationToken ct) => throw new NotSupportedException();
    }
}

