using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;

namespace CoupleTravel.AgentService.Harness;

// One AI tool for each job: llm.guard, llm.plan, and llm.extract. The model gets no tools.
// Every call passes the cost limit.
public sealed class LlmTool(string name, string description, IExternalGatewayClient external, AiBudget budget)
    : IAgentTool<LlmRequest, LlmResponse>
{
    public ToolMetadata Metadata { get; } = new(name, description, typeof(LlmRequest), typeof(LlmResponse), UsesAi: true);
    public Task<LlmResponse> InvokeAsync(LlmRequest input, CancellationToken ct) => budget.RunAsync(input, () => external.GenerateAsync(input, ct));
}
