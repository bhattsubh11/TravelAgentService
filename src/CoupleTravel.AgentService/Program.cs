using CoupleTravel.Common;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.AgentService.Clients;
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
builder.Services.AddTransient<JobCorrelationHandler>();
builder.Services.AddHttpClient<IDatabaseServiceClient, DatabaseServiceClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:Database"] ?? "http://database-service:8080/");
    c.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler<JobCorrelationHandler>().AddHttpMessageHandler<CorrelationHandler>();
builder.Services.AddHttpClient<IExternalGatewayClient, ExternalGatewayClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:External"] ?? "http://external-gateway:8080/");
    c.Timeout = TimeSpan.FromSeconds(35);
}).AddHttpMessageHandler<JobCorrelationHandler>().AddHttpMessageHandler<CorrelationHandler>();
builder.Services.AddScoped<IWebResearchService, WebResearchService>();
builder.Services.AddScoped<IAgentTool, WebSearchTool>();
builder.Services.AddScoped<AgentToolHarness>();
builder.Services.AddScoped<IResearchAgent, MockResearchAgent>();
builder.Services.AddScoped<IRankingAgent, MockRankingAgent>();
builder.Services.AddScoped<IDestinationRankingService, DestinationRankingService>();
builder.Services.AddScoped<ITravelAgentOrchestrator, TravelAgentOrchestrator>();
builder.Services.AddScoped<JobContext>();
builder.Services.AddHostedService<ResearchWorker>();
var app = builder.Build().UseServiceDefaults();
app.Run();
public partial class Program;
