using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CodeGenAI.Repair;

public sealed class OpenAIModelClient : IModelClient
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly string _baseUrl;

    public OpenAIModelClient()
    {
        _apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY")
                  ?? throw new InvalidOperationException("OPENAI_API_KEY is not set.");

        _model = Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? "gpt-4.1-mini";
        _baseUrl = Environment.GetEnvironmentVariable("OPENAI_API_BASE")?.TrimEnd('/')
                    ?? "https://api.openai.com/v1";

        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
    }

    public async Task<string> CompleteAsync(string prompt, CancellationToken ct)
    {
        // Simple non-streaming chat completions call.
        var url = _baseUrl + "/chat/completions";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

        var payload = new
        {
            model = _model,
            messages = new object[]
            {
                new { role = "system", content = "You are a senior C# engineer and build-fix specialist." },
                new { role = "user", content = prompt }
            },
            temperature = 0.1,
            max_tokens = 4096
        };

        request.Content = JsonContent.Create(payload);

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"OpenAI error ({(int)response.StatusCode}): {errorBody}");
        }

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("OpenAI response missing choices.");
        }

        var message = choices[0].GetProperty("message");
        var content = message.GetProperty("content").GetString();
        return content ?? string.Empty;
    }
}
