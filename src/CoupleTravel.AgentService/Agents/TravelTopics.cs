namespace CoupleTravel.AgentService.Agents;

// Fixed travel topics. Search queries use these words in place of the user's preference text.
public static class TravelTopics
{
    private static readonly (string Topic, string[] Words)[] Topics =
    [
        ("romance", ["romance", "romantic", "honeymoon"]),
        ("beach", ["beach", "island", "coast", "sea"]),
        ("nature", ["nature", "forest", "waterfall", "scenery"]),
        ("adventure", ["adventure", "hiking", "trek", "trekking", "diving", "surfing"]),
        ("luxury", ["luxury", "luxurious", "resort"]),
        ("culture", ["culture", "cultural", "temple", "heritage", "history", "museum"]),
        ("food", ["food", "cuisine", "dining", "vegetarian"]),
        ("wellness", ["wellness", "spa", "yoga"]),
        ("quiet", ["quiet", "peaceful", "calm"]),
        ("mountains", ["mountain", "hill"]),
        ("nightlife", ["nightlife", "party"]),
        ("shopping", ["shopping", "market"]),
        ("wildlife", ["wildlife", "safari"]),
        ("budget", ["budget", "cheap", "affordable"])
    ];

    public static readonly string[] Names = Topics.Select(t => t.Topic).ToArray();

    /// <summary>True when the whole text is one topic word, so it is not free text.</summary>
    public static bool IsName(string text) => Topics.Any(t => Is(text, t));

    public static IReadOnlyList<string> Match(IEnumerable<string> preferences)
    {
        var words = preferences.SelectMany(p => p.Split([' ', ',', '/', '-', '&', '+', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries)).ToList();
        return Topics.Where(t => words.Any(word => Is(word, t))).Select(t => t.Topic).ToList();
    }

    // Accepts the topic, its words, and their simple plurals.
    private static bool Is(string text, (string Topic, string[] Words) topic) => topic.Words.Append(topic.Topic).Any(w =>
        Same(text, w) || Same(text, w + "s") || Same(text, w + "es"));
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
