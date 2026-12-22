using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace EmilyLauncher;

public sealed record GpuInfo(bool Available, string Name, int Util, int MemUsedMb, int MemTotalMb, int TempC, List<string> Hogs, bool Busy);

/// <summary>
/// Reads the NVIDIA card through nvidia-smi (no extra dependency) and works out who is hogging it.
/// The motivating case: a game holding the 4070 turned a ~15 s ComfyUI image into 395 s.
/// </summary>
internal static class Gpu
{
    private static string? _smi;
    private static string? Smi()
    {
        if (_smi is not null) return _smi.Length == 0 ? null : _smi;
        var cands = new[]
        {
            Catalog.OnPath("nvidia-smi"),
            @"C:\Windows\System32\nvidia-smi.exe",
            @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe",
        };
        _smi = cands.FirstOrDefault(c => c is not null && File.Exists(c)) ?? "";
        return _smi.Length == 0 ? null : _smi;
    }

    private static string Run(string args, int timeoutMs = 3000)
    {
        var smi = Smi();
        if (smi is null) return "";
        try
        {
            var psi = new ProcessStartInfo(smi, args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
            return o;
        }
        catch { return ""; }
    }

    // processes that touch the GPU all day but never mean "the card is busy"
    private static readonly string[] Quiet =
    {
        "explorer", "dwm", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "applicationframehost",
        "windowsterminal", "msedgewebview2", "powertoys", "wallpaper", "nvidia", "discord", "spotify", "claude", "chrome", "msedge",
        "steamwebhelper", "steam", "sharex", "localsend", "whisper", "crossdeviceresume", "shellhost", "cmdpal", "fdm", "ollama",
    };

    private static readonly string[] HeavyTools =
        { "blender", "resolve", "premiere", "afterfx", "handbrake", "upscayl", "video2x", "comfyui", "stablediffusion", "unrealeditor", "unity" };

    public static GpuInfo Read(IEnumerable<string>? gameExeNames = null)
    {
        var line = Run("--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits").Trim();
        if (line.Length == 0) return new GpuInfo(false, "", 0, 0, 0, 0, new List<string>(), false);
        var p = line.Split(',', StringSplitOptions.TrimEntries);
        int I(int i) => i < p.Length && int.TryParse(p[i], out var v) ? v : 0;
        int util = I(1), used = I(2), total = Math.Max(1, I(3)), temp = I(4);

        var games = new HashSet<string>(gameExeNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var hogs = new List<string>();
        foreach (var raw in Run("--query-compute-apps=process_name --format=csv,noheader").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var path = raw.Trim();
            if (path.Length == 0 || path.StartsWith("[")) continue;
            var name = Path.GetFileNameWithoutExtension(path);
            var low = name.ToLowerInvariant();
            bool quiet = Quiet.Any(low.Contains);
            bool known = games.Contains(name);
            bool inLibrary = path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase)
                             || path.Contains(@"\SteamLibrary\", StringComparison.OrdinalIgnoreCase);
            // a "hog" is a game, or a known heavy creative tool — never the shell, a browser, Spotify, Telegram…
            bool heavyTool = HeavyTools.Any(low.Contains);
            if (!known && (quiet || !(inLibrary || heavyTool))) continue;
            if (!hogs.Contains(name, StringComparer.OrdinalIgnoreCase)) hogs.Add(name);
        }

        bool busy = util >= 40 || used * 100 / total >= 75;
        return new GpuInfo(true, p.Length > 0 ? p[0] : "", util, used, total, temp, hogs.Take(3).ToList(), busy);
    }
}
