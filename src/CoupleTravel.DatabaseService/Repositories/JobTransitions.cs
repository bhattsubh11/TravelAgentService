using CoupleTravel.Contracts;
namespace CoupleTravel.DatabaseService.Repositories;

public static class JobTransitions
{
    public static bool Terminal(JobStatus s) => s is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;
    public static bool Allowed(JobStatus from, JobStatus to) =>
        !Terminal(from) && (to is JobStatus.Failed or JobStatus.Cancelled || (from, to) switch
        {
            (JobStatus.Queued, JobStatus.PreparingResearch) => true,
            (JobStatus.PreparingResearch, JobStatus.DiscoveringDestinations) => true,
            (JobStatus.PreparingResearch, JobStatus.WaitingForCollection) => true,
            (JobStatus.WaitingForCollection, JobStatus.DiscoveringDestinations) => true,
            (JobStatus.DiscoveringDestinations, JobStatus.CollectingSources) => true,
            (JobStatus.CollectingSources, JobStatus.EvaluatingSources) => true,
            (JobStatus.EvaluatingSources, JobStatus.RankingDestinations) => true,
            (JobStatus.RankingDestinations, JobStatus.Completed) => true,
            _ => false
        });
}

