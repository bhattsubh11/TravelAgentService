using System.Net;
using System.Text;
using System.Text.Json;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Providers;
using CoupleTravel.ExternalGateway.Providers.WebSearch;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.ExternalGateway.Tests;

public sealed class TavilySearchTests
{
    [Fact]
    public async Task SendsOneBasicSearchAndNormalizesHits()
    {
        var body = "";
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            Assert.Equal("https://api.tavily.com/search", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer test-key", request.Headers.Authorization!.ToString());
            body = await request.Content!.ReadAsStringAsync(ct);
            return Json("""
                {"query":"q","results":[
                  {"title":"Guide","url":"https://travel.example.org/ubud","content":"Rice fields.","score":0.9,"published_date":"Tue, 15 Jul 2025 10:00:00 GMT"},
                  {"title":"","url":"https://blog.example.net/a","content":null,"published_date":null},
                  {"title":"Excluded","url":"https://old.reddit.com/r/travel","content":"x"},
                  {"title":"Excluded","url":"https://youtu.be/abc","content":"x"},
                  {"title":"Bad","url":"ftp://example.org/file","content":"x"},
                  {"title":"No link","content":"x"}
                ]}
                """);
        }));
        var hits = (await Adapter(http).SearchAsync(new("Ubud romantic trip", 5), default)).Hits;

        Assert.Equal(2, hits.Count);
        Assert.Equal(new("Guide", "https://travel.example.org/ubud", "Rice fields.", new DateTimeOffset(2025, 7, 15, 10, 0, 0, TimeSpan.Zero), false), hits[0]);
        Assert.Equal(new("blog.example.net", "https://blog.example.net/a", "", null, false), hits[1]);
        using var sent = JsonDocument.Parse(body);
        var root = sent.RootElement;
        Assert.Equal("Ubud romantic trip", root.GetProperty("query").GetString());
        Assert.Equal("basic", root.GetProperty("search_depth").GetString());
        Assert.Equal(5, root.GetProperty("max_results").GetInt32());
        Assert.False(root.GetProperty("auto_parameters").GetBoolean());
        Assert.False(root.GetProperty("include_raw_content").GetBoolean());
        Assert.Contains(root.GetProperty("exclude_domains").EnumerateArray(), d => d.GetString() == "linkedin.com");
        Assert.DoesNotContain("test-key", body);
    }
    [Fact]
    public async Task LongTextIsShortened()
    {
        var content = new string('a', 999) + "\U0001F600" + new string('b', 50);
        using var http = new HttpClient(new StubHandler((_, _) => Task.FromResult(Json(JsonSerializer.Serialize(new
        { results = new[] { new { title = new string('t', 400), url = "https://example.org/a", content } } })))));
        var hit = Assert.Single((await Adapter(http).SearchAsync(new("q"), default)).Hits);
        Assert.Equal(300, hit.Title.Length);
        Assert.Equal(new string('a', 999), hit.Snippet);
    }
    [Theory]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(432)]
    [InlineData(503)]
    public async Task ErrorStatusBecomesProviderFailureWithoutTheBody(int status)
    {
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            var response = Json("""{"detail":{"error":"secret-provider-detail"}}""", (HttpStatusCode)status);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(45));
            return Task.FromResult(response);
        }));
        var failure = await Assert.ThrowsAsync<ProviderFailure>(() => Adapter(http).SearchAsync(new("q"), default));
        Assert.Equal(status, failure.Status);
        Assert.Equal(TimeSpan.FromSeconds(45), failure.RetryAfter);
        Assert.DoesNotContain("secret", failure.ToString());
    }
    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public async Task UnusableBodyIsNotRetried(string body)
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) => { calls++; return Task.FromResult(Json(body)); }));
        Assert.Equal("provider_error", (await Assert.ThrowsAsync<ApiException>(() => Execute(http))).Code);
        Assert.Equal(1, calls);
    }
    [Theory]
    [InlineData(429, "provider_throttled")]
    [InlineData(503, "provider_error")]
    public async Task ExecutorRetriesThrottlingAndOutages(int status, string code)
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) => { calls++; return Task.FromResult(Json("{}", (HttpStatusCode)status)); }));
        Assert.Equal(code, (await Assert.ThrowsAsync<ApiException>(() => Execute(http))).Code);
        Assert.Equal(3, calls);
    }
    [Fact]
    public async Task ExecutorRetriesANetworkError()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) => ++calls == 1
            ? throw new HttpRequestException("connection reset")
            : Task.FromResult(Json("""{"results":[]}"""))));
        Assert.Empty((await Execute(http)).Hits);
        Assert.Equal(2, calls);
    }
    private static async Task<WebSearchResponse> Execute(HttpClient http)
    {
        using var executor = new ProviderExecutor(Options.Create(new ExternalConcurrency()), Options.Create(new ProviderPolicyOptions()));
        return await executor.ExecuteAsync(ProviderKind.WebSearch, ct => Adapter(http).SearchAsync(new("q"), ct), default);
    }
    private static TavilySearchProvider Adapter(HttpClient http) => new(http,
        Options.Create(new SearchOptions { Mode = "Tavily", ApiKey = "test-key" }), NullLogger<TavilySearchProvider>.Instance);
    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct); }
}
