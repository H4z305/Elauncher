using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EmilyLauncher.Core;

public sealed class PackDefinition
{
    public string Schema { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? BrandName { get; set; }
    public string Version { get; set; } = "";
    public Dictionary<string, string> Vars { get; set; } = new();
    public List<PackService> Services { get; set; } = new();
    public PackBoard? Board { get; set; }
    public List<PackAskProvider> Ask { get; set; } = new();
    public PackCapture? Capture { get; set; }
    public PackCatalog? Catalog { get; set; }
}

public sealed class PackService
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "Services";
    public PackProbe? Probe { get; set; }
    public PackProbe? PausedIf { get; set; }
    public PackDetail? Detail { get; set; }
    public Dictionary<string, List<PackStep>> Actions { get; set; } = new();
}

public sealed class PackProbe
{
    public int? Port { get; set; }
    public string? Process { get; set; }
    public string? Pidfile { get; set; }
    public string? Schtask { get; set; }
    public string? Ping { get; set; }
    public int? TimeoutMs { get; set; }
    public string? FileExists { get; set; }
    public string? Http { get; set; }
    public bool WarnIfInactive { get; set; }
    public bool CheckLastResult { get; set; }
    public string? ForceState { get; set; }
}

public sealed class PackDetail
{
    public string? JsonFile { get; set; }
    public List<string> Fields { get; set; } = new();
    public int? WarnIfOlderSec { get; set; }
    public string? WarnIfPositivePath { get; set; }
    public string? Schtask { get; set; }
    public bool DownIfTaskExists { get; set; }
    public string? TextUp { get; set; }
    public string? TextDown { get; set; }
    public string? TextPaused { get; set; }
}

public sealed class PackStep
{
    public List<string>? Run { get; set; }
    public string? Cwd { get; set; }
    public int? WaitMs { get; set; }
    public string? SchtaskRun { get; set; }
    public string? Touch { get; set; }
    public string? Remove { get; set; }
}

public sealed class PackBoard
{
    public string Title { get; set; } = "Board";
    public string File { get; set; } = "";
    public string Match { get; set; } = "^- ";
    public List<string> SectionMatch { get; set; } = new();
    public int Max { get; set; } = 5;
}

public sealed class PackAskProvider
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Run { get; set; } = new();
    public string Cwd { get; set; } = "";
    public string Stdin { get; set; } = "json-prompt";
    public string Result { get; set; } = "json:result";
    public int TimeoutSec { get; set; } = 225;
    public List<string> Terminal { get; set; } = new();
}

public sealed class PackCapture
{
    public string Folder { get; set; } = "";
    public List<string> Run { get; set; } = new();
    public string Cwd { get; set; } = "";
    public string BaseDir { get; set; } = "";
    public string Stdin { get; set; } = "file";
}

public sealed class PackCatalog
{
    public List<PackCategoryRule> CategoryRules { get; set; } = new();
    public List<PackSeedEntry> Seed { get; set; } = new();
}

public sealed class PackCategoryRule
{
    public string? PathContains { get; set; }
    public string? ArgsContains { get; set; }
    public string? NamePrefix { get; set; }
    public string Cat { get; set; } = "Other";
    public string? Class { get; set; }
}

public sealed class PackSeedEntry
{
    public string Cat { get; set; } = "Other";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "app";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Pinned { get; set; }
    public int Port { get; set; }
    public int Since { get; set; } = 1;
    public string Mode { get; set; } = "menu";
    public List<SubItem> Items { get; set; } = new();
}

public sealed record PackConsentInfo(
    string Id,
    string Name,
    string? BrandName,
    string Version,
    string Path,
    string Sha256,
    Dictionary<string, string> Vars,
    List<string> Commands,
    List<string> PathsAndTargets,
    List<string> Shortcuts);

public sealed record LoadedPack(
    PackRef Ref,
    PackDefinition Def,
    Dictionary<string, string> EffectiveVars);

public sealed record PackLoadStatus(
    string Id,
    string Name,
    string? BrandName,
    string Version,
    string Path,
    string Sha256,
    bool Enabled,
    string State,
    string Error,
    int ServiceCount);

internal static class PackLoader
{
    public const string SupportedSchema = "emily-launcher.pack/1";

    private static readonly JsonSerializerOptions ReadJson = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Reads the file once, so that the content and its SHA-256 always belong together.</summary>
    public static (PackDefinition Def, string Sha256) Read(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Pack file not found.", filePath);

        var bytes = File.ReadAllBytes(filePath);
        ReadOnlySpan<byte> json = bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes;
        var def = JsonSerializer.Deserialize<PackDefinition>(json, ReadJson)
            ?? throw new InvalidDataException("Pack file is empty.");

        if (!string.Equals(def.Schema, SupportedSchema, StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported pack schema '{def.Schema}'. Expected '{SupportedSchema}'.");
        if (string.IsNullOrWhiteSpace(def.Id))
            throw new InvalidDataException("Pack is missing required 'id'.");
        if (string.IsNullOrWhiteSpace(def.Name))
            def.Name = def.Id;

        def.Vars ??= new Dictionary<string, string>();
        def.Services ??= new List<PackService>();
        def.Ask ??= new List<PackAskProvider>();
        return (def, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    public static PackConsentInfo Inspect(string filePath, Dictionary<string, string>? varOverrides = null)
    {
        var full = Path.GetFullPath(filePath);
        var (def, sha) = Read(full);
        return Describe(full, def, sha, varOverrides);
    }

    /// <summary>Everything the pack would enable, for the approval window.</summary>
    public static PackConsentInfo Describe(string full, PackDefinition def, string sha, Dictionary<string, string>? varOverrides = null)
    {
        var vars = MergeVars(def.Vars, varOverrides);
        var commands = new List<string>();
        var targets = new List<string>();

        foreach (var svc in def.Services)
        {
            if (svc.Probe?.Pidfile is not null) targets.Add($"probe pidfile: {Expand(svc.Probe.Pidfile, vars)}");
            if (svc.Probe?.FileExists is not null) targets.Add($"probe file: {Expand(svc.Probe.FileExists, vars)}");
            if (svc.Probe?.Schtask is not null) targets.Add($"probe schtask: {svc.Probe.Schtask}");
            if (svc.Probe?.Port is int port) targets.Add($"probe port: 127.0.0.1:{port}");
            if (svc.Probe?.Ping is not null) targets.Add($"probe ping: {svc.Probe.Ping}");
            if (svc.Probe?.Http is not null) targets.Add($"probe http: {Expand(svc.Probe.Http, vars)}");

            foreach (var (actName, steps) in svc.Actions)
            {
                foreach (var st in steps)
                {
                    if (st.Run is { Count: > 0 })
                        commands.Add($"{svc.Id}.{actName}: run [{string.Join(" ", st.Run.Select(x => Expand(x, vars)))}]" +
                            (st.Cwd is not null ? $" (cwd: {Expand(st.Cwd, vars)})" : ""));
                    if (!string.IsNullOrWhiteSpace(st.SchtaskRun))
                        commands.Add($"{svc.Id}.{actName}: schtaskRun {st.SchtaskRun}");
                    if (!string.IsNullOrWhiteSpace(st.Touch))
                        commands.Add($"{svc.Id}.{actName}: touch {Expand(st.Touch, vars)}");
                    if (!string.IsNullOrWhiteSpace(st.Remove))
                        commands.Add($"{svc.Id}.{actName}: remove {Expand(st.Remove, vars)}");
                }
            }
        }

        if (def.Board is not null && !string.IsNullOrWhiteSpace(def.Board.File))
            targets.Add($"board file: {Expand(def.Board.File, vars)}");

        foreach (var a in def.Ask)
        {
            if (a.Run.Count > 0)
                commands.Add($"ask.{a.Id}: [{string.Join(" ", a.Run.Select(x => Expand(x, vars)))}]");
            if (a.Terminal.Count > 0)
                commands.Add($"ask.{a.Id}.terminal: [{string.Join(" ", a.Terminal.Select(x => Expand(x, vars)))}]");
        }

        if (def.Capture is not null)
        {
            if (!string.IsNullOrWhiteSpace(def.Capture.Folder))
                targets.Add($"capture folder: {Expand(def.Capture.Folder, vars)}");
            if (def.Capture.Run.Count > 0)
                commands.Add($"capture: [{string.Join(" ", def.Capture.Run.Select(x => Expand(x, vars)))}]");
        }

        var shortcuts = new List<string>();
        foreach (var s in def.Catalog?.Seed ?? [])
        {
            string Line(string name, string path, string args) => $"{name} → {Expand(path, vars)} {Expand(args, vars)}".TrimEnd();
            shortcuts.Add(Line(s.Name, s.Path, s.Args));
            foreach (var it in s.Items ?? []) shortcuts.Add(Line($"{s.Name} / {it.Label}", it.Path, it.Args));
        }

        return new PackConsentInfo(def.Id, def.Name, def.BrandName, def.Version, full, sha, vars, commands, targets, shortcuts);
    }

    public static Dictionary<string, string> MergeVars(
        IReadOnlyDictionary<string, string> defaults,
        IReadOnlyDictionary<string, string>? overrides)
    {
        var merged = new Dictionary<string, string>(defaults, StringComparer.OrdinalIgnoreCase);
        if (overrides is not null)
        {
            foreach (var (k, v) in overrides)
                if (!string.IsNullOrWhiteSpace(v)) merged[k] = v;
        }
        return merged;
    }

    public static string Expand(string? input, IReadOnlyDictionary<string, string> vars)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var res = input;
        foreach (var (k, v) in vars)
            res = res.Replace("${" + k + "}", v, StringComparison.OrdinalIgnoreCase);
        return Environment.ExpandEnvironmentVariables(res);
    }

    public static bool IsInsideVarsRoot(string targetPath, IReadOnlyDictionary<string, string> vars)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        var fullTarget = Path.GetFullPath(targetPath);
        foreach (var val in vars.Values)
        {
            if (string.IsNullOrWhiteSpace(val)) continue;
            var expanded = Environment.ExpandEnvironmentVariables(val);
            if (!Path.IsPathRooted(expanded)) continue;
            var root = Path.GetFullPath(expanded)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullTarget.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static (List<LoadedPack> Active, List<PackLoadStatus> Statuses) LoadAll(IReadOnlyList<PackRef> refs)
    {
        var active = new List<LoadedPack>();
        var statuses = new List<PackLoadStatus>();

        foreach (var pr in refs)
        {
            if (string.IsNullOrWhiteSpace(pr.Path)) continue;
            if (!pr.Enabled)
            {
                statuses.Add(new PackLoadStatus(pr.Id, pr.Id, null, "", pr.Path, pr.Sha256, false, "disabled", "", 0));
                continue;
            }
            if (!File.Exists(pr.Path))
            {
                statuses.Add(new PackLoadStatus(pr.Id, pr.Id, null, "", pr.Path, pr.Sha256, true, "missing", "Pack file not found.", 0));
                continue;
            }

            try
            {
                var (def, actualSha) = Read(pr.Path);
                if (!string.Equals(actualSha, pr.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    statuses.Add(new PackLoadStatus(def.Id, def.Name, def.BrandName, def.Version, pr.Path, actualSha,
                        true, "hash-mismatch", "Pack file changed since approval. Re-approve to enable.", def.Services.Count));
                    continue;
                }

                var vars = MergeVars(def.Vars, pr.Vars);
                active.Add(new LoadedPack(pr, def, vars));
                statuses.Add(new PackLoadStatus(def.Id, def.Name, def.BrandName, def.Version, pr.Path, actualSha,
                    true, "ok", "", def.Services.Count));
            }
            catch (Exception ex)
            {
                statuses.Add(new PackLoadStatus(pr.Id, pr.Id, null, "", pr.Path, pr.Sha256, true, "error", ex.Message, 0));
            }
        }

        return (active, statuses);
    }
}
