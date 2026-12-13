using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Ranking;

public sealed class RankingOptions
{
    public double[] SourceWeights { get; set; } = [.4, .2, .2, .1, .1];
    public double[] DestinationWeights { get; set; } = [.25, .25, .2, .1, .1, .1]; // budget, romance, preferences, season, convenience, confidence
    public static bool Valid(double[] weights, int count) => weights.Length == count && weights.All(w => double.IsFinite(w) && w >= 0) && Math.Abs(weights.Sum() - 1) < .000001;
}
public sealed class DestinationRankingService(IOptions<RankingOptions> options) : IDestinationRankingService
{
    public double SourceScore(SourceScores s) => Weighted([s.Preference, s.Quality, s.Credibility, s.Freshness, s.Budget], options.Value.SourceWeights);
    public double DestinationScore(DestinationScores s) => Weighted([s.Budget, s.Romance, s.Preferences, s.Season, s.Convenience, s.Confidence], options.Value.DestinationWeights);
    public static double Weighted(double[] values, double[] weights)
    {
        if (values.Length != weights.Length || !RankingOptions.Valid(weights, values.Length) || values.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Finite components and matching normalized nonnegative weights are required.");
        return Math.Round(values.Zip(weights, (v, w) => Math.Clamp(v, 0, 1) * w).Sum() * 100, 4);
    }
}
public sealed class RankingAgent(IDestinationRankingService ranking) : IRankingAgent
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
                x.Score, x.Candidate.Scores, Explain(x.Candidate, x.Score),
                x.Candidate.EvidenceIds.Where(sources.ContainsKey).Select(id => sources[id]).OrderByDescending(s => s.RelevanceScore).ToList(), x.Candidate.IsMock)).ToList();
        return new(jobId, ranked, batch.Warnings, ranked.Any(d => d.IsMock || d.Evidence.Any(e => e.IsMock)));
    }
    private static Explanation Explain(CandidateDestination c, double score)
    {
        var s = c.Scores;
        static string Pct(double v) => $"{Math.Clamp(v, 0, 1) * 100:F0}/100";
        var summary = c.IsMock
            ? $"Mock policy score {score:F2}/100 for {c.Name}, from the configured budget, romance, preferences, season, convenience and confidence weights."
            : $"Score {score:F2}/100 for {c.Name}, from stored web texts and the configured budget, romance, preferences, season, convenience and confidence weights.";
        return new(summary,
            [$"Budget fit {Pct(s.Budget)}", $"Romantic suitability {Pct(s.Romance)}", $"Activities and preferences {Pct(s.Preferences)}",
             $"Season {Pct(s.Season)}", $"Travel convenience {Pct(s.Convenience)}", $"Evidence confidence {Pct(s.Confidence)}"],
            c.IsMock
                ? "Mock data: costs, scores, season and example.com sources are synthetic fixtures and are not verified travel advice."
                : "Estimates from AI reading of web texts, not verified. Travel convenience is not scored yet. Confidence counts the websites that name the place.");
    }
}

