using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Scanner;

/// <summary>
/// Single owner of program and shortcut categorization rules.
/// Combines active pack category rules with built-in rules.
/// </summary>
internal static class Categorizer
{
    private sealed record CatRule(string Cat, string[] Substrings, string[] ExactExes);

    private static readonly string[] GameLaunchers =
    {
        "steam.exe", "epicgameslauncher", "ealauncher", "eadesktop", "ea app", "battle.net",
        "ubisoft", "upc.exe", "launcherpatcher", "rockstar", "social club",
        "overwolf", "polarsteam", "nucleus", "beammp-launcher", "alterware",
        "vortex", "wemod", "cheat engine", "thunderstore", "plutonium",
        "anticheatexpert", "riot vanguard", "riotclient", "dlss swapper", "lossless scaling",
        "rivatuner", "rtss", "steamtools", "save garage", "gryphlink",
        "ds4windows", "dualsense", "playnite", "heroic", "curseforge", "modrinth",
    };

    private static readonly CatRule[] Rules =
    {
        new("Local AI",
            ["opencode", "ollama", "comfy", "lm studio", "claude", "harbor", "codex", "gemini", "copilot", "aider", "jan.ai", "gpt4all", "koboldcpp", "orca", "deepseek", "antigravity", "openclaw", "pinokio", "fooocus", "whisper", "huggingface", "kairos", "yapfast", "capri", "perplexity"],
            ["claude", "codex", "gemini", "agy", "orca", "copilot", "opencode", "aider", "ollama", "yapfast", "kairos", "capri"]),
        new("Browsers",
            ["google chrome", "mozilla firefox", "brave", "microsoft edge", "opera", "vivaldi", "zen browser", "comet", "waterfox", "librewolf", "tor browser", "floorp", "chromium"],
            ["chrome", "firefox", "brave", "msedge", "opera", "vivaldi", "zen", "comet", "waterfox", "librewolf"]),
        new("Emulators",
            ["bluestacks", "mumu", "nox", "ldplayer", "retroarch", "dolphin", "pcsx2", "pcsxr", "rpcs3", "ryujinx", "yuzu", "citra", "eden", "azahar", "shadps4", "ppsspp", "cemu", "duckstation", "xemu", "xenia", "mame", "mednafen"],
            ["shadps4", "rpcs3", "pcsx2", "ryujinx", "dolphin", "retroarch", "azahar", "eden", "xemu"]),
        new("Content",
            ["davinci", "obs studio", "obs-studio", "gimp", "audacity", "youtube", "video2x", "handbrake", "myinstants", "premiere", "photoshop", "illustrator", "lightroom", "after effects", "capcut", "figma", "blender", "spotify", "vlc", "ibo player", "sharex", "upscayl", "kdenlive", "ffmpeg", "yt-dlp", "foobar2000", "musicbee", "krita", "inkscape", "stremio", "plex", "tautulli", "jellyfin", "kodi", "iptv", "musehub", "avisynth", "potplayer", "mpc-hc", "mpv", "voicemeeter", "soundpad", "equalizer", "peace", "resanance", "pear desktop", "apple music"],
            ["ffmpeg", "yt-dlp", "obs", "obs64", "obs32", "gimp-3", "spotify", "vlc", "stremio", "plex", "mpv", "potplayer64", "audacity", "handbrake"]),
        new("Network",
            ["anydesk", "radmin", "vpn", "parsec", "sunshine", "moonlight", "teamviewer", "localsend", "tailscale", "wireguard", "kinlink", "mullvad", "protonvpn", "rustdesk", "discord", "telegram", "slack", "zoom", "microsoft teams", "msteams", "whatsapp", "signal", "qbittorrent", "filezilla", "winscp", "cloudflare", "cloudflared", "onedrive", "google drive", "googledrivefs", "dropbox", "syncthing", "synctrayzor", "free download manager", "fdm", "jdownloader", "motrix", "nmap", "wireshark", "zerotier", "hamachi"],
            ["kl", "kinlink", "tailscale", "discord", "telegram", "slack", "cloudflared", "anydesk", "rustdesk", "parsec", "fdm", "qbittorrent", "filezilla", "localsend", "synctrayzor", "ms-teams"]),
        new("Dev",
            ["vscode", "visual studio", "notepad", "renotepad", "sublime", "docker", "putty", "ib gateway", "alacritty", "wezterm", "zed", "yazi", "neovim", "helix", "lazygit", "starship", "jetbrains", "intellij", "pycharm", "rider", "rustrover", "webstorm", "goland", "clion", "datagrip", "dbeaver", "postman", "insomnia", "gitkraken", "sourcetree", "windows terminal", "powershell", "android studio", "inno setup", "tesseract", "argus", "msys2", "mingw", "cmake", "python", "node.js", "deno", "rustup", "postgresql", "sqlite", "redis", "wsl", "ubuntu", "cursor", "windsurf"],
            ["code", "cursor", "windsurf", "git", "gh", "node", "npm", "pnpm", "bun", "deno", "python", "uv", "pip", "rustc", "cargo", "rustup", "go", "dotnet", "alacritty", "wezterm", "zed", "yazi", "renotepad", "notepad++", "arke", "argus", "nvim", "hx", "rg", "fd", "fzf", "bat", "eza", "zoxide", "delta", "jq", "yq", "starship", "lazygit", "cmake", "ninja", "curl", "wt", "pwsh", "iscc", "tesseract"]),
        new("Productivity",
            ["obsidian", "notion", "bitwarden", "1password", "keepass", "libreoffice", "microsoft office", "microsoft 365", "winword", "excel", "powerpnt", "outlook", "acrobat", "foxit", "sumatrapdf", "pdf24", "onenote", "todoist", "ticktick", "anki", "thunderbird", "zotero", "calibre", "siyuan", "logseq", "deepl", "grammarly", "espanso", "raycast", "flow launcher"],
            ["obsidian", "bitwarden", "winword", "excel", "powerpnt", "outlook", "siyuan", "pdf24", "sumatrapdf", "anki"]),
        new("System",
            ["process hacker", "system informer", "wiztree", "crystal", "revo", "hwmonitor", "hwinfo", "afterburner", "atlas", "3utools", "rhi", "ddu", "msi", "powertoys", "everything", "7-zip", "winrar", "nanazip", "rufus", "ventoy", "cpu-z", "gpu-z", "topgrade", "krokiet", "komorebi", "whkd", "bulk rename", "treesize", "windirstat", "autohotkey", "ear trumpet", "eartrumpet", "nvidia", "amd ", "radeon", "realtek", "intel ", "bluetooth", "chipset", "vulkan", "directx", "visual c++", "vcredist", ".net ", "dotnet", "webview2", "npcap", "pawnio", "vigem", "tap-windows", "openrgb", "fancontrol", "startallback", "translucenttb", "sandboxie", "veracrypt", "malwarebytes", "glaze", "frame-ui"],
            ["topgrade", "krokiet", "dust", "dua", "ouch", "komorebi", "whkd", "7z", "7zfm", "es", "scoop", "choco", "winget", "winrar", "rufus", "wiztree64", "wiztree", "revounin", "everything", "hwmonitor", "crystaldiskinfo", "3utools"]),
    };

    public static void ClassifyDesktopItem(
        DeskItem it,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
    {
        var name = (it.Name ?? "").ToLowerInvariant();
        var t = (it.Target ?? "").ToLowerInvariant();
        var a = (it.Args ?? "").ToLowerInvariant();
        var u = (it.Url ?? "").ToLowerInvariant();

        if (u.StartsWith("steam://rungameid/", StringComparison.Ordinal) ||
            u.StartsWith("com.epicgames.launcher://", StringComparison.Ordinal))
        {
            it.Class = "game";
            it.Cat = "Games";
            return;
        }
        if (u.Length > 0)
        {
            it.Class = "web";
            it.Cat = "Web";
            return;
        }

        if (t.Contains("tcno-acc-switcher", StringComparison.Ordinal) || name.StartsWith("switch to ", StringComparison.Ordinal))
        {
            it.Class = "switcher";
            it.Cat = "Steam accounts";
            return;
        }

        if (TryMatchPackRules(name, t, a, packRules, out var packCat, out var packClass))
        {
            it.Class = packClass;
            it.Cat = packCat;
            return;
        }

        if (GameLaunchers.Any(k => t.Contains(k, StringComparison.Ordinal) || name.Contains(k, StringComparison.Ordinal)) ||
            a.Contains("--doorstop", StringComparison.Ordinal))
        {
            it.Class = "gametool";
            it.Cat = "Game tools";
            return;
        }
        if (t.Contains(@"\steamapps\common\", StringComparison.Ordinal) ||
            t.Contains(@"\steamlibrary\", StringComparison.Ordinal))
        {
            it.Class = "game";
            it.Cat = "Games";
            return;
        }

        it.Class = "app";
        it.Cat = Categorize(it.Name, it.Target, it.Args, "app", "", null, null);
    }

    public static string Categorize(
        string? name,
        string? exe,
        string? args,
        string kind,
        string? publisher = null,
        IReadOnlyCollection<string>? tags = null,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null) =>
        Categorize(name, exe, args, kind, publisher, tags, packRules, null, null);

    public static bool IsMicrosoftApp(
        string? name,
        string? exe,
        string? args,
        string kind,
        string? publisher = null,
        string? wingetId = null,
        string? aumid = null)
    {
        if (string.Equals(kind, "game", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "folder", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "repo", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "group", StringComparison.OrdinalIgnoreCase))
            return false;

        var n = (name ?? "").ToLowerInvariant();
        var t = (exe ?? "").ToLowerInvariant();
        var wid = (wingetId ?? "").ToLowerInvariant();
        var am = (aumid ?? "").ToLowerInvariant();
        var pub = (publisher ?? "").ToLowerInvariant();
        var stem = ExtractExeStem(t);

        if (t.StartsWith("steam://", StringComparison.Ordinal) ||
            t.StartsWith("com.epicgames.launcher://", StringComparison.Ordinal) ||
            t.Contains(@"\steamapps\common\", StringComparison.Ordinal) ||
            t.Contains(@"\steamlibrary\", StringComparison.Ordinal))
            return false;

        if (pub.Contains("microsoft", StringComparison.Ordinal))
            return true;

        if (wid.StartsWith("microsoft.", StringComparison.Ordinal) ||
            wid.StartsWith("microsoftcorporationii.", StringComparison.Ordinal) ||
            wid.StartsWith("msteams", StringComparison.Ordinal) ||
            wid.Contains(@"\microsoft.", StringComparison.Ordinal) ||
            wid.Contains(@"\microsoftcorporationii.", StringComparison.Ordinal) ||
            wid.Contains(@"\msteams_", StringComparison.Ordinal) ||
            wid.Contains("odphotosonedrivesetup", StringComparison.Ordinal))
            return true;

        if (am.StartsWith("microsoft.", StringComparison.Ordinal) ||
            am.StartsWith("microsoftcorporationii.", StringComparison.Ordinal) ||
            am.StartsWith("msteams_", StringComparison.Ordinal) ||
            am.StartsWith("windows.immersivecontrolpanel", StringComparison.Ordinal))
            return true;

        if (t.Contains(@"\microsoft edge\", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft\edge", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft\onedrive", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft office", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft visual studio", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft vs code", StringComparison.Ordinal) ||
            t.Contains(@"\powertoys\", StringComparison.Ordinal) ||
            t.Contains(@"\windowsterminal", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\microsoft.", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\microsoftcorporationii.", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\msteams_", StringComparison.Ordinal))
            return true;

        string[] exactStems =
        [
            "msedge", "onedrive", "winword", "excel", "powerpnt", "outlook",
            "onenote", "ms-teams", "powertoys", "olk", "copilot"
        ];
        if (stem.Length > 0 && exactStems.Any(ex => string.Equals(stem, ex, StringComparison.Ordinal)))
            return true;

        string[] msNames =
        [
            "microsoft ", "onedrive", "microsoft edge", "msedge", "webview2",
            "microsoft 365", "office 365", "microsoft teams", "msteams", "powertoys",
            "windows terminal", "windows security", "windows software development kit",
            "windows sdk", "windows subsystem for linux", "visual studio",
            "vs code", "vscode", "visual c++", "vcredist", ".net runtime",
            ".net sdk", "asp.net core", "windows desktop runtime", "powershell",
            "quick assist", "phone link", "pc health check", "clipchamp",
            "sysinternals", "dev home", "command palette", "sticky notes",
            "whiteboard", "outlook", "onenote", "winword", "game bar", "xbox",
            "microsoft copilot"
        ];
        return msNames.Any(k => ContainsTokenOrPhrase(n, k) || ContainsTokenOrPhrase(t, k));
    }

    public static string Categorize(
        string? name,
        string? exe,
        string? args,
        string kind,
        string? publisher,
        IReadOnlyCollection<string>? tags,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules,
        string? wingetId,
        string? aumid = null)
    {
        if (string.Equals(kind, "game", StringComparison.OrdinalIgnoreCase))
            return "Games";

        var n = (name ?? "").ToLowerInvariant();
        var t = (exe ?? "").ToLowerInvariant();
        var a = (args ?? "").ToLowerInvariant();
        var pub = (publisher ?? "").ToLowerInvariant();
        var stem = ExtractExeStem(t);

        if (TryMatchPackRules(n, t, a, packRules, out var packCat, out _))
            return packCat;

        if (IsMicrosoftApp(name, exe, args, kind, publisher, wingetId, aumid))
            return "Microsoft";

        if (GameLaunchers.Any(k => t.Contains(k, StringComparison.Ordinal) || n.Contains(k, StringComparison.Ordinal)) ||
            a.Contains("--doorstop", StringComparison.Ordinal))
            return "Game tools";

        if (t.Contains(@"\steamapps\common\", StringComparison.Ordinal) ||
            t.Contains(@"\steamlibrary\", StringComparison.Ordinal))
            return "Games";

        foreach (var rule in Rules)
        {
            if (stem.Length > 0 && rule.ExactExes.Any(ex => string.Equals(stem, ex, StringComparison.Ordinal)))
                return rule.Cat;

            if (rule.Substrings.Any(k =>
                    ContainsTokenOrPhrase(n, k) ||
                    ContainsTokenOrPhrase(t, k) ||
                    ContainsTokenOrPhrase(pub, k)))
                return rule.Cat;
        }

        if (tags is not null)
        {
            foreach (var tag in tags)
            {
                if (tag.Equals("game", StringComparison.OrdinalIgnoreCase)) return "Games";
                if (tag.Equals("repo", StringComparison.OrdinalIgnoreCase)) return "Dev";
            }
        }

        if (string.Equals(kind, "repo", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "cli", StringComparison.OrdinalIgnoreCase))
            return "Dev";

        if (ContainsAnyToken(n, pub, "driver", "runtime", "redistributable", "firmware", "bios", "chipset", "uninstaller", "optimizer", "cleaner", "monitor", "benchmark", "updater", "system", "utility", "tweaker", "service", "daemon"))
            return "System";
        if (ContainsAnyToken(n, pub, "audio", "video", "studio", "music", "media", "player", "camera", "stream", "recorder", "photo", "image", "render", "shader", "podcast", "radio"))
            return "Content";
        if (ContainsAnyToken(n, pub, "browser", "vpn", "proxy", "remote", "cloud", "sync", "download", "torrent", "mail", "chat", "messenger", "server", "network", "ssh", "ftp"))
            return "Network";
        if (ContainsAnyToken(n, pub, "code", "dev", "sdk", "ide", "compiler", "debug", "terminal", "console", "script", "database", "sql", "git", "cli", "build"))
            return "Dev";
        if (ContainsAnyToken(n, pub, "notes", "office", "pdf", "doc", "calendar", "planner", "vault", "password", "translator", "dictionary", "reader", "book"))
            return "Productivity";
        if (ContainsAnyToken(n, pub, "mod", "mods", "trainer", "overlay", "anticheat", "controller", "gamepad", "vr"))
            return "Game tools";
        if (ContainsAnyToken(n, pub, "emulator", "emu"))
            return "Emulators";

        return "Apps";
    }

    private static bool ContainsAnyToken(string nameLower, string pubLower, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (ContainsTokenOrPhrase(nameLower, term) || ContainsTokenOrPhrase(pubLower, term))
                return true;
        }
        return false;
    }

    private static bool TryMatchPackRules(
        string nameLower,
        string targetLower,
        string argsLower,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules,
        out string cat,
        out string cls)
    {
        cat = "Apps";
        cls = "pack";
        if (packRules is null) return false;

        foreach (var (rule, vars) in packRules)
        {
            bool matchPath = string.IsNullOrEmpty(rule.PathContains) ||
                             targetLower.Contains(PackLoader.Expand(rule.PathContains, vars), StringComparison.OrdinalIgnoreCase);
            bool matchArgs = string.IsNullOrEmpty(rule.ArgsContains) ||
                             argsLower.Contains(PackLoader.Expand(rule.ArgsContains, vars), StringComparison.OrdinalIgnoreCase);
            bool matchName = string.IsNullOrEmpty(rule.NamePrefix) ||
                             nameLower.StartsWith(rule.NamePrefix, StringComparison.OrdinalIgnoreCase);
            if (matchPath && matchArgs && matchName)
            {
                cls = string.IsNullOrWhiteSpace(rule.Class) ? "pack" : rule.Class!;
                cat = string.IsNullOrWhiteSpace(rule.Cat) ? "Apps" : rule.Cat;
                return true;
            }
        }
        return false;
    }

    private static string ExtractExeStem(string exeLower)
    {
        if (string.IsNullOrWhiteSpace(exeLower) || exeLower.StartsWith("shell:", StringComparison.Ordinal))
            return "";
        try
        {
            return Path.GetFileNameWithoutExtension(exeLower.Trim('"'));
        }
        catch
        {
            return "";
        }
    }

    private static bool ContainsTokenOrPhrase(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
        if (needle.Length <= 4 && needle.All(char.IsLetterOrDigit))
            return Regex.IsMatch(haystack, $@"\b{Regex.Escape(needle)}\b", RegexOptions.CultureInvariant);
        return haystack.Contains(needle, StringComparison.Ordinal);
    }
}
