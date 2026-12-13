using CoupleTravel.AgentService.Ranking;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class RankingTests
{
    private readonly DestinationRankingService ranking = new(Options.Create(new RankingOptions()));
    [Fact]
    public void UsesDocumentedWeights()
    {
        Assert.Equal(76, ranking.SourceScore(new(1, .5, .8, .2, .8)), 4);
        Assert.Equal(71.5, ranking.DestinationScore(new(1, .5, .8, .7, .6, .5)), 4);
        Assert.Equal(75.5, ranking.DestinationScore(new(1, .5, .8, .7, .6, .9)), 4);
    }
    [Fact]
    public void ClampsComponentsAndRejectsNaN()
    {
        Assert.Equal(100, ranking.DestinationScore(new(2, 1, 1, 1, 1, 1)));
        Assert.Equal(0, ranking.SourceScore(new(-1, 0, 0, 0, 0)));
        Assert.Throws<ArgumentException>(() => ranking.SourceScore(new(double.NaN, 0, 0, 0, 0)));
    }
    [Fact]
    public void RankingRetainsOnlyProvidedEvidenceAndBreaksTiesByName()
    {
        var id = Guid.NewGuid();
        var source = new SourceEvidence(id, "A", "Fixture", "https://example.com/a", "Mock", DateTimeOffset.UtcNow, true, new(1, 1, 1, 1, 1));
        CandidateDestination Candidate(string name) => new(name, 100, "USD", new(1, 1, 1, 1, 1, 1), [id], true);
        var agent = new RankingAgent(ranking);
        var results = agent.RankDestinations(Guid.NewGuid(), new([source], [Candidate("B"), Candidate("A")], []));
        Assert.Equal(["A", "B"], results.Destinations.Select(d => d.Name));
        Assert.All(results.Destinations, d => Assert.Equal(id, Assert.Single(d.Evidence).Id));
    }

    [Fact]
    public void SeasonScoreUsesFixtureTableAndIsNeutralWithoutDate()
    {
        Assert.Equal(.5, SeasonTable.Score("ID", null));
        Assert.Equal(.9, SeasonTable.Score("ID", new DateOnly(2027, 7, 1)));
        Assert.Equal(.6, SeasonTable.Score("ID", new DateOnly(2027, 11, 1)));
        Assert.Equal(.3, SeasonTable.Score("ID", new DateOnly(2027, 1, 1)));
        Assert.Equal(.5, SeasonTable.Score("ZZ", new DateOnly(2027, 1, 1)));
    }
    [Fact]
    public void ExplanationIsStructuredAndLegacyStringsStillRead()
    {
        var id = Guid.NewGuid();
        var source = new SourceEvidence(id, "A", "Fixture", "https://example.com/a", "Mock", DateTimeOffset.UtcNow, true, new(1, 1, 1, 1, 1));
        var results = new RankingAgent(ranking).RankDestinations(Guid.NewGuid(),
            new([source], [new("A", 100, "USD", new(1, 1, 1, 1, 1, .9), [id], true)], []));
        var explanation = results.Destinations[0].Explanation;
        Assert.False(string.IsNullOrWhiteSpace(explanation.Summary));
        Assert.Equal(6, explanation.Highlights.Count);
        Assert.False(string.IsNullOrWhiteSpace(explanation.Limitations));
        var legacy = System.Text.Json.JsonSerializer.Deserialize<Explanation>("\"Old text\"")!;
        Assert.Equal("Old text", legacy.Summary);
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<Explanation>(System.Text.Json.JsonSerializer.Serialize(explanation))!;
        Assert.Equal(explanation.Summary, roundTrip.Summary);
        Assert.Equal(explanation.Highlights, roundTrip.Highlights);
    }
    [Fact]
    public async Task WholeCountryRequestDiscoversCountryCandidates()
    {
        var agent = new MockResearchAgent(null!, Options.Create(new AgentConcurrency()), Options.Create(new CollectionOptions()));
        var names = await agent.DiscoverAsync(new ResearchRequest { Country = "JP", Budget = 1000, DurationDays = 5, Preferences = ["food"] }, default);
        Assert.Contains("Kyoto", names.Select(p => p.Name));
        var bali = await agent.DiscoverAsync(new ResearchRequest { Country = "ID", Destination = "Bali", Budget = 1000, DurationDays = 5, Preferences = ["food"] }, default);
        Assert.Contains("Sidemen", bali.Select(p => p.Name));
    }
}
