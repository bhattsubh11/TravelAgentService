using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OpenTelemetry;
namespace CoupleTravel.Common;

public static class Telemetry
{
    public const string Name = "CoupleTravel";
    public static readonly ActivitySource Activities = new(Name);
    public static readonly Meter Meter = new(Name);
    public static readonly Counter<long> Retries = Meter.CreateCounter<long>("coupletravel.retries");
    public static readonly UpDownCounter<long> ActiveJobs = Meter.CreateUpDownCounter<long>("coupletravel.jobs.active");
    public static readonly Histogram<double> ToolDuration = Meter.CreateHistogram<double>("coupletravel.tool.duration", "ms");
}
public sealed class ApiException(int statusCode, string code) : Exception(code)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            ApiException e => (e.StatusCode, e.Code),
            HttpRequestException => (503, "downstream_unavailable"),
            OperationCanceledException => (504, "operation_timeout"),
            _ => (500, "internal_error")
        };
        // Never serialize provider exception messages or configuration values.
        logger.LogWarning("Request failed with {ErrorCode}; exception type {ExceptionType}", code, exception.GetType().Name);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = code,
            Extensions = { ["correlationId"] = context.TraceIdentifier }
        }, options: null, contentType: "application/problem+json", cancellationToken: ct);
        return true;
    }
}
public static class ServiceDefaults
{
    public static WebApplicationBuilder AddServiceDefaults(this WebApplicationBuilder builder)
    {
        builder.Logging.AddJsonConsole();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient<CorrelationHandler>();
        builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddOpenApi(o =>
        {
            o.AddDocumentTransformer((document, context, ct) =>
            {
                if (builder.Configuration["PublicApiBaseUrl"] is { Length: > 0 } publicUrl)
                    document.Servers = [new() { Url = publicUrl }];
                return Task.CompletedTask;
            });
            o.AddSchemaTransformer((schema, context, ct) =>
            {
                if (context.JsonTypeInfo.Type == typeof(CoupleTravel.Contracts.Explanation))
                {
                    schema.Type = Microsoft.OpenApi.JsonSchemaType.Object;
                    schema.Required = new HashSet<string> { "summary", "highlights", "limitations" };
                    schema.Properties = new Dictionary<string, Microsoft.OpenApi.IOpenApiSchema>
                    {
                        ["summary"] = new Microsoft.OpenApi.OpenApiSchema { Type = Microsoft.OpenApi.JsonSchemaType.String },
                        ["highlights"] = new Microsoft.OpenApi.OpenApiSchema
                        {
                            Type = Microsoft.OpenApi.JsonSchemaType.Array,
                            Items = new Microsoft.OpenApi.OpenApiSchema { Type = Microsoft.OpenApi.JsonSchemaType.String }
                        },
                        ["limitations"] = new Microsoft.OpenApi.OpenApiSchema { Type = Microsoft.OpenApi.JsonSchemaType.String }
                    };
                }
                return Task.CompletedTask;
            });
        });
        builder.Services.AddHealthChecks();
        var otel = builder.Services.AddOpenTelemetry().ConfigureResource(r => r.AddService(builder.Environment.ApplicationName))
            .WithTracing(t => t.AddSource(Telemetry.Name).AddAspNetCoreInstrumentation().AddHttpClientInstrumentation())
            .WithMetrics(m => m.AddMeter(Telemetry.Name).AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
        return builder;
    }
    public static WebApplication UseServiceDefaults(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers["X-Correlation-ID"].ToString();
            var id = supplied.Length is > 0 and <= 64 && supplied.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                ? supplied : Guid.NewGuid().ToString("N");
            context.TraceIdentifier = id;
            context.Request.Headers["X-Correlation-ID"] = id;
            context.Response.Headers["X-Correlation-ID"] = id;
            var properties = new Dictionary<string, object> { ["CorrelationId"] = id };
            if (Guid.TryParse(context.Request.Headers["X-Job-ID"], out var jobId))
            {
                properties["JobId"] = jobId;
                Activity.Current?.SetTag("job.id", jobId);
            }
            using var scope = app.Logger.BeginScope(properties);
            await next();
        });
        app.MapHealthChecks("/health");
        app.MapOpenApi();
        app.MapControllers();
        return app;
    }
}
public sealed class CorrelationHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (!request.Headers.Contains("X-Correlation-ID") && accessor.HttpContext is { } context)
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", context.TraceIdentifier);
        return base.SendAsync(request, ct);
    }
}
// Only apply to idempotent reads or explicitly idempotent writes.
public static class SafeRetry
{
    public static async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await operation(ct); }
            catch (HttpRequestException e) when (attempt < 2 &&
                (e.StatusCode is null || e.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
            {
                Telemetry.Retries.Add(1, new KeyValuePair<string, object?>("kind", "internal_http"));
                await Task.Delay(TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt) + Random.Shared.Next(100)), ct);
            }
        }
    }
}

