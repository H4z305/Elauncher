using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Ai.Providers;

internal sealed class OllamaProvider : IAskProvider
{
    private static readonly HttpClient ChatHttp = new() { Timeout = TimeSpan.FromMinutes(3) };
    private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromMilliseconds(900) };

    public string Id => "ollama";
    public string Name => "Local (Ollama)";
    public string Kind => "ollama";

    public string Endpoint { get; }
    public string Model { get; }
    public string? SystemPromptOverride { get; }

    public OllamaProvider(string? endpoint = null, string model = "qwen2.5:14b-instruct", string? systemPromptOverride = null)
    {
        Endpoint = string.IsNullOrWhiteSpace(endpoint) ? "http://127.0.0.1:11434" : endpoint.Trim().TrimEnd('/');
        Model = string.IsNullOrWhiteSpace(model) ? "qwen2.5:14b-instruct" : model.Trim();
        SystemPromptOverride = systemPromptOverride;
    }

    public async Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct)
    {
        var sys = SystemPromptOverride ?? AiPromptDefaults.SystemPrompt();
        var body = JsonSerializer.Serialize(new
        {
            model = Model,
            stream = true,
            options = new { temperature = SystemPromptOverride is null ? 0.6 : 0.2 },
            messages = new object[]
            {
                new { role = "system", content = sys },
                new { role = "user", content = prompt },
            },
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint + "/api/chat")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var resp = await ChatHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException(err.Contains("not found", StringComparison.OrdinalIgnoreCase)
                ? $"Model '{Model}' isn't pulled in Ollama."
                : "Ollama said: " + resp.StatusCode);
        }

        var all = new StringBuilder();
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var sr = new StreamReader(s, Encoding.UTF8);
        string? line;
        while ((line = await sr.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            if (line.Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c))
                {
                    var t = c.GetString() ?? "";
                    if (t.Length > 0)
                    {
                        all.Append(t);
                        chunk?.Invoke(t);
                    }
                }
            }
            catch { }
        }
        return all.ToString();
    }

    public static async Task<(bool Available, List<string> Models)> ProbeAsync(string? endpoint = null, CancellationToken ct = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(endpoint) ? "http://127.0.0.1:11434" : endpoint.Trim().TrimEnd('/');
        var models = new List<string>();
        try
        {
            using var resp = await ProbeHttp.GetAsync(baseUrl + "/api/tags", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, models);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in arr.EnumerateArray())
                {
                    if (m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    {
                        var name = n.GetString();
                        if (!string.IsNullOrWhiteSpace(name)) models.Add(name);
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

    public static async Task<string> FetchVersionAsync(string? endpoint = null, CancellationToken ct = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(endpoint) ? "http://127.0.0.1:11434" : endpoint.Trim().TrimEnd('/');
        try
        {
            using var resp = await ProbeHttp.GetAsync(baseUrl + "/api/version", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "";
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? "").Trim()
                : "";
        }
        catch
        {
            return "";
        }
    }
}
