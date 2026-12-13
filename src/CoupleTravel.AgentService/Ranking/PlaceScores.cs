using CoupleTravel.Contracts;

namespace CoupleTravel.AgentService.Ranking;

// Plain code for the score parts of one place. No clock and no AI, so the same data gives the same value.
public static class PlaceScores
{
    public const double Neutral = 0.5;
    private const double HalfLifeDays = 90;
    private const int FullConfidenceSites = 5;

    // 1 for the newest date, then half for each 90 days. The reference is the newest stored date, not today.
    public static double Recency(DateTimeOffset date, DateTimeOffset newest) =>
        Math.Pow(2, -Math.Max(0, (newest - date).TotalDays) / HalfLifeDays);

    // Average rating. A newer item counts more.
    public static double Romance(IEnumerable<(double? Romance, double Weight)> ratings)
    {
        double total = 0, weights = 0;
        foreach (var (romance, weight) in ratings)
            if (romance is { } value) { total += value * weight; weights += weight; }
        return weights > 0 ? total / weights : Neutral;
    }

    // Median of the daily costs, so one very high or very low value has little effect.
    public static decimal? Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0) return null;
        return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    }

    // Cost of the whole group for the whole trip, in the request currency. Travel from home is not part of it.
    public static decimal? TripCost(decimal? dailyUsd, ResearchRequest request) =>
        dailyUsd is { } daily && CurrencyTable.FromUsd(daily * request.DurationDays * request.Travellers, request.Currency) is { } cost
            ? Math.Round(cost, 2) : null;

    public static double Budget(decimal? cost, decimal budget) =>
        cost is > 0 ? Math.Clamp((double)(budget / cost.Value), 0, 1) : Neutral;

    // Share of the wanted topics that the tags hold.
    public static double Preferences(IReadOnlyCollection<string> wanted, IEnumerable<string> tags)
    {
        if (wanted.Count == 0) return Neutral;
        var held = tags.ToHashSet(StringComparer.Ordinal);
        return (double)wanted.Count(held.Contains) / wanted.Count;
    }

    // Months that at least half as many notes name as the most named month.
    public static IReadOnlyList<int> BestMonths(IEnumerable<PlaceNote> notes)
    {
        var counts = notes.SelectMany(n => n.Months).GroupBy(m => m).Select(g => (Month: g.Key, Count: g.Count())).ToList();
        if (counts.Count == 0) return [];
        var most = counts.Max(c => c.Count);
        return counts.Where(c => c.Count * 2 >= most).Select(c => c.Month).Order().ToList();
    }

    public static double Confidence(IEnumerable<string> urls) =>
        Math.Min(1, (double)urls.Select(Site).Distinct(StringComparer.OrdinalIgnoreCase).Count() / FullConfidenceSites);

    private static string Site(string url)
    {
        var host = new Uri(url).Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }
}
