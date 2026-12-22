using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WidgetDesk.Services;

/// <summary>
/// Chat client for OpenAI, Anthropic, Google Gemini, OpenRouter, OpenCode Zen and
/// any OpenAI-compatible endpoint. "Auto" picks the provider from the key prefix.
/// </summary>
internal sealed class AiService
{
    private static readonly string SessionId = Guid.NewGuid().ToString();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public async Task<string> AskAsync(
        string prompt,
        string apiKey,
        string model,
        string baseUrl,
        string provider,
        CancellationToken ct = default)
    {
        var resolved = ResolveWithUrl(provider, apiKey, baseUrl);

        if (resolved == "free")
        {
            return await AskFreeAsync(prompt, model, ct);
        }

        if (string.IsNullOrWhiteSpace(apiKey) && resolved != "custom")
        {
            throw new InvalidOperationException("Add an API key in WidgetDesk settings.");
        }

        return resolved switch
        {
            "anthropic" => await AskAnthropicAsync(prompt, apiKey, model, ct),
            "gemini" => await AskGeminiAsync(prompt, apiKey, model, ct),
            _ => await AskOpenAiCompatibleAsync(prompt, apiKey, model, baseUrl, resolved, ct),
        };
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(
        string apiKey,
        string provider,
        string baseUrl,
        CancellationToken ct = default)
    {
        var resolved = ResolveWithUrl(provider, apiKey, baseUrl);

        var models = resolved switch
        {
            "free" => await ListFreeModelsAsync(ct),
            "anthropic" => await ListAnthropicModelsAsync(apiKey, ct),
            "gemini" => await ListGeminiModelsAsync(apiKey, ct),
            _ => await ListOpenAiModelsAsync(apiKey, baseUrl, resolved, ct),
        };

        return models
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ResolveWithUrl(string provider, string apiKey, string baseUrl)
    {
        var resolved = ResolveProvider(provider, apiKey);

        // "Custom" with no URL is ambiguous: fall back to key detection so a
        // known key (e.g. opencode) still reaches the right endpoint.
        if (resolved == "custom" && string.IsNullOrWhiteSpace(baseUrl))
        {
            resolved = ResolveProvider("auto", apiKey);
        }

        return resolved;
    }

    public static string ResolveProvider(string provider, string apiKey)
    {
        if (!string.IsNullOrWhiteSpace(provider) &&
            !string.Equals(provider, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return provider.ToLowerInvariant();
        }

        if (string.IsNullOrWhiteSpace(apiKey)) return "free";

        if (apiKey.StartsWith("sk-ant-", StringComparison.Ordinal)) return "anthropic";
        if (apiKey.StartsWith("AIza", StringComparison.Ordinal)) return "gemini";
        if (apiKey.StartsWith("sk-or-", StringComparison.Ordinal)) return "openrouter";
        if (apiKey.StartsWith("oc_", StringComparison.Ordinal)) return "opencode-go";
        return "openai";
    }

    /// <summary>Provider default base URL when the user leaves the field empty.</summary>
    public static string BaseUrlFor(string provider, string baseUrl)
    {
        if (!string.IsNullOrWhiteSpace(baseUrl)) return baseUrl.Trim().TrimEnd('/');

        return provider switch
        {
            "openrouter" => "https://openrouter.ai/api/v1",
            "opencode" => "https://opencode.ai/zen/v1",
            "opencode-go" => "https://opencode.ai/zen/go/v1",
            "free" => "https://text.pollinations.ai",
            "anthropic" => "https://api.anthropic.com/v1",
            "gemini" => "https://generativelanguage.googleapis.com/v1beta",
            _ => "https://api.openai.com/v1",
        };
    }

    public static string ResolveModel(string provider, string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return DefaultModel(provider);

        var lower = model.Trim().ToLowerInvariant();
        return provider switch
        {
            "anthropic" when !lower.StartsWith("claude") => DefaultModel("anthropic"),
            "gemini" when !lower.StartsWith("gemini") => DefaultModel("gemini"),
            _ => model.Trim(),
        };
    }

    public static string DefaultModel(string provider) => provider switch
    {
        "anthropic" => "claude-3-5-haiku-latest",
        "gemini" => "gemini-2.0-flash",
        "openrouter" => "openai/gpt-4o-mini",
        "opencode" => "deepseek-v4.1-flash",
        "opencode-go" => "deepseek-v4.1-flash",
        "free" => "openai-fast",
        _ => "gpt-4o-mini",
    };

    private async Task<string> AskFreeAsync(string prompt, string model, CancellationToken ct)
    {
        // Pollinations: free, no key, OpenAI-compatible.
        var payload = JsonSerializer.Serialize(new
        {
            model = ResolveModel("free", model),
            messages = new[] { new { role = "user", content = prompt } },
            temperature = 0.7,
            max_tokens = 500,
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://text.pollinations.ai/openai")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var content = document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return string.IsNullOrWhiteSpace(content) ? "(empty response)" : content.Trim();
    }

    private async Task<IReadOnlyList<string>> ListFreeModelsAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://text.pollinations.ai/models");
        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var result = new List<string>();

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                {
                    result.Add(text);
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    if (item.TryGetProperty("name", out var name) && name.GetString() is { } value)
                    {
                        result.Add(value);
                    }
                    else if (item.TryGetProperty("id", out var id) && id.GetString() is { } identifier)
                    {
                        result.Add(identifier);
                    }
                }
            }
        }

        return result.Count > 0 ? result : new List<string> { "openai-fast" };
    }

    private async Task<string> AskOpenAiCompatibleAsync(
        string prompt, string apiKey, string model, string baseUrl, string provider, CancellationToken ct)
    {
        var root = BaseUrlFor(provider, baseUrl);
        var url = root + "/chat/completions";

        var payload = JsonSerializer.Serialize(new
        {
            model = ResolveModel(provider, model),
            messages = new[] { new { role = "user", content = prompt } },
            temperature = 0.7,
            max_tokens = 500,
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        // OpenCode Go needs a session id to route requests.
        if (provider == "opencode-go")
        {
            request.Headers.TryAddWithoutValidation("x-opencode-session", SessionId);
        }

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        return document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString()?.Trim() ?? "(empty response)";
    }

    private async Task<string> AskAnthropicAsync(string prompt, string apiKey, string model, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model = ResolveModel("anthropic", model),
            max_tokens = 500,
            messages = new[] { new { role = "user", content = prompt } },
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);

        foreach (var block in document.RootElement.GetProperty("content").EnumerateArray())
        {
            if (block.TryGetProperty("type", out var type) && type.GetString() == "text" &&
                block.TryGetProperty("text", out var text))
            {
                return text.GetString()?.Trim() ?? "(empty response)";
            }
        }

        return "(empty response)";
    }

    private async Task<string> AskGeminiAsync(string prompt, string apiKey, string model, CancellationToken ct)
    {
        var resolvedModel = ResolveModel("gemini", model);
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(resolvedModel)}:generateContent?key={Uri.EscapeDataString(apiKey)}";

        var payload = JsonSerializer.Serialize(new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = prompt } } },
            },
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var parts = document.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts");

        var builder = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text))
            {
                builder.Append(text.GetString());
            }
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? "(empty response)" : result;
    }

    private async Task<IReadOnlyList<string>> ListOpenAiModelsAsync(
        string apiKey, string baseUrl, string provider, CancellationToken ct)
    {
        var url = BaseUrlFor(provider, baseUrl) + "/models";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // OpenCode's catalog endpoint is public; sending Bearer would 401.
        if (!string.IsNullOrWhiteSpace(apiKey) && provider is not ("opencode" or "opencode-go"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var result = new List<string>();

        if (document.RootElement.TryGetProperty("data", out var data))
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var id) && id.GetString() is { } value)
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<string>> ListAnthropicModelsAsync(string apiKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=100");
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var result = new List<string>();

        if (document.RootElement.TryGetProperty("data", out var data))
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var id) && id.GetString() is { } value)
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<string>> ListGeminiModelsAsync(string apiKey, CancellationToken ct)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models?key={Uri.EscapeDataString(apiKey)}&pageSize=200";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        var body = await SendAsync(request, ct);
        using var document = JsonDocument.Parse(body);
        var result = new List<string>();

        if (document.RootElement.TryGetProperty("models", out var models))
        {
            foreach (var item in models.EnumerateArray())
            {
                if (!item.TryGetProperty("name", out var name) || name.GetString() is not { } value)
                {
                    continue;
                }

                // Only chat-capable models.
                if (item.TryGetProperty("supportedGenerationMethods", out var methods) &&
                    !methods.EnumerateArray().Any(m =>
                        string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                result.Add(value.StartsWith("models/", StringComparison.Ordinal)
                    ? value["models/".Length..]
                    : value);
            }
        }

        return result;
    }

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(ErrorMessage(body, response.StatusCode));
        }

        return body;
    }

    private static string ErrorMessage(string body, System.Net.HttpStatusCode status)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
            {
                var text = message.GetString();
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        }
        catch
        {
            // fall through
        }

        return (int)status switch
        {
            401 or 403 => $"The API key was rejected ({(int)status}). Check the key for this provider.",
            _ => $"Request failed ({(int)status}).",
        };
    }
}
