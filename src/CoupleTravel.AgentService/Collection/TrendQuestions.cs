namespace CoupleTravel.AgentService.Collection;

// Fixed questions for travellers from India. They hold no user text.
public static class TrendQuestions
{
    public static IReadOnlyList<string> For(string country, int year) =>
    [
        $"trending places in {country} for Indian travellers {year}",
        $"best places to visit in {country} from India travel blog",
        $"{country} trip cost in Indian rupees travel blog",
        $"best time to visit {country} for Indian tourists",
        $"offbeat places in {country} travel blog {year}"
    ];
}
