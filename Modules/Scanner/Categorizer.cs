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
        "steam.exe", "epicgameslauncher", "ealauncher", "launcherpatcher", "rockstar",
        "overwolf", "polarsteam", "nucleus", "beammp-launcher", "alterware",
        "vortex", "wemod", "cheat engine", "thunderstore", "plutonium",
    };

    private static readonly CatRule[] Rules =
    {
        new("Local AI",
            ["opencode", "ollama", "comfy", "lm studio", "claude", "harbor", "codex", "gemini", "copilot", "aider", "jan.ai", "gpt4all", "koboldcpp"],
            ["claude", "codex", "gemini", "agy", "orca", "copilot", "opencode", "aider", "ollama"]),
        new("Content",
            ["davinci", "obs studio", "obs-studio", "gimp", "audacity", "youtube", "video2x", "handbrake", "myinstants", "premiere", "photoshop", "illustrator", "lightroom", "after effects", "capcut", "figma", "blender", "spotify", "vlc", "ibo player", "sharex", "upscayl", "kdenlive", "ffmpeg", "yt-dlp", "foobar2000", "musicbee", "krita", "inkscape"],
            ["ffmpeg", "yt-dlp", "obs", "obs64", "obs32", "gimp-3", "spotify", "vlc"]),
        new("System",
            ["process hacker", "system informer", "wiztree", "crystal", "revo", "hwmonitor", "hwinfo", "afterburner", "atlas", "3utools", "peace", "equalizer", "resanance", "rhi", "ddu", "msi", "powertoys", "everything", "7-zip", "winrar", "nanazip", "rufus", "cpu-z", "gpu-z", "topgrade", "krokiet", "komorebi", "whkd", "bulk rename", "treesize", "windirstat", "autohotkey", "ear trumpet", "eartrumpet"],
            ["topgrade", "krokiet", "dust", "dua", "ouch", "komorebi", "whkd", "7z", "7zfm", "es", "scoop", "choco", "winget", "winrar", "rufus"]),
        new("Network",
            ["anydesk", "radmin", "vpn", "parsec", "sunshine", "moonlight", "teamviewer", "localsend", "tailscale", "wireguard", "kinlink", "mullvad", "protonvpn", "rustdesk", "discord", "telegram", "slack", "zoom", "microsoft teams", "whatsapp", "signal", "qbittorrent", "filezilla", "winscp"],
            ["kl", "kinlink", "tailscale", "discord", "telegram", "slack"]),
        new("Dev",
            ["vscode", "visual studio", "notepad", "renotepad", "sublime", "docker", "putty", "ib gateway", "alacritty", "wezterm", "zed", "yazi", "neovim", "helix", "lazygit", "starship", "jetbrains", "intellij", "pycharm", "rider", "rustrover", "webstorm", "goland", "clion", "datagrip", "dbeaver", "postman", "insomnia", "gitkraken", "sourcetree", "windows terminal", "powershell", "android studio"],
            ["code", "cursor", "git", "gh", "node", "npm", "pnpm", "bun", "deno", "python", "uv", "pip", "rustc", "cargo", "rustup", "go", "dotnet", "alacritty", "wezterm", "zed", "yazi", "renotepad", "arke", "argus", "nvim", "hx", "rg", "fd", "fzf", "bat", "eza", "zoxide", "delta", "jq", "yq", "starship", "lazygit", "cmake", "ninja", "curl", "wt", "pwsh"]),
        new("Productivity",
            ["obsidian", "notion", "bitwarden", "1password", "keepass", "libreoffice", "microsoft office", "winword", "excel", "powerpnt", "outlook", "acrobat", "foxit", "sumatrapdf", "onenote", "todoist", "ticktick", "anki", "thunderbird", "zotero", "calibre"],
            ["obsidian", "bitwarden", "winword", "excel", "powerpnt", "outlook"]),
        new("Emulators",
            ["bluestacks", "mumu", "nox", "ldplayer", "retroarch", "dolphin", "pcsx2", "rpcs3", "ryujinx", "ppsspp", "cemu"],
            []),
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
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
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

        return "Apps";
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
