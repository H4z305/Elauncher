using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Modules.Scanner;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace EmilyLauncher.Core;

/// <summary>
/// The few places where Clean Uninstall touches the real PC. Tests put a private registry hive, a temp folder
/// tree and a recorder here, so the matching and deleting rules can be tested without touching anything real.
/// </summary>
internal static class PcEdge
{
    public static Func<Environment.SpecialFolder, string> Folder = Environment.GetFolderPath;
    public static Func<string, RegistryKey> Hive = name =>
        name.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? Registry.LocalMachine : Registry.CurrentUser;
    public static Func<string, (bool Ok, string Error)> Recycle = RecycleBin.Move;
    /// <summary>How many files are counted before a folder size becomes "more than".</summary>
    public static int SizeCountLimit = 4000;
    public static Func<bool> IsAdmin = Elevated.IsAdministrator;
    public static Func<IReadOnlyList<string>> PathDirs = () => Catalog.GetEffectivePathDirs();
    public static Func<string, string, bool> ExportKey = RunRegExport;
    public static Func<UninstallTargetInfo, bool, CancellationToken, Task<(bool Ok, int ExitCode, bool HasUninstallCommand, string Message)>>
        Uninstaller = CleanUninstaller.RunOfficialUninstallerAsync;

    public static Func<ProcessStartInfo, Process?> StartElevated = Process.Start;
    /// <summary>Cancels a pending shutdown of Windows; true if there was one.</summary>
    public static Func<bool> AbortShutdown = RestartGuard.AbortNow;
    /// <summary>Starts Windows' own shutdown.exe.</summary>
    public static Func<string, Process?> ShutdownTool = args => Process.Start(new ProcessStartInfo(Elevated.HelperTool("shutdown")!, args)
        { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false });
    public static Func<string, bool> AppxInstalled = IsAppxInstalled;
    public static Func<string, string, (bool Ok, string Error)> RemoveTask = RemoveScheduledTask;

    private static bool RunRegExport(string fullKey, string file)
    {
        var psi = new ProcessStartInfo(Elevated.HelperTool("reg")!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "export", fullKey, file, "/y" }) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        if (proc is null) return false;
        if (proc.WaitForExit(30000)) return proc.ExitCode == 0;
        proc.Kill();   // our own reg.exe; a half-written export is no backup
        return false;
    }

    private static bool IsAppxInstalled(string fullName)
    {
        try { return new PackageManager().FindPackageForUser("", fullName) is not null; }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException) { return true; }   // unsure counts as "still there"
    }

    /// <summary>Exports a task and then removes it the way Windows wants it, so that no registration is left behind.</summary>
    private static (bool Ok, string Error) RemoveScheduledTask(string name, string backupFile)
    {
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        scheduler.Connect();
        int cut = name.LastIndexOf('\\');
        dynamic folder = scheduler.GetFolder(cut > 0 ? name[..cut] : "\\");
        dynamic task = folder.GetTask(name[(cut + 1)..]);
        File.WriteAllText(backupFile, (string)task.Xml, Encoding.Unicode);
        if (new FileInfo(backupFile).Length == 0) return (false, "The backup could not be written, so nothing was removed.");
        folder.DeleteTask(name[(cut + 1)..], 0);
        return (true, "");
    }
}
