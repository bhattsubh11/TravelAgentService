using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.BusinessService.Agents.Harness;
using Microsoft.Extensions.Options;
namespace CoupleTravel.BusinessService.Agents.Research;

// Explicit fixture agent. Scores and costs are simulated and never presented as verified travel advice.
public sealed class MockResearchAgent(AgentToolHarness tools, IOptions<BusinessConcurrency> options) : IResearchAgent
{
    public Task<IReadOnlyList<string>> DiscoverAsync(ResearchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<string> names = request.Destination.Contains("bali", StringComparison.OrdinalIgnoreCase)
            ? ["Ubud", "Uluwatu", "Nusa Dua", "Sidemen"]
            : [request.Destination + " coastal retreat", request.Destination + " countryside", request.Destination + " city escape"];
        return Task.FromResult(names);
    }
    public async Task<ResearchBatch> CollectAsync(ResearchRequest request, IReadOnlyList<string> destinations, CancellationToken ct)
    {
        var sources = new ConcurrentBag<SourceEvidence>();
        var candidates = new ConcurrentBag<CandidateDestination>();
        var warnings = new ConcurrentBag<string>();
        warnings.Add("MOCK DATA: destination candidates, costs, scores and example.com evidence are synthetic fixtures; no travel prices or citations have been verified.");
        await Parallel.ForEachAsync(destinations.Select((name, index) => (name, index)),
            new ParallelOptions { MaxDegreeOfParallelism = options.Value.MaxParallelDestinationsPerJob, CancellationToken = ct },
            async (item, token) =>
            {
                try
                {
                    var response = await tools.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search",
                        new($"{item.name} romantic trip {string.Join(' ', request.Preferences)}", 5), token);
                    var evidence = response.Hits.Where(h => Uri.TryCreate(h.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                        .Select(h =>
                        {
                            var url = Normalize(h.Url);
                            return new SourceEvidence(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(url)).AsSpan(0, 16)),
                                item.name, h.Title, url, h.Snippet, DateTimeOffset.UtcNow, h.IsMock,
                                new(.9, .7, .5, .5, .6));
                        }).DistinctBy(s => s.Id).ToList();
                    if (evidence.Count == 0) { warnings.Add($"No supporting sources for {item.name}."); return; }
                    foreach (var source in evidence) sources.Add(source);
                    var cost = Math.Round(request.Budget * (.65m + .1m * item.index), 2);
                    candidates.Add(new(item.name, cost, request.Currency,
                        new(Math.Clamp((double)(request.Budget / Math.Max(cost, 1m)), 0, 1), .95 - .06 * item.index, .9 - .05 * item.index, .7, .5),
                        evidence.Select(s => s.Id).ToArray(), true));
                }
                catch (Exception e) when (e is ToolFailureException or CoupleTravel.Common.ApiException or HttpRequestException)
                { warnings.Add($"Research branch failed for {item.name}; error {e.GetType().Name}."); }
            });
        return new(sources.OrderBy(s => s.Url, StringComparer.Ordinal).ThenBy(s => s.Destination, StringComparer.Ordinal).DistinctBy(s => s.Id).ToList(),
            candidates.OrderBy(c => c.Name, StringComparer.Ordinal).ToList(), warnings.Order(StringComparer.Ordinal).ToList());
    }
    public static string Normalize(string url)
    {
        var uri = new UriBuilder(url) { Fragment = "" };
        return uri.Uri.AbsoluteUri.TrimEnd('/');
    }
}

