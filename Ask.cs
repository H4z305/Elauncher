using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai.Providers;

namespace EmilyLauncher;

/// <summary>
/// Thin facade over Modules/Ai/Providers for inline Ask and pack terminal handoffs.
/// </summary>
internal static class Ask
{
    public static Task<string> Local(string question, string model, Action<string> chunk, CancellationToken ct, string? endpoint = null) =>
        new OllamaProvider(endpoint, model).AskAsync(question, chunk, ct);

    public static Task<string> OpenAiCompatible(
        string question, string endpoint, string model, string? apiKey, Action<string> chunk, CancellationToken ct) =>
        new OpenAiCompatibleProvider("openai", "OpenAI-compatible", endpoint, model, apiKey).AskAsync(question, chunk, ct);

    public static Task<(string Text, string Error)> RunPackProvider(
        PackAskProvider provider, IReadOnlyDictionary<string, string> vars, string question, CancellationToken ct) =>
        new PackProvider(provider, vars).ExecuteAsync(question, ct);

    public static (bool Ok, string Error) ContinueInTerminal(
        PackAskProvider provider, IReadOnlyDictionary<string, string> vars, string question) =>
        PackProvider.ContinueInTerminal(provider, vars, question);
}
