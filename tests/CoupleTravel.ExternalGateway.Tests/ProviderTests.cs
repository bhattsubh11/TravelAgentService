using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Providers;
using CoupleTravel.ExternalGateway.Providers.OpenAI;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using Xunit;
namespace CoupleTravel.ExternalGateway.Tests;

public sealed class ProviderTests
{
    [Fact]
    public async Task OfficialSdkUsesMockHttpTransportAndNormalizesOutput()
    {
        using var http = new HttpClient(new StubHandler((request, _) =>
        {
            Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                {"id":"chatcmpl-test","object":"chat.completion","created":1700000000,"model":"test-model","choices":[{"index":0,"message":{"role":"assistant","content":"interpreted"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
                """, System.Text.Encoding.UTF8, "application/json") });
        }));
        var provider = Adapter(http);
        var result = await provider.GenerateAsync(new("fixture"), default);
        Assert.Equal("interpreted", result.Text); Assert.False(result.IsMock);
    }
    [Fact]
    public async Task StructuredOutputSendsTheSchemaAndInstructions()
    {
        var body = "";
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            body = await request.Content!.ReadAsStringAsync(ct);
            return Completion("""{"role":"assistant","content":"{\"allowed\":true}"}""", "stop");
        }));
        var result = await Adapter(http).GenerateAsync(new("user data")
        { Instructions = "judge only", Schema = new("verdict", """{"type":"object"}""") }, default);
        Assert.Equal("""{"allowed":true}""", result.Text);
        using var sent = System.Text.Json.JsonDocument.Parse(body);
        var format = sent.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("verdict", format.GetProperty("json_schema").GetProperty("name").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
        Assert.Equal("system", sent.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Contains("judge only", sent.RootElement.GetProperty("messages")[0].GetProperty("content").ToString());
        Assert.False(sent.RootElement.TryGetProperty("tools", out _));
    }
    [Theory]
    [InlineData("""{"role":"assistant","content":null,"refusal":"no"}""", "stop")]
    [InlineData("""{"role":"assistant","content":"{\"allo"}""", "length")]
    public async Task RefusedOrCutOffStructuredOutputFails(string message, string finish)
    {
        using var http = new HttpClient(new StubHandler((_, _) => Task.FromResult(Completion(message, finish))));
        var failure = await Assert.ThrowsAsync<ProviderFailure>(() =>
            Adapter(http).GenerateAsync(new("data") { Schema = new("verdict", """{"type":"object"}""") }, default));
        Assert.Equal(502, failure.Status);
    }
    private static HttpResponseMessage Completion(string message, string finish) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$"""{"id":"c","object":"chat.completion","created":1700000000,"model":"test-model","choices":[{"index":0,"message":{{message}},"finish_reason":"{{finish}}"}]}""",
            System.Text.Encoding.UTF8, "application/json")
    };
    [Fact]
    public async Task ThrottlingRespectsRetryAfterAndHidesProviderBody()
    {
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"error":{"message":"secret-provider-detail","type":"rate_limit_error"}}""") };
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(45));
            return Task.FromResult(response);
        }));
        var failure = await Assert.ThrowsAsync<ProviderFailure>(() => Adapter(http).GenerateAsync(new("fixture"), default));
        Assert.Equal(429, failure.Status); Assert.Equal(TimeSpan.FromSeconds(45), failure.RetryAfter);
        Assert.DoesNotContain("secret", failure.Message);
    }
    [Fact]
    public async Task IndependentProviderConcurrencyIsBounded()
    {
        using var executor = Executor(2);
        var active = 0; var peak = 0;
        async Task<int> Operation(CancellationToken ct)
        {
            var n = Interlocked.Increment(ref active);
            int old; do { old = peak; if (old >= n) break; } while (Interlocked.CompareExchange(ref peak, n, old) != old);
            try { await Task.Delay(40, ct); return 1; } finally { Interlocked.Decrement(ref active); }
        }
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => executor.ExecuteAsync(ProviderKind.OpenAI, Operation, default)));
        Assert.Equal(2, peak); Assert.Equal(0, active);
    }
    [Fact]
    public async Task TimeoutAndCallerCancellationAreDifferent()
    {
        using var executor = Executor(1, 1);
        var failure = await Assert.ThrowsAsync<ApiException>(() => executor.ExecuteAsync(ProviderKind.OpenAI,
            async ct => { await Task.Delay(5000, ct); return 1; }, default));
        Assert.Equal("provider_timeout", failure.Code);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync(ProviderKind.OpenAI, _ => Task.FromResult(1), cancel.Token));
    }
    [Fact]
    public async Task ThrottleRetriesAreBoundedAndGenerationServerErrorsAreNotRetried()
    {
        using var executor = Executor(1);
        var calls = 0;
        await Assert.ThrowsAsync<ApiException>(() => executor.ExecuteAsync<int>(ProviderKind.OpenAI, _ =>
        {
            calls++; throw new ProviderFailure(429, TimeSpan.Zero);
        }, default));
        Assert.Equal(3, calls);
        calls = 0;
        await Assert.ThrowsAsync<ApiException>(() => executor.ExecuteAsync<int>(ProviderKind.OpenAI, _ =>
        {
            calls++; throw new ProviderFailure(503);
        }, default));
        Assert.Equal(1, calls);
    }
    [Fact]
    public async Task EndpointsValidateContractsAndDefaultToMocks()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["OpenAI:Mode"] = "Mock", ["WebSearch:Mode"] = "Mock" })));
        using var client = factory.CreateClient();
        var bad = await client.PostAsJsonAsync("/internal/v1/search/web", new { query = "", limit = 99 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var search = await client.PostAsJsonAsync("/internal/v1/search/web", new WebSearchRequest("Bali romance"));
        Assert.True((await search.Content.ReadFromJsonAsync<WebSearchResponse>())!.Hits.All(h => h.IsMock));
        var llm = await client.PostAsJsonAsync("/internal/v1/llm/generate", new LlmRequest("fixture"));
        Assert.True((await llm.Content.ReadFromJsonAsync<LlmResponse>())!.IsMock);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }
    private static ProviderExecutor Executor(int max, int timeout = 5) => new(
        Options.Create(new ExternalConcurrency { MaxConcurrentOpenAIRequests = max }),
        Options.Create(new ProviderPolicyOptions { TimeoutSeconds = timeout, OpenAITimeoutSeconds = timeout }));
    private static OpenAiProvider Adapter(HttpClient http) => new(new ChatClient("test-model", new ApiKeyCredential("test-key"),
        new OpenAIClientOptions { Transport = new HttpClientPipelineTransport(http), RetryPolicy = new ClientRetryPolicy(0) }),
        Options.Create(new OpenAiOptions { Mode = "OpenAI", ApiKey = "test-key", Model = "test-model" }));
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct); }
}

