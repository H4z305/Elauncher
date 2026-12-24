using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Updater;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>Our own update, the reasons shown for failed ones, quitting, and the size of a new window.</summary>
public sealed class NewIn220Tests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("el-220-").FullName;
    private readonly string? _before = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
    private readonly HttpClient _http = Updater.Http;
    private readonly Func<ProcessStartInfo, Process?> _start = Updater.Start;
    private readonly List<ProcessStartInfo> _started = new();

    public NewIn220Tests()
    {
        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", _data);
        Updater.Start = p => { _started.Add(p); return null; };
    }

    public void Dispose()
    {
        (Updater.Http, Updater.Start) = (_http, _start);
        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", _before);
        Directory.Delete(_data, true);
    }

    // ------------------------------------------------------------------ our own update

    /// <summary>A release server that can lose the connection, ignore ranges or send something else.</summary>
    private sealed class Server(byte[] file) : HttpMessageHandler
    {
        public int DropAfter = -1;
        public bool Ranges = true;
        public readonly List<string> Asked = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            long from = request.Headers.Range?.Ranges.Single().From ?? 0;
            Asked.Add(from.ToString());
            if (!Ranges) from = 0;
            if (from >= file.Length) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
            var body = file[(int)from..];
            var resp = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            { Content = new StreamContent(new MemoryStream(DropAfter < 0 ? body : body[..Math.Min(DropAfter, body.Length)])) };
            resp.Content.Headers.ContentLength = body.Length;
            return Task.FromResult(resp);
        }
    }

    private static readonly byte[] Setup = Enumerable.Range(0, 700_000).Select(i => (byte)(i * 31 >> 3)).ToArray();

    private static (UpdateInfo Info, Server Server) Release(byte[]? file = null, string version = "99.1.0")
    {
        var server = new Server(file ?? Setup);
        Updater.Http = new HttpClient(server);
        return (new UpdateInfo(version, "https://example.test/setup.exe", Convert.ToHexString(SHA256.HashData(Setup)), "New things"), server);
    }

    [Fact]
    public async Task ADownload_GoesOnWhereItStopped_AndIsVerified()
    {
        var (info, server) = Release();
        server.DropAfter = 300_000;
        var (path, error) = await Updater.Download(info);
        Assert.Null(path);
        Assert.NotEqual("", error);
        Assert.Null(await Updater.Staged(info));

        server.DropAfter = -1;
        var seen = new List<int>();
        (path, error) = await Updater.Download(info, seen.Add);
        Assert.Equal("", error);
        Assert.Equal(["0", "300000"], server.Asked);
        Assert.Equal(Setup, File.ReadAllBytes(path!));
        Assert.Equal(100, seen[^1]);
        Assert.Equal(seen.Order(), seen);

        await Updater.Download(info);                       // already here: nothing is loaded again
        Assert.Equal(2, server.Asked.Count);
    }

    [Fact]
    public async Task AServerWithoutRanges_StartsOver_AndTheFileIsStillRight()
    {
        var (info, server) = Release();
        (server.DropAfter, server.Ranges) = (300_000, false);
        await Updater.Download(info);
        server.DropAfter = -1;
        var (path, _) = await Updater.Download(info);
        Assert.Equal(Setup, File.ReadAllBytes(path!));
    }

    [Fact]
    public async Task AChangedInstaller_IsDeleted_AndNeverRuns()
    {
        var bad = (byte[])Setup.Clone();
        bad[^1] ^= 1;
        var (info, _) = Release(bad);
        var (path, error) = await Updater.Download(info);
        Assert.Null(path);
        Assert.Contains("checksum", error);
        Assert.Empty(Directory.GetFiles(Paths.UpdatesDir));

        // Good when it arrived, changed before it was started.
        (info, _) = Release();
        (path, _) = await Updater.Download(info);
        File.WriteAllBytes(path!, bad);
        Assert.NotEqual("", await Updater.Install(info, "show"));
        Assert.Empty(_started);

        Assert.Contains("checksum", (await Updater.Download(info with { Sha256 = "" })).Error);
    }

    [Theory]
    [InlineData("show")]
    [InlineData("none")]
    public async Task Installing_TellsTheInstallerWhatComesAfter_AndAFailureIsNoticedAtTheNextStart(string then)
    {
        var (info, _) = Release();
        await Updater.Download(info);
        Assert.Equal("", await Updater.Install(info, then));
        var run = Assert.Single(_started);
        Assert.StartsWith(Paths.UpdatesDir, run.FileName);
        Assert.Contains("/ELAUNCHER=" + then, run.ArgumentList);
        Assert.Contains("/VERYSILENT", run.ArgumentList);

        // The version is still the old one, so it did not work. That is said once, and the download is kept for another try.
        Assert.Equal("99.1.0", Updater.FailedAttempt());
        Assert.Equal("", Updater.FailedAttempt());
        Assert.NotNull(await Updater.Staged(info));
    }

    [Fact]
    public async Task AfterASuccessfulUpdate_NothingIsLeftBehind()
    {
        var (info, _) = Release(version: Updater.Current.ToString(3));
        await Updater.Download(info);
        await Updater.Install(info, "tray");
        Assert.Equal("", Updater.FailedAttempt());
        Assert.Empty(Directory.GetFiles(Paths.UpdatesDir));
    }

    [Fact]
    public async Task AVersionFromTheFeed_CannotNameAnotherFolder()
    {
        var (info, _) = Release(version: @"99.2.0-..\..\evil");
        var (path, error) = await Updater.Download(info);
        Assert.Equal("", error);
        Assert.Equal(Path.Combine(Paths.UpdatesDir, "Elauncher-Setup-99.2.0.exe"), path);
    }

    // ------------------------------------------------------------------ updates of other programs

    [Theory]
    [InlineData("X exited with code 5 — try", "admin")]
    [InlineData("X failed (code 1603: try Retry Admin", "in-use")]
    [InlineData("X failed (code 1618: another installer", "busy")]
    [InlineData("X failed (-1978335192: download failed", "network")]
    [InlineData("X failed (-1978335189: no matching silent", "no-installer")]
    [InlineData("X exited with code -1978335215 — try", "damaged")]
    [InlineData("X exited with code -1978334971 — try", "disk")]
    [InlineData("UAC elevation was cancelled.", "cancelled")]
    [InlineData("npm error code EACCES", "admin")]
    [InlineData("Timed out after 90s.", "timeout")]
    [InlineData("X exited with code 77 — try", "unknown")]
    public void AFailedUpdate_HasAReasonAPersonUnderstands(string message, string reason) =>
        Assert.Equal(reason, UpdaterExec.FailureReason(message));

    private sealed class OneUpdate(string version) : IUpdateSource
    {
        public string Id => "winget";
        public string DisplayName => "WinGet";
        public bool DefaultEnabled => true;
        public bool Detected => true;
        public Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<UpdateItem>>([new("winget", "Acme.Quill", "Quill", "1.0", version, "user", false, [], "")]);
        public async IAsyncEnumerable<UpdateEvent> ApplyAsync(IReadOnlyList<UpdateItem> items, bool elevated, ElevationBroker? broker, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        { await Task.Yield(); yield break; }
    }

    [Fact]
    public async Task ASkippedVersion_IsNotOffered_ButTheNextOneIs()
    {
        var cfg = new Config();
        async Task<SetupUpdater> Scan(string version)
        {
            var u = new SetupUpdater([new OneUpdate(version)]);
            await u.StartAsync(new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { }), default);
            await u.HandleAsync("scan", JsonSerializer.SerializeToElement(new { }), default);
            return u;
        }
        var now = await Scan("2.0");
        Assert.Equal(1, now.LastPendingCount);
        await now.HandleAsync("skipVersion", JsonSerializer.SerializeToElement(new { key = "winget:Acme.Quill", skip = true }), default);
        Assert.Equal(0, now.LastPendingCount);
        Assert.Equal(0, (await Scan("2.0")).LastPendingCount);
        Assert.Equal(1, (await Scan("2.1")).LastPendingCount);
        await now.HandleAsync("skipVersion", JsonSerializer.SerializeToElement(new { key = "winget:Acme.Quill", skip = false }), default);
        Assert.Equal(1, now.LastPendingCount);
    }

    // ------------------------------------------------------------------ quitting

    private sealed class Slow(string id, Action stop) : ILauncherModule
    {
        public string Id => id;
        public string Name => id;
        public bool Optional => false;
        public bool DefaultEnabled => true;
        public Task StartAsync(ModuleContext ctx, CancellationToken ct) => Task.CompletedTask;
        public Task StopAsync() { stop(); return Task.CompletedTask; }
        public Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct) => Task.FromResult<object?>(null);
    }

    [Fact]
    public async Task Quitting_DoesNotWaitForAModuleThatHangs_AndStillStopsTheOthers()
    {
        using var release = new ManualResetEventSlim();
        bool other = false;
        var host = new ModuleHost([new Slow("stuck", release.Wait), new Slow("fine", () => other = true)]);
        var cfg = new Config();
        await host.StartAllAsync(new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { }));
        var time = Stopwatch.StartNew();
        Assert.False(await host.StopAllAsync(TimeSpan.FromMilliseconds(300)));
        Assert.True(time.ElapsedMilliseconds < 2000, $"took {time.ElapsedMilliseconds} ms");
        Assert.True(other);
        release.Set();
    }

    // ------------------------------------------------------------------ the first window

    [Theory]
    [InlineData(1920, 1040, 1.0)]
    [InlineData(1920, 1032, 1.25)]
    [InlineData(1920, 1020, 1.5)]
    [InlineData(1920, 1000, 2.0)]
    [InlineData(1366, 728, 1.0)]
    [InlineData(3840, 2080, 2.0)]
    [InlineData(2560, 1400, 1.0)]
    public void ANewWindow_FitsTheScreen_AtEveryWindowsScaling(int w, int h, double dpi)
    {
        foreach (var zoom in new[] { 0.8, 1.25, 1.75 })
            foreach (var compact in new[] { false, true })
            {
                var (width, height) = MainWindow.FirstSize(w, h, dpi, zoom, compact);
                Assert.InRange(width, 300, w);
                Assert.InRange(height, 300, h);
                if (!compact && zoom >= 1.25 && w >= 1920) Assert.True(width > 940 * dpi || width >= w * 0.9, $"{width} at {dpi}");   // larger than it used to be
            }
    }
}
