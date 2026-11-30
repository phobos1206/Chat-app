using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SimpleChatClient;

public sealed record ServerStats(int Online, int Users, int Messages);

/// <summary>
/// Chapter 6: consuming a REST API with HttpClient, async requests, JSON, an API key header
/// and handling of HTTP status codes.
/// </summary>
public static class ApiClient
{
    // One HttpClient for the whole app (creating one per request exhausts sockets).
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static async Task<ServerStats> GetStatsAsync(string host, int httpPort, string apiKey = "simplechat-demo")
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"http://{host}:{httpPort}/api/stats");
        req.Headers.Add("X-Api-Key", apiKey);

        using HttpResponseMessage res = await Http.SendAsync(req);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("The server rejected the API key (401).");
        res.EnsureSuccessStatusCode(); // other 4xx/5xx -> HttpRequestException

        return await res.Content.ReadFromJsonAsync<ServerStats>(Json)
               ?? throw new InvalidOperationException("Empty response.");
    }
}
