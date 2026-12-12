using CoupleTravel.Contracts;
namespace CoupleTravel.BusinessService.Application;

public interface IDatabaseServiceClient
{
    Task<JobView> CreateAsync(CreateJob request, CancellationToken ct);
    Task<JobView> GetAsync(Guid id, CancellationToken ct);
    Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct);
    Task CancelAsync(Guid id, CancellationToken ct);
}
