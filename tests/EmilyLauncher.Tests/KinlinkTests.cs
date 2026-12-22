using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Kinlink;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class KinlinkTests : IDisposable
{
    private const string Full = """
        {"v":1,"sharing":true,"availability":"busy","back":"14:30",
         "friendsOnline":[{"alias":"beta"},{"alias":"gamma"}],"friendsTotal":3,
         "pending":{"count":4,"items":[{"kind":"approval","screen":"decisions"},{"kind":"message","screen":"majlis"}]},
         "projects":{"active":2,"batonMine":1},"update":"0.7.1"}
        """;
    private const string Basic = """{"v":1,"sharing":false,"availability":"available","pending":{"count":2}}""";
    private const string Status = """{"id":"device-id","port":47221,"relay":"https://relay.example","connections":3,"availability":"away","back":""}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "el-kinlink-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _kl;
    private readonly List<string> _calls = [];
    private readonly List<ProcessStartInfo> _launched = [];
    private readonly TestClock _clock = new();
    private Func<string, (int, string, string)> _reply = _ => (0, Full, "");

    public KinlinkTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "pipe"), "token");
        _kl = Path.Combine(_dir, "kl.exe");
        File.WriteAllText(_kl, "v1");
        File.WriteAllText(Path.Combine(_dir, "kinlink.exe"), "");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private KinlinkModule Module(string? kl = "") => new(
        homeOverride: () => _dir,
        klOverride: _ => kl == "" ? _kl : kl,
        commandRunner: (_, args, _, _) =>
        {
            Assert.Equal(["--home", _dir], args[..2]);
            lock (_calls) _calls.Add(string.Join(' ', args[2..]));
            return Task.FromResult(_reply(args[2]));
        },
        launch: _launched.Add,
        clock: _clock);

    private static (int, string, string) OldKinlink(string command) => command switch
    {
        "status" => (0, Status, ""),
        "preview" => (0, """{"count":2}""", ""),
        _ => (1, "", "Error: window only"),
    };

    private static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);

    // ── parser ──

    [Fact]
    public void Parse_Full_ReadsEveryField()
    {
        var t = KinlinkTile.Parse(Full)!;
        Assert.True(t.Sharing);
        Assert.Equal(("busy", "14:30", "0.7.1"), (t.Availability, t.Back, t.Update));
        Assert.Equal(["beta", "gamma"], t.FriendsOnline);
        Assert.Equal((3, 4, 2, 1), (t.FriendsTotal, t.PendingCount, t.ProjectsActive, t.BatonMine));
        Assert.Equal([new("approval", "decisions"), new("message", "majlis")], t.PendingItems);
    }

    [Fact]
    public void Parse_SharingOff_KeepsOnlyStatusAndCount_EvenIfNamesLeak()
    {
        var t = KinlinkTile.Parse(Full.Replace("\"sharing\":true", "\"sharing\":false"))!;
        Assert.False(t.Sharing);
        Assert.Equal(("busy", 4), (t.Availability, t.PendingCount));
        Assert.Empty(t.FriendsOnline);
        Assert.Empty(t.PendingItems);
        Assert.Equal((0, 0, 0, ""), (t.FriendsTotal, t.ProjectsActive, t.BatonMine, t.Update));
    }

    [Fact]
    public void Parse_IgnoresUnknownFields()
    {
        var t = KinlinkTile.Parse(Basic.Replace("{\"v\":1", "{\"extra\":{\"a\":[1]},\"v\":1"));
        Assert.Equal(2, t!.PendingCount);
    }

    [Theory]
    [InlineData("""{"v":2,"sharing":true}""")]
    [InlineData("""{"v":"1","sharing":true}""")]
    [InlineData("""{"sharing":true}""")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("")]
    public void Parse_WrongVersionOrGarbage_IsRefused(string raw) => Assert.Null(KinlinkTile.Parse(raw));

    [Fact]
    public void Parse_Oversize_IsRefused() =>
        Assert.Null(KinlinkTile.Parse(Basic + new string(' ', KinlinkTile.MaxChars)));

    [Fact]
    public void Parse_HostileValues_AreBounded()
    {
        var many = string.Join(',', Enumerable.Repeat("""{"alias":"x"}""", 50));
        var items = string.Join(',', Enumerable.Repeat("""{"kind":"<b>","screen":"--dev-owner"}""", 50));
        var t = KinlinkTile.Parse(
            $$$"""
            {"v":1,"sharing":true,"availability":"<script>","back":"soon","update":"1.0 & calc",
             "friendsOnline":[7,{"alias":5},{"alias":"a\u202eb\u0000"},{"alias":"\ud800"},{{{many}}}],"friendsTotal":-4,
             "pending":{"count":1e99,"items":[{{{items}}}]},"projects":{"active":"3","batonMine":99999999}}
            """)!;
        Assert.Equal(("unknown", "", ""), (t.Availability, t.Back, t.Update));
        Assert.Equal(8, t.FriendsOnline.Count);
        Assert.Equal("ab", t.FriendsOnline[0]);
        Assert.Equal(8, t.FriendsTotal);
        Assert.Equal(5, t.PendingItems.Count);
        Assert.All(t.PendingItems, i => Assert.Equal(new KinlinkPendingItem("other", ""), i));
        Assert.Equal((5, 0, 9999), (t.PendingCount, t.ProjectsActive, t.BatonMine));
    }

    // ── polling ──

    [Fact]
    public async Task Poll_Full_UsesOneCommand()
    {
        var snap = await Module().PollAsync(null);
        Assert.Equal(("full", true, 4), (snap.State, snap.SupportsV2, snap.HeldCount));
        Assert.Equal(["tile"], _calls);
    }

    [Fact]
    public async Task Poll_SharingOff_IsBasicWithSupport()
    {
        _reply = _ => (0, Basic, "");
        var snap = await Module().PollAsync(null);
        Assert.Equal(("basic", true, 2, "available"), (snap.State, snap.SupportsV2, snap.HeldCount, snap.Availability));
    }

    [Fact]
    public async Task Poll_NotInstalled_RunsNothing()
    {
        var snap = await Module(kl: null).PollAsync(null);
        Assert.Equal("absent", snap.State);
        Assert.False(snap.Available);
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Poll_NoProfileYet_IsClosedAndRunsNothing()
    {
        File.Delete(Path.Combine(_dir, "pipe"));
        Assert.Equal("closed", (await Module().PollAsync(null)).State);
        Assert.Empty(_calls);
    }

    [Theory]
    [InlineData("Error: The system cannot find the file specified. (os error 2)", "closed", "")]
    [InlineData("Error: All pipe instances are busy. (os error 231)", "error", "failed")]
    [InlineData("Timed out waiting for Kinlink.", "error", "timeout")]
    public async Task Poll_TellsClosedFromBroken(string stderr, string state, string error)
    {
        _reply = _ => (1, "", stderr);
        var snap = await Module().PollAsync(null);
        Assert.Equal((state, error), (snap.State, snap.Error));
        Assert.Equal(["tile"], _calls);
    }

    [Theory]
    [InlineData(1, "", "Error: window only")]
    [InlineData(1, "", "Error: invalid command")]
    [InlineData(0, """{"v":2}""", "")]
    [InlineData(0, "garbage", "")]
    public async Task Poll_WithoutTileV1_FallsBackAndStopsAsking(int code, string stdout, string stderr)
    {
        _reply = c => c == "tile" ? (code, stdout, stderr) : OldKinlink(c);
        var mod = Module();
        var snap = await mod.PollAsync(null);
        Assert.Equal(("basic", false, 3, 2, "away"), (snap.State, snap.SupportsV2, snap.Connections, snap.HeldCount, snap.Availability));
        Assert.DoesNotContain("device-id", JsonSerializer.Serialize(snap));

        await mod.PollAsync(null);
        Assert.Equal(["tile", "status", "preview", "status", "preview"], _calls);
    }

    [Fact]
    public async Task Tile_IsDetectedAgain_AfterAnUpdateReplacesKl()
    {
        _reply = OldKinlink;
        var mod = Module();
        Assert.False((await mod.PollAsync(null)).SupportsV2);

        File.WriteAllText(_kl, "a newer build");
        _reply = _ => (0, Full, "");
        Assert.True((await mod.PollAsync(null)).SupportsV2);
    }

    [Fact]
    public async Task Tile_IsDetectedAgain_AfterKinlinkWasSeenClosed()
    {
        _reply = OldKinlink;
        var mod = Module();
        await mod.PollAsync(null);
        _reply = _ => (1, "", "Error: gone (os error 2)");
        Assert.Equal("closed", (await mod.PollAsync(null)).State);
        _reply = _ => (0, Full, "");
        Assert.Equal("full", (await mod.PollAsync(null)).State);
    }

    [Fact]
    public async Task Tile_IsDetectedAgain_AfterAnUnseenRestart()
    {
        _reply = OldKinlink;
        var mod = Module();
        await mod.PollAsync(null);
        _reply = c => c == "tile" ? (0, Full, "") : OldKinlink(c);
        Assert.Equal("basic", (await mod.PollAsync(null)).State);
        _clock.Now += KinlinkModule.RedetectAfter;
        Assert.Equal("full", (await mod.PollAsync(null)).State);
    }

    [Fact]
    public async Task Poll_CallersShareOneRun()
    {
        var gate = new TaskCompletionSource<(int, string, string)>();
        int runs = 0;
        var mod = new KinlinkModule(() => _dir, _ => _kl, (_, _, _, _) => { Interlocked.Increment(ref runs); return gate.Task; });
        var first = mod.PollAsync(null);
        var second = mod.PollAsync(null);
        gate.SetResult((0, Full, ""));
        Assert.Same(await first, await second);
        Assert.Equal(1, runs);
    }

    // ── opening the window ──

    [Fact]
    public async Task Open_PassesEachAllowedScreen_AfterTileAnswered()
    {
        var mod = Module();
        await mod.PollAsync(null);
        foreach (var screen in KinlinkTile.Screens)
        {
            await mod.HandleAsync("open", Args(new { screen }), default);
            Assert.Equal(["--open", screen], _launched[^1].ArgumentList);
            Assert.Equal(Path.Combine(_dir, "kinlink.exe"), _launched[^1].FileName);
            Assert.False(_launched[^1].UseShellExecute);
        }
        Assert.Equal(12, _launched.Count);
    }

    [Theory]
    [InlineData("approvals")]
    [InlineData("Decisions")]
    [InlineData("circle --dev-owner")]
    [InlineData("--home")]
    [InlineData("")]
    public async Task Open_UnknownScreen_OpensHome(string screen)
    {
        var mod = Module();
        await mod.PollAsync(null);
        await mod.HandleAsync("open", Args(new { screen }), default);
        Assert.Equal(["--open", "home"], Assert.Single(_launched).ArgumentList);
    }

    [Fact]
    public async Task Open_NeverPassesOpen_BeforeTileAnswered()
    {
        _reply = OldKinlink;
        var mod = Module();
        await mod.HandleAsync("open", Args(new { screen = "circle" }), default);
        await mod.PollAsync(null);
        await mod.HandleAsync("open", Args(new { screen = "circle" }), default);
        Assert.Equal(2, _launched.Count);
        Assert.All(_launched, p => Assert.Empty(p.ArgumentList));
    }

    [Fact]
    public async Task CircleSearch_IsGone()
    {
        var res = JsonSerializer.Serialize(await Module().HandleAsync("circleSearch", Args(new { q = "x" }), default));
        Assert.Contains("Unknown kinlink verb", res);
        Assert.Empty(_calls);
    }

    // ── paths ──

    [Fact]
    public void Home_FollowsTheWindowsRule_AndIsEvaluatedEveryTime()
    {
        var root = Path.Combine(_dir, "Kinlink");
        Assert.Equal(Path.Combine(root, "desktop-profile"), Paths.KinlinkHomeIn(root));
        Directory.CreateDirectory(root);
        Assert.Equal(Path.Combine(root, "desktop-profile"), Paths.KinlinkHomeIn(root));
        File.WriteAllText(Path.Combine(root, "identity.key"), "");
        Assert.Equal(root, Paths.KinlinkHomeIn(root));
    }

    [Fact]
    public void Overrides_Win()
    {
        var cfg = new Config();
        var mod = new KinlinkModule();
        Assert.Equal(Paths.KinlinkHome, mod.ResolveHome(cfg));

        cfg.Settings.Modules["kinlink"] = new ModuleSettings { Values = { ["home"] = @"D:\My Kinlink", ["cliPath"] = _kl } };
        Assert.Equal(@"D:\My Kinlink", mod.ResolveHome(cfg));
        Assert.Equal(_kl, mod.ResolveKlExe(cfg));
        Assert.Equal(Path.Combine(_dir, "kinlink.exe"), mod.ResolveGuiExe(cfg));

        var engine = new OnboardClient(() => cfg.Settings, toolsDir: _dir).Detect();
        Assert.Equal((_kl, true), (engine.ExecutablePath, engine.RequiresOnboardSubcommand));
    }

    [Fact]
    public async Task OldAutomaticOff_IsTurnedOnOnce_ThenTheUsersChoiceStays()
    {
        var cfg = new Config();
        cfg.Settings.Modules["kinlink"] = new ModuleSettings { Enabled = false };
        var ctx = new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { });

        var host = new ModuleHost([new KinlinkModule()]);
        await host.StartAllAsync(ctx);
        Assert.True(cfg.Settings.Modules["kinlink"].Enabled);

        await host.SetEnabled("kinlink", false);
        await new ModuleHost([new KinlinkModule()]).StartAllAsync(ctx);
        Assert.False(cfg.Settings.Modules["kinlink"].Enabled);
    }

    // ── a real process: the stub kl ──

    private string StubKl()
    {
        var path = Path.Combine(_dir, "kl.cmd");
        File.WriteAllText(path, $"@node \"{Path.Combine(Fixtures(), "kl-stub.mjs")}\" %*\r\n", new UTF8Encoding(false));
        return path;
    }

    private static string Fixtures([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "fixtures"));

    [Fact]
    public async Task StubProcess_FullThenOversize()
    {
        var stub = StubKl();
        var mod = new KinlinkModule(() => _dir, _ => stub);

        File.WriteAllText(Path.Combine(_dir, "stub.json"), "{\"tile\":" + Full + "}");
        var full = await mod.PollAsync(null);
        Assert.Equal("full", full.State);

        File.WriteAllText(Path.Combine(_dir, "stub.json"), $$$"""{"tile":{"fill":3000000},"status":{{{Status}}},"preview":{"count":1}}""");
        var basic = await mod.PollAsync(null);
        Assert.Equal(("basic", false, 1), (basic.State, basic.SupportsV2, basic.HeldCount));
        Assert.Equal(["tile", "tile", "status", "preview"], File.ReadAllLines(Path.Combine(_dir, "calls.log")));
    }

    [Fact]
    public async Task StubEngine_CurrentQuestionSet_PlansAppliesChecksAndUndoes()
    {
        var client = new OnboardClient(overrideExecutable: StubKl());
        using var q = await client.QuestionsAsync();
        var byId = q.RootElement.GetProperty("questions").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!);
        Assert.True(byId["work"].GetProperty("multiple").GetBoolean());
        Assert.Contains("pipeline", byId["layout"].GetProperty("choices").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["workText", "aiText", "planText"], q.RootElement.GetProperty("texts").EnumerateArray().Select(x => x.GetProperty("id").GetString()));

        var root = Path.Combine(_dir, "ws");
        var answers = new Dictionary<string, object>
        {
            ["schemaVersion"] = 2, ["templateVersion"] = 2, ["language"] = "ar", ["ais"] = new[] { "claude" }, ["os"] = "windows",
            ["work"] = new[] { "coding", "other" }, ["experience"] = "some", ["subscriptions"] = new[] { "none" }, ["budget"] = "balanced",
            ["privacy"] = "local", ["notification"] = "inbox", ["layout"] = "pipeline", ["workspace"] = "create", ["root"] = root,
        };
        var ex = await Assert.ThrowsAsync<OnboardException>(() => client.PlanAsync(JsonSerializer.Serialize(answers)));
        Assert.Contains("workText", ex.Message);

        answers["workText"] = "حدائق";
        using var plan = await client.PlanAsync(JsonSerializer.Serialize(answers));
        Assert.Equal(JsonValueKind.Object, plan.RootElement.GetProperty("files").ValueKind);
        var raw = plan.RootElement.GetRawText();
        using var applied = await client.ApplyAsync(raw);
        Assert.True(File.Exists(Path.Combine(root, "stages", "01-brief", "CONTEXT.md")));

        Directory.Delete(Path.Combine(root, "memory"), true);
        using var before = await client.HealthAsync(root);
        Assert.Equal(80, before.RootElement.GetProperty("score").GetInt32());
        using var after = await client.HealthAsync(root, fix: true);
        Assert.Equal(100, after.RootElement.GetProperty("score").GetInt32());

        using var undone = await client.RollbackAsync(raw);
        Assert.NotEmpty(undone.RootElement.GetProperty("removed").EnumerateArray());
        Assert.False(File.Exists(Path.Combine(root, "AGENTS.md")));
    }
}
