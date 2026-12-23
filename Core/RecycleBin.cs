using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace EmilyLauncher.Core;

/// <summary>
/// Moves things to the Recycle Bin, and refuses when Windows would delete them for good instead: no bin on that drive,
/// the bin switched off, something too large or with too long a path for it. Windows never shows a window of its own here.
/// </summary>
internal static class RecycleBin
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, uint size);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern IShellItem SHCreateItemFromParsingName(string path, IntPtr context, [MarshalAs(UnmanagedType.LPStruct)] Guid iid);

    // FOF_ALLOWUNDO, FOFX_RECYCLEONDELETE, FOFX_EARLYFAILURE; and FOF_NO_UI, which is SILENT, NOCONFIRMATION, NOCONFIRMMKDIR and NOERRORUI
    internal const uint NoWindows = 0x0004 | 0x0010 | 0x0200 | 0x0400;
    internal const uint Flags = 0x0040 | 0x00080000 | 0x00100000 | NoWindows;

    /// <summary>Longer paths cannot be moved to the bin; Windows offers to delete them for good. The limit is 260.</summary>
    internal const int MaxPath = 247;

    public static (bool Ok, string Error) Move(string path)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd('\\');
            var drive = new DriveInfo(Path.GetPathRoot(full)!);
            var (size, longest) = Measure(full);
            var (off, maxMb) = Settings(drive);
            if (WhyNot(drive.DriveType, off, maxMb, size, longest) is { } why) return (false, why);

            // The shell wants a thread of this kind for file operations.
            (bool, string) result = (false, "");
            var shell = new Thread(() => result = Delete(full));
            shell.SetApartmentState(ApartmentState.STA);
            shell.Start();
            shell.Join();
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return (false, ex.Message); }
    }

    /// <summary>Null when the bin will keep it. <paramref name="size"/> is -1 when it could not be counted.</summary>
    internal static string? WhyNot(DriveType drive, bool binIsOff, long maxMb, long size, int longestPath = 0) =>
        drive != DriveType.Fixed || binIsOff ? "Left alone: this drive has no Recycle Bin, so it could not be brought back."
        : longestPath > MaxPath ? TooLong
        : size < 0 || size > maxMb * 1024 * 1024 ? "Left alone: it is too large for the Recycle Bin, so it could not be brought back."
        : null;

    private const string TooLong = "Left alone: it holds paths that are too long for the Recycle Bin, so it could not be brought back.";
    private const string NotKept = "Left alone: Windows would have deleted it for good instead of moving it to the Recycle Bin.";

    /// <summary>What the user set under "Recycle Bin properties" for this drive. Not set yet: less than Windows' own default.</summary>
    private static (bool Off, long MaxMb) Settings(DriveInfo drive)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var policy = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
            if (policy?.GetValue("NoRecycleFiles") is int and not 0) return (true, 0);
        }
        long usual = drive.TotalSize / 20 / (1024 * 1024);
        var volume = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(drive.Name, volume, 64)) return (false, usual);
        var id = volume.ToString();   // \\?\Volume{guid}\
        int open = id.IndexOf('{'), close = id.IndexOf('}');
        if (open < 0 || close < open) return (false, usual);
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + id[open..(close + 1)]);
        return (key?.GetValue("NukeOnDelete") is int and not 0, key?.GetValue("MaxCapacity") is int max ? max : usual);
    }

    private static (long Size, int LongestPath) Measure(string path)
    {
        if (File.Exists(path)) return (new FileInfo(path).Length, path.Length);
        var all = FolderContents.Of(path);
        return (all.Complete ? all.Bytes : -1, all.LongestPath);
    }

    private static (bool Ok, string Error) Delete(string path)
    {
        try
        {
            var op = (IFileOperation)new FileOperation();
            var sink = new KeepOrStop();
            op.SetOperationFlags(Flags);
            op.DeleteItem(SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID), sink);
            int hr = op.PerformOperations();
            if (sink.Stopped) return (false, NotKept);
            if (hr < 0 || op.GetAnyOperationsAborted()) return (false, $"Windows did not move it to the Recycle Bin (code 0x{hr:X8}).");
            return (true, sink.Kept ? "" : "Removed, but Windows does not show it in the Recycle Bin.");
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException) { return (false, ex.Message); }
    }

    /// <summary>Windows asks this before each item. Without this mark it would delete the item for good, so the answer is to stop.</summary>
    internal static bool WillBeKept(uint flags) => (flags & 0x80) != 0;   // TSF_DELETE_RECYCLE_IF_POSSIBLE

    private const int S_OK = 0, E_ABORT = unchecked((int)0x80004004);

    private sealed class KeepOrStop : IFileOperationProgressSink
    {
        public bool Stopped, Kept;
        public int PreDeleteItem(uint flags, IShellItem item) { if (WillBeKept(flags)) return S_OK; Stopped = true; return E_ABORT; }
        public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? inBin) { Kept |= result >= 0 && inBin is not null; return S_OK; }
        public int StartOperations() => S_OK;
        public int FinishOperations(int result) => S_OK;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => S_OK;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) => S_OK;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => S_OK;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => S_OK;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => S_OK;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => S_OK;
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => S_OK;
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) => S_OK;
        public int UpdateProgress(uint total, uint done) => S_OK;
        public int ResetTimer() => S_OK;
        public int PauseTimer() => S_OK;
        public int ResumeTimer() => S_OK;
    }

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] private class FileOperation;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IShellItem;

    // The order of the methods is that of shobjidl_core.h. Those that are not used only hold their place.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(); void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage(); void SetProgressDialog(); void SetProperties(); void SetOwnerWindow(); void ApplyPropertiesToItem(); void ApplyPropertiesToItems();
        void RenameItem(); void RenameItems(); void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
        void DeleteItem(IShellItem item, IFileOperationProgressSink sink);
        void DeleteItems(); void NewItem();
        [PreserveSig] int PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? inBin);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
