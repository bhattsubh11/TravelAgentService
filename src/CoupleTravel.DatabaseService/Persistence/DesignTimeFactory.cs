using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace CoupleTravel.DatabaseService.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<TravelDbContext>
{
    public TravelDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<TravelDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("COUPLETRAVEL_MIGRATIONS_CONNECTION") ??
            "Host=localhost;Database=coupletravel;Username=coupletravel").Options);
}

