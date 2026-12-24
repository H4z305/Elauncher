using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EmilyLauncher.Core;
using Microsoft.Win32.SafeHandles;

namespace EmilyLauncher.Modules.Scanner;

/// <summary>
/// Finds the program file behind whatever starts it: shortcuts, App Paths, updater stubs, package manager shims, wrapper
/// scripts and Store apps. It only reads files; it never starts anything to learn about it.
/// </summary>
internal static partial class RealFile
{
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "pwsh", "wscript", "cscript", "java", "javaw", "python", "pythonw", "py", "pyw", "node", "mmc", "bash", "autohotkey", "autohotkey64",
    };

    private static readonly string[] ScriptTypes = { ".jar", ".py", ".pyw", ".js", ".mjs", ".cjs", ".vbs", ".ps1", ".bat", ".cmd", ".msc", ".ahk", ".exe" };

    /// <summary>The full path of the program file (or its folder, when only that is known), or "" when it cannot be found.</summary>
    public static string Of(string? path, string? args = "")
    {
        try { return Find(path ?? "", args ?? "", 0); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or COMException) { return ""; }
    }

    private static string Find(string path, string args, int depth)
    {
        var p = Catalog.Expand(path).Trim().Trim('"');
        args = Catalog.Expand(args).Trim();
        if (p.Length == 0 || depth > 5) return "";
        if (p.Contains("://", StringComparison.Ordinal)) return Games.FileOf(p);
        if (ProgramScanner.ExtractAumid(p, args) is { } aumid) return PcEdge.StoreApp(aumid);
        if (p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return "";

        if (!Path.IsPathRooted(p)) p = AppPath(p) ?? Catalog.OnPath(p, PcEdge.PathDirs()) ?? "";
        if (Directory.Exists(p)) return Path.GetFullPath(p);
        if (!File.Exists(p)) return "";
        p = Path.GetFullPath(p);

        if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
        {
            if (AppExecLink(p) is { } app) return File.Exists(app) ? app : "";
            if (File.ResolveLinkTarget(p, returnFinalTarget: true) is { Exists: true } target) return Find(target.FullName, args, depth + 1);
        }

        var dir = Path.GetDirectoryName(p)!;
        var stem = Path.GetFileNameWithoutExtension(p);
        switch (Path.GetExtension(p).ToLowerInvariant())
        {
            case ".lnk":
                var (leadsTo, with) = Catalog.ResolveShortcut(p);
                return Find(leadsTo, with, depth + 1);
            case ".url":
                return "";
            case ".cmd" or ".bat":
                return Behind(p) is { } inside && Find(inside, "", depth + 1) is { Length: > 0 } started ? started : p;
            case ".exe":
                if (Updated(dir, Path.GetFileName(p), args) is { } newest) return newest;
                if (Shim(p, dir, stem) is { } shimmed) return Find(shimmed, "", depth + 1);
                if (Interpreters.Contains(stem) && Script(args) is { } script) return Find(script, "", depth + 1) is { Length: > 0 } opened ? opened : script;
                break;
        }
        return p;
    }

    /// <summary>HKCU and HKLM "App Paths": how Windows itself finds "winword.exe".</summary>
    private static string? AppPath(string name)
    {
        if (name.IndexOfAny(['\\', '/']) >= 0) return null;
        if (!Path.HasExtension(name)) name += ".exe";
        foreach (var hive in new[] { "HKCU", "HKLM" })
        {
            using var key = PcEdge.Hive(hive).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name);
            var file = Catalog.Expand(key?.GetValue(null) as string ?? "").Trim().Trim('"');
            if (file.Length > 0 && File.Exists(file)) return file;
        }
        return null;
    }

    [GeneratedRegex("""--processStart(?:AndWait)?[\s=]+(?:"([^"]+)"|(\S+))""", RegexOptions.IgnoreCase)]
    private static partial Regex ProcessStartRegex();

    /// <summary>Squirrel and Velopack keep each version in "app-1.2.3" or "current", beside Update.exe and a stub of the same name.</summary>
    private static string? Updated(string dir, string file, string args)
    {
        var start = ProcessStartRegex().Match(args);
        bool updater = file.Equals("Update.exe", StringComparison.OrdinalIgnoreCase);
        if (updater && !start.Success) return null;
        if (!updater && !File.Exists(Path.Combine(dir, "Update.exe"))) return null;
        var wanted = updater ? Path.GetFileName(start.Groups[1].Success ? start.Groups[1].Value : start.Groups[2].Value) : file;
        var folders = Directory.EnumerateDirectories(dir, "app-*")
            .OrderByDescending(d => global::EmilyLauncher.Updater.TryParseVersion(Path.GetFileName(d)[4..], out var v) ? v : new Version())
            .Append(Path.Combine(dir, "current")).Append(dir);
        var hit = folders.Select(d => Path.Combine(d, wanted)).FirstOrDefault(File.Exists);
        return hit ?? (updater ? "" : null);
    }

    /// <summary>Scoop writes "name.shim" beside its shim. Chocolatey's shim holds the path of the program as text inside the file.</summary>
    private static string? Shim(string file, string dir, string stem)
    {
        var note = Path.Combine(dir, stem + ".shim");
        if (File.Exists(note))
        {
            var line = File.ReadLines(note).FirstOrDefault(l => l.TrimStart().StartsWith("path", StringComparison.OrdinalIgnoreCase) && l.Contains('='));
            if (line is not null) return line[(line.IndexOf('=') + 1)..].Trim().Trim('"');
        }
        var lib = Path.Combine(Path.GetDirectoryName(dir) ?? "", "lib");
        if (!Path.GetFileName(dir).Equals("bin", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(lib) || new FileInfo(file).Length > 1_000_000) return null;
        var bytes = File.ReadAllBytes(file);
        foreach (var start in new[] { 0, 1 })   // UTF-16 text may begin on an odd byte
            foreach (Match m in ShimTargetRegex().Matches(Encoding.Unicode.GetString(bytes, start, (bytes.Length - start) & ~1)))
            {
                var target = Path.GetFullPath(Path.Combine(dir, m.Value));
                if (File.Exists(target) && !target.Equals(file, StringComparison.OrdinalIgnoreCase)) return target;
            }
        return null;
    }

    [GeneratedRegex(@"(?:\.\.\\|[A-Za-z]:\\)[^""<>|\x00-\x1f*?]{3,240}?\.(?:exe|cmd|bat)", RegexOptions.IgnoreCase)]
    private static partial Regex ShimTargetRegex();

    [GeneratedRegex(@"""([^""]+?\.(?:exe|cmd|bat|js|mjs|cjs|py|jar|ps1))""|([^\s""&|()]+\.(?:exe|cmd|bat|js|mjs|cjs|py|jar|ps1))(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptPathRegex();

    /// <summary>What a wrapper script starts. The line that hands on its arguments (%*) says it best; interpreters are only the way there.</summary>
    private static string? Behind(string script)
    {
        if (new FileInfo(script).Length > 64 * 1024) return null;
        var dir = Path.GetDirectoryName(script)! + "\\";
        var found = new List<(string File, bool HandsOn)>();
        foreach (var raw in File.ReadLines(script))
        {
            var line = raw.TrimStart(' ', '\t', '@');
            if (line.StartsWith("::", StringComparison.Ordinal) || line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in ScriptPathRegex().Matches(line))
            {
                var t = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
                    .Replace("%~dp0", dir, StringComparison.OrdinalIgnoreCase).Replace("%dp0%", dir, StringComparison.OrdinalIgnoreCase);
                t = Catalog.Expand(t);
                if (t.Contains('%')) continue;
                var full = Path.IsPathRooted(t) ? Path.GetFullPath(t) : t.Contains('\\') ? Path.GetFullPath(Path.Combine(dir, t)) : "";
                if (full.Length > 0 && File.Exists(full) && !full.Equals(script, StringComparison.OrdinalIgnoreCase)) found.Add((full, line.Contains("%*", StringComparison.Ordinal)));
            }
        }
        bool Real((string File, bool) f) => !Interpreters.Contains(Path.GetFileNameWithoutExtension(f.File));
        return found.Where(f => f.HandsOn && Real(f)).Concat(found.Where(Real)).Concat(found).Select(f => f.File).FirstOrDefault();
    }

    /// <summary>The script or .jar an interpreter was asked to open.</summary>
    private static string? Script(string args)
    {
        foreach (Match m in Regex.Matches(args, "\"([^\"]+)\"|(\\S+)"))
        {
            var t = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (Path.IsPathRooted(t) && ScriptTypes.Contains(Path.GetExtension(t), StringComparer.OrdinalIgnoreCase) && File.Exists(t)) return Path.GetFullPath(t);
        }
        return null;
    }

    // ------------------------------------------------------------------ Store apps

    /// <summary>The program inside a Store app's folder, from its manifest; the folder itself if the manifest names none.</summary>
    public static string InPackage(string folder, string appId)
    {
        if (!Directory.Exists(folder)) return "";
        try
        {
            var apps = XDocument.Load(Path.Combine(folder, "AppxManifest.xml")).Descendants().Where(e => e.Name.LocalName == "Application").ToList();
            var app = apps.FirstOrDefault(e => (string?)e.Attribute("Id") == appId) ?? (apps.Count == 1 ? apps[0] : null);
            var exe = (string?)app?.Attribute("Executable");
            if (!string.IsNullOrEmpty(exe) && File.Exists(Path.Combine(folder, exe))) return Path.GetFullPath(Path.Combine(folder, exe));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
        return folder;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    /// <summary>The empty "wt.exe" files in WindowsApps are links that name the real program. Null for any other link.</summary>
    private static string? AppExecLink(string file)
    {
        using var h = CreateFile(file, 0, 7, IntPtr.Zero, 3, 0x02200000 /* open the link itself */, IntPtr.Zero);
        var data = new byte[16 * 1024];
        if (h.IsInvalid || !DeviceIoControl(h, 0x000900A8, IntPtr.Zero, 0, data, data.Length, out int n, IntPtr.Zero)) return null;
        if (n < 12 || BitConverter.ToUInt32(data, 0) != 0x8000001B) return null;
        var parts = Encoding.Unicode.GetString(data, 12, n - 12).Split('\0');   // package, app id, program, type
        return parts.Length > 2 ? parts[2] : "";
    }

    // ------------------------------------------------------------------ what a program file says about itself

    internal sealed record About(string Product, string Description, string Company)
    {
        public static readonly About Nothing = new("", "", "");
    }

    private static readonly ConcurrentDictionary<string, About> AboutCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> SignerCache = new(StringComparer.OrdinalIgnoreCase);

    public static About Read(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        ? AboutCache.GetOrAdd(file, static f =>
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(f);
                return new About(v.ProductName?.Trim() ?? "", v.FileDescription?.Trim() ?? "", v.CompanyName?.Trim() ?? "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return About.Nothing; }
        })
        : About.Nothing;

    /// <summary>The name in the file's signature, or "". Used for sorting only: it does not prove that the signature is valid.</summary>
    public static string Signer(string file) => SignerCache.GetOrAdd(file, static f =>
    {
        try
        {
#pragma warning disable SYSLIB0057 // the only managed way to read the certificate inside a signed program
            using var cert = X509Certificate.CreateFromSignedFile(f);
#pragma warning restore SYSLIB0057
            return cert.Subject;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return ""; }
    });

    /// <summary>True for a command line program, false for one with windows, null when the file does not say.</summary>
    public static bool? IsConsole(string file)
    {
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            using var r = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            if (r.BaseStream.Length < 0x100 || r.ReadUInt16() != 0x5A4D) return null;
            r.BaseStream.Position = 0x3C;
            r.BaseStream.Position = r.ReadInt32();
            if (r.ReadUInt32() != 0x4550) return null;
            r.BaseStream.Position += 20 + 68;
            return r.ReadUInt16() switch { 3 => true, 2 => false, _ => null };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
