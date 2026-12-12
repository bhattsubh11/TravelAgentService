using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace CoupleTravel.Common;

// Base of the typed clients for internal service calls.
public abstract class ServiceClient(HttpClient http)
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    protected async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct, bool retry = true)
    {
        async Task<T> Send(CancellationToken token)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body, options: Json);
            using var response = await http.SendAsync(request, token);
            if (response.StatusCode == HttpStatusCode.NoContent) return default!;
            if ((int)response.StatusCode >= 500) throw new HttpRequestException("Downstream unavailable", null, response.StatusCode);
            if (!response.IsSuccessStatusCode) throw new ApiException((int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Conflict ? "job_conflict" : response.StatusCode == HttpStatusCode.NotFound ? "job_not_found" : "downstream_rejected");
            if (typeof(T) == typeof(bool)) return (T)(object)true;
            return (await response.Content.ReadFromJsonAsync<T>(Json, token))!;
        }
        return retry ? await SafeRetry.ExecuteAsync(Send, ct) : await Send(ct);
    }
}
