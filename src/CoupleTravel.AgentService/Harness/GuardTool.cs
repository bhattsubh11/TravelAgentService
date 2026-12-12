using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;

namespace CoupleTravel.AgentService.Harness;

public sealed class GuardTool(IExternalGatewayClient external) : IAgentTool<LlmRequest, LlmResponse>
{
    public ToolMetadata Metadata { get; } = new("llm.guard", "Judge text with the language model. The model gets no tools.", typeof(LlmRequest), typeof(LlmResponse), UsesAi: true);
    public Task<LlmResponse> InvokeAsync(LlmRequest input, CancellationToken ct) => external.GenerateAsync(input, ct);
}
