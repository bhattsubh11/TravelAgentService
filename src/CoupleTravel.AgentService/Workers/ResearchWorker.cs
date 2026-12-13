using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Harness;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Workers;

public sealed class ResearchWorker(IServiceScopeFactory scopes, IOptions<WorkerOptions> workerOptions,
    IOptions<AgentConcurrency> concurrency, ILogger<ResearchWorker> logger) : BackgroundService
{
    private readonly string workerId = Environment.MachineName + "-" + Guid.NewGuid().ToString("N");
    private long queued;
    private readonly ConcurrentDictionary<Task, byte> waiting = new();
    private ObservableGauge<long>? queueGauge;
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!workerOptions.Value.Enabled) return;
        queueGauge = Telemetry.Meter.CreateObservableGauge("coupletravel.jobs.queued", () => Interlocked.Read(ref queued));
        await Task.WhenAll(Enumerable.Range(0, concurrency.Value.MaxConcurrentResearchJobs).Select(_ => Slot(stoppingToken)));
        await Task.WhenAll(waiting.Keys);
    }
    private async Task Slot(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            AsyncServiceScope? owned = null;
            try
            {
                var scope = scopes.CreateAsyncScope();
                owned = scope;
                var db = scope.ServiceProvider.GetRequiredService<IDatabaseServiceClient>();
                var lease = await db.ClaimAsync(new(workerId, workerOptions.Value.LeaseSeconds), stop);
                if (lease is null)
                {
                    var queue = await db.QueueAsync(stop); Interlocked.Exchange(ref queued, queue.Queued);
                    await Task.Delay(workerOptions.Value.PollMilliseconds, stop); continue;
                }
                // A job that waits for a collection does not keep its slot. The slot takes the next job.
                var waits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                scope.ServiceProvider.GetRequiredService<JobContext>().WaitStarted += () => waits.TrySetResult();
                var job = Own(scope, db, lease, stop);
                owned = null;
                if (await Task.WhenAny(job, waits.Task) != job) Track(job);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                logger.LogWarning("Worker polling failed: {ErrorType}", e.GetType().Name);
                try { await Task.Delay(workerOptions.Value.PollMilliseconds, stop); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            }
            finally { if (owned is { } unused) await unused.DisposeAsync(); }
        }
    }
    private void Track(Task job)
    {
        waiting.TryAdd(job, 0);
        _ = job.ContinueWith(done => waiting.TryRemove(done, out _), TaskScheduler.Default);
    }
    // The job owns its scope until it ends.
    private async Task Own(AsyncServiceScope scope, IDatabaseServiceClient db, JobLease lease, CancellationToken stop)
    {
        await using (scope)
        {
            try { await ExecuteJob(scope.ServiceProvider, db, lease, stop); }
            catch (Exception e) { logger.LogWarning("Research job stopped: {ErrorType}", e.GetType().Name); }
        }
    }
    private async Task ExecuteJob(IServiceProvider services, IDatabaseServiceClient db, JobLease lease, CancellationToken stop)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["JobId"] = lease.Job.JobId, ["CorrelationId"] = lease.Job.CorrelationId });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(workerOptions.Value.JobTimeoutSeconds));
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token);
        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(stop);
        // Background calls have no HttpContext; explicit correlation is attached by JobCorrelationHandler.
        services.GetRequiredService<JobContext>().CorrelationId = lease.Job.CorrelationId;
        var context = services.GetRequiredService<JobContext>();
        context.JobId = lease.Job.JobId;
        // The wait for a collection does not use the work time of the job.
        context.WaitStarted += () => timeout.CancelAfter(TimeSpan.FromSeconds(workerOptions.Value.JobTimeoutSeconds + workerOptions.Value.CollectionWaitSeconds));
        context.WaitEnded += () => timeout.CancelAfter(TimeSpan.FromSeconds(workerOptions.Value.JobTimeoutSeconds));
        JobCorrelationHandler.Current.Value = context;
        var heartbeat = Heartbeat(db, lease, execution, heartbeatStop.Token);
        Telemetry.ActiveJobs.Add(1);
        try { await services.GetRequiredService<ITravelAgentOrchestrator>().ExecuteAsync(lease, execution.Token); }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            if (!execution.IsCancellationRequested || timeout.IsCancellationRequested)
            {
                using var persistTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await db.TransitionAsync(lease.Job.JobId, new(lease.LeaseToken, JobStatus.Failed,
                    timeout.IsCancellationRequested ? "job_timeout" : ErrorCode(e)), persistTimeout.Token);
                }
                catch (Exception persistError) { logger.LogWarning("Could not persist failure: {ErrorType}", persistError.GetType().Name); }
            }
            logger.LogWarning("Research execution ended with {ErrorType}", e.GetType().Name);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* Lease recovery owns interrupted work. */ }
        finally
        {
            heartbeatStop.Cancel();
            await heartbeat;
            Telemetry.ActiveJobs.Add(-1);
            JobCorrelationHandler.Current.Value = null;
        }
    }
    private static string ErrorCode(Exception e) => e switch
    {
        RequestRejectedException => "request_rejected",
        GatekeeperUnavailableException => "downstream_unavailable",
        TooLittleContentException => "too_little_content",
        CountryUnavailableException unavailable => unavailable.Code,
        ToolFailureException { Code: "search_budget" } => "search_budget",
        _ => "research_failed"
    };
    private async Task Heartbeat(IDatabaseServiceClient db, JobLease lease, CancellationTokenSource execution, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(workerOptions.Value.RenewSeconds));
            while (await timer.WaitForNextTickAsync(ct))
                await db.RenewAsync(lease.Job.JobId, new(lease.LeaseToken, workerOptions.Value.LeaseSeconds), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) { logger.LogWarning("Lease renewal failed: {ErrorType}", e.GetType().Name); execution.Cancel(); }
    }
}
public sealed class JobContext
{
    public string? CorrelationId { get; set; }
    public Guid? JobId { get; set; }
    // Set by the worker: the job starts or ends a wait for a collection.
    public event Action? WaitStarted;
    public event Action? WaitEnded;
    public void StartWait() => WaitStarted?.Invoke();
    public void EndWait() => WaitEnded?.Invoke();
}
public sealed class JobCorrelationHandler : DelegatingHandler
{
    // AsyncLocal flows across calls without sharing mutable HttpContext; populated per worker scope below.
    public static readonly AsyncLocal<JobContext?> Current = new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Current.Value is { } job)
        {
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", job.CorrelationId);
            request.Headers.TryAddWithoutValidation("X-Job-ID", job.JobId?.ToString());
        }
        return base.SendAsync(request, ct);
    }
}

