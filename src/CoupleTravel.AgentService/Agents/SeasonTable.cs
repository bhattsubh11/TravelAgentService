using CoupleTravel.Contracts;
namespace CoupleTravel.AgentService.Agents;

// Fixed fixture table of good travel months for each country. Synthetic, not real climate data.
public static class SeasonTable
{
    public const double Neutral = 0.5;
    private static readonly Dictionary<string, int[]> BestMonths = new()
    {
        ["ID"] = [4, 5, 6, 7, 8, 9, 10],
        ["TH"] = [11, 12, 1, 2],
        ["VN"] = [2, 3, 4],
        ["JP"] = [3, 4, 5, 10, 11],
        ["SG"] = [2, 3, 4, 5, 6, 7],
        ["IN"] = [10, 11, 12, 1, 2, 3],
        ["AE"] = [11, 12, 1, 2, 3],
        ["MY"] = [1, 2, 3, 6, 7, 8],
        ["MV"] = [11, 12, 1, 2, 3, 4],
        ["LK"] = [12, 1, 2, 3],
        ["NP"] = [3, 4, 10, 11]
    };
    // 0.9 in a best month, 0.6 in an adjacent month, 0.3 otherwise, 0.5 when unknown.
    public static double Score(string country, DateOnly? departure)
    {
        return BestMonths.TryGetValue(country, out var best) ? Score(best, departure) : Neutral;
    }
    public static double Score(IReadOnlyCollection<int> best, DateOnly? departure)
    {
        if (departure is not { } date || best.Count == 0) return Neutral;
        if (best.Contains(date.Month)) return .9;
        var previous = date.Month == 1 ? 12 : date.Month - 1;
        var next = date.Month == 12 ? 1 : date.Month + 1;
        return best.Contains(previous) || best.Contains(next) ? .6 : .3;
    }
}
