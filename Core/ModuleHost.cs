using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Kinlink;
using EmilyLauncher.Modules.Services;
using EmilyLauncher.Modules.Updater;
using EmilyLauncher.Modules.WuShield;

namespace EmilyLauncher.Core;

public sealed record StatusChip(string Id, string Text, string Tone, string Tooltip);

public interface ILauncherModule
{
    string Id { get; }
    string Name { get; }
    bool Optional { get; }
    bool DefaultEnabled { get; }
    Task StartAsync(ModuleContext ctx, CancellationToken ct);
    Task StopAsync();
    Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct);
    IEnumerable<SysAction> Actions() => [];
    IEnumerable<StatusChip> Chips() => [];
}

public sealed record ModuleContext(
    Func<Config> Config,
    Action Save,
    Action<string, object> Post,
    ElevationBroker Elevation,
    OnboardClient Onboard,
    Action<string, Exception?> Log)
{
    public ModuleContext(Func<Config> config, Action save, Action<string, object> post, Action<string, Exception?> log)
        : this(config, save, post, new ElevationBroker(), new OnboardClient(() => config().Settings), log) { }

    public ModuleContext(Func<Config> config, Action save, Action<string, object> post, OnboardClient onboard, Action<string, Exception?> log)
        : this(config, save, post, new ElevationBroker(), onboard, log) { }
}

public enum ModuleState
{
    Off,
    Starting,
    Ok,
    Degraded,
}

internal sealed class PlaceholderSlotModule : ILauncherModule
{
    public string Id { get; }
    public string Name { get; }
    public bool Optional { get; }
    public bool DefaultEnabled { get; }

    public PlaceholderSlotModule(string id, string name, bool optional, bool defaultEnabled)
    {
        Id = id;
        Name = name;
        Optional = optional;
        DefaultEnabled = defaultEnabled;
    }

    public Task StartAsync(ModuleContext ctx, CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync() => Task.CompletedTask;

    public Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct) =>
        Task.FromResult<object?>(new { ok = false, error = $"{Name} is not active in this build." });
}

internal sealed class ModuleHost
{
    private sealed class Entry
    {
        public required ILauncherModule Module { get; init; }
        public ModuleState State { get; set; } = ModuleState.Off;
        public string Error { get; set; } = "";
    }

    private readonly List<Entry> _entries = new();
    private readonly Dictionary<string, Entry> _byId = new(StringComparer.OrdinalIgnoreCase);
    private ModuleContext? _ctx;

    public ModuleHost(IEnumerable<ILauncherModule>? modules = null)
    {
        var list = modules ?? CreateDefaultModules();
        foreach (var m in list)
        {
            var e = new Entry { Module = m };
            _entries.Add(e);
            _byId[m.Id] = e;
        }
    }

    private static IEnumerable<ILauncherModule> CreateDefaultModules()
    {
        var services = new Modules.Services.ServicesModule();
        var scanner = new Modules.Scanner.ProgramScanner(getPackRules: () => services.CategoryRules);
        var onboard = new Modules.Onboard.OnboardModule();
        var updater = new SetupUpdater();
        var wushield = new WuShieldModule();
        var ai = new AiHub(services);
        var kinlink = new KinlinkModule();

        yield return services;
        yield return scanner;
        yield return onboard;
        yield return updater;
        yield return wushield;
        yield return ai;
        yield return new PlaceholderSlotModule("games", "Games shelf", optional: true, defaultEnabled: true);
        yield return new PlaceholderSlotModule("gpu", "GPU monitor", optional: true, defaultEnabled: true);
        yield return new PlaceholderSlotModule("files", "File search", optional: true, defaultEnabled: true);
        yield return kinlink;
    }

    public T? Get<T>(string id) where T : class, ILauncherModule =>
        _byId.TryGetValue(id, out var e) ? e.Module as T : null;

    public async Task StartAllAsync(ModuleContext ctx, CancellationToken ct = default)
    {
        _ctx = ctx;
        var cfg = ctx.Config();
        cfg.Settings.Modules ??= new Dictionary<string, ModuleSettings>();
        bool changed = false;

        foreach (var e in _entries)
        {
            if (!cfg.Settings.Modules.TryGetValue(e.Module.Id, out var ms))
            {
                ms = new ModuleSettings { Enabled = e.Module.DefaultEnabled };
                cfg.Settings.Modules[e.Module.Id] = ms;
                changed = true;
            }
            // 2.0.7 and older saved Kinlink as off whenever they missed its profile folder, so that "off" was
            // rarely a choice. Turn it on once; from then on the switch is the user's.
            if (e.Module is KinlinkModule && ms.Values.TryAdd("autoOn", "1"))
            {
                ms.Enabled = true;
                changed = true;
            }
            if (!e.Module.Optional && !ms.Enabled)
            {
                ms.Enabled = true;
                changed = true;
            }
            if (!ms.Enabled)
            {
                e.State = ModuleState.Off;
                e.Error = "";
                continue;
            }
            await StartEntryAsync(e, ctx, ct);
        }

        if (changed) ctx.Save();
    }

    private static async Task StartEntryAsync(Entry e, ModuleContext ctx, CancellationToken ct)
    {
        if (e.Module is PlaceholderSlotModule && !e.Module.DefaultEnabled)
        {
            e.State = ModuleState.Off;
            e.Error = "";
            return;
        }
        e.State = ModuleState.Starting;
        e.Error = "";
        try
        {
            await e.Module.StartAsync(ctx, ct);
            e.State = ModuleState.Ok;
        }
        catch (Exception ex)
        {
            e.State = ModuleState.Degraded;
            e.Error = ex.Message;
            ctx.Log($"module {e.Module.Id} start failed", ex);
        }
    }

    /// <summary>All at once and away from the window, so one slow module holds up neither the others nor the user.</summary>
    /// <returns>False if some were still busy after the limit. They end with the process.</returns>
    public async Task<bool> StopAllAsync(TimeSpan limit)
    {
        var all = Task.WhenAll(_entries.Where(e => e.State != ModuleState.Off).Select(e => Task.Run(async () =>
        {
            try { await e.Module.StopAsync(); }
            catch (Exception ex) { _ctx?.Log($"module {e.Module.Id} stop failed", ex); }
            e.State = ModuleState.Off;
        })));
        return await Task.WhenAny(all, Task.Delay(limit)) == all;
    }

    public IReadOnlyList<(ILauncherModule M, ModuleState S, string Error)> List() =>
        _entries.Select(e => (e.Module, e.State, e.Error)).ToList();

    public List<object> ToWire()
    {
        var cfg = _ctx?.Config();
        return _entries.Select(e =>
        {
            bool enabled = cfg is not null && cfg.Settings.Modules.TryGetValue(e.Module.Id, out var ms)
                ? ms.Enabled
                : e.Module.DefaultEnabled;
            return (object)new
            {
                id = e.Module.Id,
                name = e.Module.Name,
                optional = e.Module.Optional,
                enabled,
                state = e.State.ToString().ToLowerInvariant(),
                error = e.Error,
            };
        }).ToList();
    }

    public async Task SetEnabled(string id, bool on, CancellationToken ct = default)
    {
        if (_ctx is null || !_byId.TryGetValue(id, out var e)) return;
        if (!e.Module.Optional && !on) return;

        var cfg = _ctx.Config();
        cfg.Settings.Modules ??= new Dictionary<string, ModuleSettings>();
        if (!cfg.Settings.Modules.TryGetValue(id, out var ms))
        {
            ms = new ModuleSettings();
            cfg.Settings.Modules[id] = ms;
        }
        ms.Enabled = on;
        _ctx.Save();

        if (on)
        {
            await StartEntryAsync(e, _ctx, ct);
        }
        else
        {
            try { await e.Module.StopAsync(); } catch (Exception ex) { _ctx.Log($"module {id} stop failed", ex); }
            e.State = ModuleState.Off;
            e.Error = "";
        }
        _ctx.Post("modules", ToWire());
    }

    public async Task<object?> Route(string id, string verb, JsonElement args, CancellationToken ct = default)
    {
        if (!_byId.TryGetValue(id, out var e))
            return new { error = $"Unknown module '{id}'." };
        if (e.State == ModuleState.Off)
            return new { error = $"Module '{e.Module.Name}' is turned off." };

        try
        {
            return await e.Module.HandleAsync(verb, args, ct);
        }
        catch (Exception ex)
        {
            e.State = ModuleState.Degraded;
            e.Error = ex.Message;
            _ctx?.Log($"module {id}.{verb} failed", ex);
            _ctx?.Post("modules", ToWire());
            return new { error = ex.Message };
        }
    }

    public IEnumerable<SysAction> Actions() =>
        _entries.Where(e => e.State != ModuleState.Off).SelectMany(e => e.Module.Actions());

    public IEnumerable<StatusChip> Chips() =>
        _entries.Where(e => e.State != ModuleState.Off).SelectMany(e => e.Module.Chips());
}
