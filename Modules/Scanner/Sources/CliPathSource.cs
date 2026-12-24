using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Scanner.Sources;

/// <summary>
/// Scans PATH directories dynamically for known dev, CLI, AI, and Rust tools.
/// Never executes any discovered binary.
/// </summary>
internal sealed class CliPathSource : IProgramSource
{
    public string Id => "cli";

    private static readonly Dictionary<string, (string DisplayName, string[] Tags)> KnownTools =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Rust / modern CLI & desktop tools
            ["topgrade"] = ("Topgrade", ["rust", "cli", "updater"]),
            ["krokiet"] = ("Krokiet", ["rust", "gui", "system"]),
            ["dust"] = ("dust", ["rust", "cli", "disk"]),
            ["yazi"] = ("Yazi", ["rust", "cli", "files"]),
            ["alacritty"] = ("Alacritty", ["rust", "terminal"]),
            ["wezterm"] = ("WezTerm", ["rust", "terminal"]),
            ["zed"] = ("Zed", ["rust", "editor"]),
            ["komorebi"] = ("komorebi", ["rust", "wm"]),
            ["whkd"] = ("whkd", ["rust", "hotkey"]),
            ["renotepad"] = ("RENotepad", ["rust", "editor"]),
            ["arke"] = ("arke", ["rust", "cli"]),
            ["argus"] = ("argus", ["rust", "cli"]),
            ["ouch"] = ("ouch", ["rust", "cli", "archive"]),
            ["dua"] = ("dua", ["rust", "cli", "disk"]),

            // AI CLIs & local AI
            ["claude"] = ("Claude Code", ["ai", "cli"]),
            ["codex"] = ("Codex CLI", ["ai", "cli"]),
            ["gemini"] = ("Gemini CLI", ["ai", "cli"]),
            ["agy"] = ("Antigravity CLI", ["ai", "cli"]),
            ["orca"] = ("Orca CLI", ["ai", "cli"]),
            ["copilot"] = ("GitHub Copilot CLI", ["ai", "cli"]),
            ["opencode"] = ("OpenCode", ["ai", "cli"]),
            ["aider"] = ("Aider", ["ai", "cli"]),
            ["ollama"] = ("Ollama", ["ai", "local"]),

            // Core dev & shell tools
            ["git"] = ("Git", ["dev", "cli"]),
            ["gh"] = ("GitHub CLI", ["dev", "cli"]),
            ["node"] = ("Node.js", ["dev", "runtime"]),
            ["npm"] = ("npm", ["dev", "pkg"]),
            ["pnpm"] = ("pnpm", ["dev", "pkg"]),
            ["bun"] = ("Bun", ["dev", "runtime"]),
            ["deno"] = ("Deno", ["dev", "runtime"]),
            ["python"] = ("Python", ["dev", "runtime"]),
            ["uv"] = ("uv", ["rust", "dev", "pkg"]),
            ["rustc"] = ("rustc", ["rust", "dev"]),
            ["cargo"] = ("Cargo", ["rust", "dev"]),
            ["rustup"] = ("rustup", ["rust", "dev"]),
            ["go"] = ("Go", ["dev", "runtime"]),
            ["dotnet"] = (".NET SDK", ["dev", "runtime"]),
            ["code"] = ("VS Code", ["dev", "editor"]),
            ["cursor"] = ("Cursor", ["dev", "editor"]),
            ["nvim"] = ("Neovim", ["dev", "editor"]),
            ["hx"] = ("Helix", ["rust", "editor"]),
            ["wt"] = ("Windows Terminal", ["terminal"]),
            ["pwsh"] = ("PowerShell 7", ["shell"]),
            ["rg"] = ("ripgrep", ["rust", "cli"]),
            ["fd"] = ("fd", ["rust", "cli"]),
            ["fzf"] = ("fzf", ["cli"]),
            ["bat"] = ("bat", ["rust", "cli"]),
            ["eza"] = ("eza", ["rust", "cli"]),
            ["zoxide"] = ("zoxide", ["rust", "cli"]),
            ["delta"] = ("delta", ["rust", "cli"]),
            ["jq"] = ("jq", ["cli"]),
            ["yq"] = ("yq", ["cli"]),
            ["starship"] = ("Starship", ["rust", "shell"]),
            ["lazygit"] = ("lazygit", ["dev", "cli"]),
            ["ffmpeg"] = ("FFmpeg", ["media", "cli"]),
            ["yt-dlp"] = ("yt-dlp", ["media", "cli"]),
            ["7z"] = ("7-Zip CLI", ["archive", "cli"]),
            ["docker"] = ("Docker", ["dev", "container"]),
            ["kubectl"] = ("kubectl", ["dev", "cloud"]),
            ["cmake"] = ("CMake", ["dev", "build"]),
            ["ninja"] = ("Ninja", ["dev", "build"]),
            ["scoop"] = ("Scoop", ["pkg"]),
            ["choco"] = ("Chocolatey", ["pkg"]),
            ["kl"] = ("Kinlink CLI", ["network", "cli"]),
        };

    private static readonly string[] ValidExts = { ".exe", ".cmd", ".bat" };

    public Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<ProgramRecord>>(() =>
        {
            var dirs = Catalog.GetEffectivePathDirs();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<ProgramRecord>();

            foreach (var rawDir in dirs)
            {
                ct.ThrowIfCancellationRequested();
                var dir = rawDir.Trim('"');
                if (string.IsNullOrWhiteSpace(dir)) continue;

                string fullDir;
                try { fullDir = Path.GetFullPath(dir); }
                catch { continue; }

                if (!seenDirs.Add(fullDir) || !Directory.Exists(fullDir)) continue;

                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(fullDir); }
                catch { continue; }

                foreach (var file in files)
                {
                    var ext = Path.GetExtension(file);
                    if (!Array.Exists(ValidExts, x => x.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var stem = Path.GetFileNameWithoutExtension(file);
                    if (!KnownTools.TryGetValue(stem, out var meta)) continue;
                    if (!seenTools.Add(stem)) continue;

                    // Some of them open a window of their own ("code", "alacritty"): those are apps.
                    var real = RealFile.Of(file);
                    list.Add(new ProgramRecord(
                        Key: "",
                        Name: meta.DisplayName,
                        Publisher: "",
                        Exe: file,
                        Args: "",
                        Kind: RealFile.IsConsole(real) == false ? "app" : "cli",
                        Sources: [Id],
                        WingetId: null,
                        Aumid: null,
                        SuggestedCat: "",
                        Tags: meta.Tags,
                        File: real));
                }
            }

            return list;
        }, ct);
    }
}
