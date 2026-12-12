using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
using Microsoft.Extensions.Options;
namespace CoupleTravel.BusinessService.Operations;

// One handler per operation. Controllers are thin entry points that only call a handler.
// A future envelope endpoint can dispatch to the same handlers without changes.
public interface IOperationHandler<in TInput, TOutput>
{
    Task<TOutput> HandleAsync(TInput input, CancellationToken ct);
}

public static class OperationNames
{
    public const string StartResearch = nameof(StartResearch);
    public const string GetJobStatus = nameof(GetJobStatus);
    public const string GetResults = nameof(GetResults);
    public const string CancelResearch = nameof(CancelResearch);
    public const string ListCountries = nameof(ListCountries);
}

public readonly record struct Unit;
public sealed record StartResearchInput(ResearchRequest Request, Guid IdempotencyKey, string CorrelationId);
public sealed record JobIdInput(Guid JobId);

// Raised when a business rule rejects one request field. The controller maps it to a 400 with a field error.
public sealed class OperationValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public sealed class CountryOptions
{
    // The website offers these countries. ListCountries returns them.
    public List<CountryInfo> Supported { get; set; } = [];
    // All countries whose content can be collected. The website gets this list in cycle R7.
    public List<CountryInfo> Collectable { get; set; } = [];
    // Countries with a serious safety warning.
    public List<string> Excluded { get; set; } = [];
}

public sealed class StartResearchHandler(IDatabaseServiceClient database, IOptions<CountryOptions> countries)
    : IOperationHandler<StartResearchInput, JobView>
{
    public Task<JobView> HandleAsync(StartResearchInput input, CancellationToken ct)
    {
        if (!countries.Value.Supported.Any(c => c.Code == input.Request.Country))
            throw new OperationValidationException("country", "Country not supported.");
        return database.CreateAsync(new(input.Request, input.CorrelationId, input.IdempotencyKey), ct);
    }
}
public sealed class GetJobStatusHandler(IDatabaseServiceClient database) : IOperationHandler<JobIdInput, JobView>
{
    public Task<JobView> HandleAsync(JobIdInput input, CancellationToken ct) => database.GetAsync(input.JobId, ct);
}
public sealed class GetResultsHandler(IDatabaseServiceClient database) : IOperationHandler<JobIdInput, ResearchResults>
{
    public Task<ResearchResults> HandleAsync(JobIdInput input, CancellationToken ct) => database.ResultsAsync(input.JobId, ct);
}
public sealed class CancelResearchHandler(IDatabaseServiceClient database) : IOperationHandler<JobIdInput, Unit>
{
    public async Task<Unit> HandleAsync(JobIdInput input, CancellationToken ct)
    {
        await database.CancelAsync(input.JobId, ct);
        return default;
    }
}
public sealed class ListCountriesHandler(IOptions<CountryOptions> countries) : IOperationHandler<Unit, IReadOnlyList<CountryInfo>>
{
    public Task<IReadOnlyList<CountryInfo>> HandleAsync(Unit input, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CountryInfo>>(countries.Value.Supported.OrderBy(c => c.Name, StringComparer.Ordinal).ToList());
}

public static class OperationRegistration
{
    public static IServiceCollection AddOperations(this IServiceCollection services)
    {
        services.AddScoped<IOperationHandler<StartResearchInput, JobView>, StartResearchHandler>();
        services.AddScoped<IOperationHandler<JobIdInput, JobView>, GetJobStatusHandler>();
        services.AddScoped<IOperationHandler<JobIdInput, ResearchResults>, GetResultsHandler>();
        services.AddScoped<IOperationHandler<JobIdInput, Unit>, CancelResearchHandler>();
        services.AddScoped<IOperationHandler<Unit, IReadOnlyList<CountryInfo>>, ListCountriesHandler>();
        return services;
    }
}
