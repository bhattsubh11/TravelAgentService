using CoupleTravel.BusinessService.Agents.Ranking;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.BusinessService.Tests;

public sealed class RankingTests
{
    private readonly DestinationRankingService ranking = new(Options.Create(new RankingOptions()));
    [Fact]
    public void UsesDocumentedWeights()
    {
        Assert.Equal(76, ranking.SourceScore(new(1, .5, .8, .2, .8)), 4);
        Assert.Equal(74, ranking.DestinationScore(new(1, .5, .8, .7, .6)), 4);
    }
    [Fact]
    public void ClampsComponentsAndRejectsNaN()
    {
        Assert.Equal(100, ranking.DestinationScore(new(2, 1, 1, 1, 1)));
        Assert.Equal(0, ranking.SourceScore(new(-1, 0, 0, 0, 0)));
        Assert.Throws<ArgumentException>(() => ranking.SourceScore(new(double.NaN, 0, 0, 0, 0)));
    }
    [Fact]
    public void RankingRetainsOnlyProvidedEvidenceAndBreaksTiesByName()
    {
        var id = Guid.NewGuid();
        var source = new SourceEvidence(id, "A", "Fixture", "https://example.com/a", "Mock", DateTimeOffset.UtcNow, true, new(1, 1, 1, 1, 1));
        CandidateDestination Candidate(string name) => new(name, 100, "USD", new(1, 1, 1, 1, 1), [id], true);
        var agent = new MockRankingAgent(ranking);
        var results = agent.RankDestinations(Guid.NewGuid(), new([source], [Candidate("B"), Candidate("A")], []));
        Assert.Equal(["A", "B"], results.Destinations.Select(d => d.Name));
        Assert.All(results.Destinations, d => Assert.Equal(id, Assert.Single(d.Evidence).Id));
    }
}

