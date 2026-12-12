using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
namespace CoupleTravel.AgentService.Orchestration;

public sealed class TravelAgentOrchestrator(IDatabaseServiceClient database, IGatekeeperAgent gatekeeper,
    IResearchAgent research, IRankingAgent ranking) : ITravelAgentOrchestrator
{
    public async Task ExecuteAsync(JobLease lease, CancellationToken ct)
    {
        var id = lease.Job.JobId;
        using var activity = Telemetry.Activities.StartActivity("research.workflow");
        activity?.SetTag("job.id", id);
        await gatekeeper.CheckAsync(id, lease.Job.Request, ct);
        await Stage(JobStatus.DiscoveringDestinations);
        var destinations = await research.DiscoverAsync(lease.Job.Request, ct);
        await Stage(JobStatus.CollectingSources);
        var batch = await research.CollectAsync(lease.Job.Request, destinations, ct);
        if (batch.Candidates.Count == 0) throw new InvalidOperationException("no_supported_destinations");
        await Stage(JobStatus.EvaluatingSources);
        batch = ranking.RankSources(batch);
        await database.EvidenceAsync(id, new(lease.LeaseToken, batch.Sources, batch.Candidates), ct);
        await Stage(JobStatus.RankingDestinations);
        var results = ranking.RankDestinations(id, batch);
        ct.ThrowIfCancellationRequested();
        await database.CompleteAsync(id, new(lease.LeaseToken, results), ct);
        Task Stage(JobStatus state) => database.TransitionAsync(id, new(lease.LeaseToken, state), ct);
    }
}

