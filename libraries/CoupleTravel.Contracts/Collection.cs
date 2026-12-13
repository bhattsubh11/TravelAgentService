namespace CoupleTravel.Contracts;

// Internal contract of the collection runs and the monthly search count. No public route uses it.
public enum CollectionTrigger { Weekly, Manual, OnDemand }
public enum CollectionStatus { Running, Succeeded, Failed }
public sealed record StartCollectionRun(CollectionTrigger Trigger, IReadOnlyList<string> Countries);
// The token fences writes. A run that lost its lease cannot save or finish.
public sealed record CollectionLease(Guid RunId, Guid Token);
// UrlKey and TitleKey identify repeats. TitleKey is null when the title is too short to identify a page.
public sealed record CollectedItem(string Url, string UrlKey, string? TitleKey, string Title, string Snippet,
    DateTimeOffset? PublishedAt, bool IsMock);
// One call for each finished search, also when it found nothing.
public sealed record SaveCollectedItems(Guid Token, string Country, string Query, IReadOnlyList<CollectedItem> Items,
    bool Planned = false);
public sealed record SavedItems(int Added, int Repeated);
public sealed record FinishCollectionRun(Guid Token, bool Succeeded, string? ErrorCode = null, decimal AiCostUsd = 0);
public sealed record CollectionRunView(Guid RunId, CollectionTrigger Trigger, CollectionStatus Status,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int Searches, int ItemsAdded, int ItemsRepeated,
    int ItemsDeleted, string? ErrorCode, int NotesAdded = 0, decimal AiCostUsd = 0);

// A stored item that the note reader did not read yet.
public sealed record StoredItem(Guid ItemId, string Url, string Title, string Snippet, DateTimeOffset? PublishedAt, bool IsMock);
// The facts that the AI read from one stored item about one place. Romance is 0 to 1. Cost is one person for one day.
public sealed record PlaceNote(Guid ItemId, string Place, string PlaceKey, IReadOnlyList<string> Tags, double? Romance,
    decimal? DailyCostUsd, IReadOnlyList<int> Months, bool IsMock);
// ReadItemIds were read, with or without a place. BlockedItemIds did not pass the gatekeeper.
// An empty call only renews the lease of the run.
public sealed record SaveNotes(Guid Token, string Country, IReadOnlyList<Guid> ReadItemIds,
    IReadOnlyList<Guid> BlockedItemIds, IReadOnlyList<PlaceNote> Notes);
public sealed record SavedNotes(int Added);
// Mentions holds one date for each item that names the place.
public sealed record KnownPlace(string Name, IReadOnlyList<DateTimeOffset> Mentions, int UserSearches);
public sealed record CountryKnowledge(IReadOnlyList<KnownPlace> Places, IReadOnlyList<string> PastQuestions);
public sealed record SearchReservation(bool Granted, int Used, int Limit);

// Fresh: the stored content is new enough. Start: the caller must collect with the lease.
// Running: another run collects the country now. Recent: the country had its attempt for this period.
// DailyLimit: no more new countries today. SearchBudget: the monthly search count is used up.
public enum CountryDataState { Fresh, Start, Running, Recent, DailyLimit, SearchBudget }
// Start false only asks: the state can be Start, but no run is created.
public sealed record CountryDataRequest(string Country, bool Start = false);
public sealed record CountryDataPlan(CountryDataState State, CollectionLease? Lease = null);
// No countries means all countries of the weekly group.
public sealed record ManualCollectionRequest(IReadOnlyList<string>? Countries = null);
