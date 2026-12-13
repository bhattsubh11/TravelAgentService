using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
namespace CoupleTravel.DatabaseService.Repositories;

public sealed class CollectionStorageOptions
{
    [Range(1, 3650)] public int RetentionDays { get; init; } = 180;
    [Range(1, 365)] public int WeeklyIntervalDays { get; init; } = 7;
    [Range(60, 3600)] public int RunLeaseSeconds { get; init; } = 300;
    [Range(0, 1000000)] public int MonthlySearchLimit { get; init; } = 1000;
    // Research on demand: data newer than this is used without a new collection.
    [Range(1, 365)] public int FreshDays { get; init; } = 30;
    [Range(0, 100)] public int DailyNewCountryLimit { get; init; } = 5;
    // One on-demand attempt for each country in this period, also after a failure.
    [Range(0, 720)] public int OnDemandRetryHours { get; init; } = 24;
}

public sealed class CollectionRepository(TravelDbContext db, TimeProvider clock, IOptions<CollectionStorageOptions> options)
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private DateTimeOffset Lease => Now.AddSeconds(options.Value.RunLeaseSeconds);
    private string Month => Now.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // Returns null when a weekly run is not due, or when another run is active.
    public async Task<CollectionLease?> StartAsync(StartCollectionRun command, CancellationToken ct)
    {
        if (command.Trigger is not (CollectionTrigger.Weekly or CollectionTrigger.Manual) || command.Countries.Count is < 1 or > 60 || !command.Countries.All(IsCountry))
            throw new ApiException(400, "invalid_collection");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One caller at a time decides whether a run starts.
        await LockStartAsync(ct);
        var now = Now;
        var running = nameof(CollectionStatus.Running);
        // A weekly or manual run waits for all other runs, on-demand runs included.
        var blocked = await db.CollectionRuns.AnyAsync(x => x.Status == running, ct);
        if (!blocked && command.Trigger == CollectionTrigger.Weekly)
        {
            // A failed run also counts. An automatic retry could use all the searches of the month.
            var weekly = nameof(CollectionTrigger.Weekly);
            var due = now.AddDays(-options.Value.WeeklyIntervalDays);
            blocked = await db.CollectionRuns.AnyAsync(x => x.Trigger == weekly && x.StartedAt > due, ct);
        }
        if (blocked) { await tx.CommitAsync(ct); return null; }
        var lease = Add(command.Trigger, command.Countries);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return lease;
    }

    // Decides for one research job whether its country must be collected first.
    // On-demand runs of different countries can run at the same time. One country has one active run.
    public async Task<CountryDataPlan> CountryDataAsync(string country, bool start, CancellationToken ct)
    {
        if (!IsCountry(country)) throw new ApiException(400, "invalid_collection");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockStartAsync(ct);
        var (state, lease) = await DecideAsync(country, start, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(state, lease);
    }

    private async Task<(CountryDataState, CollectionLease?)> DecideAsync(string country, bool start, CancellationToken ct)
    {
        var now = Now;
        var running = nameof(CollectionStatus.Running);
        var listed = JsonSerializer.Serialize(new[] { country });
        var runs = db.CollectionRuns.Where(x => EF.Functions.JsonContains(x.CountriesJson, listed));
        var onDemand = nameof(CollectionTrigger.OnDemand);
        var active = await runs.Where(x => x.Status == running).Select(x => x.Trigger).ToListAsync(ct);
        // A new country is shown when its collection is complete, not while it is partly read.
        if (active.Contains(onDemand)) return (CountryDataState.Running, null);
        // Fresh: a real note stands on a real item that a search found lately.
        var since = now.AddDays(-options.Value.FreshDays);
        if (await (from note in db.PlaceNotes
                   join item in db.ContentItems on note.ItemId equals item.Id
                   where note.Country == country && !note.IsMock && !item.IsMock && item.LastSeenAt > since
                   select note.Id).AnyAsync(ct)) return (CountryDataState.Fresh, null);
        // A weekly or manual run collects this country now.
        if (active.Count > 0) return (CountryDataState.Running, null);
        // A run that stopped with its service ("abandoned") can start again.
        var retryAfter = now.AddHours(-options.Value.OnDemandRetryHours);
        if (await runs.AnyAsync(x => x.Trigger == onDemand && x.StartedAt > retryAfter && x.ErrorCode != "abandoned", ct))
            return (CountryDataState.Recent, null);
        // The day is the UTC day.
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        if (await db.CollectionRuns.CountAsync(x => x.Trigger == onDemand && x.StartedAt >= today, ct) >= options.Value.DailyNewCountryLimit)
            return (CountryDataState.DailyLimit, null);
        var month = Month;
        var used = await db.SearchUsage.AsNoTracking().Where(x => x.Month == month).Select(x => x.Count).SingleOrDefaultAsync(ct);
        if (used >= options.Value.MonthlySearchLimit) return (CountryDataState.SearchBudget, null);
        return (CountryDataState.Start, start ? Add(CollectionTrigger.OnDemand, [country]) : null);
    }

    // One caller at a time decides whether a run starts. A run that lost its lease is marked as failed first.
    private async Task LockStartAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(727001)", ct);
        var now = Now;
        var running = nameof(CollectionStatus.Running);
        foreach (var stale in await db.CollectionRuns.Where(x => x.Status == running && x.LeaseExpiresAt <= now).ToListAsync(ct))
        {
            stale.Status = nameof(CollectionStatus.Failed); stale.ErrorCode = "abandoned"; stale.FinishedAt = now;
            stale.LeaseToken = null; stale.LeaseExpiresAt = null;
        }
        await db.SaveChangesAsync(ct);
    }

    private CollectionLease Add(CollectionTrigger trigger, IReadOnlyList<string> countries)
    {
        var run = new CollectionRunRow
        {
            Id = Guid.NewGuid(),
            Trigger = trigger.ToString(),
            Status = nameof(CollectionStatus.Running),
            CountriesJson = JsonSerializer.Serialize(countries),
            StartedAt = Now,
            LeaseToken = Guid.NewGuid(),
            LeaseExpiresAt = Lease
        };
        db.Add(run);
        return new(run.Id, run.LeaseToken.Value);
    }

    public async Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems command, CancellationToken ct)
    {
        if (!IsCountry(command.Country) || command.Query is not { Length: > 0 and <= 500 } ||
            command.Items.Count > 20 || !command.Items.All(IsValid))
            throw new ApiException(400, "invalid_collection");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await Owned(runId, command.Token, ct);
        var urlKeys = command.Items.Select(i => i.UrlKey).ToList();
        var titleKeys = command.Items.Select(i => i.TitleKey).OfType<string>().ToList();
        var known = await db.ContentItems
            .Where(x => x.Country == command.Country && (urlKeys.Contains(x.UrlKey) || x.TitleKey != null && titleKeys.Contains(x.TitleKey)))
            .ToListAsync(ct);
        var now = Now;
        int added = 0, repeated = 0;
        foreach (var item in command.Items)
        {
            var row = known.FirstOrDefault(x => x.UrlKey == item.UrlKey || item.TitleKey is not null && x.TitleKey == item.TitleKey);
            if (row is null)
            {
                row = new ContentItemRow
                {
                    Id = Guid.NewGuid(),
                    Country = command.Country,
                    Url = item.Url,
                    UrlKey = item.UrlKey,
                    TitleKey = item.TitleKey,
                    Title = item.Title,
                    Snippet = item.Snippet,
                    Query = command.Query,
                    PublishedAt = item.PublishedAt?.ToUniversalTime(),
                    FirstSeenAt = now,
                    LastSeenAt = now,
                    IsMock = item.IsMock
                };
                db.Add(row); known.Add(row); added++;
                continue;
            }
            row.LastSeenAt = now;
            row.PublishedAt ??= item.PublishedAt?.ToUniversalTime();
            row.IsMock &= item.IsMock;
            repeated++;
        }
        db.Add(new CollectionQuestionRow
        { Country = command.Country, Question = command.Query, IsPlanned = command.Planned, ItemsAdded = added, AskedAt = now });
        run.Searches++; run.ItemsAdded += added; run.ItemsRepeated += repeated;
        run.HasLiveItems |= command.Items.Any(i => !i.IsMock);
        run.LeaseExpiresAt = Lease;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(added, repeated);
    }

    // Old items are deleted here only, in the same transaction that marks the run as successful.
    public async Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun command, CancellationToken ct)
    {
        if (command.ErrorCode is { Length: > 64 } || command.AiCostUsd is < 0 or > 1000) throw new ApiException(400, "invalid_collection");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await Owned(runId, command.Token, ct);
        var now = Now;
        run.Status = (command.Succeeded ? CollectionStatus.Succeeded : CollectionStatus.Failed).ToString();
        run.ErrorCode = command.Succeeded ? null : command.ErrorCode;
        run.FinishedAt = now; run.LeaseToken = null; run.LeaseExpiresAt = null;
        run.AiCostUsd = command.AiCostUsd;
        if (command.Succeeded)
        {
            // A run that saw mock data only must not delete stored real data.
            var cutoff = now.AddDays(-options.Value.RetentionDays);
            var live = run.HasLiveItems;
            var items = db.ContentItems.Where(x => x.LastSeenAt < cutoff && (live || x.IsMock));
            var questions = db.CollectionQuestions.Where(x => x.AskedAt < cutoff);
            // An on-demand run deletes old data of its own country only. Other runs can be active.
            if (run.Trigger == nameof(CollectionTrigger.OnDemand))
            {
                var countries = JsonSerializer.Deserialize<List<string>>(run.CountriesJson)!;
                items = items.Where(x => countries.Contains(x.Country));
                questions = questions.Where(x => countries.Contains(x.Country));
            }
            run.ItemsDeleted = await items.ExecuteDeleteAsync(ct);
            // The notes go with their items. Old questions can be asked again.
            await questions.ExecuteDeleteAsync(ct);
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return View(run);
    }

    public async Task<CollectionRunView?> GetAsync(Guid runId, CancellationToken ct) =>
        await db.CollectionRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == runId, ct) is { } run ? View(run) : null;

    // Real items first, then the oldest.
    public async Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct)
    {
        if (!IsCountry(country) || limit is < 1 or > 200) throw new ApiException(400, "invalid_collection");
        return await db.ContentItems.AsNoTracking().Where(x => x.Country == country && x.ReadState == null)
            .OrderBy(x => x.IsMock).ThenBy(x => x.FirstSeenAt).ThenBy(x => x.UrlKey).Take(limit)
            .Select(x => new StoredItem(x.Id, x.Url, x.Title, x.Snippet, x.PublishedAt, x.IsMock)).ToListAsync(ct);
    }

    public async Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes command, CancellationToken ct)
    {
        var read = command.ReadItemIds.ToHashSet();
        var ids = read.Concat(command.BlockedItemIds).ToList();
        if (!IsCountry(command.Country) || ids.Count > 200 || ids.Distinct().Count() != ids.Count ||
            command.Notes.Count > 1000 || !command.Notes.All(n => IsValid(n) && read.Contains(n.ItemId)))
            throw new ApiException(400, "invalid_collection");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await Owned(runId, command.Token, ct);
        var items = await db.ContentItems.Where(x => ids.Contains(x.Id) && x.Country == command.Country && x.ReadState == null)
            .ToListAsync(ct);
        // Every note must point to a stored item of this country.
        if (items.Count != ids.Count) throw new ApiException(400, "invalid_collection");
        foreach (var item in items) item.ReadState = read.Contains(item.Id) ? "Read" : "Blocked";
        var notes = command.Notes.DistinctBy(n => (n.ItemId, n.PlaceKey)).ToList();
        var now = Now;
        db.AddRange(notes.Select(n => new PlaceNoteRow
        {
            Id = Guid.NewGuid(),
            ItemId = n.ItemId,
            Country = command.Country,
            Place = n.Place,
            PlaceKey = n.PlaceKey,
            TagsJson = JsonSerializer.Serialize(n.Tags),
            Romance = n.Romance,
            DailyCostUsd = n.DailyCostUsd,
            MonthsJson = JsonSerializer.Serialize(n.Months),
            CreatedAt = now,
            IsMock = n.IsMock
        }));
        run.NotesAdded += notes.Count;
        run.LeaseExpiresAt = Lease;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(notes.Count);
    }

    // Stored content of one country for the ranking. Mock data never counts here.
    public async Task<CountryContent> ContentAsync(string country, CancellationToken ct)
    {
        if (!IsCountry(country)) throw new ApiException(400, "invalid_collection");
        var rows = await db.PlaceNotes.AsNoTracking().Where(x => x.Country == country && !x.IsMock)
            .OrderBy(x => x.PlaceKey).ThenBy(x => x.ItemId).ToListAsync(ct);
        var ids = db.PlaceNotes.Where(x => x.Country == country && !x.IsMock).Select(x => x.ItemId);
        var items = await db.ContentItems.AsNoTracking().Where(x => ids.Contains(x.Id)).OrderBy(x => x.UrlKey)
            .Select(x => new RankingItem(x.Id, x.Url, x.Title, x.Snippet, x.PublishedAt, x.FirstSeenAt, x.LastSeenAt))
            .ToListAsync(ct);
        return new(items, rows.Select(n => new PlaceNote(n.ItemId, n.Place, n.PlaceKey,
            JsonSerializer.Deserialize<List<string>>(n.TagsJson)!, n.Romance, n.DailyCostUsd,
            JsonSerializer.Deserialize<List<int>>(n.MonthsJson)!, n.IsMock)).ToList());
    }

    // Known places and past questions for the planner. User text is only compared here; it never leaves.
    public async Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct)
    {
        if (!IsCountry(country)) throw new ApiException(400, "invalid_collection");
        var notes = await (from note in db.PlaceNotes.AsNoTracking()
                           join item in db.ContentItems.AsNoTracking() on note.ItemId equals item.Id
                           where note.Country == country
                           select new { note.ItemId, note.Place, note.PlaceKey, note.IsMock, item.PublishedAt, item.FirstSeenAt })
            .ToListAsync(ct);
        // When real notes exist, mock notes do not count.
        if (notes.Any(n => !n.IsMock)) notes = notes.Where(n => !n.IsMock).ToList();
        var since = Now.AddDays(-options.Value.RetentionDays);
        var searched = await db.Database.SqlQuery<string>($"""
            SELECT lower(btrim("RequestJson"->>'destination')) AS "Value" FROM "ResearchJobs"
            WHERE "RequestJson"->>'country' = {country} AND "RequestJson"->>'destination' IS NOT NULL
              AND "CreatedAt" > {since} AND "ErrorCode" IS DISTINCT FROM 'request_rejected'
            """).ToListAsync(ct);
        var places = notes.GroupBy(n => n.PlaceKey, StringComparer.Ordinal).Select(group =>
        {
            // The most frequent spelling.
            var name = group.GroupBy(n => n.Place, StringComparer.Ordinal).OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            return new KnownPlace(name, group.DistinctBy(n => n.ItemId).Select(n => n.PublishedAt ?? n.FirstSeenAt).Order().ToList(),
                searched.Count(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase)));
        }).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        var questions = await db.CollectionQuestions.AsNoTracking().Where(x => x.Country == country)
            .GroupBy(x => x.Question).Select(g => new { Question = g.Key, At = g.Max(x => x.AskedAt) })
            .OrderByDescending(x => x.At).Take(200).Select(x => x.Question).ToListAsync(ct);
        return new(places, questions);
    }

    // One statement, so parallel callers cannot pass the limit.
    public async Task<SearchReservation> ReserveSearchAsync(CancellationToken ct)
    {
        var month = Month;
        var limit = options.Value.MonthlySearchLimit;
        var changed = limit == 0 ? 0 : await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "SearchUsage" ("Month", "Count") VALUES ({month}, 1)
            ON CONFLICT ("Month") DO UPDATE SET "Count" = "SearchUsage"."Count" + 1 WHERE "SearchUsage"."Count" < {limit}
            """, ct);
        var used = await db.SearchUsage.AsNoTracking().Where(x => x.Month == month).Select(x => x.Count).SingleOrDefaultAsync(ct);
        return new(changed == 1, used, limit);
    }

    // For a search that cost nothing (mock provider).
    public async Task ReleaseSearchAsync(CancellationToken ct)
    {
        var month = Month;
        await db.SearchUsage.Where(x => x.Month == month && x.Count > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Count, x => x.Count - 1), ct);
    }

    private async Task<CollectionRunRow> Owned(Guid runId, Guid token, CancellationToken ct)
    {
        var run = await db.CollectionRuns
            .FromSqlInterpolated($"""SELECT * FROM "CollectionRuns" WHERE "Id" = {runId} FOR UPDATE""")
            .SingleOrDefaultAsync(ct) ?? throw new ApiException(404, "run_not_found");
        if (run.Status != nameof(CollectionStatus.Running) || run.LeaseToken != token || run.LeaseExpiresAt <= Now)
            throw new ApiException(409, "lease_lost");
        return run;
    }

    private static bool IsCountry(string code) => code is { Length: 2 } && code.All(char.IsAsciiLetterUpper);
    // Title, link, short text, and dates only. No full pages.
    private static bool IsValid(CollectedItem i) =>
        i.Url is { Length: <= 2000 } && Uri.TryCreate(i.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" &&
        i.UrlKey is { Length: > 0 and <= 2000 } && i.TitleKey is null or { Length: <= 600 } &&
        i.Title is { Length: > 0 and <= 300 } && i.Snippet is { Length: <= 1000 };

    private static bool IsValid(PlaceNote n) =>
        n.Place is { Length: > 0 and <= 60 } && n.PlaceKey is { Length: > 0 and <= 60 } &&
        n.Tags.Count <= 20 && n.Tags.All(t => t is { Length: > 0 and <= 30 }) &&
        n.Romance is null or (>= 0 and <= 1) && n.DailyCostUsd is null or (> 0 and <= 10000) &&
        n.Months.Count <= 12 && n.Months.All(m => m is >= 1 and <= 12);

    private static CollectionRunView View(CollectionRunRow r) => new(r.Id, Enum.Parse<CollectionTrigger>(r.Trigger),
        Enum.Parse<CollectionStatus>(r.Status), r.StartedAt, r.FinishedAt, r.Searches, r.ItemsAdded, r.ItemsRepeated,
        r.ItemsDeleted, r.ErrorCode, r.NotesAdded, r.AiCostUsd);
}
