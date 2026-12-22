using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EmilyLauncher.Core;

public sealed record KeymapConflict(string CanonicalChord, IReadOnlyList<string> Actions);

internal static class KeymapHelper
{
    public static readonly IReadOnlyDictionary<string, string> DefaultInAppKeymap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["app:add"] = "Ctrl+KeyN",
            ["app:settings"] = "Ctrl+Comma",
            ["app:toggleView"] = "Ctrl+KeyG",
            ["app:toggleCompact"] = "Ctrl+KeyM",
            ["app:focusSearch"] = "Ctrl+KeyL",
            ["app:tidy"] = "Ctrl+KeyT",
        };

    public static string NormalizeChord(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        bool ctrl = false, alt = false, shift = false, win = false;
        string key = "";

        foreach (var part in raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    ctrl = true;
                    break;
                case "alt":
                    alt = true;
                    break;
                case "shift":
                    shift = true;
                    break;
                case "win":
                case "meta":
                case "super":
                    win = true;
                    break;
                default:
                    key = NormalizeKeyToken(part);
                    break;
            }
        }

        if (string.IsNullOrEmpty(key)) return "";
        var mods = new List<string>(4);
        if (ctrl) mods.Add("Ctrl");
        if (alt) mods.Add("Alt");
        if (shift) mods.Add("Shift");
        if (win) mods.Add("Win");
        mods.Add(key);
        return string.Join("+", mods);
    }

    public static string NormalizeKeyToken(string token)
    {
        var k = (token ?? "").Trim();
        if (k.Length == 0) return "";
        if (k.Length == 1 && char.IsLetter(k[0])) return "Key" + char.ToUpperInvariant(k[0]);
        if (k.Length == 1 && char.IsDigit(k[0])) return "Digit" + k[0];
        if (k.StartsWith("Key", StringComparison.OrdinalIgnoreCase) && k.Length == 4 && char.IsLetter(k[3]))
            return "Key" + char.ToUpperInvariant(k[3]);
        if (k.StartsWith("Digit", StringComparison.OrdinalIgnoreCase) && k.Length == 6 && char.IsDigit(k[5]))
            return "Digit" + k[5];
        if (Regex.IsMatch(k, @"^[Ff]([1-9]|1\d|2[0-4])$"))
            return "F" + k[1..];

        return k.ToLowerInvariant() switch
        {
            "space" or " " => "Space",
            "enter" or "return" => "Enter",
            "tab" => "Tab",
            "esc" or "escape" => "Escape",
            "backspace" => "Backspace",
            "backquote" or "`" => "Backquote",
            "minus" or "-" => "Minus",
            "equal" or "=" => "Equal",
            "bracketleft" or "[" => "BracketLeft",
            "bracketright" or "]" => "BracketRight",
            "semicolon" or ";" => "Semicolon",
            "quote" or "'" => "Quote",
            "comma" or "," => "Comma",
            "period" or "." => "Period",
            "slash" or "/" => "Slash",
            "backslash" or "\\" => "Backslash",
            "arrowleft" or "left" => "ArrowLeft",
            "arrowup" or "up" => "ArrowUp",
            "arrowright" or "right" => "ArrowRight",
            "arrowdown" or "down" => "ArrowDown",
            "insert" => "Insert",
            "delete" => "Delete",
            "home" => "Home",
            "end" => "End",
            "pageup" => "PageUp",
            "pagedown" => "PageDown",
            _ => k,
        };
    }

    public static bool TryParseHotkey(string? s, out uint mods, out uint vk)
    {
        mods = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        foreach (var raw in s.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    mods |= Native.MOD_CONTROL;
                    continue;
                case "alt":
                    mods |= Native.MOD_ALT;
                    continue;
                case "shift":
                    mods |= Native.MOD_SHIFT;
                    continue;
                case "win":
                case "meta":
                case "super":
                    mods |= Native.MOD_WIN;
                    continue;
            }
            vk = KeyToVk(raw);
        }
        return mods != 0 && vk != 0;
    }

    public static uint KeyToVk(string k)
    {
        if (k.StartsWith("Key", StringComparison.OrdinalIgnoreCase) && k.Length == 4) return char.ToUpperInvariant(k[3]);
        if (k.StartsWith("Digit", StringComparison.OrdinalIgnoreCase) && k.Length == 6) return k[5];
        if (k.Length == 1 && char.IsLetterOrDigit(k[0])) return char.ToUpperInvariant(k[0]);
        if (k.Length is 2 or 3 && (k[0] is 'F' or 'f') && int.TryParse(k.AsSpan(1), out var f) && f is >= 1 and <= 24)
            return (uint)(0x70 + f - 1);

        return k.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "enter" or "return" => 0x0D,
            "tab" => 0x09,
            "escape" or "esc" => 0x1B,
            "backspace" => 0x08,
            "backquote" or "`" => 0xC0,
            "minus" or "-" => 0xBD,
            "equal" or "=" => 0xBB,
            "bracketleft" or "[" => 0xDB,
            "bracketright" or "]" => 0xDD,
            "semicolon" or ";" => 0xBA,
            "quote" or "'" => 0xDE,
            "comma" or "," => 0xBC,
            "period" or "." => 0xBE,
            "slash" or "/" => 0xBF,
            "backslash" or "\\" => 0xDC,
            "arrowleft" or "left" => 0x25,
            "arrowup" or "up" => 0x26,
            "arrowright" or "right" => 0x27,
            "arrowdown" or "down" => 0x28,
            "insert" => 0x2D,
            "delete" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" => 0x21,
            "pagedown" => 0x22,
            _ => 0u,
        };
    }

    public static Dictionary<string, string> EffectiveBindings(Settings settings)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(settings.Hotkey))
            map["global:summon"] = settings.Hotkey;
        if (!string.IsNullOrWhiteSpace(settings.CaptureHotkey))
            map["global:capture"] = settings.CaptureHotkey;

        foreach (var kv in DefaultInAppKeymap)
            map[kv.Key] = kv.Value;

        if (settings.Keymap is not null)
        {
            foreach (var kv in settings.Keymap)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                if (string.IsNullOrWhiteSpace(kv.Value)) map.Remove(kv.Key);
                else map[kv.Key] = kv.Value;
            }
        }

        // Keep global:summon and global:capture authoritative from Settings if Keymap didn't override or synced
        if (settings.Keymap is not null)
        {
            if (settings.Keymap.TryGetValue("global:summon", out var gs) && !string.IsNullOrWhiteSpace(gs))
                map["global:summon"] = gs;
            if (settings.Keymap.TryGetValue("global:capture", out var gc) && !string.IsNullOrWhiteSpace(gc))
                map["global:capture"] = gc;
        }

        var validLayoutKeys = new HashSet<string>(
            (settings.Layouts ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Id)).Select(l => "layout:" + l.Id),
            StringComparer.OrdinalIgnoreCase);

        foreach (var k in map.Keys.Where(k => k.StartsWith("layout:", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (!validLayoutKeys.Contains(k)) map.Remove(k);
        }

        return map;
    }

    public static List<KeymapConflict> DetectConflicts(Settings settings) =>
        DetectConflicts(EffectiveBindings(settings));

    public static List<KeymapConflict> DetectConflicts(IDictionary<string, string> bindings)
    {
        var byChord = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in bindings)
        {
            var norm = NormalizeChord(kv.Value);
            if (string.IsNullOrEmpty(norm)) continue;
            if (!byChord.TryGetValue(norm, out var list))
            {
                list = new List<string>();
                byChord[norm] = list;
            }
            list.Add(kv.Key);
        }

        return byChord
            .Where(kv => kv.Value.Count > 1)
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new KeymapConflict(kv.Key, kv.Value.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();
    }
}
