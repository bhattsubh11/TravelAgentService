using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Collection;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Controllers;

// Manual collection run. Internal network only: the Gateway has no route to this service.
[ApiController, Route("internal/v1/collection")]
public sealed class CollectionController(Collector collector, IOptions<CollectionOptions> options,
    IHostApplicationLifetime lifetime) : ControllerBase
{
    [HttpPost("runs")]
    public async Task<CollectionRunView> Run(ManualCollectionRequest request)
    {
        var all = options.Value.AllCountries.ToList();
        var wanted = request.Countries is { Count: > 0 } codes ? codes.ToHashSet(StringComparer.Ordinal) : null;
        if (wanted?.Any(code => all.All(c => c.Code != code)) == true) throw new ApiException(400, "unknown_country");
        // No names means the weekly group.
        var countries = wanted is null ? options.Value.Countries : all.Where(c => wanted.Contains(c.Code)).ToList();
        // A closed connection must not stop a run that already used searches.
        return await collector.RunAsync(CollectionTrigger.Manual, countries, lifetime.ApplicationStopping)
            ?? throw new ApiException(409, "collection_running");
    }
}
