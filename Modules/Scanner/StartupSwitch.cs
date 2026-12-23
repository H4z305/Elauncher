using System;
using System.Collections.Generic;
using System.IO;
using EmilyLauncher.Core;
using Microsoft.Win32;

namespace EmilyLauncher.Modules.Scanner;

/// <summary>
/// The on/off switch Task Manager uses for startup apps: a small value under StartupApproved, whose first byte is even for
/// "on" and odd for "off". The startup entry itself is not touched, so it can always be switched back on.
/// </summary>
internal sealed record StartupSwitch(string Hive, string List, string Name, bool On)
{
    private const string Root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private static readonly HashSet<string> Lists = ["Run", "Run32", "StartupFolder"];

    /// <summary>"switch:HKCU:Run:on:Name", or null for an entry Windows has no switch for (RunOnce).</summary>
    public static string? IdFor(StartupEntryInfo e, bool on) =>
        ListOf(e) is { } list ? $"switch:{e.Hive}:{list}:{(on ? "on" : "off")}:{ValueName(e)}" : null;

    public static bool TryParse(string id, out StartupSwitch sw)
    {
        var p = id.Split(':', 5);
        bool ok = p.Length == 5 && p[0] == "switch" && p[1] is "HKCU" or "HKLM" && Lists.Contains(p[2]) && p[3] is "on" or "off" && p[4].Length > 0;
        sw = ok ? new StartupSwitch(p[1], p[2], p[4], p[3] == "on") : new StartupSwitch("", "", "", false);
        return ok;
    }

    public static bool IsOn(StartupEntryInfo e)
    {
        if (ListOf(e) is not { } list) return true;
        try
        {
            using var key = PcEdge.Hive(e.Hive).OpenSubKey($@"{Root}\{list}", writable: false);
            return key?.GetValue(ValueName(e)) is not byte[] { Length: > 0 } b || (b[0] & 1) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; }
    }

    public static (bool Ok, string Message) Apply(string id)
    {
        if (!TryParse(id, out var sw)) return (false, "Unsupported startup entry.");
        try
        {
            using var key = PcEdge.Hive(sw.Hive).CreateSubKey($@"{Root}\{sw.List}", writable: true);
            var value = new byte[12];
            value[0] = (byte)(sw.On ? 2 : 3);
            if (!sw.On) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(value, 4);   // when it was switched off
            key.SetValue(sw.Name, value, RegistryValueKind.Binary);
            return (true, sw.On ? "It starts with Windows again." : "It no longer starts with Windows. You can switch it back on here.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return (false, ex.Message); }
    }

    private static string? ListOf(StartupEntryInfo e) =>
        e.Id.StartsWith("file:", StringComparison.Ordinal) ? "StartupFolder"
        : e.Location.EndsWith(@"\RunOnce", StringComparison.OrdinalIgnoreCase) ? null
        : e.Location.Contains("WOW6432Node", StringComparison.OrdinalIgnoreCase) ? "Run32"
        : "Run";

    private static string ValueName(StartupEntryInfo e) =>
        e.Id.StartsWith("file:", StringComparison.Ordinal) ? Path.GetFileName(e.ValueNameOrFile) : e.ValueNameOrFile;
}
