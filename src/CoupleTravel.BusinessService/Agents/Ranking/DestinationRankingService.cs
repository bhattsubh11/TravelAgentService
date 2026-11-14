using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
using Microsoft.Extensions.Options;
namespace CoupleTravel.BusinessService.Agents.Ranking;

public sealed class RankingOptions
{
    public double[] SourceWeights { get; set; } = [.4, .2, .2, .1, .1];
    public double[] DestinationWeights { get; set; } = [.3, .3, .2, .1, .1];
    public static bool Valid(double[] weights) => weights.Length == 5 && weights.All(w => double.IsFinite(w) && w >= 0) && Math.Abs(weights.Sum() - 1) < .000001;
}
public sealed class DestinationRankingService(IOptions<RankingOptions> options) : IDestinationRankingService
{
    public double SourceScore(SourceScores s) => Weighted([s.Preference, s.Quality, s.Credibility, s.Freshness, s.Budget], options.Value.SourceWeights);
    public double DestinationScore(DestinationScores s) => Weighted([s.Budget, s.Romance, s.Preferences, s.Convenience, s.Confidence], options.Value.DestinationWeights);
    public static double Weighted(double[] values, double[] weights)
    {
        if (values.Length != 5 || !RankingOptions.Valid(weights) || values.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Five finite components and normalized nonnegative weights are required.");
        return Math.Round(values.Zip(weights, (v, w) => Math.Clamp(v, 0, 1) * w).Sum() * 100, 4);
    }
}
public sealed class MockRankingAgent(IDestinationRankingService ranking) : IRankingAgent
{
    public ResearchBatch RankSources(ResearchBatch batch) => batch with
    {
        Sources = batch.Sources.Select(s => s with { RelevanceScore = ranking.SourceScore(s.Scores) })
            .OrderByDescending(s => s.RelevanceScore).ThenBy(s => s.Url, StringComparer.Ordinal).ToList()
    };
    public ResearchResults RankDestinations(Guid jobId, ResearchBatch batch)
    {
        var sources = batch.Sources.ToDictionary(s => s.Id);
        var ranked = batch.Candidates.Where(c => c.EvidenceIds.Any(sources.ContainsKey))
            .Select(c => (Candidate: c, Score: ranking.DestinationScore(c.Scores)))
            .OrderByDescending(x => x.Score).ThenBy(x => x.Candidate.Name, StringComparer.Ordinal)
            .Select((x, i) => new RankedDestination(i + 1, x.Candidate.Name, x.Candidate.EstimatedCost, x.Candidate.Currency,
                x.Score, x.Candidate.Scores,
                $"Mock policy score {x.Score:F2}/100. Components use the configured budget, romance, preferences, convenience and confidence weights; estimates are synthetic.",
                x.Candidate.EvidenceIds.Where(sources.ContainsKey).Select(id => sources[id]).OrderByDescending(s => s.RelevanceScore).ToList(), x.Candidate.IsMock)).ToList();
        return new(jobId, ranked, batch.Warnings, true);
    }
}

