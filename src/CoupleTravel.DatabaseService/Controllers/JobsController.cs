using System.ComponentModel.DataAnnotations;
using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Repositories;
using Microsoft.AspNetCore.Mvc;
namespace CoupleTravel.DatabaseService.Controllers;

[ApiController, Route("internal/v1/jobs")]
public sealed class JobsController(JobRepository jobs) : ControllerBase
{
    [HttpPost] public Task<JobView> Create(CreateJob command, CancellationToken ct) => jobs.CreateAsync(command, ct);
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<JobView>> Get(Guid id, CancellationToken ct) =>
        await jobs.GetAsync(id, ct) is { } job ? Ok(job) : NotFound();
    [HttpPost("claim")]
    public async Task<IActionResult> Claim(ClaimJob command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.WorkerId) || command.LeaseSeconds is < 10 or > 300) return BadRequest();
        var lease = await jobs.ClaimAsync(command, ct); return lease is null ? NoContent() : Ok(lease);
    }
    [HttpGet("queue")] public Task<QueueInfo> Queue(CancellationToken ct) => jobs.QueueAsync(ct);
    [HttpPost("{id:guid}/lease")]
    public async Task<IActionResult> Renew(Guid id, LeaseCommand command, CancellationToken ct)
    {
        if (command.LeaseSeconds is < 10 or > 300) return BadRequest();
        await jobs.RenewAsync(id, command, ct); return NoContent();
    }
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, TransitionCommand command, CancellationToken ct)
    { await jobs.TransitionAsync(id, command, ct); return NoContent(); }
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    { await jobs.CancelAsync(id, ct); return NoContent(); }
    [HttpPut("{id:guid}/evidence")]
    public async Task<IActionResult> Evidence(Guid id, EvidenceCommand command, CancellationToken ct)
    { await jobs.EvidenceAsync(id, command, ct); return NoContent(); }
    [HttpPut("{id:guid}/results")]
    public async Task<IActionResult> Complete(Guid id, CompleteCommand command, CancellationToken ct)
    { await jobs.CompleteAsync(id, command, ct); return NoContent(); }
    [HttpGet("{id:guid}/results")] public Task<ResearchResults> Results(Guid id, CancellationToken ct) => jobs.ResultsAsync(id, ct);
}

