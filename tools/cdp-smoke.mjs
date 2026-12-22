import fs from "node:fs";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";
import { createRequire } from "node:module";
import { fileURLToPath, pathToFileURL } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");

function parseArgs(argv) {
  const out = {
    exe: path.join(rootDir, "dist", "Elauncher.exe"),
    outDir: path.join(rootDir, "tests", "artifacts"),
    port: 9333,
  };
  for (let i = 2; i < argv.length; i++) {
    if (argv[i] === "--exe" && argv[i + 1]) out.exe = path.resolve(argv[++i]);
    else if (argv[i] === "--out" && argv[i + 1]) out.outDir = path.resolve(argv[++i]);
    else if (argv[i] === "--port" && argv[i + 1]) out.port = Number(argv[++i]) || 9333;
  }
  return out;
}

async function loadPlaywright() {
  try {
    const mod = await import("playwright");
    const pw = mod.chromium ? mod : mod.default;
    if (pw && pw.chromium) return pw;
  } catch {}

  const candidates = [];
  const require = createRequire(import.meta.url);

  try {
    const res = process.platform === "win32"
      ? spawnSync("cmd.exe", ["/c", "npm", "root", "-g"], { encoding: "utf8" })
      : spawnSync("npm", ["root", "-g"], { encoding: "utf8" });
    if (res.status === 0 && res.stdout.trim()) {
      candidates.push(path.join(res.stdout.trim(), "playwright"));
    }
  } catch {}

  if (process.env.LOCALAPPDATA) {
    const npxRoot = path.join(process.env.LOCALAPPDATA, "npm-cache", "_npx");
    if (fs.existsSync(npxRoot)) {
      for (const entry of fs.readdirSync(npxRoot)) {
        candidates.push(path.join(npxRoot, entry, "node_modules", "playwright"));
      }
    }
  }

  for (const dir of candidates) {
    const pkgJson = path.join(dir, "package.json");
    if (!fs.existsSync(pkgJson)) continue;
    try {
      const resolved = require.resolve(dir);
      const mod = await import(pathToFileURL(resolved).href);
      const pw = mod.chromium ? mod : mod.default;
      if (pw && pw.chromium) return pw;
    } catch {
      const indexMjs = path.join(dir, "index.mjs");
      if (fs.existsSync(indexMjs)) {
        const mod = await import(pathToFileURL(indexMjs).href);
        const pw = mod.chromium ? mod : mod.default;
        if (pw && pw.chromium) return pw;
      }
    }
  }

  throw new Error("Could not locate 'playwright' module. Install via `npm i -D playwright` or cache with `npx --yes playwright --version`.");
}

function findAvailablePort(preferred) {
  return new Promise((resolve) => {
    const tryPort = (port, fallback) => {
      const srv = net.createServer();
      srv.unref();
      srv.on("error", () => {
        if (fallback) tryPort(0, false);
        else resolve(0);
      });
      srv.listen(port, "127.0.0.1", () => {
        const chosen = srv.address().port;
        srv.close(() => resolve(chosen));
      });
    };
    tryPort(preferred, true);
  });
}

async function waitForCdpReady(port, timeoutMs = 25000) {
  const start = Date.now();
  const url = `http://127.0.0.1:${port}/json/version`;
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (res.ok) {
        const data = await res.json();
        if (data && data.webSocketDebuggerUrl) return data;
      }
    } catch {}
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Timed out waiting for WebView2 CDP endpoint on port ${port}`);
}

async function findLauncherPage(browser, timeoutMs = 20000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    for (const ctx of browser.contexts()) {
      for (const page of ctx.pages()) {
        if (page.url().startsWith("https://elauncher.local/")) return page;
      }
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error("Timed out waiting for https://elauncher.local/ page in WebView2");
}

async function assertArabicUi(page, label) {
  const check = await page.evaluate(() => {
    const text = document.body.innerText || "";
    const easternDigits = text.match(/[\u0660-\u0669\u06F0-\u06F9]/g) || [];
    return {
      dir: document.documentElement.dir,
      lang: document.documentElement.lang,
      hasRtlClass: document.body.classList.contains("rtl"),
      easternDigits,
      overflowX: document.documentElement.scrollWidth - window.innerWidth,
    };
  });
  if (check.dir !== "rtl" || check.lang !== "ar" || !check.hasRtlClass) {
    throw new Error(`[${label}] Expected RTL Arabic UI, got ${JSON.stringify(check)}`);
  }
  if (check.easternDigits.length > 0) {
    throw new Error(`[${label}] Found non-Western digits in Arabic UI: ${check.easternDigits.join(",")}`);
  }
  if (check.overflowX > 4) {
    throw new Error(`[${label}] Horizontal overflow detected in RTL (${check.overflowX}px)`);
  }
}

async function assertLayoutHealthy(page, label) {
  const info = await page.evaluate(() => {
    const overflowX = document.documentElement.scrollWidth - window.innerWidth;
    const textLen = (document.body.innerText || "").trim().length;
    return { overflowX, textLen };
  });
  if (info.textLen === 0) {
    throw new Error(`[${label}] Rendered page body text is empty`);
  }
  if (info.overflowX > 4) {
    throw new Error(`[${label}] Horizontal overflow detected (${info.overflowX}px)`);
  }
}

function killPidTree(pid) {
  if (!pid) return;
  try {
    if (process.platform === "win32") {
      spawnSync("taskkill.exe", ["/PID", String(pid), "/T", "/F"], { stdio: "ignore" });
    } else {
      process.kill(pid, "SIGKILL");
    }
  } catch {}
}

async function waitForExit(child, timeoutMs = 4000) {
  if (!child || child.exitCode !== null) return true;
  return await new Promise((resolve) => {
    const timer = setTimeout(() => resolve(false), timeoutMs);
    child.once("exit", () => {
      clearTimeout(timer);
      resolve(true);
    });
  });
}

async function main() {
  const opts = parseArgs(process.argv);
  if (!fs.existsSync(opts.exe)) {
    throw new Error(`Launcher executable not found: ${opts.exe}`);
  }

  fs.mkdirSync(opts.outDir, { recursive: true });
  for (const old of fs.readdirSync(opts.outDir)) {
    if (old.endsWith(".png") || old === "cdp-report.json") {
      fs.rmSync(path.join(opts.outDir, old), { force: true });
    }
  }

  const { chromium } = await loadPlaywright();
  const port = await findAvailablePort(opts.port);
  const tempDataDir = fs.mkdtempSync(path.join(os.tmpdir(), "el-cdp-"));

  const consoleErrors = [];
  const pageErrors = [];
  const shots = [];

  let child = null;
  let browser = null;

  try {
    child = spawn(opts.exe, ["--devtools"], {
      env: {
        ...process.env,
        ELAUNCHER_DATA: tempDataDir,
        WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}`,
      },
      stdio: "ignore",
      windowsHide: false,
    });

    await waitForCdpReady(port);
    for (let attempt = 1; ; attempt++) {
      try {
        browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
        break;
      } catch (err) {
        if (attempt >= 3) throw err;
        await new Promise((r) => setTimeout(r, 400));
      }
    }
    const page = await findLauncherPage(browser);

    page.on("console", (msg) => {
      if (msg.type() === "error") {
        const loc = msg.location && msg.location();
        const url = loc && loc.url ? ` @ ${loc.url}` : "";
        consoleErrors.push(msg.text() + url);
      }
    });
    page.on("pageerror", (err) => {
      pageErrors.push(String(err));
    });

    await page.waitForFunction(() => Boolean(window.EL && window.EL.state && window.EL.state.cfg), null, { timeout: 15000 });
    const uninstallReady = await page.evaluate(() => Boolean(window.EL && window.EL.views && window.EL.views.uninstall));
    if (!uninstallReady) {
      throw new Error("EL.views.uninstall failed to register on boot (check ui/uninstall.js syntax/registration).");
    }

    // Keep window pinned open during automation so blur does not hide it.
    await page.evaluate(() => {
      if (window.EL && window.EL.state) {
        window.EL.state.keepOpen = true;
        window.EL.send("keepOpen", { on: true });
      }
    });

    // 1. Setup Wizard (Fresh profile starts with SetupDone=false)
    await page.waitForSelector("#wizardHost:not([hidden]) .wiz-shell", { timeout: 15000 });
    await page.waitForTimeout(250);
    await assertLayoutHealthy(page, "wizard-en");
    const wizEnPath = path.join(opts.outDir, "wizard-en.png");
    await page.screenshot({ path: wizEnPath });
    shots.push("wizard-en.png");

    await page.click('[data-wiz-lang="ar"]');
    await page.waitForTimeout(250);
    await assertArabicUi(page, "wizard-ar");
    const wizArPath = path.join(opts.outDir, "wizard-ar.png");
    await page.screenshot({ path: wizArPath });
    shots.push("wizard-ar.png");

    // Switch back to English and finish/skip wizard into main UI
    await page.click('[data-wiz-lang="en"]');
    await page.waitForTimeout(150);
    await page.click("#wiz-skip-all");
    await page.waitForFunction(() => {
      const h = document.querySelector("#wizardHost");
      return Boolean(h && h.hidden === true);
    }, null, { timeout: 10000 });
    await page.waitForSelector("#rail .tab", { timeout: 10000 });

    // Verify sidebar button styling reset (no browser default borders or grey button fills)
    const railCssCheck = await page.evaluate(() => {
      const inactiveTab = document.querySelector("#rail .tab:not(.active)");
      const activeTab = document.querySelector("#rail .tab.active");
      if (!inactiveTab || !activeTab) return { ok: false, reason: "missing tabs" };
      const st = getComputedStyle(inactiveTab);
      return {
        ok: st.borderTopWidth === "0px" && st.borderRightWidth === "0px" && st.borderBottomWidth === "0px" && st.backgroundColor === "rgba(0, 0, 0, 0)",
        borderTopWidth: st.borderTopWidth,
        borderRightWidth: st.borderRightWidth,
        borderBottomWidth: st.borderBottomWidth,
        backgroundColor: st.backgroundColor,
      };
    });
    if (!railCssCheck.ok) {
      throw new Error(`Sidebar .tab reset regression detected: ${JSON.stringify(railCssCheck)}`);
    }

    // 2. Main views across Amber Terminal, Graphite, and Paper themes
    const themes = ["amber-terminal", "graphite", "paper"];
    const views = ["home", "all", "scanner", "updates", "ai", "organize", "settings"];

    for (const themeId of themes) {
      await page.evaluate((preset) => {
        const s = window.EL.state.cfg.settings;
        s.theme = s.theme || {};
        s.theme.preset = preset;
        s.theme.accentHex = "";
        if (preset === "graphite") s.accent = "cyan";
        else s.accent = "amber";
        if (window.EL.themes && window.EL.themes.applyTheme) {
          window.EL.themes.applyTheme(s);
        }
        window.EL.render();
      }, themeId);
      await page.waitForTimeout(150);

      for (const viewId of views) {
        await page.evaluate(() => {
          const back = document.querySelector("#set-back");
          if (back) back.click();
        });
        await page.click(`#rail .tab[data-view="${viewId}"]`);
        await page.waitForTimeout(viewId === "scanner" || viewId === "updates" ? 900 : 250);
        await assertLayoutHealthy(page, `${themeId}-${viewId}`);
        const file = `${themeId}-${viewId}.png`;
        await page.screenshot({ path: path.join(opts.outDir, file) });
        shots.push(file);

        if (themeId === "amber-terminal" && viewId === "settings") {
          await page.click('#set-tab-appearance');
          await page.waitForSelector("#set-sidebar", { timeout: 5000 });
          await page.waitForTimeout(150);
          await page.evaluate(() => {
            const sb = document.querySelector("#set-sidebar");
            if (sb) sb.scrollIntoView({ block: "start" });
          });
          await page.waitForTimeout(150);
          await assertLayoutHealthy(page, "amber-terminal-appearance-sidebar");
          await page.screenshot({ path: path.join(opts.outDir, "amber-terminal-appearance-sidebar.png") });
          shots.push("amber-terminal-appearance-sidebar.png");

          await page.click('[data-set-rail-style="pills"]');
          await page.waitForTimeout(100);
          const pillState = await page.evaluate(() => document.documentElement.dataset.railStyle);
          if (pillState !== "pills") throw new Error(`Expected railStyle=pills, got ${pillState}`);
          await page.click('[data-set-rail-style="flat"]');
          await page.waitForTimeout(100);
        }
      }

      // Close full-page settings before opening next views or themes
      await page.evaluate(() => {
        const back = document.querySelector("#set-back");
        if (back) back.click();
      });
      await page.waitForTimeout(150);

      // WU Shield popover
      await page.evaluate(() => {
        if (window.EL.views.wushield) window.EL.views.wushield.openModal();
      });
      await page.waitForSelector("#wu-modal-content .wu-body", { timeout: 15000 });
      await page.waitForTimeout(250);
      await assertLayoutHealthy(page, `${themeId}-wushield`);
      const wuFile = `${themeId}-wushield.png`;
      await page.screenshot({ path: path.join(opts.outDir, wuFile) });
      shots.push(wuFile);
      await page.click('#overlay [data-close]');
      await page.waitForTimeout(150);
    }

    // 2b. Feedback modal & GitHub star status bar chips
    await page.click("#feedbackChip");
    await page.waitForSelector("#fb-modal #fb-submit", { timeout: 10000 });
    await page.waitForTimeout(150);
    await assertLayoutHealthy(page, "feedback-modal");
    await page.screenshot({ path: path.join(opts.outDir, "feedback.png") });
    shots.push("feedback.png");
    await page.click('#fb-modal [data-close]');
    await page.waitForTimeout(150);

    // 2c. Scan PC -> Clean Uninstall & Startup Apps modals
    await page.evaluate(() => {
      const s = window.EL.state.cfg.settings;
      s.theme = s.theme || {};
      s.theme.preset = "amber-terminal";
      s.accent = "amber";
      if (window.EL.themes && window.EL.themes.applyTheme) {
        window.EL.themes.applyTheme(s);
      }
      window.EL.render();
    });
    await page.click('#rail .tab[data-view="scanner"]');
    await page.waitForSelector("#sc-startup-open", { timeout: 10000 });
    await page.waitForSelector("[data-sc-uninst]", { timeout: 20000 });
    await page.click("[data-sc-uninst]");
    await page.waitForSelector("#un-clean", { timeout: 20000 });
    await page.waitForSelector("#un-rescan", { timeout: 20000 });
    await page.waitForTimeout(200);
    await assertLayoutHealthy(page, "clean-uninstall");
    await page.screenshot({ path: path.join(opts.outDir, "clean-uninstall.png") });
    shots.push("clean-uninstall.png");
    await page.click("#un-x");
    await page.waitForFunction(() => {
      const ov = document.querySelector("#overlay");
      return Boolean(ov && ov.hidden === true);
    }, null, { timeout: 5000 });

    await page.click("#sc-startup-open");
    await page.waitForSelector("#sm-x", { timeout: 10000 });
    await page.waitForSelector("#sm-refresh:not([disabled])", { timeout: 15000 });
    await page.waitForTimeout(150);
    await assertLayoutHealthy(page, "startup-apps");
    await page.click("#sm-x");
    await page.waitForFunction(() => {
      const ov = document.querySelector("#overlay");
      return Boolean(ov && ov.hidden === true);
    }, null, { timeout: 5000 });

    // 3. Arabic RTL main views (Home + Settings) on Amber Terminal
    await page.evaluate(() => {
      const back = document.querySelector("#set-back");
      if (back) back.click();
      const s = window.EL.state.cfg.settings;
      s.theme.preset = "amber-terminal";
      s.accent = "amber";
      s.language = "ar";
      if (window.EL.themes && window.EL.themes.applyTheme) {
        window.EL.themes.applyTheme(s);
      }
      window.EL.render();
    });

    await page.click('#rail .tab[data-view="home"]');
    await page.waitForTimeout(250);
    await assertArabicUi(page, "ar-home");
    await page.screenshot({ path: path.join(opts.outDir, "ar-home.png") });
    shots.push("ar-home.png");

    await page.click('#rail .tab[data-view="settings"]');
    await page.waitForTimeout(250);
    await assertArabicUi(page, "ar-settings");
    await page.screenshot({ path: path.join(opts.outDir, "ar-settings.png") });
    shots.push("ar-settings.png");

    if (consoleErrors.length > 0 || pageErrors.length > 0) {
      throw new Error(
        `Console/page errors detected:\nconsole: ${JSON.stringify(consoleErrors)}\npage: ${JSON.stringify(pageErrors)}`
      );
    }

    // Ask the launcher to quit cleanly via its bridge, then close CDP.
    const pid = child.pid;
    try {
      await page.evaluate(() => {
        if (window.EL && window.EL.send) window.EL.send("quit", {});
      });
    } catch {}
    await browser.close().catch(() => {});
    browser = null;

    const exitedCleanly = await waitForExit(child, 5000);
    if (!exitedCleanly) {
      killPidTree(pid);
    }

    const report = {
      ok: true,
      port,
      pid,
      exitedCleanly,
      screenshotCount: shots.length,
      screenshots: shots,
      consoleErrors,
      pageErrors,
    };
    fs.writeFileSync(path.join(opts.outDir, "cdp-report.json"), JSON.stringify(report, null, 2));
    console.log(`OK: CDP smoke passed (${shots.length} screenshots, 0 console/page errors, cleanExit=${exitedCleanly}).`);
  } finally {
    if (browser) await browser.close().catch(() => {});
    if (child && child.exitCode === null) killPidTree(child.pid);
    try {
      fs.rmSync(tempDataDir, { recursive: true, force: true });
    } catch {}
  }
}

main().catch((err) => {
  console.error("CDP SMOKE FAILED:", err && err.stack ? err.stack : err);
  process.exit(1);
});
