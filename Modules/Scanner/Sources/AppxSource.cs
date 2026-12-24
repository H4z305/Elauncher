using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace EmilyLauncher.Modules.Scanner.Sources;

internal sealed class AppxSource : IProgramSource
{
    public string Id => "appx";

    private static readonly HashSet<string> InternalPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.Search",
        "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.BioEnrollment",
        "Microsoft.LockApp",
        "Microsoft.AccountsControl",
        "Microsoft.CredDialogHost",
        "Microsoft.ECApp",
        "Microsoft.Windows.CloudExperienceHost",
        "Microsoft.Windows.ContentDeliveryManager",
        "Microsoft.Windows.ParentalControls",
        "Microsoft.Windows.PinningConfirmationDialog",
        "Microsoft.Windows.AssignedAccessLockApp",
        "Microsoft.XboxGameCallableUI",
        "Microsoft.AsyncTextService",
        "Microsoft.Windows.CallingShellApp",
        "Microsoft.Windows.XGpuEjectDialog",
        "Microsoft.Windows.PeopleExperienceHost",
        "Microsoft.Windows.SecHealthUI",
        "Windows.PrintDialog",
        "MicrosoftWindows.Client.CBS",
        "MicrosoftWindows.Client.Core",
    };

    public async Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return await Task.Run(async () =>
        {
            var list = new List<ProgramRecord>();
            try
            {
                var pm = new PackageManager();
                foreach (var pkg in pm.FindPackagesForUser(""))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (pkg.IsFramework || pkg.IsResourcePackage || pkg.IsStub) continue;
                        var pkgName = pkg.Id?.Name ?? "";
                        if (string.IsNullOrWhiteSpace(pkgName) || InternalPackages.Contains(pkgName)) continue;
                        if (pkgName.StartsWith("MicrosoftWindows.", StringComparison.OrdinalIgnoreCase)) continue;

                        var entries = await pkg.GetAppListEntriesAsync().AsTask(ct).ConfigureAwait(false);
                        if (entries is null || entries.Count == 0) continue;

                        var publisher = pkg.PublisherDisplayName ?? "";
                        var folder = pkg.InstalledPath ?? "";
                        bool xboxGame = folder.Length > 0 && System.IO.File.Exists(System.IO.Path.Combine(folder, "MicrosoftGame.config"));
                        foreach (var entry in entries)
                        {
                            var aumid = entry.AppUserModelId;
                            var name = entry.DisplayInfo?.DisplayName ?? "";
                            if (string.IsNullOrWhiteSpace(aumid) || string.IsNullOrWhiteSpace(name)) continue;

                            list.Add(new ProgramRecord(
                                Key: "",
                                Name: name.Trim(),
                                Publisher: publisher.Trim(),
                                Exe: $"shell:AppsFolder\\{aumid}",
                                Args: "",
                                Kind: xboxGame ? "game" : "store",
                                Sources: [Id],
                                WingetId: null,
                                Aumid: aumid,
                                SuggestedCat: "",
                                Tags: xboxGame ? ["store", "xbox"] : ["store"],
                                File: RealFile.InPackage(folder, aumid[(aumid.IndexOf('!') + 1)..])));
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return (IReadOnlyList<ProgramRecord>)list;
        }, ct).ConfigureAwait(false);
    }
}
