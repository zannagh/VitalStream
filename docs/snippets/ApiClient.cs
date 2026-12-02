#nullable enable

// Fetches sealed records from the VitalStream API and opens them here. Needs WebhookReceiver.cs.
using System.Net.Http.Headers;
using System.Text.Json;

public sealed class ApiClient(HttpClient http, string baseAddress, string token, string privateKey)
{
    public async Task<JsonElement> GetAsync(string path, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseAddress}/api/v1/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return document.RootElement.Clone();
    }

    // All samples of one type; the payload is null when there is nothing to open.
    public async IAsyncEnumerable<(JsonElement Record, byte[]? Payload)> SamplesAsync(string type)
    {
        string? cursor = null;
        do
        {
            var query = $"samples?limit=500&type={Uri.EscapeDataString(type)}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            var page = await GetAsync(query);
            foreach (var opened in WebhookReceiver.Open(page, privateKey))
            {
                yield return opened;
            }

            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);
    }
}
