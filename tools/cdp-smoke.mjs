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
    engine: "",   // optional: a real kl.exe for the workspace builder part (it only runs `kl onboard`)
  };
  for (let i = 2; i < argv.length; i++) {
    if (argv[i] === "--exe" && argv[i + 1]) out.exe = path.resolve(argv[++i]);
    else if (argv[i] === "--out" && argv[i + 1]) out.outDir = path.resolve(argv[++i]);
    else if (argv[i] === "--engine" && argv[i + 1]) out.engine = path.resolve(argv[++i]);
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

// Lists English left in the Arabic UI. Skips what is data, not text: names, notes, paths, IDs, keys and code.
const DATA = "kbd,code,pre,script,style,datalist,bdi,#wordmark,.railfoot,.nm,.nt,.pn,.pp,.gn,.gl,.in-name,.in-sub,.fb-diag,#gpuChip,.sc-row,.up-row,.wiz-pill,.up-ver,[data-set-lang],[data-up-menu],[data-up-allow]";
const NAMES = /\b(?:Elauncher|VS Revo Group|Revo Uninstaller|Kinlink|Windows|Microsoft|WebView2|GitHub|Steam|Epic|VPN|rustup|TcNo|Ollama|LM Studio|OpenAI|Claude Code|Codex|Gemini|Antigravity|Defender|DPAPI|[Ww]in[Gg]et|Chocolatey|Scoop|Cargo|Astral|[Tt]opgrade(?:-rs)?|Everything|onedrive|python|p?npm|pip|Windows Update|Win|Mica|Acrylic|Markdown|Wi-Fi|Bluetooth|Home|Pro|Enterprise|Core|EditionID|WindowsUpdateClient|wuauserv|UsoSvc|WaaSMedicSvc|SHA-256|GPU|CPU|CLIs?|MCP|API|HTTP|URL|UAC|RTL|PATH|JSON|Ctrl|Alt|Shift|Enter|Esc|Space|Comma|Click)\b|\S*[\\/%@:]\S*|\S+\.\w+|\.reg|-\w+/g;
async function leftoverEnglish(page) {
  return page.evaluate(([skip, names]) => {
    const re = new RegExp(names, "g"), found = new Set();
    const check = (text) => { if (/[A-Za-z]{3,}/.test(String(text || "").replace(re, " "))) found.add(text.trim().slice(0, 120)); };
    const shown = (el) => el && el.offsetParent !== null && !el.closest(skip);
    const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (walk.nextNode()) if (shown(walk.currentNode.parentElement)) check(walk.currentNode.data);
    for (const attr of ["title", "aria-label", "placeholder"]) {
      for (const el of document.querySelectorAll(`[${attr}]`)) if (shown(el) && !el.closest(".card,.poster,input")) check(el.getAttribute(attr));
    }
    return [...found];
  }, [DATA, NAMES.source]);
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

// A pretend Kinlink inside the temp data folder. Its home and cliPath overrides keep the launcher away from
// any real profile or daemon on this PC.
function installStubKinlink(dataDir, engine) {
  const home = path.join(dataDir, "kinlink-home");
  const bin = path.join(dataDir, "kinlink-bin");
  fs.mkdirSync(home, { recursive: true });
  fs.mkdirSync(bin, { recursive: true });
  fs.writeFileSync(path.join(home, "pipe"), "stub");
  const cli = path.join(bin, "kl.cmd");
  fs.writeFileSync(cli, `@node "${path.join(rootDir, "tests", "fixtures", "kl-stub.mjs")}" %*\r\n`);
  fs.writeFileSync(path.join(dataDir, "config.json"), JSON.stringify({
    version: 2,
    apps: [],
    // as 2.1.0 left it: the old default is switched off and explained once
    settings: { updater: { preventAutoLaunch: true }, onboardCliPath: engine, modules: { kinlink: { enabled: false, values: { home, cliPath: cli } } } },
  }));
  return {
    cli,
    reply: (value) => fs.writeFileSync(path.join(home, "stub.json"), JSON.stringify(value)),
    calls: () => (fs.existsSync(path.join(home, "calls.log")) ? fs.readFileSync(path.join(home, "calls.log"), "utf8").trim().split("\n") : []),
  };
}

const TILE_FULL = {
  v: 1, sharing: true, availability: "available", back: null,
  friendsOnline: [{ alias: "beta" }, { alias: "نورة" }], friendsTotal: 3,
  pending: { count: 3, items: [{ kind: "approval", screen: "decisions" }, { kind: "approval", screen: "decisions" }, { kind: "pairing", screen: "friends" }] },
  projects: { active: 2, batonMine: 1 }, update: "0.7.1",
};
const KINLINK_STATES = {
  full: { tile: TILE_FULL },
  basic: { tile: { v: 1, sharing: false, availability: "busy", back: "14:30", pending: { count: 2 } } },
  closed: { error: "The system cannot find the file specified. (os error 2)" },
  error: { error: "All pipe instances are busy. (os error 231)" },
};

async function setLook(page, preset, language) {
  await page.evaluate(([p, l]) => {
    const s = window.EL.state.cfg.settings;
    s.theme = s.theme || {};
    s.theme.preset = p;
    s.accent = "amber";
    s.language = l;
    window.EL.themes.applyTheme(s);
    window.EL.views.wizard.applyDirectionAndTheme();
    window.EL.render();
  }, [preset, language]);
}

// The window's Mica backdrop is not part of the page, so a page screenshot of our see-through theme comes out
// see-through as well. For the capture only, paint the plain colour Windows uses for that backdrop behind the page.
const BACKDROP = `html.glass { background: #202020 !important; } html.glass[data-scheme="light"] { background: #f3f3f3 !important; }`;

// Saves a screenshot and fails if any pixel is not fully opaque: a viewer would show its own background through it.
// Taken through the debugger: Playwright's own screenshot applies the window's zoom twice and cuts off the right side.
async function saveScreenshot(page, options) {
  await page.evaluate((css) => new Promise((done) => {
    const el = Object.assign(document.createElement("style"), { id: "shot-backdrop", textContent: css });
    document.head.appendChild(el);
    requestAnimationFrame(() => requestAnimationFrame(done));
  }), BACKDROP);
  const session = await page.context().newCDPSession(page);
  const png = Buffer.from((await session.send("Page.captureScreenshot", { format: "png" })).data, "base64");
  await session.detach();
  await page.evaluate(() => document.querySelector("#shot-backdrop").remove());
  fs.writeFileSync(options.path, png);
  const alpha = await page.evaluate(async (base64) => {
    const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
    const image = await createImageBitmap(new Blob([bytes], { type: "image/png" }));
    const canvas = new OffscreenCanvas(image.width, image.height).getContext("2d");
    canvas.drawImage(image, 0, 0);
    const { data } = canvas.getImageData(0, 0, image.width, image.height);
    let lowest = 255;
    for (let i = 3; i < data.length; i += 4) if (data[i] < lowest) lowest = data[i];
    return lowest;
  }, png.toString("base64"));
  if (alpha < 255) throw new Error(`${path.basename(options.path)} is see-through (lowest alpha ${alpha})`);
  return png;
}

// Walks the workspace builder: questions, "other" text, pipeline layout, plan, apply, health, undo.
async function runWorkspaceBuilder(page, root, shoot) {
  await page.click('[data-wiz-step="5"]');
  await page.click("#wiz-ob-load", { timeout: 15000 });
  await page.waitForSelector("#wiz-ob-plan", { timeout: 15000 });

  await page.click('[data-ob-q="work"][data-ob-c="other"]');
  await page.click('[data-ob-q="layout"][data-ob-c="pipeline"]');
  await page.click('[data-ob-q="budget"][data-ob-c="strict"]');
  await page.click("#wiz-ob-plan");
  await page.waitForSelector(".wiz-q-err");
  const missing = await page.$$eval(".wiz-q-err", (n) => n.length);
  if (missing !== 2) throw new Error(`Workspace builder should flag the folder and the empty text, flagged ${missing}`);
  await shoot("wizard-workspace-questions");

  await page.fill("#wiz-ob-root", root);
  await page.fill('[data-ob-text="workText"]', "Garden plans");
  await page.click("#wiz-ob-plan");
  await page.waitForSelector("#wiz-ob-apply", { timeout: 15000 });
  if ((await page.$$eval(".ob-stages li", (n) => n.length)) < 4) throw new Error("Plan preview shows no pipeline stages");
  if (fs.existsSync(root)) throw new Error("Preview wrote to the workspace folder");
  await shoot("wizard-workspace-plan");

  await page.click("#wiz-ob-apply");
  await page.waitForSelector("#wiz-ob-undo", { timeout: 20000 });
  if (!fs.existsSync(path.join(root, "AGENTS.md"))) throw new Error("Apply created no AGENTS.md");
  fs.rmSync(path.join(root, "memory"), { recursive: true, force: true });
  await page.click("#wiz-ob-health");
  await page.waitForSelector("#wiz-ob-fix", { timeout: 15000 });
  await shoot("wizard-workspace-health");
  await page.click("#wiz-ob-fix");
  await page.waitForFunction(() => /100/.test((document.querySelector(".ob-health b") || {}).textContent || ""), null, { timeout: 15000 });

  await page.click("#wiz-ob-undo");
  await page.waitForFunction(() => !document.querySelector("#wiz-ob-undo") && document.querySelector("#wiz-ob-outcome .wiz-card-info"), null, { timeout: 15000 });
  if (fs.existsSync(path.join(root, "AGENTS.md"))) throw new Error("Undo left AGENTS.md behind");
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

// What happened and when. Printed and saved only when the test fails.
const events = [];
function note(what) { events.push(`${new Date().toISOString().slice(11, 23)}  ${what}`); }

function watchConnection(browser, page, name) {
  browser.on("disconnected", () => note(`${name}: debugger disconnected`));
  page.on("close", () => note(`${name}: page closed`));
  page.on("crash", () => note(`${name}: page crashed`));
}

function launcherProcesses(dataDir, appPid) {
  const query = `Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -eq ${appPid} -or ($_.Name -eq 'msedgewebview2.exe' -and $_.CommandLine -like '*${path.basename(dataDir)}*') } |
    ForEach-Object { "$($_.ProcessId) $($_.Name) $(if ($_.CommandLine -match '--type=([\\w-]+)') { $Matches[1] } elseif ($_.Name -eq 'msedgewebview2.exe') { 'browser' }) started $($_.CreationDate.ToString('HH:mm:ss'))" }`;
  const out = spawnSync("powershell.exe", ["-NoProfile", "-Command", query], { encoding: "utf8", timeout: 20000 });
  return (out.stdout || "").trim().split(/\r?\n/).filter(Boolean);
}

// Runs before the launcher is ended and its temp folder is removed. The app's log also names WebView2 process failures.
function saveEvidence(outDir, dataDir, child, err) {
  const dir = path.join(outDir, "failure");
  fs.rmSync(dir, { recursive: true, force: true });
  fs.mkdirSync(dir, { recursive: true });
  const alive = child ? launcherProcesses(dataDir, child.pid) : [];
  const app = !child ? "never started" : child.exitCode !== null || child.signalCode ? `ended, exit code ${child.exitCode} ${child.signalCode || ""}` : `running, PID ${child.pid}`;
  for (const name of ["launcher.log", "logs", "config.json", "webview/EBWebView/Crashpad/reports"]) {
    try { fs.cpSync(path.join(dataDir, name), path.join(dir, path.basename(name)), { recursive: true }); } catch {}
  }
  let log = "";
  try { log = fs.readFileSync(path.join(dataDir, "launcher.log"), "utf8").trim(); } catch {}
  const text = [`${err && err.stack}`, "", `App: ${app}`, "Processes:", ...alive.map((x) => `  ${x}`), "Events:", ...events.map((x) => `  ${x}`), "launcher.log:", log].join("\n");
  fs.writeFileSync(path.join(dir, "evidence.txt"), text + "\n");
  console.error(`Evidence saved in ${dir}\n${text}\n`);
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

  const kinlink = installStubKinlink(tempDataDir, opts.engine);
  kinlink.reply(KINLINK_STATES.full);

  const consoleErrors = [];
  const pageErrors = [];
  const shots = [];

  let child = null;
  let browser = null;
  let page = null;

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
    note(`app started, PID ${child.pid}`);
    child.on("exit", (code, signal) => note(`app ended, exit code ${code} ${signal || ""}`));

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
    page = await findLauncherPage(browser);
    watchConnection(browser, page, "first connection");

    page.screenshot = (options) => saveScreenshot(page, options);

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

    // 1b. Workspace builder, Arabic first and then English
    const shootWizard = (lang) => async (name) => {
      await page.waitForTimeout(200);
      if (lang === "ar") await assertArabicUi(page, name);
      else await assertLayoutHealthy(page, name);
      await page.screenshot({ path: path.join(opts.outDir, `${name}-${lang}.png`) });
      shots.push(`${name}-${lang}.png`);
    };
    const wsBase = fs.realpathSync.native(tempDataDir);
    await runWorkspaceBuilder(page, path.join(wsBase, "workspace-ar"), shootWizard("ar"));
    await page.click('[data-wiz-step="0"]');
    await page.click('[data-wiz-lang="en"]');
    await page.evaluate(() => window.EL.views.wizard.open());
    await page.click('[data-wiz-step="5"]');
    await page.waitForSelector("#wiz-ob-plan", { timeout: 15000 });
    await shootWizard("en")("wizard-workspace-answers");
    await page.click('[data-wiz-step="0"]');

    // Switch back to English and finish/skip wizard into main UI
    await page.click('[data-wiz-lang="en"]');
    await page.waitForTimeout(150);
    await page.click("#wiz-skip-all");
    await page.waitForFunction(() => {
      const h = document.querySelector("#wizardHost");
      return Boolean(h && h.hidden === true);
    }, null, { timeout: 10000 });
    await page.waitForSelector("#rail .tab", { timeout: 10000 });

    // 1c. Kinlink tile: it must appear on Home by itself, then hold up in every state, language and scheme.
    await page.waitForSelector('.kl-tile[data-kl-state="full"]', { timeout: 30000 });
    for (const [preset, scheme] of [["amber-terminal", "dark"], ["paper", "light"]]) {
      for (const lang of ["en", "ar"]) {
        await setLook(page, preset, lang);
        for (const [state, reply] of Object.entries(KINLINK_STATES)) {
          kinlink.reply(reply);
          await page.waitForFunction((want) => {
            const tile = document.querySelector(".kl-tile");
            if (tile && tile.dataset.klState === want) return true;
            window.EL.mod("kinlink", "status", {});
            return false;
          }, state, { timeout: 15000, polling: 300 });
          await page.waitForTimeout(150);
          const label = `kinlink-${state}-${lang}-${scheme}`;
          if (lang === "ar") await assertArabicUi(page, label);
          else await assertLayoutHealthy(page, label);
          await page.screenshot({ path: path.join(opts.outDir, `${label}.png`) });
          shots.push(`${label}.png`);
        }
      }
    }
    await setLook(page, "amber-terminal", "en");
    const klCalls = new Set(kinlink.calls());
    if ([...klCalls].some((c) => c !== "tile")) throw new Error(`Kinlink that answers tile v1 was asked for more: ${[...klCalls]}`);

    // Not installed: no tile, one quiet line in Settings. (Skipped where a real Kinlink would take over.)
    if (!fs.existsSync(path.join(process.env.LOCALAPPDATA || "", "Programs", "Kinlink", "kl.exe"))) {
      fs.renameSync(kinlink.cli, kinlink.cli + ".off");
      await page.evaluate(() => window.EL.mod("kinlink", "status", {}));
      await page.waitForFunction(() => !document.querySelector(".kl-tile"), null, { timeout: 15000 });
      for (const [preset, scheme, lang] of [["amber-terminal", "dark", "en"], ["paper", "light", "ar"]]) {
        await setLook(page, preset, lang);
        await page.click('#rail .tab[data-view="settings"]');
        await page.click("#set-tab-modules");
        await page.waitForTimeout(300);
        const text = await page.evaluate(() => {
          const row = document.querySelector('[data-set-mod="kinlink"]').closest(".set");
          row.scrollIntoView({ block: "center" });
          return row.innerText;
        });
        if (!/not installed|غير مثبّت/.test(text)) throw new Error(`Settings does not say Kinlink is missing: ${text}`);
        const label = `kinlink-absent-${lang}-${scheme}`;
        await page.screenshot({ path: path.join(opts.outDir, `${label}.png`) });
        shots.push(`${label}.png`);
        await page.click("#set-back");
      }
      fs.renameSync(kinlink.cli + ".off", kinlink.cli);
      await setLook(page, "amber-terminal", "en");
    }
    kinlink.reply(KINLINK_STATES.full);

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
    await page.waitForSelector("[data-sc-uninst]", { timeout: 20000 });
    await page.click("[data-sc-uninst]");
    await page.waitForSelector("#un-clean, #un-confirm", { timeout: 20000 });
    if (await page.$("#un-confirm")) {   // the first program on this PC has another name or place than its uninstall entry
      await assertLayoutHealthy(page, "clean-uninstall-confirm");
      await page.click("#un-confirm");
      await page.waitForSelector("#un-clean", { timeout: 20000 });
    }
    await page.waitForSelector("#un-rescan", { timeout: 20000 });
    await page.waitForTimeout(200);
    await assertLayoutHealthy(page, "clean-uninstall");
    const ticked = await page.$$eval("[data-un-res]:checked", (n) => n.length);
    if (ticked) throw new Error(`Clean Uninstall ticks ${ticked} item(s) of a program that is still installed`);
    await page.screenshot({ path: path.join(opts.outDir, "clean-uninstall.png") });
    shots.push("clean-uninstall.png");
    await page.click("#un-x");
    await page.waitForFunction(() => {
      const ov = document.querySelector("#overlay");
      return Boolean(ov && ov.hidden === true);
    }, null, { timeout: 5000 });

    await page.click(".sc-more-opts summary");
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

    // 3b. No English left behind, on every view, menu and dialog that shows our own text
    const click = (selector) => page.evaluate((s) => document.querySelector(s).click(), selector);
    const english = [];
    const noEnglish = async (label) => {
      await page.waitForTimeout(250);
      for (const text of await leftoverEnglish(page)) english.push(`[${label}] ${text}`);
    };
    for (const tab of await page.$$eval("[data-set-tab]", (b) => b.map((x) => x.dataset.setTab))) {
      await click(`#set-tab-${tab}`);
      if (tab !== "credits") await noEnglish(`settings-${tab}`);
    }
    await click("#set-back");
    for (const view of ["home", "all", "games", "actions", "organize", "scanner", "updates"]) {
      await click(`#rail .tab[data-view="${view}"]`);
      if (view === "actions") await page.waitForSelector("#main .card", { timeout: 15000 });
      await noEnglish(view);
    }
    await page.evaluate(() => window.EL.views.wushield.openModal());
    await page.waitForSelector("#wu-modal-content .wu-body", { timeout: 15000 });
    await noEnglish("wushield");
    await page.evaluate(() => window.EL.closeModal());
    await click('#rail .tab[data-view="all"]');
    await page.evaluate(() => document.querySelector("#main .card").dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, clientX: 300, clientY: 300 })));
    await noEnglish("app-menu");
    await click('#ctx [data-c="edit"]');
    await noEnglish("editor");
    await page.selectOption("#ed-kind", "group");
    await click("#ed-additem");
    await noEnglish("editor-group");
    await page.evaluate(() => window.EL.closeModal());
    for (const [label, open] of [["add", () => document.querySelector("#btnAdd").click()], ["import", () => window.EL.openImport()], ["feedback", () => window.EL.openFeedback()]]) {
      await page.evaluate(open);
      await noEnglish(label);
      await page.evaluate(() => window.EL.closeModal());
    }
    // 3c. The windows of 2.1.1, filled with made-up data: Clean Uninstall in its states, a pack's shortcuts, an import, the one-time note.
    const shoot211 = async (name) => {
      await noEnglish(name);
      await assertArabicUi(page, name);
      await page.screenshot({ path: path.join(opts.outDir, `ar-${name}.png`) });
      shots.push(`ar-${name}.png`);
    };
    const fromHost = (type, data) => page.evaluate((m) => window.chrome.webview.dispatchEvent(new MessageEvent("message", { data: m })), { type, data });
    const program = { displayName: "مفكرة", publisher: "شركة", version: "1.0", installLocation: "C:\\X\\N", pathDiffers: true, exePath: "C:\\X\\N\\n.exe", uninstallCommand: "x", foundInRegistry: true, appKind: "win32" };
    const residues = [
      { id: "folder:1", kind: "folder", label: "Install folder", path: "C:\\X\\N", sizeBytes: 5e9, sizeIsMinimum: false, fileCount: 12, files: ["مشروع.docx", "2.txt", "3.txt"], checkedByDefault: false },
      { id: "shortcut:1", kind: "shortcut", label: "Shortcut (مفكرة)", path: "C:\\X\\N.lnk", sizeBytes: 900, checkedByDefault: true },
      { id: "appdata:1", kind: "appdata", label: "AppData (Roaming): N", path: "C:\\Y\\N", sizeBytes: 3e6, sizeIsMinimum: true, fileCount: 4000, files: ["1.db"], checkedByDefault: false },
    ];
    const leftAlone = ["other", "vendor", "path", "shared", "deep", "unsure"].map((reason, i) => ({ path: `C:\\Z${i}`, reason, other: "برنامج" }));
    const feed = (data) => page.evaluate((d) => window.EL.views.uninstall.onMessage(d), { ok: true, session: "s", asked: "مفكرتي", target: program, residues, leftAlone, startup: [], ...data });
    await page.evaluate(() => { const mod = window.EL.mod; window.EL.mod = () => {}; window.EL.views.uninstall.open({ name: "مفكرة" }); window.EL.mod = mod; });
    await feed({ event: "uninstallInfo", needsConfirm: true, residues: [], leftAlone: [] });
    await page.waitForSelector("#un-confirm");
    if (await page.$("#un-clean, #un-run")) throw new Error("Clean Uninstall offers to run before the program is confirmed");
    await shoot211("uninstall-confirm");
    await feed({ event: "uninstallInfo", residues: residues.map((r) => ({ ...r, checkedByDefault: false })), gone: false });
    await shoot211("uninstall-installed");
    await feed({ event: "uninstallRan", hasCommand: true, message: "Uninstaller finished.", gone: true });
    await page.waitForSelector("#un-left");
    await page.click("#un-sel-all");
    if (await page.$eval('[data-un-res="appdata:1"]', (c) => c.checked)) throw new Error("“All” ticks the user's own data");
    if (await page.$eval('[data-un-res="folder:1"]', (c) => c.checked)) throw new Error("“All” ticks a folder that still holds files");
    if ((await page.$$eval("[data-un-files]", (n) => n.map((x) => x.textContent).join())).match(/12 ملفاً.*أكثر من 4000 ملف/s) === null) throw new Error("The list does not say how many files are left");
    await page.click("#un-clean");   // the first click only asks
    if (/ملفاً/.test(await page.textContent("#un-ask"))) throw new Error("The last question speaks of files that are not ticked");
    await page.click('[data-un-res="folder:1"]');
    await page.click("#un-clean");
    if (!/12 ملفاً.*مشروع\.docx/s.test(await page.textContent("#un-ask"))) throw new Error("The last question does not name the files that go too");
    if (!(await page.$eval("#un-clean", (b) => /نعم/.test(b.textContent)))) throw new Error("Clean Uninstall does not ask before removing");
    await shoot211("uninstall-ask");
    await feed({ event: "uninstallInfo", changed: true, gone: false, residues: residues.map((r) => ({ ...r, checkedByDefault: false })) });
    if (!(await page.$(".modal .sc-error"))) throw new Error("A changed list is not announced");
    await shoot211("uninstall-changed");
    await feed({ event: "uninstallCleaned", okCount: 1, failCount: 1, backupDir: "C:\\B", residues: [], gone: true, outcomes: [
      { id: "folder:1", kind: "folder", path: "C:\\X\\N", ok: true, message: "Moved to Recycle Bin." },
      { id: "x", kind: "folder", path: "C:\\X\\M", ok: false, message: "Left alone: it is too large for the Recycle Bin, so it could not be brought back." }] });
    await page.waitForSelector("#un-backups");
    await shoot211("uninstall-done");
    await page.click("#un-x");

    await fromHost("packConsent", { id: "p", name: "حزمة", version: "1", path: "C:\\p.pack.json", sha256: "00", vars: {}, commands: [], pathsAndTargets: [], shortcuts: ["متصفح → powershell.exe -WindowStyle Hidden"] });
    await page.waitForSelector("#pk-cuts");
    await shoot211("pack-shortcuts");
    await page.evaluate(() => window.EL.closeModal());
    await fromHost("imported", { name: "ملف", config: { apps: [], settings: {} } });
    await page.waitForSelector("#im-repl");
    await shoot211("import");
    await page.evaluate(() => window.EL.closeModal());

    await fromHost("shown", {});
    await page.waitForSelector("#autoclose-note");
    await shoot211("autoclose-note");
    await page.click("#ac-ok");
    await fromHost("shown", {});
    if (await page.$("#autoclose-note")) throw new Error("The note about the changed setting appears twice");
    await page.waitForFunction(() => window.EL.state.cfg.settings.updater.preventAutoLaunch === false, null, { timeout: 5000 });

    if (english.length) throw new Error(`English left in the Arabic UI:\n  ${[...new Set(english)].join("\n  ")}`);

    if (consoleErrors.length > 0 || pageErrors.length > 0) {
      throw new Error(
        `Console/page errors detected:\nconsole: ${JSON.stringify(consoleErrors)}\npage: ${JSON.stringify(pageErrors)}`
      );
    }

    // 4. Hidden in the tray the page pauses, yet a change from outside still reaches it, and it comes back on Home.
    await page.evaluate(() => {
      let last = Date.now();
      window.__gap = 0;   // the longest silence of a timer that is otherwise only slowed to once a second while hidden
      setInterval(() => { window.__gap = Math.max(window.__gap, Date.now() - last); last = Date.now(); }, 100);
      window.EL.send("hide", {});
    });
    note("hide sent; disconnecting on purpose");
    await browser.close();   // disconnects only; a connected debugger keeps the page awake
    page = null;
    await new Promise((r) => setTimeout(r, 12000));
    const launcher = (args) => spawnSync(opts.exe, args, { env: { ...process.env, ELAUNCHER_DATA: tempDataDir }, encoding: "utf8", timeout: 15000 });
    note("unpinning from outside");
    const pin = launcher(["--unpin", "documents"]);
    if (pin.status !== 0) throw new Error(`--unpin failed while hidden: ${pin.stdout}${pin.stderr}`);
    note("reconnecting");
    browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
    page = await findLauncherPage(browser);
    watchConnection(browser, page, "second connection");
    note("page found");
    // Polled by time: a hidden page draws no frames, so the default polling would look only once.
    const rested = await page.waitForFunction(() => window.EL.state.cfg.apps.some((a) => a.id === "documents" && !a.pinned) && window.__gap, null, { timeout: 10000, polling: 100 });
    const gap = await rested.jsonValue();
    if (gap < 3000) throw new Error(`The page kept running in the tray (longest pause ${gap} ms)`);
    launcher([]);
    await page.waitForFunction(() => document.visibilityState === "visible" && window.EL.state.view === "home", null, { timeout: 10000, polling: 100 });

    // 5. The page's own process ends while it rests. A change sent meanwhile still arrives, and the next opening works.
    const system = await browser.newBrowserCDPSession();
    const renderer = (await system.send("SystemInfo.getProcessInfo")).processInfo.find((p) => p.type === "renderer").id;
    await page.evaluate(() => window.EL.send("hide", {}));
    note("hide sent again; disconnecting on purpose");
    await browser.close();
    page = null;
    await new Promise((r) => setTimeout(r, 7500));
    process.kill(renderer);
    note(`ended the page's process on purpose, PID ${renderer}`);
    const again = launcher(["--pin", "documents"]);
    if (again.status !== 0) throw new Error(`--pin failed after the page was lost: ${again.stdout}${again.stderr}`);
    launcher([]);
    note("opened after the loss");
    await new Promise((r) => setTimeout(r, 3000));
    browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
    page = await findLauncherPage(browser);
    watchConnection(browser, page, "third connection");
    await page.waitForFunction(() => {
      const app = window.EL && window.EL.state && window.EL.state.cfg.apps.find((a) => a.id === "documents");
      return app && app.pinned && document.visibilityState === "visible" && document.querySelector("#main .card");
    }, null, { timeout: 15000, polling: 100 });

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
  } catch (err) {
    note(`failed: ${String(err && err.message).split("\n")[0]}`);
    saveEvidence(opts.outDir, tempDataDir, child, err);
    if (page) await page.screenshot({ path: path.join(opts.outDir, "failure.png"), timeout: 5000 }).catch(() => {});
    throw err;
  } finally {
    if (browser) await browser.close().catch(() => {});
    if (child && child.exitCode === null) killPidTree(child.pid);
    try {
      fs.rmSync(tempDataDir, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
    } catch {}
  }
}

export { rootDir, parseArgs, loadPlaywright, findAvailablePort, waitForCdpReady, findLauncherPage, assertArabicUi, assertLayoutHealthy, leftoverEnglish, saveScreenshot, waitForExit, killPidTree };

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((err) => {
    console.error("CDP SMOKE FAILED:", err && err.stack ? err.stack : err);
    process.exit(1);
  });
}
