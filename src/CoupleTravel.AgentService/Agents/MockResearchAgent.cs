using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Harness;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Agents;

// Explicit fixture agent. Scores and costs are simulated and never presented as verified travel advice.
public sealed class MockResearchAgent(AgentToolHarness tools, IOptions<AgentConcurrency> options,
    IOptions<CollectionOptions> collection) : IResearchAgent
{
    // Fixture candidates used when the request names only a country.
    private static readonly Dictionary<string, string[]> CountryFixtures = new()
    {
        ["ID"] = ["Ubud", "Uluwatu", "Nusa Penida", "Gili Air"],
        ["TH"] = ["Krabi", "Koh Samui", "Chiang Mai", "Phuket"],
        ["VN"] = ["Da Nang", "Hoi An", "Da Lat", "Phu Quoc"],
        ["JP"] = ["Kyoto", "Tokyo", "Hokkaido", "Okinawa"],
        ["SG"] = ["Marina Bay", "Sentosa", "Clarke Quay"]
    };
    private static readonly string[] Styles = [" coastal retreat", " countryside", " city escape"];
    public Task<IReadOnlyList<Place>> DiscoverAsync(ResearchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<Place> places;
        if (string.IsNullOrWhiteSpace(request.Destination))
            places = CountryFixtures.TryGetValue(request.Country, out var fixtures) ? Known(fixtures)
                : Styled(collection.Value.AllCountries.FirstOrDefault(c => c.Code == request.Country)?.Name ?? request.Country);
        else if (request.Destination.Contains("bali", StringComparison.OrdinalIgnoreCase))
            places = Known(["Ubud", "Uluwatu", "Nusa Dua", "Sidemen"]);
        else
            places = Styled(request.Destination);
        return Task.FromResult(places);
        IReadOnlyList<Place> Known(string[] names) => names.Select(n => new Place(n, n)).ToList();
        // The label can hold the user's text. The search name uses the country code only.
        IReadOnlyList<Place> Styled(string label) => Styles.Select(s => new Place(label + s, request.Country + s)).ToList();
    }
    public async Task<ResearchBatch> CollectAsync(ResearchRequest request, IReadOnlyList<Place> destinations, CancellationToken ct)
    {
        var sources = new ConcurrentBag<SourceEvidence>();
        var candidates = new ConcurrentBag<CandidateDestination>();
        var warnings = new ConcurrentBag<string>();
        var topics = string.Join(' ', TravelTopics.Match(request.Preferences));
        warnings.Add("MOCK DATA: destination candidates, costs and scores are synthetic fixtures, and so are example.com links; no travel prices or citations have been verified.");
        await Parallel.ForEachAsync(destinations.Select((place, index) => (place.Name, place.SearchName, index)),
            new ParallelOptions { MaxDegreeOfParallelism = options.Value.MaxParallelDestinationsPerJob, CancellationToken = ct },
            async (item, token) =>
            {
                try
                {
                    var response = await tools.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search",
                        new($"{item.SearchName} romantic trip {topics}".TrimEnd(), 5), token);
                    var evidence = response.Hits.Where(h => Uri.TryCreate(h.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                        .Select(h =>
                        {
                            var url = Normalize(h.Url);
                            return new SourceEvidence(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(url)).AsSpan(0, 16)),
                                item.Name, h.Title, url, h.Snippet, DateTimeOffset.UtcNow, h.IsMock,
                                new(.9, .7, .5, .5, .6));
                        }).DistinctBy(s => s.Id).ToList();
                    if (evidence.Count == 0) { warnings.Add($"No supporting sources for {item.Name}."); return; }
                    foreach (var source in evidence) sources.Add(source);
                    var cost = Math.Round(request.Budget * (.65m + .1m * item.index), 2);
                    candidates.Add(new(item.Name, cost, request.Currency,
                        new(Math.Clamp((double)(request.Budget / Math.Max(cost, 1m)), 0, 1), .95 - .06 * item.index, .9 - .05 * item.index, .7, .5, SeasonTable.Score(request.Country, request.DepartureDate)),
                        evidence.Select(s => s.Id).ToArray(), true));
                }
                // A used up search count stops the job with its own error code.
                catch (Exception e) when (e is ToolFailureException { Code: not "search_budget" } or CoupleTravel.Common.ApiException or HttpRequestException)
                { warnings.Add($"Research branch failed for {item.Name}; error {e.GetType().Name}."); }
            });
        if (sources.Any(s => !s.IsMock))
            warnings.Add("Some source links come from a live web search. They do not support the mock costs or scores.");
        return new(sources.OrderBy(s => s.Url, StringComparer.Ordinal).ThenBy(s => s.Destination, StringComparer.Ordinal).DistinctBy(s => s.Id).ToList(),
            candidates.OrderBy(c => c.Name, StringComparer.Ordinal).ToList(), warnings.Order(StringComparer.Ordinal).ToList());
    }
    public static string Normalize(string url)
    {
        var uri = new UriBuilder(url) { Fragment = "" };
        return uri.Uri.AbsoluteUri.TrimEnd('/');
    }
}

