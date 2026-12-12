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
    .Validate(o => o.Countries.Count > 0 && o.Countries.All(c => c.Code.Length == 2 && c.Code.All(char.IsAsciiLetterUpper) && !string.IsNullOrWhiteSpace(c.Name))
        && o.Countries.Select(c => c.Code).Distinct().Count() == o.Countries.Count, "Collection:Countries must list unique two-letter uppercase codes with names.").ValidateOnStart();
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
builder.Services.AddScoped<IAgentTool, GuardTool>();
builder.Services.AddScoped<AgentToolHarness>();
builder.Services.AddScoped<IGatekeeperAgent, GatekeeperAgent>();
builder.Services.AddScoped<IResearchAgent, MockResearchAgent>();
builder.Services.AddScoped<IRankingAgent, MockRankingAgent>();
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
