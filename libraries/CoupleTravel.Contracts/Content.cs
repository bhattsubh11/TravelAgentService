namespace CoupleTravel.Contracts;

// Internal contract: the stored content that the ranking of one country reads. No mock data.
public sealed record RankingItem(Guid ItemId, string Url, string Title, string Snippet,
    DateTimeOffset? PublishedAt, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);
public sealed record CountryContent(IReadOnlyList<RankingItem> Items, IReadOnlyList<PlaceNote> Notes);
