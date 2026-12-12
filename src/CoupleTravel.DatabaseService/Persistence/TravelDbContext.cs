using Microsoft.EntityFrameworkCore;
namespace CoupleTravel.DatabaseService.Persistence;

public sealed class ResearchJob
{
    public Guid Id { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestJson { get; set; } = "";
    public string Status { get; set; } = "Queued";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? WorkerId { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public int Attempt { get; set; }
    public string? ErrorCode { get; set; }
    public string? ResultsJson { get; set; }
}
public sealed class ResearchJobStage
{
    public long Id { get; set; }
    public Guid JobId { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public int Attempt { get; set; }
}
public sealed class EvidenceRow
{
    public Guid JobId { get; set; }
    public Guid SourceId { get; set; }
    public string Json { get; set; } = "";
}
public sealed class CandidateRow
{
    public Guid JobId { get; set; }
    public string Name { get; set; } = "";
    public string Json { get; set; } = "";
}
public sealed class RankingRow
{
    public Guid JobId { get; set; }
    public int Rank { get; set; }
    public string Json { get; set; } = "";
}
// Stored data: title, link, short text, dates, and the question that found it. No full pages, no author names.
public sealed class ContentItemRow
{
    public Guid Id { get; set; }
    public string Country { get; set; } = "";
    public string Url { get; set; } = "";
    public string UrlKey { get; set; } = "";
    public string? TitleKey { get; set; }
    public string Title { get; set; } = "";
    public string Snippet { get; set; } = "";
    public string Query { get; set; } = "";
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public bool IsMock { get; set; }
}
public sealed class CollectionRunRow
{
    public Guid Id { get; set; }
    public string Trigger { get; set; } = "";
    public string Status { get; set; } = "";
    public string CountriesJson { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public int Searches { get; set; }
    public int ItemsAdded { get; set; }
    public int ItemsRepeated { get; set; }
    public int ItemsDeleted { get; set; }
    public bool HasLiveItems { get; set; }
    public string? ErrorCode { get; set; }
}
public sealed class SearchUsageRow
{
    public string Month { get; set; } = "";
    public int Count { get; set; }
}
public sealed class TravelDbContext(DbContextOptions<TravelDbContext> options) : DbContext(options)
{
    public DbSet<ResearchJob> ResearchJobs => Set<ResearchJob>();
    public DbSet<ResearchJobStage> ResearchJobStages => Set<ResearchJobStage>();
    public DbSet<EvidenceRow> SourceEvidence => Set<EvidenceRow>();
    public DbSet<CandidateRow> CandidateDestinations => Set<CandidateRow>();
    public DbSet<RankingRow> DestinationRankings => Set<RankingRow>();
    public DbSet<ContentItemRow> ContentItems => Set<ContentItemRow>();
    public DbSet<CollectionRunRow> CollectionRuns => Set<CollectionRunRow>();
    public DbSet<SearchUsageRow> SearchUsage => Set<SearchUsageRow>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<ResearchJob>(e =>
        {
            e.HasKey(x => x.Id); e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.Status, x.LeaseExpiresAt, x.CreatedAt });
            e.Property(x => x.RequestJson).HasColumnType("jsonb");
            e.Property(x => x.ResultsJson).HasColumnType("jsonb");
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(40);
        });
        m.Entity<ResearchJobStage>(e =>
        {
            e.HasKey(x => x.Id); e.HasIndex(x => x.JobId);
            e.HasOne<ResearchJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<EvidenceRow>(e =>
        {
            e.HasKey(x => new { x.JobId, x.SourceId }); e.Property(x => x.Json).HasColumnType("jsonb");
            e.HasOne<ResearchJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CandidateRow>(e =>
        {
            e.HasKey(x => new { x.JobId, x.Name }); e.Property(x => x.Json).HasColumnType("jsonb");
            e.HasOne<ResearchJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<RankingRow>(e =>
        {
            e.HasKey(x => new { x.JobId, x.Rank }); e.Property(x => x.Json).HasColumnType("jsonb");
            e.HasOne<ResearchJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ContentItemRow>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Country, x.UrlKey }).IsUnique();
            e.HasIndex(x => new { x.Country, x.TitleKey });
            e.HasIndex(x => x.LastSeenAt);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Url).HasMaxLength(2000);
            e.Property(x => x.UrlKey).HasMaxLength(2000);
            e.Property(x => x.TitleKey).HasMaxLength(600);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Snippet).HasMaxLength(1000);
            e.Property(x => x.Query).HasMaxLength(500);
        });
        m.Entity<CollectionRunRow>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Trigger, x.StartedAt });
            e.Property(x => x.Trigger).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.CountriesJson).HasColumnType("jsonb");
            e.Property(x => x.ErrorCode).HasMaxLength(64);
        });
        m.Entity<SearchUsageRow>(e =>
        {
            e.HasKey(x => x.Month);
            e.Property(x => x.Month).HasMaxLength(7);
        });
    }
}

