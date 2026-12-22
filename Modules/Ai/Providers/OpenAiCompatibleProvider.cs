using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Ai.Providers;

internal sealed class OpenAiCompatibleProvider : IAskProvider
{
    private static readonly HttpClient ChatHttp = new() { Timeout = TimeSpan.FromMinutes(3) };
    private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromMilliseconds(900) };

    public string Id { get; }
    public string Name { get; }
    public string Kind => "openai";
    public string Endpoint { get; }
    public string Model { get; }
    public string? ApiKey { get; }
    public string? SystemPromptOverride { get; }

    public OpenAiCompatibleProvider(
        string id,
        string name,
        string endpoint,
        string model,
        string? apiKey = null,
        string? systemPromptOverride = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? "openai" : id.Trim();
        Name = string.IsNullOrWhiteSpace(name) ? Id : name.Trim();
        Endpoint = (endpoint ?? "").Trim().TrimEnd('/');
        Model = (model ?? "").Trim();
        ApiKey = string.IsNullOrWhiteSpace(apiKey) ? Secrets.Get($"ai:{Id}") : apiKey;
        SystemPromptOverride = systemPromptOverride;
    }

    public async Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
            throw new InvalidOperationException("No OpenAI-compatible endpoint is configured.");

        var url = Endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? Endpoint + "/chat/completions"
            : Endpoint + "/chat/completions";

        var sys = SystemPromptOverride ?? AiPromptDefaults.SystemPrompt();
        var body = JsonSerializer.Serialize(new
        {
            model = Model,
            stream = true,
            messages = new object[]
            {
                new { role = "system", content = sys },
                new { role = "user", content = prompt },
            },
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

        using var resp = await ChatHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"Endpoint returned {(int)resp.StatusCode}: {err}");
        }

        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (mediaType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var text = ExtractSingleJsonContent(raw);
            if (!string.IsNullOrEmpty(text)) chunk?.Invoke(text);
            return text;
        }

        var all = new StringBuilder();
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var sr = new StreamReader(s, Encoding.UTF8);
        string? line;
        while ((line = await sr.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line[5..].Trim();
            if (payload == "[DONE]" || payload.Length == 0) continue;
            var piece = ExtractSingleJsonContent(payload);
            if (piece.Length > 0)
            {
                all.Append(piece);
                chunk?.Invoke(piece);
            }
        }
        return all.ToString();
    }

    private static string ExtractSingleJsonContent(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var dc))
                    return dc.GetString() ?? "";
                if (first.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var mc))
                    return mc.GetString() ?? "";
            }
        }
        catch { }
        return "";
    }

    public static async Task<(bool Available, List<string> Models)> ProbeModelsAsync(
        string endpoint,
        string? apiKey = null,
        CancellationToken ct = default)
    {
        var models = new List<string>();
        if (string.IsNullOrWhiteSpace(endpoint)) return (false, models);
        var baseUrl = endpoint.Trim().TrimEnd('/');
        var url = baseUrl.EndsWith("/models", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + "/models";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var resp = await ProbeHttp.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, models);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(id)) models.Add(id);
                    }
                }
            }
            return (true, models);
        }
        catch
        {
            return (false, models);
        }
    }
}
