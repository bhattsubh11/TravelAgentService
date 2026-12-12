using System.ComponentModel.DataAnnotations;
using CoupleTravel.Common;
using CoupleTravel.DatabaseService.Persistence;
using CoupleTravel.DatabaseService.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
var builder = WebApplication.CreateBuilder(args).AddServiceDefaults();
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
builder.Services.AddOptions<DatabaseConcurrency>().BindConfiguration("Concurrency:DatabaseService").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DatabaseGate>();
builder.Services.AddDbContext<TravelDbContext>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("Travel") ?? throw new InvalidOperationException("Database connection is required.")));
builder.Services.AddScoped<JobRepository>();
builder.Services.AddOptions<CollectionStorageOptions>().BindConfiguration("Collection").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddScoped<CollectionRepository>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealth>("postgres");
var app = builder.Build();
if (app.Configuration.GetValue<bool>("Database:ApplyMigrations"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TravelDbContext>().Database.MigrateAsync();
}
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/internal")) { await next(); return; }
    var gate = ctx.RequestServices.GetRequiredService<DatabaseGate>();
    await gate.Semaphore.WaitAsync(ctx.RequestAborted);
    try { await next(); } finally { gate.Semaphore.Release(); }
});
app.UseServiceDefaults();
app.Run();
public partial class Program;
public sealed class DatabaseConcurrency { [Range(1, 200)] public int MaxConcurrentOperations { get; init; } = 20; }
public sealed class DatabaseGate(IOptions<DatabaseConcurrency> options) : IDisposable
{
    public SemaphoreSlim Semaphore { get; } = new(options.Value.MaxConcurrentOperations);
    public void Dispose() => Semaphore.Dispose();
}
public sealed class DatabaseHealth(IServiceScopeFactory scopes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TravelDbContext>().Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Database unavailable");
    }
}

