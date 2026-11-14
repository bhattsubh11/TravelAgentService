using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
using Microsoft.AspNetCore.Mvc;
namespace CoupleTravel.BusinessService.Controllers;

[ApiController, Route("api/v1/research/jobs")]
public sealed class ResearchController(IDatabaseServiceClient database) : ControllerBase
{
    [HttpPost, ProducesResponseType<JobAccepted>(202), ProducesResponseType<ProblemDetails>(400), ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Create(ResearchRequest request, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var idempotencyKey = Guid.NewGuid();
        if (key is not null && !Guid.TryParse(key, out idempotencyKey)) return Problem(statusCode: 400, title: "Idempotency-Key must be a UUID.");
        var job = await database.CreateAsync(new(request, HttpContext.TraceIdentifier, idempotencyKey), ct);
        var url = $"/api/v1/research/jobs/{job.JobId}";
        return Accepted(url, new JobAccepted(job.JobId, job.Status, url, url + "/results"));
    }
    [HttpGet("{jobId:guid}"), ProducesResponseType<JobView>(200), ProducesResponseType<ProblemDetails>(404)]
    public Task<JobView> Get(Guid jobId, CancellationToken ct) => database.GetAsync(jobId, ct);
    [HttpGet("{jobId:guid}/results"), ProducesResponseType<ResearchResults>(200), ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(404)]
    public Task<ResearchResults> Results(Guid jobId, CancellationToken ct) => database.ResultsAsync(jobId, ct);
    [HttpPost("{jobId:guid}/cancel"), ProducesResponseType(204), ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(404)]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken ct)
    { await database.CancelAsync(jobId, ct); return NoContent(); }
}

