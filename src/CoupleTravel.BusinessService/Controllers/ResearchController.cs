using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Operations;
using Microsoft.AspNetCore.Mvc;
namespace CoupleTravel.BusinessService.Controllers;

[ApiController, Route("api/v1/research/jobs")]
public sealed class ResearchController(
    IOperationHandler<StartResearchInput, JobView> start,
    IOperationHandler<JobIdInput, JobView> status,
    IOperationHandler<JobIdInput, ResearchResults> results,
    IOperationHandler<JobIdInput, Unit> cancel) : ControllerBase
{
    [HttpPost, ProducesResponseType<JobAccepted>(202), ProducesResponseType<ValidationProblemDetails>(400), ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Create(ResearchRequest request, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var idempotencyKey = Guid.NewGuid();
        if (key is not null && !Guid.TryParse(key, out idempotencyKey)) return Problem(statusCode: 400, title: "Idempotency-Key must be a UUID.");
        JobView job;
        try { job = await start.HandleAsync(new(request, idempotencyKey, HttpContext.TraceIdentifier), ct); }
        catch (OperationValidationException e)
        {
            ModelState.AddModelError(e.Field, e.Message);
            return ValidationProblem(ModelState);
        }
        var url = $"/api/v1/research/jobs/{job.JobId}";
        return Accepted(url, new JobAccepted(job.JobId, job.Status, url, url + "/results"));
    }
    [HttpGet("{jobId:guid}"), ProducesResponseType<JobView>(200), ProducesResponseType<ProblemDetails>(404)]
    public Task<JobView> Get(Guid jobId, CancellationToken ct) => status.HandleAsync(new(jobId), ct);
    [HttpGet("{jobId:guid}/results"), ProducesResponseType<ResearchResults>(200), ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(404)]
    public Task<ResearchResults> Results(Guid jobId, CancellationToken ct) => results.HandleAsync(new(jobId), ct);
    [HttpPost("{jobId:guid}/cancel"), ProducesResponseType(204), ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(404)]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken ct)
    { await cancel.HandleAsync(new(jobId), ct); return NoContent(); }
}

[ApiController, Route("api/v1/countries")]
public sealed class CountriesController(IOperationHandler<Unit, IReadOnlyList<CountryInfo>> list) : ControllerBase
{
    [HttpGet, ProducesResponseType<IReadOnlyList<CountryInfo>>(200)]
    public Task<IReadOnlyList<CountryInfo>> Get(CancellationToken ct) => list.HandleAsync(default, ct);
}
