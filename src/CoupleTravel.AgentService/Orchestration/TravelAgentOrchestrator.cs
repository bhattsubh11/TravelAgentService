using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
namespace CoupleTravel.AgentService.Orchestration;

public sealed class TravelAgentOrchestrator(IDatabaseServiceClient database, IGatekeeperAgent gatekeeper,
    ICountryData countryData, IResearchAgent research, IRankingAgent ranking) : ITravelAgentOrchestrator
{
    public async Task ExecuteAsync(JobLease lease, CancellationToken ct)
    {
        var id = lease.Job.JobId;
        using var activity = Telemetry.Activities.StartActivity("research.workflow");
        activity?.SetTag("job.id", id);
        await gatekeeper.CheckAsync(id, lease.Job.Request, ct);
        // Only checked requests can start a collection.
        var notRefreshed = await countryData.EnsureAsync(lease.Job.Request.Country, () => Stage(JobStatus.WaitingForCollection), ct);
        await Stage(JobStatus.DiscoveringDestinations);
        IReadOnlyList<Place> destinations;
        try { destinations = await research.DiscoverAsync(lease.Job.Request, ct); }
        catch (TooLittleContentException e) when (e.NoContent && notRefreshed is not null) { throw new CountryUnavailableException(notRefreshed); }
        await Stage(JobStatus.CollectingSources);
        var batch = await research.CollectAsync(lease.Job.Request, destinations, ct);
        if (batch.Candidates.Count == 0) throw new InvalidOperationException("no_supported_destinations");
        await Stage(JobStatus.EvaluatingSources);
        batch = ranking.RankSources(batch);
        if (notRefreshed is not null)
            batch = batch with { Warnings = [.. batch.Warnings, "We could not collect new information for this country. Results can be out of date."] };
        await database.EvidenceAsync(id, new(lease.LeaseToken, batch.Sources, batch.Candidates), ct);
        await Stage(JobStatus.RankingDestinations);
        var results = ranking.RankDestinations(id, batch);
        ct.ThrowIfCancellationRequested();
        await database.CompleteAsync(id, new(lease.LeaseToken, results), ct);
        Task Stage(JobStatus state) => database.TransitionAsync(id, new(lease.LeaseToken, state), ct);
    }
}

