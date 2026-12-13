using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Repositories;
using Microsoft.AspNetCore.Mvc;
namespace CoupleTravel.DatabaseService.Controllers;

[ApiController, Route("internal/v1/collection")]
public sealed class CollectionController(CollectionRepository collection) : ControllerBase
{
    [HttpPost("runs")]
    public async Task<IActionResult> Start(StartCollectionRun command, CancellationToken ct) =>
        await collection.StartAsync(command, ct) is { } lease ? Ok(lease) : NoContent();
    [HttpPost("country-data")]
    public Task<CountryDataPlan> CountryData(CountryDataRequest command, CancellationToken ct) => collection.CountryDataAsync(command.Country, command.Start, ct);
    [HttpGet("runs/{runId:guid}")]
    public async Task<ActionResult<CollectionRunView>> Get(Guid runId, CancellationToken ct) =>
        await collection.GetAsync(runId, ct) is { } run ? Ok(run) : NotFound();
    [HttpPost("runs/{runId:guid}/items")]
    public Task<SavedItems> Save(Guid runId, SaveCollectedItems command, CancellationToken ct) => collection.SaveAsync(runId, command, ct);
    [HttpPost("runs/{runId:guid}/finish")]
    public Task<CollectionRunView> Finish(Guid runId, FinishCollectionRun command, CancellationToken ct) => collection.FinishAsync(runId, command, ct);
    [HttpGet("items/unread")]
    public Task<IReadOnlyList<StoredItem>> Unread(string country, int limit, CancellationToken ct) => collection.UnreadAsync(country, limit, ct);
    [HttpPost("runs/{runId:guid}/notes")]
    public Task<SavedNotes> Notes(Guid runId, SaveNotes command, CancellationToken ct) => collection.SaveNotesAsync(runId, command, ct);
    [HttpGet("knowledge/{country}")]
    public Task<CountryKnowledge> Knowledge(string country, CancellationToken ct) => collection.KnowledgeAsync(country, ct);
    [HttpGet("content/{country}")]
    public Task<CountryContent> Content(string country, CancellationToken ct) => collection.ContentAsync(country, ct);
    [HttpPost("searches/reserve")]
    public Task<SearchReservation> Reserve(CancellationToken ct) => collection.ReserveSearchAsync(ct);
    [HttpPost("searches/release")]
    public async Task<IActionResult> Release(CancellationToken ct)
    { await collection.ReleaseSearchAsync(ct); return NoContent(); }
}
