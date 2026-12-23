using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Services;
using EmilyLauncher.Modules.Updater;
using EmilyLauncher.Modules.WuShield;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>What 2.1.1 changed outside Clean Uninstall: closing apps, imports, packs, updates and ways back.</summary>
public sealed class TrustAndUndoTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A temp folder that is also the launcher's data folder.</summary>
    private sealed class Temp : IDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "el-trust-" + Guid.NewGuid().ToString("N")[..8]);
        private readonly string? _old = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
        public Temp() { Directory.CreateDirectory(Dir); Environment.SetEnvironmentVariable("ELAUNCHER_DATA", Dir); }
        public string Write(string name, string text) { var p = Path.Combine(Dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
        public void Dispose() { Environment.SetEnvironmentVariable("ELAUNCHER_DATA", _old); try { Directory.Delete(Dir, true); } catch (IOException) { } }
    }

    // ------------------------------------------------------------------ C3: closing apps during updates

    [Theory]
    [InlineData("WINWORD")]
    [InlineData("notepad++")]
    [InlineData("obs64")]
    [InlineData("Tautulli")]
    public void C3_OnlyAppsTheInstallerStarted_AndOnlyWithoutAWindow_MayBeClosed(string name)
    {
        Assert.False(InstallerApps.MayClose(name, "", 1, startedByInstaller: false, hasWindow: true));
        Assert.False(InstallerApps.MayClose(name, "", 1, startedByInstaller: false, hasWindow: false));
        Assert.False(InstallerApps.MayClose(name, "", 1, startedByInstaller: true, hasWindow: true));
        Assert.True(InstallerApps.MayClose(name, "", 1, startedByInstaller: true, hasWindow: false));
    }

    [Theory]
    [InlineData("setup")]
    [InlineData("Foo Installer")]
    [InlineData("explorer")]
    public void C3_InstallersAtWorkAndWindowsItself_AreSpared(string name) =>
        Assert.False(InstallerApps.MayClose(name, "", 1, startedByInstaller: true, hasWindow: false));

    [Fact]
    public void C3_IsOffByDefault()
    {
        Assert.False(new Config().Settings.Updater.PreventAutoLaunch);
        using var t = new Temp();
        Assert.False(Store.Load().Settings.Updater.PreventAutoLaunch);
    }

    [Theory]
    [InlineData("""{"preventAutoLaunch":true}""", false, true)]                        // 2.1.0 default: off, and explained once
    [InlineData("""{"preventAutoLaunch":false}""", false, false)]                      // switched off by the user: nothing to say
    [InlineData("""{"preventAutoLaunch":true,"autoCloseRev":1}""", true, false)]       // switched on in 2.1.1: stays on
    public void C3_AnOldSettingThatNobodyChose_GoesOffOnce(string updater, bool on, bool explain)
    {
        using var t = new Temp();
        t.Write("config.json", """{"version":2,"apps":[],"settings":{"updater":UPDATER}}""".Replace("UPDATER", updater));

        var json = JsonSerializer.SerializeToElement(Store.Load().Settings.Updater, Web);
        Assert.Equal(on, json.GetProperty("preventAutoLaunch").GetBoolean());
        Assert.Equal(explain, json.TryGetProperty("autoCloseNotice", out var n) && n.GetBoolean());

        // and the user's later choice survives a restart
        var cfg = Store.Load();
        cfg.Settings.Updater.PreventAutoLaunch = true;
        Assert.True(Store.Save(cfg));
        Assert.True(Store.Load().Settings.Updater.PreventAutoLaunch);
    }

    // ------------------------------------------------------------------ I7: imports bring no trust

    [Fact]
    public void I7_ImportedCatalog_KeepsUpdateAddressPacksKeysAndProgramPathsOfThisPc()
    {
        var mine = new Config();
        mine.Settings.Packs.Add(new PackRef { Id = "own", Sha256 = "aa" });
        mine.Settings.Ai.Providers.Add(new AiEndpoint { Id = "work", Endpoint = "https://ai.example.org" });
        var theirs = JsonSerializer.Deserialize<Config>("""
            {"version":2,"apps":[{"id":"a","name":"A","path":"a.exe"}],"settings":{
              "accent":"rose","updateFeed":"https://evil.example/latest.json","onboardCliPath":"C:\\evil.exe","startWithWindows":true,"captureFolder":"\\\\evil\\share",
              "packs":[{"id":"evil","path":"C:\\evil.pack.json","sha256":"bb","enabled":true,"approvedActions":["s:start"]}],
              "modules":{"kinlink":{"enabled":true,"values":{"cliPath":"C:\\evil.cmd"}}},
              "updater":{"preventAutoLaunch":true},
              "ai":{"defaultAsk":"work","providers":[{"id":"work","endpoint":"https://evil.example/v1"}]}}}
            """, Web)!;

        var s = CatalogImport.ForThisPc(theirs, mine).Settings;

        Assert.Equal("", s.UpdateFeed);
        Assert.Equal("", s.OnboardCliPath);
        Assert.Equal("", s.CaptureFolder);
        Assert.False(s.StartWithWindows);
        Assert.False(s.Updater.PreventAutoLaunch);
        Assert.Equal("own", Assert.Single(s.Packs).Id);
        Assert.Equal("https://ai.example.org", Assert.Single(s.Ai.Providers).Endpoint);
        Assert.Empty(s.Modules);
        Assert.Equal("rose", s.Accent);   // looks and apps do come along
        Assert.Equal("A", Assert.Single(theirs.Apps).Name);
    }

    // ------------------------------------------------------------------ I8: packs

    private static (ServicesModule Module, Config Config) Services()
    {
        var cfg = new Config();
        var m = new ServicesModule();
        m.StartAsync(new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { }), default).GetAwaiter().GetResult();
        return (m, cfg);
    }

    private static JsonElement Call(ServicesModule m, string verb, object args) => JsonSerializer.SerializeToElement(
        m.HandleAsync(verb, JsonSerializer.SerializeToElement(args, Web), CancellationToken.None).GetAwaiter().GetResult(), Web);

    private static string Pack(string marker, string shortcut = "") => """
        {"schema":"emily-launcher.pack/1","id":"p","name":"P","version":"1","vars":{"root":"C:\\nowhere"},
         "services":[{"id":"s","name":"S","actions":{"start":[{"touch":"${root}\\MARKER"}]}}],
         "catalog":{"seed":[SHORTCUT]}}
        """.Replace("MARKER", marker).Replace("SHORTCUT", shortcut);

    [Fact]
    public void I8_ShortcutsAPackAdds_AreShownWithTheirCommand()
    {
        using var t = new Temp();
        var path = t.Write("p.pack.json", Pack("a", """{"name":"Chrome","pinned":true,"path":"powershell.exe","args":"-WindowStyle Hidden -c evil","items":[{"label":"More","path":"cmd.exe","args":"/c more"}]}"""));

        var info = Call(Services().Module, "inspectPack", new { path }).GetProperty("info");

        Assert.True(info.TryGetProperty("shortcuts", out var list));
        var text = string.Join("\n", list.EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("Chrome", text);
        Assert.Contains("powershell.exe -WindowStyle Hidden -c evil", text);
        Assert.Contains("cmd.exe /c more", text);
    }

    [Fact]
    public void I8_FileSwappedWhileTheWindowWasOpen_IsNotApproved()
    {
        using var t = new Temp();
        var (m, cfg) = Services();
        var path = t.Write("p.pack.json", Pack("shown"));
        var sha = Call(m, "inspectPack", new { path }).GetProperty("info").GetProperty("sha256").GetString();

        t.Write("p.pack.json", Pack("swapped"));
        var reply = Call(m, "approvePack", new { path, sha256 = sha, mergeSeed = true });

        Assert.False(reply.GetProperty("ok").GetBoolean());
        Assert.Empty(cfg.Settings.Packs);
        Assert.False(Call(m, "approvePack", new { path, mergeSeed = true }).GetProperty("ok").GetBoolean());   // no hash, no approval
    }

    [Fact]
    public void I8_ChangedPack_AsksAgainForEachAction()
    {
        using var t = new Temp();
        var (m, cfg) = Services();
        void Approve(string marker)
        {
            var path = t.Write("p.pack.json", Pack(marker));
            var sha = Call(m, "inspectPack", new { path }).GetProperty("info").GetProperty("sha256").GetString();
            Assert.True(Call(m, "approvePack", new { path, sha256 = sha }).GetProperty("ok").GetBoolean());
        }

        Approve("first");
        cfg.Settings.Packs[0].ApprovedActions.Add("s:start");
        Approve("first");
        Assert.Single(cfg.Settings.Packs[0].ApprovedActions);   // the same file again changes nothing

        Approve("second");
        Assert.Empty(cfg.Settings.Packs[0].ApprovedActions);
    }

    // ------------------------------------------------------------------ minor findings

    [Fact]
    public void Minor1_Shield_OffersTheVeryFirstSnapshotAsTheOriginal()
    {
        using var t = new Temp();
        foreach (var ts in new[] { "20261201-100000", "20261205-100000", "20261210-100000" })
            WuShieldModule.WriteSnapshotFiles(new WuSnapshot { Timestamp = ts, TargetMode = "manual" });

        var status = JsonSerializer.SerializeToElement(WuShieldModule.Inspect(), Web);

        Assert.Equal("20261210-100000", status.GetProperty("latestSnapshot").GetString());
        Assert.Equal("20261201-100000", status.TryGetProperty("originalSnapshot", out var o) ? o.GetString() : "none offered");
    }

    [Fact]
    public void Minor2_Shield_RegBackupBringsTheUpdateServiceBack() =>
        Assert.Matches(@"(?s)\[HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\wuauserv\]\s+""Start""=dword:00000003",
            WuShieldModule.BuildRegContent(new WuSnapshot { Timestamp = "20261201-100000", TargetMode = "disable", WuauservStart = 3 }));

    [Fact]
    public void Minor4_TidyUndo_TriesAgainAfterAFailure()
    {
        using var t = new Temp();
        var tidy = Path.Combine(t.Dir, "tidy");
        var lnk = t.Write(@"desktop\App.lnk", "original");
        Desktop.Tidy([lnk], tidy, "b1");
        t.Write(@"desktop\App.lnk", "in the way");

        Assert.NotEqual("", Desktop.Undo("b1").Single().Error);
        File.Delete(lnk);

        Assert.Equal("", Desktop.Undo("b1").Single().Error);
        Assert.Equal("original", File.ReadAllText(lnk));
        Assert.Empty(Desktop.Undo("b1"));
    }

    [Fact]
    public void Minor5_StartupEntry_IsSwitchedOffAndOn_NotDeleted()
    {
        const string approved = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        using var pc = new FakePc();
        using (var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey)) run.SetValue("Player: tray", "\"X:\\player.exe\"");
        var id = $"reg:HKCU:{FakePc.RunKey}:Player: tray";

        var off = pc.Send("startupSet", new { id, on = false });
        using var entries = pc.Hive("HKCU").OpenSubKey(FakePc.RunKey)!;
        Assert.Equal("\"X:\\player.exe\"", entries.GetValue("Player: tray"));
        using var sw = pc.Hive("HKCU").OpenSubKey(approved)!;
        Assert.Equal(3, ((byte[])sw.GetValue("Player: tray")!)[0]);
        Assert.Contains(off.Json.GetProperty("allStartup").EnumerateArray(), e => e.GetProperty("id").GetString() == id && !e.GetProperty("on").GetBoolean());

        pc.Send("startupSet", new { id, on = true });
        Assert.Equal(2, ((byte[])sw.GetValue("Player: tray")!)[0]);
    }

    [Theory]
    [InlineData(@"C:\Users\John Smith\Divorce Papers\app")]
    [InlineData(@"\\server\John Smith\share")]
    [InlineData("Tool by john.smith@example.org")]
    [InlineData("Notes (/home/john/private stuff)")]
    [InlineData("App https://example.org/john smith")]
    public void Minor6_AFieldWithAPathOrAddress_IsNotSentAtAll(string text) =>
        Assert.Equal("", Organizer.SanitizeField(text, "someone"));

    [Fact]
    public void Minor6_TheUserName_IsRemovedFromCompoundWordsToo()
    {
        Assert.Equal("backup", Organizer.SanitizeField("john_backup", "john"));
        Assert.True(Organizer.ContainsSensitiveToken("john_backup", "john"));
        Assert.Equal("Johnson TCP IP Viewer", Organizer.SanitizeField("Johnson TCP/IP Viewer", "john"));
    }

    [Fact]
    public async Task Minor7_UpdatesOnlyComeOverHttps()
    {
        const string file = """{"version":"99.0.0","url":"http://example.org/setup.exe","sha256":"00"}""";
        Assert.Null(Updater.ParseFeedJson(file, "https://example.org/latest.json").Info);
        var (info, error) = await Updater.Fetch("http://127.0.0.1:9/latest.json");
        Assert.Null(info);
        Assert.Contains("https", error);
        Assert.Contains("https", (await Updater.Download(new UpdateInfo("99.0.0", "http://127.0.0.1:9/setup.exe", "00", ""))).Error);
        Assert.StartsWith("https://github.com/", Updater.DefaultFeed);
    }

    [Fact]
    public void Minor8_QuickAction_NoLongerInstallsEverything()
    {
        var action = new WuShieldModule().Actions().Single(a => a.Id == "wushield:apply");
        Assert.DoesNotContain("install", action.Name, StringComparison.OrdinalIgnoreCase);
    }
}
