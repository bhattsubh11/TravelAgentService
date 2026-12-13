using CoupleTravel.Common;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.BusinessService.Services;
using CoupleTravel.BusinessService.Operations;
var builder = WebApplication.CreateBuilder(args).AddServiceDefaults();
builder.Services.AddOptions<CountryOptions>().BindConfiguration("Countries")
    .Validate(o => o.Collectable.Count > 0 && o.Collectable.All(c => c.Code.Length == 2 && c.Code == c.Code.ToUpperInvariant() && !string.IsNullOrWhiteSpace(c.Name))
        && o.Collectable.Select(c => c.Code).Distinct().Count() == o.Collectable.Count && !o.Collectable.Any(c => o.Excluded.Contains(c.Code)),
        "Countries:Collectable must list unique two-letter uppercase codes with names, and no excluded country.").ValidateOnStart();
builder.Services.AddOperations();
builder.Services.AddHttpClient<IDatabaseServiceClient, DatabaseServiceClient>(c =>
{
    c.BaseAddress = new(builder.Configuration["Services:Database"] ?? "http://database-service:8080/");
    c.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler<CorrelationHandler>();
var app = builder.Build().UseServiceDefaults();
app.Run();
public partial class Program;
