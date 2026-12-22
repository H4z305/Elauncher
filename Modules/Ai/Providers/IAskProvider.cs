using System;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Ai.Providers;

public interface IAskProvider
{
    string Id { get; }
    string Name { get; }
    string Kind { get; }
    Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct);
}

internal static class AiPromptDefaults
{
    public static string SystemPrompt() =>
        "You are a concise, helpful desktop assistant. " +
        "Answer briefly (a few sentences or short lists when helpful). " +
        "If you do not know something, say so directly without guessing. " +
        $"Current local time: {DateTime.Now:dddd d MMMM yyyy, HH:mm}.";
}
