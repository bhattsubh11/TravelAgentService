using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
using Microsoft.Extensions.Options;

namespace CoupleTravel.AgentService.Harness;

// The AI cost of one scope: one job or one collection run.
public sealed class AiBudget(IOptions<AiOptions> options)
{
    private const int DefaultOutputTokens = 1000;
    private readonly Lock gate = new();
    private decimal spent;
    public decimal SpentUsd { get { lock (gate) return Math.Round(spent, 4, MidpointRounding.ToPositiveInfinity); } }

    public async Task<LlmResponse> RunAsync(LlmRequest request, Func<Task<LlmResponse>> call)
    {
        // Worst case: one token for each input character, and all output tokens.
        var worst = Cost(request.Prompt.Length + (request.Instructions?.Length ?? 0) + (request.Schema?.Json.Length ?? 0),
            request.MaxOutputTokens ?? DefaultOutputTokens);
        lock (gate)
        {
            if (spent + worst > options.Value.MaxUsdPerRun) throw new ToolFailureException("ai_budget");
            spent += worst;
        }
        // A failed call can still cost money, so its worst case stays counted.
        var response = await call();
        var used = response.IsMock ? 0
            : response.InputTokens + response.OutputTokens == 0 ? worst
            : Cost(response.InputTokens, response.OutputTokens);
        lock (gate) spent += used - worst;
        return response;
    }

    private decimal Cost(int input, int output) =>
        (input * options.Value.InputUsdPerMillion + output * options.Value.OutputUsdPerMillion) / 1_000_000m;
}
