using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Ai.Providers;
using EmilyLauncher.Modules.Services;

namespace EmilyLauncher;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0x4D31, CaptureId = 0x4D32, LayoutHotkeyBaseId = 0x4E00;
    private string _captureStatus = "off";
    private readonly Dictionary<int, string> _layoutHotkeys = new();
    private readonly Dictionary<string, string> _layoutHotkeyStatuses = new(StringComparer.OrdinalIgnoreCase);

    private readonly bool _devtools;
    private string? _pendingImportPack;
    private readonly ModuleHost _modules = new();
    private ServicesModule? _services;
    private EditionBranding? _editionBranding;
    private Config _cfg = new();
    private IntPtr _hwnd;
    private string _hotkeyStatus = "off";
    private bool _modal, _keepOpen, _quitting, _preloading, _uiReady;
    private DateTime _hiddenAt = DateTime.MinValue;
    private DateTime _shownAt = DateTime.MinValue;
    private HashSet<string> _running = new();
    private System.Windows.Forms.NotifyIcon? _tray;
    private Task<List<StartItem>>? _startIndex;
    private readonly DispatcherTimer _runTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _deskTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly List<FileSystemWatcher> _watchers = new();
    private bool _polling;
    private bool _restoreMode = true;
    private string _modeAtStart = "normal";
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private UpdateInfo? _pendingUpdate;
    private string _balloonAction = "import";
    private bool _pkgCheckInFlight;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly DispatcherTimer _pkgScanTimer = new() { Interval = TimeSpan.FromHours(1) };
    private readonly DispatcherTimer _restartGuardTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _restTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _answerTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private int _lastDeskCount = -1;

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    public MainWindow(bool devtools, string? pendingImportPack = null)
    {
        _devtools = devtools;
        _pendingImportPack = pendingImportPack;
        InitializeComponent();
        Browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(10, 11, 13);
        Browser.AllowExternalDrop = true;
        _runTimer.Tick += (_, _) => PollRunning();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveCatalog(); };
        _deskTimer.Tick += async (_, _) => { _deskTimer.Stop(); await OnDesktopChanged(); };
        _restTimer.Tick += async (_, _) => await RestAsync();
        _answerTimer.Tick += (_, _) => ReplacePage("no answer after opening");
    }

    /// <summary>Text for native windows and the tray. The page translates its own, and what we send it, in ui/ar.js.</summary>
    private string L(string en, string ar) => _cfg.Settings?.Language == "ar" ? ar : en;

    private string BrandName
    {
        get
        {
            var packBrand = _services?.ActivePacks.Select(p => p.Def.BrandName).FirstOrDefault(b => !string.IsNullOrWhiteSpace(b));
            if (!string.IsNullOrWhiteSpace(packBrand)) return packBrand!;
            return _editionBranding?.BrandName ?? Paths.DefaultBrandName;
        }
    }

    private string BrandWordmark =>
        _editionBranding?.Wordmark
        ?? BrandName.ToLowerInvariant().Replace(" launcher", "", StringComparison.Ordinal).Replace(" ", "");

    private void SyncBrandUi()
    {
        Title = BrandName;
        if (_tray is not null) _tray.Text = BrandName;
    }

    private void SyncWindowTaskbar()
    {
        bool want = !_preloading && IsVisible && (_cfg.Settings?.ShowInTaskbar ?? true);
        if (ShowInTaskbar == want)
        {
            Native.ApplyTaskbarStyle(_hwnd, want);
            return;
        }
        if (want && IsVisible)
        {
            Hide();
            ShowInTaskbar = true;
            Native.ApplyTaskbarStyle(_hwnd, true);
            Show();
            return;
        }
        ShowInTaskbar = want;
        Native.ApplyTaskbarStyle(_hwnd, want);
    }

    // ================================================================== lifecycle

    /// <summary>Called once at startup, before anything is shown.</summary>
    public void Prepare()
    {
        _cfg = Store.Load();
        UpgradeCatalog();
        _services = _modules.Get<ServicesModule>("services");
        _editionBranding = EditionKey.GetActiveBranding();
        var ctx = new ModuleContext(() => _cfg, ScheduleSave, Post, (msg, ex) => Log.Error(msg, ex));
        _modules.StartAllAsync(ctx).GetAwaiter().GetResult();
        SyncBrandUi();
        if (_editionBranding is not null) EditionKey.SyncBrandedShortcut(_editionBranding);

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        Native.StyleWindow(_hwnd);
        ApplyBackdrop();
        ApplyCaptureHotkey();
        Cli.Serve(CliRequest);
        _updateTimer.Tick += async (_, _) => await CheckForUpdate(false);
        _pkgScanTimer.Tick += async (_, _) => await CheckPackageUpdatesIfDueAsync();
        _restartGuardTimer.Tick += (_, _) => RestartGuard.PollAbortPendingShutdown();
        RestartGuard.Instance.StateChanged += snap =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(() => ApplyRestartGuardUiState(snap)));
        };
        RestartGuard.Instance.ShutdownIntercepted += (count, reason, snap) =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(() => OnShutdownIntercepted(count, reason, snap)));
        };
        if (!_devtools)
        {
            _updateTimer.Start();
            _pkgScanTimer.Start();
        }
        ApplyHotkey();
        ApplyLayoutHotkeys();
        BuildTray();
        _failedVersion = Updater.FailedAttempt();
        _startIndex = Task.Run(Catalog.IndexStartMenu);
        if (string.IsNullOrWhiteSpace(_cfg.Settings.TidyFolder)) _cfg.Settings.TidyFolder = Desktop.FindTidyFolder();
        StartDesktopWatch();

        _modeAtStart = _cfg.Settings.WindowState;
        _preloading = true;
        ShowActivated = false;
        Left = -32000; Top = -32000;
        Show();
        _ = InitWebAsync();
    }

    private void UpgradeCatalog()
    {
        if (Store.Status.RecoveryRequired) return;   // nothing of the user's is open yet
        bool changed = Starter.FollowMovedFolders(_cfg);
        if (_cfg.UpgradeRev < Upgrade.Rev && Store.BackupBefore("2.2.0"))
        {
            // Entries that packs brought along: older files do not mark them, but the packs know their names.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool allRead = true;
            foreach (var pack in _cfg.Settings.Packs)
            {
                try { names.UnionWith((PackLoader.Read(pack.Path).Def.Catalog?.Seed ?? []).Select(s => s.Name)); }
                catch (Exception ex) { Log.Error("pack " + pack.Id + " could not be read for the upgrade", ex); allRead = false; }
            }
            changed |= Upgrade.Run(_cfg, names, allRead);
            _grown = _cfg.Notice?.Resized == true;
            Log.Info($"upgraded the catalog: {_cfg.Notice?.Removed.Count ?? 0} starter entries removed");
        }
        if (changed) Store.Save(_cfg);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_quitting)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(() => HandleCloseRequest()));
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        ModeChanged();
        if (WindowState == WindowState.Minimized)
        {
            _runTimer.Stop();
        }
        else if (IsVisible && !_preloading)
        {
            SyncWindowTaskbar();
            _runTimer.Start();
            PollRunning();
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_preloading) return;
        if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 700) return;   // focus churn right after showing
        if (WindowState == WindowState.Minimized) return;
        if (_cfg.Settings.HideOnBlur && !_modal && !_keepOpen && IsVisible) HideLauncher();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (OnPlacementMessage(msg, lParam)) { handled = true; return IntPtr.Zero; }
        if (msg == Native.WM_QUERYENDSESSION)
        {
            bool isLogoff = (lParam.ToInt64() & Native.ENDSESSION_LOGOFF) != 0;
            if (!isLogoff && RestartGuard.Instance.ShouldBlockOsShutdown(DateTimeOffset.UtcNow))
            {
                handled = true;
                RestartGuard.HandleOsShutdownAttempt("WM_QUERYENDSESSION");
                return IntPtr.Zero;
            }
        }
        if (msg == Native.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyId)
            {
                handled = true;
                if (IsVisible && IsActive) HideLauncher(); else Summon();
            }
            else if (id == CaptureId)
            {
                handled = true;
                Summon();
                Post("openCapture", new { });
            }
            else if (_layoutHotkeys.TryGetValue(id, out var layoutId))
            {
                handled = true;
                _ = SnapSavedLayout(layoutId);
            }
        }
        return IntPtr.Zero;
    }

    public void Summon()
    {
        _restTimer.Stop();
        if (_pageLost) { _replacedAt.Clear(); ReplacePage("opened without a page"); }
        else if (_askedAt is { } asked && DateTime.UtcNow - asked > TimeSpan.FromSeconds(5)) ReplacePage("no answer to the last opening");
        bool wasPreloading = _preloading, firstTime = _restoreMode;
        if (_preloading) { _preloading = false; ShowActivated = true; }
        bool wantTb = _cfg.Settings?.ShowInTaskbar ?? true;
        if ((wasPreloading || ShowInTaskbar != wantTb) && IsVisible)
            Hide();
        ShowInTaskbar = wantTb;
        Native.ApplyTaskbarStyle(_hwnd, wantTb);
        if (!IsVisible || IsParked())
        {
            if (WindowState != WindowState.Maximized) PositionWindow();
            Show();
            if (firstTime) { _restoreMode = false; SetWindowMode(_modeAtStart); }
            else if (WindowState == WindowState.Maximized) FillScreen();   // the screens may have changed meanwhile
        }
        Native.ApplyTaskbarStyle(_hwnd, wantTb);
        if (WindowState == WindowState.Minimized) Native.ShowWindow(_hwnd, Native.SW_RESTORE);   // back to what it was, also maximized
        Activate();
        Native.SetForegroundWindow(_hwnd);
        _shownAt = DateTime.UtcNow;
        Browser.Focus();
        _runTimer.Start();
        PollRunning();
        Post("shown", new { });
        if (_uiReady) { _askedAt ??= DateTime.UtcNow; _answerTimer.Start(); }   // the page answers "shown"; see OnMessage
    }

    public void HideLauncher()
    {
        if (!IsVisible) return;
        CaptureGeometry();
        _runTimer.Stop();
        _answerTimer.Stop();
        Hide();
        ShowInTaskbar = false;
        Native.ApplyTaskbarStyle(_hwnd, false);
        _hiddenAt = DateTime.UtcNow;
        Post("hidden", new { });
        ScheduleSave();
        RestSoon();
    }

    // ================================================================== resting in the tray

    private void RestSoon() { _restTimer.Stop(); _restTimer.Start(); }

    /// <summary>
    /// Pauses the page and hands our memory back to Windows once the launcher has been hidden and quiet for a few
    /// seconds. Everything stays loaded, so the hotkey stays instant. Showing the window resumes the page,
    /// and so does any message for it (see <see cref="Post"/>), because the page does real work with some of them.
    /// </summary>
    private async Task RestAsync()
    {
        _restTimer.Stop();
        if (_resting) { RestSoon(); return; }                          // pausing can take a while on a busy PC
        if (IsVisible || _quitting || !_uiReady) return;
        _resting = true;
        int posted = _posted;
        try
        {
            var core = Browser.CoreWebView2;
            await core.TrySuspendAsync();
            await Task.Delay(1000);                                    // the paused page tidies up after itself first
            if (_quitting || core != Browser.CoreWebView2) return;
            if (IsVisible || posted != _posted)                        // shown, or a message arrived, meanwhile
            {
                if (core.IsSuspended) core.Resume();
                return;
            }

            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            // This environment has its own data folder, so these processes are all ours.
            Native.TrimMemory(core.Environment.GetProcessInfos().Select(p => p.ProcessId).Append(Environment.ProcessId));
        }
        catch (Exception ex) { Log.Error("rest", ex); }
        finally { _resting = false; }
    }

    // ================================================================== a lost page

    private bool _resting, _pageLost, _loadedOnce;
    private int _posted;
    private DateTime? _askedAt;                                        // when an opening began to wait for the page's answer
    private readonly List<string> _unsent = new();                     // for a page that is still being replaced
    private readonly Queue<DateTime> _replacedAt = new();

    /// <summary>
    /// Starts over with a new web view after its process ended or it stopped answering. Done at once, also while
    /// hidden, because messages for the page may be waiting. If it keeps failing, the next opening tries again.
    /// </summary>
    private void ReplacePage(string why)
    {
        _askedAt = null;
        _answerTimer.Stop();
        _restTimer.Stop();
        if (_quitting) return;
        _uiReady = false;
        while (_replacedAt.Count > 0 && DateTime.UtcNow - _replacedAt.Peek() > TimeSpan.FromMinutes(1)) _replacedAt.Dequeue();
        _pageLost = _replacedAt.Count >= 3;
        Log.Info($"page lost ({why}), " + (_pageLost ? "waiting for the next opening" : "starting a new one"));
        if (_pageLost) return;
        _replacedAt.Enqueue(DateTime.UtcNow);

        // The new page starts with nothing remembered.
        _keepOpen = false;
        _gpuSig = "";
        _backdrop = null;

        var old = Browser;
        var host = (System.Windows.Controls.Panel)old.Parent;
        host.Children.Remove(old);
        Browser = new Microsoft.Web.WebView2.Wpf.WebView2 { AllowExternalDrop = true };
        ApplyBackdrop();
        host.Children.Add(Browser);
        try { old.Dispose(); } catch (Exception ex) { Log.Error("old web view", ex); }
        _ = InitWebAsync();
    }

    private void OnProcessFailed(Microsoft.Web.WebView2.Wpf.WebView2 browser, CoreWebView2ProcessFailedEventArgs a)
    {
        Log.Error($"webview process failed: {a.ProcessFailedKind}, {a.Reason}, exit code {a.ExitCode} {a.ProcessDescription} {a.FailureSourceModulePath}".TrimEnd());
        // WebView2 restarts its other processes by itself.
        if (a.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
        var why = a.ProcessFailedKind.ToString();
        Dispatcher.BeginInvoke(new Action(() => { if (browser == Browser) ReplacePage(why); }));   // not inside its own event
    }

    private void HandleCloseRequest(string? forcedAction = null)
    {
        var act = (forcedAction ?? _cfg.Settings.CloseAction ?? "tray").Trim().ToLowerInvariant();
        if (act == "ask")
        {
            if (!IsVisible) Summon();
            Activate();
            Post("askCloseAction", new { current = _cfg.Settings.CloseAction ?? "tray" });
            return;
        }
        if (act == "minimize")
        {
            if (!IsVisible || IsParked())
            {
                if (WindowState != WindowState.Maximized) PositionWindow();
                Show();
            }
            bool wantTb = _cfg.Settings?.ShowInTaskbar ?? true;
            ShowInTaskbar = wantTb;
            Native.ApplyTaskbarStyle(_hwnd, wantTb);
            WindowState = WindowState.Minimized;
            Post("minimized", new { });
            return;
        }
        if (act == "quit")
        {
            Quit();
            return;
        }
        HideLauncher();
    }

    private bool _quitWhenUpdated;

    /// <param name="sure">The user already answered the question about a running update.</param>
    private async void Quit(bool sure = false)
    {
        if (_quitting) return;
        if (!sure && _modules.Get<Modules.Updater.SetupUpdater>("updater")?.IsRunning == true)
        {
            Summon();
            Post("askQuit", new { });
            return;
        }
        CaptureGeometry();
        if (!SaveCatalog()) { Summon(); return; }
        _quitting = true;
        // Everything is saved. What is left takes a moment, and nobody has to watch it.
        Hide();
        if (_tray is not null) _tray.Visible = false;
        _downloadCts?.Cancel();
        _restartGuardTimer.Stop();
        if (_hwnd != IntPtr.Zero) { try { Native.ShutdownBlockReasonDestroy(_hwnd); } catch { } }
        await _modules.StopAllAsync(TimeSpan.FromSeconds(1.5));
        if (_updateReady && !_installing && _pendingUpdate is { } update)
        {
            var error = await Updater.Install(update, "none");
            if (error.Length > 0) Log.Error("update on quit: " + error);
        }
        Native.UnregisterHotKey(_hwnd, HotkeyId);
        Native.UnregisterHotKey(_hwnd, CaptureId);
        UnregisterLayoutHotkeys();
        foreach (var w in _watchers) { try { w.Dispose(); } catch { } }
        _tray?.Dispose();
        Application.Current.Shutdown();
    }

    // ================================================================== web view + bridge

    private async Task InitWebAsync()
    {
        var browser = Browser;
        try
        {
            Directory.CreateDirectory(Store.WebViewDir);
            Directory.CreateDirectory(Store.IconDir);
            var env = await CoreWebView2Environment.CreateAsync(null, Store.WebViewDir);
            await browser.EnsureCoreWebView2Async(env);
            if (browser != Browser) return;                            // replaced while starting
            var core = browser.CoreWebView2;

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = _devtools;
            core.Settings.AreDevToolsEnabled = _devtools;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;

            // Real origins (not file://) so the page gets proper localStorage, clipboard and fetch.
            string uiDir = Path.Combine(AppContext.BaseDirectory, "ui");
            core.SetVirtualHostNameToFolderMapping("elauncher.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("icons.elauncher.local", Store.IconDir, CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += OnMessage;
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.NavigationStarting += (_, a) =>
            {
                // The launcher UI never navigates away from its own origin.
                if (!a.Uri.StartsWith("https://elauncher.local/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
            };
            core.ProcessFailed += (_, a) => OnProcessFailed(browser, a);

            ApplyZoom();
            core.Navigate("https://elauncher.local/index.html");
        }
        catch (Exception ex)
        {
            Log.Error("WebView2 init failed", ex);
            if (browser != Browser) return;
            if (_loadedOnce && !IsVisible) { _pageLost = true; return; }   // it worked before: try again on the next opening
            System.Windows.MessageBox.Show(
                $"{BrandName} couldn't start its UI (WebView2 runtime problem).\n\n" + ex.Message,
                BrandName, MessageBoxButton.OK, MessageBoxImage.Error);
            Quit();
        }
    }

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private void Post(string type, object data)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => Post(type, data)));
            return;
        }
        try
        {
            var json = JsonSerializer.Serialize(new { type, data }, WireJson);
            if (!_uiReady)
            {
                if (_loadedOnce && _unsent.Count < 200) _unsent.Add(json);
                return;
            }
            var core = Browser.CoreWebView2;
            if (core is null) return;
            _posted++;
            if (!IsVisible)
            {
                if (core.IsSuspended) core.Resume();
                RestSoon();
            }
            core.PostWebMessageAsJson(json);
        }
        catch (Exception ex) { Log.Error("post " + type, ex); }
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        _askedAt = null;
        _answerTimer.Stop();
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string type = root.GetProperty("type").GetString() ?? "";
            string S(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            bool B(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

            switch (type)
            {
                case "ready": await OnReady(); break;
                case "retrySave": SaveCatalog(); break;
                case "recoverCatalog":
                    var recovered = Store.Recover(B("backup"));
                    if (recovered is not null) { _cfg = recovered; await OnReady(); }
                    PublishPersistence();
                    break;
                case "launch": await LaunchChecked(S("id"), B("admin"), B("force")); break;
                case "focus": FocusOrLaunch(S("id")); break;
                case "launchMany":
                {
                    // Lightly staggered, like a workspace, so that the windows do not fight for the focus.
                    var ids = root.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                    foreach (var one in ids) { await LaunchChecked(one, false, false); await Task.Delay(350); }
                    break;
                }
                case "openLocation": OpenLocation(S("id")); break;
                case "runRaw": RunRaw(S("text")); break;
                case "saveConfig":
                    ApplyConfigFromUi(root.GetProperty("config"), root.TryGetProperty("basePins", out var bp) ? bp : default);
                    break;
                case "pickFile": PickFile(); break;
                case "pickFolder": PickFolder(); break;
                case "pickFolderPath": PickFolderPath(S("target"), S("title")); break;
                case "startMenu": await SendStartMenu(); break;
                case "compact": ApplyCompact(B("on")); break;
                case "keepOpen": _keepOpen = B("on"); break;
                case "drag": DragWindow(); break;
                case "windowMode": SetWindowMode(S("mode")); break;
                case "fileInfo": _ = SendFileInfo(S("id")); break;
                case "undoUpgrade":
                    Upgrade.UndoRemoval(_cfg);
                    SaveCatalog();
                    Post("meta", new { config = _cfg });
                    _ = RefreshIconsAndRepair();
                    break;
                case "noticeSeen": _cfg.Notice = null; SaveCatalog(); break;
                case "hide": HideLauncher(); break;
                case "minimize":
                    if (!IsVisible) Show();
                    ShowInTaskbar = _cfg.Settings.ShowInTaskbar;
                    WindowState = WindowState.Minimized;
                    break;
                case "closeRequest": HandleCloseRequest(S("action")); break;
                case "quit": Quit(B("sure")); break;
                case "quitWhenUpdated": _quitWhenUpdated = B("on"); break;
                case "activateKey":
                {
                    var rawKey = S("key");
                    bool ok = EditionKey.TryActivate(rawKey, out var b);
                    if (ok && b is not null)
                    {
                        _editionBranding = b;
                        EditionKey.SyncBrandedShortcut(b);
                        SyncBrandUi();
                        PostInitMeta();
                    }
                    Post("editionKeyResult", new { ok, editionActive = _editionBranding is not null, brandName = BrandName, brandWordmark = BrandWordmark });
                    break;
                }
                case "deactivateKey":
                    EditionKey.Deactivate();
                    _editionBranding = null;
                    SyncBrandUi();
                    PostInitMeta();
                    Post("editionKeyResult", new { ok = true, editionActive = false, brandName = BrandName, brandWordmark = BrandWordmark });
                    break;
                case "refreshCurrencyRates":
                {
                    var snap = await CurrencyRates.RefreshIfStaleAsync(true);
                    Post("currencyRates", snap);
                    break;
                }
                case "openConfigDir": Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Store.Dir}\"") { UseShellExecute = true }); break;
                case "launchItem": LaunchItem(S("id"), root.TryGetProperty("index", out var ix) ? ix.GetInt32() : 0, B("admin")); break;
                case "scanDesktop": await SendDesktopScan(); break;
                case "tidy": DoTidy(root); break;
                case "undoImport": DoUndo(S("batch")); break;
                case "scanGames": await SendGames(); break;
                case "stopPort": StopService(root.TryGetProperty("port", out var pt) ? pt.GetInt32() : 0); break;
                case "toggleDesktopIcons": ToggleDesktopIcons(); break;
                case "pickTidyFolder": PickTidyFolder(); break;
                case "pickPackFile": PickPackFile(); break;
                case "continueInTerminal": ContinueInTerminal(S("text"), S("provider")); break;
                case "restoreTaskbar":
                {
                    var (ok, msg) = Recovery.RestoreTaskbar();
                    Post("toast", new { kind = ok ? "info" : "err", text = msg });
                    break;
                }
                case "dropFiles": DropFiles(e); break;
                case "sysActions": await SendSysActions(); break;
                case "sysAction": await RunSysAction(S("id")); break;
                case "mod": await HandleModuleMessage(root); break;
                case "setModuleEnabled":
                    await _modules.SetEnabled(S("id"), B("enabled"));
                    SyncBrandUi();
                    PostInitMeta();
                    break;
                case "fileSearch": await SendFiles(S("q"), root.TryGetProperty("seq", out var fsq) ? fsq.GetInt32() : 0); break;
                case "openFile": OpenFile(S("path"), B("reveal")); break;
                case "recents": await SendRecents(S("id")); break;
                case "openRecent": OpenRecent(S("id"), root.TryGetProperty("index", out var rix) ? rix.GetInt32() : -1); break;
                case "ask": _ = AskAsync(S("q"), S("backend"), root.TryGetProperty("seq", out var aq) ? aq.GetInt32() : 0); break;
                case "askStop": _askCts?.Cancel(); break;
                case "saveNote": SaveNote(S("title"), S("body"), S("source")); break;
                case "profile": await ApplyProfile(S("id")); break;
                case "snapLayout": await SnapSavedLayout(S("id")); break;
                case "captureLayout":
                    Post("capturedLayout", new { items = Layout.CaptureCurrent(_cfg.Apps) });
                    break;
                case "exportCatalog": ExportCatalog(); break;
                case "importCatalog": ImportCatalog(); break;
                case "exportProfile": ExportProfile(); break;
                case "importProfile": ImportProfile(); break;
                case "openBackups": Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Store.BackupDir}\"") { UseShellExecute = true })?.Dispose(); break;
                case "openUninstallBackups":
                    Directory.CreateDirectory(Modules.Scanner.CleanUninstaller.BackupDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Modules.Scanner.CleanUninstaller.BackupDir}\"") { UseShellExecute = true })?.Dispose();
                    break;
                case "openLogsDir":
                    Directory.CreateDirectory(Paths.LogsDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Paths.LogsDir}\"") { UseShellExecute = true })?.Dispose();
                    break;
                case "getLogsSummary": SendLogsSummary(); break;
                case "runSelftest": _ = RunSelfTestAsync(); break;
                case "uninstallHint":
                {
                    var entry = Find(S("id"));
                    if (entry is not null)
                        Post("openCleanUninstall", new { appId = entry.Id, name = entry.Name, exe = entry.Path, publisher = entry.Note });
                    break;
                }
                case "checkUpdate": await CheckForUpdate(true); break;
                case "downloadUpdate": _ = DownloadUpdate(); break;
                case "installUpdate": await InstallUpdate(); break;
                case "pickUpdateFeed": PickUpdateFeed(); break;
                case "setUpdateFeed":
                    _cfg.Settings.UpdateFeed = S("feed");
                    ScheduleSave();
                    Post("settingsChanged", _cfg.Settings);
                    break;
                case "openExternalUrl":
                    OpenExternalUrl(S("url"));
                    break;
                case "log": Log.Info("ui: " + S("msg")); break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("bridge message", ex);
        }
    }

    private static string DisplayVersion()
    {
        var attr = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainWindow).Assembly);
        var info = attr?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
    }

    private object AskProvidersPayload()
    {
        var list = new List<object>
        {
            new { id = "ollama", name = "Local (Ollama)", kind = "ollama", canTerminal = false }
        };
        if (_cfg.Settings.Ai?.Providers is { } custom)
        {
            foreach (var ep in custom)
                if (!string.IsNullOrWhiteSpace(ep.Id))
                    list.Add(new { id = ep.Id, name = string.IsNullOrWhiteSpace(ep.Name) ? ep.Id : ep.Name, kind = ep.Kind, canTerminal = false });
        }
        foreach (var (id, spec) in CliProvider.Specs)
        {
            if (!spec.SupportsReadOnly) continue;
            if (Catalog.OnPath(id) is not null)
                list.Add(new { id = $"cli:{id}", name = $"{spec.DisplayName} (read-only)", kind = "cli", canTerminal = false });
        }
        if (_services is not null)
        {
            foreach (var (_, p) in _services.AskProviders)
                list.Add(new { id = p.Id, name = p.Name, kind = "pack", canTerminal = p.Terminal.Count > 0 });
        }
        return list;
    }

    private void PostInitMeta()
    {
        Post("brandChanged", new
        {
            brandName = BrandName,
            brandWordmark = BrandWordmark,
            editionActive = _editionBranding is not null,
            hasPacks = _services?.HasActivePacks ?? false,
            askProviders = AskProvidersPayload(),
            captureFolder = Capture.DefaultFolder(_services?.CaptureTarget),
            modules = _modules.ToWire(),
        });
    }

    private async Task OnReady()
    {
        _uiReady = true;
        var meta = ComputeMeta();
        Post("init", new
        {
            config = _cfg,
            exists = meta.Exists,
            offline = meta.Offline,
            running = _running,
            visible = IsVisible && !_preloading,   // the first "shown" goes out before the page can hear it
            hotkeyStatus = _hotkeyStatus,
            captureHotkeyStatus = _captureStatus,
            layoutHotkeyStatuses = _layoutHotkeyStatuses,
            configDir = Store.Dir,
            version = DisplayVersion(),
            systemInfo = GithubLinks.SafeOsSummary(),
            devtools = _devtools,
            iconsVisible = Desktop.IconsVisible(),
            modules = _modules.ToWire(),
            theme = _cfg.Settings.Theme,
            keymap = _cfg.Settings.Keymap,
            setupDone = _cfg.Settings.SetupDone,
            language = _cfg.Settings.Language,
            brandName = BrandName,
            brandWordmark = BrandWordmark,
            editionActive = _editionBranding is not null,
            hasPacks = _services?.HasActivePacks ?? false,
            askProviders = AskProvidersPayload(),
            captureFolder = Capture.DefaultFolder(_services?.CaptureTarget),
            currencySnapshot = CurrencyRates.GetCachedOrBaseline(),
            update = UpdateStatus(),
            starter = Starter.Entries(),
            windowMode = WindowMode,
        });
        bool first = !_loadedOnce;
        _loadedOnce = true;
        foreach (var json in _unsent) Browser.CoreWebView2.PostWebMessageAsJson(json);
        _unsent.Clear();
        PublishPersistence();
        _ = ReportDesktop();
        if (!_devtools)
        {
            _ = Task.Run(async () =>
            {
                var snap = await CurrencyRates.RefreshIfStaleAsync(false);
                Post("currencyRates", snap);
            });
        }

        if (!string.IsNullOrWhiteSpace(_pendingImportPack))
        {
            OpenPackConsent(_pendingImportPack);
            _pendingImportPack = null;
            Summon();
        }
        else if (_preloading)
        {
            _preloading = false;
            Hide();
            ShowActivated = true;
            Left = 100; Top = 100;
            RestSoon();
        }

        await RefreshIconsAndRepair();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);   // loading leaves over 10 MB of garbage
        if (first && !_devtools)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(15));
                await Dispatcher.InvokeAsync(async () => await CheckForUpdate(false));
            });
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(35));
                await Dispatcher.InvokeAsync(async () => await CheckPackageUpdatesIfDueAsync());
            });
        }
    }

    /// <summary>Offline: on a drive that is not connected, so neither there nor missing.</summary>
    private (Dictionary<string, bool> Exists, List<string> Offline) ComputeMeta() => (
        _cfg.Apps.ToDictionary(a => a.Id, Catalog.Exists),
        _cfg.Apps.Where(a => !Catalog.Exists(a) && Catalog.IsOffline(a)).Select(a => a.Id).ToList());

    /// <summary>Where the program file really is. Looked up when asked, because it can mean reading a few files.</summary>
    private async Task SendFileInfo(string id)
    {
        if (Find(id) is not { } e) return;
        var (file, offline) = await Task.Run(() => (Modules.Scanner.RealFile.Of(e.Path, e.Args), Catalog.IsOffline(e)));
        Post("fileInfo", new { id, file, offline });
    }

    private async Task RefreshIconsAndRepair()
    {
        try
        {
            // 1) repair entries whose target moved (match by name / exe against the Start Menu)
            var repaired = new List<string>();
            if (_startIndex is not null)
            {
                var index = await _startIndex;
                foreach (var a in _cfg.Apps.Where(a => a.Kind == "app" && !Catalog.Exists(a) && !Catalog.IsOffline(a)))
                {
                    var hit = Catalog.Repair(a, index);
                    if (hit is null) continue;
                    a.Path = hit.Target;
                    if (string.IsNullOrWhiteSpace(a.Args) && !string.IsNullOrWhiteSpace(hit.Args)) a.Args = hit.Args;
                    repaired.Add(a.Name);
                }
                if (repaired.Count > 0) { ScheduleSave(); Log.Info("repaired: " + string.Join(", ", repaired)); }
            }

            // 2) icons (cached as PNG; extraction runs on its own STA thread)
            var icons = await Catalog.EnsureIcons(_cfg.Apps);

            // poster art for games that carry a Steam id
            var covers = new Dictionary<string, string>();
            foreach (var g in _cfg.Apps.Where(a => !string.IsNullOrEmpty(a.GameId)))
            {
                var c = Games.CacheCover(g.GameId);
                if (c is not null) covers[g.Id] = "https://icons.elauncher.local/" + c;
            }

            var steam = await Task.Run(Games.Stats);
            var stats = _cfg.Apps.Where(a => a.GameId.Length > 0 && steam.ContainsKey(a.GameId))
                .GroupBy(a => a.GameId).ToDictionary(g => g.Key, g => new { minutes = steam[g.Key].Minutes, last = steam[g.Key].LastPlayed });

            var meta = ComputeMeta();
            Post("meta", new
            {
                exists = meta.Exists,
                offline = meta.Offline,
                icons = icons.ToDictionary(kv => kv.Key, kv => "https://icons.elauncher.local/" + kv.Value),
                covers,
                stats,
                repaired,
                config = repaired.Count > 0 ? _cfg : null,
            });
            await DetectNewPrograms();
        }
        catch (Exception ex) { Log.Error("refresh icons", ex); }
    }

    private void ApplyConfigFromUi(JsonElement cfgEl, JsonElement basePins)
    {
        var incoming = JsonSerializer.Deserialize<Config>(cfgEl.GetRawText(), Store.Json);
        if (incoming is null) return;
        if (basePins.ValueKind == JsonValueKind.Object)
            Store.PreserveOwnerPins(incoming, _cfg, JsonSerializer.Deserialize<Dictionary<string, bool>>(basePins.GetRawText()) ?? new());

        var old = _cfg.Settings;
        var ns = incoming.Settings ?? new Settings();
        // geometry belongs to the host, not the UI
        CatalogImport.KeepTrust(ns, old);
        ns.X = old.X; ns.Y = old.Y; ns.W = old.W; ns.H = old.H; ns.WindowState = old.WindowState;
        ns.Theme ??= new ThemeSettings();
        if (ns.Theme.Backdrop is "mica" or "acrylic" or "solid") ns.Backdrop = ns.Theme.Backdrop;
        else ns.Theme.Backdrop = ns.Backdrop;

        ns.Keymap ??= new Dictionary<string, string>();
        if (ns.Keymap.TryGetValue("global:summon", out var kmSummon) && !string.IsNullOrWhiteSpace(kmSummon))
            ns.Hotkey = kmSummon;
        else if (!string.IsNullOrWhiteSpace(ns.Hotkey))
            ns.Keymap["global:summon"] = ns.Hotkey;

        if (ns.Keymap.TryGetValue("global:capture", out var kmCap) && !string.IsNullOrWhiteSpace(kmCap))
            ns.CaptureHotkey = kmCap;
        else if (!string.IsNullOrWhiteSpace(ns.CaptureHotkey))
            ns.Keymap["global:capture"] = ns.CaptureHotkey;

        bool hotkeyChanged = !string.Equals(old.Hotkey, ns.Hotkey, StringComparison.OrdinalIgnoreCase);
        bool captureChanged = !string.Equals(old.CaptureHotkey, ns.CaptureHotkey, StringComparison.OrdinalIgnoreCase);
        bool autostartChanged = old.StartWithWindows != ns.StartWithWindows;
        bool taskbarChanged = old.ShowInTaskbar != ns.ShowInTaskbar;

        _cfg.Settings = ns;
        if (string.IsNullOrWhiteSpace(ns.TidyFolder)) ns.TidyFolder = old.TidyFolder;
        _cfg.SeedVersion = incoming.SeedVersion;
        _cfg.Apps = incoming.Apps ?? new();
        // Usage is host-owned; an older browser snapshot must not erase a recent launch.

        ns.LastUpdateCheck = old.LastUpdateCheck;
        ApplyBackdrop();
        ApplyZoom();
        if (hotkeyChanged) { ApplyHotkey(); Post("hotkeyStatus", new { status = _hotkeyStatus }); }
        if (captureChanged) { ApplyCaptureHotkey(); Post("captureHotkeyStatus", new { status = _captureStatus }); }
        ApplyLayoutHotkeys();
        Post("layoutHotkeyStatuses", new { statuses = _layoutHotkeyStatuses });
        if (autostartChanged) SetAutostart(ns.StartWithWindows);
        if (taskbarChanged && IsVisible && !_preloading) SyncWindowTaskbar();

        ScheduleSave();
        var meta = ComputeMeta();
        Post("meta", new { config = _cfg, exists = meta.Exists, offline = meta.Offline });
        _ = RefreshIconsAndRepair();
    }

    private void PublishPersistence() => Post("persistence", Store.Status);

    private bool SaveCatalog()
    {
        if (Dispatcher.CheckAccess()) _saveTimer.Stop();
        else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => _saveTimer.Stop()));
        var ok = Store.Save(_cfg);
        PublishPersistence();
        return ok;
    }

    private void ScheduleSave()
    {
        if (!Dispatcher.CheckAccess())
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(ScheduleSave));
            return;
        }
        Store.MarkDirty();
        PublishPersistence();
        _saveTimer.Stop(); _saveTimer.Start();
    }

    // ================================================================== launching

    private AppEntry? Find(string id) => _cfg.Apps.FirstOrDefault(a => a.Id == id);

    /// <summary>A GPU-hungry entry is about to start while something else holds the card → the busy snapshot, else null.</summary>
    private GpuInfo? GpuConflict(AppEntry e)
    {
        if (!Launcher.NeedsGpu(_cfg, e)) return null;
        var g = Gpu.Read(GameExeNames());
        return g.Available && g.Busy && (g.Hogs.Count > 0 || g.Util >= 60) ? g : null;
    }

    private IEnumerable<string> GameExeNames() =>
        _cfg.Apps.Where(a => a.Cat == "Games").Select(Catalog.ProcessName).Where(n => n is not null).Select(n => n!);

    /// <summary>UI/tray launch path: asks first when a game is using the GPU and the app needs it.</summary>
    private async Task LaunchChecked(string id, bool admin, bool force)
    {
        var e = Find(id);
        if (e is not null && !force)
        {
            var g = await Task.Run(() => GpuConflict(e));
            if (g is not null)
            {
                Post("gpuWarn", new { id, name = e.Name, util = g.Util, memUsedMb = g.MemUsedMb, memTotalMb = g.MemTotalMb, hogs = g.Hogs });
                return;
            }
        }
        Launch(id, admin);
    }

    private (bool Ok, string Message) Launch(string id, bool admin)
    {
        var e = Find(id);
        if (e is null) { Post("launchResult", new { id, ok = false, error = "Unknown entry." }); return (false, "Unknown entry."); }
        try
        {
            if (e.Kind == "group") LaunchGroup(e, admin); else Launcher.Start(e, admin);

            _cfg.Usage.TryGetValue(e.Id, out var u);
            u ??= new UsageEntry();
            u.Count++; u.Last = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _cfg.Usage[e.Id] = u;
            ScheduleSave();

            Post("launchResult", new { id, ok = true, usage = u });
            if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
            return (true, $"Started {e.Name}.");
        }
        catch (Win32Exception w) when (w.NativeErrorCode == 1223)
        {
            Post("launchResult", new { id, ok = false, cancelled = true, error = "Cancelled." });
            return (false, "Cancelled.");
        }
        catch (Exception ex)
        {
            Log.Error("launch " + e.Name, ex);
            Post("launchResult", new { id, ok = false, error = ex.Message });
            return (false, ex.Message);
        }
    }

    /// <summary>Starts one workspace/menu item; returns the exe to watch for window placement.</summary>
    private string? StartSub(SubItem it, bool admin)
    {
        if (!string.IsNullOrEmpty(it.Ref))
        {
            var target = Find(it.Ref);
            if (target is null) throw new InvalidOperationException("The app this action points to was removed.");
            if (target.Kind == "group") { LaunchGroup(target, admin); return null; }
            Launcher.Start(target, admin);
            return Catalog.ProcessName(target);
        }
        var tmp = new AppEntry { Name = it.Label, Kind = it.Kind, Path = it.Path, Args = it.Args, Admin = it.Admin };
        Launcher.Start(tmp, admin);
        return Catalog.ProcessName(tmp);
    }

    private void LaunchGroup(AppEntry g, bool admin)
    {
        if (g.Items.Count == 0) throw new InvalidOperationException("This group has no items yet.");
        if (g.Mode == "all")
        {
            // workspace: start everything, lightly staggered so a dozen windows don't fight for focus,
            // and put each window where its item says it should go
            var items = g.Items.ToList();
            _ = Task.Run(async () =>
            {
                foreach (var it in items)
                {
                    try
                    {
                        string? exe = null;
                        await Dispatcher.InvokeAsync(() => exe = StartSub(it, admin));
                        if (it.Place is not null) _ = Layout.Place(exe, it.Place);
                    }
                    catch (Exception ex) { Log.Error("workspace item " + it.Label, ex); }
                    await Task.Delay(350);
                }
            });
        }
        else
        {
            // menu groups are normally resolved in the UI; a bare launch runs the first action
            var exe = StartSub(g.Items[0], admin);
            if (g.Items[0].Place is not null) _ = Layout.Place(exe, g.Items[0].Place!);
        }
    }

    private void LaunchItem(string id, int index, bool admin)
    {
        var g = Find(id);
        if (g is null || index < 0 || index >= g.Items.Count)
        { Post("launchResult", new { id, ok = false, error = "Unknown action." }); return; }
        try
        {
            var it = g.Items[index];
            var exe = StartSub(it, admin);
            if (it.Place is not null) _ = Layout.Place(exe, it.Place);
            _cfg.Usage.TryGetValue(g.Id, out var u);
            u ??= new UsageEntry();
            u.Count++; u.Last = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _cfg.Usage[g.Id] = u;
            ScheduleSave();
            Post("launchResult", new { id, ok = true, usage = u });
            if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
        }
        catch (Win32Exception w) when (w.NativeErrorCode == 1223)
        { Post("launchResult", new { id, ok = false, cancelled = true, error = "Cancelled." }); }
        catch (Exception ex)
        {
            Log.Error("launch item " + g.Name, ex);
            Post("launchResult", new { id, ok = false, error = ex.Message });
        }
    }

    private void StopService(int port)
    {
        if (port <= 0) return;
        var (ok, msg) = Catalog.StopPort(port);
        Post("toast", new { kind = ok ? "info" : "err", text = msg });
        if (ok) PollRunning();
    }

    private void FocusOrLaunch(string id)
    {
        var e = Find(id);
        if (e is null) return;
        if (Catalog.FocusRunning(e)) { Post("launchResult", new { id, ok = true, focused = true }); if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher(); }
        else _ = LaunchChecked(id, false, false);
    }

    private void OpenLocation(string id)
    {
        var e = Find(id);
        if (e is null) return;
        try
        {
            var p = Modules.Scanner.RealFile.Of(e.Path, e.Args);
            if (p.Length == 0) p = Catalog.Expand(e.Path).Trim();
            if (File.Exists(p)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{p}\"") { UseShellExecute = true });
            else if (Directory.Exists(p)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{p}\"") { UseShellExecute = true });
            else Post("toast", new { kind = "err", text = "That location doesn't exist anymore." });
        }
        catch (Exception ex) { Log.Error("open location", ex); }
    }

    /// <summary>Enter on a query that matched nothing: open it if it's a URL or an existing path.</summary>
    private void RunRaw(string text)
    {
        text = (text ?? "").Trim().Trim('"');
        if (text.Length == 0) return;
        try
        {
            string expanded = Catalog.Expand(text);
            bool isUrl = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (isUrl || File.Exists(expanded) || Directory.Exists(expanded))
            {
                Process.Start(new ProcessStartInfo(expanded) { UseShellExecute = true })?.Dispose();
                if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
            }
            else Post("toast", new { kind = "err", text = "Nothing to open for “" + text + "”." });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
    }

    // ================================================================== pickers

    private static (string Path, string Args, string Name) ResolveShortcut(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is not null)
            {
                dynamic shell = Activator.CreateInstance(t)!;
                dynamic sc = shell.CreateShortcut(lnk);
                string target = sc.TargetPath ?? "";
                string args = sc.Arguments ?? "";
                if (!string.IsNullOrWhiteSpace(target)) return (target, args, Path.GetFileNameWithoutExtension(lnk));
            }
        }
        catch { }
        return (lnk, "", Path.GetFileNameWithoutExtension(lnk));
    }

    private void PickFile()
    {
        _modal = true;
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = L($"Add to {BrandName}", $"إضافة إلى {BrandName}"),
                Filter = L("Programs & shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*", "البرامج والاختصارات|*.exe;*.lnk;*.bat;*.cmd|كل الملفات|*.*"),
                CheckFileExists = true,
                DereferenceLinks = false,
            };
            if (dlg.ShowDialog(this) != true) return;
            var f = dlg.FileName;
            if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var r = ResolveShortcut(f);
                Post("picked", new { path = r.Path, args = r.Args, name = r.Name, kind = "app" });
            }
            else
            {
                Post("picked", new { path = f, args = "", name = Path.GetFileNameWithoutExtension(f), kind = "app" });
            }
        }
        finally { _modal = false; Activate(); }
    }

    private void PickFolder()
    {
        _modal = true;
        try
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = L("Pick a folder to pin", "اختر مجلداً لتثبيته"), UseDescriptionForTitle = true };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            Post("picked", new { path = dlg.SelectedPath, args = "", name = Path.GetFileName(dlg.SelectedPath.TrimEnd('\\')), kind = "folder" });
        }
        finally { _modal = false; Activate(); }
    }

    private void PickFolderPath(string target, string title)
    {
        _modal = true;
        try
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = string.IsNullOrWhiteSpace(title) ? L("Choose a folder", "اختر مجلداً") : title,
                UseDescriptionForTitle = true,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            Post("folderPicked", new { target, path = dlg.SelectedPath });
        }
        finally { _modal = false; Activate(); }
    }

    private async Task SendStartMenu()
    {
        var list = _startIndex is null ? new List<StartItem>() : await _startIndex;
        Post("startMenu", await Task.Run(() => list.Select(Located).ToList()));
    }

    /// <summary>A Start menu item with its real file and the category it would get.</summary>
    private object Located(StartItem i)
    {
        var file = Modules.Scanner.RealFile.Of(i.Target, i.Args);
        return new { name = i.Name, path = i.Target, args = i.Args, file, cat = CategoryOf(i.Name, i.Target, i.Args, file) };
    }

    private string CategoryOf(string name, string path, string args, string file) =>
        Modules.Scanner.Categorizer.Judge(new(name, path, args, Aumid: Modules.Scanner.ProgramScanner.ExtractAumid(path, args), File: file), _services?.CategoryRules).Cat;

    // ================================================================== running detection

    private async void PollRunning()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { names.Add(p.ProcessName); } catch { }
                p.Dispose();
            }
            var apps = _cfg.Apps.ToList();
            var open = await Catalog.OpenPorts(apps.Where(a => a.Port > 0).Select(a => a.Port));
            var now = new HashSet<string>();
            foreach (var a in apps)
            {
                var n = Catalog.ProcessName(a);
                if (n is not null && names.Contains(n)) now.Add(a.Id);
                else if (a.Port > 0 && open.Contains(a.Port)) now.Add(a.Id);
            }
            // Steam tells us exactly which game is up (registry), Epic games use their exe via ProcessName
            var runningApp = Games.RunningAppId();
            if (runningApp is not null)
                foreach (var a in apps.Where(a => a.GameId == runningApp)) now.Add(a.Id);

            if (!now.SetEquals(_running))
            {
                _running = now;
                Post("running", _running);
            }

            if (_gpuTick++ % 2 == 0)
            {
                var gpu = await Task.Run(() => Gpu.Read(GameExeNames()));
                var sig = $"{gpu.Available}|{gpu.Util / 5}|{gpu.MemUsedMb / 200}|{string.Join(",", gpu.Hogs)}";
                if (sig != _gpuSig)
                {
                    _gpuSig = sig;
                    Post("gpu", new { available = gpu.Available, name = gpu.Name, util = gpu.Util, memUsedMb = gpu.MemUsedMb, memTotalMb = gpu.MemTotalMb, tempC = gpu.TempC, hogs = gpu.Hogs, busy = gpu.Busy });
                }
            }
        }
        catch (Exception ex) { Log.Error("poll running", ex); }
        finally { _polling = false; }
    }

    // ================================================================== desktop tidy

    private static readonly string[] DeskExt = { ".lnk", ".url" };

    private void StartDesktopWatch()
    {
        foreach (var root in Desktop.Roots)
        {
            try
            {
                var w = new FileSystemWatcher(root) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false, EnableRaisingEvents = true };
                void Hit(string path)
                {
                    if (!DeskExt.Contains(Path.GetExtension(path).ToLowerInvariant())) return;
                    Dispatcher.BeginInvoke(new Action(() => { _deskTimer.Stop(); _deskTimer.Start(); }));
                }
                w.Created += (_, a) => Hit(a.FullPath);
                w.Renamed += (_, a) => Hit(a.FullPath);
                w.Deleted += (_, a) => Hit(a.FullPath);
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Error("desktop watcher " + root, ex); }
        }
    }

    /// <summary>How many shortcuts are loose on the desktop.</summary>
    private async Task ReportDesktop()
    {
        try
        {
            var cfg = _cfg;
            var rules = _services?.CategoryRules;
            var items = await Task.Run(() => Desktop.Scan(cfg, rules));
            _lastDeskCount = items.Count;
            Post("desktopCount", new { count = items.Count, iconsVisible = Desktop.IconsVisible() });
        }
        catch (Exception ex) { Log.Error("desktop report", ex); }
    }

    private async Task OnDesktopChanged()
    {
        if (!_cfg.Settings.WatchDesktop) return;
        int before = _lastDeskCount;
        var cfg = _cfg;
        var rules = _services?.CategoryRules;
        var items = await Task.Run(() => Desktop.Scan(cfg, rules));
        _lastDeskCount = items.Count;
        Post("desktopCount", new { count = items.Count, iconsVisible = Desktop.IconsVisible() });
        if (before < 0 || items.Count <= before) return;           // only react to additions

        if (_cfg.Settings.AutoTidy)
        {
            var batch = "auto-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var res = Desktop.Tidy(items.Select(i => i.File), _cfg.Settings.TidyFolder, batch);
            Post("autoTidied", new { batch, items, results = res });
        }
        else if (!IsVisible && _tray is not null)
        {
            ShowTrayBalloon(L("New shortcut on your desktop", "اختصار جديد على سطح المكتب"), L("Click to tidy it into the launcher.", "انقر لنقله إلى المشغّل."), "import");
        }
        else Post("toast", new { kind = "info", text = "New shortcut on the desktop. Settings → Tidy desktop moves it in." });
    }

    private async Task SendDesktopScan()
    {
        var cfg = _cfg;
        var rules = _services?.CategoryRules;
        var items = await Task.Run(() => Desktop.Scan(cfg, rules));
        Post("desktop", new { items, tidyFolder = _cfg.Settings.TidyFolder, iconsVisible = Desktop.IconsVisible() });
    }

    private void DoTidy(JsonElement root)
    {
        var batch = root.TryGetProperty("batch", out var b) ? b.GetString() ?? "" : "";
        if (batch.Length == 0) batch = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var files = root.GetProperty("files").EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        var res = Desktop.Tidy(files, _cfg.Settings.TidyFolder, batch);
        Post("tidied", new { batch, results = res });
        _ = ReportDesktop();
    }

    private void DoUndo(string batch)
    {
        var res = Desktop.Undo(batch);
        Post("undone", new { batch, results = res });
        _ = ReportDesktop();
    }

    private void ToggleDesktopIcons()
    {
        Desktop.ToggleIcons();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };   // the shell redraws asynchronously
        t.Tick += (_, _) => { t.Stop(); Post("desktopIcons", new { visible = Desktop.IconsVisible() }); };
        t.Start();
    }

    private void PickTidyFolder()
    {
        _modal = true;
        try
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            { Description = L("Where should tidied shortcuts live?", "أين تُحفظ الاختصارات المنظّمة؟"), UseDescriptionForTitle = true, SelectedPath = _cfg.Settings.TidyFolder };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            _cfg.Settings.TidyFolder = dlg.SelectedPath;
            ScheduleSave();
            Post("tidyFolder", new { path = dlg.SelectedPath });
        }
        finally { _modal = false; Activate(); }
    }

    // ================================================================== games, new programs, drops, ask

    private async Task SendGames()
    {
        var list = await Task.Run(Games.Installed);
        Post("games", list.Select(g => new
        {
            source = g.Source, id = g.Id, name = g.Name, launch = g.Launch, exe = g.Exe, file = g.Exe.Length > 0 ? g.Exe : g.Dir,
            cover = g.Cover.Length > 0 ? "https://icons.elauncher.local/" + g.Cover : "",
        }));
    }

    private async Task DetectNewPrograms()
    {
        try
        {
            if (_startIndex is null) return;
            var index = await _startIndex;
            var names = index.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (_cfg.KnownStart.Count > 0)
            {
                var known = new HashSet<string>(_cfg.KnownStart, StringComparer.OrdinalIgnoreCase);
                var have = new HashSet<string>(_cfg.Apps.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                var fresh = index.Where(i => !known.Contains(i.Name) && !have.Contains(i.Name)).ToList();
                if (fresh.Count > 0)
                    Post("newPrograms", await Task.Run(() => fresh.Select(Located).ToList()));
            }
            _cfg.KnownStart = names;
            ScheduleSave();
        }
        catch (Exception ex) { Log.Error("new programs", ex); }
    }

    private void DropFiles(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var found = new List<object>();
            foreach (var o in e.AdditionalObjects)
            {
                if (o is not CoreWebView2File f) continue;
                var path = f.Path;
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (Directory.Exists(path))
                    found.Add(new { name = Path.GetFileName(path.TrimEnd('\\')), path, args = "", kind = "folder" });
                else if (ext == ".lnk")
                {
                    var (t, a) = Catalog.ResolveShortcut(path);
                    var name = Path.GetFileNameWithoutExtension(path);
                    found.Add(new { name, path = string.IsNullOrEmpty(t) ? path : t, args = a, kind = "app", cat = CategoryOf(name, t, a, Modules.Scanner.RealFile.Of(t, a)) });
                }
                else
                    found.Add(new { name = Path.GetFileNameWithoutExtension(path), path, args = "", kind = "app", cat = ext == ".exe" ? CategoryOf(Path.GetFileNameWithoutExtension(path), path, "", path) : "" });
            }
            if (found.Count > 0) Post("dropped", found);
        }
        catch (Exception ex) { Log.Error("drop files", ex); }
    }

    private void ContinueInTerminal(string text, string providerId)
    {
        text = (text ?? "").Trim();
        var match = _services?.AskProviders.FirstOrDefault(x =>
            (string.IsNullOrWhiteSpace(providerId) || x.Provider.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase)) &&
            x.Provider.Terminal.Count > 0);
        if (match is null || match.Value.Provider.Terminal.Count == 0)
        {
            Post("toast", new { kind = "err", text = "No terminal handoff provider is configured." });
            return;
        }
        var (ok, err) = Ask.ContinueInTerminal(match.Value.Provider, match.Value.Pack.EffectiveVars, text);
        if (!ok) Post("toast", new { kind = "err", text = err });
        else if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
    }

    private void PickPackFile()
    {
        _modal = true;
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = L("Import a service pack", "استيراد حزمة خدمات"),
                Filter = L("Service packs|*.pack.json;*.json|All files|*.*", "حزم الخدمات|*.pack.json;*.json|كل الملفات|*.*"),
                CheckFileExists = true,
            };
            if (dlg.ShowDialog(this) != true) return;
            OpenPackConsent(dlg.FileName);
        }
        finally { _modal = false; Activate(); }
    }

    public void OpenPackConsent(string path)
    {
        try
        {
            var info = PackLoader.Inspect(path);
            Post("packConsent", info);
        }
        catch (Exception ex)
        {
            Post("toast", new { kind = "err", text = "Couldn't read pack: " + ex.Message });
        }
    }

    private async Task HandleModuleMessage(JsonElement root)
    {
        string module = root.TryGetProperty("module", out var m) ? m.GetString() ?? "" : "";
        string verb = root.TryGetProperty("verb", out var v) ? v.GetString() ?? "" : "";
        int seq = root.TryGetProperty("seq", out var sq) && sq.TryGetInt32(out var sv) ? sv : 0;
        var args = root.TryGetProperty("args", out var a) ? a : default;

        var res = await _modules.Route(module, verb, args);
        if (module == "services" && verb is "approvePack" or "togglePack" or "removePack")
        {
            SaveCatalog();
            SyncBrandUi();
            PostInitMeta();
            if (verb == "approvePack") Post("meta", new { config = _cfg });
        }
        else if (module == "scanner" && (verb == "addSelected" || verb == "uninstallClean"))
        {
            SaveCatalog();
            Post("meta", new { config = _cfg });
            _ = RefreshIconsAndRepair();
        }
        else if (module == "updater" && verb is "apply" or "blocklistAdd" or "blocklistRemove" or "blocklistAddMany" or "setSource" or "setCadence" or "setPreventAutoRestart" or "setPreventAutoLaunch" or "autoCloseNoticeSeen" or "skipVersion")
        {
            SaveCatalog();
            if (verb == "apply")
            {
                if (_quitWhenUpdated) { Quit(sure: true); return; }
                Post("meta", new { config = _cfg });
                _ = ReportDesktop();
            }
        }
        else if (module == "ai")
        {
            if (verb is "saveEndpoint" or "removeEndpoint" or "setDefaults" or "applyOrganize" or "undoOrganize")
                SaveCatalog();
            if (verb is "status" or "detect" or "checkVersion" or "saveEndpoint" or "removeEndpoint" or "setDefaults")
                PostInitMeta();
            if (verb is "applyOrganize" or "undoOrganize")
            {
                Post("meta", new { config = _cfg });
                _ = ReportDesktop();
            }
        }
        Post($"mod:{module}", new { seq, verb, data = res });
    }

    // ================================================================== features: control, files, ask, capture, profiles, hygiene

    private CancellationTokenSource? _askCts;
    private readonly Dictionary<string, List<RecentItem>> _recents = new();
    private int _gpuTick;
    private string _gpuSig = "";

    private async Task SendSysActions()
    {
        var layoutActions = (_cfg.Settings.Layouts ?? [])
            .Where(l => !string.IsNullOrWhiteSpace(l.Id) && !string.IsNullOrWhiteSpace(l.Name))
            .Select(l => new SysAction("layout:" + l.Id, $"Layout: {l.Name}", $"Snap {l.Items.Count} window(s)", "Layouts", false));
        var list = await Task.Run(() => SysActions.All().Concat(_modules.Actions()).Concat(layoutActions).ToList());
        var radios = await Radios.States();
        Post("sysActions", new { actions = list, radios });
    }

    private async Task RunSysAction(string id)
    {
        if (id.StartsWith("layout:", StringComparison.OrdinalIgnoreCase))
        {
            await SnapSavedLayout(id["layout:".Length..]);
            return;
        }
        if (id == "updater:open")
        {
            Summon();
            Post("openView", new { view = "updates", scan = true });
            return;
        }
        if (id == "wushield:open")
        {
            Summon();
            Post("openWuShield", new { });
            return;
        }
        if (id == "wushield:apply")
        {
            // Shows what is pending. Nothing is installed until the user picks it there.
            Summon();
            Post("openView", new { view = "updates", scan = true });
            return;
        }
        var (ok, msg) = await SysActions.Run(id);
        Post("toast", new { kind = ok ? "info" : "err", text = msg });
        if (ok && (id.StartsWith("power:") || id is "wifi" or "bluetooth")) _ = SendSysActions();
        if (ok && id is "lock" or "sleep" or "display-off") HideLauncher();
    }

    private async Task SendFiles(string q, int seq)
    {
        if (!_cfg.Settings.FileSearch) { Post("fileResults", new { seq, hits = Array.Empty<object>(), error = "File search is off in Settings." }); return; }
        var (hits, err) = await FileSearch.Search(q, 25);
        Post("fileResults", new { seq, hits, error = err });
    }

    private void OpenExternalUrl(string url)
    {
        if (!GithubLinks.IsAllowedRepoUrl(url))
        {
            Log.Info($"blocked external url: {url}");
            Post("toast", new { kind = "err", text = "Blocked unsupported external URL." });
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Post("toast", new { kind = "err", text = ex.Message });
        }
    }

    private void OpenFile(string path, bool reveal)
    {
        try
        {
            if (reveal) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            if (!reveal && _cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
    }

    private async Task SendRecents(string id)
    {
        var e = Find(id);
        if (e is null) return;
        var list = await Task.Run(() => Recents.For(e));
        _recents[id] = list;
        Post("recents", new { id, items = list.Select(r => new { label = r.Label, path = r.Path, kind = r.Kind }) });
    }

    private void OpenRecent(string id, int index)
    {
        try
        {
            if (!_recents.TryGetValue(id, out var list) || index < 0 || index >= list.Count) return;
            var r = list[index];
            if (r.Kind == "uri") Process.Start(new ProcessStartInfo(r.Args) { UseShellExecute = true })?.Dispose();
            else if (r.Exe.Length > 0) Process.Start(new ProcessStartInfo(r.Exe, r.Args) { UseShellExecute = true })?.Dispose();
            else Process.Start(new ProcessStartInfo(r.Path) { UseShellExecute = true })?.Dispose();
            if (_cfg.Settings.CloseAfterLaunch && !_keepOpen) HideLauncher();
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
    }

    private async Task AskAsync(string q, string backend, int seq)
    {
        _askCts?.Cancel();
        var cts = _askCts = new CancellationTokenSource();
        try
        {
            Post("askStart", new { seq, backend });
            var id = string.IsNullOrWhiteSpace(backend) ? "ollama" : backend;
            var provider = AiHub.ResolveAskProvider(_cfg, id, _services?.AskProviders);
            if (provider is null)
            {
                Post("askDone", new { seq, error = $"AI provider '{id}' is not available. Enable its pack or pick Local (Ollama) in Settings." });
                return;
            }

            var text = await provider.AskAsync(q, ch => Post("askChunk", new { seq, text = ch }), cts.Token);
            Post("askDone", new { seq, text });
        }
        catch (OperationCanceledException) { Post("askDone", new { seq, cancelled = true }); }
        catch (Exception ex)
        {
            var msg = ex is HttpRequestException ? "Ollama isn't running. Start Ollama and ask again." : ex.Message;
            Post("askDone", new { seq, error = msg });
        }
    }

    private async void SaveNote(string title, string body, string source)
    {
        try
        {
            var folder = _cfg.Settings.CaptureFolder;
            var target = _services?.CaptureTarget;
            var f = await Task.Run(() => Capture.Save(folder, title, body, source, new[] { "elauncher" }, target));
            Post("noteSaved", new { file = f, name = Path.GetFileName(f) });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = "Couldn't save the note: " + ex.Message }); }
    }

    private async Task ApplyProfile(string id)
    {
        var p = _cfg.Settings.Profiles.FirstOrDefault(x => x.Id == id);
        if (p is null) return;
        try
        {
            if (p.Theme is not null)
            {
                _cfg.Settings.Theme ??= new ThemeSettings();
                if (!string.IsNullOrWhiteSpace(p.Theme.Preset)) _cfg.Settings.Theme.Preset = p.Theme.Preset;
                if (p.Theme.AccentHex is not null) _cfg.Settings.Theme.AccentHex = p.Theme.AccentHex;
                if (!string.IsNullOrWhiteSpace(p.Theme.Backdrop))
                {
                    _cfg.Settings.Theme.Backdrop = p.Theme.Backdrop;
                    _cfg.Settings.Backdrop = p.Theme.Backdrop;
                }
                if (!string.IsNullOrWhiteSpace(p.Theme.Density)) _cfg.Settings.Theme.Density = p.Theme.Density;
                ApplyBackdrop();
                ScheduleSave();
                Post("settingsChanged", _cfg.Settings);
            }
            if (!string.IsNullOrWhiteSpace(p.PowerPlan)) await SysActions.Run("power:" + p.PowerPlan);
            bool wantHidden = p.DesktopIcons == "hide", wantShown = p.DesktopIcons == "show";
            bool visible = Desktop.IconsVisible();
            if ((wantHidden && visible) || (wantShown && !visible)) ToggleDesktopIcons();
            if (!string.IsNullOrWhiteSpace(p.Start)) await LaunchChecked(p.Start, false, false);
            if (!string.IsNullOrWhiteSpace(p.Layout)) await SnapSavedLayout(p.Layout);
            Post("toast", new { kind = "info", text = $"Profile “{p.Name}” is on." });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
    }

    private async Task SnapSavedLayout(string layoutId)
    {
        var layout = (_cfg.Settings.Layouts ?? []).FirstOrDefault(l => l.Id.Equals(layoutId, StringComparison.OrdinalIgnoreCase));
        if (layout is null)
        {
            Post("toast", new { kind = "err", text = "Saved layout was not found." });
            return;
        }
        try
        {
            var (snapped, launched, missing) = await Layout.SnapLayoutAsync(_cfg, layout, entry =>
            {
                Launcher.Start(entry, false);
                _cfg.Usage.TryGetValue(entry.Id, out var u);
                u ??= new UsageEntry();
                u.Count++;
                u.Last = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _cfg.Usage[entry.Id] = u;
            });
            if (launched > 0) ScheduleSave();
            var parts = new List<string> { $"Snapped “{layout.Name}” ({snapped} placed" };
            if (launched > 0) parts[0] += $", {launched} started";
            parts[0] += ")";
            if (missing.Count > 0) parts.Add("not matched: " + string.Join(", ", missing));
            Post("toast", new { kind = "info", text = string.Join(" · ", parts) });
            if (_cfg.Settings.CloseAfterLaunch && !_keepOpen && IsVisible) HideLauncher();
        }
        catch (Exception ex)
        {
            Log.Error("snap layout " + layout.Name, ex);
            Post("toast", new { kind = "err", text = ex.Message });
        }
    }

    private void ExportProfile()
    {
        _modal = true;
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = L("Export settings & profile bundle", "تصدير الإعدادات والملف الشخصي"),
                Filter = L("Elauncher profile|*.elprofile.json", "ملف Elauncher الشخصي|*.elprofile.json"),
                FileName = "elauncher-profile-" + DateTime.Now.ToString("yyyyMMdd") + ".elprofile.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            File.WriteAllText(dlg.FileName, ProfileBundle.ExportJson(_cfg));
            Post("toast", new { kind = "info", text = "Profile exported (settings, theme, keymap, layouts & focus profiles only)." });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
        finally { _modal = false; Activate(); }
    }

    private void ImportProfile()
    {
        _modal = true;
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = L("Import settings & profile bundle", "استيراد الإعدادات والملف الشخصي"),
                Filter = L("Elauncher profile|*.elprofile.json|JSON files|*.json", "ملف Elauncher الشخصي|*.elprofile.json|ملفات JSON|*.json"),
                CheckFileExists = true,
            };
            if (dlg.ShowDialog(this) != true) return;
            var oldHk = _cfg.Settings.Hotkey;
            var oldCap = _cfg.Settings.CaptureHotkey;
            var oldAuto = _cfg.Settings.StartWithWindows;

            ProfileBundle.ImportJson(_cfg, File.ReadAllText(dlg.FileName));
            ApplyBackdrop();
            ApplyZoom();
            if (!string.Equals(oldHk, _cfg.Settings.Hotkey, StringComparison.OrdinalIgnoreCase)) ApplyHotkey();
            if (!string.Equals(oldCap, _cfg.Settings.CaptureHotkey, StringComparison.OrdinalIgnoreCase)) ApplyCaptureHotkey();
            ApplyLayoutHotkeys();
            if (oldAuto != _cfg.Settings.StartWithWindows) SetAutostart(_cfg.Settings.StartWithWindows);

            ScheduleSave();
            Post("meta", new { config = _cfg });
            Post("hotkeyStatus", new { status = _hotkeyStatus });
            Post("captureHotkeyStatus", new { status = _captureStatus });
            Post("layoutHotkeyStatuses", new { statuses = _layoutHotkeyStatuses });
            Post("toast", new { kind = "info", text = $"Imported profile from {Path.GetFileName(dlg.FileName)}." });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = "Profile import failed: " + ex.Message }); }
        finally { _modal = false; Activate(); }
    }

    private void SendLogsSummary()
    {
        var files = new List<object>();
        try
        {
            var mainLog = Path.Combine(Store.Dir, "launcher.log");
            if (File.Exists(mainLog))
            {
                var fi = new FileInfo(mainLog);
                files.Add(new { name = fi.Name, sizeBytes = fi.Length, modified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") });
            }
            if (Directory.Exists(Paths.LogsDir))
            {
                foreach (var fi in new DirectoryInfo(Paths.LogsDir).GetFiles().OrderByDescending(f => f.LastWriteTime).Take(20))
                    files.Add(new { name = fi.Name, sizeBytes = fi.Length, modified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") });
            }
        }
        catch { }
        Post("logsSummary", new { logsDir = Paths.LogsDir, dataDir = Store.Dir, files });
    }

    private async Task RunSelfTestAsync()
    {
        try
        {
            await Task.Run(SelfTest.Run);
            var reportPath = Path.Combine(Path.GetTempPath(), "elauncher-selftest.json");
            var raw = File.Exists(reportPath) ? File.ReadAllText(reportPath) : "{}";
            Post("selftestResult", new { ok = true, path = reportPath, report = JsonDocument.Parse(raw).RootElement.Clone() });
        }
        catch (Exception ex)
        {
            Post("selftestResult", new { ok = false, error = ex.Message });
        }
    }

    private void ExportCatalog()
    {
        _modal = true;
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = L("Export your launcher catalog", "تصدير فهرس المشغّل"), Filter = L("Launcher catalog|*.json", "فهرس المشغّل|*.json"),
                FileName = "elauncher-catalog-" + DateTime.Now.ToString("yyyyMMdd") + ".json",
            };
            if (dlg.ShowDialog(this) != true) return;
            SaveCatalog();
            File.Copy(Store.ConfigPath, dlg.FileName, true);
            Post("toast", new { kind = "info", text = "Catalog exported." });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = ex.Message }); }
        finally { _modal = false; Activate(); }
    }

    private void ImportCatalog()
    {
        _modal = true;
        try
        {
            var dlg = new OpenFileDialog { Title = L("Import a launcher catalog", "استيراد فهرس للمشغّل"), Filter = L("Launcher catalog|*.json|All files|*.*", "فهرس المشغّل|*.json|كل الملفات|*.*"), CheckFileExists = true };
            if (dlg.ShowDialog(this) != true) return;
            var imported = JsonSerializer.Deserialize<Config>(File.ReadAllText(dlg.FileName), Store.Json);
            if (imported is null || imported.Apps is null) { Post("toast", new { kind = "err", text = "That file isn't a launcher catalog." }); return; }
            Post("imported", new { config = CatalogImport.ForThisPc(imported, _cfg), name = Path.GetFileName(dlg.FileName) });
        }
        catch (Exception ex) { Post("toast", new { kind = "err", text = "Import failed: " + ex.Message }); }
        finally { _modal = false; Activate(); }
    }

    /// <summary>Called from the pipe: runs on the UI thread, shares the launch path (usage, GPU gate).</summary>
    private (bool, string) CliLaunch(AppEntry e, bool admin, bool force)
    {
        if (!force)
        {
            var g = GpuConflict(e);
            if (g is not null)
                return (false, $"The GPU is busy ({string.Join(", ", g.Hogs.DefaultIfEmpty("something heavy"))}, {g.Util}%) and {e.Name} needs it. Add --force to start anyway.");
        }
        return Launch(e.Id, admin);
    }

    private async Task<string> CliRequest(string line)
    {
        return await Dispatcher.InvokeAsync(() =>
        {
            return Cli.Handle(_cfg, line, CliLaunch, port =>
            {
                var r = Catalog.StopPort(port);
                if (r.Ok) PollRunning();
                return r;
            }, _running, () => {
                if (!SaveCatalog()) throw new IOException("Pin change is not saved. Open Launcher to retry or recover the catalog.");
                Post("meta", new { config = _cfg });
            }, _modules, packPath =>
            {
                OpenPackConsent(packPath);
                Summon();
            });
        }).Task;
    }

    // ================================================================== backdrop, exit, updates

    private (string Mode, bool Light)? _backdrop;

    /// <summary>Mica / Acrylic need a transparent window + web view; "solid" restores the opaque background.
    /// Follows the theme: a light page over a dark backdrop looks grey.</summary>
    private void ApplyBackdrop()
    {
        var mode = _cfg.Settings.Backdrop;
        bool light = _cfg.Settings.Theme?.Preset == "paper";           // the only light preset in ui/themes.js
        if (_backdrop == (mode, light)) return;
        _backdrop = (mode, light);
        bool glass = mode is "mica" or "acrylic";
        var solid = light ? System.Drawing.Color.FromArgb(244, 241, 234) : System.Drawing.Color.FromArgb(10, 11, 13);
        var solidWpf = System.Windows.Media.Color.FromRgb(solid.R, solid.G, solid.B);
        try
        {
            Native.SetDarkMode(_hwnd, !light);
            Native.SetBackdrop(_hwnd, mode == "mica" ? 2 : mode == "acrylic" ? 3 : 1);
            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome is not null) chrome.GlassFrameThickness = glass ? new Thickness(-1) : new Thickness(0);
            Background = glass ? System.Windows.Media.Brushes.Transparent : new System.Windows.Media.SolidColorBrush(solidWpf);
            var src = HwndSource.FromHwnd(_hwnd);
            if (src?.CompositionTarget is not null)
                src.CompositionTarget.BackgroundColor = glass ? System.Windows.Media.Colors.Transparent : solidWpf;
            Browser.DefaultBackgroundColor = glass ? System.Drawing.Color.Transparent : solid;
        }
        catch (Exception ex) { Log.Error("backdrop", ex); }
    }

    private void ApplyRestartGuardUiState(RestartGuardSnapshot snap)
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            if (snap.IsBlocking)
            {
                Native.ShutdownBlockReasonCreate(_hwnd, L("Waiting for you to choose whether to restart after updating programs.", "بانتظار قرارك بشأن إعادة التشغيل بعد تحديث البرامج."));
                if (!_restartGuardTimer.IsEnabled) _restartGuardTimer.Start();
            }
            else
            {
                Native.ShutdownBlockReasonDestroy(_hwnd);
                if (_restartGuardTimer.IsEnabled) _restartGuardTimer.Stop();
            }
        }
        catch { }
        Post("mod:updater", new { @event = "restartGuardState", status = snap });
    }

    private void OnShutdownIntercepted(int count, string reason, RestartGuardSnapshot snap)
    {
        if (!IsVisible)
        {
            Summon();
            ShowTrayBalloon(
                L($"{BrandName}: blocked automatic restart", $"{BrandName}: مُنعت إعادة تشغيل تلقائية"),
                L("An updater tried to restart your PC. Open Updates to choose Restart now or Keep working.", "حاول أحد المحدّثات إعادة تشغيل جهازك. افتح التحديثات لتختار إعادة التشغيل الآن أو متابعة العمل."),
                "pkgUpdates");
        }
        Post("openView", new { view = "updates", scan = false });
        Post("mod:updater", new
        {
            @event = "restartBlocked",
            count,
            reason,
            status = snap,
        });
    }

    /// <summary>Lets the window really close (logoff, shutdown, installer restart).</summary>
    public void PrepareForExit()
    {
        _quitting = true;
        try { CaptureGeometry(); SaveCatalog(); } catch { }
    }

    // ================================================================== our own updates

    private CancellationTokenSource? _downloadCts;
    private bool _updateReady, _installing;
    private int _updatePercent = -1;                                   // -1: not downloading
    private string _updateError = "", _failedVersion = "";
    private bool _manualCheck;

    private object UpdateStatus() => new
    {
        state = _installing ? "installing" : _updateReady ? "ready" : _updatePercent >= 0 ? "downloading"
            : _updateError.Length > 0 ? "error" : _pendingUpdate is not null ? "available" : _lastUpdateCheck == DateTime.MinValue ? "unknown" : "current",
        current = Updater.Current.ToString(3),
        latest = _pendingUpdate?.Version ?? "",
        available = _pendingUpdate is not null,
        notes = _pendingUpdate?.Notes ?? "",
        percent = _updatePercent,
        error = _updateError,
        failed = _failedVersion,
        feed = Updater.ResolveFeed(_cfg.Settings.UpdateFeed),
        manual = _manualCheck,
        checkedAt = _cfg.Settings.LastUpdateCheck,
    };

    private void PublishUpdate()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(PublishUpdate)); return; }
        Post("updateStatus", UpdateStatus());
        _manualCheck = false;
    }

    /// <summary>On a connection that is paid by the megabyte, the user decides about the download.</summary>
    private static bool PaidConnection()
    {
        try
        {
            var cost = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
            return cost is not null && (cost.NetworkCostType != Windows.Networking.Connectivity.NetworkCostType.Unrestricted || cost.Roaming);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return false; }
    }

    private async Task DownloadUpdate()
    {
        if (_pendingUpdate is not { } info || _updatePercent >= 0 || _updateReady || _installing) return;
        _downloadCts = new CancellationTokenSource();
        (_updatePercent, _updateError) = (0, "");
        PublishUpdate();
        var (path, error) = await Updater.Download(info, p => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_updatePercent < 0 || p <= _updatePercent) return;
            _updatePercent = p;
            PublishUpdate();
        })), _downloadCts.Token);
        _updatePercent = -1;
        if (_quitting) return;
        _updateReady = path is not null;
        _updateError = error;
        if (error.Length > 0) Log.Error("update download: " + error);
        PublishUpdate();
        if (_updateReady && !IsVisible)
            ShowTrayBalloon(L($"{BrandName} {info.Version} is ready", $"{BrandName} {info.Version} جاهز"),
                L("It installs when you quit. Click to see what is new or to restart now.", "سيُثبَّت عند الإنهاء. انقر لترى الجديد أو لإعادة التشغيل الآن."), "appUpdate");
    }

    private async Task CheckForUpdate(bool manual)
    {
        try
        {
            if (!manual && !_cfg.Settings.AutoUpdate || _installing || _updatePercent >= 0) return;
            var (info, error) = await Updater.Fetch(Updater.ResolveFeed(_cfg.Settings.UpdateFeed));
            _lastUpdateCheck = DateTime.Now;
            _cfg.Settings.LastUpdateCheck = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            ScheduleSave();

            var newer = info is not null && Updater.IsNewer(info) ? info : null;
            if (error.Length == 0 && newer != _pendingUpdate) (_pendingUpdate, _updateReady) = (newer, false);
            (_updateError, _manualCheck) = (error, manual);
            if (newer is not null) Log.Info($"update available: {newer.Version}");
            // One that failed to install once is not tried again by itself.
            bool byItself = newer is not null && newer.Version != _failedVersion && !PaidConnection();
            if (!_updateReady && newer is not null && await Updater.Staged(newer) is not null && newer.Version != _failedVersion) _updateReady = true;
            PublishUpdate();
            if (!_updateReady && (byItself || manual)) await DownloadUpdate();
        }
        catch (Exception ex) { Log.Error("update check", ex); }
    }

    private async Task CheckPackageUpdatesIfDueAsync()
    {
        if (_devtools || _pkgCheckInFlight) return;
        var upd = _modules.Get<Modules.Updater.SetupUpdater>("updater");
        if (upd is null || upd.IsRunning) return;
        if (!Modules.Updater.SetupUpdater.IsBackgroundCheckDue(_cfg.Settings.Updater, DateTimeOffset.UtcNow)) return;

        _pkgCheckInFlight = true;
        try
        {
            var (payload, pending) = await upd.RunBackgroundScanAsync().ConfigureAwait(true);
            if (payload is not null)
                Post("mod:updater", payload);
            if (pending > 0 && !IsVisible)
            {
                ShowTrayBalloon(
                    L($"{pending} PC update{(pending == 1 ? "" : "s")} available", $"تحديثات متوفرة لجهازك: {pending}"),
                    L("Click to review and apply in Updates.", "انقر لمراجعتها وتثبيتها من التحديثات."),
                    "pkgUpdates");
            }
        }
        catch (Exception ex) { Log.Error("background package check", ex); }
        finally { _pkgCheckInFlight = false; }
    }

    /// <summary>"Restart to update". The installer closes us, replaces the files and opens the window again.</summary>
    private async Task InstallUpdate()
    {
        if (_installing) return;
        if (_pendingUpdate is not { } info) { Post("toast", new { kind = "err", text = "No update is pending." }); return; }
        if (!_updateReady) { await DownloadUpdate(); return; }
        if (_modules.Get<Modules.Updater.SetupUpdater>("updater")?.IsRunning == true)
        {
            Post("toast", new { kind = "err", text = "Programs are being updated. Elauncher can restart when that is done." });
            return;
        }
        CaptureGeometry();
        if (!SaveCatalog()) return;
        _installing = true;
        PublishUpdate();
        var error = await Updater.Install(info, "show");
        if (error.Length == 0) return;                                 // the installer ends this process
        (_installing, _updateReady, _updateError) = (false, await Updater.Staged(info) is not null, error);
        PublishUpdate();
    }

    private void PickUpdateFeed()
    {
        _modal = true;
        try
        {
            var dlg = new OpenFileDialog { Title = L("Choose the update feed (latest.json)", "اختر مصدر التحديث (latest.json)"), Filter = L("Update feed|*.json|All files|*.*", "مصدر التحديث|*.json|كل الملفات|*.*"), CheckFileExists = true };
            if (dlg.ShowDialog(this) != true) return;
            _cfg.Settings.UpdateFeed = dlg.FileName;
            ScheduleSave();
            Post("settingsChanged", _cfg.Settings);
        }
        finally { _modal = false; Activate(); }
    }

    // ================================================================== hotkey + autostart

    private void ApplyHotkey()
    {
        Native.UnregisterHotKey(_hwnd, HotkeyId);
        if (!KeymapHelper.TryParseHotkey(_cfg.Settings.Hotkey, out uint mods, out uint vk))
        {
            _hotkeyStatus = "invalid";
            return;
        }
        _hotkeyStatus = Native.RegisterHotKey(_hwnd, HotkeyId, mods | Native.MOD_NOREPEAT, vk) ? "ok" : "in-use";
        if (_hotkeyStatus != "ok") Log.Info($"hotkey {_cfg.Settings.Hotkey} could not be registered ({_hotkeyStatus})");
    }

    private void ApplyCaptureHotkey()
    {
        Native.UnregisterHotKey(_hwnd, CaptureId);
        if (!KeymapHelper.TryParseHotkey(_cfg.Settings.CaptureHotkey, out uint mods, out uint vk)) { _captureStatus = "invalid"; return; }
        _captureStatus = Native.RegisterHotKey(_hwnd, CaptureId, mods | Native.MOD_NOREPEAT, vk) ? "ok" : "in-use";
    }

    private void UnregisterLayoutHotkeys()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (var id in _layoutHotkeys.Keys)
                Native.UnregisterHotKey(_hwnd, id);
        }
        _layoutHotkeys.Clear();
    }

    private void ApplyLayoutHotkeys()
    {
        UnregisterLayoutHotkeys();
        _layoutHotkeyStatuses.Clear();
        var layouts = _cfg.Settings.Layouts ?? new List<SavedLayout>();
        var keymap = _cfg.Settings.Keymap ?? new Dictionary<string, string>();

        var usedGlobal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sNorm = KeymapHelper.NormalizeChord(_cfg.Settings.Hotkey);
        if (!string.IsNullOrEmpty(sNorm)) usedGlobal.Add(sNorm);
        var cNorm = KeymapHelper.NormalizeChord(_cfg.Settings.CaptureHotkey);
        if (!string.IsNullOrEmpty(cNorm)) usedGlobal.Add(cNorm);

        int idx = 0;
        foreach (var lay in layouts)
        {
            if (string.IsNullOrWhiteSpace(lay.Id)) continue;
            var key = "layout:" + lay.Id;
            if (!keymap.TryGetValue(key, out var chord) || string.IsNullOrWhiteSpace(chord))
            {
                _layoutHotkeyStatuses[lay.Id] = "off";
                continue;
            }
            var norm = KeymapHelper.NormalizeChord(chord);
            if (!KeymapHelper.TryParseHotkey(chord, out uint mods, out uint vk))
            {
                _layoutHotkeyStatuses[lay.Id] = "invalid";
                continue;
            }
            if (!usedGlobal.Add(norm))
            {
                _layoutHotkeyStatuses[lay.Id] = "conflict";
                continue;
            }
            int hkId = LayoutHotkeyBaseId + idx++;
            if (Native.RegisterHotKey(_hwnd, hkId, mods | Native.MOD_NOREPEAT, vk))
            {
                _layoutHotkeys[hkId] = lay.Id;
                _layoutHotkeyStatuses[lay.Id] = "ok";
            }
            else
            {
                _layoutHotkeyStatuses[lay.Id] = "in-use";
            }
        }
    }

    private static void SetAutostart(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key is null) return;
            if (on) key.SetValue("Elauncher", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("Elauncher", false);
        }
        catch (Exception ex) { Log.Error("autostart", ex); }
    }

    // ================================================================== tray

    private void BuildTray()
    {
        System.Drawing.Icon? icon = null;
        try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = BrandName,
            Visible = true,
        };
        var menu = new System.Windows.Forms.ContextMenuStrip
        {
            Renderer = new System.Windows.Forms.ToolStripProfessionalRenderer(new DarkColors()),
            BackColor = System.Drawing.Color.FromArgb(18, 20, 25),
            ForeColor = System.Drawing.Color.FromArgb(233, 230, 223),
            ShowImageMargin = false,
        };
        menu.Opening += (_, _) => RebuildTrayMenu(menu);
        _tray.ContextMenuStrip = menu;
        _tray.BalloonTipClicked += (_, _) =>
        {
            Summon();
            if (_balloonAction == "appUpdate") Post("openView", new { view = "settings", tab = "updates" });
            else if (_balloonAction == "pkgUpdates") Post("openView", new { view = "updates", scan = false });
            else Post("openImport", new { });
        };
        _tray.MouseUp += (_, a) =>
        {
            if (a.Button != System.Windows.Forms.MouseButtons.Left) return;
            // clicking the tray icon blurs (and so hides) the window first — don't instantly re-show it
            if (IsVisible) HideLauncher();
            else if ((DateTime.UtcNow - _hiddenAt).TotalMilliseconds > 350) Summon();
        };
    }

    private void ShowTrayBalloon(string title, string text, string action)
    {
        if (_tray is null) return;
        _balloonAction = action;
        _tray.BalloonTipTitle = title;
        _tray.BalloonTipText = text;
        _tray.ShowBalloonTip(5000);
    }

    private void RebuildTrayMenu(System.Windows.Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.RightToLeft = _cfg.Settings.Language == "ar" ? System.Windows.Forms.RightToLeft.Yes : System.Windows.Forms.RightToLeft.No;
        var open = new System.Windows.Forms.ToolStripMenuItem(L($"Open {BrandName}   ", $"فتح {BrandName}   ") + _cfg.Settings.Hotkey.Replace("Key", ""))
        {
            Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold),
        };
        open.Click += (_, _) => Summon();
        menu.Items.Add(open);
        if (_pendingUpdate is { } pu)
        {
            var inst = new System.Windows.Forms.ToolStripMenuItem(_updateReady
                ? L($"Restart to update to {pu.Version}", $"إعادة التشغيل للتحديث إلى {pu.Version}")
                : L($"{BrandName} {pu.Version} is available…", $"يتوفر {BrandName} {pu.Version}…"));
            inst.Click += (_, _) =>
            {
                if (_updateReady) { _ = InstallUpdate(); return; }
                Summon();
                Post("openView", new { view = "settings", tab = "updates" });
            };
            menu.Items.Add(inst);
        }
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        long Score(AppEntry a) => _cfg.Usage.TryGetValue(a.Id, out var u) ? u.Last : 0;
        var pinned = _cfg.Apps.Where(a => a.Pinned).OrderByDescending(Score).Take(14).ToList();
        var list = pinned.Count > 0 ? pinned : _cfg.Apps.OrderByDescending(Score).Take(6).ToList();
        foreach (var a in list)
        {
            var id = a.Id;
            var item = new System.Windows.Forms.ToolStripMenuItem(a.Name);
            item.Click += (_, _) => _ = LaunchChecked(id, false, false);
            menu.Items.Add(item);
        }
        if (list.Count > 0) menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var layouts = (_cfg.Settings.Layouts ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Id) && !string.IsNullOrWhiteSpace(l.Name)).ToList();
        if (layouts.Count > 0)
        {
            var layMenu = new System.Windows.Forms.ToolStripMenuItem(L("Snap window layout", "ترتيب النوافذ"));
            foreach (var lay in layouts)
            {
                var lid = lay.Id;
                var li = new System.Windows.Forms.ToolStripMenuItem(lay.Name);
                li.Click += (_, _) => _ = SnapSavedLayout(lid);
                layMenu.DropDownItems.Add(li);
            }
            menu.Items.Add(layMenu);
        }

        var icons = new System.Windows.Forms.ToolStripMenuItem(Desktop.IconsVisible() ? L("Hide desktop icons", "إخفاء أيقونات سطح المكتب") : L("Show desktop icons", "إظهار أيقونات سطح المكتب"));
        icons.Click += (_, _) => ToggleDesktopIcons();
        menu.Items.Add(icons);
        var tidy = new System.Windows.Forms.ToolStripMenuItem(L("Tidy desktop…", "تنظيم سطح المكتب…"));
        tidy.Click += (_, _) => { Summon(); Post("openImport", new { }); };
        menu.Items.Add(tidy);
        var pkgPending = _modules.Get<Modules.Updater.SetupUpdater>("updater")?.LastPendingCount ?? 0;
        var checkUpdates = new System.Windows.Forms.ToolStripMenuItem(
            pkgPending > 0 ? L($"Check for updates ({pkgPending} pending)…", $"البحث عن تحديثات ({pkgPending} معلّقة)…") : L("Check for updates…", "البحث عن تحديثات…"));
        checkUpdates.Click += (_, _) => { Summon(); Post("openView", new { view = "updates", scan = true }); };
        menu.Items.Add(checkUpdates);
        var wuShield = new System.Windows.Forms.ToolStripMenuItem(L("Windows Update Shield", "درع تحديث Windows"));
        wuShield.Click += (_, _) => { Summon(); Post("openWuShield", new { }); };
        menu.Items.Add(wuShield);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var auto = new System.Windows.Forms.ToolStripMenuItem(L("Start with Windows", "التشغيل مع Windows")) { Checked = _cfg.Settings.StartWithWindows };
        auto.Click += (_, _) =>
        {
            _cfg.Settings.StartWithWindows = !_cfg.Settings.StartWithWindows;
            SetAutostart(_cfg.Settings.StartWithWindows);
            ScheduleSave();
            Post("settingsChanged", _cfg.Settings);
        };
        menu.Items.Add(auto);

        var cfgDir = new System.Windows.Forms.ToolStripMenuItem(L("Open config folder", "فتح مجلد الإعدادات"));
        cfgDir.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Store.Dir}\"") { UseShellExecute = true });
        menu.Items.Add(cfgDir);

        var feedbackItem = new System.Windows.Forms.ToolStripMenuItem(L("Send feedback…", "إرسال ملاحظات…"));
        feedbackItem.Click += (_, _) => { Summon(); Post("openFeedback", new { }); };
        menu.Items.Add(feedbackItem);

        var starItem = new System.Windows.Forms.ToolStripMenuItem(L("★ Star on GitHub", "★ نجمة على GitHub"));
        starItem.Click += (_, _) => OpenExternalUrl(GithubLinks.RepoUrl);
        menu.Items.Add(starItem);

        var close = new System.Windows.Forms.ToolStripMenuItem(L("Close button does", "زر الإغلاق"));
        foreach (var (id, en, ar) in new[] { ("tray", "Hide in the tray", "الإخفاء في شريط النظام"), ("minimize", "Minimize to the taskbar", "التصغير إلى شريط المهام"), ("quit", "Quit", "الإنهاء"), ("ask", "Ask every time", "السؤال كل مرة") })
        {
            var choice = new System.Windows.Forms.ToolStripMenuItem(L(en, ar)) { Checked = _cfg.Settings.CloseAction == id };
            choice.Click += (_, _) => { _cfg.Settings.CloseAction = id; ScheduleSave(); Post("settingsChanged", _cfg.Settings); };
            close.DropDownItems.Add(choice);
        }
        menu.Items.Add(close);

        var quit = new System.Windows.Forms.ToolStripMenuItem(L("Quit", "إنهاء"));
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);
    }

    private sealed class DarkColors : System.Windows.Forms.ProfessionalColorTable
    {
        private static readonly System.Drawing.Color Bg = System.Drawing.Color.FromArgb(18, 20, 25);
        private static readonly System.Drawing.Color Hi = System.Drawing.Color.FromArgb(34, 38, 47);
        private static readonly System.Drawing.Color Line = System.Drawing.Color.FromArgb(42, 46, 56);
        public override System.Drawing.Color ToolStripDropDownBackground => Bg;
        public override System.Drawing.Color MenuBorder => Line;
        public override System.Drawing.Color MenuItemBorder => Hi;
        public override System.Drawing.Color MenuItemSelected => Hi;
        public override System.Drawing.Color ImageMarginGradientBegin => Bg;
        public override System.Drawing.Color ImageMarginGradientMiddle => Bg;
        public override System.Drawing.Color ImageMarginGradientEnd => Bg;
        public override System.Drawing.Color SeparatorDark => Line;
        public override System.Drawing.Color SeparatorLight => Line;
    }
}

