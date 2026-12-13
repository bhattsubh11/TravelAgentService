using System.Security.Cryptography;
using System.Text;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Ranking;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Options;

namespace CoupleTravel.AgentService.Agents;

// Ranks places from stored notes. No search and no AI call. User text is only compared in code.
// Use one instance (one scope) for each job: it keeps the content of the job's country.
public sealed class StoredResearchAgent(ICollectionStore store, IDestinationRankingService ranking,
    IOptions<CollectionOptions> options) : IResearchAgent
{
    private const int MaxDestinations = 10;
    private const int MaxSourcesPerDestination = 5;

    private sealed record Mention(PlaceNote Note, RankingItem Item)
    {
        public DateTimeOffset Date => Item.PublishedAt ?? Item.FirstSeenAt;
    }

    private Dictionary<string, List<Mention>> places = new(StringComparer.Ordinal);
    private DateTimeOffset newest;

    public async Task<IReadOnlyList<Place>> DiscoverAsync(ResearchRequest request, CancellationToken ct)
    {
        var content = await store.ContentAsync(request.Country, ct);
        var items = content.Items.ToDictionary(i => i.ItemId);
        var mentions = content.Notes.Where(n => !n.IsMock && items.ContainsKey(n.ItemId))
            .Select(n => new Mention(n, items[n.ItemId])).ToList();
        places = mentions.GroupBy(m => m.Note.PlaceKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        newest = mentions.Count == 0 ? default : mentions.Max(m => m.Date);
        var found = places.Where(p => Fits(request, p.Key, p.Value))
            .Select(p => Name(p.Value)).Order(StringComparer.Ordinal).Select(name => new Place(name, name)).ToList();
        return found.Count > 0 ? found : throw new TooLittleContentException(mentions.Count == 0);
    }

    public Task<ResearchBatch> CollectAsync(ResearchRequest request, IReadOnlyList<Place> destinations, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var wanted = TravelTopics.Match(request.Preferences);
        var names = destinations.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        var best = places.Values.Where(m => names.Contains(Name(m))).Select(m => Build(request, wanted, m))
            .OrderByDescending(x => ranking.DestinationScore(x.Candidate.Scores))
            .ThenBy(x => x.Candidate.Name, StringComparer.Ordinal).Take(MaxDestinations).ToList();
        List<string> warnings =
        [
            "Estimates, not verified: AI read the costs and romance ratings from web texts. Exchange rates are fixed and rounded.",
            "Costs cover daily spending at the destination for all travellers. They do not include travel from home.",
            "A score part of 50/100 can mean that the stored texts give no data."
        ];
        if (best.Any(x => x.Candidate.EstimatedCost is null))
            warnings.Add("Some places have no cost. The texts give none, or the currency has no exchange rate.");
        return Task.FromResult(new ResearchBatch(best.SelectMany(x => x.Sources).ToList(),
            best.Select(x => x.Candidate).ToList(), warnings));
    }

    private (CandidateDestination Candidate, List<SourceEvidence> Sources) Build(ResearchRequest request,
        IReadOnlyList<string> wanted, List<Mention> mentions)
    {
        var name = Name(mentions);
        var notes = mentions.Select(m => m.Note).ToList();
        var cost = PlaceScores.TripCost(PlaceScores.Median(notes.Where(n => n.DailyCostUsd is not null).Select(n => n.DailyCostUsd!.Value)), request);
        var months = PlaceScores.BestMonths(notes);
        var scores = new DestinationScores(
            PlaceScores.Budget(cost, request.Budget),
            PlaceScores.Romance(mentions.Select(m => (m.Note.Romance, PlaceScores.Recency(m.Date, newest)))),
            PlaceScores.Preferences(wanted, notes.SelectMany(n => n.Tags)),
            PlaceScores.Neutral,
            PlaceScores.Confidence(mentions.Select(m => m.Item.Url)),
            months.Count > 0 ? SeasonTable.Score(months, request.DepartureDate) : SeasonTable.Score(request.Country, request.DepartureDate));
        // The ID holds the link and the place, so one page can support two places.
        var sources = mentions.DistinctBy(m => m.Item.Url)
            .Select(m => new SourceEvidence(Id(m.Item.Url, m.Note.PlaceKey), name, m.Item.Title, m.Item.Url, m.Item.Snippet,
                m.Item.LastSeenAt, false, new(PlaceScores.Preferences(wanted, m.Note.Tags), PlaceScores.Neutral,
                    PlaceScores.Neutral, PlaceScores.Recency(m.Date, newest), PlaceScores.Neutral)))
            .OrderByDescending(s => ranking.SourceScore(s.Scores)).ThenBy(s => s.Url, StringComparer.Ordinal)
            .Take(MaxSourcesPerDestination).ToList();
        return (new(name, cost, request.Currency, scores, sources.Select(s => s.Id).ToArray(), false), sources);
    }

    // With no destination, or the country itself, every place fits. Else the place name or one of its texts must name it.
    private bool Fits(ResearchRequest request, string placeKey, List<Mention> mentions)
    {
        var wanted = AiText.Key((request.Destination ?? "").Split(',')[0]);
        var country = options.Value.AllCountries.FirstOrDefault(c => c.Code == request.Country)?.Name ?? "";
        if (wanted.Length == 0 || wanted == AiText.Key(country)) return true;
        return AiText.HasWords(placeKey, wanted) || mentions.Any(m =>
            AiText.HasWords(AiText.Key(m.Item.Title), wanted) || AiText.HasWords(AiText.Key(m.Item.Snippet), wanted));
    }

    // The most frequent spelling.
    private static string Name(List<Mention> mentions) => mentions.GroupBy(m => m.Note.Place, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;

    private static Guid Id(string url, string placeKey) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(url + "\n" + placeKey)).AsSpan(0, 16));
}
