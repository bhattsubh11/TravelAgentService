namespace CoupleTravel.AgentService.Ranking;

// Fixed, rounded rates: units of a currency for one US dollar. They are estimates, not market rates.
public static class CurrencyTable
{
    private static readonly Dictionary<string, decimal> UnitsPerUsd = new(StringComparer.Ordinal)
    {
        ["USD"] = 1m,
        ["INR"] = 88m,
        ["EUR"] = 0.86m,
        ["GBP"] = 0.75m,
        ["SGD"] = 1.30m,
        ["JPY"] = 150m,
        ["AED"] = 3.67m,
        ["THB"] = 33m,
        ["MYR"] = 4.20m,
        ["AUD"] = 1.52m,
        ["CAD"] = 1.39m
    };

    // Null when the table does not hold the currency.
    public static decimal? FromUsd(decimal amount, string currency) =>
        UnitsPerUsd.TryGetValue(currency, out var units) ? amount * units : null;
}
