using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SF = System.Environment.SpecialFolder;

namespace EmilyLauncher.Tests;

/// <summary>
/// A pretend PC in a temp folder: its own folders, a private registry hive that is not part of the real registry,
/// and a recorder where the Recycle Bin would be. Nothing outside the temp folder is read for matching or changed.
/// </summary>
internal sealed class FakePc : IDisposable
{
    private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public readonly string Root = Path.Combine(Path.GetTempPath(), "el-fakepc-" + Guid.NewGuid().ToString("N")[..8]);
    public readonly List<string> Recycled = new();
    public readonly List<string> RemovedTasks = new();
    public readonly List<string> Exported = new();
    public readonly List<string> Path_ = new();
    public bool RecycleReallyRemoves = true;

    private readonly RegistryKey _hive, _hkcu, _hklm;
    private readonly Action _restore;
    private readonly ProgramScanner _scanner = new();
    public readonly Config Config = new();

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKey(string file, out SafeRegistryHandle key, int access, int options, int reserved);

    public FakePc()
    {
        foreach (var f in new[] { Windows, System32, ProgramFiles, ProgramFilesX86, ProgramData, Roaming, Local, Desktop, Downloads, StartMenu, CommonStartMenu })
            Directory.CreateDirectory(f);
        int rc = RegLoadAppKey(Path.Combine(Root, "hive.dat"), out var handle, 0xF003F, 1, 0);
        if (rc != 0) throw new InvalidOperationException("private hive: " + rc);
        _hive = RegistryKey.FromHandle(handle);
        _hkcu = _hive.CreateSubKey("HKCU");
        _hklm = _hive.CreateSubKey("HKLM");

        var (folder, hive, recycle, admin, path, export, uninstall, task, appx) =
            (PcEdge.Folder, PcEdge.Hive, PcEdge.Recycle, PcEdge.IsAdmin, PcEdge.PathDirs, PcEdge.ExportKey, PcEdge.Uninstaller, PcEdge.RemoveTask, PcEdge.AppxInstalled);
        var data = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
        _restore = () =>
        {
            (PcEdge.Folder, PcEdge.Hive, PcEdge.Recycle, PcEdge.IsAdmin, PcEdge.PathDirs, PcEdge.ExportKey, PcEdge.Uninstaller, PcEdge.RemoveTask, PcEdge.AppxInstalled) =
                (folder, hive, recycle, admin, path, export, uninstall, task, appx);
            Environment.SetEnvironmentVariable("ELAUNCHER_DATA", data);
        };

        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", Path.Combine(Root, "data"));
        PcEdge.Folder = Folder;
        PcEdge.Hive = n => n.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? _hklm : _hkcu;
        PcEdge.IsAdmin = () => false;
        PcEdge.AppxInstalled = _ => true;
        PcEdge.PathDirs = () => Path_;
        PcEdge.Recycle = p =>
        {
            Recycled.Add(p);
            if (RecycleReallyRemoves) { if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p); }
            return (true, "");
        };
        PcEdge.ExportKey = (key, file) => { Exported.Add(key); File.WriteAllText(file, "Windows Registry Editor Version 5.00\n[" + key + "]\n"); return true; };
        PcEdge.Uninstaller = (_, _, _) => Task.FromResult((false, -1, true, "no uninstaller in this test"));
        PcEdge.RemoveTask = (name, file) => { RemovedTasks.Add(name); File.WriteAllText(file, "<Task/>"); return (true, ""); };
        _scanner.StartAsync(new ModuleContext(() => Config, () => { }, (_, _) => { }, (_, _) => { }), default).GetAwaiter().GetResult();
    }

    public string Profile => Path.Combine(Root, "Users", "me");
    public string Windows => Path.Combine(Root, "Windows");
    public string System32 => Path.Combine(Windows, "System32");
    public string ProgramFiles => Path.Combine(Root, "Program Files");
    public string ProgramFilesX86 => Path.Combine(Root, "Program Files (x86)");
    public string ProgramData => Path.Combine(Root, "ProgramData");
    public string Roaming => Path.Combine(Profile, "AppData", "Roaming");
    public string Local => Path.Combine(Profile, "AppData", "Local");
    public string Desktop => Path.Combine(Profile, "Desktop");
    public string Downloads => Path.Combine(Profile, "Downloads");
    public string StartMenu => Path.Combine(Roaming, @"Microsoft\Windows\Start Menu\Programs");
    public string CommonStartMenu => Path.Combine(ProgramData, @"Microsoft\Windows\Start Menu\Programs");

    private string Folder(SF f) => f switch
    {
        SF.Windows => Windows,
        SF.System => System32,
        SF.SystemX86 => Path.Combine(Windows, "SysWOW64"),
        SF.ProgramFiles => ProgramFiles,
        SF.ProgramFilesX86 => ProgramFilesX86,
        SF.CommonProgramFiles => Path.Combine(ProgramFiles, "Common Files"),
        SF.CommonProgramFilesX86 => Path.Combine(ProgramFilesX86, "Common Files"),
        SF.CommonApplicationData => ProgramData,
        SF.ApplicationData => Roaming,
        SF.LocalApplicationData => Local,
        SF.UserProfile => Profile,
        SF.DesktopDirectory or SF.Desktop => Desktop,
        SF.CommonDesktopDirectory => Path.Combine(Root, @"Users\Public\Desktop"),
        SF.MyDocuments => Path.Combine(Profile, "Documents"),
        SF.MyPictures => Path.Combine(Profile, "Pictures"),
        SF.MyMusic => Path.Combine(Profile, "Music"),
        SF.MyVideos => Path.Combine(Profile, "Videos"),
        SF.StartMenu => Path.GetDirectoryName(StartMenu)!,
        SF.Programs => StartMenu,
        SF.Startup => Path.Combine(StartMenu, "Startup"),
        SF.CommonStartMenu => Path.GetDirectoryName(CommonStartMenu)!,
        SF.CommonPrograms => CommonStartMenu,
        SF.CommonStartup => Path.Combine(CommonStartMenu, "Startup"),
        _ => throw new NotSupportedException("The fake PC has no folder " + f),
    };

    public string File_(params string[] parts)
    {
        var p = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x");
        return p;
    }

    public RegistryKey Hive(string hive) => hive == "HKLM" ? _hklm : _hkcu;

    /// <summary>An uninstall entry, as an installer writes it.</summary>
    public string Install(string key, string name, string location = "", string publisher = "", string icon = "", string uninstall = "", string hive = "HKCU")
    {
        using var k = Hive(hive).CreateSubKey($@"{UninstallRoot}\{key}");
        k.SetValue("DisplayName", name);
        k.SetValue("InstallLocation", location);
        k.SetValue("Publisher", publisher);
        k.SetValue("DisplayIcon", icon);
        k.SetValue("UninstallString", uninstall.Length > 0 ? uninstall : "\"" + Path.Combine(location, "uninstall.exe") + "\"");
        return $@"regkey:{hive}:{UninstallRoot}\{key}";
    }

    public void Uninstalled(string key, string folder = "", string hive = "HKCU")
    {
        Hive(hive).DeleteSubKeyTree($@"{UninstallRoot}\{key}", false);
        if (folder.Length > 0 && Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    public bool KeyExists(string hive, string path) { using var k = Hive(hive).OpenSubKey(path); return k is not null; }

    public void Shortcut(string lnk, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic s = shell.CreateShortcut(lnk);
        s.TargetPath = target;
        s.Save();
    }

    // ---- the messages the page sends

    public Reply Send(string verb, object args)
    {
        var json = JsonSerializer.SerializeToElement(args, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var res = _scanner.HandleAsync(verb, json, CancellationToken.None).GetAwaiter().GetResult();
        return new Reply(JsonSerializer.SerializeToElement(res, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    public Reply Inspect(string name, string exe, string publisher = "", string kind = "app") =>
        Send("uninstallInspect", new { name, exe, publisher, kind });

    /// <summary>What the page sends for "Yes, this is the right program".</summary>
    public Reply Confirm(Reply r) => Send("uninstallConfirm", new { session = r.Session });

    public Reply Run(Reply r, string name, string exe) =>
        Send("uninstallRun", new { session = r.Session, name, exe });

    /// <summary>Carries both the 2.1.0 form (whole items) and the 2.1.1 form (session and ids).</summary>
    public Reply Clean(Reply r, string name, string exe, IEnumerable<Item> items) =>
        Send("uninstallClean", new { session = r.Session, ids = items.Select(i => i.Id), appName = name, exe, items = items.Select(i => new { id = i.Id, kind = i.Kind, label = "", path = i.Path }) });

    public void Dispose()
    {
        _restore();
        _hkcu.Dispose(); _hklm.Dispose(); _hive.Dispose();
        for (int i = 0; i < 10; i++)
        {
            try { Directory.Delete(Root, true); return; }
            catch (DirectoryNotFoundException) { return; }
            catch { GC.Collect(); GC.WaitForPendingFinalizers(); Thread.Sleep(50); }
        }
    }

    internal sealed record Item(string Id, string Kind, string Path, bool Ticked);

    internal sealed class Reply(JsonElement json)
    {
        public readonly JsonElement Json = json;
        public string Text(string name) => Json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        public bool Flag(string name) => Json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        public string Session => Text("session");
        public string TargetName => Json.GetProperty("target").GetProperty("displayName").GetString()!;
        public string TargetFolder => Json.GetProperty("target").GetProperty("installLocation").GetString()!;
        public string TargetUninstall => Json.GetProperty("target").GetProperty("uninstallCommand").GetString()!;
        public List<Item> Items => Json.GetProperty("residues").EnumerateArray().Select(e => new Item(
            e.GetProperty("id").GetString()!, e.GetProperty("kind").GetString()!, e.GetProperty("path").GetString()!, e.GetProperty("checkedByDefault").GetBoolean())).ToList();
        public IEnumerable<Item> Ticked => Items.Where(i => i.Ticked);
        public Item? At(string path) => Items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        public List<string> LeftAlone => Json.TryGetProperty("leftAlone", out var l)
            ? l.EnumerateArray().Select(e => e.GetProperty("path").GetString()!).ToList() : new();
    }
}
