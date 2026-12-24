(function () {
  "use strict";

  // ───────────────────────────── bridge ─────────────────────────────
  const host = window.chrome && window.chrome.webview;
  const PREVIEW = !host;                       // opened in a plain browser: design / debug mode
  const send = (type, extra) => { if (host) host.postMessage(Object.assign({ type }, extra || {})); };
  let modSeq = 0;
  const mod = (module, verb, args) => send("mod", { module, verb, seq: ++modSeq, args: args || {} });

  const ACCENTS = {
    amber: "232,162,58", cyan: "58,199,232", violet: "167,139,250",
    green: "95,211,141", rose: "240,106,138", sand: "233,230,223",
  };

  const $ = (s, r) => (r || document).querySelector(s);
  const esc = (s) => String(s == null ? "" : s).replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const te = (en, ar) => esc(tr(en, ar));
  const loc = (text) => EL.loc(text);          // built-in names and host messages, see ar.js
  const cnt = (n, noun, after) => EL.arCount(n, noun, after);
  const base = (p) => String(p || "").split(/[\\/]/).filter(Boolean).pop() || "";

  function defaultRail() {
    return { style: "flat", width: 196, showCounts: true, compact: false, categoriesCollapsed: false, categoryOrder: [], hiddenCategories: [], hiddenTabs: [] };
  }

  function defaultSettings() {
    return {
      hotkey: "Ctrl+Alt+L", hideOnBlur: false, showInTaskbar: true, closeAction: "tray", closeAfterLaunch: true, startWithWindows: false,
      view: "grid", accent: "amber", compact: false, showClock: true,
      tidyFolder: "", watchDesktop: true, autoTidy: false, lastImportBatch: "",
      backdrop: "mica", colorCategories: true, catColors: {}, updateFeed: "", autoUpdate: true, lastUpdateCheck: "",
      captureHotkey: "Ctrl+Alt+N", captureFolder: "", fileSearch: true, askBackend: "ollama", localModel: "qwen2.5:14b-instruct",
      activeProfile: "", profiles: [], staleDays: 90, gamesSort: "last",
      setupDone: false, language: "en", modules: {}, theme: {}, rail: defaultRail(), keymap: {}, layouts: [],
      ai: { providers: [], defaultAsk: "ollama", deepAsk: "", workspaceRoot: "", lastPlanId: "" },
      updater: { sources: {}, excludedIds: [], holds: {}, blocklist: ["onedrive", "python"], cadence: "weekly", preventAutoRestart: true, preventAutoLaunch: false, autoCloseRev: 1 }, packs: [],
    };
  }

  const RAIL_OPTIONAL_TABS = [
    { id: "games", en: "Games", ar: "الألعاب" },
    { id: "actions", en: "Quick actions", ar: "إجراءات سريعة" },
    { id: "scanner", en: "Scan PC", ar: "فحص البرامج" },
    { id: "ai", en: "AI Hub", ar: "مركز الذكاء" },
    { id: "organize", en: "Organise", ar: "تنظيم" },
    { id: "updates", en: "Updates", ar: "التحديثات" },
    { id: "services", en: "Services", ar: "الخدمات" },
    { id: "running", en: "Running", ar: "يعمل" },
    { id: "missing", en: "Missing", ar: "مفقود" },
    { id: "stale", en: "Unused", ar: "غير مستخدم" },
    { id: "archive", en: "Archive", ar: "الأرشيف" },
  ];

  function ensureRail(s) {
    s = s || state.cfg.settings;
    s.rail = Object.assign(defaultRail(), s.rail || {});
    const r = s.rail;
    r.style = r.style === "pills" || r.style === "minimal" ? r.style : "flat";
    r.width = Math.max(156, Math.min(260, Number(r.width) || 196));
    r.showCounts = r.showCounts !== false;
    r.compact = !!r.compact;
    r.categoriesCollapsed = !!r.categoriesCollapsed;
    r.categoryOrder = Array.isArray(r.categoryOrder) ? r.categoryOrder.filter(Boolean) : [];
    r.hiddenCategories = Array.isArray(r.hiddenCategories) ? r.hiddenCategories.filter(Boolean) : [];
    r.hiddenTabs = Array.isArray(r.hiddenTabs) ? r.hiddenTabs.filter(Boolean) : [];
    return r;
  }

  const state = {
    cfg: { settings: defaultSettings(), apps: [], usage: {}, seedVersion: 0 },
    exists: {}, running: new Set(), icons: {}, covers: {},
    view: "home", q: "", sel: -1, items: [],
    startMenu: null, newProgs: null, games: null, desk: null, deskCount: 0, iconsVisible: true,
    hotkeyStatus: "off", version: "", configDir: "", systemInfo: "",
    brandName: "Elauncher", brandWordmark: "", editionActive: false, hasPacks: false, modules: [],
    currency: {
      source: "built-in baseline", updatedAtUtc: "", isLive: false,
      ratesUsd: {
        USD: 1, SAR: 3.75, AED: 3.6725, QAR: 3.64, KWD: 0.307, BHD: 0.376, OMR: 0.3845, JOD: 0.709,
        EGP: 49.5, MAD: 10.0, TND: 3.12, DZD: 134.0, IQD: 1310.0, EUR: 0.95, GBP: 0.79, JPY: 154.0,
        CAD: 1.43, AUD: 1.59, CHF: 0.89, CNY: 7.28, INR: 85.0, KRW: 1445.0, TRY: 35.1, BRL: 6.1,
        MXN: 20.2, SGD: 1.35, HKD: 7.77, NZD: 1.76, SEK: 11.0, NOK: 11.3, DKK: 7.08, PLN: 4.08,
        ZAR: 18.2, IDR: 16150, MYR: 4.48, PHP: 58.5, THB: 34.4, VND: 25400, PKR: 278.0, BDT: 119.5, NGN: 1545, RUB: 101,
      },
    },
    curPanel: { amount: "100", from: "USD", to: "SAR" },
    spot: null,
    askProviders: [{ id: "ollama", name: "Local (Ollama)", kind: "ollama", canTerminal: false }], captureFolder: "",
    keepOpen: false, modal: null, pickTarget: null, capturing: false, animate: true,
    imp: null, update: null, ownerPins: {}, pendingConfig: false,
    offline: new Set(), starter: [], winMode: "normal", picked: new Set(), anchor: "", files: {},
  };

  const GITHUB_REPO_URL = "https://github.com/H4z305/Elauncher";
  const GITHUB_ISSUES_URL = "https://github.com/H4z305/Elauncher/issues";
  const GITHUB_NEW_ISSUE_URL = "https://github.com/H4z305/Elauncher/issues/new";
  const GITHUB_RELEASES_URL = "https://github.com/H4z305/Elauncher/releases";

  function openRepoUrl(url) {
    if (PREVIEW) return toast("Preview — would open " + url);
    send("openExternalUrl", { url });
  }

  function starRepo() {
    openRepoUrl(GITHUB_REPO_URL);
    if (!PREVIEW) toast(tr("Opened GitHub — click the ★ Star button at the top right!", "تم فتح GitHub — اضغط زر ★ Star في أعلى الصفحة!"));
  }

  // ───────────────────────────── helpers ─────────────────────────────
  function slug(s) {
    const r = String(s).toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "");
    return r || "app";
  }
  function uniqueId(name, extraUsed) {
    const b = slug(name); let id = b, n = 2;
    const used = new Set(state.cfg.apps.map((a) => a.id));
    (extraUsed || []).forEach((x) => used.add(x));
    while (used.has(id)) id = b + "-" + n++;
    return id;
  }
  function hue(s) { let h = 0; for (const c of String(s)) h = (h * 31 + c.charCodeAt(0)) % 360; return h; }

  let commitT;
  function commit() {
    const now = Date.now();
    state.cfg.apps.forEach((a) => { if (!a.added) a.added = now; });
    clearTimeout(commitT);
    state.pendingConfig = true;
    commitT = setTimeout(flush, 120);
  }
  // Before the window goes away: a change made in the last moment must not be lost.
  function flush() {
    clearTimeout(commitT);
    if (!state.pendingConfig) return;
    state.pendingConfig = false;
    send("saveConfig", { config: state.cfg, basePins: state.ownerPins });
  }

  function toast(text, err, action) {
    const box = $("#toasts");
    const el = document.createElement("div");
    el.className = "toast" + (err ? " err" : "") + (action ? " act" : "");
    el.textContent = loc(text);
    if (action) {
      const b = document.createElement("button");
      b.textContent = action.label;
      b.onclick = () => { el.remove(); action.fn(); };
      el.appendChild(b);
    }
    box.appendChild(el);
    setTimeout(() => el.remove(), action ? 9000 : err ? 3600 : 2300);
  }

  const catOrder = () => {
    const seen = [];
    for (const a of visibleApps()) if (!seen.includes(a.cat)) seen.push(a.cat);
    const place = (c) => { const i = CATEGORIES.findIndex((x) => x.id === c); return i < 0 ? CATEGORIES.length : i; };
    seen.sort((a, b) => place(a) - place(b));   // the user's own categories keep their order after ours
    const pref = ensureRail().categoryOrder;
    if (!pref.length) return seen;
    const have = new Set(seen);
    const out = [];
    for (const c of pref) if (have.has(c) && !out.includes(c)) out.push(c);
    for (const c of seen) if (!out.includes(c)) out.push(c);
    return out;
  };
  function syncCategoryOrder() {
    const r = ensureRail();
    r.categoryOrder = catOrder().filter((c) => c !== "Games");
    return r.categoryOrder;
  }
  function moveCategory(cat, delta) {
    const ord = syncCategoryOrder();
    const i = ord.indexOf(cat), j = i + delta;
    if (i < 0 || j < 0 || j >= ord.length) return false;
    ord.splice(i, 1);
    ord.splice(j, 0, cat);
    commit(); state.animate = false; render();
    return true;
  }
  function reorderCategory(fromCat, targetCat) {
    if (!fromCat || !targetCat || fromCat === targetCat) return false;
    const ord = syncCategoryOrder();
    const fi = ord.indexOf(fromCat), ti = ord.indexOf(targetCat);
    if (fi < 0 || ti < 0) return false;
    ord.splice(fi, 1);
    const newTi = ord.indexOf(targetCat);
    ord.splice(newTi < 0 ? ord.length : newTi, 0, fromCat);
    commit(); state.animate = false; render();
    return true;
  }
  function toggleRailCategory(cat) {
    const r = ensureRail();
    const idx = r.hiddenCategories.indexOf(cat);
    const hiding = idx < 0;
    if (hiding) r.hiddenCategories.push(cat);
    else r.hiddenCategories.splice(idx, 1);
    if (hiding && state.view === "cat:" + cat) state.view = "all";
    commit(); state.animate = false; render();
    toast(hiding
      ? tr(`Hidden “${cat}” from sidebar`, `تم إخفاء «${loc(cat)}» من الشريط الجانبي`)
      : tr(`Shown “${cat}” in sidebar`, `تم إظهار «${loc(cat)}» في الشريط الجانبي`));
  }
  function renameCategory(oldCat, rawNew) {
    const next = String(rawNew || "").trim();
    if (!next || next === oldCat) return false;
    let count = 0;
    for (const a of state.cfg.apps) if (a.cat === oldCat) { a.cat = next; count++; }
    const s = state.cfg.settings;
    if (s.catColors && s.catColors[oldCat]) {
      if (!s.catColors[next]) s.catColors[next] = s.catColors[oldCat];
      delete s.catColors[oldCat];
    }
    const r = ensureRail();
    const mapList = (arr) => {
      const out = [];
      for (const item of arr) {
        const mapped = item === oldCat ? next : item;
        if (!out.includes(mapped)) out.push(mapped);
      }
      return out;
    };
    r.categoryOrder = mapList(r.categoryOrder);
    r.hiddenCategories = mapList(r.hiddenCategories);
    for (const p of (s.profiles || [])) if (Array.isArray(p.hideCats)) p.hideCats = mapList(p.hideCats);
    if (state.view === "cat:" + oldCat) state.view = "cat:" + next;
    commit(); state.animate = false; render();
    toast(tr(`Renamed “${oldCat}” to “${next}” (${count} apps)`, `تمت إعادة تسمية «${oldCat}» إلى «${next}» (${cnt(count, "app")})`));
    return true;
  }
  function openRenameCategory(cat) {
    openModal(`<div class="modal" style="width:min(400px,100%)">
      <header><h2>${esc(tr("Rename category", "إعادة تسمية الفئة"))}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <label class="f"><span>${esc(tr("CATEGORY NAME", "اسم الفئة"))}</span>
          <input class="in" id="rn-cat" value="${esc(cat)}" autofocus></label>
        <small class="muted">${esc(tr("Updates all apps in this category and keeps your sidebar order.", "يحدّث جميع التطبيقات في هذه الفئة ويحفظ ترتيب الشريط الجانبي."))}</small>
      </div>
      <footer><button class="btn" data-close>${esc(tr("Cancel", "إلغاء"))}</button><button class="btn primary" id="rn-ok">${esc(tr("Rename", "حفظ"))}</button></footer>
    </div>`, (ov) => {
      const inp = ov.querySelector("#rn-cat");
      if (inp) inp.select();
      const go = () => {
        const val = inp ? inp.value.trim() : "";
        if (!val) return toast(tr("Enter a category name.", "أدخل اسم الفئة."), true);
        closeModal();
        renameCategory(cat, val);
      };
      ov.querySelector("#rn-ok").onclick = go;
      if (inp) inp.onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); go(); } };
    });
  }
  function resetRail() {
    state.cfg.settings.rail = defaultRail();
    applyAccent(); commit(); state.animate = false; render();
    toast(tr("Sidebar reset to defaults", "تمت استعادة إعدادات الشريط الجانبي"));
  }
  const byId = (id) => state.cfg.apps.find((a) => a.id === id);
  const isOffline = (a) => state.offline.has(a.id);                       // on a drive that is not connected
  const isMissing = (a) => state.exists[a.id] === false && !isOffline(a);
  const isRunning = (a) => state.running.has(a.id);
  const isGame = (a) => a.cat === "Games";

  // ───────────────────────────── category colours ─────────────────────────────
  const CAT_PALETTE = {
    amber: "232,162,58", orange: "255,140,66", rose: "240,106,138", pink: "236,120,214", violet: "167,139,250",
    blue: "96,150,255", cyan: "58,199,232", teal: "46,196,182", green: "95,211,141", lime: "178,222,70", sand: "233,230,223",
  };
  const CAT_DEFAULTS = Object.assign(Object.fromEntries(CATEGORIES.map((c) => [c.id, c.color])), {
    Folders: "sand", Workspaces: "teal", Accounts: "violet", Inbox: "amber",
    "Local AI": "violet", Content: "rose", Dev: "cyan", Microsoft: "blue", System: "green", Network: "blue", Productivity: "orange", Apps: "blue",   // until 2.1.1; still there if the user put something in them
  });
  function catKey(cat) {
    const m = state.cfg.settings.catColors || {};
    if (m[cat] && CAT_PALETTE[m[cat]]) return m[cat];
    if (CAT_DEFAULTS[cat]) return CAT_DEFAULTS[cat];
    const keys = Object.keys(CAT_PALETTE);
    return keys[Math.abs(hue(cat)) % keys.length];
  }
  function catRgb(cat) { return state.cfg.settings.colorCategories ? CAT_PALETTE[catKey(cat)] : null; }
  function catStyle(cat) { const c = catRgb(cat); return c ? `--cat-rgb:${c}` : ""; }
  function rgbHue(rgb) {
    const [r, g, b] = rgb.split(",").map((x) => +x / 255);
    const mx = Math.max(r, g, b), mn = Math.min(r, g, b), d = mx - mn;
    if (!d) return 40;
    let h = mx === r ? ((g - b) / d) % 6 : mx === g ? (b - r) / d + 2 : (r - g) / d + 4;
    return Math.round(((h * 60) + 360) % 360);
  }
  function tileHue(a) {
    const c = catRgb(a.cat);
    return c ? (rgbHue(c) + (Math.abs(hue(a.name)) % 25) - 12 + 360) % 360 : hue(a.name);
  }

  function frecency(id) {
    const u = state.cfg.usage[id]; if (!u) return 0;
    const days = (Date.now() - u.last) / 86400000;
    return u.count * 2 + Math.max(0, 14 - days) * 3;
  }
  const byName = (a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" });
  const byPinThenName = (a, b) => {
    const oa = a.order > 0 ? a.order : 1e9, ob = b.order > 0 ? b.order : 1e9;
    if (oa !== ob) return oa - ob;
    return (b.pinned - a.pinned) || byName(a, b);
  };

  function fmtHotkey(s) {
    return String(s || "").split("+").map((p) => p.replace(/^Key/, "").replace(/^Digit/, "")
      .replace("Backquote", "`").replace("Comma", ",").replace("Period", ".").replace("Slash", "/")).join(" + ");
  }

  // ───────────────────────────── search ─────────────────────────────
  function tokenScore(a, t) {
    const n = a.name.toLowerCase();
    if (n === t) return 1000;
    if (n.startsWith(t)) return 800 - n.length;
    const wi = n.indexOf(" " + t); if (wi >= 0) return 700 - wi;
    const ci = n.indexOf(t); if (ci >= 0) return 600 - ci;
    const ac = n.split(/[\s\-_.]+/).filter(Boolean).map((w) => w[0]).join("");
    if (ac.startsWith(t) && t.length > 1) return 500;
    let i = 0; for (const ch of n) { if (ch === t[i]) i++; if (i === t.length) return 300 - n.length; }
    const hay = (a.note + " " + loc(a.note) + " " + appName(a) + " " + a.cat + " " + loc(a.cat) + " " + a.path + " " + (a.items || []).map((x) => x.label).join(" ")).toLowerCase();
    if (hay.includes(t)) return 200;
    return -1;
  }
  function search(q) {
    const toks = q.toLowerCase().split(/\s+/).filter(Boolean);
    const out = [];
    for (const a of visibleApps()) {
      let total = 0, ok = true;
      for (const t of toks) { const s = tokenScore(a, t); if (s < 0) { ok = false; break; } total += s; }
      if (ok) out.push({ a, s: total + Math.min(frecency(a.id), 40) + (a.pinned ? 15 : 0) });
    }
    return out.sort((x, y) => y.s - x.s || byName(x.a, y.a)).map((x) => x.a);
  }

  // ───────────────────────────── views ─────────────────────────────
  function gamesSections() {
    const st = (a) => state.stats[a.gameId] || { minutes: 0, last: 0 };
    const games = visibleApps().filter(isGame);
    const sort = state.cfg.settings.gamesSort || "last";
    const cmp = {
      last: (a, b) => st(b).last - st(a).last || byPinThenName(a, b),
      most: (a, b) => st(b).minutes - st(a).minutes || byPinThenName(a, b),
      name: (a, b) => byName(a, b),
    }[sort] || byPinThenName;
    const secs = [];
    const recent = games.filter((a) => st(a).last > Date.now() / 1000 - 86400 * 90).sort((a, b) => st(b).last - st(a).last).slice(0, 4);
    if (recent.length >= 2) secs.push({ title: tr("Continue playing", "واصل اللعب"), items: recent, poster: true, cat: "Games", plain: true });
    secs.push({ title: tr("Your games", "ألعابك"), items: games.sort(cmp), poster: true, cat: "Games", tools: true });
    return secs;
  }

  function computeSections() {
    const q = state.q.trim();
    const apps = visibleApps();
    if (q.startsWith("?") || q.startsWith("+")) return [];
    if (q.startsWith("/")) {
      const f = fileItems();
      return [{ title: f.length ? tr("Files", "الملفات") : "", items: f, cat: "Files" }];
    }
    if (q) {
      const r = search(q);
      const secs = [{ title: r.length ? tr("Results", "النتائج") : "", items: r }];
      const toks = q.toLowerCase().split(/\s+/).filter(Boolean);
      const acts = sysItems().filter((x) => toks.every((t) => (x.name + " " + x.note + " " + x.group + " " + x.hay).toLowerCase().includes(t))).slice(0, 5);
      if (acts.length) secs.push({ title: tr("Quick actions", "إجراءات سريعة"), items: acts, cat: "Quick actions" });
      const files = fileItems().slice(0, 8);
      if (files.length) secs.push({ title: tr("Files", "الملفات"), items: files, cat: "Files" });
      return secs;
    }
    const v = state.view;
    if (v === "home") {
      const prof = activeProfile();
      let pinned = prof && prof.pins && prof.pins.length
        ? prof.pins.map(byId).filter((a) => a && !a.archived)
        : apps.filter((a) => a.pinned).sort((a, b) => frecency(b.id) - frecency(a.id) || byName(a, b));
      const pinSet = new Set(pinned.map((a) => a.id));
      const recent = apps.filter((a) => (state.cfg.usage[a.id] || {}).last && !pinSet.has(a.id))
        .sort((a, b) => state.cfg.usage[b.id].last - state.cfg.usage[a.id].last).slice(0, 8);
      const secs = [];
      if (pinned.length) secs.push({ title: prof ? tr(`${prof.name} — pinned`, `${loc(prof.name)} — المثبّتة`) : tr("Pinned", "المثبّتة"), items: pinned });
      if (recent.length) secs.push({ title: tr("Recent", "الأخيرة"), items: recent });
      if (!pinned.length && !recent.length) {
        for (const c of catOrder()) secs.push({ title: loc(c), items: apps.filter((a) => a.cat === c).sort(byPinThenName) });
        secs.hint = tr("Nothing pinned yet — hover an app and click ★ to pin it here and in the tray menu.", "لم تثبّت شيئاً بعد — مرّر المؤشر فوق تطبيق وانقر ★ لتثبيته هنا وفي قائمة شريط النظام.");
      }
      return secs;
    }
    if (v === "all") return catOrder().map((c) => ({ title: loc(c), items: apps.filter((a) => a.cat === c).sort(byPinThenName), cat: c }));
    if (v === "games") return gamesSections();
    if (v === "running") return [{ title: tr("Running now", "يعمل الآن"), items: apps.filter(isRunning).sort(byName) }];
    if (v === "actions") {
      const by = {};
      sysItems().forEach((x) => { (by[x.group] = by[x.group] || []).push(x); });
      return Object.keys(by).map((g) => ({ title: loc(g), items: by[g], cat: "Quick actions" }));
    }
    if (v === "stale") return [{ title: tr(`Not opened in ${state.cfg.settings.staleDays || 90}+ days`, `لم تُفتح منذ ${cnt(state.cfg.settings.staleDays || 90, "day")} أو أكثر`), items: staleEntries().sort(byName), stale: true }];
    if (v === "archive") return [{ title: tr("Archive", "الأرشيف"), items: state.cfg.apps.filter((a) => a.archived).sort(byName), archive: true }];
    if (v.startsWith("cat:")) {
      const c = v.slice(4);
      return [{ title: loc(c), items: apps.filter((a) => a.cat === c).sort(byPinThenName), cat: c }];
    }
    return [];
  }

  // ───────────────────────────── render ─────────────────────────────
  function tileHtml(a) {
    if (a.kind === "group") {
      const n = (a.items || []).length;
      return `<span class="tile stack" style="--h:${tileHue(a)}" title="${te(`${n} items`, cnt(n, "entry"))}">${a.mode === "all" ? "▶▶" : "▦"}</span>`;
    }
    return `<span class="tile" style="--h:${tileHue(a)}">${esc((a.name.trim()[0] || "?").toUpperCase())}</span>`;
  }

  function iconHtml(a) {
    const url = state.icons[a.id];
    return `<div class="ico">${url ? `<img src="${esc(url)}" alt="" draggable="false" data-id="${esc(a.id)}">` : tileHtml(a)}</div>`;
  }

  function noteFor(a) {
    if (isOffline(a)) return tr("Drive not connected", "القرص غير موصول");
    if (isMissing(a)) return tr("Not found. Open Missing to fix it.", "غير موجود. افتح «مفقود» لإصلاحه.");
    if (a.kind === "group") {
      const n = (a.items || []).length;
      return loc(a.note) || (a.mode === "all" ? tr(`Starts ${n} apps`, `يشغّل ${cnt(n, "app", true)}`) : tr(`${n} actions`, cnt(n, "action")));
    }
    return loc(a.note);
  }

  // The starter folders and workspace get their Arabic name until the user renames them.
  const appName = (a) => (a.kind === "folder" && /^(Downloads|Documents)$/.test(a.name)) || (a.kind === "group" && a.name === "AI stack") ? loc(a.name) : a.name;

  function badgeHtml(a, num) {
    return `<div class="badge">
      ${isRunning(a) ? `<span class="dot" title="${a.port ? te("Up on :" + a.port, "يعمل على المنفذ " + a.port) : te("Running", "يعمل")}"></span>` : ""}
      <button class="pin" data-act="pin" tabindex="-1" title="${a.pinned ? te("Unpin", "إلغاء التثبيت") : te("Pin to Home & tray", "تثبيت في الرئيسية وشريط النظام")}">${a.pinned ? "★" : "☆"}</button>
      ${num ? `<span class="num">${num}</span>` : ""}
    </div>`;
  }

  // Cards are options of one list. The search field keeps the focus and points at the current one.
  const optionAttrs = (a, idx, label) => `role="option" id="opt-${idx}" aria-selected="${state.picked.has(a.id)}" aria-label="${esc(label)}"`;
  const tickHtml = () => `<span class="tick" data-act="tick" aria-hidden="true" title="${te("Select  (Ctrl+click)", "تحديد  (Ctrl+نقرة)")}"><svg viewBox="0 0 16 16" width="12" height="12"><path d="M3 8.5 6.5 12 13 4.5" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/></svg></span>`;
  function cardLabel(a) {
    return [appName(a), noteFor(a), loc(a.cat), isRunning(a) ? tr("running", "يعمل") : "", a.pinned ? tr("pinned", "مثبّت") : ""].filter(Boolean).join(", ");
  }

  function ptimeHtml(a) {
    const st = state.stats[a.gameId];
    if (!st || !st.minutes) return "";
    const h = st.minutes / 60;
    const hrs = h >= 10 ? Math.round(h) : h.toFixed(1);
    const label = h >= 1 ? tr(`${hrs} h`, `${hrs} ساعة`) : tr(`${st.minutes} min`, `${st.minutes} دقيقة`);
    let ago = "";
    if (st.last) {
      const d = Math.floor((Date.now() / 1000 - st.last) / 86400);
      ago = d <= 0 ? tr(" · today", " · اليوم") : d === 1 ? tr(" · yesterday", " · أمس") : d < 60 ? tr(` · ${d} d ago`, ` · قبل ${cnt(d, "day", true)}`) : "";
    }
    return `<div class="ptime">${label}${ago}</div>`;
  }

  function cardHtml(a, idx, num) {
    if (a.virtual) return virtualCard(a, idx, num);
    const cls = ["card"];
    if (a.pinned) cls.push("pinned");
    if (isMissing(a) || isOffline(a)) cls.push("missing");
    if (isRunning(a)) cls.push("running");
    if (a.kind === "group") cls.push("group");
    if (idx === state.sel) cls.push("sel");
    if (state.picked.has(a.id)) cls.push("picked");
    return `<div class="${cls.join(" ")}" ${optionAttrs(a, idx, cardLabel(a))} draggable="true" data-id="${esc(a.id)}" data-i="${idx}" style="--i:${Math.min(idx, 24)};${catStyle(a.cat)}" title="${esc(a.kind === "group" ? a.name : a.name + "\n" + (state.files[a.id] || a.path))}">
      ${tickHtml()}${iconHtml(a)}
      <div class="meta"><div class="nm">${esc(appName(a))}</div><div class="nt">${esc(noteFor(a))}</div></div>
      ${badgeHtml(a, num)}
    </div>`;
  }

  function posterHtml(a, idx, num) {
    const cover = state.covers[a.id];
    const cls = ["poster"];
    if (state.picked.has(a.id)) cls.push("picked");
    if (isMissing(a) || isOffline(a)) cls.push("missing");
    if (isRunning(a)) cls.push("running");
    if (idx === state.sel) cls.push("sel");
    const art = cover
      ? `<img src="${esc(cover)}" alt="" draggable="false" data-cover="1" data-id="${esc(a.id)}">`
      : (state.icons[a.id]
        ? `<div class="pfallback"><img class="picon" src="${esc(state.icons[a.id])}" alt="" draggable="false" data-id="${esc(a.id)}"></div>`
        : `<div class="pfallback" style="--h:${hue(a.name)}"><span>${esc((a.name.trim()[0] || "?").toUpperCase())}</span></div>`);
    return `<div class="${cls.join(" ")}" ${optionAttrs(a, idx, cardLabel(a))} draggable="true" data-id="${esc(a.id)}" data-i="${idx}" style="--i:${Math.min(idx, 30)};${catStyle(a.cat)}" title="${esc(a.name)}">
      <div class="art">${tickHtml()}${art}
        <div class="play">▶</div>
        ${isRunning(a) ? '<span class="dot"></span>' : ""}
        <button class="pin" data-act="pin" tabindex="-1" title="${a.pinned ? te("Unpin", "إلغاء التثبيت") : te("Pin to Home & tray", "تثبيت في الرئيسية وشريط النظام")}">${a.pinned ? "★" : "☆"}</button>
        ${num ? `<span class="num">${num}</span>` : ""}
      </div>
      <div class="pname">${esc(a.name)}</div>${ptimeHtml(a)}
    </div>`;
  }

  function applyBrand() {
    const brand = state.brandName || "Elauncher";
    document.title = brand;
    const brEl = $("#brand");
    if (brEl) brEl.title = brand;
    const wm = $("#wordmark");
    if (wm) {
      const label = state.brandWordmark || brand.toLowerCase().replace(/ launcher$/i, "").replace(/\s+/g, "");
      wm.innerHTML = `${esc(label)}<span id="cursor">_</span>`;
    }
  }

  const CUR_ALIASES = {
    $: "USD", usd: "USD", dollar: "USD", dollars: "USD", "دولار": "USD",
    "€": "EUR", eur: "EUR", euro: "EUR", euros: "EUR", "يورو": "EUR",
    "£": "GBP", gbp: "GBP", pound: "GBP", pounds: "GBP", "باوند": "GBP", "استرليني": "GBP",
    "¥": "JPY", jpy: "JPY", yen: "JPY", "ين": "JPY",
    "﷼": "SAR", sar: "SAR", sr: "SAR", riyal: "SAR", riyals: "SAR", "ريال": "SAR",
    aed: "AED", dirham: "AED", dirhams: "AED", "درهم": "AED",
    qar: "QAR", kwd: "KWD", "دينار": "KWD", bhd: "BHD", omr: "OMR", jod: "JOD",
    egp: "EGP", "جنيه": "EGP", mad: "MAD", tnd: "TND", dzd: "DZD", iqd: "IQD",
    try: "TRY", "₺": "TRY", lira: "TRY",
    cad: "CAD", aud: "AUD", chf: "CHF", cny: "CNY", rmb: "CNY", inr: "INR", "₹": "INR",
    krw: "KRW", brl: "BRL", mxn: "MXN", sgd: "SGD", hkd: "HKD", nzd: "NZD",
    sek: "SEK", nok: "NOK", dkk: "DKK", pln: "PLN", zar: "ZAR", idr: "IDR",
    myr: "MYR", php: "PHP", thb: "THB", vnd: "VND", pkr: "PKR", bdt: "BDT", ngn: "NGN", rub: "RUB",
  };

  function normCur(tok) {
    if (!tok) return "";
    const low = String(tok).trim().toLowerCase();
    if (CUR_ALIASES[low]) return CUR_ALIASES[low];
    const up = low.toUpperCase();
    const rates = (state.currency && state.currency.ratesUsd) || {};
    return rates[up] ? up : "";
  }

  function fmtCurVal(v) {
    if (!Number.isFinite(v)) return "";
    if (Math.abs(v) >= 1000) return v.toLocaleString("en-US", { maximumFractionDigits: 2, minimumFractionDigits: 2 });
    if (Math.abs(v) >= 1) return v.toLocaleString("en-US", { maximumFractionDigits: 2, minimumFractionDigits: 2 });
    return v.toLocaleString("en-US", { maximumFractionDigits: 4 });
  }

  function tryConvertCur(amount, fromCode, toCode) {
    const rates = (state.currency && state.currency.ratesUsd) || {};
    const rf = rates[fromCode], rt = rates[toCode];
    if (!rf || !rt) return null;
    const val = amount * (rt / rf);
    return Number.isFinite(val) ? val : null;
  }

  function safeEvalArithmetic(expr) {
    const s = String(expr || "").trim();
    if (!/^[0-9+\-*/().%\s]+$/.test(s) || !/\d/.test(s)) return null;
    let i = 0;
    const skipWs = () => { while (i < s.length && s[i] === " ") i++; };
    function parseNumOrGroup() {
      skipWs();
      if (s[i] === "(") {
        i++;
        const v = parseExpr();
        skipWs();
        if (s[i] !== ")") return NaN;
        i++;
        return v;
      }
      if (s[i] === "-" || s[i] === "+") {
        const sign = s[i++] === "-" ? -1 : 1;
        return sign * parseNumOrGroup();
      }
      const m = /^[0-9]+(?:\.[0-9]+)?/.exec(s.slice(i));
      if (!m) return NaN;
      i += m[0].length;
      let val = parseFloat(m[0]);
      skipWs();
      if (s[i] === "%") { i++; val /= 100; }
      return val;
    }
    function parseTerm() {
      let left = parseNumOrGroup();
      while (true) {
        skipWs();
        const op = s[i];
        if (op !== "*" && op !== "/") break;
        i++;
        const right = parseNumOrGroup();
        left = op === "*" ? left * right : (right === 0 ? NaN : left / right);
      }
      return left;
    }
    function parseExpr() {
      let left = parseTerm();
      while (true) {
        skipWs();
        const op = s[i];
        if (op !== "+" && op !== "-") break;
        i++;
        const right = parseTerm();
        left = op === "+" ? left + right : left - right;
      }
      return left;
    }
    const res = parseExpr();
    skipWs();
    if (i !== s.length || !Number.isFinite(res)) return null;
    return res;
  }

  function evalSpotlightQuery(q) {
    const t = String(q || "").trim();
    if (!t) return null;

    if (/^(cur|currency|fx|convert|صرف|عملات|تحويل)$/i.test(t)) {
      const amt = parseFloat(state.curPanel.amount) || 100;
      const from = state.curPanel.from || "USD";
      const to = state.curPanel.to || "SAR";
      const res = tryConvertCur(amt, from, to);
      return { kind: "currency-panel", amount: amt, from, to, result: res, copyText: res != null ? `${fmtCurVal(res)} ${to}` : "" };
    }

    // Direct patterns: "100 usd to sar", "$100 in sar", "250 sar eur", "100 ريال الى دولار"
    const mPair = t.match(/^(?:([$€£¥₺₹﷼])\s*)?([0-9][0-9,]*(?:\.[0-9]+)?)\s*([^\s0-9,]+)?(?:\s+(?:to|in|as|->|=>|الى|إلى|لـ?|ل)\s*|\s+)([^\s0-9,]+)$/i);
    if (mPair) {
      const num = parseFloat(mPair[2].replace(/,/g, ""));
      const from = normCur(mPair[3] || mPair[1]);
      const to = normCur(mPair[4]);
      if (Number.isFinite(num) && from && to) {
        const res = tryConvertCur(num, from, to);
        if (res != null) {
          return { kind: "currency", amount: num, from, to, result: res, copyText: `${fmtCurVal(res)} ${to}` };
        }
      }
    }

    // Single source currency: "100 usd", "$50", "250 sar", "500 ريال"
    const mSingle = t.match(/^(?:([$€£¥₺₹﷼])\s*)?([0-9][0-9,]*(?:\.[0-9]+)?)\s*([^\s0-9,]+)?$/i);
    if (mSingle) {
      const num = parseFloat(mSingle[2].replace(/,/g, ""));
      const from = normCur(mSingle[3] || mSingle[1]);
      if (Number.isFinite(num) && from) {
        const targets = ["SAR", "USD", "AED", "EUR", "GBP", "JPY"].filter((c) => c !== from).slice(0, 4);
        const multi = targets.map((to) => ({ to, result: tryConvertCur(num, from, to) })).filter((x) => x.result != null);
        if (multi.length) {
          return {
            kind: "currency-multi", amount: num, from, to: multi[0].to, result: multi[0].result,
            multi, copyText: `${fmtCurVal(multi[0].result)} ${multi[0].to}`,
          };
        }
      }
    }

    // Percentage expression: "15% of 400"
    const mPct = t.match(/^([0-9]+(?:\.[0-9]+)?)\s*%\s+of\s+([0-9][0-9,]*(?:\.[0-9]+)?)$/i);
    if (mPct) {
      const p = parseFloat(mPct[1]), baseVal = parseFloat(mPct[2].replace(/,/g, ""));
      if (Number.isFinite(p) && Number.isFinite(baseVal)) {
        const res = (p / 100) * baseVal;
        const txt = fmtCurVal(res);
        return { kind: "calc", expr: t, resultText: txt, copyText: txt };
      }
    }

    // Plain arithmetic when it has at least one operator (+, -, *, /, %)
    if (/[+\-*/%]/.test(t) && !/^[a-zA-Z]:/.test(t)) {
      const val = safeEvalArithmetic(t);
      if (val != null) {
        const txt = Number.isInteger(val) ? String(val) : String(Number(val.toFixed(6)));
        return { kind: "calc", expr: t, resultText: txt, copyText: txt };
      }
    }

    if (/^(feedback|bug|report|issue|suggest|feature|star|github|ملاحظات|بلاغ|عطل|نجمة)$/i.test(t)) {
      const isStar = /^(star|github|نجمة)$/i.test(t);
      return { kind: "feedback", defaultAction: isStar ? "star" : "feedback" };
    }

    return null;
  }

  function renderSpotlightCard(spot) {
    if (!spot) return "";
    const ratesObj = (state.currency && state.currency.ratesUsd) || {};
    const codes = Object.keys(ratesObj).sort();
    const rateInfo = state.currency || {};
    const badge = rateInfo.isLive
      ? tr(`Live (${rateInfo.source})`, `مباشر (${rateInfo.source})`)
      : tr("Offline baseline rates", "أسعار مدمجة (دون اتصال)");

    if (spot.kind === "currency-panel") {
      return `<div class="wu-head-card" id="spot-card" style="margin-bottom:10px;align-items:center;flex-wrap:wrap">
        <div style="display:flex;flex-direction:column;gap:8px;flex:1;min-width:260px">
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
            <b>${esc(tr("Currency Converter", "محوّل العملات"))}</b>
            <span class="chip ${rateInfo.isLive ? "ok" : "dim"}">${esc(badge)}</span>
          </div>
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
            <input type="number" step="any" class="in" id="cur-amt" value="${esc(state.curPanel.amount)}" style="width:110px">
            <select class="in sc-select" id="cur-from">${codes.map((c) => `<option value="${esc(c)}" ${c === spot.from ? "selected" : ""}>${esc(c)}</option>`).join("")}</select>
            <button type="button" class="btn small" id="cur-swap" title="${esc(tr("Swap currencies", "تبديل"))}">↔</button>
            <select class="in sc-select" id="cur-to">${codes.map((c) => `<option value="${esc(c)}" ${c === spot.to ? "selected" : ""}>${esc(c)}</option>`).join("")}</select>
            <b style="font-size:1.1rem;color:var(--accent-soft)" id="cur-out">${esc(spot.result != null ? `${fmtCurVal(spot.result)} ${spot.to}` : "—")}</b>
          </div>
        </div>
        <div class="sc-bulk">
          <button type="button" class="btn small" id="cur-refresh">${esc(tr("Refresh rates", "تحديث الأسعار"))}</button>
          <button type="button" class="btn small primary" id="spot-copy">${esc(tr("Copy", "نسخ"))}</button>
        </div>
      </div>`;
    }

    if (spot.kind === "currency") {
      return `<div class="wu-head-card" id="spot-card" style="margin-bottom:10px;align-items:center">
        <div>
          <div class="hint">${esc(fmtCurVal(spot.amount))} ${esc(spot.from)} = <span class="chip ${rateInfo.isLive ? "ok" : "dim"}">${esc(badge)}</span></div>
          <b style="font-size:1.25rem;color:var(--accent-soft)">${esc(fmtCurVal(spot.result))} ${esc(spot.to)}</b>
        </div>
        <div class="sc-bulk">
          <button type="button" class="btn small" id="cur-swap-direct" data-from="${esc(spot.to)}" data-to="${esc(spot.from)}" data-amt="${esc(spot.amount)}">↔ ${esc(spot.to)} → ${esc(spot.from)}</button>
          <button type="button" class="btn small primary" id="spot-copy">${esc(tr("Copy", "نسخ"))} (Enter)</button>
        </div>
      </div>`;
    }

    if (spot.kind === "currency-multi") {
      return `<div class="wu-head-card" id="spot-card" style="margin-bottom:10px;align-items:center;flex-wrap:wrap">
        <div>
          <div class="hint">${esc(fmtCurVal(spot.amount))} ${esc(spot.from)} = <span class="chip ${rateInfo.isLive ? "ok" : "dim"}">${esc(badge)}</span></div>
          <div style="display:flex;gap:12px;flex-wrap:wrap;margin-top:4px">
            ${spot.multi.map((m) => `<span><b style="color:var(--accent-soft)">${esc(fmtCurVal(m.result))}</b> <span class="chip dim">${esc(m.to)}</span></span>`).join("")}
          </div>
        </div>
        <div class="sc-bulk">
          <button type="button" class="btn small primary" id="spot-copy">${esc(tr("Copy", "نسخ"))} ${esc(spot.to)}</button>
        </div>
      </div>`;
    }

    if (spot.kind === "feedback") {
      return `<div class="wu-head-card" id="spot-card" style="margin-bottom:10px;align-items:center;flex-wrap:wrap">
        <div>
          <b>${esc(tr("Feedback & GitHub", "الملاحظات و GitHub"))}</b>
          <div class="hint" style="padding:2px 0 0">${esc(tr("Open the quick report form or give H4z305/Elauncher a star on GitHub.", "افتح نموذج الملاحظات السريع أو امنح H4z305/Elauncher نجمة على GitHub."))}</div>
        </div>
        <div class="sc-bulk">
          <button type="button" class="btn small ${spot.defaultAction === "feedback" ? "primary" : ""}" id="spot-feedback">${esc(tr("Send feedback…", "إرسال ملاحظات…"))}</button>
          <button type="button" class="btn small ${spot.defaultAction === "star" ? "primary" : ""}" id="spot-star">${esc(tr("★ Star on GitHub", "★ نجمة على GitHub"))}</button>
        </div>
      </div>`;
    }

    return `<div class="wu-head-card" id="spot-card" style="margin-bottom:10px;align-items:center">
      <div>
        <div class="hint">${esc(spot.expr)} =</div>
        <b style="font-size:1.25rem;color:var(--accent-soft)">${esc(spot.resultText)}</b>
      </div>
      <button type="button" class="btn small primary" id="spot-copy">${esc(tr("Copy", "نسخ"))} (Enter)</button>
    </div>`;
  }

  function render() {
    applyBrand();
    applyDirection();
    document.body.classList.toggle("settings-open", state.view === "settings" && !state.q);
    renderRail();
    renderMain();
    renderStatus();
  }

  function isAr() {
    return state.cfg && state.cfg.settings && state.cfg.settings.language === "ar";
  }

  function tr(en, ar) {
    return isAr() ? ar : en;
  }

  // Tooltips and names of the fixed controls in index.html.
  const SHELL = {
    search: ["", "", "Search apps, files, or ask AI", "ابحث في التطبيقات والملفات أو اسأل الذكاء"],
    btnView: ["Grid / list  (Ctrl+G)", "شبكة أو قائمة  (Ctrl+G)", "Toggle grid or list view", "التبديل بين الشبكة والقائمة"],
    btnAdd: ["Add an app  (Ctrl+N)", "إضافة تطبيق  (Ctrl+N)", "Add an app", "إضافة تطبيق"],
    btnCompact: ["Compact side panel  (Ctrl+M)", "لوحة جانبية مصغّرة  (Ctrl+M)", "Toggle compact side panel", "تبديل اللوحة الجانبية المصغّرة"],
    btnKeep: ["Keep open (don't hide when I click away)", "إبقاء النافذة مفتوحة (لا تُخفَ عند النقر خارجها)", "Keep window open", "إبقاء النافذة مفتوحة"],
    btnDesk: ["", "", "Toggle desktop icons", "إظهار أيقونات سطح المكتب أو إخفاؤها"],
    btnSettings: ["Settings  (Ctrl+,)", "الإعدادات  (Ctrl+,)", "Settings", "الإعدادات"],
    btnMenu: ["Window and quit", "النافذة والإنهاء", "Window menu", "قائمة النافذة"],
    btnMin: ["Minimize", "تصغير", "Minimize window", "تصغير النافذة"],
    tools: ["", "", "Launcher tools", "أدوات المشغّل"],
    rail: ["", "", "Categories", "الفئات"],
    selbar: ["", "", "Selected apps", "التطبيقات المحددة"],
  };

  function applyDirection() {
    const lang = isAr() ? "ar" : "en";
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === "ar" ? "rtl" : "ltr";
    document.body.classList.toggle("rtl", lang === "ar");
    const sr = $("#search");
    if (sr) sr.placeholder = tr("Search apps — or paste a URL / path", "ابحث عن التطبيقات — أو الصق رابطاً أو مساراً");
    for (const id in SHELL) {
      const el = $("#" + id), [title, titleAr, label, labelAr] = SHELL[id];
      if (title) el.title = tr(title, titleAr);
      el.setAttribute("aria-label", tr(label, labelAr));
    }
    const name = (el, text, keys) => { el.title = text + (keys ? `  (${keys})` : ""); el.setAttribute("aria-label", text); };
    const full = state.winMode === "fullscreen", max = state.winMode === "maximized";
    name($("#btnFull"), full ? tr("Leave full screen", "الخروج من ملء الشاشة") : tr("Full screen", "ملء الشاشة"), fmtHotkey(keyFor("app:fullscreen", "F11")));
    name($("#btnMax"), max ? tr("Restore size", "استعادة الحجم") : tr("Maximize", "تكبير"));
    name($("#btnClose"), { tray: tr("Hide in the tray", "إخفاء في شريط النظام"), minimize: tr("Minimize to the taskbar", "تصغير إلى شريط المهام"), quit: tr("Quit", "إنهاء"), ask: tr("Close", "إغلاق") }[state.cfg.settings.closeAction] || tr("Close", "إغلاق"),
      tr("Shift+click to choose", "Shift+نقرة للاختيار"));
    document.body.dataset.window = state.winMode;
  }

  function applyRailAttrs(s) {
    const r = ensureRail(s);
    const docEl = document.documentElement;
    docEl.dataset.railStyle = r.style;
    docEl.dataset.railCounts = r.showCounts ? "on" : "off";
    docEl.dataset.railCompact = r.compact ? "on" : "off";
    docEl.style.setProperty("--rail-w", `${r.width}px`);
    return r;
  }

  function renderRail() {
    const apps = visibleApps();
    const all = state.cfg.apps;
    const s = state.cfg.settings;
    const rail = applyRailAttrs(s);
    const hiddenCats = new Set(rail.hiddenCategories);
    const hiddenTabs = new Set(rail.hiddenTabs);
    const nRun = apps.filter(isRunning).length;
    const nMiss = apps.filter((a) => isMissing(a) || isOffline(a)).length;
    const nGames = apps.filter(isGame).length;
    const nStale = staleEntries().length;
    const nArch = all.filter((a) => a.archived).length;
    const on = (k) => state.view === k && !state.q;
    const lbl = (text) => `<span class="tlbl">${esc(text)}</span>`;
    const tab = (key, label, n, cls) =>
      `<button type="button" class="tab ${on(key) ? "active" : ""} ${cls || ""}" data-view="${esc(key)}" title="${esc(label)}">${lbl(label)}${n == null ? "" : `<span class="n">${n}</span>`}</button>`;
    const prof = activeProfile();
    const gamesHidden = !!(prof && (prof.hideCats || []).includes("Games")) || hiddenTabs.has("games");
    let h = tab("home", tr("Home", "الرئيسية")) + tab("all", tr("All apps", "كل التطبيقات"), apps.length) + (gamesHidden ? "" : tab("games", tr("Games", "الألعاب"), nGames)) + '<div class="railsep"></div>';

    const allCats = catOrder().filter((c) => c !== "Games");
    const visibleCats = allCats.filter((c) => !hiddenCats.has(c));
    const hiddenCatCount = allCats.length - visibleCats.length;
    const collapsed = !!rail.categoriesCollapsed;
    h += `<div class="railhead">` +
      `<button type="button" class="railhead-toggle" data-rail-act="toggle-cats" aria-expanded="${!collapsed}" title="${esc(tr("Collapse or expand categories", "طي أو توسيع الفئات"))}">` +
      `<span>${collapsed ? "▸" : "▾"}</span><span>${esc(tr("Categories", "الفئات"))}</span>` +
      `${hiddenCatCount > 0 ? `<span style="opacity:.75">(${visibleCats.length}/${allCats.length})</span>` : ""}` +
      `</button>` +
      `<button type="button" class="railhead-btn" data-rail-act="customize" title="${esc(tr("Customize sidebar", "تخصيص الشريط الجانبي"))}" aria-label="${esc(tr("Customize sidebar", "تخصيص الشريط الجانبي"))}">⚙</button>` +
      `</div>`;

    if (!collapsed) {
      for (const c of visibleCats) {
        h += `<button type="button" class="tab ${on("cat:" + c) ? "active" : ""}" draggable="true" data-view="cat:${esc(c)}" data-cat="${esc(c)}" style="${catStyle(c)}" title="${esc(loc(c))}">` +
          `<span class="cdot"></span>${lbl(loc(c))}<span class="n">${apps.filter((a) => a.cat === c).length}</span></button>`;
      }
    }

    const utilHtml = [];
    if (!hiddenTabs.has("actions")) utilHtml.push(tab("actions", tr("Quick actions", "إجراءات سريعة"), (state.sysActions || []).length || null));
    if (!hiddenTabs.has("scanner")) utilHtml.push(tab("scanner", tr("Scan PC", "فحص البرامج")));
    if (!hiddenTabs.has("ai")) utilHtml.push(tab("ai", tr("AI Hub", "مركز الذكاء")));
    if (!hiddenTabs.has("organize")) utilHtml.push(tab("organize", tr("Organise", "تنظيم")));
    const pendingUpd = EL.views.updates ? EL.views.updates.pendingCount() : 0;
    if (!hiddenTabs.has("updates")) utilHtml.push(tab("updates", tr("Updates", "التحديثات"), pendingUpd || null));
    const svcs = (state.services && state.services.items) || [];
    if (!hiddenTabs.has("services") && (state.hasPacks || svcs.length > 0)) {
      const sbad = svcs.some((i) => i.state === "down"), swarn = svcs.some((i) => i.state === "warn");
      utilHtml.push(`<button type="button" class="tab ${on("services") ? "active" : ""}" data-view="services" title="${esc(tr("Services", "الخدمات"))}"><span class="fdot ${svcs.length ? (sbad ? "down" : swarn ? "warn" : "up") : "off"}"></span>${lbl(tr("Services", "الخدمات"))}</button>`);
    }
    if (utilHtml.length) h += '<div class="railsep"></div>' + utilHtml.join("");

    const stateHtml = [];
    if (nRun && !hiddenTabs.has("running")) stateHtml.push(`<button type="button" class="tab ${on("running") ? "active" : ""}" data-view="running" title="${esc(tr("Running", "يعمل"))}"><span class="run"></span>${lbl(tr("Running", "يعمل"))}<span class="n">${nRun}</span></button>`);
    if (nMiss && !hiddenTabs.has("missing")) stateHtml.push(tab("missing", tr("Missing", "مفقود"), nMiss, "warn"));
    if (nStale && !hiddenTabs.has("stale")) stateHtml.push(tab("stale", tr("Unused", "غير مستخدم"), nStale));
    if (nArch && !hiddenTabs.has("archive")) stateHtml.push(tab("archive", tr("Archive", "الأرشيف"), nArch));
    if (stateHtml.length) h += '<div class="railsep"></div>' + stateHtml.join("");

    h += '<div class="railsep"></div>';
    h += tab("settings", tr("Settings", "الإعدادات"));
    const brandFoot = (state.brandName || "Elauncher").toLowerCase();
    h += `<div class="railfoot">${esc(brandFoot)}<br>v${esc(state.version || "2.2.0")}</div>`;
    $("#rail").innerHTML = h;
  }

  function bannerHtml() {
    if (state.q || state.view !== "home" || state.deskCount < 1) return "";
    return `<div class="banner" data-act="import">
      <div>${isAr()
        ? `لا يزال على سطح المكتب <b>${esc(cnt(state.deskCount, "shortcut"))}</b>`
        : `<b>${state.deskCount}</b> shortcut${state.deskCount === 1 ? "" : "s"} still on your desktop`}</div>
      <span>${te("Tidy them into the launcher", "انقلها إلى المشغّل")}</span><button class="btn primary" data-act="import">${te("Tidy desktop…", "تنظيم سطح المكتب…")}</button></div>`;
  }

  function renderMain() {
    const main = $("#main");
    const prevScroll = main.scrollTop;
    const secs = computeSections();
    const list = state.cfg.settings.view === "list" || state.cfg.settings.compact;
    state.items = [];
    let html = "";
    let idx = 0;
    const q = state.q.trim();
    state.spot = q ? evalSpotlightQuery(q) : null;
    const spotHtml = renderSpotlightCard(state.spot);

    if (!q && state.view === "services") {
      main.classList.add("no-anim");
      main.innerHTML = EL.views.services ? EL.views.services.render() : `<div class="empty"><h3>${te("Services unavailable", "الخدمات غير متاحة")}</h3></div>`;
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "scanner") {
      main.classList.add("no-anim");
      if (EL.views.scanner) {
        EL.views.scanner.ensureStarted();
        main.innerHTML = EL.views.scanner.render();
        EL.views.scanner.bind(main);
      } else {
        main.innerHTML = `<div class="empty"><h3>${te("Scanner unavailable", "الفاحص غير متاح")}</h3></div>`;
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "updates") {
      main.classList.add("no-anim");
      if (EL.views.updates) {
        EL.views.updates.ensureStarted();
        main.innerHTML = EL.views.updates.render();
        EL.views.updates.bind(main);
      } else {
        main.innerHTML = `<div class="empty"><h3>${te("Updater unavailable", "التحديثات غير متاحة")}</h3></div>`;
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "ai") {
      main.classList.add("no-anim");
      if (EL.views.ai) {
        EL.views.ai.ensureStarted();
        main.innerHTML = EL.views.ai.render();
        EL.views.ai.bind(main);
      } else {
        main.innerHTML = `<div class="empty"><h3>${te("AI Hub unavailable", "مركز الذكاء غير متاح")}</h3></div>`;
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "organize") {
      main.classList.add("no-anim");
      if (EL.views.organize) {
        main.innerHTML = EL.views.organize.render();
        EL.views.organize.bind(main);
      } else {
        main.innerHTML = `<div class="empty"><h3>${te("Organiser unavailable", "المنظّم غير متاح")}</h3></div>`;
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "missing") {
      main.classList.add("no-anim");
      main.innerHTML = missingHtml();
      state.animate = false;
      state.sel = -1;
      main.scrollTop = prevScroll;
      renderSelbar();
      return;
    }

    if (!q && state.view === "settings") {
      main.classList.add("no-anim");
      if (EL.views.settings) {
        main.innerHTML = EL.views.settings.render();
        EL.views.settings.bind(main);
      } else {
        main.innerHTML = `<div class="empty"><h3>${te("Settings unavailable", "الإعدادات غير متاحة")}</h3></div>`;
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    const kinlinkTile = (!q && state.view === "home" && EL.views.kinlink) ? EL.views.kinlink.renderTile() : "";
    if (q.startsWith("?")) {
      html = askHtml();
    } else if (q.startsWith("+")) {
      const t = q.replace(/^\+\s*/, "");
      html = `<div class="ask"><div class="askicon">+</div><div><b>${te("Quick capture", "التقاط ملاحظة سريعة")}</b>
        <p>${t ? esc(t) : te("Type a note after the +", "اكتب الملاحظة بعد علامة +")}</p><small>${isAr() ? "اضغط <kbd>Enter</kbd> لحفظها كملاحظة Markdown." : "Press <kbd>Enter</kbd> to save it as a markdown note."}</small></div></div>`;
    } else if (!q && (state.view === "home" || state.view === "all") && !state.cfg.apps.some((a) => a.kind !== "folder" && !a.archived)) {
      html = `${noticeHtml()}${kinlinkTile}<div class="empty start"><h3>${te("Let’s find your programs", "لنعثر على برامجك")}</h3>
        <p>${te("Elauncher looks at what is installed on this PC and sorts it into categories. You choose what to add.", "يبحث Elauncher عمّا هو مثبّت على هذا الجهاز ويصنّفه، وأنت تختار ما تضيفه.")}</p>
        <button class="btn primary big" data-act="scan">${te("Scan this PC", "فحص هذا الجهاز")}</button>
        <div class="start-more"><button class="btn" data-act="add">${te("Add one app", "إضافة تطبيق واحد")}</button><button class="btn" data-act="import">${te("Tidy desktop…", "تنظيم سطح المكتب…")}</button></div></div>`;
      const folders = visibleApps().filter((a) => a.kind === "folder");
      if (folders.length) {
        html += `<section class="section"><div class="sechead"><b>${esc(loc("Folders"))}</b></div><div class="grid ${list ? "list" : ""}" role="listbox" aria-multiselectable="true">`;
        for (const a of folders) { state.items.push(a.id); html += cardHtml(a, idx, idx + 1); idx++; }
        html += "</div></section>";
      }
    } else if (secs.every((s) => s.items.length === 0)) {
      if (spotHtml) {
        html = spotHtml;
      } else if (q) {
        html = `<div class="empty"><h3>${te(`No match for “${q}”`, `لا نتائج لـ «${q}»`)}</h3>
          <p>${isAr() ? "اضغط <kbd>Enter</kbd> لفتحه كرابط أو مسار، أو ابدأ بـ <kbd>?</kbd> لسؤال الذكاء." : "Press <kbd>Enter</kbd> to try opening it as a URL or path, or start with <kbd>?</kbd> to ask AI."}</p>
          <button class="btn" data-act="addQuery">${te(`Add “${q}” as an app…`, `إضافة «${q}» كتطبيق…`)}</button></div>`;
      } else if (state.view === "stale") {
        html = `<div class="empty"><h3>${te("Nothing is gathering dust", "لا توجد تطبيقات مهملة")}</h3><p>${te(`Everything here was opened within ${state.cfg.settings.staleDays || 90} days.`, `كل ما هنا فُتح خلال آخر ${cnt(state.cfg.settings.staleDays || 90, "day")}.`)}</p></div>`;
      } else if (state.view === "archive") {
        html = `<div class="empty"><h3>${te("The archive is empty", "الأرشيف فارغ")}</h3><p>${te("Right-click an entry → Archive to tuck it away without deleting it.", "انقر عنصراً بالزر الأيمن ثم «أرشفة» لإبعاده دون حذفه.")}</p></div>`;
      } else if (state.view === "actions") {
        html = `<div class="empty"><h3>${te("Loading quick actions…", "جارٍ تحميل الإجراءات السريعة…")}</h3></div>`;
      } else if (state.view === "running") {
        html = `<div class="empty"><h3>${te("Nothing running", "لا شيء يعمل")}</h3><p>${te("Apps you launch show up here with a live dot.", "تظهر هنا التطبيقات التي تشغّلها مع نقطة خضراء.")}</p></div>`;
      } else if (state.view === "games") {
        html = `<div class="empty"><h3>${te("Your game shelf is empty", "رف الألعاب فارغ")}</h3><p>${te("Pick the games you want one click away — straight from your Steam and Epic libraries.", "اختر من مكتبتي Steam وEpic الألعاب التي تريدها على بُعد نقرة.")}</p>
          <button class="btn primary" data-act="addGames">${te("Choose games…", "اختيار الألعاب…")}</button></div>`;
      } else {
        html = `${kinlinkTile}<div class="empty"><h3>${te("This category is empty", "هذه الفئة فارغة")}</h3><button class="btn" data-act="add">${te("Add an app", "إضافة تطبيق")}</button></div>`;
      }
    } else {
      const allCatsBar = (!q && state.view === "all")
        ? `<div class="sc-actions-bar" style="margin-bottom:14px">
            <span class="muted">${esc(tr("Drag over empty space or press Ctrl+A to select several apps.", "اسحب فوق مساحة فارغة أو اضغط Ctrl+A لتحديد عدة تطبيقات."))}</span>
            <div class="sc-bulk">
              <button type="button" class="btn small" id="all-go-scan">${esc(tr("Scan this PC", "فحص هذا الجهاز"))}</button>
              <button type="button" class="btn small" id="all-categorise">${esc(tr("Sort again…", "إعادة التصنيف…"))}</button>
            </div>
          </div>`
        : "";
      html += spotHtml + noticeHtml() + profileBarHtml() + kinlinkTile + bannerHtml() + allCatsBar;
      if (secs.hint) html += `<div class="hint">${esc(secs.hint)}</div>`;
      for (const s of secs) {
        if (!s.items.length) continue;
        html += `<section class="section" data-cat="${esc(s.cat || "")}" style="${s.cat ? catStyle(s.cat) : ""}">`;
        if (s.title) {
          html += `<div class="sechead"><b>${esc(s.title)}</b><span>${s.items.length}</span>${s.tools ? gamesToolsHtml() : ""}${s.stale ? `<button class="btn small" data-act="archiveStale">${te("Archive all", "أرشفة الكل")}</button>` : ""}</div>`;
        }
        html += `<div class="grid ${s.poster ? "posters" : list ? "list" : ""}" role="listbox" aria-multiselectable="true" aria-label="${esc(s.title || tr("Apps", "التطبيقات"))}">`;
        for (const a of s.items) {
          state.items.push(a.id);
          const num = idx < 9 ? idx + 1 : 0;
          html += s.poster ? posterHtml(a, idx, num) : cardHtml(a, idx, num);
          idx++;
        }
        html += `</div></section>`;
      }
    }

    main.classList.toggle("no-anim", !state.animate);
    main.innerHTML = html;
    if (state.spot) {
      const cp = main.querySelector("#spot-copy");
      if (cp) cp.onclick = () => {
        try { navigator.clipboard.writeText(state.spot.copyText); toast(tr(`Copied ${state.spot.copyText}`, `تم نسخ ${state.spot.copyText}`)); }
        catch (_) { toast(tr("Couldn't copy", "تعذّر النسخ"), true); }
      };
      const swD = main.querySelector("#cur-swap-direct");
      if (swD) swD.onclick = () => {
        state.q = `${swD.dataset.amt} ${swD.dataset.from} to ${swD.dataset.to}`;
        $("#search").value = state.q;
        renderMain();
      };
      const cAmt = main.querySelector("#cur-amt");
      const cFrom = main.querySelector("#cur-from");
      const cTo = main.querySelector("#cur-to");
      const recalcPanel = () => {
        if (cAmt) state.curPanel.amount = cAmt.value;
        if (cFrom) state.curPanel.from = cFrom.value;
        if (cTo) state.curPanel.to = cTo.value;
        const val = tryConvertCur(parseFloat(state.curPanel.amount) || 0, state.curPanel.from, state.curPanel.to);
        const outEl = main.querySelector("#cur-out");
        if (outEl) outEl.textContent = val != null ? `${fmtCurVal(val)} ${state.curPanel.to}` : "—";
        if (state.spot) state.spot.copyText = val != null ? `${fmtCurVal(val)} ${state.curPanel.to}` : "";
      };
      if (cAmt) cAmt.oninput = recalcPanel;
      if (cFrom) cFrom.onchange = recalcPanel;
      if (cTo) cTo.onchange = recalcPanel;
      const cSwap = main.querySelector("#cur-swap");
      if (cSwap) cSwap.onclick = () => {
        const tmp = state.curPanel.from;
        state.curPanel.from = state.curPanel.to;
        state.curPanel.to = tmp;
        renderMain();
      };
      const cRef = main.querySelector("#cur-refresh");
      if (cRef) cRef.onclick = () => { if (!PREVIEW) send("refreshCurrencyRates"); else toast("Preview — baseline rates active"); };
      const spotFb = main.querySelector("#spot-feedback");
      if (spotFb) spotFb.onclick = () => openFeedback();
      const spotStar = main.querySelector("#spot-star");
      if (spotStar) spotStar.onclick = () => starRepo();
    }
    if (!q && state.view === "home" && EL.views.kinlink) EL.views.kinlink.bindTile(main);
    const allCatBtn = main.querySelector("#all-categorise");
    if (allCatBtn) allCatBtn.onclick = () => {
      setView("organize");
      if (EL.views.organize && typeof EL.views.organize.analyze === "function")
        EL.views.organize.analyze(false);
    };
    const allScanBtn = main.querySelector("#all-go-scan");
    if (allScanBtn) allScanBtn.onclick = () => setView("scanner");
    state.animate = false;
    main.scrollTop = prevScroll;
    if (state.sel >= state.items.length) state.sel = state.items.length - 1;
    updateSelection(false);
    renderSelbar();
  }

  function renderStatus() {
    const apps = state.cfg.apps;
    const run = apps.filter(isRunning).length;
    $("#statusLeft").textContent = tr(`${apps.length} entries${run ? ` · ${run} running` : ""}`, `${cnt(apps.length, "entry")}${run ? ` · ${run} يعمل` : ""}`);
    $("#statusMid").textContent = state.q.trim().startsWith("?")
      ? tr("Enter to ask · Esc to clear", "Enter للسؤال · Esc للمسح")
      : state.q
      ? tr("Enter to open · Shift+Enter as admin · Esc to clear", "Enter للفتح · Shift+Enter كمسؤول · Esc للمسح")
      : state.picked.size
      ? tr("Enter opens · Esc clears", "Enter للفتح · Esc للإلغاء")
      : tr("Enter opens · Space selects · right-click for more", "Enter للفتح · Space للتحديد · الزر الأيمن للمزيد");
    const chip = $("#hotkeyChip");
    chip.textContent = fmtHotkey(state.cfg.settings.hotkey);
    chip.classList.toggle("bad", state.hotkeyStatus === "in-use" || state.hotkeyStatus === "invalid");
    chip.title = state.hotkeyStatus === "in-use" ? tr("Another app already owns this hotkey — pick a different one in Settings", "يستخدم تطبيق آخر هذا الاختصار — اختر غيره من الإعدادات")
      : state.hotkeyStatus === "invalid" ? tr("Hotkey isn't valid — set one in Settings", "الاختصار غير صالح — عيّن اختصاراً من الإعدادات")
      : tr("Global hotkey", "الاختصار العام");
    $("#clock").style.display = state.cfg.settings.showClock ? "" : "none";
    $("#searchCount").textContent = state.q.trim() && !state.q.trim().startsWith("?") ? `${state.items.length} ${tr("found", "نتيجة")}` : "";

    const s = state.cfg.settings;
    $("#btnView").innerHTML = s.view === "list"
      ? '<svg viewBox="0 0 24 24" width="17" height="17" aria-hidden="true"><rect x="4" y="4" width="7" height="7" rx="1.5" fill="none" stroke="currentColor" stroke-width="2"/><rect x="13" y="4" width="7" height="7" rx="1.5" fill="none" stroke="currentColor" stroke-width="2"/><rect x="4" y="13" width="7" height="7" rx="1.5" fill="none" stroke="currentColor" stroke-width="2"/><rect x="13" y="13" width="7" height="7" rx="1.5" fill="none" stroke="currentColor" stroke-width="2"/></svg>'
      : '<svg viewBox="0 0 24 24" width="17" height="17" aria-hidden="true"><path d="M5 7h14M5 12h14M5 17h14" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>';
    $("#btnCompact").classList.toggle("on", !!s.compact);
    const keepBtn = $("#btnKeep");
    if (keepBtn) {
      keepBtn.hidden = !s.hideOnBlur;
      keepBtn.classList.toggle("on", state.keepOpen);
    }
    $("#btnDesk").classList.toggle("on", !state.iconsVisible);
    $("#btnSettings").classList.toggle("on", state.view === "settings" && !state.q);
    $("#btnDesk").title = state.iconsVisible ? tr("Hide desktop icons", "إخفاء أيقونات سطح المكتب") : tr("Show desktop icons", "إظهار أيقونات سطح المكتب");
    const fbChip = $("#feedbackChip");
    if (fbChip) {
      fbChip.textContent = tr("Feedback", "ملاحظات");
      fbChip.title = tr("Send feedback, feature ideas, or bug reports", "إرسال ملاحظات أو أفكار أو بلاغ عطل");
    }
    const starChip = $("#starChip");
    if (starChip) {
      starChip.textContent = tr("★ Star", "★ نجمة");
      starChip.title = tr("Star H4z305/Elauncher on GitHub", "منح Elauncher نجمة على GitHub");
    }
    document.body.classList.toggle("compact", !!s.compact);
    renderChips();
  }

  function updateSelection(scroll) {
    const cards = document.querySelectorAll("#main .card, #main .poster");
    cards.forEach((c) => c.classList.toggle("sel", +c.dataset.i === state.sel));
    const sr = $("#search");
    if (cards[state.sel]) sr.setAttribute("aria-activedescendant", "opt-" + state.sel); else sr.removeAttribute("aria-activedescendant");
    if (scroll && state.sel >= 0 && cards[state.sel]) cards[state.sel].scrollIntoView({ block: "nearest" });
  }

  function applyAccent() {
    if (EL.themes && EL.themes.applyTheme) {
      EL.themes.applyTheme(state.cfg.settings, { preview: PREVIEW });
      return;
    }
    const rgb = ACCENTS[state.cfg.settings.accent] || ACCENTS.amber;
    document.documentElement.style.setProperty("--accent-rgb", rgb);
    document.documentElement.classList.toggle("glass", !PREVIEW && state.cfg.settings.backdrop !== "solid");
    applyRailAttrs(state.cfg.settings);
  }

  // ───────────────────────────── actions ─────────────────────────────
  function launch(id, opts) {
    opts = opts || {};
    if (String(id).startsWith("sys:layout:")) {
      const lid = String(id).slice("sys:layout:".length);
      if (PREVIEW) return toast("Preview — would snap layout " + lid);
      return send("snapLayout", { id: lid });
    }
    if (String(id).startsWith("layout:")) {
      const lid = String(id).slice("layout:".length);
      if (PREVIEW) return toast("Preview — would snap layout " + lid);
      return send("snapLayout", { id: lid });
    }
    if (String(id).startsWith("sys:")) return runSys(id);
    if (String(id).startsWith("file:")) return openFileHit(id, !!opts.focus);
    const a = byId(id); if (!a) return;
    if (a.kind === "group" && a.mode === "menu" && !opts.focus) return openGroup(id);
    const el = document.querySelector(`#main [data-id="${CSS.escape(id)}"]`);
    if (el) { el.classList.remove("failed"); el.classList.add("launching"); }
    if (PREVIEW) {
      toast("Preview mode — would launch " + a.name);
      setTimeout(() => el && el.classList.remove("launching"), 500);
      return;
    }
    if (opts.focus) send("focus", { id });
    else send("launch", { id, admin: !!opts.admin });
  }

  function togglePin(id) {
    const a = byId(id); if (!a) return;
    a.pinned = !a.pinned;
    commit(); render();
    toast(a.pinned ? tr(`Pinned ${a.name}`, `تم تثبيت ${a.name}`) : tr(`Unpinned ${a.name}`, `تم إلغاء تثبيت ${a.name}`));
  }

  const removeEntry = (id) => { const a = byId(id); if (a) EL.selection.remove([a]); };
  const renderSelbar = () => EL.selection.renderBar();
  const missingHtml = () => EL.care.missingHtml();
  const noticeHtml = () => EL.care.noticeHtml();

  function uninstallEntry(a, after) {
    if (!EL.views.uninstall) return toast(tr("Clean Uninstall is unavailable.", "أداة الإزالة الشاملة غير متاحة."), true);
    EL.views.uninstall.open({ appId: a.id, name: a.name, exe: a.path, publisher: a.note || "", wingetId: "", aumid: "", kind: a.kind || "app" });
    state.afterModal = after || null;
  }

  function setView(v) {
    if (v === "settings") { openSettings(); return; }
    state.view = v; state.sel = -1; state.animate = true;
    state.picked.clear();
    if (state.q) { state.q = ""; $("#search").value = ""; }
    if (EL.views.kinlink) EL.views.kinlink.poll(v === "home");
    render(); $("#main").scrollTop = 0;
  }

  function toggleCompact(on) {
    const s = state.cfg.settings;
    s.compact = on == null ? !s.compact : on;
    send("compact", { on: s.compact });
    state.animate = true;
    commit(); render();
  }

  // ───────────────────────────── modal plumbing ─────────────────────────────
  function openModal(html, mount) {
    const ov = $("#overlay");
    ov.innerHTML = html;
    ov.hidden = false;
    state.modal = true;
    ov.onmousedown = (e) => { if (e.target === ov) closeModal(); };
    ov.querySelectorAll("[data-close]").forEach((b) => b.addEventListener("click", closeModal));
    if (mount) mount(ov);
    const first = ov.querySelector("[autofocus]") || ov.querySelector("input:not([type=checkbox]),select");
    if (first) setTimeout(() => first.focus(), 30);
  }
  function closeModal() {
    const ov = $("#overlay");
    ov.hidden = true; ov.innerHTML = ""; state.modal = null; state.pickTarget = null; state.capturing = false;
    state.imp = null; state._drawAdd = null; state._drawGames = null; state._ovKey = null;
    $("#search").focus();
    const next = state.afterModal;
    state.afterModal = null;
    if (next) setTimeout(next, 0);
  }

  function confirmModal(title, text, okLabel, onOk, harmless) {
    openModal(`<div class="modal" style="width:min(430px,100%)">
      <header><h2>${esc(title)}</h2><button class="x" data-close>×</button></header>
      <div class="content"><p style="margin:0;color:var(--muted)">${esc(text)}</p></div>
      <footer><button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn ${harmless ? "primary" : "danger"}" id="cfOk" autofocus>${esc(okLabel)}</button></footer>
    </div>`, (ov) => { ov.querySelector("#cfOk").onclick = () => { closeModal(); onOk(); }; });
  }

  // ───────────────────────────── group / workspace menu ─────────────────────────────
  function openGroup(id) {
    const g = byId(id); if (!g) return;
    const items = g.items || [];
    if (!items.length) { toast(tr("This group is empty — right-click → Edit to add actions.", "هذه المجموعة فارغة — انقر بالزر الأيمن ثم «تعديل» لإضافة إجراءات."), true); return; }
    let cur = 0;
    openModal(`<div class="modal" style="width:min(420px,100%)">
      <header><h2>${esc(g.name)}</h2><button class="x" data-close>×</button></header>
      <div class="content gmenu" tabindex="0" id="gm">
        ${items.map((it, i) => `<div class="gi ${i === 0 ? "sel" : ""}" data-i="${i}">
            <span class="gn">${i < 9 ? i + 1 : ""}</span><span class="gl">${esc(it.label || it.path)}</span>
            <small>${esc(it.ref ? (byId(it.ref) || {}).name || tr("removed app", "تطبيق محذوف") : base(it.path))}</small></div>`).join("")}
      </div>
      <footer><span class="spacer"></span><small class="muted">↑↓ · Enter · ${te("Shift+Enter as admin", "Shift+Enter كمسؤول")}</small></footer>
    </div>`, (ov) => {
      const rows = () => ov.querySelectorAll(".gi");
      const mark = () => rows().forEach((r, i) => r.classList.toggle("sel", i === cur));
      const run = (i, admin) => { closeModal(); if (!PREVIEW) send("launchItem", { id, index: i, admin }); else toast("Preview — would run " + items[i].label); };
      ov.querySelector("#gm").focus();
      ov.querySelectorAll(".gi").forEach((r) => { r.onclick = (e) => run(+r.dataset.i, e.shiftKey); r.onmouseenter = () => { cur = +r.dataset.i; mark(); }; });
      state._ovKey = (e) => {
        if (e.key === "ArrowDown") { cur = Math.min(cur + 1, items.length - 1); mark(); }
        else if (e.key === "ArrowUp") { cur = Math.max(cur - 1, 0); mark(); }
        else if (e.key === "Enter") run(cur, e.shiftKey);
        else if (/^[1-9]$/.test(e.key) && items[+e.key - 1]) run(+e.key - 1, e.shiftKey);
        else return false;
        return true;
      };
    });
  }

  // ───────────────────────────── editor ─────────────────────────────
  function openEditor(entry, prefill) {
    const isNew = !entry;
    const e = Object.assign({ name: "", cat: state.view.startsWith("cat:") ? state.view.slice(4) : "Other", kind: "app", path: "", args: "", note: "", admin: false, port: 0, mode: "menu", items: [] }, entry || {}, prefill || {});
    const cats = catOrder();
    const items = (e.items || []).map((x) => Object.assign({}, x));
    state.pickTarget = "editor";
    const others = state.cfg.apps.filter((a) => a.kind !== "group" && (!entry || a.id !== entry.id)).sort(byName);
    const itemRow = (it, i) => `<div class="irow" data-i="${i}">
        <input class="in il" placeholder="${te("label", "الاسم")}" value="${esc(it.label)}">
        <select class="in ir"><option value="">${te("custom path…", "مسار مخصص…")}</option>${others.map((a) => `<option value="${esc(a.id)}" ${it.ref === a.id ? "selected" : ""}>${esc(a.name)}</option>`).join("")}</select>
        <input class="in ip" dir="ltr" placeholder="${te("path (when custom)", "المسار (إن كان مخصصاً)")}" value="${esc(it.path || "")}" ${it.ref ? "disabled" : ""}>
        <button class="btn small idel" title="${te("remove", "إزالة")}">×</button>
        <div class="iplace"><span>${te("Window", "النافذة")}</span><select class="in ipl">${placeOptions(it.place)}</select><select class="in ipm">${monitorOptions(it.place)}</select></div></div>`;

    openModal(`<div class="modal" style="width:min(620px,100%)">
      <header><h2>${isNew ? te("Add an app", "إضافة تطبيق") : `${te("Edit", "تعديل")} <bdi>${esc(appName(entry))}</bdi>`}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <div class="row2">
          <label class="f"><span>${te("NAME", "الاسم")}</span><input class="in" id="ed-name" value="${esc(e.name)}" autofocus></label>
          <label class="f"><span>${te("CATEGORY", "الفئة")}</span><input class="in" id="ed-cat" list="ed-cats" value="${esc(e.cat)}">
            <datalist id="ed-cats">${cats.map((c) => `<option value="${esc(c)}">`).join("")}</datalist></label>
        </div>
        <div class="row2">
          <label class="f"><span>${te("TYPE", "النوع")}</span>
            <select class="in" id="ed-kind">
              <option value="app" ${e.kind === "app" ? "selected" : ""}>${te("Program / file", "برنامج أو ملف")}</option>
              <option value="folder" ${e.kind === "folder" ? "selected" : ""}>${te("Folder", "مجلد")}</option>
              <option value="url" ${e.kind === "url" ? "selected" : ""}>${te("Website / protocol", "موقع أو بروتوكول")}</option>
              <option value="group" ${e.kind === "group" ? "selected" : ""}>${te("Group / workspace", "مجموعة أو مساحة عمل")}</option>
            </select></label>
          <label class="f"><span>${te("NOTE", "ملاحظة")}</span><input class="in" id="ed-note" value="${esc(e.note)}" placeholder="${te("what it's for", "فيمَ تستخدمه")}"></label>
        </div>

        <div id="ed-single">
          <label class="f"><span id="ed-pathlbl"></span>
            <div class="pathrow"><input class="in" id="ed-path" dir="ltr" value="${esc(e.path)}" placeholder="C:\\Program Files\\…\\app.exe">
            <button class="btn" id="ed-browse" type="button">${te("Browse…", "استعراض…")}</button></div></label>
          ${isNew || e.kind === "group" ? "" : `<div class="f"><span>${te("REAL FILE", "الملف الفعلي")}</span>${EL.care.locationHtml(e.id)}</div>`}
          <label class="f" id="ed-argswrap"><span></span><input class="in" id="ed-args" dir="ltr" value="${esc(e.args)}"></label>
          <div class="row2">
            <div><label class="chk"><input type="checkbox" id="ed-admin" ${e.admin ? "checked" : ""}> ${te("Always run as administrator", "التشغيل كمسؤول دائماً")}</label>
            <label class="chk" style="margin-top:6px"><input type="checkbox" id="ed-gpu" ${e.gpuHeavy ? "checked" : ""}> ${te("Needs the GPU (warn me if a game is using it)", "يحتاج معالج الرسومات (نبّهني إن كانت لعبة تستخدمه)")}</label></div>
            <label class="f" style="margin:0"><span>${te('SERVICE PORT (shows an "up" dot + Stop)', "منفذ الخدمة (يعرض نقطة التشغيل وزر الإيقاف)")}</span><input class="in" id="ed-port" type="number" min="0" max="65535" value="${e.port || ""}" placeholder="${te("e.g. 8188", "مثال: 8188")}"></label>
          </div>
        </div>

        <div id="ed-group">
          <label class="f"><span>${te("WHEN CLICKED", "عند النقر")}</span>
            <select class="in" id="ed-mode">
              <option value="menu" ${e.mode === "menu" ? "selected" : ""}>${te("Show a menu of actions", "عرض قائمة إجراءات")}</option>
              <option value="all" ${e.mode === "all" ? "selected" : ""}>${te("Workspace — start everything", "مساحة عمل — تشغيل الكل")}</option>
            </select></label>
          <div class="f"><span>${te("ITEMS", "العناصر")}</span><div id="ed-items">${items.map(itemRow).join("")}</div>
            <button class="btn small" id="ed-additem" type="button">${te("+ Add item", "+ إضافة عنصر")}</button></div>
        </div>
      </div>
      <footer>
        ${isNew ? "" : `<button class="btn danger" id="ed-del">${te("Remove", "إزالة")}</button>`}
        ${!isNew && entry && entry.kind === "app" ? `<button class="btn" id="ed-uninst">${te("Clean Uninstall…", "إزالة شاملة…")}</button>` : ""}
        <span class="spacer"></span>
        <button class="btn" data-close>${te("Cancel", "إلغاء")}</button>
        <button class="btn primary" id="ed-save">${isNew ? te("Add", "إضافة") : te("Save", "حفظ")}</button>
      </footer>
    </div>`, (ov) => {
      if (!isNew) EL.care.askLocation(entry.id);
      const kind = ov.querySelector("#ed-kind");
      const sync = () => {
        const k = kind.value;
        ov.querySelector("#ed-single").style.display = k === "group" ? "none" : "";
        ov.querySelector("#ed-group").style.display = k === "group" ? "" : "none";
        ov.querySelector("#ed-pathlbl").textContent = k === "url" ? tr("ADDRESS", "العنوان") : k === "folder" ? tr("FOLDER", "المجلد") : tr("PATH", "المسار");
        const steamUrl = k === "url" && /^steam:\/\//i.test(ov.querySelector("#ed-path").value);
        ov.querySelector("#ed-argswrap").style.display = (k === "app" || steamUrl) ? "" : "none";
        ov.querySelector("#ed-argswrap").querySelector("span").textContent = steamUrl ? tr("STEAM LAUNCH OPTIONS (e.g. -windowed -novid)", "خيارات تشغيل Steam (مثل -windowed -novid)") : tr("ARGUMENTS (optional)", "المعاملات (اختياري)");
        ov.querySelector("#ed-browse").style.display = k === "url" ? "none" : "";
      };
      kind.onchange = sync; ov.querySelector("#ed-path").addEventListener("input", sync); sync();
      ov.querySelector("#ed-browse").onclick = () => send(kind.value === "folder" ? "pickFolder" : "pickFile");

      const wireRow = (row) => {
        row.querySelector(".ir").onchange = (ev) => { row.querySelector(".ip").disabled = !!ev.target.value; };
        row.querySelector(".idel").onclick = () => row.remove();
      };
      const box = ov.querySelector("#ed-items");
      box.querySelectorAll(".irow").forEach(wireRow);
      ov.querySelector("#ed-additem").onclick = () => {
        const d = document.createElement("div"); d.innerHTML = itemRow({ label: "", ref: "", path: "" }, box.children.length);
        const row = d.firstElementChild; box.appendChild(row); wireRow(row); row.querySelector(".il").focus();
      };

      const save = () => {
        const name = ov.querySelector("#ed-name").value.trim();
        if (!name) { ov.querySelector("#ed-name").focus(); return toast(tr("Give it a name.", "أدخل اسماً."), true); }
        const k = kind.value;
        const data = {
          name, kind: k,
          cat: ov.querySelector("#ed-cat").value.trim() || "Other",
          note: ov.querySelector("#ed-note").value.trim(),
        };
        if (k === "group") {
          const its = [];
          box.querySelectorAll(".irow").forEach((r) => {
            const label = r.querySelector(".il").value.trim(), ref = r.querySelector(".ir").value, path = r.querySelector(".ip").value.trim();
            if (!ref && !path) return;
            const refName = ref ? (byId(ref) || {}).name : "";
            its.push({ label: label || refName || base(path), ref, kind: "app", path: ref ? "" : path, args: "", admin: false, place: placeFromRow(r) });
          });
          if (!its.length) return toast(tr("Add at least one item.", "أضف عنصراً واحداً على الأقل."), true);
          Object.assign(data, { path: "", args: "", items: its, mode: ov.querySelector("#ed-mode").value, admin: false, port: 0 });
        } else {
          const path = ov.querySelector("#ed-path").value.trim();
          if (!path) { ov.querySelector("#ed-path").focus(); return toast(tr("It needs a path or address.", "أدخل مساراً أو عنواناً."), true); }
          Object.assign(data, {
            path, args: (k === "app" || (k === "url" && /^steam:\/\//i.test(path))) ? ov.querySelector("#ed-args").value.trim() : "",
            admin: ov.querySelector("#ed-admin").checked, gpuHeavy: ov.querySelector("#ed-gpu").checked,
            port: parseInt(ov.querySelector("#ed-port").value, 10) || 0, items: [], mode: "menu",
          });
        }
        if (isNew) state.cfg.apps.push(Object.assign(entry_({ id: uniqueId(name), autoCat: prefill && prefill.cat === data.cat ? data.cat : "" }), data));
        else { Object.assign(entry, data); delete state.files[entry.id]; }
        commit(); closeModal(); state.animate = false; render();
        toast(isNew ? tr(`Added ${name}`, `تمت إضافة ${name}`) : tr(`Saved ${name}`, `تم حفظ ${name}`));
      };
      ov.querySelector("#ed-save").onclick = save;
      ov.addEventListener("keydown", (ev) => { if (ev.key === "Enter" && ev.target.tagName === "INPUT" && ev.target.type !== "number") save(); });
      const del = ov.querySelector("#ed-del");
      if (del) del.onclick = () => { closeModal(); removeEntry(entry.id); };
      const uninstBtn = ov.querySelector("#ed-uninst");
      if (uninstBtn) uninstBtn.onclick = () => {
        closeModal();
        uninstallEntry(entry);
      };
    });
  }

  // ───────────────────────────── add from installed ─────────────────────────────
  function openAdd(prefillQuery, newOnly) {
    state.pickTarget = "add";
    const cats = catOrder();
    const defCat = state.view.startsWith("cat:") ? state.view.slice(4) : "";
    openModal(`<div class="modal" style="width:min(760px,100%)">
      <header><h2>${newOnly ? te("Newly installed programs", "برامج مثبتة حديثاً") : te("Add an app", "إضافة تطبيق")}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <label class="f" style="margin-bottom:6px"><span>${newOnly ? te("INSTALLED SINCE YOU LAST LOOKED", "ثُبّتت منذ آخر مرة") : te("FROM INSTALLED PROGRAMS", "من البرامج المثبتة")}</span>
          <input class="in" id="ad-q" placeholder="${te("filter your Start Menu…", "تصفية قائمة ابدأ…")}" value="${esc(prefillQuery || "")}" autofocus></label>
        <label class="f" style="margin:8px 0 0;max-width:300px"><span>${te("ADD TO CATEGORY", "الإضافة إلى الفئة")}</span><input class="in" id="ad-cat" list="ad-cats" value="${esc(defCat)}" placeholder="${te("chosen automatically", "تُختار تلقائياً")}"></label>
        <datalist id="ad-cats">${cats.map((c) => `<option value="${esc(c)}">`).join("")}</datalist>
        <div class="pick" id="ad-list"><div class="empty" style="padding:26px">${te("Reading your Start Menu…", "جارٍ قراءة قائمة ابدأ…")}</div></div>
      </div>
      <footer>
        <button class="btn primary" id="ad-scan">${te("Scan PC for programs…", "فحص الجهاز عن البرامج…")}</button>
        <button class="btn" id="ad-file">${te("Browse for a program…", "استعراض برنامج…")}</button>
        <button class="btn" id="ad-folder">${te("Pin a folder…", "تثبيت مجلد…")}</button>
        <button class="btn" id="ad-url">${te("Website…", "موقع ويب…")}</button>
        <button class="btn" id="ad-group">${te("New group / workspace…", "مجموعة أو مساحة عمل جديدة…")}</button>
        <span class="spacer"></span>
        <button class="btn" data-close>${te("Done", "تم")}</button>
      </footer>
    </div>`, (ov) => {
      const source = () => (newOnly ? state.newProgs : state.startMenu);
      const draw = () => {
        const q = ov.querySelector("#ad-q").value.trim().toLowerCase();
        const box = ov.querySelector("#ad-list");
        const src = source();
        if (!src) return;
        const have = new Set(state.cfg.apps.map((a) => (a.path || "").toLowerCase()));
        const rows = src.filter((i) => !q || i.name.toLowerCase().includes(q)).slice(0, 150);
        box.innerHTML = rows.length ? rows.map((i, k) => {
          const added = have.has((i.path || "").toLowerCase());
          return `<div class="pickrow ${added ? "added" : ""}" data-k="${k}"><span class="pn">${esc(i.name)}</span>
            <span class="pp" title="${esc(i.file || i.path)}">${esc(i.file || te("file not found", "الملف غير موجود"))}</span>${added ? `<span class="tag">${te("added", "مضاف")}</span>` : ""}</div>`;
        }).join("") : `<div class="empty" style="padding:26px">${te("No installed program matches.", "لا يوجد برنامج مثبت مطابق.")}</div>`;
        box.onclick = (ev) => {
          const row = ev.target.closest(".pickrow"); if (!row || row.classList.contains("added")) return;
          const i = rows[+row.dataset.k];
          const own = ov.querySelector("#ad-cat").value.trim(), auto = i.cat || "Other";
          state.cfg.apps.push(entry_({ id: uniqueId(i.name), name: i.name, cat: own || auto, autoCat: own ? "" : auto, path: i.path, args: i.args || "" }));
          commit(); state.animate = false; render(); draw(); toast(tr(`Added ${i.name}`, `تمت إضافة ${i.name}`));
        };
      };
      state._drawAdd = draw;
      ov.querySelector("#ad-q").oninput = draw;
      ov.querySelector("#ad-scan").onclick = () => { closeModal(); setView("scanner"); };
      ov.querySelector("#ad-file").onclick = () => send("pickFile");
      ov.querySelector("#ad-folder").onclick = () => send("pickFolder");
      ov.querySelector("#ad-url").onclick = () => { closeModal(); openEditor(null, { kind: "url", path: "https://" }); };
      ov.querySelector("#ad-group").onclick = () => { closeModal(); openEditor(null, { kind: "group", cat: "Workspaces", mode: "all" }); };
      if (source()) draw(); else if (PREVIEW) { state.startMenu = []; draw(); } else send("startMenu");
    });
  }

  // ───────────────────────────── games shelf: choose from Steam / Epic ─────────────────────────────
  function openAddGames() {
    const picked = new Set();
    openModal(`<div class="modal" style="width:min(820px,100%);height:min(640px,calc(100vh - 40px))">
      <header><h2>${te("Choose your games", "اختر ألعابك")}</h2><button class="x" data-close>×</button></header>
      <div class="content" style="display:flex;flex-direction:column;min-height:0;flex:1">
        <input class="in" id="gm-q" placeholder="${te("filter installed games…", "تصفية الألعاب المثبتة…")}" autofocus style="margin-bottom:12px">
        <div id="gm-grid" class="gpick"><div class="empty">${te("Reading your Steam, Epic and GOG games…", "جارٍ قراءة ألعاب Steam وEpic وGOG…")}</div></div>
      </div>
      <footer><small class="muted" id="gm-count" style="margin-inline-end:auto">${te("Nothing selected", "لم يُحدد شيء")}</small>
        <button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn primary" id="gm-add" disabled>${te("Add to shelf", "إضافة إلى الرف")}</button></footer>
    </div>`, (ov) => {
      const have = () => new Set(state.cfg.apps.filter(isGame).map((a) => (a.gameId ? "steam:" + a.gameId : "p:" + (a.path || "").toLowerCase())));
      const draw = () => {
        const list = state.games; if (!list) return;
        const q = ov.querySelector("#gm-q").value.trim().toLowerCase();
        const h = have();
        const rows = list.filter((g) => !q || g.name.toLowerCase().includes(q));
        const box = ov.querySelector("#gm-grid");
        box.innerHTML = rows.length ? rows.map((g) => {
          const key = g.source + ":" + g.id;
          const added = h.has(g.source === "steam" ? "steam:" + g.id : "p:" + g.launch.toLowerCase());
          return `<div class="gcard ${picked.has(key) ? "on" : ""} ${added ? "added" : ""}" data-key="${esc(key)}">
            <div class="gart">${g.cover ? `<img src="${esc(g.cover)}" alt="" draggable="false">` : `<div class="pfallback" style="--h:${hue(g.name)}"><span>${esc(g.name[0].toUpperCase())}</span></div>`}
              <span class="gtick">✓</span>${added ? `<span class="gadded">${te("on shelf", "على الرف")}</span>` : ""}</div>
            <div class="gname">${esc(g.name)}</div><div class="gsrc">${esc(g.source)}</div></div>`;
        }).join("") : `<div class="empty">${te("No installed games found.", "لم يُعثر على ألعاب مثبتة.")}</div>`;
        box.onclick = (ev) => {
          const c = ev.target.closest(".gcard"); if (!c || c.classList.contains("added")) return;
          const k = c.dataset.key; picked.has(k) ? picked.delete(k) : picked.add(k);
          c.classList.toggle("on", picked.has(k));
          ov.querySelector("#gm-count").textContent = picked.size ? tr(`${picked.size} selected`, `المحدد: ${picked.size}`) : tr("Nothing selected", "لم يُحدد شيء");
          ov.querySelector("#gm-add").disabled = picked.size === 0;
        };
      };
      state._drawGames = draw;
      ov.querySelector("#gm-q").oninput = draw;
      ov.querySelector("#gm-add").onclick = () => {
        let n = 0;
        for (const g of state.games) {
          if (!picked.has(g.source + ":" + g.id)) continue;
          state.cfg.apps.push(entry_({
            id: uniqueId(g.name), name: g.name, cat: "Games", autoCat: "Games", kind: g.launch.includes("://") ? "url" : "app", path: g.launch,
            note: { steam: "Steam", epic: "Epic Games", gog: "GOG" }[g.source] || "", icon: g.exe || "", gameId: g.source === "steam" ? g.id : "",
          }));
          n++;
        }
        commit(); closeModal(); state.view = "games"; state.animate = true; render();
        toast(tr(`Added ${n} game${n === 1 ? "" : "s"} to your shelf`, `تمت إضافة ${cnt(n, "game", true)} إلى الرف`));
      };
      if (state.games) draw();
      else if (PREVIEW) { state.games = previewGames(); draw(); }
      else send("scanGames");
    });
  }

  function previewGames() {
    const n = ["Resident Evil 2", "Clair Obscur: Expedition 33", "Grand Theft Auto IV", "Watch_Dogs", "REPO", "SteamVR", "Dungeon Defenders", "EA SPORTS FC 26", "Driver San Francisco"];
    return n.map((name, i) => ({ source: i % 4 === 3 ? "epic" : "steam", id: String(1000 + i), name, launch: "steam://rungameid/" + (1000 + i), exe: "", cover: "" }));
  }

  // ───────────────────────────── import from desktop ─────────────────────────────
  function groupKey(it) {
    const n = it.name;
    if (it.class === "switcher") return "Steam accounts";
    const m = n.match(/^(.*?)\s*(?: - |\s\()/);
    return (m ? m[1] : n).trim();
  }
  function labelFor(it, key) {
    if (it.class === "switcher") {
      let l = it.name.replace(/^switch to\s+/i, "").replace(/\s*\[steam\]\s*$/i, "").trim();
      return /tcno account switcher/i.test(it.name) ? tr("Open TcNo", "فتح TcNo") : l || it.name;
    }
    let r = it.name.slice(key.length).replace(/^\s*[-–(]+\s*/, "").replace(/\)\s*$/, "").trim();
    if (!r) r = tr("Open", "فتح");
    return r[0].toUpperCase() + r.slice(1);
  }

  function buildUnits(items) {
    const covered = items.filter((i) => i.covered);
    const rest = items.filter((i) => !i.covered);
    const buckets = new Map();
    for (const it of rest) {
      if (it.class === "game") continue;                       // games are chosen individually
      const key = groupKey(it);
      const k = key.toLowerCase();
      if (!buckets.has(k)) buckets.set(k, { key, items: [] });
      buckets.get(k).items.push(it);
    }
    const grouped = new Set();
    const units = [];
    for (const b of buckets.values()) {
      if (b.items.length >= 2) {
        b.items.forEach((i) => grouped.add(i.file));
        const cls = b.items[0].class;
        units.push({ type: "group", name: b.key, cls, cat: cls === "switcher" ? "Accounts" : b.items[0].cat, items: b.items, checked: true });
      }
    }
    for (const it of rest) {
      if (grouped.has(it.file)) continue;
      units.push({ type: "item", name: it.name, cls: it.class, cat: it.cat, item: it, items: [it], checked: it.class !== "game" });
    }
    const coveredUnits = covered.map((it) => ({ type: "covered", name: it.name, cls: "covered", cat: "", item: it, items: [it], checked: true }));
    return units.concat(coveredUnits);
  }

  const IMP_SECTIONS = [
    ["app", "Apps", "التطبيقات", "Goes into the launcher, shortcut moves to your tidy folder.", "تُضاف إلى المشغّل وتنتقل اختصاراتها إلى مجلد التنظيم."],
    ["gametool", "Game tools & launchers", "أدوات الألعاب ومشغّلاتها", "Mod managers, launchers, trainers.", "مديرو التعديلات والمشغّلات وأدوات المساعدة."],
    ["emily", "Scripts", "النصوص البرمجية", "Grouped where they share a name, so a dozen icons become a few.", "تُجمع المتشابهة في الاسم، فتصبح عشرات الأيقونات بضعاً."],
    ["pack", "Pack items", "عناصر الحزم", "Matched by an active pack's category rules.", "طابقت قواعد الفئات في حزمة نشطة."],
    ["switcher", "Steam accounts", "حسابات Steam", "One entry with a menu instead of five shortcuts.", "عنصر واحد بقائمة بدلاً من عدة اختصارات."],
    ["web", "Websites", "المواقع", "", ""],
    ["game", "Games", "الألعاب", "Unchecked on purpose — you choose what earns a spot. Tip: “Choose games…” on the Games shelf picks straight from Steam.", "غير محددة عمداً لتختار ما يستحق مكاناً. تلميح: «اختيار الألعاب…» في رف الألعاب يختار من Steam مباشرة."],
    ["covered", "Already in the launcher", "موجودة في المشغّل", "These just get tidied away — nothing to add.", "تُنقل من سطح المكتب فقط، ولا يُضاف شيء."],
  ];

  function openImport() {
    state.pickTarget = null;
    openModal(`<div class="modal" style="width:min(760px,100%);height:min(680px,calc(100vh - 40px))">
      <header><h2>${te("Tidy your desktop", "تنظيم سطح المكتب")}</h2><button class="x" data-close>×</button></header>
      <div class="content" id="im-body" style="flex:1;min-height:0"><div class="empty">${te("Looking at your desktop…", "جارٍ فحص سطح المكتب…")}</div></div>
      <footer id="im-foot">
        <small class="muted" id="im-sum" style="margin-inline-end:auto"></small>
        <small class="muted kbhint">${te("↑↓ move · Space tick · A section · Ctrl+A all · Enter go", "↑↓ للتنقل · Space للتحديد · A للقسم · Ctrl+A للكل · Enter للتنفيذ")}</small>
        ${state.cfg.settings.lastImportBatch ? `<button class="btn" id="im-undo">${te("Undo last import", "تراجع عن آخر استيراد")}</button>` : ""}
        <button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn primary" id="im-go" disabled>${te("Move & add", "نقل وإضافة")}</button>
      </footer>
    </div>`, (ov) => {
      const undo = ov.querySelector("#im-undo");
      if (undo) undo.onclick = () => undoImport();
      ov.querySelector("#im-go").onclick = () => doImport();
      if (state.desk) drawImport(); else if (PREVIEW) { state.desk = previewDesk(); drawImport(); } else send("scanDesktop");
    });
  }

  function previewDesk() {
    const mk = (name, cls, cat, extra) => Object.assign({ file: "C:\\Users\\Alice\\Desktop\\" + name + ".lnk", name, class: cls, cat, target: "C:\\Program Files\\X\\" + name + ".exe", args: "", covered: "", public: false }, extra || {});
    return { tidyFolder: "C:\\Users\\Alice\\AppData\\Local\\Elauncher\\Shortcuts", iconsVisible: true, items: [
      mk("AnyDesk", "app", "Utilities", { public: true }), mk("DaVinci Resolve", "app", "Creative", { public: true }), mk("Process Hacker 2", "app", "System and drivers"),
      mk("Harbor", "app", "AI"), mk("OpenCode", "app", "AI"), mk("OBS Studio", "app", "Creative", { covered: "obs-studio" }),
      mk("Switch to Account A  [Steam]", "switcher", "Steam accounts"), mk("Switch to Account B  [Steam]", "switcher", "Steam accounts"), mk("TcNo Account Switcher", "switcher", "Steam accounts"),
      mk("Vortex", "gametool", "Game tools"), mk("Cheat Engine", "gametool", "Game tools"),
      mk("Resident Evil 2", "game", "Games", { ext: ".url", gameId: "883710" }), mk("Watch_Dogs", "game", "Games", { ext: ".url", gameId: "243470" }),
    ] };
  }

  function drawImport() {
    const ov = $("#overlay");
    const body = ov.querySelector("#im-body"); if (!body) return;
    const d = state.desk;
    if (!state.imp) state.imp = { units: buildUnits(d.items) };
    const units = state.imp.units;
    let html = `<p class="hint" style="margin-top:0">${isAr()
      ? `<b>تُنقل الاختصارات ولا تُحذف</b> إلى <code dir="ltr">${esc(d.tidyFolder)}</code> ويفتحها المشغّل من هناك، فتبقى المعاملات والأيقونات وخيار «التشغيل كمسؤول». نقرة واحدة تتراجع عن الاستيراد كله.`
      : `Shortcuts are <b>moved, not deleted</b> to <code>${esc(d.tidyFolder)}</code> and the launcher opens them from there, so arguments, icons and “run as admin” all survive. One click undoes the whole import.`}</p>`;
    for (const [cls, title, titleAr, sub, subAr] of IMP_SECTIONS) {
      const us = units.map((u, i) => [u, i]).filter(([u]) => u.cls === cls);
      if (!us.length) continue;
      const allOn = us.every(([u]) => u.checked);
      html += `<section class="impsec"><div class="imphead"><label><input type="checkbox" data-sec="${cls}" ${allOn ? "checked" : ""}> <b>${te(title, titleAr)}</b> <span>${us.length}</span></label></div>`;
      if (sub) html += `<div class="impsub">${te(sub, subAr)}</div>`;
      html += `<div class="implist">`;
      for (const [u, i] of us) {
        const pub = u.items.some((x) => x.public) ? `<span class="chip">${te("all users", "كل المستخدمين")}</span>` : "";
        if (u.type === "group") {
          html += `<div class="improw grp"><label><input type="checkbox" data-u="${i}" ${u.checked ? "checked" : ""}>
            <span class="in-name">▦ ${esc(loc(u.name))}</span> <span class="chip">${te(`${u.items.length} actions`, cnt(u.items.length, "action"))}</span></label>
            <span class="in-sub">${esc(u.items.map((x) => labelFor(x, u.name)).join(" · "))}</span></div>`;
        } else {
          html += `<div class="improw"><label><input type="checkbox" data-u="${i}" ${u.checked ? "checked" : ""}>
            <span class="in-name">${esc(u.name)}</span> ${pub}${u.cls === "covered" ? "" : `<span class="chip dim">${esc(loc(u.cat))}</span>`}</label>
            <span class="in-sub">${esc(u.item.target ? base(u.item.target) : u.item.url || "")}</span></div>`;
        }
      }
      html += `</div></section>`;
    }
    if (!units.length) html += `<div class="empty"><h3>${te("Your desktop is already tidy", "سطح المكتب منظّم بالفعل")}</h3><p>${te("No loose shortcuts found.", "لا توجد اختصارات متناثرة.")}</p></div>`;
    body.innerHTML = html;

    const refresh = () => {
      const files = units.filter((u) => u.checked).reduce((n, u) => n + u.items.length, 0);
      const adds = units.filter((u) => u.checked && u.type !== "covered").length;
      ov.querySelector("#im-sum").textContent = files
        ? tr(`${files} shortcut${files === 1 ? "" : "s"} → ${adds} launcher entr${adds === 1 ? "y" : "ies"}`, `${cnt(files, "shortcut")} ← ${cnt(adds, "entry")} في المشغّل`)
        : tr("Nothing selected", "لم يُحدد شيء");
      ov.querySelector("#im-go").disabled = files === 0;
    };
    body.onchange = (e) => {
      const t = e.target;
      if (t.dataset.u != null) units[+t.dataset.u].checked = t.checked;
      if (t.dataset.sec) { units.filter((u) => u.cls === t.dataset.sec).forEach((u) => (u.checked = t.checked)); drawImport(); }
      refresh();
    };
    refresh();

    // keyboard: ↑↓ move · Space tick · A section · Ctrl+A all · Enter go
    const rows = Array.from(body.querySelectorAll(".improw"));
    let fi = state.imp.fi != null ? Math.min(state.imp.fi, rows.length - 1) : 0;
    const mark = () => {
      rows.forEach((r, i) => r.classList.toggle("kfocus", i === fi));
      if (rows[fi]) rows[fi].scrollIntoView({ block: "nearest" });
    };
    const unitOf = (row) => units[+row.querySelector("input[data-u]").dataset.u];
    state._ovKey = (e) => {
      if (!rows.length) return false;
      const k = e.key.toLowerCase();
      if (e.key === "ArrowDown") fi = Math.min(fi + 1, rows.length - 1);
      else if (e.key === "ArrowUp") fi = Math.max(fi - 1, 0);
      else if (e.key === " ") {
        const u = unitOf(rows[fi]); u.checked = !u.checked;
        rows[fi].querySelector("input").checked = u.checked;
      } else if (k === "a" && (e.ctrlKey || e.metaKey)) {
        const all = units.every((u) => u.checked); units.forEach((u) => (u.checked = !all));
        state.imp.fi = fi; drawImport(); return true;
      } else if (k === "a" && !e.altKey) {
        const cls = unitOf(rows[fi]).cls, grp = units.filter((u) => u.cls === cls);
        const on = grp.every((u) => u.checked); grp.forEach((u) => (u.checked = !on));
        state.imp.fi = fi; drawImport(); return true;
      } else if (e.key === "Enter") {
        const go = ov.querySelector("#im-go"); if (go && !go.disabled) doImport();
        return true;
      } else return false;
      state.imp.fi = fi; mark(); refresh();
      return true;
    };
    mark();
  }

  function doImport() {
    const units = state.imp.units.filter((u) => u.checked);
    if (!units.length) return;
    const batch = new Date().toISOString().replace(/[-:T.Z]/g, "").slice(0, 14);
    state.imp.batch = batch; state.imp.picked = units;
    const files = units.flatMap((u) => u.items.map((i) => i.file));
    const go = $("#im-go"); if (go) { go.disabled = true; go.textContent = tr("Moving…", "جارٍ النقل…"); }
    if (PREVIEW) {
      handlers.tidied({ batch, results: files.map((f) => ({ from: f, to: "C:\\Users\\Alice\\AppData\\Local\\Elauncher\\Shortcuts\\" + base(f), error: "" })) });
    } else send("tidy", { batch, files });
  }

  function entryFromItem(it, to, batch, used) {
    const isGameItem = it.class === "game";
    const kindNote = it.gameId ? "Steam" : /epicgames/i.test(it.url || "") ? "Epic Games" : (it.target ? base(it.target) : "");
    return entry_({ id: uniqueId(it.name, used), name: it.name, cat: it.cat || "Other", autoCat: it.cat || "Other", path: to, note: kindNote, gameId: it.gameId || "", batch, _g: isGameItem });
  }

  function applyImport(batch, results, units) {
    const to = {}; let failed = 0;
    for (const r of results) { if (r.to && !r.error) to[r.from] = r.to; else failed++; }
    const used = [];
    let added = 0, moved = Object.keys(to).length;
    for (const u of units) {
      if (u.type === "covered") continue;
      if (u.type === "group") {
        const its = u.items.filter((i) => to[i.file]).map((i) => ({ label: labelFor(i, u.name), ref: "", kind: "app", path: to[i.file], args: "", admin: false }));
        if (!its.length) continue;
        const id = uniqueId(u.name, used); used.push(id);
        state.cfg.apps.push({ id, name: u.name, cat: u.cat, kind: "group", mode: "menu", path: "", args: "", note: `${its.length} actions`,
          icon: "", pinned: false, admin: false, gameId: "", port: 0, order: 0, items: its, batch });
        added++;
      } else if (to[u.item.file]) {
        const e = entryFromItem(u.item, to[u.item.file], batch, used);
        used.push(e.id); delete e._g;
        state.cfg.apps.push(e); added++;
      }
    }
    state.cfg.settings.lastImportBatch = batch;
    commit();
    return { added, moved, failed };
  }

  function undoImport() {
    const batch = state.cfg.settings.lastImportBatch;
    if (!batch) return;
    confirmModal(tr("Undo the last import?", "التراجع عن آخر استيراد؟"), tr("Puts those shortcuts back on your desktop and removes their launcher entries.", "يعيد تلك الاختصارات إلى سطح المكتب ويزيل عناصرها من المشغّل."), tr("Undo import", "تراجع"), () => {
      if (PREVIEW) return handlers.undone({ batch, results: [] });
      send("undoImport", { batch });
    });
  }

  // ───────────────────────────── settings, profiles & helpers ─────────────────────────────
  function openSettings(tab) {
    if (EL.views.settings) EL.views.settings.open(tab);
  }

  function openProfiles() {
    openSettings("backup");
  }

  function profileBarHtml() {
    if (state.q || state.view !== "home") return "";
    const profs = state.cfg.settings.profiles || [];
    if (!profs.length) return "";
    const cur = state.cfg.settings.activeProfile || "";
    return `<div class="profbar" role="group" aria-label="${esc(tr("Focus profiles", "ملفات التركيز"))}">
      <span class="muted">${esc(tr("Focus", "التركيز"))}</span>
      ${profs.map((p) => `<button type="button" class="pchip ${cur === p.id ? "on" : ""}" data-prof="${esc(p.id)}">${esc(loc(p.name))}</button>`).join("")}
      <button type="button" class="pchip add" data-prof="__manage" title="${esc(tr("Manage profiles & layouts", "إدارة الملفات والتخطيطات"))}" aria-label="${esc(tr("Manage profiles", "إدارة الملفات"))}">⚙</button>
    </div>`;
  }

  function activateProfile(id) {
    const s = state.cfg.settings;
    const next = s.activeProfile === id ? "" : id;
    s.activeProfile = next;
    const prof = (s.profiles || []).find((p) => p.id === next);
    if (prof) {
      if (prof.theme) {
        s.theme = Object.assign({}, s.theme || {}, { preset: prof.theme.preset || (s.theme || {}).preset, backdrop: prof.theme.backdrop || s.backdrop });
        if (prof.theme.backdrop) s.backdrop = prof.theme.backdrop;
        applyAccent();
      }
      if (!PREVIEW) send("profile", { id: prof.id });
      else if (prof.layout) toast("Preview — would snap layout " + prof.layout);
    } else {
      toast(tr("Focus profile cleared", "تم إلغاء ملف التركيز"));
    }
    commit();
    state.animate = true;
    render();
  }

  function archiveEntry(id, archived) {
    const a = byId(id);
    if (!a) return;
    a.archived = !!archived;
    commit();
    state.animate = false;
    render();
    toast(archived ? tr(`Archived ${a.name}`, `تمت أرشفة ${a.name}`) : tr(`Restored ${a.name}`, `تمت استعادة ${a.name}`));
  }

  function archiveStale() {
    const stale = staleEntries();
    if (!stale.length) return;
    confirmModal(tr(`Archive ${stale.length} unused entries?`, `أرشفة ${cnt(stale.length, "entry", true)} غير مستخدمة؟`), tr("Moves them to Archive without deleting anything.", "ينقلها إلى الأرشيف دون حذف أي شيء."), tr("Archive all", "أرشفة الكل"), () => {
      stale.forEach((a) => { a.archived = true; });
      commit();
      state.animate = true;
      render();
      toast(tr(`Archived ${stale.length} entries`, `تمت أرشفة ${cnt(stale.length, "entry", true)}`));
    });
  }

  function showRecents(d) {
    const items = (d && d.items) || [];
    const entry = d && d.id ? byId(d.id) : null;
    openModal(`<div class="modal" style="width:min(540px,100%)">
      <header><h2>${esc(entry ? tr(`${entry.name} — recent files`, `${entry.name} — الملفات الأخيرة`) : tr("Recent files", "الملفات الأخيرة"))}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        ${items.length ? `<div class="pick" style="margin-top:0">${items.map((it, i) =>
          `<div class="pickrow" data-rec="${i}"><span class="pn">${esc(it.label)}</span><span class="pp">${esc(it.path)}</span></div>`
        ).join("")}</div>` : `<div class="empty" style="padding:24px">${te("No recent files found for this app.", "لا توجد ملفات أخيرة لهذا التطبيق.")}</div>`}
      </div>
      <footer><button class="btn" data-close>${te("Close", "إغلاق")}</button></footer>
    </div>`, (ov) => {
      ov.querySelectorAll("[data-rec]").forEach((row) => {
        row.onclick = () => {
          const idx = +row.dataset.rec;
          closeModal();
          send("openRecent", { id: d.id, index: idx });
        };
      });
    });
  }

  function mergeCatalog(imp) {
    const have = new Set(state.cfg.apps.map((a) => (a.path || a.id || "").toLowerCase()));
    let n = 0;
    for (const a of (imp && imp.apps) || []) {
      const key = (a.path || a.id || "").toLowerCase();
      if (key && have.has(key)) continue;
      state.cfg.apps.push(Object.assign({}, a, { id: uniqueId(a.name || a.id || "app") }));
      if (key) have.add(key);
      n++;
    }
    return n;
  }

  function resetCatalog() {
    state.cfg.apps = seedApps();
    state.cfg.seedVersion = SEED_VERSION;
    commit();
    state.view = "home";
    state.animate = true;
    render();
    toast(tr("Catalog emptied. Scan this PC to fill it again.", "أُفرغ الفهرس. افحص هذا الجهاز لملئه من جديد."));
  }

  function captureHotkey(e) {
    e.preventDefault(); e.stopPropagation();
    const cb = state.onHotkeyCaptured;
    const capMode = state.capturing;
    if (e.key === "Escape") {
      state.capturing = false;
      state.onHotkeyCaptured = null;
      if (cb) { cb(null); return; }
      return;
    }
    if (["Control", "Alt", "Shift", "Meta"].includes(e.key)) return;
    const mods = [];
    if (e.ctrlKey) mods.push("Ctrl"); if (e.altKey) mods.push("Alt"); if (e.shiftKey) mods.push("Shift"); if (e.metaKey) mods.push("Win");
    if (!mods.length) return toast(tr("Include Ctrl, Alt or Shift so it doesn't hijack typing.", "استخدم Ctrl أو Alt أو Shift مع المفتاح."), true);
    const chord = mods.concat(e.code).join("+");
    state.capturing = false;
    state.onHotkeyCaptured = null;

    if (typeof capMode === "string" && capMode.startsWith("keymap:")) {
      const kmKey = capMode.slice(7);
      state.cfg.settings.keymap = state.cfg.settings.keymap || {};
      state.cfg.settings.keymap[kmKey] = chord;
      commit();
      if (cb) cb(chord);
      return;
    }

    const which = capMode === "capture" ? "captureHotkey" : "hotkey";
    state.cfg.settings[which] = chord;
    state.cfg.settings.keymap = state.cfg.settings.keymap || {};
    state.cfg.settings.keymap[which === "captureHotkey" ? "global:capture" : "global:summon"] = chord;
    commit();
    renderStatus(); renderRail();
    toast((which === "captureHotkey" ? tr("Capture hotkey set to ", "اختصار الالتقاط الآن: ") : tr("Hotkey set to ", "الاختصار الآن: ")) + fmtHotkey(chord));
    if (cb) cb(chord);
  }

  // ───────────────────────────── context menu ─────────────────────────────
  function showCtx(x, y, id) {
    if (!id) return;
    if (String(id).startsWith("file:")) return showFileCtx(x, y, id);
    if (String(id).startsWith("sys:")) return;
    const a = byId(id); if (!a) return;
    const isGroup = a.kind === "group";
    const items = [
      ["open", isGroup ? (a.mode === "all" ? tr("Start everything", "تشغيل الكل") : tr("Open menu", "فتح القائمة")) : tr("Open", "فتح"), "Enter"],
      isRunning(a) && !isGroup ? ["focus", tr("Switch to window", "الانتقال إلى النافذة"), "Ctrl+Enter"] : null,
      !isGroup && a.kind === "app" ? ["admin", tr("Run as administrator", "تشغيل كمسؤول"), "Shift+Enter"] : null,
      !isGroup ? ["details", tr("Details…", "التفاصيل…"), ""] : null,
      !isGroup && a.kind !== "url" ? ["loc", tr("Open file location", "فتح موقع الملف"), ""] : null,
      a.port && isRunning(a) ? ["stop", tr(`Stop service (:${a.port})`, `إيقاف الخدمة (المنفذ ${a.port})`), ""] : null,
      "sep",
      ["pin", a.pinned ? tr("Unpin", "إلغاء التثبيت") : tr("Pin to Home & tray", "تثبيت في الرئيسية وشريط النظام"), ""],
      ["edit", tr("Edit…", "تعديل…"), "F2"],
      a.kind === "app" && !a.archived ? ["recents", tr("Recent files…", "الملفات الأخيرة…"), ""] : null,
      !isGroup ? ["copy", tr("Copy path", "نسخ المسار"), ""] : null,
      ["archive", a.archived ? tr("Restore from archive", "استعادة من الأرشيف") : tr("Archive", "أرشفة"), ""],
      a.kind === "app" ? ["blockUpdate", tr("Block updates", "حظر التحديثات"), ""] : null,
      ["select", state.picked.has(id) ? tr("Unselect", "إلغاء التحديد") : tr("Select", "تحديد"), "Space"],
      "sep",
      ["remove", tr("Remove from Elauncher", "إزالة من Elauncher"), ""],
      a.kind === "app" ? ["uninstall", tr("Uninstall…", "إلغاء التثبيت من الجهاز…"), ""] : null,
    ].filter(Boolean);
    const ctx = $("#ctx");
    ctx.innerHTML = items.map((it) => it === "sep" ? '<div class="csep"></div>'
      : `<div class="ci ${it[0] === "remove" || it[0] === "stop" ? "dangerous" : ""}" data-c="${it[0]}">${esc(it[1])}${it[2] ? `<kbd>${esc(it[2])}</kbd>` : ""}</div>`).join("");
    ctx.hidden = false;
    const r = ctx.getBoundingClientRect();
    ctx.style.left = Math.max(6, Math.min(x, innerWidth - r.width - 6)) + "px";
    ctx.style.top = Math.max(6, Math.min(y, innerHeight - r.height - 6)) + "px";
    ctx.onclick = (ev) => {
      const c = ev.target.closest(".ci"); if (!c) return;
      hideCtx();
      switch (c.dataset.c) {
        case "open": launch(id); break;
        case "focus": launch(id, { focus: true }); break;
        case "admin": launch(id, { admin: true }); break;
        case "loc": send("openLocation", { id }); break;
        case "stop": confirmModal(tr("Stop this service?", "إيقاف هذه الخدمة؟"), tr(`Ends whatever is listening on :${a.port} (and its child processes). It can be started again from here.`, `ينهي ما يعمل على المنفذ ${a.port} مع عملياته الفرعية، ويمكنك تشغيله مجدداً من هنا.`), tr("Stop", "إيقاف"), () => send("stopPort", { port: a.port })); break;
        case "pin": togglePin(id); break;
        case "edit": openEditor(a); break;
        case "copy": state.copyFor = id; delete state.files[id]; if (PREVIEW) EL.care.copy(a.path); else send("fileInfo", { id }); break;
        case "remove": removeEntry(id); break;
        case "details": EL.care.openDetails(id); break;
        case "select": EL.selection.click({ target: document.body, ctrlKey: true }, { dataset: { id } }); break;
        case "recents": PREVIEW ? toast("Preview — would list recent files") : send("recents", { id }); break;
        case "archive": archiveEntry(id, !a.archived); break;
        case "blockUpdate": {
          const rule = (a.name || "").trim();
          if (!rule) break;
          if (PREVIEW) toast(`Preview — would block updates for ${rule}`);
          else {
            mod("updater", "blocklistAdd", { rule });
            toast(tr(`Blocked future updates for ${rule}`, `تم حظر تحديثات ${rule} القادمة`));
          }
          break;
        }
        case "uninstall": uninstallEntry(a); break;
      }
    };
  }
  function positionCtx(ctx, x, y) {
    ctx.hidden = false;
    const r = ctx.getBoundingClientRect();
    ctx.style.left = Math.max(6, Math.min(x, innerWidth - r.width - 6)) + "px";
    ctx.style.top = Math.max(6, Math.min(y, innerHeight - r.height - 6)) + "px";
  }
  function openSidebarSettings() {
    openSettings("appearance");
    setTimeout(() => { const el = $("#set-sidebar"); if (el) el.scrollIntoView({ block: "start" }); }, 60);
  }
  function showCatMenu(x, y, cat) {
    const ctx = $("#ctx");
    const cur = catKey(cat);
    const ord = syncCategoryOrder();
    const pos = ord.indexOf(cat);
    ctx.innerHTML = `<div class="catpick"><div class="cphead">${esc(loc(cat))}</div><div class="cpgrid">` +
      Object.keys(CAT_PALETTE).map((k) => `<span class="swatch ${cur === k ? "on" : ""}" data-k="${k}" title="${k}" style="background:rgb(${CAT_PALETTE[k]})"></span>`).join("") +
      `</div><div class="ci" data-k="">${esc(tr("Automatic colour", "لون تلقائي"))}</div></div>` +
      `<div class="csep"></div>` +
      (pos > 0 ? `<div class="ci" data-ra="up">${esc(tr("Move up", "نقل لأعلى"))}</div>` : "") +
      (pos >= 0 && pos < ord.length - 1 ? `<div class="ci" data-ra="down">${esc(tr("Move down", "نقل لأسفل"))}</div>` : "") +
      `<div class="ci" data-ra="rename">${esc(tr("Rename category…", "إعادة تسمية الفئة…"))}</div>` +
      `<div class="ci" data-ra="hide">${esc(tr("Hide from sidebar", "إخفاء من الشريط الجانبي"))}</div>` +
      `<div class="csep"></div>` +
      `<div class="ci" data-ra="customize">${esc(tr("Customize sidebar…", "تخصيص الشريط الجانبي…"))}</div>`;
    positionCtx(ctx, x, y);
    ctx.onclick = (ev) => {
      const kEl = ev.target.closest("[data-k]");
      if (kEl) {
        const map = state.cfg.settings.catColors || (state.cfg.settings.catColors = {});
        if (kEl.dataset.k) map[cat] = kEl.dataset.k; else delete map[cat];
        state.cfg.settings.colorCategories = true;
        hideCtx(); commit(); state.animate = false; render();
        return;
      }
      const ra = ev.target.closest("[data-ra]"); if (!ra) return;
      hideCtx();
      if (ra.dataset.ra === "up") moveCategory(cat, -1);
      else if (ra.dataset.ra === "down") moveCategory(cat, 1);
      else if (ra.dataset.ra === "rename") openRenameCategory(cat);
      else if (ra.dataset.ra === "hide") toggleRailCategory(cat);
      else if (ra.dataset.ra === "customize") openSidebarSettings();
    };
  }
  function showRailMenu(x, y) {
    const ctx = $("#ctx");
    const r = ensureRail();
    const hiddenN = r.hiddenCategories.length + r.hiddenTabs.length;
    const mark = (on) => (on ? "✓ " : "   ");
    ctx.innerHTML =
      `<div class="cphead" style="padding:6px 10px 4px">${esc(tr("Sidebar", "الشريط الجانبي"))}</div>` +
      `<div class="ci" data-rs="flat">${esc(mark(r.style === "flat") + tr("Flat style", "نمط مسطح"))}</div>` +
      `<div class="ci" data-rs="pills">${esc(mark(r.style === "pills") + tr("Pills style", "نمط كبسولات"))}</div>` +
      `<div class="ci" data-rs="minimal">${esc(mark(r.style === "minimal") + tr("Minimal style", "نمط بسيط"))}</div>` +
      `<div class="csep"></div>` +
      `<div class="ci" data-rt="showCounts">${esc(mark(r.showCounts) + tr("Show item counts", "إظهار الأعداد"))}</div>` +
      `<div class="ci" data-rt="compact">${esc(mark(r.compact) + tr("Compact rows", "صفوف مكثفة"))}</div>` +
      `<div class="ci" data-rt="categoriesCollapsed">${esc(mark(r.categoriesCollapsed) + tr("Collapse categories", "طي الفئات"))}</div>` +
      (hiddenN > 0 ? `<div class="csep"></div><div class="ci" data-rt="showAll">${esc(tr(`Show all hidden (${hiddenN})`, `إظهار المخفي (${hiddenN})`))}</div>` : "") +
      `<div class="csep"></div>` +
      `<div class="ci" data-rt="customize">${esc(tr("Customize sidebar…", "تخصيص الشريط الجانبي…"))}</div>`;
    positionCtx(ctx, x, y);
    ctx.onclick = (ev) => {
      const rs = ev.target.closest("[data-rs]");
      if (rs) { r.style = rs.dataset.rs; hideCtx(); applyAccent(); commit(); state.animate = false; render(); return; }
      const rt = ev.target.closest("[data-rt]"); if (!rt) return;
      hideCtx();
      const act = rt.dataset.rt;
      if (act === "customize") return openSidebarSettings();
      if (act === "showAll") { r.hiddenCategories = []; r.hiddenTabs = []; r.categoriesCollapsed = false; }
      else r[act] = !r[act];
      applyAccent(); commit(); state.animate = false; render();
    };
  }
  function hideCtx() { const c = $("#ctx"); c.hidden = true; c.innerHTML = ""; c.onclick = null; }

  // items: { label, keys, checked, danger, dot, run }, null for a line. Arrow keys work in every menu, see menuKey().
  function showMenu(x, y, items) {
    const list = items.filter((i, n) => i !== undefined && !(i === null && n === 0));
    const ctx = $("#ctx");
    ctx.innerHTML = list.map((i, n) => i === null ? '<div class="csep" role="separator"></div>'
      : `<div class="ci ${i.danger ? "dangerous" : ""}" role="${i.checked === undefined ? "menuitem" : "menuitemradio"}" ${i.checked === undefined ? "" : `aria-checked="${i.checked}"`} data-n="${n}" style="${i.dot || ""}">${i.dot !== undefined ? '<span class="cdot"></span>' : ""}${i.checked === undefined ? "" : `<span class="cchk">${i.checked ? "✓" : ""}</span>`}${esc(i.label)}${i.keys ? `<kbd>${esc(i.keys)}</kbd>` : ""}</div>`).join("");
    positionCtx(ctx, x, y);
    ctx.onclick = (ev) => {
      const c = ev.target.closest(".ci"); if (!c) return;
      const i = list[+c.dataset.n];
      hideCtx(); i.run();
    };
  }

  function menuKey(e) {
    const rows = [...document.querySelectorAll("#ctx .ci")], at = rows.findIndex((r) => r.classList.contains("kf"));
    const go = (n) => { rows.forEach((r) => r.classList.remove("kf")); rows[n].classList.add("kf"); rows[n].scrollIntoView({ block: "nearest" }); };
    if (e.key === "ArrowDown") go((at + 1) % rows.length);
    else if (e.key === "ArrowUp") go((at <= 0 ? rows.length : at) - 1);
    else if (e.key === "Home") go(0);
    else if (e.key === "End") go(rows.length - 1);
    else if ((e.key === "Enter" || e.key === " ") && at >= 0) rows[at].click();
    else if (e.key === "Escape" || e.key === "Tab") hideCtx();
    else return false;
    return true;
  }

  function askText(title, label, ok, done, value) {
    openModal(`<div class="modal" style="width:min(400px,100%)">
      <header><h2>${esc(title)}</h2><button class="x" data-close>×</button></header>
      <div class="content"><label class="f"><span>${esc(label)}</span><input class="in" id="at-in" value="${esc(value || "")}" autofocus></label></div>
      <footer><button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn primary" id="at-ok">${esc(ok)}</button></footer></div>`, (ov) => {
      const inp = ov.querySelector("#at-in"), go = () => { const v = inp.value.trim(); if (!v) return inp.focus(); closeModal(); done(v); };
      ov.querySelector("#at-ok").onclick = go;
      inp.onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); go(); } };
    });
  }

  // ───────────────────────────── window and quitting ─────────────────────────────
  const setWindow = (mode) => { if (PREVIEW) { handlers.windowMode({ mode: mode === "toggle-full" && state.winMode !== "fullscreen" ? "fullscreen" : mode === "toggle-max" && state.winMode !== "maximized" ? "maximized" : "normal" }); } else send("windowMode", { mode }); };
  function quit(sure) { flush(); if (PREVIEW) toast("Preview: would quit"); else send("quit", { sure: !!sure }); }

  function windowMenu(x, y) {
    const s = state.cfg.settings, close = (id, en, ar) => ({ label: tr(en, ar), checked: s.closeAction === id, run: () => { s.closeAction = id; commit(); applyDirection(); toast(tr("The close button does this from now on.", "سيفعل زر الإغلاق هذا من الآن.")); } });
    // Buttons that a narrow window has no room for.
    const noRoom = ["#btnAdd", "#btnView", "#btnKeep", "#btnCompact", "#btnDesk"].map((s) => $(s)).filter((b) => !b.hidden && !b.offsetParent)
      .map((b) => ({ label: b.title.replace(/\s*\([^)]*\)$/, ""), checked: b.id === "btnAdd" || b.id === "btnView" ? undefined : b.classList.contains("on"), run: () => b.click() }));
    showMenu(x, y, [
      ...noRoom, noRoom.length ? null : undefined,
      { label: state.winMode === "fullscreen" ? tr("Leave full screen", "الخروج من ملء الشاشة") : tr("Full screen", "ملء الشاشة"), keys: fmtHotkey(keyFor("app:fullscreen", "F11")), run: () => setWindow("toggle-full") },
      { label: state.winMode === "maximized" ? tr("Restore size", "استعادة الحجم") : tr("Maximize", "تكبير"), run: () => setWindow("toggle-max") },
      { label: tr("Minimize", "تصغير"), run: () => { flush(); send("minimize"); } }, null,
      { label: tr("Settings", "الإعدادات"), keys: fmtHotkey(keyFor("app:settings", "Ctrl+Comma")), run: () => openSettings() }, null,
      close("tray", "Close button hides in the tray", "زر الإغلاق يخفي في شريط النظام"),
      close("minimize", "Close button minimizes to the taskbar", "زر الإغلاق يصغّر إلى شريط المهام"),
      close("quit", "Close button quits", "زر الإغلاق ينهي البرنامج"),
      close("ask", "Close button asks", "زر الإغلاق يسأل"), null,
      { label: tr("Quit Elauncher", "إنهاء Elauncher"), keys: fmtHotkey(keyFor("app:quit", "Ctrl+KeyQ")), danger: true, run: () => quit() },
    ]);
  }

  // ───────────────────────────── keyboard ─────────────────────────────
  function spatial(dir) {
    if ((state.view === "services" || state.view === "scanner" || state.view === "updates" || state.view === "ai" || state.view === "organize" || state.view === "missing") && !state.q) return;
    const cards = Array.from(document.querySelectorAll("#main .card, #main .poster"));
    if (!cards.length) return;
    if (state.sel < 0) { state.sel = 0; return updateSelection(true); }
    const cur = cards[state.sel]; if (!cur) return;
    const cr = cur.getBoundingClientRect();
    const cx = cr.left + cr.width / 2, cy = cr.top + cr.height / 2;
    let best = -1, bestScore = Infinity;
    cards.forEach((c, i) => {
      if (i === state.sel) return;
      const r = c.getBoundingClientRect();
      const x = r.left + r.width / 2, y = r.top + r.height / 2;
      const dy = y - cy, dx = x - cx;
      if (dir === "down" && dy <= 4) return;
      if (dir === "up" && dy >= -4) return;
      const score = Math.abs(dy) * 1 + Math.abs(dx) * 3;
      if (score < bestScore) { bestScore = score; best = i; }
    });
    if (best >= 0) { state.sel = best; updateSelection(true); }
  }

  function eventToChord(e) {
    if (["Control", "Alt", "Shift", "Meta"].includes(e.key)) return "";
    const mods = [];
    if (e.ctrlKey) mods.push("Ctrl");
    if (e.altKey) mods.push("Alt");
    if (e.shiftKey) mods.push("Shift");
    if (e.metaKey) mods.push("Win");
    return mods.concat(e.code).join("+");
  }

  function keyFor(actionId, fallbackChord) {
    const km = (state.cfg && state.cfg.settings && state.cfg.settings.keymap) || {};
    return km[actionId] !== undefined ? km[actionId] : fallbackChord;
  }

  function matchesKeyAction(e, actionId, fallbackChord) {
    const bound = keyFor(actionId, fallbackChord);
    if (!bound) return false;
    const norm = EL.views.settings ? EL.views.settings.normalizeChord : (x) => x;
    return norm(eventToChord(e)) === norm(bound);
  }

  function onKey(e) {
    if (state.capturing) return captureHotkey(e);
    if (matchesKeyAction(e, "app:quit", "Ctrl+KeyQ")) { e.preventDefault(); return quit(); }
    if (matchesKeyAction(e, "app:fullscreen", "F11")) { e.preventDefault(); return setWindow("toggle-full"); }
    if (!$("#ctx").hidden && menuKey(e)) { e.preventDefault(); e.stopPropagation(); return; }
    if (EL.views.wizard && EL.views.wizard.isActive()) return;
    if (state.modal && state._ovKey && state._ovKey(e)) { e.preventDefault(); e.stopPropagation(); return; }
    const typing = ["INPUT", "SELECT", "TEXTAREA"].includes(document.activeElement && document.activeElement.tagName);

    if (state.modal) { if (e.key === "Escape") { e.preventDefault(); closeModal(); } return; }

    const ctrl = e.ctrlKey || e.metaKey;
    if (matchesKeyAction(e, "app:add", "Ctrl+KeyN")) { e.preventDefault(); return openAdd(); }
    if (matchesKeyAction(e, "app:settings", "Ctrl+Comma")) { e.preventDefault(); return state.view === "settings" ? EL.views.settings.close() : openSettings(); }
    if (matchesKeyAction(e, "app:toggleView", "Ctrl+KeyG")) { e.preventDefault(); state.cfg.settings.view = state.cfg.settings.view === "grid" ? "list" : "grid"; state.animate = true; commit(); return render(); }
    if (matchesKeyAction(e, "app:toggleCompact", "Ctrl+KeyM")) { e.preventDefault(); return toggleCompact(); }
    if (matchesKeyAction(e, "app:focusSearch", "Ctrl+KeyL")) { e.preventDefault(); if (state.view === "settings") EL.views.settings.close(); $("#search").focus(); $("#search").select(); return; }
    if (matchesKeyAction(e, "app:tidy", "Ctrl+KeyT")) { e.preventDefault(); return openImport(); }

    if (state.view === "settings" && !state.q) {
      if (e.key === "Escape") { e.preventDefault(); EL.views.settings.close(); }
      return;
    }

    const inText = typing && (document.activeElement.id !== "search" || state.q !== "");
    const used = EL.selection.key(e, inText);
    if (used === "native") return;
    if (used) { e.preventDefault(); return; }
    // A focused button is pressed by Enter and Space, not the card that happens to be marked.
    const button = document.activeElement && document.activeElement.closest("#main button, #tools button, #rail button, #status button, #main a, #main summary");
    if (button && (e.key === "Enter" || e.key === " ")) return;

    if (e.key === "Escape") {
      e.preventDefault();
      if (state.q) { state.q = ""; $("#search").value = ""; state.sel = -1; return render(); }
      if (state.sel >= 0) { state.sel = -1; return updateSelection(false); }
      if (state.winMode === "fullscreen") return setWindow("leave-full");
      flush();
      return send("hide");
    }
    const marked = state.items[state.sel];
    if (marked && (e.key === "ContextMenu" || (e.shiftKey && e.key === "F10"))) {
      e.preventDefault();
      const r = document.getElementById("opt-" + state.sel).getBoundingClientRect();
      state.ownMenu = Date.now();
      return showCtx(r.left + 24, r.top + 24, marked);
    }
    // Shift and an arrow key take the next entry into the selection.
    if (e.shiftKey && !inText && marked && byId(marked) && /^Arrow/.test(e.key)) {
      e.preventDefault();
      if (!state.picked.has(state.anchor)) state.anchor = marked;
      if (e.key === "ArrowUp" || e.key === "ArrowDown") spatial(e.key === "ArrowUp" ? "up" : "down");
      else { state.sel = Math.max(0, Math.min(state.items.length - 1, state.sel + ((e.key === "ArrowRight") === !isAr() ? 1 : -1))); updateSelection(true); }
      return EL.selection.range(state.items[state.sel]);
    }
    if (e.key === "ArrowDown") { e.preventDefault(); return spatial("down"); }
    if (e.key === "ArrowUp") { e.preventDefault(); return spatial("up"); }
    const ahead = isAr() ? "ArrowLeft" : "ArrowRight", back = isAr() ? "ArrowRight" : "ArrowLeft";
    if (e.key === ahead && (!typing || $("#search").selectionStart === $("#search").value.length)) {
      e.preventDefault(); if (state.items.length) { state.sel = Math.min(state.sel + 1, state.items.length - 1); updateSelection(true); } return;
    }
    if (e.key === back && (!typing || $("#search").selectionStart === 0)) {
      if (state.sel > 0) { e.preventDefault(); state.sel--; updateSelection(true); } return;
    }
    if (e.key === "Enter") {
      e.preventDefault();
      const qt = state.q.trim();
      if (qt.startsWith("?")) return fxAsk(qt);
      if (qt.startsWith("+")) return fxCapture(qt);
      const i = state.sel >= 0 ? state.sel : (qt && state.items.length ? 0 : -1);
      const id = state.items[i];
      if (id) return launch(id, { admin: e.shiftKey, focus: ctrl });
      if (state.spot && state.spot.kind === "feedback") {
        if (state.spot.defaultAction === "star") starRepo();
        else openFeedback();
        return;
      }
      if (state.spot && state.spot.copyText) {
        try { navigator.clipboard.writeText(state.spot.copyText); toast(tr(`Copied ${state.spot.copyText}`, `تم نسخ ${state.spot.copyText}`)); } catch (_) { }
        return;
      }
      if (qt) return send("runRaw", { text: state.q });
      return;
    }
    if (e.key === "F2" && state.items[state.sel] && byId(state.items[state.sel])) { e.preventDefault(); return openEditor(byId(state.items[state.sel])); }
    if (e.altKey && /^[1-9]$/.test(e.key)) {
      e.preventDefault();
      const id = state.items[+e.key - 1]; if (id) launch(id);
      return;
    }
    if (e.key === "Tab" && !state.q) {
      e.preventDefault();
      const r = ensureRail();
      const ht = new Set(r.hiddenTabs);
      const hc = new Set(r.hiddenCategories);
      const views = ["home", "all"]
        .concat(ht.has("games") ? [] : ["games"])
        .concat(catOrder().filter((c) => c !== "Games" && !hc.has(c)).map((c) => "cat:" + c));
      let i = views.indexOf(state.view); if (i < 0) i = 0;
      setView(views[(i + (e.shiftKey ? views.length - 1 : 1)) % views.length]);
      return;
    }
    if (!typing && e.key.length === 1 && !ctrl && !e.altKey) { $("#search").focus(); }
  }

  // ───────────────────────────── drag: reorder + drop files ─────────────────────────────
  let dragId = null;
  function bindDrag() {
    const main = $("#main");
    main.addEventListener("dragstart", (e) => {
      const c = e.target.closest(".card, .poster"); if (!c) return;
      dragId = c.dataset.id;
      e.dataTransfer.effectAllowed = "move";
      e.dataTransfer.setData("text/plain", dragId);
      c.classList.add("dragging");
    });
    main.addEventListener("dragend", () => {
      dragId = null;
      document.querySelectorAll(".dragging,.dropbefore").forEach((x) => x.classList.remove("dragging", "dropbefore"));
    });
    main.addEventListener("dragover", (e) => {
      if (!dragId) return;
      const c = e.target.closest(".card, .poster");
      if (!c || c.dataset.id === dragId) return;
      e.preventDefault();
      document.querySelectorAll(".dropbefore").forEach((x) => x.classList.remove("dropbefore"));
      c.classList.add("dropbefore");
    });
    main.addEventListener("drop", (e) => {
      if (!dragId) return;
      const c = e.target.closest(".card, .poster");
      if (!c || c.dataset.id === dragId) return;
      e.preventDefault();
      const sec = c.closest(".section");
      const ids = Array.from(sec.querySelectorAll(".card, .poster")).map((x) => x.dataset.id).filter((id) => id !== dragId);
      const at = ids.indexOf(c.dataset.id);
      ids.splice(at < 0 ? ids.length : at, 0, dragId);
      ids.forEach((id, i) => { const a = byId(id); if (a) a.order = i + 1; });
      commit(); state.animate = false; render();
    });

    // files from Explorer → add to the launcher
    const hasFiles = (e) => e.dataTransfer && Array.from(e.dataTransfer.types || []).includes("Files");
    document.addEventListener("dragover", (e) => { if (hasFiles(e)) { e.preventDefault(); document.body.classList.add("dropping"); } });
    document.addEventListener("dragleave", (e) => { if (!e.relatedTarget) document.body.classList.remove("dropping"); });
    document.addEventListener("drop", (e) => {
      document.body.classList.remove("dropping");
      if (!hasFiles(e)) return;
      e.preventDefault();
      if (host && host.postMessageWithAdditionalObjects) host.postMessageWithAdditionalObjects({ type: "dropFiles" }, e.dataTransfer.files);
      else toast(tr("Dropping files needs the desktop app.", "إفلات الملفات يحتاج تطبيق سطح المكتب."), true);
    });
  }

  // ───────────────────────────── events ─────────────────────────────
  function bind() {
    document.addEventListener("keydown", onKey, true);
    document.addEventListener("contextmenu", (e) => {
      e.preventDefault();
      if (Date.now() - (state.ownMenu || 0) < 300) return;            // opened by the menu key a moment ago
      const c = e.target.closest(".card, .poster");
      if (c && state.picked.size > 1 && state.picked.has(c.dataset.id)) return EL.selection.contextMenu(e.clientX, e.clientY);
      if (c) { state.sel = +c.dataset.i; updateSelection(false); showCtx(e.clientX, e.clientY, c.dataset.id); }
      else if (e.target.closest("#top") && !e.target.closest("input")) windowMenu(e.clientX, e.clientY);
      else hideCtx();
    });
    // The title area moves the window once the mouse really moves, so that a double-click stays a double-click.
    let grip = null;
    const inTitle = (e) => e.target.closest("#top") && !e.target.closest("input,button,label");
    document.addEventListener("mousedown", (e) => {
      if (!e.target.closest("#ctx")) hideCtx();
      grip = e.button === 0 && inTitle(e) ? { x: e.screenX, y: e.screenY } : null;
    });
    document.addEventListener("mousemove", (e) => {
      if (!grip || !(e.buttons & 1) || Math.abs(e.screenX - grip.x) + Math.abs(e.screenY - grip.y) < 5) return;
      grip = null;
      send("drag");
    });
    document.addEventListener("mouseup", () => { grip = null; });
    document.addEventListener("dblclick", (e) => { if (inTitle(e)) setWindow("toggle-max"); });
    window.addEventListener("blur", hideCtx);
    // broken icon / cover → fall back to the letter tile
    document.addEventListener("error", (e) => {
      const t = e.target;
      if (t && t.tagName === "IMG" && t.dataset.id) {
        const a = byId(t.dataset.id);
        if (t.dataset.cover) delete state.covers[t.dataset.id]; else delete state.icons[t.dataset.id];
        const tile = document.createElement("span");
        tile.className = "tile"; tile.style.setProperty("--h", hue(a ? a.name : "x"));
        tile.textContent = ((a && a.name.trim()[0]) || "?").toUpperCase();
        t.replaceWith(tile);
      }
    }, true);

    $("#main").addEventListener("click", (e) => {
      if (EL.views.services && EL.views.services.handleClick(e.target)) return;
      const ak = e.target.closest("[data-ask]");
      if (ak && state.ask) {
        const a = state.ask;
        if (ak.dataset.ask === "copy") { try { navigator.clipboard.writeText(a.text); toast(tr("Copied", "تم النسخ")); } catch (_) { toast(tr("Couldn't copy", "تعذّر النسخ"), true); } }
        else if (ak.dataset.ask === "save") { send("saveNote", { title: a.q.slice(0, 60), body: `## Question\n\n${a.q}\n\n## Answer (${a.backend})\n\n${a.text}`, source: "elauncher ask" }); }
        else if (ak.dataset.ask === "term") { send("continueInTerminal", { text: a.q, provider: a.backend }); }
        else if (ak.dataset.ask === "stop") { send("askStop"); }
        return;
      }
      const pc = e.target.closest("[data-prof]");
      if (pc) { if (pc.dataset.prof === "__manage") return openProfiles(); return activateProfile(pc.dataset.prof); }
      const gs = e.target.closest("[data-gs]");
      if (gs) { state.cfg.settings.gamesSort = gs.dataset.gs; commit(); state.animate = false; return render(); }
      const act = e.target.closest("[data-act]");
      if (act && act.dataset.act === "archiveStale") return archiveStale();
      const card = e.target.closest(".card, .poster");
      if (act && act.dataset.act === "pin" && card) { e.stopPropagation(); return togglePin(card.dataset.id); }
      if (act && act.dataset.act === "add") return openAdd();
      if (act && act.dataset.act === "addQuery") return openAdd(state.q);
      if (act && act.dataset.act === "addGames") return openAddGames();
      if (act && act.dataset.act === "import") return openImport();
      if (act && act.dataset.act === "scan") return setView("scanner");
      if (act && act.dataset.act === "noticeOk") { state.cfg.notice = null; send("noticeSeen"); return render(); }
      if (act && act.dataset.act === "noticeUndo") { state.cfg.notice.removed = []; if (!PREVIEW) send("undoUpgrade"); return render(); }
      if (!card || !card.dataset.id) return;
      if (byId(card.dataset.id) && EL.selection.click(e, card)) return;
      launch(card.dataset.id);
    });
    $("#main").addEventListener("mousemove", (e) => {
      const c = e.target.closest(".card, .poster");
      if (c && c.dataset.i != null && +c.dataset.i !== state.sel && e.movementX + e.movementY !== 0) { state.sel = +c.dataset.i; updateSelection(false); }
    });
    $("#rail").addEventListener("click", (e) => {
      const act = e.target.closest("[data-rail-act]");
      if (act) {
        if (act.dataset.railAct === "toggle-cats") {
          const r = ensureRail(); r.categoriesCollapsed = !r.categoriesCollapsed;
          commit(); renderRail();
        } else if (act.dataset.railAct === "customize") {
          openSidebarSettings();
        }
        return;
      }
      const t = e.target.closest(".tab");
      if (t) { state.animate = true; setView(t.dataset.view); }
    });
    $("#rail").addEventListener("contextmenu", (e) => {
      e.preventDefault(); e.stopPropagation();
      const t = e.target.closest(".tab[data-cat]");
      if (t) showCatMenu(e.clientX, e.clientY, t.dataset.cat);
      else showRailMenu(e.clientX, e.clientY);
    });
    let dragCat = null;
    $("#rail").addEventListener("dragstart", (e) => {
      const t = e.target.closest(".tab[data-cat]"); if (!t) return;
      dragCat = t.dataset.cat;
      e.dataTransfer.effectAllowed = "move";
      e.dataTransfer.setData("application/x-el-cat", dragCat);
      t.classList.add("dragging");
    });
    $("#rail").addEventListener("dragend", () => {
      dragCat = null;
      $("#rail").querySelectorAll(".dragging,.dropbefore").forEach((x) => x.classList.remove("dragging", "dropbefore"));
    });
    $("#rail").addEventListener("dragover", (e) => {
      if (!dragCat) return;
      const t = e.target.closest(".tab[data-cat]");
      if (!t || t.dataset.cat === dragCat) return;
      e.preventDefault();
      $("#rail").querySelectorAll(".dropbefore").forEach((x) => x.classList.remove("dropbefore"));
      t.classList.add("dropbefore");
    });
    $("#rail").addEventListener("drop", (e) => {
      if (!dragCat) return;
      const t = e.target.closest(".tab[data-cat]");
      if (!t || t.dataset.cat === dragCat) return;
      e.preventDefault();
      const src = dragCat;
      dragCat = null;
      reorderCategory(src, t.dataset.cat);
    });

    $("#search").addEventListener("input", (e) => {
      state.q = e.target.value;
      state.picked.clear();
      const t = state.q.trim();
      state.sel = t && !t.startsWith("?") && !t.startsWith("+") ? 0 : -1;
      if (state.ask && askText(t) !== state.ask.q) state.ask = null;
      state.animate = false;
      scheduleFileSearch();
      render();
    });
    $("#servicesChip").addEventListener("click", () => setView("services"));
    const wuChip = $("#wuChip");
    if (wuChip) wuChip.addEventListener("click", () => { if (EL.views.wushield) EL.views.wushield.openModal(); });
    const appUpdChip = $("#appUpdChip");
    if (appUpdChip) appUpdChip.addEventListener("click", () => {
      if (state.update && state.update.available) EL.care.openUpdate(); else openSettings("updates");
    });
    const pkgUpdChip = $("#pkgUpdChip");
    if (pkgUpdChip) pkgUpdChip.addEventListener("click", () => setView("updates"));
    const feedbackChip = $("#feedbackChip");
    if (feedbackChip) feedbackChip.addEventListener("click", () => openFeedback());
    const starChip = $("#starChip");
    if (starChip) starChip.addEventListener("click", () => starRepo());
    $("#btnAdd").onclick = () => openAdd();
    $("#btnSettings").onclick = () => {
      if (state.view === "settings" && !state.q && EL.views.settings) EL.views.settings.close();
      else openSettings();
    };
    $("#btnView").onclick = () => { const s = state.cfg.settings; s.view = s.view === "grid" ? "list" : "grid"; state.animate = true; commit(); render(); };
    $("#btnCompact").onclick = () => toggleCompact();
    $("#btnKeep").onclick = () => { state.keepOpen = !state.keepOpen; send("keepOpen", { on: state.keepOpen }); renderStatus(); toast(state.keepOpen ? tr("Staying open until you hide it", "ستبقى النافذة مفتوحة حتى تخفيها") : tr("Will hide when you click away", "ستختفي النافذة عند النقر خارجها")); };
    $("#btnDesk").onclick = () => { if (PREVIEW) { state.iconsVisible = !state.iconsVisible; renderStatus(); } else send("toggleDesktopIcons"); };
    $("#btnMenu").onclick = (e) => { const r = e.currentTarget.getBoundingClientRect(); windowMenu(r.left, r.bottom + 4); };
    $("#btnFull").onclick = () => setWindow("toggle-full");
    $("#btnMax").onclick = () => setWindow("toggle-max");
    $("#btnMin").onclick = () => { flush(); send("minimize"); };
    $("#btnClose").onclick = (e) => { flush(); send("closeRequest", e && e.shiftKey ? { action: "ask" } : {}); };
    bindDrag();
    EL.selection.bind();
  }

  // ───────────────────────────── host messages ─────────────────────────────
  const entry_ = (x) => Object.assign({ id: "", name: "", cat: "Other", autoCat: "", kind: "app", path: "", args: "", note: "", icon: "", pinned: false,
    admin: false, gameId: "", port: 0, order: 0, mode: "menu", items: [], batch: "", gpuHeavy: false, archived: false, added: Date.now() }, x);

  // What every PC has. The host looked the folders up, because Windows lets people move them.
  const seedApps = () => (state.starter || []).map((x) => entry_(x));

  function normalizeCfg(c) {
    c = c || {};
    c.settings = Object.assign(defaultSettings(), c.settings || {});
    ensureRail(c.settings);
    c.apps = Array.isArray(c.apps) ? c.apps : [];
    c.apps.forEach((a) => {
      a.items = a.items || []; a.mode = a.mode || "menu"; a.port = a.port || 0; a.order = a.order || 0;
      a.gpuHeavy = !!a.gpuHeavy; a.archived = !!a.archived; a.added = a.added || 0;
    });
    c.usage = c.usage || {};
    c.seedVersion = c.seedVersion || 0;
    return c;
  }

  function firstRun() {
    const c = state.cfg;
    if (c.seedVersion >= SEED_VERSION) return;
    if (!c.seedVersion && !c.apps.length) c.apps = seedApps();
    if (!(c.settings.profiles || []).length) c.settings.profiles = seedProfiles();
    c.seedVersion = SEED_VERSION;
    commit();
  }

  const handlers = {
    persistence(d) {
      const box = $("#persistence");
      box.hidden = !(d.recoveryRequired || (d.unsaved && d.error));
      box.replaceChildren();
      if (box.hidden) return;
      const label = document.createElement("span");
      label.textContent = d.recoveryRequired
        ? tr("Catalog could not be read. Automatic saves are paused. ", "تعذّرت قراءة الفهرس، والحفظ التلقائي متوقف. ")
        : tr("Changes are not saved. ", "التغييرات غير محفوظة. ");
      box.appendChild(label);
      box.title = d.error || "";
      const button = (text, action) => {
        const b = document.createElement("button"); b.className = "btn small";
        b.textContent = text; b.onclick = action; box.appendChild(b);
      };
      if (d.recoveryRequired) {
        if (d.backup) button(tr("Restore last good backup", "استعادة آخر نسخة سليمة"), () => confirmModal(tr("Restore catalog?", "استعادة الفهرس؟"), tr("The unreadable file will be preserved. Changes made in this recovery session will be replaced by the backup.", "سيُحتفظ بالملف التالف، وتحل النسخة الاحتياطية محل ما تغيّر في هذه الجلسة."), tr("Restore", "استعادة"), () => send("recoverCatalog", { backup: true })));
        button(tr("Start a new catalog", "بدء فهرس جديد"), () => confirmModal(tr("Start a new catalog?", "بدء فهرس جديد؟"), tr("The unreadable file will be preserved. This replaces the catalog with a fresh one.", "سيُحتفظ بالملف التالف، ويحل محله فهرس جديد."), tr("Start new", "بدء جديد"), () => send("recoverCatalog", { backup: false })));
      } else button(tr("Retry save", "إعادة محاولة الحفظ"), () => send("retrySave"));
      button(tr("Open catalog folder", "فتح مجلد الفهرس"), () => send("openConfigDir"));
    },
    init(d) {
      state.cfg = normalizeCfg(d.config);
      state.ownerPins = Object.fromEntries(state.cfg.apps.map(a => [a.id, !!a.pinned]));
      state.exists = d.exists || {};
      state.offline = new Set(d.offline || []);
      state.starter = d.starter || [];
      state.winMode = d.windowMode || "normal";
      state.running = new Set(d.running || []);
      state.hotkeyStatus = d.hotkeyStatus || "off";
      state.version = d.version || "";
      state.configDir = d.configDir || "";
      state.systemInfo = d.systemInfo || "";
      state.iconsVisible = d.iconsVisible !== false;
      state.monitors = d.monitors || 1;
      state.captureStatus = d.captureHotkeyStatus || "off";
      state.layoutHotkeyStatuses = d.layoutHotkeyStatuses || {};
      if (d.brandName) state.brandName = d.brandName;
      state.brandWordmark = d.brandWordmark || "";
      state.editionActive = !!d.editionActive;
      state.hasPacks = !!d.hasPacks;
      if (d.currencySnapshot && d.currencySnapshot.ratesUsd) state.currency = d.currencySnapshot;
      if (d.modules) state.modules = d.modules;
      if (d.askProviders) state.askProviders = d.askProviders;
      if (d.captureFolder) state.captureFolder = d.captureFolder;
      if (d.update) state.update = d.update;
      firstRun();
      if (!PREVIEW) {
        send("sysActions");
        if (state.hasPacks) mod("services", "status", {});
        if (EL.views.wushield) EL.views.wushield.refreshStatus();
      } else if (EL.views.wushield) {
        EL.views.wushield.refreshStatus();
      }
      applyAccent();
      if (EL.views.wizard) EL.views.wizard.applyDirectionAndTheme();
      state.animate = true;
      render();
      if (d.visible && EL.views.kinlink) EL.views.kinlink.poll(state.view === "home");
      if (!state.cfg.settings.setupDone && !PREVIEW && EL.views.wizard) EL.views.wizard.open();
      else if (d.visible) explainAutoClose();
    },
    meta(d) {
      if (d.config) {
        const incoming = normalizeCfg(d.config);
        if (state.pendingConfig) {
          const pins = new Map(incoming.apps.map(a => [a.id, !!a.pinned]));
          for (const a of state.cfg.apps)
            if (pins.has(a.id) && !!a.pinned === state.ownerPins[a.id]) a.pinned = pins.get(a.id);
          state.cfg.usage = incoming.usage;
        } else state.cfg = incoming;
        state.ownerPins = Object.fromEntries(incoming.apps.map(a => [a.id, !!a.pinned]));
      }
      if (d.exists) state.exists = d.exists;
      if (d.offline) state.offline = new Set(d.offline);
      if (d.icons) state.icons = d.icons;
      if (d.covers) state.covers = d.covers;
      if (d.stats) state.stats = d.stats;
      state.animate = false;
      render();
      if (d.repaired && d.repaired.length) toast(tr(`Re-linked ${d.repaired.length} moved app${d.repaired.length > 1 ? "s" : ""}: `, `أُعيد ربط ${cnt(d.repaired.length, "app", true)}: `) + d.repaired.slice(0, 3).join(tr(", ", "، ")));
    },
    running(ids) { state.running = new Set(ids || []); state.animate = false; render(); },
    launchResult(d) {
      const el = document.querySelector(`#main [data-id="${CSS.escape(d.id)}"]`);
      if (el) el.classList.remove("launching");
      if (d.ok) { if (d.usage) state.cfg.usage[d.id] = d.usage; return; }
      if (d.cancelled) return;
      if (el) el.classList.add("failed");
      toast(d.error || tr("Couldn't launch that.", "تعذّر التشغيل."), true);
      const a = byId(d.id); if (a && a.kind !== "group") { state.exists[a.id] = false; renderRail(); renderStatus(); }
    },
    picked(d) {
      if (String(state.pickTarget).startsWith("relink:")) { const id = state.pickTarget.slice(7); state.pickTarget = null; return EL.care.relink(id, d); }
      if (state.pickTarget === "add") { closeModal(); openEditor(null, { name: d.name, path: d.path, args: d.args, kind: d.kind }); return; }
      const ov = $("#overlay");
      const set = (id, v, onlyIfEmpty) => { const el = ov.querySelector(id); if (el && (!onlyIfEmpty || !el.value)) el.value = v; };
      set("#ed-path", d.path); set("#ed-args", d.args || ""); set("#ed-name", d.name, true);
    },
    startMenu(list) { state.startMenu = list || []; if (state._drawAdd && state.modal) state._drawAdd(); },
    newPrograms(list) {
      state.newProgs = list || [];
      if (state.newProgs.length) {
        toast(tr(`${state.newProgs.length} new program${state.newProgs.length > 1 ? "s" : ""} installed`, `ثُبّت حديثاً: ${cnt(state.newProgs.length, "program")}`), false,
          { label: tr("Add…", "إضافة…"), fn: () => openAdd("", true) });
      }
    },
    games(list) { state.games = list || []; if (state._drawGames && state.modal) state._drawGames(); },
    desktop(d) { state.desk = d; state.iconsVisible = d.iconsVisible !== false; state.imp = null; if (state.modal) drawImport(); },
    desktopCount(d) {
      state.deskCount = d.count || 0; state.iconsVisible = d.iconsVisible !== false;
      state.desk = null;            // stale now
      state.animate = false; render();
    },
    desktopIcons(d) {
      state.iconsVisible = !!d.visible;
      renderStatus();
      toast(d.visible ? tr("Desktop icons are back", "عادت أيقونات سطح المكتب") : tr("Desktop icons hidden", "أُخفيت أيقونات سطح المكتب"));
      if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
    },
    openImport() { if (state.modal) closeModal(); openImport(); },
    tidyFolder(d) {
      state.cfg.settings.tidyFolder = d.path;
      commit();
      const el = document.querySelector("#st-tf"); if (el) el.textContent = d.path;
      if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
    },
    tidied(d) {
      const units = (state.imp && state.imp.picked) || [];
      const r = applyImport(d.batch, d.results || [], units);
      closeModal(); state.desk = null; state.animate = true; render();
      toast(tr(`Moved ${r.moved} shortcut${r.moved === 1 ? "" : "s"} · added ${r.added} to the launcher`, `تم نقل ${cnt(r.moved, "shortcut", true)} · أُضيف إلى المشغّل: ${r.added}`)
        + (r.failed ? tr(` · ${r.failed} couldn't move`, ` · تعذّر نقل ${r.failed}`) : ""), r.failed > 0);
    },
    undone(d) {
      const b = d.batch;
      const before = state.cfg.apps.length;
      state.cfg.apps = state.cfg.apps.filter((a) => a.batch !== b);
      state.cfg.settings.lastImportBatch = "";
      commit(); state.desk = null; state.animate = true; render();
      const back = (d.results || []).filter((r) => !r.error).length, gone = before - state.cfg.apps.length;
      toast(tr(`Put ${back} shortcuts back · removed ${gone} entries`, `أُعيد ${cnt(back, "shortcut")} · أُزيل ${cnt(gone, "entry")}`));
    },
    autoTidied(d) {
      // new shortcuts that appeared while we were watching → Inbox
      const to = {}; (d.results || []).forEach((r) => { if (r.to && !r.error) to[r.from] = r.to; });
      let n = 0; const used = [];
      for (const it of d.items || []) {
        if (!to[it.file]) continue;
        const e = entryFromItem(it, to[it.file], d.batch, used);
        used.push(e.id); delete e._g; e.cat = "Inbox";
        state.cfg.apps.push(e); n++;
      }
      if (n) { commit(); state.animate = false; render(); toast(tr(`Tidied ${n} new desktop shortcut${n > 1 ? "s" : ""} into Inbox`, `تم نقل ${cnt(n, "shortcut", true)} من سطح المكتب إلى الوارد`)); }
    },
    dropped(list) {
      const own = state.view.startsWith("cat:") ? state.view.slice(4) : "";
      let n = 0, cat = own;
      for (const f of list || []) {
        const auto = f.kind === "folder" ? "Folders" : f.cat || "Other";
        cat = own || auto;
        state.cfg.apps.push(entry_({ id: uniqueId(f.name), name: f.name, cat, autoCat: own ? "" : auto, kind: f.kind || "app", path: f.path, args: f.args || "" }));
        n++;
      }
      if (n) { commit(); state.animate = false; render(); toast(tr(`Added ${n} item${n > 1 ? "s" : ""} to ${cat}`, `تمت إضافة ${cnt(n, "entry", true)} إلى ${loc(cat)}`)); }
    },
    updateStatus(d) {
      const was = state.update || {};
      state.update = d;
      EL.care.updateChanged(d);
      renderChips();
      if (d.state === "ready" && was.state !== "ready" && !document.querySelector("[data-upd-body]")) {
        toast(tr(`Elauncher ${d.latest} is ready`, `Elauncher ${d.latest} جاهز`), false, { label: tr("What’s new", "ما الجديد"), fn: () => EL.care.openUpdate() });
      } else if (d.manual && (d.state === "error" || d.state === "current")) toast(EL.care.updateLine(d), d.state === "error");
    },
    windowMode(d) { state.winMode = d.mode; applyDirection(); },
    fileInfo(d) {
      EL.care.fileInfo(d);
      if (state.copyFor !== d.id) return;
      state.copyFor = null;
      const a = byId(d.id);
      EL.care.copy(d.file || (a && a.path) || "");
    },
    toast(d) { toast(d.text, d.kind === "err"); },
    hotkeyStatus(d) {
      state.hotkeyStatus = d.status;
      renderStatus();
      if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
    },
    settingsChanged(s) { state.cfg.settings = Object.assign(state.cfg.settings, s || {}); applyAccent(); render(); },
    shown() {
      const s = $("#search"); s.focus(); s.select();
      state.animate = true; render();
      fxShown();
      explainAutoClose();
    },
    hidden() {
      hideCtx();
      if (state.modal) closeModal();
      state.q = ""; $("#search").value = ""; state.sel = -1; state.view = "home"; state.animate = true;
      state.picked.clear();
      fxHidden();
      render();
    },
  };

  // Once, after the update to 2.1.1: a setting that was on by default is off now.
  function explainAutoClose() {
    const u = state.cfg && state.cfg.settings.updater;
    if (!u || !u.autoCloseNotice || state.modal || !state.cfg.settings.setupDone) return;
    openModal(`<div class="modal" id="autoclose-note" style="width:min(480px,100%)">
      <header><h2>${te("A setting was turned off for you", "أوقفنا إعداداً نيابة عنك")}</h2></header>
      <div class="content">
        <p style="margin:0 0 10px">${te("Until now, “Close apps opened by installers” was on from the start. While programs were being updated, it could also close programs you had just opened yourself, without saving. That was our mistake.", "كان إعداد «إغلاق التطبيقات التي تفتحها المثبتات» يعمل من البداية. وأثناء تحديث البرامج كان يمكن أن يغلق أيضاً برامج فتحتها أنت للتو، دون حفظ عملك. كان ذلك خطأً منّا.")}</p>
        <p style="margin:0">${te("It is off now. If you turn it on again under Settings → Updates & WU, it closes only background apps that an installer started, never a program with a window, and never by force.", "الإعداد متوقف الآن. وإن شغّلته من جديد من الإعدادات ← التحديثات، فلن يغلق إلا تطبيقات الخلفية التي شغّلها مثبّت، ولن يغلق برنامجاً له نافذة، ولن يغلق شيئاً بالقوة.")}</p>
      </div>
      <footer><span class="spacer"></span><button class="btn primary" id="ac-ok" autofocus>${te("OK", "حسناً")}</button></footer>
    </div>`, (ov) => {
      ov.onmousedown = null;   // read once, so not closed by a stray click
      ov.querySelector("#ac-ok").onclick = () => { state.cfg.settings.updater.autoCloseNotice = false; mod("updater", "autoCloseNoticeSeen", {}); closeModal(); };
    });
  }

  function onHostMessage(e) {
    const m = e.data;
    if (m && handlers[m.type]) { try { handlers[m.type](m.data); } catch (err) { send("log", { msg: m.type + ": " + err }); } }
  }

  function gamesToolsHtml() {
    const cur = state.cfg.settings.gamesSort || "last";
    const chip = (k, l) => `<button class="pchip small ${cur === k ? "on" : ""}" data-gs="${k}">${l}</button>`;
    return `<span class="gsort">${chip("last", te("Last played", "آخر ما لُعب"))}${chip("most", te("Most played", "الأكثر لعباً"))}${chip("name", te("A–Z", "أبجدياً"))}</span><button class="btn small" data-act="addGames">${te("+ Add games", "+ إضافة ألعاب")}</button>`;
  }

  // ═════════════════════════════ roadmap features ═════════════════════════════
  // GPU awareness · system actions · fleet · file search · ask · capture · profiles · recents · hygiene

  // ----- state added by features -----
  Object.assign(state, {
    gpu: null, sysActions: [], radios: {}, services: null, monitors: 1,
    fileHits: [], fileSeq: 0, fileErr: "", fileTimer: null, fileFor: "",
    ask: null, askSeq: 0, stats: {}, recentsFor: null,
  });

  const PLACES = {
    left: { x: 0, y: 0, w: 0.5, h: 1, label: "Left half", ar: "النصف الأيسر" }, right: { x: 0.5, y: 0, w: 0.5, h: 1, label: "Right half", ar: "النصف الأيمن" },
    tl: { x: 0, y: 0, w: 0.5, h: 0.5, label: "Top left", ar: "أعلى اليسار" }, tr: { x: 0.5, y: 0, w: 0.5, h: 0.5, label: "Top right", ar: "أعلى اليمين" },
    bl: { x: 0, y: 0.5, w: 0.5, h: 0.5, label: "Bottom left", ar: "أسفل اليسار" }, br: { x: 0.5, y: 0.5, w: 0.5, h: 0.5, label: "Bottom right", ar: "أسفل اليمين" },
    center: { x: 0.15, y: 0.1, w: 0.7, h: 0.8, label: "Centered", ar: "في الوسط" }, full: { x: 0, y: 0, w: 1, h: 1, label: "Fill screen", ar: "ملء الشاشة" },
    max: { x: 0, y: 0, w: 1, h: 1, maximize: true, label: "Maximized", ar: "مكبّرة" },
  };
  function placeKey(p) {
    if (!p) return "";
    if (p.maximize) return "max";
    for (const [k, v] of Object.entries(PLACES)) {
      if (!v.maximize && Math.abs(v.x - p.x) < 0.01 && Math.abs(v.y - p.y) < 0.01 && Math.abs(v.w - p.w) < 0.01 && Math.abs(v.h - p.h) < 0.01) return k;
    }
    return "";
  }
  function placeOptions(p) {
    const cur = placeKey(p);
    return `<option value="">${te("don’t place", "دون تحديد مكان")}</option>` +
      Object.entries(PLACES).map(([k, v]) => `<option value="${k}" ${cur === k ? "selected" : ""}>${te(v.label, v.ar)}</option>`).join("");
  }
  function monitorOptions(p) {
    const n = Math.max(1, state.monitors || 1), cur = p ? p.monitor || 0 : 0;
    let o = "";
    for (let i = 0; i < n; i++) o += `<option value="${i}" ${cur === i ? "selected" : ""}>${i === 0 ? te("Main screen", "الشاشة الرئيسية") : te(`Screen ${i + 1}`, `الشاشة ${i + 1}`)}</option>`;
    return o;
  }
  function placeFromRow(r) {
    const k = r.querySelector(".ipl") ? r.querySelector(".ipl").value : "";
    if (!k || !PLACES[k]) return null;
    const v = PLACES[k];
    return { monitor: parseInt(r.querySelector(".ipm").value, 10) || 0, x: v.x, y: v.y, w: v.w, h: v.h, maximize: !!v.maximize };
  }

  // ----- profiles / visibility helpers -----
  function activeProfile() {
    const s = state.cfg.settings;
    return (s.profiles || []).find((p) => p.id === s.activeProfile) || null;
  }
  function visibleApps() {
    const p = activeProfile();
    const hide = new Set((p && p.hideCats) || []);
    return state.cfg.apps.filter((a) => !a.archived && !hide.has(a.cat));
  }
  function staleEntries() {
    const days = state.cfg.settings.staleDays || 90, cutoff = Date.now() - days * 86400000;
    return state.cfg.apps.filter((a) => {
      if (a.archived || a.pinned || a.kind === "group") return false;
      const last = (state.cfg.usage[a.id] || {}).last || a.added || Date.now();
      return last < cutoff;
    });
  }

  // ----- virtual entries: quick actions + file hits -----
  const SYS_GLYPH = { Session: "⏻", Sound: "♪", "Clean up": "✦", Tools: "⚙", Radios: "◉", Settings: "☰", Power: "⚡", Layouts: "⊞" };
  function sysItems() {
    const baseActs = (state.sysActions || []).map((s) => {
      let name = loc(s.name);
      const radio = s.id === "wifi" ? state.radios.WiFi : s.id === "bluetooth" ? state.radios.Bluetooth : "";
      if (radio) name += " — " + (radio === "On" ? tr("on", "يعمل") : radio === "Off" ? tr("off", "متوقف") : radio.toLowerCase());
      return { id: "sys:" + s.id, name, note: loc(s.note), hay: isAr() ? s.name + " " + loc(s.group) : "", cat: "Quick actions", group: s.group, kind: "action", virtual: "sys", confirm: s.confirm, glyph: SYS_GLYPH[s.group] || "•" };
    });
    if (PREVIEW) {
      const lays = (state.cfg.settings.layouts || []).map((l) => ({
        id: "layout:" + l.id,
        name: loc("Layout: " + l.name),
        note: loc(`Snap ${(l.items || []).length} window(s)`),
        hay: "",
        cat: "Quick actions",
        group: "Layouts",
        kind: "action",
        virtual: "sys",
        confirm: false,
        glyph: SYS_GLYPH.Layouts,
      }));
      return baseActs.concat(lays);
    }
    return baseActs;
  }
  function fileItems() {
    return (state.fileHits || []).map((h, i) => ({
      id: "file:" + i, name: h.name, note: h.dir, cat: "Files", kind: "file", virtual: "file", hit: h,
      glyph: h.isFolder ? "▤" : (h.name.split(".").pop() || "").slice(0, 3).toUpperCase() || "·",
    }));
  }
  function virtualCard(a, idx, num) {
    const cls = ["card", "virtual", a.virtual];
    if (idx === state.sel) cls.push("sel");
    const hue_ = a.virtual === "sys" ? (rgbHue(CAT_PALETTE.teal) + (Math.abs(hue(a.group || "")) % 30) - 15 + 360) % 360 : 210;
    const tip = a.virtual === "file" ? esc(a.hit.dir + "\\" + a.hit.name) : esc(a.note || a.name);
    const meta = a.virtual === "file"
      ? `<div class="nm">${esc(a.name)}</div><div class="nt">${esc(a.note)}${a.hit.modified ? " · " + esc(a.hit.modified) : ""}</div>`
      : `<div class="nm">${esc(a.name)}</div><div class="nt">${esc(a.note)}</div>`;
    return `<div class="${cls.join(" ")}" data-id="${esc(a.id)}" data-i="${idx}" style="--i:${Math.min(idx, 24)};${catStyle(a.cat)}" title="${tip}">
      <div class="ico"><span class="tile glyph" style="--h:${hue_}">${esc(a.glyph)}</span></div>
      <div class="meta">${meta}</div>
      <div class="badge">${num ? `<span class="num">${num}</span>` : ""}</div>
    </div>`;
  }

  // ----- GPU chip / warning -----
  function renderChips() {
    const g = state.gpu, el = $("#gpuChip");
    if (el) {
      if (!g || !g.available) { el.textContent = ""; el.hidden = true; }
      else {
        el.hidden = false;
        el.textContent = tr(`GPU ${g.util}% · ${(g.memUsedMb / 1024).toFixed(1)}/${(g.memTotalMb / 1024).toFixed(0)} GB`,
          `الرسومات ${g.util}% · ${(g.memUsedMb / 1024).toFixed(1)} من ${(g.memTotalMb / 1024).toFixed(0)} غ.ب`);
        el.classList.toggle("busy", !!g.busy);
        el.title = (g.name || tr("GPU", "معالج الرسومات")) + (g.tempC ? ` · ${g.tempC}°C` : "") + (g.hogs && g.hogs.length ? tr("\nBusy: ", "\nيستخدمه: ") + g.hogs.join(", ") : tr("\nNothing heavy is using it", "\nلا يستخدمه برنامج ثقيل"));
      }
    }
    const svcChip = EL.views.services && EL.views.services.renderChip;
    if (svcChip) svcChip();
    const wuChip = EL.views.wushield && EL.views.wushield.renderChip;
    if (wuChip) wuChip();
    const appChip = $("#appUpdChip");
    if (appChip) {
      const u = state.update;
      if (u && u.available && u.latest) {
        appChip.hidden = false;
        appChip.textContent = u.state === "ready" ? tr("Restart to update", "إعادة التشغيل للتحديث")
          : u.state === "downloading" ? tr(`Update ${Math.max(0, u.percent)}%`, `تحديث ${Math.max(0, u.percent)}%`) : tr(`Update ${u.latest}`, `تحديث ${u.latest}`);
        appChip.title = EL.care.updateLine(u);
      } else {
        appChip.hidden = true;
        appChip.textContent = "";
      }
    }
    const pkgChip = $("#pkgUpdChip");
    if (pkgChip) {
      const n = EL.views.updates ? EL.views.updates.pendingCount() : 0;
      if (n > 0) {
        pkgChip.hidden = false;
        pkgChip.textContent = tr(`${n} app update${n === 1 ? "" : "s"}`, `تحديثات التطبيقات: ${n}`);
        pkgChip.title = tr("Updates for your programs. Click to review them.", "تحديثات لبرامجك. انقر لمراجعتها.");
      } else {
        pkgChip.hidden = true;
        pkgChip.textContent = "";
      }
    }
  }

  function gpuWarn(d) {
    const who = d.hogs && d.hogs.length ? d.hogs.join(", ") : tr("something heavy", "برنامج ثقيل");
    const used = (d.memUsedMb / 1024).toFixed(1), total = (d.memTotalMb / 1024).toFixed(0);
    openModal(`<div class="modal" style="width:min(480px,100%)">
      <header><h2>${te("The GPU is busy", "معالج الرسومات مشغول")}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <p style="margin:0 0 10px">${isAr()
          ? `يستخدم <b>${esc(who)}</b> بطاقة الرسومات (الحمل ${d.util}%، والذاكرة ${used} من ${total} غ.ب).`
          : `<b>${esc(who)}</b> is using your graphics card (${d.util}% load, ${used} of ${total} GB).`}</p>
        <p style="margin:0;color:var(--muted)">${isAr()
          ? `يحتاج ${esc(d.name)} إلى معالج الرسومات أيضاً، لذا سيعمل <b>أبطأ بكثير</b> — فالصورة التي تستغرق عادةً نحو 15 ثانية قد تستغرق دقائق أثناء تشغيل لعبة.`
          : `${esc(d.name)} needs the GPU too, so it will run <b>much</b> slower — an image that normally takes ~15 s can take minutes while a game is open.`}</p>
      </div>
      <footer><button class="btn" data-close autofocus>${te("Not now", "ليس الآن")}</button><button class="btn primary" id="gw-go">${te("Start anyway", "تشغيل رغم ذلك")}</button></footer>
    </div>`, (ov) => { ov.querySelector("#gw-go").onclick = () => { closeModal(); send("launch", { id: d.id, admin: false, force: true }); }; });
  }

  // ----- system actions -----
  function runSys(id) {
    const raw = id.startsWith("sys:") ? id.slice(4) : id;
    const a = (state.sysActions || []).find((x) => x.id === raw);
    if (!a) return;
    const go = () => { if (PREVIEW) toast("Preview — would run: " + a.name); else send("sysAction", { id: raw }); };
    if (a.confirm) confirmModal(loc(a.name) + tr("?", "؟"), loc(a.note) || tr("This changes your system.", "هذا يغيّر إعدادات جهازك."), tr("Do it", "تنفيذ"), go); else go();
  }

  // ----- file search (Everything) -----
  function scheduleFileSearch() {
    clearTimeout(state.fileTimer);
    const q = state.q.trim();
    const mode = q.startsWith("/") ? "files" : "mixed";
    const term = mode === "files" ? q.slice(1).trim() : q;
    const prefix = q.startsWith("?") || q.startsWith("+");
    if (prefix || term.length < (mode === "files" ? 2 : 3) || !state.cfg.settings.fileSearch) {
      if (state.fileHits.length) { state.fileHits = []; state.fileFor = ""; }
      return;
    }
    if (PREVIEW) {
      state.fileHits = [
        { name: "Project-Plan.pdf", dir: "C:\\Users\\Alice\\Documents\\Work", size: 1204000, modified: "10/11/2026 20:40", isFolder: false },
        { name: "elauncher", dir: "C:\\Projects", size: 0, modified: "10/11/2026 21:30", isFolder: true },
      ]; state.fileFor = term; return;
    }
    state.fileTimer = setTimeout(() => { state.fileSeq++; state.fileFor = term; send("fileSearch", { q: term, seq: state.fileSeq }); }, 180);
  }

  function openFileHit(id, reveal) {
    const h = (state.fileHits || [])[parseInt(id.slice(5), 10)];
    if (!h) return;
    const path = h.dir.replace(/\\$/, "") + "\\" + h.name;
    if (PREVIEW) return toast("Preview — would " + (reveal ? "reveal " : "open ") + path);
    send("openFile", { path, reveal: !!reveal });
  }

  function showFileCtx(x, y, id) {
    const h = (state.fileHits || [])[parseInt(id.slice(5), 10)];
    if (!h) return;
    const path = h.dir.replace(/\\$/, "") + "\\" + h.name;
    const ctx = $("#ctx");
    ctx.innerHTML = `<div class="ci" data-c="open">${te("Open", "فتح")}<kbd>Enter</kbd></div><div class="ci" data-c="reveal">${te("Show in folder", "إظهار في المجلد")}<kbd>Ctrl+Enter</kbd></div><div class="csep"></div><div class="ci" data-c="copy">${te("Copy path", "نسخ المسار")}</div>`;
    ctx.hidden = false;
    const r = ctx.getBoundingClientRect();
    ctx.style.left = Math.max(6, Math.min(x, innerWidth - r.width - 6)) + "px";
    ctx.style.top = Math.max(6, Math.min(y, innerHeight - r.height - 6)) + "px";
    ctx.onclick = (ev) => {
      const c = ev.target.closest(".ci"); if (!c) return; hideCtx();
      if (c.dataset.c === "open") openFileHit(id, false);
      else if (c.dataset.c === "reveal") openFileHit(id, true);
      else { try { navigator.clipboard.writeText(path); toast(tr("Path copied", "تم نسخ المسار")); } catch (_) { toast(tr("Couldn't copy", "تعذّر النسخ"), true); } }
    };
  }

  // ----- inline Ask AI -----
  function deepAskProvider() {
    const ai = state.cfg.settings.ai || {};
    const list = state.askProviders || [];
    if (ai.deepAsk) {
      const found = list.find((p) => p.id === ai.deepAsk);
      if (found) return found;
    }
    return list.find((p) => p.kind === "pack") || list.find((p) => p.id !== "ollama") || list[0] || { id: "ollama", name: "Local (Ollama)", kind: "ollama", canTerminal: false };
  }
  function askProviderInfo(id) {
    return (state.askProviders || []).find((p) => p.id === id) || { id, name: id, kind: "ollama", canTerminal: false };
  }
  function askBackendFor(q) {
    if (q.startsWith("??")) return deepAskProvider().id;
    const def = state.cfg.settings.askBackend || (state.cfg.settings.ai && state.cfg.settings.ai.defaultAsk) || "ollama";
    return def === "local" ? "ollama" : def;
  }
  function askText(q) { return q.replace(/^\?+/, "").trim(); }

  function askHtml() {
    const q = state.q.trim(), t = askText(q), backend = askBackendFor(q), a = state.ask;
    const prov = Object.assign({}, askProviderInfo(backend)), deep = Object.assign({}, deepAskProvider());
    prov.name = loc(prov.name); deep.name = loc(deep.name);
    const showing = a && a.q === t && a.backend === backend;
    let body;
    if (!t) body = `<p class="muted">${isAr() ? "اكتب سؤالك بعد <kbd>?</kbd> ثم اضغط <kbd>Enter</kbd>." : "Type your question after the <kbd>?</kbd> — <kbd>Enter</kbd> asks."}</p>`;
    else if (!showing) body = `<p>${esc(t)}</p><p class="muted">${isAr() ? `اضغط <kbd>Enter</kbd> لسؤال ${esc(prov.name)}.` : `Press <kbd>Enter</kbd> to ask ${esc(prov.name)}.`}</p>`;
    else if (a.error) body = `<p>${esc(t)}</p><p class="err">${esc(loc(a.error))}</p>`;
    else body = `<p class="q">${esc(t)}</p><div class="answer ${a.done ? "" : "streaming"}">${a.text ? esc(a.text) : `<span class="muted">${te("thinking…", "يفكّر…")}</span>`}</div>`;
    const acts = showing && a.text
      ? `<div class="askacts"><button class="btn small" data-ask="copy">${te("Copy", "نسخ")}</button><button class="btn small" data-ask="save">${te("Save note", "حفظ كملاحظة")}</button>${prov.canTerminal ? `<button class="btn small" data-ask="term">${te("Continue in a terminal", "المتابعة في الطرفية")}</button>` : ""}${a.done ? "" : `<button class="btn small" data-ask="stop">${te("Stop", "إيقاف")}</button>`}</div>` : "";
    return `<div class="ask"><div class="askicon">?</div><div style="min-width:0;flex:1">
      <div class="askhead"><b>${te(`Ask ${prov.name}`, `اسأل ${prov.name}`)}</b>
        <span class="chip2 ${backend === "ollama" ? "ok" : "warn"}">${esc(prov.name)}</span>
        ${deep.id !== backend ? `<small class="muted">${te(`?? for ${deep.name}`, `?? لسؤال ${deep.name}`)}</small>` : ""}</div>
      ${body}${acts}</div></div>`;
  }

  function fxAsk(qt) {
    const t = askText(qt);
    if (!t) return;
    const backend = askBackendFor(qt);
    state.ask = { seq: ++state.askSeq, q: t, backend, text: "", done: false, error: "" };
    if (PREVIEW) {
      state.ask.text = "This is where the answer streams in. (Preview mode.)"; state.ask.done = true;
      state.animate = false; return renderMain();
    }
    send("ask", { q: t, backend, seq: state.ask.seq });
    state.animate = false; renderMain();
  }

  function fxCapture(qt) {
    const t = qt.replace(/^\+\s*/, "").trim();
    if (!t) return openCapture();
    if (PREVIEW) { toast("Preview — would save: " + t); return; }
    send("saveNote", { title: "", body: t, source: "elauncher quick capture" });
    state.q = ""; $("#search").value = ""; render();
  }

  function openFeedback(prefill) {
    prefill = prefill || {};
    const kinds = [
      { id: "bug", label: "bug", en: "Bug / Broken", ar: "عطل / خلل", prefix: "[Bug] " },
      { id: "feature", label: "enhancement", en: "Feature idea", ar: "فكرة ميزة", prefix: "[Feature] " },
      { id: "general", label: "feedback", en: "Feedback / UX", ar: "ملاحظة / تجربة", prefix: "[Feedback] " },
    ];
    let curKind = prefill.kind || "bug";
    const s = (state.cfg && state.cfg.settings) || {};
    const sysLine = `Elauncher v${state.version || "2.2.0"} · ${state.systemInfo || "Windows x64"} · lang: ${s.language || "en"}`;

    openModal(`<div class="modal" id="fb-modal" style="width:min(580px,100%)">
      <header>
        <h2>${esc(tr("Send Feedback to Elauncher", "إرسال ملاحظات إلى Elauncher"))}</h2>
        <button type="button" class="x" data-close>×</button>
      </header>
      <div class="content">
        <div class="fb-kinds" role="group" aria-label="${esc(tr("Feedback type", "نوع الملاحظة"))}">
          ${kinds.map((k) => `<button type="button" class="btn small ${k.id === curKind ? "primary" : ""}" data-fb-kind="${k.id}">${esc(tr(k.en, k.ar))}</button>`).join("")}
        </div>
        <label class="f">
          <span>${esc(tr("Summary", "الملخص"))}</span>
          <input id="fb-title" class="in" type="text" maxlength="140" placeholder="${esc(tr("e.g. Scanner missed my portable apps folder", "مثال: لم يتعرف الماسح على مجلد برامجي المحمولة"))}" value="${esc(prefill.title || "")}">
        </label>
        <label class="f">
          <span>${esc(tr("Details (optional)", "التفاصيل (اختياري)"))}</span>
          <textarea id="fb-body" class="in" rows="5" placeholder="${esc(tr("What happened, steps to reproduce, or what you'd like to see improved…", "ماذا حدث أو ما التحسين الذي تقترحه…"))}" style="resize:vertical">${esc(prefill.body || "")}</textarea>
        </label>
        <label class="chk">
          <input type="checkbox" id="fb-sys" checked>
          <span>${esc(tr("Include safe system info (no file paths, usernames, or app lists)", "إرفاق معلومات النظام الآمنة فقط (بدون مسارات أو أسماء أو قائمة تطبيقات)"))}</span>
        </label>
        <div class="fb-diag" id="fb-diag-line">${esc(sysLine)}</div>
      </div>
      <footer>
        <button type="button" class="btn small" id="fb-star">${esc(tr("★ Star on GitHub", "★ نجمة على GitHub"))}</button>
        <button type="button" class="btn small" id="fb-issues">${esc(tr("Open issues", "تصفح البلاغات"))}</button>
        <span class="spacer"></span>
        <button type="button" class="btn" id="fb-copy">${esc(tr("Copy Markdown", "نسخ Markdown"))}</button>
        <button type="button" class="btn primary" id="fb-submit">${esc(tr("Submit on GitHub →", "إرسال عبر GitHub ←"))}</button>
      </footer>
    </div>`, (ov) => {
      const titleEl = ov.querySelector("#fb-title");
      const bodyEl = ov.querySelector("#fb-body");
      const sysEl = ov.querySelector("#fb-sys");
      const diagEl = ov.querySelector("#fb-diag-line");

      ov.querySelectorAll("[data-fb-kind]").forEach((b) => {
        b.onclick = () => {
          curKind = b.dataset.fbKind;
          ov.querySelectorAll("[data-fb-kind]").forEach((x) => x.classList.toggle("primary", x === b));
        };
      });
      sysEl.onchange = () => { diagEl.style.opacity = sysEl.checked ? "1" : ".45"; };

      const buildPayload = () => {
        const meta = kinds.find((k) => k.id === curKind) || kinds[0];
        const rawTitle = (titleEl.value || "").trim();
        const details = (bodyEl.value || "").trim();
        const fullTitle = meta.prefix + rawTitle;
        const sections = [
          "### Summary\n" + rawTitle,
          details ? "### Details\n" + details : "",
          sysEl.checked ? "### Environment\n- " + sysLine : "",
        ].filter(Boolean);
        return { label: meta.label, rawTitle, fullTitle, markdown: sections.join("\n\n") };
      };

      ov.querySelector("#fb-star").onclick = () => starRepo();
      ov.querySelector("#fb-issues").onclick = () => openRepoUrl(GITHUB_ISSUES_URL);
      ov.querySelector("#fb-copy").onclick = () => {
        const p = buildPayload();
        if (!p.rawTitle) { titleEl.focus(); return toast(tr("Enter a brief summary first.", "أدخل ملخصاً قصيراً أولاً."), true); }
        const text = `# ${p.fullTitle}\n\n${p.markdown}`;
        try { navigator.clipboard.writeText(text); toast(tr("Copied feedback Markdown to clipboard", "تم نسخ نص الملاحظة إلى الحافظة")); }
        catch (_) { toast(tr("Couldn't copy to clipboard", "تعذر النسخ إلى الحافظة"), true); }
      };
      ov.querySelector("#fb-submit").onclick = () => {
        const p = buildPayload();
        if (!p.rawTitle) { titleEl.focus(); return toast(tr("Enter a brief summary first.", "أدخل ملخصاً قصيراً أولاً."), true); }
        const buildUrl = (b) => `${GITHUB_NEW_ISSUE_URL}?labels=${encodeURIComponent(p.label)}&title=${encodeURIComponent(p.fullTitle)}&body=${encodeURIComponent(b)}`;
        let url = buildUrl(p.markdown);
        let clipped = false;
        if (url.length > 7200) {
          clipped = true;
          try { navigator.clipboard.writeText(p.markdown); } catch (_) { }
          url = buildUrl(p.markdown.slice(0, 3200) + "\n\n...(truncated; full details copied to clipboard)");
        }
        openRepoUrl(url);
        closeModal();
        toast(clipped
          ? tr("Opened GitHub — full details copied to clipboard if needed.", "تم فتح GitHub — ونسخ النص الكامل للحافظة.")
          : tr("Opened GitHub with your feedback pre-filled — click Create to send!", "تم فتح GitHub مع تعبئة الملاحظة — اضغط Create للإرسال!"));
      };
      setTimeout(() => titleEl.focus(), 40);
    });
  }

  function openCapture(prefill) {
    openModal(`<div class="modal" style="width:min(560px,100%)">
      <header><h2>${te("Quick capture", "التقاط ملاحظة سريعة")}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <textarea id="cap-text" class="in" rows="7" placeholder="${te("Write a quick note…", "اكتب ملاحظة سريعة…")}" autofocus style="resize:vertical">${esc(prefill || "")}</textarea>
        <p class="hint" style="margin:8px 0 0">${esc(state.cfg.settings.captureFolder || state.captureFolder || tr("Notes", "الملاحظات"))} · <kbd>Enter</kbd> ${te("saves", "للحفظ")} · <kbd>Shift+Enter</kbd> ${te("new line", "لسطر جديد")}</p>
      </div>
      <footer><button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn primary" id="cap-save">${te("Save note", "حفظ الملاحظة")}</button></footer>
    </div>`, (ov) => {
      const ta = ov.querySelector("#cap-text");
      const save = () => {
        const t = ta.value.trim(); if (!t) return;
        if (PREVIEW) { toast("Preview — would save the note"); return closeModal(); }
        send("saveNote", { title: "", body: t, source: "elauncher quick capture" });
        closeModal();
      };
      ov.querySelector("#cap-save").onclick = save;
      ta.addEventListener("keydown", (e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); save(); } });
      setTimeout(() => ta.focus(), 40);
    });
  }

  function seedProfiles() {
    const find = (...names) => names.map((n) => state.cfg.apps.find((a) => a.name.toLowerCase() === n.toLowerCase())).filter(Boolean).map((a) => a.id);
    return [
      { id: "study", name: "Study", pins: find("Documents", "Downloads"), hideCats: ["Games", "Game tools"], start: "", powerPlan: "", desktopIcons: "" },
      { id: "gaming", name: "Gaming", pins: [], hideCats: ["Office and notes", "Development"], start: "", powerPlan: "", desktopIcons: "" },
      { id: "work", name: "Work", pins: [], hideCats: ["Games", "Game tools"], start: "", powerPlan: "", desktopIcons: "" },
    ];
  }

  // ----- lifecycle hooks -----
  function fxShown() {
    if (!PREVIEW) {
      send("sysActions");
      if (EL.views.services) EL.views.services.poll(true);
      if (EL.views.kinlink) EL.views.kinlink.poll(state.view === "home" && !state.q);
    }
  }
  function fxHidden() {
    if (EL.views.services) EL.views.services.poll(false);
    if (EL.views.kinlink) EL.views.kinlink.poll(false);
    state.ask = null; clearTimeout(state.fileTimer); state.fileHits = [];
  }
  function fxPreview() {
    state.gpu = { available: true, name: "NVIDIA GeForce RTX 4070", util: 71, memUsedMb: 9400, memTotalMb: 12282, tempC: 64, hogs: ["GameDemo"], busy: true };
    state.monitors = 2;
    state.stats = { "1903340": { minutes: 1260, last: Math.floor(Date.now() / 1000) - 7200 }, "883710": { minutes: 310, last: Math.floor(Date.now() / 1000) - 86400 * 5 },
                    "12210": { minutes: 5400, last: Math.floor(Date.now() / 1000) - 86400 * 40 }, "243470": { minutes: 90, last: Math.floor(Date.now() / 1000) - 86400 * 200 } };
    state.sysActions = [
      { id: "lock", name: "Lock PC", note: "Win+L", group: "Session", confirm: false },
      { id: "sleep", name: "Sleep", note: "put the PC to sleep", group: "Session", confirm: true },
      { id: "mute", name: "Mute / unmute", note: "system volume", group: "Sound", confirm: false },
      { id: "vol-up", name: "Volume up", note: "+2 steps", group: "Sound", confirm: false },
      { id: "recycle", name: "Empty Recycle Bin", note: "permanently deletes what's in it", group: "Clean up", confirm: true },
      { id: "restart-explorer", name: "Restart Explorer", note: "fixes a frozen taskbar", group: "Clean up", confirm: true },
      { id: "wifi", name: "Toggle Wi-Fi", note: "cuts your connection", group: "Radios", confirm: true },
      { id: "bluetooth", name: "Toggle Bluetooth", note: "", group: "Radios", confirm: false },
      { id: "settings-display", name: "Display settings", note: "opens Windows Settings", group: "Settings", confirm: false },
      { id: "settings-update", name: "Windows Update", note: "opens Windows Settings", group: "Settings", confirm: false },
      { id: "power:aaa", name: "Power plan: Balanced", note: "active now", group: "Power", confirm: false },
      { id: "power:bbb", name: "Power plan: High performance", note: "switch to this plan", group: "Power", confirm: false },
    ];
    state.radios = { WiFi: "On", Bluetooth: "On" };
    state.services = {
      at: "21:50:12",
      board: { title: "On your board", sourceName: "notes.md", lines: ["Review weekly build", "Update GPU drivers"] },
      items: [
        { id: "ollama", name: "Local LLM", group: "AI", state: "up", detail: "listening on :11434", actions: ["restart", "stop"] },
        { id: "media", name: "Media Server", group: "Network", state: "up", detail: "reachable on the LAN · 4 ms", actions: [] },
      ],
      packs: [],
    };
    const s = state.cfg.settings;
    if (!(s.profiles || []).length) s.profiles = seedProfiles();
    s.activeProfile = "study";
  }

  function fxHandlers() {
    Object.assign(handlers, {
      gpu(d) { state.gpu = d; renderChips(); },
      gpuWarn(d) { gpuWarn(d); },
      sysActions(d) { state.sysActions = d.actions || []; state.radios = d.radios || {}; if (state.view === "actions" || state.q) render(); },
      modules(list) { state.modules = list || []; },
      brandChanged(d) {
        if (d.brandName) state.brandName = d.brandName;
        state.brandWordmark = d.brandWordmark || "";
        state.editionActive = !!d.editionActive;
        state.hasPacks = !!d.hasPacks;
        if (d.askProviders) state.askProviders = d.askProviders;
        if (d.captureFolder) state.captureFolder = d.captureFolder;
        if (d.modules) state.modules = d.modules;
        render();
      },
      editionKeyResult(d) {
        if (d.brandName) state.brandName = d.brandName;
        state.brandWordmark = d.brandWordmark || "";
        state.editionActive = !!d.editionActive;
        if (EL.views.settings && EL.views.settings.onMessage) EL.views.settings.onMessage("editionKeyResult", d);
        render();
      },
      currencyRates(d) {
        if (d && d.ratesUsd) state.currency = d;
        if (state.spot) renderMain();
      },
      askCloseAction() {
        const asks = state.cfg.settings.closeAction === "ask";   // then a remembered answer would silently end the asking
        openModal(`<div class="modal" id="close-ask" style="width:min(480px,100%)">
          <header><h2>${te("Close Elauncher", "إغلاق Elauncher")}</h2><button type="button" class="x" data-close>×</button></header>
          <div class="content">
            <div class="choices">
              <button type="button" class="choice" data-cl="tray" autofocus><b>${te("Hide in the tray", "الإخفاء في شريط النظام")}</b><small>${te("Keeps running. The hotkey opens it at once.", "يبقى يعمل، ويفتحه الاختصار فوراً.")}</small></button>
              <button type="button" class="choice" data-cl="minimize"><b>${te("Minimize to the taskbar", "التصغير إلى شريط المهام")}</b></button>
              <button type="button" class="choice" data-cl="quit"><b>${te("Quit", "الإنهاء")}</b><small>${te("Ends it completely.", "ينهيه بالكامل.")}</small></button>
            </div>
            <label class="chk" style="margin-top:14px"><input type="checkbox" id="cl-rem" ${asks ? "" : "checked"}> ${te("Do this whenever I close the window", "افعل هذا كلما أغلقت النافذة")}</label>
          </div>
        </div>`, (ov) => {
          ov.querySelectorAll("[data-cl]").forEach((b) => {
            b.onclick = () => {
              const act = b.dataset.cl;
              if (ov.querySelector("#cl-rem").checked) { state.cfg.settings.closeAction = act; commit(); }
              closeModal();
              if (act === "quit") return quit();
              flush();
              send(act === "tray" ? "hide" : "minimize");
            };
          });
        });
      },
      askQuit() {
        openModal(`<div class="modal" id="quit-ask" style="width:min(500px,100%)">
          <header><h2>${te("Programs are being updated", "يجري تحديث البرامج")}</h2><button type="button" class="x" data-close>×</button></header>
          <div class="content"><p style="margin:0">${te("If Elauncher quits now, the program that is being installed at this moment may be left half finished.", "إن أُنهي Elauncher الآن فقد يبقى البرنامج الذي يُثبَّت في هذه اللحظة غير مكتمل.")}</p></div>
          <footer><button type="button" class="btn danger" id="qa-now">${te("Quit now", "الإنهاء الآن")}</button><span class="spacer"></span><button type="button" class="btn" data-close>${te("Keep working", "متابعة العمل")}</button><button type="button" class="btn primary" id="qa-then" autofocus>${te("Quit when it is done", "الإنهاء عند الاكتمال")}</button></footer>
        </div>`, (ov) => {
          ov.querySelector("#qa-now").onclick = () => { closeModal(); quit(true); };
          ov.querySelector("#qa-then").onclick = () => { closeModal(); send("quitWhenUpdated", { on: true }); toast(tr("Elauncher quits when the updates are done.", "سينتهي Elauncher عند اكتمال التحديثات.")); };
        });
      },
      packConsent(info) { if (EL.views.services) EL.views.services.openConsent(info); },
      "mod:services"(d) { if (EL.views.services) EL.views.services.onMessage(d); },
      "mod:scanner"(d) {
        const r = d && d.data ? d.data : d;
        if (r && r.event === "foundAgain") return EL.care.foundAgain(r);
        if (EL.views.scanner) EL.views.scanner.onMessage(d);
        if (EL.views.uninstall) EL.views.uninstall.onMessage(d);
        if (EL.views.wizard) EL.views.wizard.onScannerExtraMessage(d);
      },
      "mod:onboard"(d) {
        if (EL.views.wizard) EL.views.wizard.onOnboardMessage(d);
        if (EL.views.settings) EL.views.settings.onMessage("mod:onboard", d);
      },
      layoutHotkeyStatuses(d) {
        state.layoutHotkeyStatuses = (d && d.statuses) || {};
        if (state.view === "settings" && !state.q) render();
      },
      logsSummary(d) { if (EL.views.settings) EL.views.settings.onMessage("logsSummary", d); },
      selftestResult(d) { if (EL.views.settings) EL.views.settings.onMessage("selftestResult", d); },
      capturedLayout(d) { if (EL.views.settings) EL.views.settings.onMessage("capturedLayout", d); },
      "mod:updater"(d) { if (EL.views.updates) EL.views.updates.onMessage(d); },
      "mod:wushield"(d) { if (EL.views.wushield) EL.views.wushield.onMessage(d); },
      "mod:ai"(d) {
        if (EL.views.ai) EL.views.ai.onMessage(d);
        if (EL.views.organize) EL.views.organize.onMessage(d);
      },
      "mod:kinlink"(d) { if (EL.views.kinlink) EL.views.kinlink.onMessage(d); },
      openView(d) {
        if (d && d.view) {
          if (d.view === "settings") { openSettings(d.tab); return; }
          setView(d.view);
          if (d.view === "updates" && d.scan && EL.views.updates) EL.views.updates.scan();
        }
      },
      openWuShield() { if (EL.views.wushield) EL.views.wushield.openModal(); },
      openCleanUninstall(d) {
        if (EL.views.uninstall && EL.views.uninstall.open) EL.views.uninstall.open(d || {});
        else toast(tr("Clean Uninstall is unavailable.", "أداة الإزالة الشاملة غير متاحة."), true);
      },
      folderPicked(d) {
        if (!d) return;
        if (d.target === "scannerRoot" && EL.views.scanner) EL.views.scanner.onFolderPicked(d.path);
        if (d.target === "onboardRoot" && EL.views.wizard) EL.views.wizard.onFolderPicked(d.path);
      },
      fileResults(d) {
        if (d.seq !== state.fileSeq) return;
        state.fileHits = d.hits || []; state.fileErr = d.error || "";
        state.animate = false; renderMain();
      },
      askStart() { },
      askChunk(d) {
        if (!state.ask || d.seq !== state.ask.seq) return;
        state.ask.text += d.text; patchAnswer();
      },
      askDone(d) {
        if (!state.ask || d.seq !== state.ask.seq) return;
        state.ask.done = true;
        if (d.error) state.ask.error = d.error;
        if (d.text && !state.ask.text) state.ask.text = d.text;
        if (d.cancelled) state.ask.text = state.ask.text || tr("(stopped)", "(أُوقف)");
        state.animate = false; renderMain();
      },
      recents(d) { showRecents(d); },
      noteSaved(d) { toast(tr("Saved note: ", "تم حفظ الملاحظة: ") + d.name); },
      openCapture() { if (state.modal) closeModal(); openCapture(); },
      openFeedback(d) { if (state.modal) closeModal(); openFeedback(d); },
      captureHotkeyStatus(d) {
        state.captureStatus = d.status;
        if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
      },
      imported(d) {
        const imp = d.config || {};
        openModal(`<div class="modal" style="width:min(480px,100%)">
          <header><h2>${te(`Import “${d.name || "catalog"}”`, `استيراد «${d.name || "الفهرس"}»`)}</h2><button class="x" data-close>×</button></header>
          <div class="content"><p style="margin:0">${isAr()
            ? `يحتوي على <b>${cnt((imp.apps || []).length, "entry", true)}</b>. <b>الدمج</b> يضيف ما ليس لديك، و<b>الاستبدال</b> يُحلّه محل فهرسك ومظهرك (مع الاحتفاظ بنسخة احتياطية). لا تتغير في الحالتين وجهة التحديثات ولا الحزم المعتمدة ولا مزودو الذكاء ومفاتيحهم ولا مسارات البرامج. تستطيع العناصر تشغيل برامج، فلا تستورد إلا من شخص تثق به.`
            : `It has <b>${(imp.apps || []).length}</b> entries. <b>Merge</b> adds the ones you don't have. <b>Replace</b> swaps your catalog and look for it (a backup is kept). Either way, your update address, approved packs, AI providers and keys, and program paths stay as they are. Entries can start programs, so only import from people you trust.`}</p></div>
          <footer><button class="btn" data-close>${te("Cancel", "إلغاء")}</button><button class="btn" id="im-merge">${te("Merge", "دمج")}</button><button class="btn danger" id="im-repl">${te("Replace", "استبدال")}</button></footer>
        </div>`, (ov) => {
          ov.querySelector("#im-merge").onclick = () => { const n = mergeCatalog(imp); commit(); closeModal(); state.animate = true; render(); toast(tr(`Merged ${n} new entries`, `تم دمج ${cnt(n, "entry", true)}`)); };
          ov.querySelector("#im-repl").onclick = () => {
            state.cfg = normalizeCfg(imp); commit(); closeModal(); applyAccent(); state.animate = true; render(); toast(tr("Catalog replaced", "تم استبدال الفهرس"));
          };
        });
      },
    });
  }

  function patchAnswer() {
    const el = document.querySelector("#main .answer");
    if (!el) { state.animate = false; return renderMain(); }
    el.textContent = state.ask.text;
    el.classList.add("streaming");
    el.scrollIntoView({ block: "nearest" });
  }

  fxHandlers();

  // ───────────────────────────── clock + boot ─────────────────────────────
  function tick() {
    const d = new Date();
    $("#clock").textContent = String(d.getHours()).padStart(2, "0") + ":" + String(d.getMinutes()).padStart(2, "0");
  }

  window.EL = window.EL || { views: {}, settings: {} };
  if (!window.EL.views) window.EL.views = {};
  if (!window.EL.settings) window.EL.settings = {};
  Object.assign(window.EL, {
    PREVIEW, state, send, mod, $, esc, toast, openModal, closeModal, confirmModal, render,
    applyAccent, fmtHotkey, commit, normalizeCfg, openImport, undoImport, activateProfile, resetCatalog, openSettings,
    openFeedback, openRepoUrl, starRepo, GITHUB_REPO_URL, GITHUB_ISSUES_URL, GITHUB_RELEASES_URL,
    byId, tr, launch, flush, appName, isMissing, isOffline, renderStatus, showMenu, askText, openEditor, uninstallEntry,
    catOrder, catStyle, defaultRail, ensureRail, RAIL_OPTIONAL_TABS, moveCategory, renameCategory, openRenameCategory,
    toggleRailCategory, resetRail,
  });

  function boot() {
    bind();
    tick(); setInterval(tick, 15000);
    if (host) {
      host.addEventListener("message", onHostMessage);
      send("ready");
      return;
    }
    const apps = PREVIEW_APPS.map((x) => entry_(Object.assign({ id: slug(x.name), autoCat: x.cat, path: "C:\\Program Files\\" + x.name + "\\" + slug(x.name) + ".exe" }, x)));
    handlers.init({
      config: { settings: defaultSettings(), apps, seedVersion: SEED_VERSION, usage: {
        obsidian: { count: 14, last: Date.now() - 3600e3 }, "visual-studio-code": { count: 9, last: Date.now() - 86400e3 },
        comfyui: { count: 3, last: Date.now() - 2 * 3600e3 } } },
      exists: { gimp: false },
      running: ["obsidian", "ollama", "comfyui"], hotkeyStatus: "ok", version: "2.2.0", configDir: "%APPDATA%\\Elauncher",
      brandName: "Elauncher", brandWordmark: "", editionActive: false, hasPacks: false,
    });
    $("#search").focus();

    handlers.updateStatus({ state: "current", current: "2.2.0", latest: "", available: false, manual: false, checkedAt: "2026-12-22 21:00", feed: "(local feed)" });
    fxPreview();
    // preview-only switches for design review:
    //   ?view=all|games|cat:X &list=1 &compact=1 &q=ob &accent=cyan &open=settings|add|edit|ctx|import|games|group|banner
    const p = new URLSearchParams(location.search);
    const s = state.cfg.settings;
    if (!(s.layouts || []).length) {
      s.layouts = [
        { id: "coding-split", name: "Coding split", items: [
          { ref: "visual-studio-code", placement: { monitor: 0, x: 0, y: 0, w: 0.5, h: 1, maximize: false } },
          { ref: "obsidian", placement: { monitor: 0, x: 0.5, y: 0, w: 0.5, h: 1, maximize: false } },
        ] },
      ];
    }
    if (p.get("lang")) s.language = p.get("lang");
    if (p.get("theme")) { s.theme = s.theme || {}; s.theme.preset = p.get("theme"); }
    if (p.get("games")) {
      const g = previewGames().slice(0, 6);
      g.forEach((x, i) => state.cfg.apps.push({ id: "g" + i, name: x.name, cat: "Games", kind: "url", path: x.launch, args: "", note: x.source, icon: "", pinned: i < 2, admin: false, gameId: x.id, port: 0, order: 0, mode: "menu", items: [], batch: "" }));
    }
    if (p.get("banner")) state.deskCount = 63;
    if (p.get("noprofile")) state.cfg.settings.activeProfile = "";
    if (p.get("list")) state.cfg.settings.view = "list";
    if (p.get("compact")) state.cfg.settings.compact = true;
    if (p.get("accent")) state.cfg.settings.accent = p.get("accent");
    if (p.get("view")) state.view = p.get("view");
    if (p.get("view") === "settings" && p.get("tab") && EL.views.settings) {
      EL.views.settings.open(p.get("tab"));
    }
    if (p.get("q")) { state.q = p.get("q"); $("#search").value = state.q; state.sel = p.get("q").startsWith("?") ? -1 : 0; }
    applyAccent(); state.animate = false; render();
    if (p.get("autokeys")) {
      openImport();
      const key = (k, o) => document.dispatchEvent(new KeyboardEvent("keydown", Object.assign({ key: k, bubbles: true, cancelable: true }, o || {})));
      const sum = () => ($("#im-sum") || {}).textContent;
      const log = [];
      setTimeout(() => {
        log.push("start            : " + sum());
        key("ArrowDown"); key("ArrowDown"); key(" ");                 // untick the 3rd row
        log.push("after Space      : " + sum());
        key("a");                                                     // untick that row's whole section
        log.push("after A (section): " + sum());
        key("a", { ctrlKey: true });                                  // toggle everything
        log.push("after Ctrl+A     : " + sum());
        key("a", { ctrlKey: true });
        log.push("after Ctrl+A #2  : " + sum());
        key("ArrowUp");
        log.push("focus row        : " + document.querySelectorAll(".improw.kfocus").length + " focused");
        key("Enter");                                                 // go
        setTimeout(() => {
          log.push("after Enter      : entries with batch = " + state.cfg.apps.filter((a) => a.batch).length + ", modal open = " + !!state.modal);
          document.body.insertAdjacentHTML("beforeend", '<pre id="out" style="position:fixed;inset:0;z-index:9999;margin:0;padding:16px;background:#000;color:#7CFC9A;font:14px/1.6 Consolas,monospace">KEYBOARD IMPORT HARNESS\n' + log.join("\n") + "</pre>");
        }, 300);
      }, 250);
    }
    if (p.get("autoimport")) {
      openImport();
      setTimeout(() => {
        const go = $("#im-go"); if (go) go.click();
        setTimeout(() => {
          const view = (a) => ({ n: a.name, k: a.kind, c: a.cat, mode: a.mode, items: (a.items || []).map((i) => i.label), path: a.path, gameId: a.gameId });
          const out = { added: state.cfg.apps.filter((a) => a.batch).map(view), lastBatch: state.cfg.settings.lastImportBatch };
          if (p.get("autoimport") === "undo") { handlers.undone({ batch: state.cfg.settings.lastImportBatch, results: [] }); out.afterUndo = state.cfg.apps.filter((a) => a.batch).length; }
          const lines = ["IMPORT HARNESS  — entries created: " + out.added.length + (out.afterUndo != null ? "   after undo: " + out.afterUndo : "")];
          out.added.forEach((a) => lines.push(a.k === "group"
            ? "GROUP  " + a.n + "  [" + a.c + "]  " + a.mode + "  items: " + a.items.join(" | ")
            : "entry  " + a.n + "  [" + a.c + "]  " + a.k + (a.gameId ? "  gameId=" + a.gameId : "") + "  -> " + a.path));
          document.body.insertAdjacentHTML("beforeend", '<pre id="out" style="position:fixed;inset:0;z-index:9999;margin:0;padding:16px;background:#000;color:#7CFC9A;font:13px/1.5 Consolas,monospace;overflow:auto;white-space:pre-wrap">' + lines.join("\n").replace(/</g, "&lt;") + "</pre>");
        }, 250);
      }, 250);
    }
    const o = p.get("open");
    setTimeout(() => {
      if (o === "settings") openSettings(p.get("tab"));
      if (o === "add") { state.startMenu = [
        { name: "Blender", path: "C:\\Program Files\\Blender Foundation\\Blender 4.2\\blender.exe", args: "" },
        { name: "Docker Desktop", path: "C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe", args: "" },
        { name: "Steam", path: "C:\\Program Files (x86)\\Steam\\steam.exe", args: "" }]; openAdd(); }
      if (o === "edit") openEditor(byId("comfyui"));
      if (o === "group") openEditor(byId("ai-stack"));
      if (o === "menu") { const g = byId("ai-stack"); if (g) { g.mode = "menu"; openGroup("ai-stack"); } }
      if (o === "import") openImport();
      if (o === "catmenu") showCatMenu(120, 200, "Creative");
      if (o === "capture") openCapture();
      if (o === "profiles") openProfiles();
      if (o === "gpuwarn") gpuWarn({ id: "comfyui", name: "ComfyUI", util: 71, memUsedMb: 9400, memTotalMb: 12282, hogs: ["GTAIV"] });
      if (o === "games") openAddGames();
      if (o === "scanner") setView("scanner");
      if (o === "wizard" && EL.views.wizard) EL.views.wizard.open();
      if (o === "ctx") { state.sel = 1; updateSelection(false); const c = document.querySelectorAll("#main .card")[1]; if (c) { const r = c.getBoundingClientRect(); showCtx(r.left + 60, r.top + 30, c.dataset.id); } }
    }, 80);
  }

  boot();
})();
