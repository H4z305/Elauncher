using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai.Providers;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.Services;

namespace EmilyLauncher.Modules.Ai;

public sealed record AiProvider(
    string Id,
    string Kind,
    string Name,
    string Target,
    string Version,
    string Status,
    bool CanAskReadOnly,
    bool CanStream);

public sealed record McpServerItem(string Source, string Name, string Command);

public sealed record SkillItem(string Source, string Id, string Name, string Description);

public sealed record CustomEndpointStatus(
    string Id,
    string Name,
    string Kind,
    string Endpoint,
    string Model,
    bool HasApiKey,
    string MaskedKey);

public sealed record AiHubSnapshot(
    IReadOnlyList<AiProvider> Providers,
    bool OllamaAvailable,
    IReadOnlyList<string> OllamaModels,
    bool LmStudioAvailable,
    IReadOnlyList<string> LmStudioModels,
    IReadOnlyList<CustomEndpointStatus> CustomEndpoints,
    IReadOnlyList<McpServerItem> McpServers,
    IReadOnlyList<SkillItem> Skills,
    string? LastOrganiseBatchId);

internal sealed partial class AiHub : ILauncherModule
{
    public string Id => "ai";
    public string Name => "AI Hub";
    public bool Optional => true;
    public bool DefaultEnabled => true;

    private static readonly string[] CliIds =
        ["claude", "codex", "gemini", "agy", "orca", "copilot", "opencode", "aider", "ollama"];

    private static readonly Regex SecretNameRegex = new(
        @"(secret|token|password|passwd|api[_-]?key|apikey|bearer|credential|private[_-]?key|auth[_-]?header|sk-[A-Za-z0-9]{8,}|ghp_[A-Za-z0-9]{8,})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, string> CheckedVersions = new(StringComparer.OrdinalIgnoreCase);

    private readonly ServicesModule? _services;
    private ModuleContext? _ctx;

    public AiHub(ServicesModule? services = null)
    {
        _services = services;
    }

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        var cfg = _ctx?.Config() ?? Store.Load();

        switch (verb)
        {
            case "status":
            case "detect":
            {
                var snap = await DetectAsync(cfg, _services?.AskProviders, ct).ConfigureAwait(false);
                return new { @event = "aiStatus", snapshot = snap };
            }

            case "checkVersion":
            {
                var id = S("id").Trim();
                if (string.IsNullOrEmpty(id)) return new { error = "Missing provider id." };
                var (ok, version, err) = await CheckVersionAsync(id, cfg, ct).ConfigureAwait(false);
                var snap = await DetectAsync(cfg, _services?.AskProviders, ct).ConfigureAwait(false);
                return new { @event = "versionChecked", ok, id, version, error = err, snapshot = snap };
            }

            case "saveEndpoint":
            {
                var id = S("id").Trim();
                var name = S("name").Trim();
                var kind = S("kind").Trim().ToLowerInvariant();
                var endpoint = S("endpoint").Trim();
                var model = S("model").Trim();
                var apiKey = S("apiKey");
                bool clearKey = B("clearKey");

                if (string.IsNullOrEmpty(endpoint))
                    return new { ok = false, error = "Endpoint URL is required." };
                if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https"))
                    return new { ok = false, error = "Endpoint must be an http:// or https:// URL." };

                if (string.IsNullOrEmpty(id)) id = Store.Slug(string.IsNullOrEmpty(name) ? uri.Host : name);
                if (kind is not ("openai" or "ollama")) kind = "openai";

                cfg.Settings.Ai ??= new AiSettings();
                cfg.Settings.Ai.Providers ??= new List<AiEndpoint>();
                var ep = cfg.Settings.Ai.Providers.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (ep is null)
                {
                    ep = new AiEndpoint { Id = id };
                    cfg.Settings.Ai.Providers.Add(ep);
                }
                ep.Kind = kind;
                ep.Name = string.IsNullOrEmpty(name) ? id : name;
                ep.Endpoint = endpoint;
                ep.Model = model;

                if (clearKey) Secrets.Delete($"ai:{id}");
                else if (!string.IsNullOrWhiteSpace(apiKey)) Secrets.Set($"ai:{id}", apiKey);

                _ctx?.Save();
                var snap = await DetectAsync(cfg, _services?.AskProviders, ct).ConfigureAwait(false);
                return new { @event = "endpointSaved", ok = true, id, snapshot = snap };
            }

            case "removeEndpoint":
            {
                var id = S("id").Trim();
                if (string.IsNullOrEmpty(id)) return new { ok = false, error = "Missing endpoint id." };
                cfg.Settings.Ai?.Providers.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                Secrets.Delete($"ai:{id}");
                _ctx?.Save();
                var snap = await DetectAsync(cfg, _services?.AskProviders, ct).ConfigureAwait(false);
                return new { @event = "endpointRemoved", ok = true, snapshot = snap };
            }

            case "setDefaults":
            {
                cfg.Settings.Ai ??= new AiSettings();
                var def = S("defaultAsk");
                var deep = S("deepAsk");
                var localModel = S("localModel");
                var wsRoot = S("workspaceRoot");
                if (!string.IsNullOrWhiteSpace(def))
                {
                    cfg.Settings.Ai.DefaultAsk = def;
                    cfg.Settings.AskBackend = def;
                }
                if (args.TryGetProperty("deepAsk", out _)) cfg.Settings.Ai.DeepAsk = deep;
                if (!string.IsNullOrWhiteSpace(localModel)) cfg.Settings.LocalModel = localModel;
                if (args.TryGetProperty("workspaceRoot", out _)) cfg.Settings.Ai.WorkspaceRoot = wsRoot;
                _ctx?.Save();
                return new { @event = "defaultsSaved", ok = true, ai = cfg.Settings.Ai, localModel = cfg.Settings.LocalModel };
            }

            case "organize":
            {
                bool useAi = B("useAi");
                var provId = S("providerId");
                IAskProvider? prov = null;
                if (useAi)
                {
                    var id = string.IsNullOrWhiteSpace(provId)
                        ? (cfg.Settings.Ai?.DefaultAsk ?? "ollama")
                        : provId;
                    prov = ResolveAskProvider(cfg, id, _services?.AskProviders);
                }
                var plan = await Organizer.AnalyzeAsync(cfg, useAi, prov, _services?.CategoryRules, null, ct).ConfigureAwait(false);
                return new { @event = "organizePlan", plan, lastBatchId = Organizer.LatestUndoBatchId() };
            }

            case "applyOrganize":
            {
                var moves = new List<(string AppId, string ProposedCat)>();
                if (args.TryGetProperty("moves", out var mvEl) && mvEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in mvEl.EnumerateArray())
                    {
                        var key = m.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
                        var cat = m.TryGetProperty("proposedCat", out var c) ? c.GetString() ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(cat))
                            moves.Add((key, cat));
                    }
                }

                var groups = new List<OrganizeGroupProposal>();
                if (args.TryGetProperty("groups", out var grEl) && grEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var g in grEl.EnumerateArray())
                    {
                        var name = g.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        var cat = g.TryGetProperty("cat", out var c) ? c.GetString() ?? "Workspaces" : "Workspaces";
                        var keys = g.TryGetProperty("memberKeys", out var mk) && mk.ValueKind == JsonValueKind.Array
                            ? mk.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
                            : Array.Empty<string>();
                        if (!string.IsNullOrWhiteSpace(name) && keys.Length >= 2)
                            groups.Add(new OrganizeGroupProposal(name, cat, keys, Array.Empty<string>(), "ai"));
                    }
                }

                var archiveIds = args.TryGetProperty("archiveIds", out var arEl) && arEl.ValueKind == JsonValueKind.Array
                    ? arEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                    : new List<string>();

                var tidyFiles = args.TryGetProperty("tidyFiles", out var tfEl) && tfEl.ValueKind == JsonValueKind.Array
                    ? tfEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                    : new List<string>();

                var (batch, updated, createdGroups, archived, tidied) = Organizer.Apply(
                    cfg, moves, groups, archiveIds, tidyFiles);
                _ctx?.Save();

                return new
                {
                    @event = "organizeApplied",
                    ok = true,
                    batchId = batch.BatchId,
                    updatedApps = updated,
                    createdGroups,
                    archivedEntries = archived,
                    tidiedShortcuts = tidied,
                    config = cfg,
                };
            }

            case "undoOrganize":
            {
                var batchId = S("batchId");
                var (ok, undoneId, reverted, removedGroups, restoredArchived, restoredShortcuts) =
                    Organizer.Undo(cfg, string.IsNullOrWhiteSpace(batchId) ? null : batchId);
                if (ok) _ctx?.Save();
                return new
                {
                    @event = "organizeUndone",
                    ok,
                    batchId = undoneId,
                    revertedApps = reverted,
                    removedGroups,
                    restoredArchived,
                    restoredShortcuts,
                    lastBatchId = Organizer.LatestUndoBatchId(),
                    config = ok ? cfg : null,
                };
            }
        }

        return new { error = $"Unknown ai verb '{verb}'." };
    }

    public static async Task<AiHubSnapshot> DetectAsync(
        Config cfg,
        IEnumerable<(LoadedPack Pack, PackAskProvider Provider)>? packProviders = null,
        CancellationToken ct = default)
    {
        var providers = new List<AiProvider>();

        // 1) Passive CLI detection (never executes any binary)
        foreach (var id in CliIds)
        {
            var resolved = Catalog.OnPath(id);
            var spec = CliProvider.Specs.TryGetValue(id, out var sp) ? sp : null;
            var name = spec?.DisplayName ?? id;
            var ver = CheckedVersions.TryGetValue(id, out var cached) ? cached : "";
            providers.Add(new AiProvider(
                Id: id,
                Kind: "cli",
                Name: name,
                Target: resolved ?? "",
                Version: ver,
                Status: resolved is not null ? "ok" : "missing",
                CanAskReadOnly: resolved is not null && (spec?.SupportsReadOnly ?? false),
                CanStream: false));
        }

        // 2) Local HTTP servers: Ollama & LM Studio
        var ollamaCustom = cfg.Settings.Ai?.Providers.FirstOrDefault(p => p.Kind.Equals("ollama", StringComparison.OrdinalIgnoreCase));
        var ollamaEndpoint = string.IsNullOrWhiteSpace(ollamaCustom?.Endpoint) ? "http://127.0.0.1:11434" : ollamaCustom!.Endpoint;
        var lmEndpoint = "http://127.0.0.1:1234/v1";

        var ollamaTask = OllamaProvider.ProbeAsync(ollamaEndpoint, ct);
        var lmTask = OpenAiCompatibleProvider.ProbeModelsAsync(lmEndpoint, null, ct);
        await Task.WhenAll(ollamaTask, lmTask).ConfigureAwait(false);

        var (ollamaOk, ollamaModels) = await ollamaTask.ConfigureAwait(false);
        var (lmOk, lmModels) = await lmTask.ConfigureAwait(false);

        var ollamaVer = CheckedVersions.TryGetValue("ollama-http", out var ov) ? ov : "";
        providers.Add(new AiProvider(
            Id: "ollama-http",
            Kind: "ollama",
            Name: "Ollama (local server)",
            Target: ollamaEndpoint,
            Version: ollamaVer,
            Status: ollamaOk ? "ok" : "unreachable",
            CanAskReadOnly: true,
            CanStream: true));

        providers.Add(new AiProvider(
            Id: "lmstudio",
            Kind: "openai",
            Name: "LM Studio (local server)",
            Target: lmEndpoint,
            Version: "",
            Status: lmOk ? "ok" : "unreachable",
            CanAskReadOnly: lmOk,
            CanStream: true));

        // 3) Custom OpenAI-compatible endpoints (secrets stay in Secrets.cs)
        var customList = new List<CustomEndpointStatus>();
        if (cfg.Settings.Ai?.Providers is { } configured)
        {
            foreach (var ep in configured)
            {
                if (string.IsNullOrWhiteSpace(ep.Id)) continue;
                var secret = Secrets.Get($"ai:{ep.Id}");
                var hasKey = secret is not null;
                customList.Add(new CustomEndpointStatus(
                    ep.Id,
                    string.IsNullOrWhiteSpace(ep.Name) ? ep.Id : ep.Name,
                    string.IsNullOrWhiteSpace(ep.Kind) ? "openai" : ep.Kind,
                    ep.Endpoint,
                    ep.Model,
                    hasKey,
                    Secrets.Mask(secret)));

                if (!ep.Kind.Equals("ollama", StringComparison.OrdinalIgnoreCase))
                {
                    providers.Add(new AiProvider(
                        Id: ep.Id,
                        Kind: "openai",
                        Name: string.IsNullOrWhiteSpace(ep.Name) ? ep.Id : ep.Name,
                        Target: ep.Endpoint,
                        Version: "",
                        Status: string.IsNullOrWhiteSpace(ep.Endpoint) ? "missing" : "ok",
                        CanAskReadOnly: !string.IsNullOrWhiteSpace(ep.Endpoint),
                        CanStream: true));
                }
            }
        }

        // 4) Pack Ask providers
        if (packProviders is not null)
        {
            foreach (var (_, p) in packProviders)
            {
                providers.Add(new AiProvider(
                    Id: p.Id,
                    Kind: "pack",
                    Name: p.Name,
                    Target: "pack",
                    Version: "",
                    Status: "ok",
                    CanAskReadOnly: true,
                    CanStream: false));
            }
        }

        // 5) Read-only MCP & Skills inventory (names & short descriptions only)
        var mcp = ReadMcpInventory();
        var skills = ReadSkillsInventory();

        return new AiHubSnapshot(
            providers,
            ollamaOk,
            ollamaModels,
            lmOk,
            lmModels,
            customList,
            mcp,
            skills,
            Organizer.LatestUndoBatchId());
    }

    public static async Task<(bool Ok, string Version, string Error)> CheckVersionAsync(
        string id,
        Config cfg,
        CancellationToken ct = default)
    {
        if (id.Equals("ollama-http", StringComparison.OrdinalIgnoreCase))
        {
            var custom = cfg.Settings.Ai?.Providers.FirstOrDefault(p => p.Kind.Equals("ollama", StringComparison.OrdinalIgnoreCase));
            var ver = await OllamaProvider.FetchVersionAsync(custom?.Endpoint, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(ver))
            {
                CheckedVersions[id] = ver;
                return (true, ver, "");
            }
            return (false, "", "Ollama server is not reachable.");
        }

        var path = Catalog.OnPath(id);
        if (string.IsNullOrWhiteSpace(path))
            return (false, "", $"'{id}' was not found on PATH.");

        try
        {
            var ver = await CliProvider.CheckVersionAsync(path, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ver))
                return (false, "", $"'{id} --version' returned no output.");

            CheckedVersions[id] = ver;
            return (true, ver, "");
        }
        catch (Exception ex)
        {
            return (false, "", ex.Message);
        }
    }

    public static IAskProvider? ResolveAskProvider(
        Config cfg,
        string providerId,
        IEnumerable<(LoadedPack Pack, PackAskProvider Provider)>? packProviders = null)
    {
        var id = string.IsNullOrWhiteSpace(providerId) ? "ollama" : providerId.Trim();

        if (packProviders is not null)
        {
            var match = packProviders.FirstOrDefault(x => x.Provider.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (match.Provider is not null)
                return new PackProvider(match.Provider, match.Pack.EffectiveVars);
        }

        var custom = cfg.Settings.Ai?.Providers.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (custom is not null)
        {
            if (string.Equals(custom.Kind, "ollama", StringComparison.OrdinalIgnoreCase))
                return new OllamaProvider(custom.Endpoint, string.IsNullOrWhiteSpace(custom.Model) ? cfg.Settings.LocalModel : custom.Model);

            return new OpenAiCompatibleProvider(
                custom.Id,
                string.IsNullOrWhiteSpace(custom.Name) ? custom.Id : custom.Name,
                custom.Endpoint,
                string.IsNullOrWhiteSpace(custom.Model) ? cfg.Settings.LocalModel : custom.Model);
        }

        if (id.StartsWith("cli:", StringComparison.OrdinalIgnoreCase) || CliProvider.Specs.ContainsKey(id))
        {
            var cliId = id.StartsWith("cli:", StringComparison.OrdinalIgnoreCase) ? id[4..] : id;
            if (!cliId.Equals("ollama", StringComparison.OrdinalIgnoreCase))
            {
                var exe = Catalog.OnPath(cliId);
                if (exe is null) return null;
                return new CliProvider(cliId, exe, () => cfg.Settings.Ai?.WorkspaceRoot);
            }
        }

        if (id is "ollama" or "local" or "ollama-http")
        {
            var ollamaCustom = cfg.Settings.Ai?.Providers.FirstOrDefault(p => p.Kind.Equals("ollama", StringComparison.OrdinalIgnoreCase));
            return new OllamaProvider(ollamaCustom?.Endpoint, cfg.Settings.LocalModel);
        }

        return null;
    }

    public static IReadOnlyList<McpServerItem> ReadMcpInventory(string? userProfileOverride = null)
    {
        var home = string.IsNullOrWhiteSpace(userProfileOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileOverride;

        var list = new List<McpServerItem>();
        if (string.IsNullOrWhiteSpace(home)) return list;

        ReadJsonMcpServers(Path.Combine(home, ".claude.json"), "claude", list);
        ReadCodexTomlMcpServers(Path.Combine(home, ".codex", "config.toml"), list);
        ReadJsonMcpServers(Path.Combine(home, ".gemini", "settings.json"), "gemini", list);

        return list;
    }

    internal static void ReadJsonMcpServers(string filePath, string source, List<McpServerItem> into)
    {
        try
        {
            if (!File.Exists(filePath)) return;
            using var stream = File.OpenRead(filePath);
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            if (!doc.RootElement.TryGetProperty("mcpServers", out var servers) || servers.ValueKind != JsonValueKind.Object)
                return;

            foreach (var prop in servers.EnumerateObject())
            {
                var name = SanitizeInventoryName(prop.Name);
                if (name is null) continue;

                // Only read the command basename (never env, args, headers, or URLs with tokens).
                var cmd = "";
                if (prop.Value.ValueKind == JsonValueKind.Object &&
                    prop.Value.TryGetProperty("command", out var cmdEl) &&
                    cmdEl.ValueKind == JsonValueKind.String)
                {
                    cmd = SafeCommandBasename(cmdEl.GetString());
                }

                into.Add(new McpServerItem(source, name, cmd));
            }
        }
        catch { }
    }

    internal static void ReadCodexTomlMcpServers(string filePath, List<McpServerItem> into)
    {
        try
        {
            if (!File.Exists(filePath)) return;
            string? currentServer = null;
            string currentCmd = "";

            void Flush()
            {
                if (currentServer is not null)
                    into.Add(new McpServerItem("codex", currentServer, currentCmd));
                currentServer = null;
                currentCmd = "";
            }

            foreach (var rawLine in File.ReadLines(filePath))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    var header = line[1..^1].Trim();
                    if (header.StartsWith("mcp_servers.", StringComparison.OrdinalIgnoreCase))
                    {
                        var rest = header["mcp_servers.".Length..];
                        // Ignore sub-tables like [mcp_servers.foo.env]
                        var firstDot = FindUnquotedDot(rest);
                        if (firstDot < 0)
                        {
                            Flush();
                            var name = SanitizeInventoryName(rest.Trim('"', '\'', ' '));
                            if (name is not null) currentServer = name;
                            continue;
                        }
                        continue;
                    }

                    Flush();
                    continue;
                }

                if (currentServer is not null && currentCmd.Length == 0)
                {
                    var eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim().Equals("command", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = line[(eq + 1)..].Trim().Trim('"', '\'');
                        currentCmd = SafeCommandBasename(val);
                    }
                }
            }
            Flush();
        }
        catch { }
    }

    private static int FindUnquotedDot(string s)
    {
        bool inQuote = false;
        char qChar = '\0';
        for (int i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (inQuote)
            {
                if (ch == qChar) inQuote = false;
            }
            else if (ch is '"' or '\'')
            {
                inQuote = true;
                qChar = ch;
            }
            else if (ch == '.')
            {
                return i;
            }
        }
        return -1;
    }

    public static IReadOnlyList<SkillItem> ReadSkillsInventory(string? userProfileOverride = null)
    {
        var home = string.IsNullOrWhiteSpace(userProfileOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileOverride;

        var list = new List<SkillItem>();
        if (string.IsNullOrWhiteSpace(home)) return list;

        var roots = new (string Source, string Dir)[]
        {
            ("claude", Path.Combine(home, ".claude", "skills")),
            ("agents", Path.Combine(home, ".agents", "skills")),
            ("gemini", Path.Combine(home, ".gemini", "skills")),
            ("codex", Path.Combine(home, ".codex", "skills")),
        };

        foreach (var (source, rootDir) in roots)
        {
            if (!Directory.Exists(rootDir)) continue;
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(rootDir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                var skillMd = Path.Combine(dir, "SKILL.md");
                if (!File.Exists(skillMd)) continue;
                var folderName = Path.GetFileName(dir);
                var safeId = SanitizeInventoryName(folderName);
                if (safeId is null) continue;

                var (fmName, fmDesc) = ReadSkillFrontmatterHead(skillMd);
                var displayName = SanitizeInventoryName(fmName) ?? safeId;
                list.Add(new SkillItem(source, safeId, displayName, fmDesc));
            }
        }

        return list;
    }

    internal static (string? Name, string Description) ReadSkillFrontmatterHead(string skillMdPath)
    {
        try
        {
            using var fs = File.OpenRead(skillMdPath);
            var buf = new byte[1024];
            int read = fs.Read(buf, 0, buf.Length);
            if (read <= 0) return (null, "");

            var head = Encoding.UTF8.GetString(buf, 0, read);
            var lines = head.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != "---")
                return (null, "");

            string? name = null;
            string desc = "";
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line == "---") break;
                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var key = line[..colon].Trim().ToLowerInvariant();
                var val = line[(colon + 1)..].Trim().Trim('"', '\'');
                if (key == "name" && name is null) name = val;
                else if (key == "description" && desc.Length == 0) desc = SanitizeDescription(val);
            }
            return (name, desc);
        }
        catch
        {
            return (null, "");
        }
    }

    private static string? SanitizeInventoryName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s.Length == 0 || s.Length > 80) return null;
        if (SecretNameRegex.IsMatch(s)) return null;
        if (s.Contains('=') || s.Contains('\\') || s.Contains('/') || s.Contains(':')) return null;
        return s;
    }

    private static string SafeCommandBasename(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim().Trim('"', '\'');
        if (SecretNameRegex.IsMatch(s) || s.Contains('=')) return "";
        try
        {
            var file = Path.GetFileName(s);
            if (string.IsNullOrWhiteSpace(file) || SecretNameRegex.IsMatch(file)) return "";
            return file;
        }
        catch
        {
            return "";
        }
    }

    private static string SanitizeDescription(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        // Shown on this PC only, so one link in the text drops that word, not the whole description.
        var s = Organizer.SanitizeField(string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => !Organizer.HoldsPathOrAddress(w))));
        if (SecretNameRegex.IsMatch(s)) return "";
        if (s.Length > 140) s = s[..137].TrimEnd() + "…";
        return s;
    }
}
