using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed class WindowsUpdateSource : IUpdateSource
{
    public string Id => "windows-update";
    public string DisplayName => "Windows Update";
    public bool DefaultEnabled => true;
    public bool Detected => OperatingSystem.IsWindows();

    public Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<UpdateItem>>(() =>
        {
            var list = new List<UpdateItem>();
            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType is null) return list;
                dynamic session = Activator.CreateInstance(sessionType)!;
                dynamic searcher = session.CreateUpdateSearcher();
                // Online search can be disabled/blocked if wuauserv is stopped+disabled; catch gracefully.
                dynamic res = searcher.Search("IsInstalled=0 and IsHidden=0");
                dynamic updates = res.Updates;
                int count = (int)updates.Count;

                for (int i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    dynamic u = updates.Item(i);
                    string title = u.Title ?? "Windows Update";
                    string updateId = u.Identity?.UpdateID ?? $"wu-{i}";

                    string kbId = updateId;
                    try
                    {
                        dynamic kbs = u.KBArticleIDs;
                        if ((int)kbs.Count > 0)
                            kbId = "KB" + kbs.Item(0);
                    }
                    catch { }

                    var flags = new List<string>();
                    try
                    {
                        int rb = (int)(u.InstallationBehavior?.RebootBehavior ?? 0);
                        if (rb != 0) flags.Add("reboot-likely");
                    }
                    catch { }

                    string url = "";
                    try
                    {
                        dynamic urls = u.MoreInfoUrls;
                        if ((int)urls.Count > 0) url = urls.Item(0) ?? "";
                    }
                    catch { }

                    list.Add(new UpdateItem(
                        Source: "windows-update",
                        Id: kbId,
                        Name: title,
                        Current: "pending",
                        Available: kbId,
                        Scope: "machine",
                        NeedsAdmin: true,
                        Flags: flags.ToArray(),
                        NotesUrl: url));
                }
            }
            catch
            {
                // WUA COM throws COMException (0x80240032 / 0x80070422) when wuauserv is disabled.
            }
            return list;
        }, ct);

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (items.Count == 0) yield break;
        if (broker is null)
        {
            yield return new UpdateEvent("error", Id, "", "Windows Update install requires the elevation broker.");
            yield break;
        }

        var kbs = items.Select(i => i.Id).Where(Elevated.IsValidId).ToList();
        var cmd = new List<string> { "wu-apply" };
        if (kbs.Count > 0)
        {
            cmd.Add("--kb");
            cmd.Add(string.Join(",", kbs));
        }

        foreach (var it in items)
            yield return new UpdateEvent("itemStart", Id, it.Id, "Preparing Windows Update...", Percent: 5, Stage: "downloading");

        var ch = System.Threading.Channels.Channel.CreateUnbounded<UpdateEvent>();
        bool wuReboot = false;
        ElevationResult? elevRes = null;

        var task = Task.Run(async () =>
        {
            try
            {
                elevRes = await broker.RunAsync(cmd, line =>
                {
                    if (line.Contains("RebootRequired=True", StringComparison.OrdinalIgnoreCase))
                        wuReboot = true;

                    ch.Writer.TryWrite(new UpdateEvent("log", Id, "", line));

                    int? pct = null;
                    string? stage = null;
                    if (line.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase)) { pct = 35; stage = "downloading"; }
                    else if (line.StartsWith("Installing", StringComparison.OrdinalIgnoreCase)) { pct = 70; stage = "installing"; }
                    else if (line.StartsWith("Install completed", StringComparison.OrdinalIgnoreCase)) { pct = 100; stage = wuReboot ? "reboot" : "done"; }

                    if (stage is not null)
                    {
                        foreach (var it in items)
                            ch.Writer.TryWrite(new UpdateEvent("itemProgress", Id, it.Id, line, Percent: pct, Stage: stage));
                    }
                }, ct).ConfigureAwait(false);
            }
            finally
            {
                ch.Writer.TryComplete();
            }
        }, ct);

        await foreach (var ev in ch.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            yield return ev;

        await task.ConfigureAwait(false);
        var res = elevRes ?? new ElevationResult(false, false, 1, "Windows Update failed.", "");
        foreach (var it in items)
            yield return new UpdateEvent("itemDone", Id, it.Id, res.Message, Ok: res.Ok, RebootRequired: wuReboot, Percent: res.Ok ? 100 : null, Stage: res.Ok ? (wuReboot ? "reboot" : "done") : "failed");
    }
}
