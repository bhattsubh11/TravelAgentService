using System.Text.Json;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
namespace CoupleTravel.DatabaseService.Repositories;

public sealed class JobRepository(TravelDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTimeOffset Now => clock.GetUtcNow();
    private static JobStatus Status(ResearchJob j) => Enum.Parse<JobStatus>(j.Status);
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;
    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);
    public async Task<JobView?> GetAsync(Guid id, CancellationToken ct)
    {
        var j = await db.ResearchJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        return j is null ? null : await View(j, ct);
    }
    private async Task<JobView> View(ResearchJob j, CancellationToken ct) => new(j.Id, Read<ResearchRequest>(j.RequestJson),
        Status(j), j.CreatedAt, j.UpdatedAt, j.CorrelationId, j.Attempt, j.ErrorCode,
        await db.ResearchJobStages.AsNoTracking().Where(x => x.JobId == j.Id).OrderBy(x => x.Id)
            .Select(x => new StageView(Enum.Parse<JobStatus>(x.Status), x.At, x.Attempt)).ToListAsync(ct));
    public async Task<JobView> CreateAsync(CreateJob c, CancellationToken ct)
    {
        var existing = await db.ResearchJobs.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == c.IdempotencyKey, ct);
        if (existing is not null) return await Existing(existing, c, ct);
        var j = new ResearchJob
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = c.IdempotencyKey,
            RequestJson = Write(c.Request),
            CorrelationId = c.CorrelationId,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        db.Add(j); Stage(j, JobStatus.Queued);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            db.ChangeTracker.Clear();
            existing = await db.ResearchJobs.SingleAsync(x => x.IdempotencyKey == c.IdempotencyKey, ct);
            return await Existing(existing, c, ct);
        }
        return await View(j, ct);
    }
    private async Task<JobView> Existing(ResearchJob j, CreateJob c, CancellationToken ct)
    {
        if (Write(Read<ResearchRequest>(j.RequestJson)) != Write(c.Request)) throw new ApiException(409, "idempotency_key_reused");
        return await View(j, ct);
    }
    public async Task<JobLease?> ClaimAsync(ClaimJob c, CancellationToken ct)
    {
        using var activity = Telemetry.Activities.StartActivity("database.claim");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = Now;
        var j = await db.ResearchJobs.FromSqlInterpolated($"""
            SELECT * FROM "ResearchJobs"
            WHERE "Status" NOT IN ('Completed','Failed','Cancelled')
            AND ("Status" = 'Queued' OR "LeaseExpiresAt" <= {now})
            ORDER BY "CreatedAt" FOR UPDATE SKIP LOCKED LIMIT 1
            """).FirstOrDefaultAsync(ct);
        if (j is null) return null;
        if (j.Attempt >= 3)
        {
            j.ErrorCode = "attempt_limit"; Stage(j, JobStatus.Failed);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return null;
        }
        j.Attempt++; j.WorkerId = c.WorkerId; j.LeaseToken = Guid.NewGuid();
        j.LeaseExpiresAt = now.AddSeconds(c.LeaseSeconds); j.ErrorCode = null;
        // A recovered attempt replays the bounded workflow. Fencing rejects all writes from the previous owner.
        Stage(j, JobStatus.PreparingResearch);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(await View(j, ct), j.LeaseToken.Value);
    }
    private Task<ResearchJob?> Lock(Guid id, CancellationToken ct) =>
        db.ResearchJobs.FromSqlInterpolated($"""SELECT * FROM "ResearchJobs" WHERE "Id" = {id} FOR UPDATE""").SingleOrDefaultAsync(ct);
    private void CheckLease(ResearchJob j, Guid token)
    {
        if (JobTransitions.Terminal(Status(j)) || j.LeaseToken != token || j.LeaseExpiresAt <= Now)
            throw new ApiException(409, "lease_lost");
    }
    private void Stage(ResearchJob j, JobStatus status)
    {
        j.Status = status.ToString(); j.UpdatedAt = Now;
        db.Add(new ResearchJobStage { JobId = j.Id, Status = j.Status, At = Now, Attempt = j.Attempt });
        if (JobTransitions.Terminal(status)) { j.LeaseToken = null; j.LeaseExpiresAt = null; j.WorkerId = null; }
    }
    public async Task RenewAsync(Guid id, LeaseCommand c, CancellationToken ct) =>
        await Mutate(id, async j => { CheckLease(j, c.LeaseToken); j.LeaseExpiresAt = Now.AddSeconds(c.LeaseSeconds); await Task.CompletedTask; }, ct);
    public async Task TransitionAsync(Guid id, TransitionCommand c, CancellationToken ct) =>
        await Mutate(id, async j =>
        {
            if (Status(j) == JobStatus.Failed && c.Status == JobStatus.Failed && j.ErrorCode == c.ErrorCode) return;
            CheckLease(j, c.LeaseToken);
            if (Status(j) == c.Status) return; // Safe replay after an uncertain HTTP response.
            if (c.Status == JobStatus.Completed || !JobTransitions.Allowed(Status(j), c.Status)) throw new ApiException(409, "invalid_transition");
            j.ErrorCode = c.ErrorCode; Stage(j, c.Status); await Task.CompletedTask;
        }, ct);
    public async Task CancelAsync(Guid id, CancellationToken ct) => await Mutate(id, async j =>
    {
        if (Status(j) == JobStatus.Cancelled) return;
        if (JobTransitions.Terminal(Status(j))) throw new ApiException(409, "job_terminal");
        Stage(j, JobStatus.Cancelled); await Task.CompletedTask;
    }, ct);
    private async Task Mutate(Guid id, Func<ResearchJob, Task> action, CancellationToken ct)
    {
        using var activity = Telemetry.Activities.StartActivity("database.mutate");
        activity?.SetTag("job.id", id);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await Lock(id, ct) ?? throw new ApiException(404, "job_not_found");
        await action(j); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public async Task EvidenceAsync(Guid id, EvidenceCommand c, CancellationToken ct) => await Mutate(id, async j =>
    {
        CheckLease(j, c.LeaseToken);
        if (Status(j) != JobStatus.EvaluatingSources) throw new ApiException(409, "invalid_transition");
        if (c.Sources.Count > 500 || c.Candidates.Count > 50 ||
            c.Sources.Select(s => s.Id).Distinct().Count() != c.Sources.Count ||
            c.Candidates.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count() != c.Candidates.Count ||
            c.Sources.Any(s => !Uri.TryCreate(s.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) ||
            c.Candidates.Any(d => d.EvidenceIds.Any(e => c.Sources.All(s => s.Id != e))))
            throw new ApiException(400, "invalid_evidence");
        await db.SourceEvidence.Where(x => x.JobId == id).ExecuteDeleteAsync(ct);
        await db.CandidateDestinations.Where(x => x.JobId == id).ExecuteDeleteAsync(ct);
        db.AddRange(c.Sources.Select(s => new EvidenceRow { JobId = id, SourceId = s.Id, Json = Write(s) }));
        db.AddRange(c.Candidates.Select(d => new CandidateRow { JobId = id, Name = d.Name, Json = Write(d) }));
    }, ct);
    public async Task CompleteAsync(Guid id, CompleteCommand c, CancellationToken ct) => await Mutate(id, async j =>
    {
        // Completion is atomic with results; retrying a committed response is harmless.
        if (Status(j) == JobStatus.Completed && j.ResultsJson is { } saved && Write(Read<ResearchResults>(saved)) == Write(c.Results)) return;
        CheckLease(j, c.LeaseToken);
        if (Status(j) != JobStatus.RankingDestinations || c.Results.JobId != id || c.Results.Destinations.Count == 0)
            throw new ApiException(409, "invalid_completion");
        var stored = await db.SourceEvidence.Where(x => x.JobId == id).ToDictionaryAsync(x => x.SourceId, x => x.Json, ct);
        if (c.Results.Destinations.Any(d => d.Evidence.Count == 0 || d.Evidence.Any(e =>
            !stored.TryGetValue(e.Id, out var original) || Write(Read<SourceEvidence>(original)) != Write(e))))
            throw new ApiException(400, "unsupported_citation");
        await db.DestinationRankings.Where(x => x.JobId == id).ExecuteDeleteAsync(ct);
        db.AddRange(c.Results.Destinations.Select(d => new RankingRow { JobId = id, Rank = d.Rank, Json = Write(d) }));
        j.ResultsJson = Write(c.Results); Stage(j, JobStatus.Completed);
    }, ct);
    public async Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct)
    {
        var j = await db.ResearchJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ApiException(404, "job_not_found");
        if (Status(j) != JobStatus.Completed) throw new ApiException(409, "results_not_ready");
        return Read<ResearchResults>(j.ResultsJson!);
    }
    public async Task<QueueInfo> QueueAsync(CancellationToken ct) => new(
        await db.ResearchJobs.CountAsync(x => x.Status == "Queued", ct),
        await db.ResearchJobs.CountAsync(x => x.LeaseToken != null, ct));
}

