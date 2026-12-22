using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Onboard;

internal sealed class OnboardModule : ILauncherModule
{
    public string Id => "onboard";
    public string Name => "Workspace onboarding";
    public bool Optional => false;
    public bool DefaultEnabled => true;

    private ModuleContext? _ctx;

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        if (_ctx is null) return new { error = "Onboard module not initialized." };
        var client = _ctx.Onboard;

        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        try
        {
            switch (verb)
            {
                case "detect":
                {
                    var info = client.Detect();
                    return new
                    {
                        @event = "detected",
                        available = info.Available,
                        kind = info.Kind,
                        executablePath = info.ExecutablePath,
                        requiresOnboardSubcommand = info.RequiresOnboardSubcommand,
                        message = info.Message,
                    };
                }

                case "questions":
                {
                    using var doc = await client.QuestionsAsync(ct).ConfigureAwait(false);
                    return new { @event = "questions", payload = doc.RootElement.Clone() };
                }

                case "scan":
                {
                    var path = S("path");
                    if (string.IsNullOrWhiteSpace(path))
                        return new { error = "Choose a folder path to scan." };
                    using var doc = await client.ScanAsync(path, B("pathTools"), ct).ConfigureAwait(false);
                    return new { @event = "scan", payload = doc.RootElement.Clone() };
                }

                case "plan":
                {
                    if (!args.TryGetProperty("answers", out var answersEl))
                        return new { error = "Missing answers payload." };
                    using var doc = await client.PlanAsync(answersEl.GetRawText(), ct).ConfigureAwait(false);
                    return new { @event = "plan", payload = doc.RootElement.Clone() };
                }

                case "preview":
                {
                    if (!args.TryGetProperty("plan", out var planEl))
                        return new { error = "Missing plan payload." };
                    using var doc = await client.PreviewAsync(planEl.GetRawText(), ct).ConfigureAwait(false);
                    return new { @event = "preview", payload = doc.RootElement.Clone() };
                }

                case "apply":
                {
                    if (!args.TryGetProperty("plan", out var planEl))
                        return new { error = "Missing plan payload." };
                    using var doc = await client.ApplyAsync(planEl.GetRawText(), ct).ConfigureAwait(false);
                    var cfg = _ctx.Config();
                    cfg.Settings.Ai ??= new AiSettings();
                    if (planEl.TryGetProperty("answers", out var ans) && ans.TryGetProperty("root", out var rt) && rt.ValueKind == JsonValueKind.String)
                        cfg.Settings.Ai.WorkspaceRoot = rt.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("rollbackId", out var rb) && rb.ValueKind == JsonValueKind.String)
                        cfg.Settings.Ai.LastPlanId = rb.GetString() ?? "";
                    else if (planEl.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
                        cfg.Settings.Ai.LastPlanId = dg.GetString() ?? "";
                    _ctx.Save();
                    return new { @event = "applied", payload = doc.RootElement.Clone() };
                }

                case "rollback":
                {
                    if (!args.TryGetProperty("plan", out var planEl))
                        return new { error = "Missing plan payload." };
                    using var doc = await client.RollbackAsync(planEl.GetRawText(), ct).ConfigureAwait(false);
                    if (_ctx.Config().Settings.Ai is { } ai)
                    {
                        ai.WorkspaceRoot = "";
                        ai.LastPlanId = "";
                        _ctx.Save();
                    }
                    return new { @event = "rolledBack", payload = doc.RootElement.Clone() };
                }

                case "health":
                {
                    var path = S("path");
                    if (string.IsNullOrWhiteSpace(path))
                        path = _ctx.Config().Settings.Ai?.WorkspaceRoot ?? "";
                    if (string.IsNullOrWhiteSpace(path))
                        return new { error = "No workspace root configured." };
                    using var doc = await client.HealthAsync(path, B("fix"), ct).ConfigureAwait(false);
                    return new { @event = "health", payload = doc.RootElement.Clone() };
                }
            }
        }
        catch (OnboardException ex)
        {
            return new { error = ex.Message, exitCode = ex.ExitCode };
        }

        return new { error = $"Unknown onboard verb '{verb}'." };
    }
}
