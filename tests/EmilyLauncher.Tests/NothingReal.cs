using System;
using System.Runtime.CompilerServices;
using EmilyLauncher.Core;

namespace EmilyLauncher.Tests;

/// <summary>
/// Runs before any test. Whatever a test forgets to replace stops here instead of reaching the real PC:
/// no administrator start, no uninstaller, no Recycle Bin, no scheduled task, no shutdown started or cancelled.
/// </summary>
internal static class NothingReal
{
    [ModuleInitializer]
    internal static void Block()
    {
        PcEdge.StartElevated = p => throw new InvalidOperationException("A test tried to start as administrator: " + p.FileName);
        PcEdge.Uninstaller = (t, _, _) => throw new InvalidOperationException("A test tried to run a real uninstaller: " + t.DisplayName);
        PcEdge.Recycle = p => throw new InvalidOperationException("A test tried to use the real Recycle Bin: " + p);
        PcEdge.RemoveTask = (n, _) => throw new InvalidOperationException("A test tried to remove a real scheduled task: " + n);
        PcEdge.OpenWeb = url => throw new InvalidOperationException("A test tried to open " + url);
        PcEdge.AbortShutdown = () => throw new InvalidOperationException("A test tried to cancel a real shutdown.");
        PcEdge.ShutdownTool = a => throw new InvalidOperationException("A test tried to run shutdown.exe " + a);
    }
}
