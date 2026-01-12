using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CodeGenAI.Repair;

/// <summary>
/// Tries local Ollama first (if configured), then falls back to OpenAI.
/// This keeps the repair loop vendor-agnostic while preferring your local models.
///
/// Env vars:
///   OLLAMA_URL   (optional, e.g. http://localhost:11434)
///   OLLAMA_MODEL (optional, name of the Ollama model to use)
///   OPENAI_API_KEY (required if Ollama is not available or fails)
///   OPENAI_MODEL   (optional, default: gpt-4.1-mini)
///   OPENAI_API_BASE (optional, default: https://api.openai.com/v1)
/// </summary>
public sealed class HybridModelClient : IModelClient
{
    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    private readonly string? _ollamaUrl;
    private readonly string? _ollamaModel;

    private readonly OpenAIModelClient? _openAiClient;

    public HybridModelClient()
    {
        _ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL");
        _ollamaModel = Environment.GetEnvironmentVariable("OLLAMA_MODEL");

        // OpenAI client is optional – only constructed if API key is present.
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            _openAiClient = new OpenAIModelClient();
        }
    }

    public async Task<string> CompleteAsync(string prompt, CancellationToken ct)
    {
        // 1) Try Ollama if configured
        if (!string.IsNullOrWhiteSpace(_ollamaUrl) && !string.IsNullOrWhiteSpace(_ollamaModel))
        {
            try
            {
                var url = _ollamaUrl.TrimEnd('/') + "/api/generate";

                var payload = new
                {
                    model = _ollamaModel,
                    prompt,
                    system = "You are a senior C# engineer and build-fix specialist.",
                    stream = false
                };

                using var response = await _httpClient.PostAsJsonAsync(url, payload, ct);
                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync(ct);
                    try
                    {
                        var doc = JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("response", out var respProp))
                        {
                            var content = respProp.GetString();
                            if (!string.IsNullOrWhiteSpace(content))
                                return content!;
                        }
                    }
                    catch
                    {
                        // Fall through to OpenAI
                    }
                }
            }
            catch
            {
                // Ignore and fall back to OpenAI
            }
        }

        // 2) Fallback: OpenAI
        if (_openAiClient is not null)
        {
            return await _openAiClient.CompleteAsync(prompt, ct);
        }

        throw new InvalidOperationException("No LLM available. Configure OLLAMA_URL + OLLAMA_MODEL and/or OPENAI_API_KEY.");
    }
}
