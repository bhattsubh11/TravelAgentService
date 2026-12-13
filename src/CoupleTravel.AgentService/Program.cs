using CoupleTravel.Common;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Clients;
using CoupleTravel.AgentService.Collection;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Orchestration;
using CoupleTravel.AgentService.Ranking;
using CoupleTravel.AgentService.Workers;
var builder = WebApplication.CreateBuilder(args).AddServiceDefaults();
builder.Services.AddOptions<AgentConcurrency>().BindConfiguration("Concurrency:AgentService").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<WorkerOptions>().BindConfiguration("Worker").ValidateDataAnnotations()
    .Validate(o => o.RenewSeconds * 2 < o.LeaseSeconds, "Renew interval must be less than half the lease.").ValidateOnStart();
builder.Services.AddOptions<ToolOptions>().BindConfiguration("Tools").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<RankingOptions>().Configure(o =>
{
    o.SourceWeights = builder.Configuration.GetSection("Ranking:SourceWeights").Get<double[]>() ?? o.SourceWeights;
    o.DestinationWeights = builder.Configuration.GetSection("Ranking:DestinationWeights").Get<double[]>() ?? o.DestinationWeights;
})
    .Validate(o => RankingOptions.Valid(o.SourceWeights, 5) && RankingOptions.Valid(o.DestinationWeights, 6), "Ranking weights must sum to one.").ValidateOnStart();
builder.Services.AddOptions<CollectionOptions>().BindConfiguration("Collection").ValidateDataAnnotations()
    .Validate(o => o.Countries.Count > 0 && o.AllCountries.All(c => c.Code.Length == 2 && c.Code.All(char.IsAsciiLetterUpper) && !string.IsNullOrWhiteSpace(c.Name))
        && o.AllCountries.Select(c => c.Code).Distinct().Count() == o.AllCountries.Count(), "Collection:Countries and OtherCountries must list unique two-letter uppercase codes with names.").ValidateOnStart();
builder.Services.AddTransient<JobCorrelationHandler>();
builder.Services.AddHttpClient<IDatabaseServiceClient, DatabaseServiceClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:Database"] ?? "http://database-service:8080/");
    c.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler<JobCorrelationHandler>().AddHttpMessageHandler<CorrelationHandler>();
builder.Services.AddHttpClient<CollectionClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:Database"] ?? "http://database-service:8080/");
    c.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler<JobCorrelationHandler>().AddHttpMessageHandler<CorrelationHandler>();
builder.Services.AddTransient<ICollectionStore>(sp => sp.GetRequiredService<CollectionClient>());
builder.Services.AddTransient<ISearchBudget>(sp => sp.GetRequiredService<CollectionClient>());
builder.Services.AddHttpClient<IExternalGatewayClient, ExternalGatewayClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:External"] ?? "http://external-gateway:8080/");
    // Above the longest tool timeout (AI). The harness sets the shorter limit for each tool.
    c.Timeout = TimeSpan.FromSeconds(80);
}).AddHttpMessageHandler<JobCorrelationHandler>().AddHttpMessageHandler<CorrelationHandler>();
builder.Services.AddScoped<IWebResearchService, WebResearchService>();
builder.Services.AddScoped<IAgentTool, WebSearchTool>();
builder.Services.AddOptions<AiOptions>().BindConfiguration("Ai").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddScoped<AiBudget>();
foreach (var (name, description) in new[]
{
    ("llm.guard", "Judge text with the language model."),
    ("llm.plan", "Write search questions with the language model."),
    ("llm.extract", "Read facts about places with the language model.")
})
    builder.Services.AddScoped<IAgentTool>(sp => new LlmTool(name, description,
        sp.GetRequiredService<IExternalGatewayClient>(), sp.GetRequiredService<AiBudget>()));
builder.Services.AddScoped<AgentToolHarness>();
builder.Services.AddScoped<IGatekeeperAgent, GatekeeperAgent>();
builder.Services.AddScoped<NoteExtractorAgent>();
builder.Services.AddScoped<SearchPlannerAgent>();
// An unknown mode stops the service at startup.
var research = builder.Configuration.GetSection("Research").Get<ResearchOptions>() ?? new();
if (!Enum.IsDefined(research.Mode)) throw new InvalidOperationException("Research:Mode must be Mock or Stored.");
if (research.Mode == ResearchMode.Stored)
{
    builder.Services.AddScoped<IResearchAgent, StoredResearchAgent>();
    builder.Services.AddScoped<ICountryData, StoredCountryData>();
}
else
{
    builder.Services.AddScoped<IResearchAgent, MockResearchAgent>();
    builder.Services.AddScoped<ICountryData, FixtureCountryData>();
}
builder.Services.AddSingleton<CountryCollections>();
builder.Services.AddScoped<IRankingAgent, RankingAgent>();
builder.Services.AddScoped<IDestinationRankingService, DestinationRankingService>();
builder.Services.AddScoped<ITravelAgentOrchestrator, TravelAgentOrchestrator>();
builder.Services.AddScoped<JobContext>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<Collector>();
builder.Services.AddHostedService<ResearchWorker>();
builder.Services.AddHostedService<CollectionWorker>();
var app = builder.Build().UseServiceDefaults();
app.Run();
public partial class Program;
