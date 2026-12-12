namespace CoupleTravel.Contracts;

// Internal contract of the collection runs and the monthly search count. No public route uses it.
public enum CollectionTrigger { Weekly, Manual }
public enum CollectionStatus { Running, Succeeded, Failed }
public sealed record StartCollectionRun(CollectionTrigger Trigger, IReadOnlyList<string> Countries);
// The token fences writes. A run that lost its lease cannot save or finish.
public sealed record CollectionLease(Guid RunId, Guid Token);
// UrlKey and TitleKey identify repeats. TitleKey is null when the title is too short to identify a page.
public sealed record CollectedItem(string Url, string UrlKey, string? TitleKey, string Title, string Snippet,
    DateTimeOffset? PublishedAt, bool IsMock);
// One call for each finished search, also when it found nothing.
public sealed record SaveCollectedItems(Guid Token, string Country, string Query, IReadOnlyList<CollectedItem> Items);
public sealed record SavedItems(int Added, int Repeated);
public sealed record FinishCollectionRun(Guid Token, bool Succeeded, string? ErrorCode = null);
public sealed record CollectionRunView(Guid RunId, CollectionTrigger Trigger, CollectionStatus Status,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int Searches, int ItemsAdded, int ItemsRepeated,
    int ItemsDeleted, string? ErrorCode);
public sealed record SearchReservation(bool Granted, int Used, int Limit);
// No countries means all countries of the weekly group.
public sealed record ManualCollectionRequest(IReadOnlyList<string>? Countries = null);
