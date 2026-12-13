using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.AgentService.Application;

public sealed class AgentConcurrency
{
    [Range(1, 32)] public int MaxConcurrentResearchJobs { get; init; } = 4;
    [Range(1, 16)] public int MaxParallelAgentsPerJob { get; init; } = 3;
    [Range(1, 20)] public int MaxParallelDestinationsPerJob { get; init; } = 4;
}
public sealed class WorkerOptions
{
    public bool Enabled { get; init; } = true;
    [Range(10, 300)] public int LeaseSeconds { get; init; } = 60;
    [Range(1, 60)] public int RenewSeconds { get; init; } = 15;
    [Range(1, 3600)] public int JobTimeoutSeconds { get; init; } = 300;
    [Range(10, 10000)] public int PollMilliseconds { get; init; } = 1000;
}
// Mock: research results are fixtures. Stored: results come from stored content of live collection runs.
public enum ResearchMode { Mock, Stored }
public sealed class ResearchOptions
{
    public ResearchMode Mode { get; init; } = ResearchMode.Mock;
}
public sealed class CollectionOptions
{
    // The weekly schedule. It is off by default, because a live search uses the provider plan.
    public bool Enabled { get; init; }
    // The weekly group. A manual run can name countries from this list only.
    public List<CoupleTravel.Contracts.CountryInfo> Countries { get; set; } = [];
    [Range(1, 100)] public int MaxSearchesPerRun { get; init; } = 100;
    [Range(1, 10)] public int ResultsPerSearch { get; init; } = 10;
    [Range(1, 1440)] public int CheckMinutes { get; init; } = 60;
    // The questions that the planner adds. The run limit still applies.
    [Range(0, 10)] public int PlannedSearchesPerCountry { get; init; } = 4;
    [Range(1, 200)] public int MaxItemsReadPerCountry { get; init; } = 100;
    // Searches and AI calls of one run.
    [Range(1, 5000)] public int MaxToolCallsPerRun { get; init; } = 600;
}
// The cost limit of one job or one collection run, and the listed prices of the model.
public sealed class AiOptions
{
    [Range(0, 100)] public decimal MaxUsdPerRun { get; init; } = 0.50m;
    [Range(0, 1000)] public decimal InputUsdPerMillion { get; init; } = 0.10m;
    [Range(0, 1000)] public decimal OutputUsdPerMillion { get; init; } = 0.50m;
}
public sealed class ToolOptions
{
    [Range(1, 300)] public int TimeoutSeconds { get; init; } = 30;
    [Range(1, 300)] public int AiTimeoutSeconds { get; init; } = 70;
    [Range(1, 1000)] public int MaxInvocationsPerJob { get; init; } = 100;
}

