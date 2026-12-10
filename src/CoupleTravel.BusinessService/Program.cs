using CoupleTravel.Common;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.BusinessService.Agents.Harness;
using CoupleTravel.BusinessService.Agents.Orchestration;
using CoupleTravel.BusinessService.Agents.Ranking;
using CoupleTravel.BusinessService.Agents.Research;
using CoupleTravel.BusinessService.Services;
using CoupleTravel.BusinessService.Operations;
var builder = WebApplication.CreateBuilder(args).AddServiceDefaults();
builder.Services.AddOptions<BusinessConcurrency>().BindConfiguration("Concurrency:BusinessService").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<WorkerOptions>().BindConfiguration("Worker").ValidateDataAnnotations()
    .Validate(o => o.RenewSeconds * 2 < o.LeaseSeconds, "Renew interval must be less than half the lease.").ValidateOnStart();
builder.Services.AddOptions<ToolOptions>().BindConfiguration("Tools").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<RankingOptions>().Configure(o =>
{
    o.SourceWeights = builder.Configuration.GetSection("Ranking:SourceWeights").Get<double[]>() ?? o.SourceWeights;
    o.DestinationWeights = builder.Configuration.GetSection("Ranking:DestinationWeights").Get<double[]>() ?? o.DestinationWeights;
})
    .Validate(o => RankingOptions.Valid(o.SourceWeights, 5) && RankingOptions.Valid(o.DestinationWeights, 6), "Ranking weights must sum to one.").ValidateOnStart();
builder.Services.AddOptions<CountryOptions>().BindConfiguration("Countries")
    .Validate(o => o.Supported.Count > 0 && o.Supported.All(c => c.Code.Length == 2 && c.Code == c.Code.ToUpperInvariant() && !string.IsNullOrWhiteSpace(c.Name))
        && o.Supported.Select(c => c.Code).Distinct().Count() == o.Supported.Count, "Countries:Supported must list unique two-letter uppercase codes with names.").ValidateOnStart();
builder.Services.AddOperations();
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

