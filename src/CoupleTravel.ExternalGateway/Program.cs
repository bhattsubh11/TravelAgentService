using System.ClientModel;
using System.ClientModel.Primitives;
using CoupleTravel.Common;
using CoupleTravel.ExternalGateway.Providers;
using CoupleTravel.ExternalGateway.Providers.OpenAI;
using CoupleTravel.ExternalGateway.Providers.WebSearch;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
var builder = WebApplication.CreateBuilder(args).AddServiceDefaults();
var defaultPath = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "config/appsettings.ExternalGateway.local.json"));
if (!Directory.Exists(Path.GetDirectoryName(defaultPath)))
    defaultPath = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "../../config/appsettings.ExternalGateway.local.json"));
builder.Configuration.AddJsonFile(builder.Configuration["ExternalConfigPath"] ?? defaultPath, optional: true, reloadOnChange: false)
    .AddKeyPerFile("/run/secrets", optional: true).AddEnvironmentVariables();
builder.Services.AddOptions<OpenAiOptions>().BindConfiguration("OpenAI").ValidateDataAnnotations()
    .Validate(o => o.Mode == "Mock" || !string.IsNullOrWhiteSpace(o.ApiKey) && !string.IsNullOrWhiteSpace(o.Model),
        "OpenAI mode requires OpenAI:ApiKey and OpenAI:Model.").ValidateOnStart();
builder.Services.AddOptions<SearchOptions>().BindConfiguration("WebSearch").ValidateDataAnnotations()
    .Validate(o => o.Mode == "Mock" || !string.IsNullOrWhiteSpace(o.ApiKey), "Tavily mode requires WebSearch:ApiKey.").ValidateOnStart();
builder.Services.AddOptions<ExternalConcurrency>().BindConfiguration("Concurrency:ExternalGateway").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<ProviderPolicyOptions>().BindConfiguration("ProviderPolicy").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton<ProviderExecutor>();
builder.Services.AddSingleton<ChatClient>(sp =>
{
    var options = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
    return new(options.Model, new ApiKeyCredential(options.ApiKey), new OpenAIClientOptions
    {
        RetryPolicy = new ClientRetryPolicy(0),
        NetworkTimeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<ProviderPolicyOptions>>().Value.OpenAITimeoutSeconds)
    });
});
builder.Services.AddSingleton<ILlmProvider>(sp => sp.GetRequiredService<IOptions<OpenAiOptions>>().Value.Mode == "Mock"
    ? new MockLlmProvider() : new OpenAiProvider(sp.GetRequiredService<ChatClient>(), sp.GetRequiredService<IOptions<OpenAiOptions>>()));
builder.Services.AddSingleton<IWebSearchProvider>(sp => sp.GetRequiredService<IOptions<SearchOptions>>().Value.Mode == "Mock"
    ? ActivatorUtilities.CreateInstance<MockWebSearchProvider>(sp)
    // No redirects: the key goes to one fixed address. ProviderExecutor sets the time limit.
    : ActivatorUtilities.CreateInstance<TavilySearchProvider>(sp, new HttpClient(new SocketsHttpHandler
    { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })));
builder.Services.AddSingleton<IExternalContentProvider, DisabledContentProvider>();
var app = builder.Build().UseServiceDefaults();
app.Run();
public partial class Program;

