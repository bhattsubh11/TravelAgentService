using CoupleTravel.Contracts;

namespace CoupleTravel.AgentService.Ranking;

// Plain code. Recent mentions, their growth against earlier mentions, and searches by users.
public static class TrendValue
{
    private const int RecentDays = 30;
    private const int MaxSearchPoints = 5;

    public static int Score(KnownPlace place, DateTimeOffset now)
    {
        var recent = place.Mentions.Count(m => m > now.AddDays(-RecentDays));
        var earlier = place.Mentions.Count - recent;
        return recent + Math.Max(0, recent - earlier) + Math.Min(place.UserSearches, MaxSearchPoints);
    }

    public static IReadOnlyList<string> Choose(IEnumerable<KnownPlace> places, DateTimeOffset now, int count) =>
        places.OrderByDescending(p => Score(p, now)).ThenBy(p => p.Name, StringComparer.Ordinal).Take(count).Select(p => p.Name).ToList();
}
