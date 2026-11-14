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
public sealed class TravelDbContext(DbContextOptions<TravelDbContext> options) : DbContext(options)
{
    public DbSet<ResearchJob> ResearchJobs => Set<ResearchJob>();
    public DbSet<ResearchJobStage> ResearchJobStages => Set<ResearchJobStage>();
    public DbSet<EvidenceRow> SourceEvidence => Set<EvidenceRow>();
    public DbSet<CandidateRow> CandidateDestinations => Set<CandidateRow>();
    public DbSet<RankingRow> DestinationRankings => Set<RankingRow>();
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
    }
}

