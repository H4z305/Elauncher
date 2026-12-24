// The 2.2.0 features in a real window: first run on an empty profile, size, window states, selecting, missing entries, quitting,
// and the upgrade of an older catalog. No program is started. Two isolated copies run side by side.
//   node tools/cdp-window.mjs [--exe dist\Elauncher.exe] [--out folder]
import fs from "node:fs";
import os from "node:os";
import crypto from "node:crypto";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";
import {
  rootDir, parseArgs, loadPlaywright, findAvailablePort, waitForCdpReady, findLauncherPage, assertArabicUi, assertLayoutHealthy, leftoverEnglish, saveScreenshot, waitForExit, killPidTree,
} from "./cdp-smoke.mjs";

const opts = parseArgs(process.argv);
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const check = (ok, what) => { if (!ok) throw new Error(what); };
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

// Asks Windows itself where the window is, in real pixels.
function windowProbe() {
  const ps = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", "-"], { stdio: ["pipe", "pipe", "ignore"], windowsHide: true });
  ps.stdin.write(`Add-Type -TypeDefinition 'using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
 public struct R { public int L, T, Rt, B; } public struct M { public int S; public R B, W; public uint F; }
 delegate bool E(IntPtr h, IntPtr l); delegate bool D(IntPtr m, IntPtr d, ref R r, IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(E e, IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr d, IntPtr c, D e, IntPtr l);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
 [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
 [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref M i);
 [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
 [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
 static IntPtr Find(uint pid) { IntPtr hit = IntPtr.Zero; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); R r; if (p == pid && IsWindowVisible(h) && GetWindowTextLength(h) > 0 && GetWindowRect(h, out r) && r.Rt - r.L > 200) { hit = h; return false; } return true; }, IntPtr.Zero); return hit; }
 static string T(R r) { return "[" + r.L + "," + r.T + "," + r.Rt + "," + r.B + "]"; }
 public static string Do(string a, uint pid, int x, int y, int w, int t) {
  SetThreadDpiAwarenessContext(new IntPtr(-4));
  if (a == "screens") { var list = new List<string>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr m, IntPtr d, ref R r, IntPtr l) { var i = new M { S = 40 }; GetMonitorInfo(m, ref i); list.Add("{\\"bounds\\":" + T(i.B) + ",\\"work\\":" + T(i.W) + "}"); return true; }, IntPtr.Zero); return "[" + string.Join(",", list.ToArray()) + "]"; }
  var h = Find(pid); if (h == IntPtr.Zero) return "{\\"visible\\":false}";
  if (a == "place") SetWindowPos(h, IntPtr.Zero, x, y, w, t, 0x14);
  if (a == "sys") PostMessage(h, 0x112, new IntPtr(x), IntPtr.Zero);
  var n = new M { S = 40 }; GetMonitorInfo(MonitorFromWindow(h, 2), ref n); R c; GetWindowRect(h, out c);
  return "{\\"visible\\":true,\\"dpi\\":" + GetDpiForWindow(h) + ",\\"zoomed\\":" + (IsZoomed(h) ? "true" : "false") + ",\\"rect\\":" + T(c) + ",\\"bounds\\":" + T(n.B) + ",\\"work\\":" + T(n.W) + "}"; } }'

`);
  const waiting = [];
  let buffer = "";
  ps.stdout.on("data", (d) => {
    buffer += d;
    for (let i; (i = buffer.indexOf("\n")) >= 0; buffer = buffer.slice(i + 1)) if (buffer.slice(0, i).trim()) waiting.shift()(JSON.parse(buffer.slice(0, i)));
  });
  const ask = (action, pid = 0, x = 0, y = 0, w = 0, h = 0) => new Promise((done, fail) => {
    const timer = setTimeout(() => fail(new Error(`The window probe did not answer to ${action}`)), 20000);
    waiting.push((v) => { clearTimeout(timer); done(v); });
    ps.stdin.write(`[W]::Do('${action}', ${pid}, ${x}, ${y}, ${w}, ${h})\n`);
  });
  return { ask, end: () => ps.stdin.end("exit\n") };
}

async function withLauncher(name, port, chromium, prepare, run, env = () => ({})) {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), `el-window-${name}-`));
  prepare(dataDir);
  let child, browser, page;
  const errors = [];
  try {
    child = spawn(opts.exe, ["--devtools"], { env: { ...process.env, ELAUNCHER_DATA: dataDir, ...env(dataDir), WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` }, stdio: "ignore" });
    await waitForCdpReady(port);
    browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
    page = await findLauncherPage(browser);
    page.setDefaultTimeout(15000);
    page.on("console", (m) => { if (m.type() === "error") errors.push(m.text()); });
    page.on("pageerror", (e) => errors.push(String(e)));
    await page.waitForFunction(() => window.EL && window.EL.state && window.EL.state.cfg);
    await page.evaluate(() => { window.EL.state.keepOpen = true; window.EL.send("keepOpen", { on: true }); });
    const shot = (file) => saveScreenshot(page, { path: path.join(opts.outDir, `220-${file}.png`) });
    await run({ page, child, dataDir, shot });
    check(!errors.length, `Page errors: ${errors.join(" | ")}`);
  } catch (e) {
    if (page) await saveScreenshot(page, { path: path.join(opts.outDir, `220-failure-${name}.png`) }).catch(() => {});
    e.message = `[${name}] ${e.message}`;
    throw e;
  } finally {
    if (browser) await browser.close().catch(() => {});
    if (child && child.exitCode === null) killPidTree(child.pid);
    try { fs.rmSync(dataDir, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }); } catch {}
  }
}

const pickView = async (page, view) => { await page.evaluate((v) => { const b = document.querySelector("#set-back"); if (b) b.click(); document.querySelector(`#rail .tab[data-view="${v}"]`).click(); }, view); await wait(200); };
const setSettings = async (page, change) => { await page.evaluate((c) => { const s = EL.state.cfg.settings; Object.assign(s.theme, c.theme || {}); if (c.language) s.language = c.language; if (c.view) s.view = c.view; EL.themes.applyTheme(s); EL.commit(); EL.flush(); EL.render(); }, change); await wait(450); };

// Our own text that is cut off without the "…" that says so. Names of programs may be shortened with it.
const cutText = (page) => page.evaluate(() => [...document.querySelectorAll("button,h1,h2,h3,label,.chip,.pchip,.nm,.nt,.tab,.sechead b,#status *,.hint,.card *")]
  .filter((e) => e.offsetParent && e.innerText && !e.querySelector("input,select,svg") && e.closest("#main,#rail,#status,#tools,#overlay,header"))
  .filter((e) => { const s = getComputedStyle(e); return /hidden|clip/.test(s.overflowX + s.overflowY) && s.textOverflow !== "ellipsis" && !+s.webkitLineClamp && (e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 2); })
  .map((e) => `${e.className || e.tagName}: ${e.innerText.slice(0, 40)}`));

// A title bar, sidebar and status bar that hold together at any width: Close and Maximize in sight, room to search, one line below.
const frame = (page) => page.evaluate(() => {
  const bad = [], seen = (e) => e && e.offsetParent, box = (s) => document.querySelector(s).getBoundingClientRect();
  for (const e of document.querySelectorAll("#tools button, #status .chip2, #status > span, #hotkeyChip")) if (seen(e)) { const r = e.getBoundingClientRect(); if (r.width && (r.left < -1 || r.right > innerWidth + 1)) bad.push(`#${e.id} is outside the window`); }
  if (!seen(document.querySelector("#btnClose"))) bad.push("no Close button");
  if (innerWidth > 300 && !seen(document.querySelector("#btnMax"))) bad.push("no Maximize button");
  if (box("#searchWrap").width < 100) bad.push(`the search box is ${Math.round(box("#searchWrap").width)} px wide`);
  if (box("#status").height > 40) bad.push(`the status bar is ${Math.round(box("#status").height)} px high`);
  if (!seen(document.querySelector("#rail .tab")) && !seen(document.querySelector("#set-back"))) bad.push("no way to the other views");
  return bad;
});

async function firstRun({ page, child, dataDir, shot }) {
  // A. Nothing is assumed; what the scan adds is really here.
  await page.waitForFunction(() => EL.state.cfg.apps.length > 1);
  const start = await page.evaluate(() => EL.state.cfg.apps.map((a) => [a.id, a.path]));
  check(same(start.map((a) => a[0]).sort(), ["documents", "downloads"]) && start.every((a) => fs.existsSync(a[1])), `A new catalog holds ${JSON.stringify(start)}`);
  await page.click('[data-wiz-step="3"]');
  await page.waitForSelector("#wiz-scanner-slot #sc-add-sel:not([disabled])", { timeout: 60000 });
  await wait(300);
  await shot("wizard-programs-en");
  const scan = await page.evaluate(() => { const s = EL.views.scanner.state; return s.items.map((i) => ({ name: i.name, kind: i.kind, exe: i.exe, file: i.file || "", cat: i.suggestedCat, on: s.selectedKeys.has(i.key) })); });
  const tools = scan.filter((i) => i.cat === "Command line tools");
  check(!tools.some((i) => i.on), "Command line tools are ticked");
  const untrue = scan.filter((i) => i.file && !fs.existsSync(i.file));
  check(!untrue.length, `The scan names files that are not there: ${untrue.slice(0, 5).map((i) => `${i.name} → ${i.file}`).join("; ")}`);
  console.log(`  scan: ${scan.length} programs, ${scan.filter((i) => i.on).length} ticked, ${tools.length} command line tools apart, ${scan.filter((i) => !i.file).length} without a file: ${scan.filter((i) => !i.file).map((i) => `${i.name} (${i.kind})`).slice(0, 12).join(", ")}`);
  await page.click("#sc-add-sel");
  await page.waitForFunction(() => EL.state.cfg.apps.length > 5);
  await page.click("#wiz-skip-all");
  await page.waitForFunction(() => document.querySelector("#wizardHost").hidden);
  await wait(500);
  const missing = await page.evaluate(() => EL.state.cfg.apps.filter((a) => EL.isMissing(a) || EL.isOffline(a)).map((a) => `${a.name} ${a.path}`));
  check(!missing.length, `Missing right after the first run: ${missing.join("; ")}`);
  const count = await page.evaluate(() => EL.state.cfg.apps.length);
  console.log(`  first run: ${count} entries, 0 missing`);

  // C. Details of one entry: the real file, and the two buttons.
  await pickView(page, "all");
  await page.evaluate(() => EL.care.openDetails(EL.state.cfg.apps.find((a) => a.kind === "app" && !/shell:/.test(a.path)).id));
  await page.waitForSelector("#details [data-loc-open]");
  check(fs.existsSync(await page.$eval("#details [data-loc-open]", (b) => b.dataset.locOpen)), "The details name a file that is not there");
  await shot("details-en");
  await page.evaluate(() => EL.closeModal());

  // G. Selecting. Nothing may be started meanwhile.
  await page.evaluate(() => { window.__sent = []; const send = EL.send; EL.send = (t, d) => { window.__sent.push(t); if (!/^(launch|launchMany)$/.test(t)) send(t, d); }; });
  const picked = () => page.evaluate(() => [...EL.state.picked]);
  const card = (n) => `#main [role=option] >> nth=${n}`;
  await page.click(card(1), { modifiers: ["Control"] });
  await page.click(card(5), { modifiers: ["Shift"] });
  check((await picked()).length === 5, `Ctrl+click and Shift+click chose ${(await picked()).length}, not 5`);
  check(await page.$$eval('#main [aria-selected="true"]', (n) => n.length) === 5, "Screen readers do not hear what is selected");
  await page.click(card(7));
  check((await picked()).length === 6, "A click with a selection must select, not open");
  await wait(200);
  await shot("selected-en");
  check(!(await cutText(page)).length, `Cut off: ${(await cutText(page)).join("; ")}`);
  await page.keyboard.press("Escape");
  check((await picked()).length === 0, "Esc does not clear the selection");
  await page.hover(card(2));
  await page.click(`${card(2)} >> .tick`);
  check((await picked()).length === 1, "The check box does not select");
  await page.keyboard.press("Control+a");
  check((await picked()).length === count, "Ctrl+A does not select everything");
  await page.keyboard.press("Escape");
  const [a, b] = await page.evaluate(() => { document.querySelector("#main").scrollTop = 0; const c = [...document.querySelectorAll("#main [role=option]")], m = document.querySelector("#main").getBoundingClientRect(), k = c[0].getBoundingClientRect(), l = c[1].getBoundingClientRect(); return [{ x: m.left + 4, y: k.top - 4 }, { x: (l.left + l.right) / 2, y: k.bottom - 4 }]; });
  await page.mouse.move(a.x, a.y); await page.mouse.down(); await page.mouse.move(a.x + 30, a.y + 20, { steps: 4 }); await page.mouse.move(b.x, b.y, { steps: 6 });
  await wait(100); await shot("select-box-en"); await page.mouse.up();
  check((await picked()).length === 2, `The box chose ${(await picked()).length}, not 2`);
  const order = () => page.evaluate(() => EL.state.cfg.apps.map((x) => x.id + x.cat));
  const before = await order();
  await page.click('#selbar [data-sel="move"]');
  await page.click('#ctx >> text="Utilities"');
  check(!same(before, await order()), "Moving to a category changed nothing");
  await page.click(".toast button, #toasts button");
  check(same(before, await order()), "Undo after moving is not exact");
  await page.click(card(1), { modifiers: ["Control"] }); await page.click(card(3), { modifiers: ["Control"] });
  await page.keyboard.press("Delete");
  check((await order()).length === count - 2, "Delete does not remove the selection");
  await page.click(".toast button, #toasts button");
  check(same(before, await order()), "Undo after removing is not exact");
  check(!(await page.evaluate(() => window.__sent.some((t) => /^launch/.test(t)))), "Something was started while selecting");
  await page.click(card(1), { modifiers: ["Control"] }); await page.click(card(3), { modifiers: ["Control"] });
  await page.keyboard.press("Enter");
  await page.waitForSelector("#overlay .modal");
  check(!(await page.evaluate(() => window.__sent.includes("launchMany"))), "Several programs open without a question");
  await page.keyboard.press("Escape"); await page.keyboard.press("Escape");

  // Missing: useful buttons, one by one and all, with undo.
  await page.evaluate(() => { const c = EL.state.cfg.apps.filter((x) => x.kind === "app").slice(0, 3); c.forEach((x) => { EL.state.exists[x.id] = false; }); EL.state.view = "missing"; EL.render(); });
  await page.waitForSelector('.care-row [data-care="find"]');
  await shot("missing-en");
  await page.click('[data-care="remove-all"]');
  check((await order()).length === count - 3, "Remove all missing did not remove 3");
  await page.click(".toast button, #toasts button");
  check(same(before, await order()), "Undo after removing the missing is not exact");

  // D. Sort again: a preview first, the user's own choice is left alone, and undo.
  const pair = await page.evaluate(() => {
    const [wrong, own] = EL.state.cfg.apps.filter((x) => x.cat === "Browsers" && x.kind === "app");
    wrong.cat = wrong.autoCat = "Other"; own.cat = "خاص بي";        // sorted wrongly by the scan; moved by the user
    EL.commit(); EL.flush();
    return [wrong.id, own.id];
  });
  const cats = () => page.evaluate((ids) => ids.map((id) => EL.byId(id).cat), pair);
  await wait(700);
  await pickView(page, "organize");
  await page.click("#org-run-rules");
  await page.waitForSelector("#org-apply");
  await shot("organize-en");
  check(same(await cats(), ["Other", "خاص بي"]), "Sort again changed something before the preview was accepted");
  await page.click("#org-apply");
  await page.waitForSelector("#org-undo");
  check(same(await cats(), ["Browsers", "خاص بي"]), `Sort again made ${await cats()}`);
  await page.click("#org-undo");
  await page.waitForFunction((id) => EL.byId(id).cat === "Other", pair[0]);
  check(same(await cats(), ["Other", "خاص بي"]), "Undo after sorting is not exact");

  // F. Window states, measured by Windows.
  const win = (action = "get", ...n) => probe.ask(action, child.pid, ...n);
  const mode = () => page.evaluate(() => EL.state.winMode);
  const was = await win();
  check(was.visible && !was.zoomed, "The first window is not a normal one");
  check(was.rect[0] >= was.work[0] && was.rect[1] >= was.work[1] && was.rect[2] <= was.work[2] && was.rect[3] <= was.work[3], `The first window ${was.rect} does not fit ${was.work}`);
  const ratio = await page.evaluate(() => devicePixelRatio) / (was.dpi / 96);
  check(Math.abs(ratio - 1.25) < 0.02, `The page is at ${Math.round(ratio * 100)}%, not 125%`);
  await pickView(page, "all");
  await page.click("#btnMax"); await wait(500);
  let now = await win();
  check(same(now.rect, now.work) && await mode() === "maximized", `Maximized covers ${now.rect}, the free area is ${now.work}`);
  await shot("maximized-en");
  await page.keyboard.press("F11"); await wait(500);
  now = await win();
  check(same(now.rect, now.bounds) && await mode() === "fullscreen", `Full screen covers ${now.rect}, the screen is ${now.bounds}`);
  await shot("fullscreen-en");
  await page.keyboard.press("Escape"); await wait(500);
  check(same((await win()).rect, now.work) && await mode() === "maximized", "Esc does not go back to maximized");
  await page.click("#btnMax"); await wait(500);
  check(same((await win()).rect, was.rect), `Restored to ${(await win()).rect}, not ${was.rect}`);
  await page.click("#btnFull"); await wait(500);
  check(same((await win()).rect, now.bounds), "The full screen button does not work");
  await page.keyboard.press("F11"); await wait(500);
  check(same((await win()).rect, was.rect), "F11 does not go back");
  await win("sys", 0xF030); await wait(500);        // what Win+Up and a double-click on the title area do
  check(same((await win()).rect, now.work) && await mode() === "maximized", "Windows' own maximize is not noticed");
  await win("sys", 0xF120); await wait(500);
  const title = await page.evaluate(() => { const r = document.querySelector("#wordmark").getBoundingClientRect(); return { x: r.right + 4, y: r.bottom + 6 }; });
  await page.mouse.dblclick(title.x, title.y); await wait(600);
  check(await mode() === "maximized", "A double-click on the title area does not maximize");
  await win("sys", 0xF120); await wait(500);
  const screens = await probe.ask("screens");
  for (const s of screens.filter((x) => !same(x.bounds, was.bounds))) {
    await win("place", s.work[0] + 60, s.work[1] + 60, 900, 640); await wait(700);
    await page.click("#btnMax"); await wait(600);
    check(same((await win()).rect, s.work), `On the screen at ${s.bounds}, maximized covers ${(await win()).rect}`);
    await page.keyboard.press("F11"); await wait(600);
    check(same((await win()).rect, s.bounds), `On the screen at ${s.bounds}, full screen covers ${(await win()).rect}`);
    await page.keyboard.press("F11"); await wait(400);
    await page.click("#btnMax"); await wait(500);
  }
  await win("place", ...[was.rect[0], was.rect[1], was.rect[2] - was.rect[0], was.rect[3] - was.rect[1]]); await wait(500);
  console.log(`  window: first ${was.rect[2] - was.rect[0]}x${was.rect[3] - was.rect[1]} at ${was.dpi} dpi; maximized, full screen, restore exact on ${screens.length} screen(s)`);

  // B. 125% and 175%, both languages, every theme, a small and a maximized window: nothing cut off, nothing sideways.
  const cut = [];
  const small = [was.work[0] + 40, was.work[1] + 40, Math.round(640 * was.dpi / 96), Math.round(520 * was.dpi / 96)];
  const themes = await page.evaluate(() => { const p = EL.themes.PRESETS || EL.themes.presets || {}; return Array.isArray(p) ? p.map((x) => x.id) : Object.keys(p); });
  const looks = [];
  for (const [i, theme] of (themes.length ? themes : ["amber-terminal", "graphite", "paper"]).entries()) looks.push([theme, i % 2 ? "ar" : "en", i % 2 ? 1.75 : 1.25, ["home", "all"][i % 2]]);
  for (const lang of ["en", "ar"]) for (const scale of [1.25, 1.75]) for (const view of ["home", "all", "scanner", "updates", "settings"]) looks.push(["amber-terminal", lang, scale, view]);
  for (const [theme, language, scale, view] of looks) {
    await setSettings(page, { language, theme: { preset: theme, scale } });
    await pickView(page, view);
    const label = `${theme}-${view}-${language}-${scale * 100}`;
    await (language === "ar" ? assertArabicUi : assertLayoutHealthy)(page, label);
    cut.push(...(await cutText(page)).concat(await frame(page)).map((t) => `[${label}] ${t}`));
    await shot(label);
  }
  await win("place", ...small); await wait(500);
  for (const language of ["en", "ar"]) for (const view of ["home", "all"]) {
    await setSettings(page, { language, theme: { preset: "graphite", scale: 1.25 } });
    await pickView(page, view);
    await assertLayoutHealthy(page, `small-${view}-${language}`);
    cut.push(...(await cutText(page)).concat(await frame(page)).map((t) => `[small-${view}-${language}] ${t}`));
    await shot(`small-${view}-${language}`);
  }
  await setSettings(page, { theme: { preset: "graphite", scale: 1.75 } });       // the least room there can be
  cut.push(...(await frame(page)).map((t) => `[smallest] ${t}`));
  await page.click("#btnMenu"); await wait(200);
  await shot("smallest-menu-ar");
  check(await page.$$eval("#ctx .ci", (n) => n.length) >= 13, "The menu misses what the title bar has no room for");
  await page.keyboard.press("Escape");
  await setSettings(page, { theme: { preset: "graphite", scale: 1.25 }, view: "list" });
  await page.click(card(1), { modifiers: ["Control"] });
  await assertArabicUi(page, "small-list");
  await shot("small-list-selected-ar");
  const english = await leftoverEnglish(page);
  check(!english.length, `English in the Arabic UI: ${english.join("; ")}`);
  await page.evaluate(() => EL.care.openDetails(EL.state.cfg.apps.find((x) => x.kind === "app").id));
  await wait(400); await shot("details-ar"); await page.evaluate(() => EL.closeModal());
  await page.keyboard.press("Escape");
  check(!cut.length, `Cut off text:\n  ${[...new Set(cut)].join("\n  ")}`);

  // H. Quit: gone from the screen at once, and the state of the window is kept.
  await page.click("#btnMax"); await wait(1200);
  const time = Date.now();
  await page.keyboard.press("Control+q").catch(() => {});
  let hidden = 0;
  while (Date.now() - time < 6000 && !hidden) if (!(await win()).visible) hidden = Date.now() - time;
  check(await waitForExit(child, 6000), "Ctrl+Q does not end the program");
  const ended = Date.now() - time;
  check(hidden && hidden < 1000 && ended < 3500, `Quitting took ${hidden} ms to hide and ${ended} ms to end`);
  const saved = JSON.parse(fs.readFileSync(path.join(dataDir, "config.json"), "utf8"));
  check(saved.settings.windowState === "maximized" && saved.apps.length === count, "The last state was not saved");
  console.log(`  quit: hidden after ${hidden} ms, ended after ${ended} ms`);
}

// A catalog from 2.1.1 with the old starter list, on this PC.
async function upgraded({ page, dataDir, shot }) {
  const old = JSON.parse(fs.readFileSync(path.join(rootDir, "tests", "fixtures", "config-2.1.1.json"), "utf8"));
  check(fs.readdirSync(path.join(dataDir, "backups")).some((f) => f.startsWith("before-2.2.0")), "No backup from before the upgrade");
  await page.waitForSelector("#rail .tab");
  await pickView(page, "home");
  const read = () => page.evaluate(() => ({ n: EL.state.cfg.apps.length, removed: ((EL.state.cfg.notice || {}).removed || []).length, scale: EL.state.cfg.settings.theme.scale }));
  const after = await read();
  check(after.removed > 0, "No starter entry was removed");
  check(after.n + after.removed === old.apps.length, `${old.apps.length} entries became ${after.n}, but only ${after.removed} are reported`);
  await page.waitForSelector(".notice");
  await shot("upgrade-notice-en");
  if (after.removed) {
    await page.click('[data-act="noticeUndo"]');
    await page.waitForFunction((n) => EL.state.cfg.apps.length === n, old.apps.length);
  }
  await page.waitForSelector('[data-act="noticeOk"]');
  await setSettings(page, { language: "ar" });
  await assertArabicUi(page, "upgrade-notice"); await shot("upgrade-notice-ar");
  await page.click('[data-act="noticeOk"]');
  await wait(800);
  const saved = JSON.parse(fs.readFileSync(path.join(dataDir, "config.json"), "utf8"));
  check(!saved.notice && saved.upgradeRev === 220 && saved.apps.length === old.apps.length, "The answer to the note was not saved");
  console.log(`  upgrade: ${old.apps.length} entries, ${after.removed} never here removed and brought back by Undo, size ${after.scale}`);
}

// E. Our own update from a local feed, up to the installer that runs on quit, and the page for app updates with made-up data.
// The "installer" only writes down how it was started.
function fakeRelease(dataDir, windowState = "normal") {
  const exe = path.join(dataDir, "setup.exe"), source = path.join(dataDir, "setup.cs");
  fs.writeFileSync(source, 'class P { static void Main(string[] a) { System.IO.File.WriteAllText(System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("ELAUNCHER_DATA"), "installer-ran.txt"), string.Join(" ", a)); } }');
  const csc = spawnSync(path.join(process.env.SystemRoot, "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe"), ["/nologo", `/out:${exe}`, source], { encoding: "utf8" });
  check(csc.status === 0, `The stand-in installer was not built: ${csc.stdout}`);
  const sha256 = crypto.createHash("sha256").update(fs.readFileSync(exe)).digest("hex");
  fs.writeFileSync(path.join(dataDir, "latest.json"), JSON.stringify({ version: "9.9.9", url: "setup.exe", sha256, notes: "v9.9.9: Faster start\n- Larger buttons" }));
  fs.writeFileSync(path.join(dataDir, "config.json"), JSON.stringify({ version: 2, upgradeRev: 220, apps: [], settings: { setupDone: true, windowState, theme: { scale: 1.25 } } }));
}

async function updates({ page, child, dataDir, shot }) {
  await page.evaluate(() => { document.querySelector("#wizardHost").hidden || document.querySelector("#wiz-skip-all").click(); EL.send("checkUpdate"); });
  await page.waitForFunction(() => EL.state.update && EL.state.update.state === "ready", null, { timeout: 30000 });
  check(!fs.existsSync(path.join(dataDir, "installer-ran.txt")), "The installer ran without being asked");
  for (const language of ["en", "ar"]) {
    await setSettings(page, { language });
    await page.evaluate(() => EL.care.openUpdate()); await wait(250);
    check(await page.$('#self-update [data-upd="install"]'), "No button to restart and update");
    await shot(`self-update-${language}`);
    await page.evaluate(() => EL.closeModal());
  }
  await setSettings(page, { language: "en" });

  const item = (id, name, more) => ({ source: "winget", id, name, current: "1.0", available: "2.0.1", scope: "machine", needsAdmin: false, flags: [], notesUrl: "", excluded: false, held: false, heldMajor: "", skipped: false, ...more });
  const items = [item("A.Quill", "Quill"), item("B.Atlas", "Atlas", { flags: ["major", "app-running"] }), item("C.Harbor", "Harbor", { needsAdmin: true }), item("D.Lantern", "Lantern", { source: "npm" }), item("E.Tide", "Tide", { skipped: true })];
  await page.evaluate(() => { window.__mod = []; const mod = EL.mod; EL.mod = (m, v, a) => { if (m === "updater") window.__mod.push([v, a]); else mod(m, v, a); }; });
  const feed = (d) => page.evaluate((x) => EL.views.updates.onMessage(x), d);
  const last = (verb) => page.evaluate((v) => (window.__mod.filter((m) => m[0] === v).pop() || [])[1], verb);
  await pickView(page, "updates");
  await feed({ event: "scanDone", ok: true, sources: [{ id: "winget", name: "WinGet", detected: true, enabled: true }, { id: "npm", name: "npm", detected: true, enabled: true }], topgrade: {}, errors: {}, items });
  await wait(200);
  check(await page.$$eval("[data-up-row]", (n) => n.length) === 4, "A skipped version is still in the list");
  const chosen = () => page.$$eval("[data-up-key]:checked", (n) => n.length);
  if (await chosen() !== 4) await page.click("#up-all");
  check(await chosen() === 4, "Select all does not choose all");
  await page.click("#up-all"); check(await chosen() === 0, "Select none does not work");
  await page.click("#up-all");
  await shot("updates-list-en");
  await page.click('[data-up-menu="winget:B.Atlas"]'); await wait(150);
  await shot("updates-menu-en");
  await page.click("#ctx .ci >> nth=0");
  check(same(await last("skipVersion"), { key: "winget:B.Atlas", skip: true }), "Skip this version does not reach the host");
  await page.click('[data-up-menu="winget:B.Atlas"]'); await page.click("#ctx .ci >> nth=1");
  check(same(await last("exclude"), { key: "winget:B.Atlas", exclude: true }), "Never update does not reach the host");
  await feed({ event: "settingsUpdated", ok: true, items });      // what the host answers, here as if both were undone
  await wait(100);
  if (await chosen() !== 4) await page.click("#up-all");
  await page.click("#up-apply");
  const applied = await last("apply");
  check(applied && applied.keys.length === 4 && applied.preventAutoLaunch === false && applied.interactive === false, `Updating asked for ${JSON.stringify(applied)}`);
  await feed({ event: "itemStart", source: "winget", id: "A.Quill", stage: "downloading", percent: 40 }); await wait(100);
  await shot("updates-running-en");
  await feed({ event: "itemDone", source: "winget", id: "A.Quill", ok: true, line: "ok" });
  await feed({ event: "itemDone", source: "winget", id: "B.Atlas", ok: false, reason: "in-use", line: "code 1603" });
  await feed({ event: "itemDone", source: "winget", id: "C.Harbor", ok: false, reason: "admin", line: "code 5" });
  await feed({ event: "itemDone", source: "npm", id: "D.Lantern", ok: true, line: "ok" });
  await feed({ event: "applyDone", ok: false, okCount: 2, failCount: 2, remainingItems: [items[1], items[2], items[4]] });
  await wait(200);
  const text = await page.textContent("#main");
  check(/2 updated, 2 not/.test(text) && /was open/.test(text) && /needs administrator rights/.test(text), "The summary or the reasons are missing");
  await shot("updates-summary-en");
  await setSettings(page, { language: "ar" }); await assertArabicUi(page, "updates-summary"); await shot("updates-summary-ar");
  await setSettings(page, { language: "en" });
  await page.click('[data-up-retry="winget:B.Atlas"]');
  check(same((await last("apply")).keys, ["winget:B.Atlas"]), "Try again does not start that one program");

  // Quitting while programs are being updated asks first.
  await page.evaluate(() => window.chrome.webview.dispatchEvent(new MessageEvent("message", { data: { type: "askQuit", data: {} } })));
  await page.waitForSelector("#quit-ask #qa-now"); await wait(200);
  await shot("quit-ask-en");
  await page.evaluate(() => EL.closeModal());

  // Quitting installs what is ready, and leaves the program closed.
  await page.evaluate(() => EL.send("quit", { sure: true })).catch(() => {});
  check(await waitForExit(child, 8000), "The launcher did not end");
  await wait(600);
  const ran = fs.existsSync(path.join(dataDir, "installer-ran.txt")) && fs.readFileSync(path.join(dataDir, "installer-ran.txt"), "utf8");
  check(ran && /\/VERYSILENT/.test(ran) && /\/ELAUNCHER=none/.test(ran), `The installer was started with: ${ran}`);
  console.log(`  update: downloaded, checked, installed on quit with ${ran}`);
}

// The start after an installation that did not work: the old version is there and says so, and does not try again by itself.
async function afterFailure({ page, child, dataDir, shot }) {
  const here = await probe.ask("get", child.pid);
  check(here.visible && same(here.rect, here.work), `Left maximized, opened again at ${JSON.stringify(here)}`);
  await page.evaluate(() => { document.querySelector("#wizardHost").hidden || document.querySelector("#wiz-skip-all").click(); EL.send("checkUpdate"); });
  await page.waitForFunction(() => EL.state.update && EL.state.update.failed === "9.9.9" && EL.state.update.state !== "unknown");
  await page.evaluate(() => EL.care.openUpdate()); await wait(300);
  check(/could not be installed/.test(await page.textContent("#self-update")), "A failed update is not explained");
  await shot("self-update-failed-en");
  check(!fs.existsSync(path.join(dataDir, "installer-ran.txt")), "A failed update was tried again without a question");
}

const probe = windowProbe();
try {
  fs.mkdirSync(opts.outDir, { recursive: true });
  const { chromium } = await loadPlaywright();
  const first = await findAvailablePort(9433), second = await findAvailablePort(9533), third = await findAvailablePort(9633), fourth = await findAvailablePort(9733);
  const feed = (dir) => ({ ELAUNCHER_FEED: path.join(dir, "latest.json") });
  const results = await Promise.allSettled([
    withLauncher("first-run", first, chromium, () => {}, firstRun),
    withLauncher("upgrade", second, chromium, (dir) => fs.copyFileSync(path.join(rootDir, "tests", "fixtures", "config-2.1.1.json"), path.join(dir, "config.json")), upgraded,
      (dir) => ({ LOCALAPPDATA: dir })),   // so that the old starter programs below %LOCALAPPDATA% are not there
    withLauncher("update", third, chromium, fakeRelease, updates, feed),
    withLauncher("failed-update", fourth, chromium, (dir) => {
      fakeRelease(dir, "maximized");
      fs.mkdirSync(path.join(dir, "updates"));
      fs.writeFileSync(path.join(dir, "updates", "attempt.txt"), "9.9.9");
    }, afterFailure, feed),
  ]);
  const failed = results.filter((r) => r.status === "rejected");
  failed.forEach((r) => console.error("CDP WINDOW FAILED:", r.reason.stack));
  if (!failed.length) console.log("OK: window, selection, first run, upgrade and updates.");
  process.exitCode = failed.length ? 1 : 0;
} finally { probe.end(); }
