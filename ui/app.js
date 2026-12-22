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
      updater: { sources: {}, excludedIds: [], holds: {}, blocklist: ["onedrive", "python"], cadence: "weekly", preventAutoRestart: true, preventAutoLaunch: true }, packs: [],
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
    commitT = setTimeout(() => {
      state.pendingConfig = false;
      send("saveConfig", { config: state.cfg, basePins: state.ownerPins });
    }, 120);
  }

  function toast(text, err, action) {
    const box = $("#toasts");
    const el = document.createElement("div");
    el.className = "toast" + (err ? " err" : "") + (action ? " act" : "");
    el.textContent = text;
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
      ? tr(`Hidden “${cat}” from sidebar`, `تم إخفاء «${cat}» من الشريط الجانبي`)
      : tr(`Shown “${cat}” in sidebar`, `تم إظهار «${cat}» في الشريط الجانبي`));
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
    toast(tr(`Renamed “${oldCat}” to “${next}” (${count} apps)`, `تمت إعادة تسمية «${oldCat}» إلى «${next}» (${count} تطبيق)`));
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
  const isMissing = (a) => state.exists[a.id] === false;
  const isRunning = (a) => state.running.has(a.id);
  const isGame = (a) => a.cat === "Games";

  // ───────────────────────────── category colours ─────────────────────────────
  const CAT_PALETTE = {
    amber: "232,162,58", orange: "255,140,66", rose: "240,106,138", pink: "236,120,214", violet: "167,139,250",
    blue: "96,150,255", cyan: "58,199,232", teal: "46,196,182", green: "95,211,141", lime: "178,222,70", sand: "233,230,223",
  };
  const CAT_DEFAULTS = {
    "Local AI": "violet", Content: "rose", Browsers: "cyan", Dev: "cyan", Microsoft: "blue", System: "green", Network: "blue",
    Productivity: "orange", Games: "pink", "Game tools": "lime", Emulators: "pink", Folders: "sand", Workspaces: "teal", Apps: "blue",
    Accounts: "violet", Inbox: "amber", Other: "sand",
  };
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
      .replace("Backquote", "`")).join(" + ");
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
    const hay = (a.note + " " + a.cat + " " + a.path + " " + (a.items || []).map((x) => x.label).join(" ")).toLowerCase();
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
    if (recent.length >= 2) secs.push({ title: "Continue playing", items: recent, poster: true, cat: "Games", plain: true });
    secs.push({ title: "Your games", items: games.sort(cmp), poster: true, cat: "Games", tools: true });
    return secs;
  }

  function computeSections() {
    const q = state.q.trim();
    const apps = visibleApps();
    if (q.startsWith("?") || q.startsWith("+")) return [];
    if (q.startsWith("/")) {
      const f = fileItems();
      return [{ title: f.length ? "Files" : "", items: f, cat: "Files" }];
    }
    if (q) {
      const r = search(q);
      const secs = [{ title: r.length ? "Results" : "", items: r }];
      const toks = q.toLowerCase().split(/\s+/).filter(Boolean);
      const acts = sysItems().filter((x) => toks.every((t) => (x.name + " " + x.note + " " + x.group).toLowerCase().includes(t))).slice(0, 5);
      if (acts.length) secs.push({ title: "Quick actions", items: acts, cat: "Quick actions" });
      const files = fileItems().slice(0, 8);
      if (files.length) secs.push({ title: "Files", items: files, cat: "Files" });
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
      if (pinned.length) secs.push({ title: prof ? prof.name + " — pinned" : "Pinned", items: pinned });
      if (recent.length) secs.push({ title: "Recent", items: recent });
      if (!pinned.length && !recent.length) {
        for (const c of catOrder()) secs.push({ title: c, items: apps.filter((a) => a.cat === c).sort(byPinThenName) });
        secs.hint = "Nothing pinned yet — hover an app and click ★ to pin it here and in the tray menu.";
      }
      return secs;
    }
    if (v === "all") return catOrder().map((c) => ({ title: c, items: apps.filter((a) => a.cat === c).sort(byPinThenName), cat: c }));
    if (v === "games") return gamesSections();
    if (v === "running") return [{ title: "Running now", items: apps.filter(isRunning).sort(byName) }];
    if (v === "missing") return [{ title: "Can't be found", items: apps.filter(isMissing).sort(byName), missingHint: true }];
    if (v === "actions") {
      const by = {};
      sysItems().forEach((x) => { (by[x.group] = by[x.group] || []).push(x); });
      return Object.keys(by).map((g) => ({ title: g, items: by[g], cat: "Quick actions" }));
    }
    if (v === "stale") return [{ title: `Not opened in ${state.cfg.settings.staleDays || 90}+ days`, items: staleEntries().sort(byName), stale: true }];
    if (v === "archive") return [{ title: "Archive", items: state.cfg.apps.filter((a) => a.archived).sort(byName), archive: true }];
    if (v.startsWith("cat:")) {
      const c = v.slice(4);
      return [{ title: c, items: apps.filter((a) => a.cat === c).sort(byPinThenName), cat: c }];
    }
    return [];
  }

  // ───────────────────────────── render ─────────────────────────────
  function tileHtml(a) {
    if (a.kind === "group") {
      const n = (a.items || []).length;
      return `<span class="tile stack" style="--h:${tileHue(a)}" title="${n} items">${a.mode === "all" ? "▶▶" : "▦"}</span>`;
    }
    return `<span class="tile" style="--h:${tileHue(a)}">${esc((a.name.trim()[0] || "?").toUpperCase())}</span>`;
  }

  function iconHtml(a) {
    const url = state.icons[a.id];
    return `<div class="ico">${url ? `<img src="${esc(url)}" alt="" draggable="false" data-id="${esc(a.id)}">` : tileHtml(a)}</div>`;
  }

  function noteFor(a) {
    if (isMissing(a)) return "Not found — right-click → Edit to fix";
    if (a.kind === "group") {
      const n = (a.items || []).length;
      return a.note || (a.mode === "all" ? `Starts ${n} apps` : `${n} actions`);
    }
    return a.note;
  }

  function badgeHtml(a, num) {
    return `<div class="badge">
      ${isRunning(a) ? `<span class="dot" title="${a.port ? "Up on :" + a.port : "Running"}"></span>` : ""}
      <button class="pin" data-act="pin" title="${a.pinned ? "Unpin" : "Pin to Home & tray"}">${a.pinned ? "★" : "☆"}</button>
      ${num ? `<span class="num">${num}</span>` : ""}
    </div>`;
  }

  function ptimeHtml(a) {
    const st = state.stats[a.gameId];
    if (!st || !st.minutes) return "";
    const h = st.minutes / 60;
    const label = h >= 10 ? Math.round(h) + " h" : h >= 1 ? h.toFixed(1) + " h" : st.minutes + " min";
    let ago = "";
    if (st.last) {
      const d = Math.floor((Date.now() / 1000 - st.last) / 86400);
      ago = d <= 0 ? " · today" : d === 1 ? " · yesterday" : d < 60 ? ` · ${d} d ago` : "";
    }
    return `<div class="ptime">${label}${ago}</div>`;
  }

  function cardHtml(a, idx, num) {
    if (a.virtual) return virtualCard(a, idx, num);
    const cls = ["card"];
    if (a.pinned) cls.push("pinned");
    if (isMissing(a)) cls.push("missing");
    if (isRunning(a)) cls.push("running");
    if (a.kind === "group") cls.push("group");
    if (idx === state.sel) cls.push("sel");
    return `<div class="${cls.join(" ")}" draggable="true" data-id="${esc(a.id)}" data-i="${idx}" style="--i:${Math.min(idx, 24)};${catStyle(a.cat)}" title="${esc(a.kind === "group" ? a.name : a.path + (a.args ? " " + a.args : ""))}">
      ${iconHtml(a)}
      <div class="meta"><div class="nm">${esc(a.name)}</div><div class="nt">${esc(noteFor(a))}</div></div>
      ${badgeHtml(a, num)}
    </div>`;
  }

  function posterHtml(a, idx, num) {
    const cover = state.covers[a.id];
    const cls = ["poster"];
    if (isMissing(a)) cls.push("missing");
    if (isRunning(a)) cls.push("running");
    if (idx === state.sel) cls.push("sel");
    const art = cover
      ? `<img src="${esc(cover)}" alt="" draggable="false" data-cover="1" data-id="${esc(a.id)}">`
      : (state.icons[a.id]
        ? `<div class="pfallback"><img class="picon" src="${esc(state.icons[a.id])}" alt="" draggable="false" data-id="${esc(a.id)}"></div>`
        : `<div class="pfallback" style="--h:${hue(a.name)}"><span>${esc((a.name.trim()[0] || "?").toUpperCase())}</span></div>`);
    return `<div class="${cls.join(" ")}" draggable="true" data-id="${esc(a.id)}" data-i="${idx}" style="--i:${Math.min(idx, 30)};${catStyle(a.cat)}" title="${esc(a.name)}">
      <div class="art">${art}
        <div class="play">▶</div>
        ${isRunning(a) ? '<span class="dot"></span>' : ""}
        <button class="pin" data-act="pin">${a.pinned ? "★" : "☆"}</button>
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

  function applyDirection() {
    const lang = isAr() ? "ar" : "en";
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === "ar" ? "rtl" : "ltr";
    document.body.classList.toggle("rtl", lang === "ar");
    const sr = $("#search");
    if (sr) sr.placeholder = tr("Search apps — or paste a URL / path", "ابحث عن التطبيقات — أو الصق رابطاً أو مساراً");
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
    const nMiss = apps.filter(isMissing).length;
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
        h += `<button type="button" class="tab ${on("cat:" + c) ? "active" : ""}" draggable="true" data-view="cat:${esc(c)}" data-cat="${esc(c)}" style="${catStyle(c)}" title="${esc(c)}">` +
          `<span class="cdot"></span>${lbl(c)}<span class="n">${apps.filter((a) => a.cat === c).length}</span></button>`;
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
    h += `<div class="railfoot">${esc(brandFoot)}<br>v${esc(state.version || "2.0.1")}</div>`;
    $("#rail").innerHTML = h;
  }

  function bannerHtml() {
    if (state.q || state.view !== "home" || state.deskCount < 1) return "";
    return `<div class="banner" data-act="import">
      <div><b>${state.deskCount}</b> shortcut${state.deskCount === 1 ? "" : "s"} still on your desktop</div>
      <span>Tidy them into the launcher</span><button class="btn primary" data-act="import">Tidy desktop…</button></div>`;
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
      main.innerHTML = EL.views.services ? EL.views.services.render() : '<div class="empty"><h3>Services unavailable</h3></div>';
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
        main.innerHTML = '<div class="empty"><h3>Scanner unavailable</h3></div>';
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
        main.innerHTML = '<div class="empty"><h3>Updater unavailable</h3></div>';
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
        main.innerHTML = '<div class="empty"><h3>AI Hub unavailable</h3></div>';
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
        main.innerHTML = '<div class="empty"><h3>Organiser unavailable</h3></div>';
      }
      state.animate = false;
      state.sel = -1;
      return;
    }

    if (!q && state.view === "settings") {
      main.classList.add("no-anim");
      if (EL.views.settings) {
        main.innerHTML = EL.views.settings.render();
        EL.views.settings.bind(main);
      } else {
        main.innerHTML = '<div class="empty"><h3>Settings unavailable</h3></div>';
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
      html = `<div class="ask"><div class="askicon">+</div><div><b>Quick capture</b>
        <p>${t ? esc(t) : "Type a note after the +"}</p><small>Press <kbd>Enter</kbd> to save it as a markdown note.</small></div></div>`;
    } else if (state.cfg.apps.length === 0) {
      html = `${kinlinkTile}<div class="empty"><h3>Nothing here yet</h3><p>Add the programs you use and launch them from one place.</p>
        <button class="btn primary" data-act="add">Add an app</button> <button class="btn" data-act="import">Tidy desktop…</button></div>`;
    } else if (secs.every((s) => s.items.length === 0)) {
      if (spotHtml) {
        html = spotHtml;
      } else if (q) {
        html = `<div class="empty"><h3>No match for “${esc(q)}”</h3>
          <p>Press <kbd>Enter</kbd> to try opening it as a URL or path, or start with <kbd>?</kbd> to ask AI.</p>
          <button class="btn" data-act="addQuery">Add “${esc(q)}” as an app…</button></div>`;
      } else if (state.view === "stale") {
        html = `<div class="empty"><h3>Nothing is gathering dust</h3><p>Everything here was opened within ${state.cfg.settings.staleDays || 90} days.</p></div>`;
      } else if (state.view === "archive") {
        html = `<div class="empty"><h3>The archive is empty</h3><p>Right-click an entry → Archive to tuck it away without deleting it.</p></div>`;
      } else if (state.view === "actions") {
        html = `<div class="empty"><h3>Loading quick actions…</h3></div>`;
      } else if (state.view === "missing") {
        html = `<div class="empty"><h3>Everything resolves</h3><p>No broken launchers.</p></div>`;
      } else if (state.view === "running") {
        html = `<div class="empty"><h3>Nothing running</h3><p>Apps you launch show up here with a live dot.</p></div>`;
      } else if (state.view === "games") {
        html = `<div class="empty"><h3>Your game shelf is empty</h3><p>Pick the games you want one click away — straight from your Steam and Epic libraries.</p>
          <button class="btn primary" data-act="addGames">Choose games…</button></div>`;
      } else {
        html = `${kinlinkTile}<div class="empty"><h3>This category is empty</h3><button class="btn" data-act="add">Add an app</button></div>`;
      }
    } else {
      const allCatsBar = (!q && state.view === "all")
        ? `<div class="sc-actions-bar" style="margin-bottom:10px">
            <span class="muted">${esc(tr("Organise every app by category or uninstall unwanted programs", "صنّف كل التطبيقات حسب الفئة أو أزل البرامج غير المرغوب بها"))}</span>
            <div class="sc-bulk">
              <button type="button" class="btn small" id="all-go-scan">${esc(tr("Scan & uninstall PC apps…", "فحص وإزالة برامج الجهاز…"))}</button>
              <button type="button" class="btn small primary" id="all-categorise">${esc(tr("Categorise all apps…", "تصنيف كل التطبيقات…"))}</button>
            </div>
          </div>`
        : "";
      html += spotHtml + profileBarHtml() + kinlinkTile + bannerHtml() + allCatsBar;
      if (secs.hint) html += `<div class="hint">${esc(secs.hint)}</div>`;
      for (const s of secs) {
        if (!s.items.length) continue;
        html += `<section class="section" data-cat="${esc(s.cat || "")}" style="${s.cat ? catStyle(s.cat) : ""}">`;
        if (s.title) {
          html += `<div class="sechead"><b>${esc(s.title)}</b><span>${s.items.length}</span>${s.tools ? gamesToolsHtml() : ""}${s.stale ? '<button class="btn small" data-act="archiveStale">Archive all</button>' : ""}</div>`;
        }
        if (s.missingHint) html += `<div class="hint">These targets no longer exist. Right-click one → <b>Edit</b> to point it at the new location.</div>`;
        html += `<div class="grid ${s.poster ? "posters" : list ? "list" : ""}">`;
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
        try { navigator.clipboard.writeText(state.spot.copyText); toast(`Copied ${state.spot.copyText}`); }
        catch (_) { toast("Couldn't copy", true); }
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
        EL.views.organize.analyze(true);
    };
    const allScanBtn = main.querySelector("#all-go-scan");
    if (allScanBtn) allScanBtn.onclick = () => setView("scanner");
    state.animate = false;
    main.scrollTop = prevScroll;
    if (state.sel >= state.items.length) state.sel = state.items.length - 1;
    updateSelection(false);
  }

  function renderStatus() {
    const apps = state.cfg.apps;
    const run = apps.filter(isRunning).length;
    $("#statusLeft").textContent = tr(`${apps.length} entries${run ? ` · ${run} running` : ""}`, `${apps.length} عنصر${run ? ` · ${run} يعمل` : ""}`);
    $("#statusMid").textContent = state.q.trim().startsWith("?")
      ? tr("Enter to ask · Esc to clear", "Enter للسؤال · Esc للمسح")
      : state.q
      ? tr("Enter to open · Shift+Enter as admin · Esc to clear", "Enter للفتح · Shift+Enter كمسؤول · Esc للمسح")
      : tr("↑↓←→ move · Enter open · Alt+1–9 quick launch · right-click for more · drop files to add", "↑↓←→ تنقل · Enter فتح · Alt+1–9 تشغيل سريع · زر أيمن للمزيد");
    const chip = $("#hotkeyChip");
    chip.textContent = fmtHotkey(state.cfg.settings.hotkey);
    chip.classList.toggle("bad", state.hotkeyStatus === "in-use" || state.hotkeyStatus === "invalid");
    chip.title = state.hotkeyStatus === "ok" ? "Global hotkey" :
      state.hotkeyStatus === "in-use" ? "Another app already owns this hotkey — pick a different one in Settings" :
      state.hotkeyStatus === "invalid" ? "Hotkey isn't valid — set one in Settings" : "Global hotkey";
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
    toast(a.pinned ? `Pinned ${a.name}` : `Unpinned ${a.name}`);
  }

  function removeEntry(id) {
    const a = byId(id); if (!a) return;
    confirmModal("Remove from launcher?", `“${a.name}” will be removed from the list. The program itself isn't touched.`, "Remove", () => {
      state.cfg.apps = state.cfg.apps.filter((x) => x.id !== id);
      delete state.cfg.usage[id];
      commit(); render(); toast(`Removed ${a.name}`);
    });
  }

  function setView(v) {
    if (v === "settings") { openSettings(); return; }
    state.view = v; state.sel = -1; state.animate = true;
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
  }

  function confirmModal(title, text, okLabel, onOk) {
    openModal(`<div class="modal" style="width:min(430px,100%)">
      <header><h2>${esc(title)}</h2><button class="x" data-close>×</button></header>
      <div class="content"><p style="margin:0;color:var(--muted)">${esc(text)}</p></div>
      <footer><button class="btn" data-close>Cancel</button><button class="btn danger" id="cfOk" autofocus>${esc(okLabel)}</button></footer>
    </div>`, (ov) => { ov.querySelector("#cfOk").onclick = () => { closeModal(); onOk(); }; });
  }

  // ───────────────────────────── group / workspace menu ─────────────────────────────
  function openGroup(id) {
    const g = byId(id); if (!g) return;
    const items = g.items || [];
    if (!items.length) { toast("This group is empty — right-click → Edit to add actions.", true); return; }
    let cur = 0;
    openModal(`<div class="modal" style="width:min(420px,100%)">
      <header><h2>${esc(g.name)}</h2><button class="x" data-close>×</button></header>
      <div class="content gmenu" tabindex="0" id="gm">
        ${items.map((it, i) => `<div class="gi ${i === 0 ? "sel" : ""}" data-i="${i}">
            <span class="gn">${i < 9 ? i + 1 : ""}</span><span class="gl">${esc(it.label || it.path)}</span>
            <small>${esc(it.ref ? (byId(it.ref) || {}).name || "removed app" : base(it.path))}</small></div>`).join("")}
      </div>
      <footer><span class="spacer"></span><small class="muted">↑↓ · Enter · Shift+Enter as admin</small></footer>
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
        <input class="in il" placeholder="label" value="${esc(it.label)}">
        <select class="in ir"><option value="">custom path…</option>${others.map((a) => `<option value="${esc(a.id)}" ${it.ref === a.id ? "selected" : ""}>${esc(a.name)}</option>`).join("")}</select>
        <input class="in ip" placeholder="path (when custom)" value="${esc(it.path || "")}" ${it.ref ? "disabled" : ""}>
        <button class="btn small idel" title="remove">×</button>
        <div class="iplace"><span>Window</span><select class="in ipl">${placeOptions(it.place)}</select><select class="in ipm">${monitorOptions(it.place)}</select></div></div>`;

    openModal(`<div class="modal" style="width:min(620px,100%)">
      <header><h2>${isNew ? "Add an app" : "Edit " + esc(entry.name)}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <div class="row2">
          <label class="f"><span>NAME</span><input class="in" id="ed-name" value="${esc(e.name)}" autofocus></label>
          <label class="f"><span>CATEGORY</span><input class="in" id="ed-cat" list="ed-cats" value="${esc(e.cat)}">
            <datalist id="ed-cats">${cats.map((c) => `<option value="${esc(c)}">`).join("")}</datalist></label>
        </div>
        <div class="row2">
          <label class="f"><span>TYPE</span>
            <select class="in" id="ed-kind">
              <option value="app" ${e.kind === "app" ? "selected" : ""}>Program / file</option>
              <option value="folder" ${e.kind === "folder" ? "selected" : ""}>Folder</option>
              <option value="url" ${e.kind === "url" ? "selected" : ""}>Website / protocol</option>
              <option value="group" ${e.kind === "group" ? "selected" : ""}>Group / workspace</option>
            </select></label>
          <label class="f"><span>NOTE</span><input class="in" id="ed-note" value="${esc(e.note)}" placeholder="what it's for"></label>
        </div>

        <div id="ed-single">
          <label class="f"><span id="ed-pathlbl">PATH</span>
            <div class="pathrow"><input class="in" id="ed-path" value="${esc(e.path)}" placeholder="C:\\Program Files\\…\\app.exe">
            <button class="btn" id="ed-browse" type="button">Browse…</button></div></label>
          <label class="f" id="ed-argswrap"><span>ARGUMENTS (optional)</span><input class="in" id="ed-args" value="${esc(e.args)}"></label>
          <div class="row2">
            <div><label class="chk"><input type="checkbox" id="ed-admin" ${e.admin ? "checked" : ""}> Always run as administrator</label>
            <label class="chk" style="margin-top:6px"><input type="checkbox" id="ed-gpu" ${e.gpuHeavy ? "checked" : ""}> Needs the GPU (warn me if a game is using it)</label></div>
            <label class="f" style="margin:0"><span>SERVICE PORT (shows an "up" dot + Stop)</span><input class="in" id="ed-port" type="number" min="0" max="65535" value="${e.port || ""}" placeholder="e.g. 8188"></label>
          </div>
        </div>

        <div id="ed-group">
          <label class="f"><span>WHEN CLICKED</span>
            <select class="in" id="ed-mode">
              <option value="menu" ${e.mode === "menu" ? "selected" : ""}>Show a menu of actions</option>
              <option value="all" ${e.mode === "all" ? "selected" : ""}>Workspace — start everything</option>
            </select></label>
          <div class="f"><span>ITEMS</span><div id="ed-items">${items.map(itemRow).join("")}</div>
            <button class="btn small" id="ed-additem" type="button">+ Add item</button></div>
        </div>
      </div>
      <footer>
        ${isNew ? "" : '<button class="btn danger" id="ed-del">Remove</button>'}
        ${!isNew && entry && entry.kind === "app" ? '<button class="btn" id="ed-uninst">Clean Uninstall…</button>' : ""}
        <span class="spacer"></span>
        <button class="btn" data-close>Cancel</button>
        <button class="btn primary" id="ed-save">${isNew ? "Add" : "Save"}</button>
      </footer>
    </div>`, (ov) => {
      const kind = ov.querySelector("#ed-kind");
      const sync = () => {
        const k = kind.value;
        ov.querySelector("#ed-single").style.display = k === "group" ? "none" : "";
        ov.querySelector("#ed-group").style.display = k === "group" ? "" : "none";
        ov.querySelector("#ed-pathlbl").textContent = k === "url" ? "ADDRESS" : k === "folder" ? "FOLDER" : "PATH";
        const steamUrl = k === "url" && /^steam:\/\//i.test(ov.querySelector("#ed-path").value);
        ov.querySelector("#ed-argswrap").style.display = (k === "app" || steamUrl) ? "" : "none";
        ov.querySelector("#ed-argswrap").querySelector("span").textContent = steamUrl ? "STEAM LAUNCH OPTIONS (e.g. -windowed -novid)" : "ARGUMENTS (optional)";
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
        if (!name) { ov.querySelector("#ed-name").focus(); return toast("Give it a name.", true); }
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
          if (!its.length) return toast("Add at least one item.", true);
          Object.assign(data, { path: "", args: "", items: its, mode: ov.querySelector("#ed-mode").value, admin: false, port: 0 });
        } else {
          const path = ov.querySelector("#ed-path").value.trim();
          if (!path) { ov.querySelector("#ed-path").focus(); return toast("It needs a path or address.", true); }
          Object.assign(data, {
            path, args: (k === "app" || (k === "url" && /^steam:\/\//i.test(path))) ? ov.querySelector("#ed-args").value.trim() : "",
            admin: ov.querySelector("#ed-admin").checked, gpuHeavy: ov.querySelector("#ed-gpu").checked,
            port: parseInt(ov.querySelector("#ed-port").value, 10) || 0, items: [], mode: "menu",
          });
        }
        if (isNew) state.cfg.apps.push(Object.assign({ id: uniqueId(name), icon: "", pinned: false, gameId: "", order: 0, batch: "" }, data));
        else Object.assign(entry, data);
        commit(); closeModal(); state.animate = false; render();
        toast(isNew ? `Added ${name}` : `Saved ${name}`);
      };
      ov.querySelector("#ed-save").onclick = save;
      ov.addEventListener("keydown", (ev) => { if (ev.key === "Enter" && ev.target.tagName === "INPUT" && ev.target.type !== "number") save(); });
      const del = ov.querySelector("#ed-del");
      if (del) del.onclick = () => { closeModal(); removeEntry(entry.id); };
      const uninstBtn = ov.querySelector("#ed-uninst");
      if (uninstBtn) uninstBtn.onclick = () => {
        closeModal();
        if (EL.views.uninstall && EL.views.uninstall.open) {
          EL.views.uninstall.open({
            appId: entry.id,
            name: entry.name,
            exe: entry.path,
            publisher: entry.note || "",
            wingetId: entry.wingetId || "",
            aumid: entry.aumid || "",
            kind: entry.kind || "app",
          });
        } else {
          toast(tr("Clean Uninstall is unavailable.", "أداة الإزالة الشاملة غير متاحة."), true);
        }
      };
    });
  }

  // ───────────────────────────── add from installed ─────────────────────────────
  function openAdd(prefillQuery, newOnly) {
    state.pickTarget = "add";
    const cats = catOrder();
    const defCat = state.view.startsWith("cat:") ? state.view.slice(4) : "Other";
    openModal(`<div class="modal" style="width:min(680px,100%)">
      <header><h2>${newOnly ? "Newly installed programs" : "Add an app"}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <label class="f" style="margin-bottom:6px"><span>${newOnly ? "INSTALLED SINCE YOU LAST LOOKED" : "FROM INSTALLED PROGRAMS"}</span>
          <input class="in" id="ad-q" placeholder="filter your Start Menu…" value="${esc(prefillQuery || "")}" autofocus></label>
        <label class="f" style="margin:8px 0 0;max-width:300px"><span>ADD TO CATEGORY</span><input class="in" id="ad-cat" list="ad-cats" value="${esc(defCat)}"></label>
        <datalist id="ad-cats">${cats.map((c) => `<option value="${esc(c)}">`).join("")}</datalist>
        <div class="pick" id="ad-list"><div class="empty" style="padding:26px">Reading your Start Menu…</div></div>
      </div>
      <footer>
        <button class="btn primary" id="ad-scan">Scan PC for programs…</button>
        <button class="btn" id="ad-file">Browse for a program…</button>
        <button class="btn" id="ad-folder">Pin a folder…</button>
        <button class="btn" id="ad-url">Website…</button>
        <button class="btn" id="ad-group">New group / workspace…</button>
        <span class="spacer"></span>
        <button class="btn" data-close>Done</button>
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
            <span class="pp">${esc(i.path)}</span>${added ? '<span class="tag">added</span>' : ""}</div>`;
        }).join("") : '<div class="empty" style="padding:26px">No installed program matches.</div>';
        box.onclick = (ev) => {
          const row = ev.target.closest(".pickrow"); if (!row || row.classList.contains("added")) return;
          const i = rows[+row.dataset.k];
          state.cfg.apps.push({
            id: uniqueId(i.name), name: i.name, cat: ov.querySelector("#ad-cat").value.trim() || "Other",
            kind: "app", path: i.path, args: i.args || "", note: "", icon: "", pinned: false,
            admin: false, gameId: "", port: 0, order: 0, mode: "menu", items: [], batch: "",
          });
          commit(); state.animate = false; render(); draw(); toast(`Added ${i.name}`);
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
      <header><h2>Choose your games</h2><button class="x" data-close>×</button></header>
      <div class="content" style="display:flex;flex-direction:column;min-height:0;flex:1">
        <input class="in" id="gm-q" placeholder="filter installed games…" autofocus style="margin-bottom:12px">
        <div id="gm-grid" class="gpick"><div class="empty">Reading your Steam and Epic libraries…</div></div>
      </div>
      <footer><small class="muted" id="gm-count" style="margin-right:auto">Nothing selected</small>
        <button class="btn" data-close>Cancel</button><button class="btn primary" id="gm-add" disabled>Add to shelf</button></footer>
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
              <span class="gtick">✓</span>${added ? '<span class="gadded">on shelf</span>' : ""}</div>
            <div class="gname">${esc(g.name)}</div><div class="gsrc">${esc(g.source)}</div></div>`;
        }).join("") : '<div class="empty">No installed games found.</div>';
        box.onclick = (ev) => {
          const c = ev.target.closest(".gcard"); if (!c || c.classList.contains("added")) return;
          const k = c.dataset.key; picked.has(k) ? picked.delete(k) : picked.add(k);
          c.classList.toggle("on", picked.has(k));
          ov.querySelector("#gm-count").textContent = picked.size ? `${picked.size} selected` : "Nothing selected";
          ov.querySelector("#gm-add").disabled = picked.size === 0;
        };
      };
      state._drawGames = draw;
      ov.querySelector("#gm-q").oninput = draw;
      ov.querySelector("#gm-add").onclick = () => {
        let n = 0;
        for (const g of state.games) {
          if (!picked.has(g.source + ":" + g.id)) continue;
          state.cfg.apps.push({
            id: uniqueId(g.name), name: g.name, cat: "Games", kind: "url", path: g.launch, args: "",
            note: g.source === "steam" ? "Steam" : "Epic Games", icon: g.exe || "", pinned: false, admin: false,
            gameId: g.source === "steam" ? g.id : "", port: 0, order: 0, mode: "menu", items: [], batch: "",
          });
          n++;
        }
        commit(); closeModal(); state.view = "games"; state.animate = true; render();
        toast(`Added ${n} game${n === 1 ? "" : "s"} to your shelf`);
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
      return /tcno account switcher/i.test(it.name) ? "Open TcNo" : l || it.name;
    }
    let r = it.name.slice(key.length).replace(/^\s*[-–(]+\s*/, "").replace(/\)\s*$/, "").trim();
    if (!r) r = "Open";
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
    ["app", "Apps", "Goes into the launcher, shortcut moves to your tidy folder."],
    ["gametool", "Game tools & launchers", "Mod managers, launchers, trainers."],
    ["emily", "Scripts", "Grouped where they share a name, so a dozen icons become a few."],
    ["pack", "Pack items", "Matched by an active pack's category rules."],
    ["switcher", "Steam accounts", "One entry with a menu instead of five shortcuts."],
    ["web", "Websites", ""],
    ["game", "Games", "Unchecked on purpose — you choose what earns a spot. Tip: “Choose games…” on the Games shelf picks straight from Steam."],
    ["covered", "Already in the launcher", "These just get tidied away — nothing to add."],
  ];

  function openImport() {
    state.pickTarget = null;
    openModal(`<div class="modal" style="width:min(760px,100%);height:min(680px,calc(100vh - 40px))">
      <header><h2>Tidy your desktop</h2><button class="x" data-close>×</button></header>
      <div class="content" id="im-body" style="flex:1;min-height:0"><div class="empty">Looking at your desktop…</div></div>
      <footer id="im-foot">
        <small class="muted" id="im-sum" style="margin-right:auto"></small>
        <small class="muted kbhint">↑↓ move · Space tick · A section · Ctrl+A all · Enter go</small>
        ${state.cfg.settings.lastImportBatch ? '<button class="btn" id="im-undo">Undo last import</button>' : ""}
        <button class="btn" data-close>Cancel</button><button class="btn primary" id="im-go" disabled>Move &amp; add</button>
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
      mk("AnyDesk", "app", "Network", { public: true }), mk("DaVinci Resolve", "app", "Content", { public: true }), mk("Process Hacker 2", "app", "System"),
      mk("Harbor", "app", "Local AI"), mk("OpenCode", "app", "Local AI"), mk("OBS Studio", "app", "Content", { covered: "obs-studio" }),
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
    let html = `<p class="hint" style="margin-top:0">Shortcuts are <b>moved, not deleted</b> to <code>${esc(d.tidyFolder)}</code> and the launcher opens them from there, so arguments, icons and “run as admin” all survive. One click undoes the whole import.</p>`;
    for (const [cls, title, sub] of IMP_SECTIONS) {
      const us = units.map((u, i) => [u, i]).filter(([u]) => u.cls === cls);
      if (!us.length) continue;
      const allOn = us.every(([u]) => u.checked);
      html += `<section class="impsec"><div class="imphead"><label><input type="checkbox" data-sec="${cls}" ${allOn ? "checked" : ""}> <b>${esc(title)}</b> <span>${us.length}</span></label></div>`;
      if (sub) html += `<div class="impsub">${esc(sub)}</div>`;
      html += `<div class="implist">`;
      for (const [u, i] of us) {
        const pub = u.items.some((x) => x.public) ? '<span class="chip">all users</span>' : "";
        if (u.type === "group") {
          html += `<div class="improw grp"><label><input type="checkbox" data-u="${i}" ${u.checked ? "checked" : ""}>
            <span class="in-name">▦ ${esc(u.name)}</span> <span class="chip">${u.items.length} actions</span></label>
            <span class="in-sub">${esc(u.items.map((x) => labelFor(x, u.name)).join(" · "))}</span></div>`;
        } else {
          html += `<div class="improw"><label><input type="checkbox" data-u="${i}" ${u.checked ? "checked" : ""}>
            <span class="in-name">${esc(u.name)}</span> ${pub}${u.cls === "covered" ? "" : `<span class="chip dim">${esc(u.cat)}</span>`}</label>
            <span class="in-sub">${esc(u.item.target ? base(u.item.target) : u.item.url || "")}</span></div>`;
        }
      }
      html += `</div></section>`;
    }
    if (!units.length) html += `<div class="empty"><h3>Your desktop is already tidy</h3><p>No loose shortcuts found.</p></div>`;
    body.innerHTML = html;

    const refresh = () => {
      const files = units.filter((u) => u.checked).reduce((n, u) => n + u.items.length, 0);
      const adds = units.filter((u) => u.checked && u.type !== "covered").length;
      ov.querySelector("#im-sum").textContent = files ? `${files} shortcut${files === 1 ? "" : "s"} → ${adds} launcher entr${adds === 1 ? "y" : "ies"}` : "Nothing selected";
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
    const go = $("#im-go"); if (go) { go.disabled = true; go.textContent = "Moving…"; }
    if (PREVIEW) {
      handlers.tidied({ batch, results: files.map((f) => ({ from: f, to: "C:\\Users\\Alice\\AppData\\Local\\Elauncher\\Shortcuts\\" + base(f), error: "" })) });
    } else send("tidy", { batch, files });
  }

  function entryFromItem(it, to, batch, used) {
    const isGameItem = it.class === "game";
    const kindNote = it.gameId ? "Steam" : /epicgames/i.test(it.url || "") ? "Epic Games" : (it.target ? base(it.target) : "");
    return {
      id: uniqueId(it.name, used), name: it.name, cat: it.cat || "Apps", kind: "app", path: to, args: "",
      note: kindNote, icon: "", pinned: false, admin: false, gameId: it.gameId || "", port: 0, order: 0,
      mode: "menu", items: [], batch, _g: isGameItem,
    };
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
    confirmModal("Undo the last import?", "Puts those shortcuts back on your desktop and removes their launcher entries.", "Undo import", () => {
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
      ${profs.map((p) => `<button type="button" class="pchip ${cur === p.id ? "on" : ""}" data-prof="${esc(p.id)}">${esc(p.name)}</button>`).join("")}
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
        s.theme = Object.assign({}, s.theme || {}, prof.theme);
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
    toast(archived ? `Archived ${a.name}` : `Restored ${a.name}`);
  }

  function archiveStale() {
    const stale = staleEntries();
    if (!stale.length) return;
    confirmModal(`Archive ${stale.length} unused entries?`, "Moves them to Archive without deleting anything.", "Archive all", () => {
      stale.forEach((a) => { a.archived = true; });
      commit();
      state.animate = true;
      render();
      toast(`Archived ${stale.length} entries`);
    });
  }

  function showRecents(d) {
    const items = (d && d.items) || [];
    const entry = d && d.id ? byId(d.id) : null;
    openModal(`<div class="modal" style="width:min(540px,100%)">
      <header><h2>${esc(entry ? `${entry.name} — recent files` : "Recent files")}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        ${items.length ? `<div class="pick" style="margin-top:0">${items.map((it, i) =>
          `<div class="pickrow" data-rec="${i}"><span class="pn">${esc(it.label)}</span><span class="pp">${esc(it.path)}</span></div>`
        ).join("")}</div>` : '<div class="empty" style="padding:24px">No recent files found for this app.</div>'}
      </div>
      <footer><button class="btn" data-close>Close</button></footer>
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
    state.animate = true;
    render();
    toast(tr("Catalog reset", "تمت إعادة ضبط الفهرس"));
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
    toast((which === "captureHotkey" ? "Capture hotkey set to " : "Hotkey set to ") + fmtHotkey(chord));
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
      ["open", isGroup ? (a.mode === "all" ? "Start everything" : "Open menu") : "Open", "Enter"],
      isRunning(a) && !isGroup ? ["focus", "Switch to window", "Ctrl+Enter"] : null,
      !isGroup && a.kind === "app" ? ["admin", "Run as administrator", "Shift+Enter"] : null,
      !isGroup && a.kind !== "url" ? ["loc", "Show in folder", ""] : null,
      a.port && isRunning(a) ? ["stop", `Stop service (:${a.port})`, ""] : null,
      "sep",
      ["pin", a.pinned ? "Unpin" : "Pin to Home & tray", ""],
      ["edit", "Edit…", "F2"],
      a.kind === "app" && !a.archived ? ["recents", "Recent files…", ""] : null,
      !isGroup ? ["copy", "Copy path", ""] : null,
      ["archive", a.archived ? "Restore from archive" : "Archive", ""],
      a.kind === "app" ? ["blockUpdate", "Block updates", ""] : null,
      a.kind === "app" ? ["uninstall", "Clean Uninstall…", ""] : null,
      "sep",
      ["remove", "Remove", ""],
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
        case "stop": confirmModal("Stop this service?", `Ends whatever is listening on :${a.port} (and its child processes). It can be started again from here.`, "Stop", () => send("stopPort", { port: a.port })); break;
        case "pin": togglePin(id); break;
        case "edit": openEditor(a); break;
        case "copy": try { navigator.clipboard.writeText(a.path); toast("Path copied"); } catch (_) { toast("Couldn't copy", true); } break;
        case "remove": removeEntry(id); break;
        case "recents": PREVIEW ? toast("Preview — would list recent files") : send("recents", { id }); break;
        case "archive": archiveEntry(id, !a.archived); break;
        case "blockUpdate": {
          const rule = (a.name || "").trim();
          if (!rule) break;
          if (PREVIEW) toast(`Preview — would block updates for ${rule}`);
          else {
            mod("updater", "blocklistAdd", { rule });
            toast(`Blocked future updates for ${rule}`);
          }
          break;
        }
        case "uninstall":
          if (EL.views.uninstall && EL.views.uninstall.open) {
            EL.views.uninstall.open({
              appId: a.id,
              name: a.name,
              exe: a.path,
              publisher: a.note || "",
              wingetId: a.wingetId || "",
              aumid: a.aumid || "",
              kind: a.kind || "app",
            });
          } else {
            toast(tr("Clean Uninstall is unavailable.", "أداة الإزالة الشاملة غير متاحة."), true);
          }
          break;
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
    ctx.innerHTML = `<div class="catpick"><div class="cphead">${esc(cat)}</div><div class="cpgrid">` +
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
  function hideCtx() { const c = $("#ctx"); c.hidden = true; c.innerHTML = ""; }

  // ───────────────────────────── keyboard ─────────────────────────────
  function spatial(dir) {
    if ((state.view === "services" || state.view === "scanner" || state.view === "updates" || state.view === "ai" || state.view === "organize") && !state.q) return;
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

  function matchesKeyAction(e, actionId, fallbackChord) {
    const km = (state.cfg && state.cfg.settings && state.cfg.settings.keymap) || {};
    const bound = km[actionId] !== undefined ? km[actionId] : fallbackChord;
    if (!bound) return false;
    const norm = EL.views.settings ? EL.views.settings.normalizeChord : (x) => x;
    return norm(eventToChord(e)) === norm(bound);
  }

  function onKey(e) {
    if (state.capturing) return captureHotkey(e);
    if (EL.views.wizard && EL.views.wizard.isActive()) return;
    if (state.modal && state._ovKey && state._ovKey(e)) { e.preventDefault(); e.stopPropagation(); return; }
    const typing = ["INPUT", "SELECT", "TEXTAREA"].includes(document.activeElement && document.activeElement.tagName);

    if (!$("#ctx").hidden && e.key === "Escape") { e.preventDefault(); return hideCtx(); }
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

    if (e.key === "Escape") {
      e.preventDefault();
      if (state.q) { state.q = ""; $("#search").value = ""; state.sel = -1; return render(); }
      if (state.sel >= 0) { state.sel = -1; return updateSelection(false); }
      return send("hide");
    }
    if (e.key === "ArrowDown") { e.preventDefault(); return spatial("down"); }
    if (e.key === "ArrowUp") { e.preventDefault(); return spatial("up"); }
    if (e.key === "ArrowRight" && (!typing || $("#search").selectionStart === $("#search").value.length)) {
      e.preventDefault(); if (state.items.length) { state.sel = Math.min(state.sel + 1, state.items.length - 1); updateSelection(true); } return;
    }
    if (e.key === "ArrowLeft" && (!typing || $("#search").selectionStart === 0)) {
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
        try { navigator.clipboard.writeText(state.spot.copyText); toast(`Copied ${state.spot.copyText}`); } catch (_) { }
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
      else toast("Dropping files needs the desktop app.", true);
    });
  }

  // ───────────────────────────── events ─────────────────────────────
  function bind() {
    document.addEventListener("keydown", onKey, true);
    document.addEventListener("contextmenu", (e) => {
      e.preventDefault();
      const c = e.target.closest(".card, .poster");
      if (c) { state.sel = +c.dataset.i; updateSelection(false); showCtx(e.clientX, e.clientY, c.dataset.id); }
      else hideCtx();
    });
    document.addEventListener("mousedown", (e) => {
      if (!e.target.closest("#ctx")) hideCtx();
      if (e.button === 0 && e.target.closest("#top") && !e.target.closest("input,button,label")) send("drag");
    });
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
        if (ak.dataset.ask === "copy") { try { navigator.clipboard.writeText(a.text); toast("Copied"); } catch (_) { toast("Couldn't copy", true); } }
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
      if (card && card.dataset.id) launch(card.dataset.id, { admin: e.shiftKey, focus: e.ctrlKey });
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
      const u = state.update;
      if (!u || !u.available) { openSettings("updates"); return; }
      confirmModal(
        tr(`Install Elauncher v${u.latest}?`, `تثبيت Elauncher v${u.latest}؟`),
        tr("Downloads the verified installer from the release feed, closes Elauncher briefly to swap files, and relaunches in the tray.", "يقوم بتنزيل المثبّت الموثّق، وإغلاق المشغّل مؤقتاً للتحديث ثم إعادة فتحه."),
        tr(`Install v${u.latest}`, `تثبيت v${u.latest}`),
        () => send("installUpdate")
      );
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
    $("#btnKeep").onclick = () => { state.keepOpen = !state.keepOpen; send("keepOpen", { on: state.keepOpen }); renderStatus(); toast(state.keepOpen ? "Staying open until you hide it" : "Will hide when you click away"); };
    $("#btnDesk").onclick = () => { if (PREVIEW) { state.iconsVisible = !state.iconsVisible; renderStatus(); } else send("toggleDesktopIcons"); };
    $("#btnMin").onclick = () => send("minimize");
    $("#btnClose").onclick = (e) => send("closeRequest", e && e.shiftKey ? { action: "ask" } : {});
    $("#brand").ondblclick = () => toggleCompact();
    bindDrag();
  }

  // ───────────────────────────── host messages ─────────────────────────────
  function seedApps(minSince) {
    const seen = new Set(state.cfg.apps.map((a) => a.id));
    const have = new Set(state.cfg.apps.map((a) => a.name.toLowerCase()));
    const out = [];
    for (const d of DEFAULT_APPS) {
      if (minSince != null && !((d.since || 1) > minSince)) continue;
      if (minSince != null && have.has(d.name.toLowerCase())) continue;
      let id = slug(d.name), n = 2; const b = id;
      while (seen.has(id)) id = b + "-" + n++;
      seen.add(id);
      out.push({
        id, name: d.name, cat: d.cat, kind: d.kind || "app", path: d.path || "", args: d.args || "", note: d.note || "",
        icon: "", pinned: !!d.pinned, admin: false, gameId: "", port: d.port || 0, order: 0,
        mode: d.mode || "menu", items: (d.items || []).map((x) => Object.assign({ kind: "app", path: "", args: "", admin: false }, x)), batch: "",
        gpuHeavy: false, archived: false, added: Date.now(),
      });
    }
    return out;
  }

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

  function upgradeSeeds() {
    const c = state.cfg;
    if (c.apps.length === 0) {
      c.apps = seedApps(); c.seedVersion = SEED_VERSION;
      for (const a of c.apps) if (GPU_HEAVY.includes(a.name)) a.gpuHeavy = true;
      c.settings.profiles = seedProfiles();
      commit(); return;
    }
    if (c.seedVersion >= SEED_VERSION) return;
    const fresh = seedApps(c.seedVersion);
    c.apps.push(...fresh);
    for (const a of c.apps) if (!a.port && PORT_PATCH[a.name]) a.port = PORT_PATCH[a.name];
    for (const a of c.apps) if (GPU_HEAVY.includes(a.name)) a.gpuHeavy = true;
    if (!(c.settings.profiles || []).length) c.settings.profiles = seedProfiles();
    c.seedVersion = SEED_VERSION;
    commit();
    if (fresh.length) setTimeout(() => toast(`New in your catalog: ${fresh.length} folders & workspaces`), 900);
  }

  const handlers = {
    persistence(d) {
      const box = $("#persistence");
      box.hidden = !(d.recoveryRequired || (d.unsaved && d.error));
      box.replaceChildren();
      if (box.hidden) return;
      const label = document.createElement("span");
      label.textContent = d.recoveryRequired
        ? "Catalog could not be read. Automatic saves are paused. "
        : "Changes are not saved. ";
      box.appendChild(label);
      box.title = d.error || "";
      const button = (text, action) => {
        const b = document.createElement("button"); b.className = "btn small";
        b.textContent = text; b.onclick = action; box.appendChild(b);
      };
      if (d.recoveryRequired) {
        if (d.backup) button("Restore last good backup", () => confirmModal("Restore catalog?", "The unreadable file will be preserved. Changes made in this recovery session will be replaced by the backup.", "Restore", () => send("recoverCatalog", { backup: true })));
        button("Start a new catalog", () => confirmModal("Start a new catalog?", "The unreadable file will be preserved. This replaces the catalog with a fresh one.", "Start new", () => send("recoverCatalog", { backup: false })));
      } else button("Retry save", () => send("retrySave"));
      button("Open catalog folder", () => send("openConfigDir"));
    },
    init(d) {
      state.cfg = normalizeCfg(d.config);
      state.ownerPins = Object.fromEntries(state.cfg.apps.map(a => [a.id, !!a.pinned]));
      state.exists = d.exists || {};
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
      upgradeSeeds();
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
      if (d.icons) state.icons = d.icons;
      if (d.covers) state.covers = d.covers;
      if (d.stats) state.stats = d.stats;
      state.animate = false;
      render();
      if (d.repaired && d.repaired.length) toast(`Re-linked ${d.repaired.length} moved app${d.repaired.length > 1 ? "s" : ""}: ${d.repaired.slice(0, 3).join(", ")}`);
    },
    running(ids) { state.running = new Set(ids || []); state.animate = false; render(); },
    launchResult(d) {
      const el = document.querySelector(`#main [data-id="${CSS.escape(d.id)}"]`);
      if (el) el.classList.remove("launching");
      if (d.ok) { if (d.usage) state.cfg.usage[d.id] = d.usage; return; }
      if (d.cancelled) return;
      if (el) el.classList.add("failed");
      toast(d.error || "Couldn't launch that.", true);
      const a = byId(d.id); if (a && a.kind !== "group") { state.exists[a.id] = false; renderRail(); renderStatus(); }
    },
    picked(d) {
      if (state.pickTarget === "add") { closeModal(); openEditor(null, { name: d.name, path: d.path, args: d.args, kind: d.kind }); return; }
      const ov = $("#overlay");
      const set = (id, v, onlyIfEmpty) => { const el = ov.querySelector(id); if (el && (!onlyIfEmpty || !el.value)) el.value = v; };
      set("#ed-path", d.path); set("#ed-args", d.args || ""); set("#ed-name", d.name, true);
    },
    startMenu(list) { state.startMenu = list || []; if (state._drawAdd && state.modal) state._drawAdd(); },
    newPrograms(list) {
      state.newProgs = list || [];
      if (state.newProgs.length) {
        toast(`${state.newProgs.length} new program${state.newProgs.length > 1 ? "s" : ""} installed`, false,
          { label: "Add…", fn: () => openAdd("", true) });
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
      toast(d.visible ? "Desktop icons are back" : "Desktop icons hidden");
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
      toast(`Moved ${r.moved} shortcut${r.moved === 1 ? "" : "s"} · added ${r.added} to the launcher` + (r.failed ? ` · ${r.failed} couldn't move` : ""), r.failed > 0);
    },
    undone(d) {
      const b = d.batch;
      const before = state.cfg.apps.length;
      state.cfg.apps = state.cfg.apps.filter((a) => a.batch !== b);
      state.cfg.settings.lastImportBatch = "";
      commit(); state.desk = null; state.animate = true; render();
      toast(`Put ${(d.results || []).filter((r) => !r.error).length} shortcuts back · removed ${before - state.cfg.apps.length} entries`);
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
      if (n) { commit(); state.animate = false; render(); toast(`Tidied ${n} new desktop shortcut${n > 1 ? "s" : ""} into Inbox`); }
    },
    dropped(list) {
      const cat = state.view.startsWith("cat:") ? state.view.slice(4) : "Other";
      let n = 0;
      for (const f of list || []) {
        state.cfg.apps.push({
          id: uniqueId(f.name), name: f.name, cat, kind: f.kind || "app", path: f.path, args: f.args || "", note: "",
          icon: "", pinned: false, admin: false, gameId: "", port: 0, order: 0, mode: "menu", items: [], batch: "",
        });
        n++;
      }
      if (n) { commit(); state.animate = false; render(); toast(`Added ${n} item${n > 1 ? "s" : ""} to ${cat}`); }
    },
    updateStatus(d) {
      state.update = d;
      const line = document.querySelector("#up-status");
      if (line) {
        line.textContent = !d ? tr("Not checked yet this session.", "لم يتم الفحص بعد في هذه الجلسة.")
          : d.error ? tr("Check failed: ", "فشل الفحص: ") + d.error
          : d.available ? tr(`v${d.latest} is available`, `يتوفر الإصدار ${d.latest}`)
          : tr(`Up to date (${d.checkedAt || ""})`, `محدّث (${d.checkedAt || ""})`);
      }
      const btn = document.querySelector("#up-install");
      if (btn) { btn.hidden = !d.available; btn.textContent = tr("Install ", "تثبيت ") + d.latest; }
      renderChips();
      if (d.available && !d.manual) {
        toast(tr(`Elauncher v${d.latest} is ready`, `يتوفر الإصدار v${d.latest}`), false, { label: tr("Install", "تثبيت"), fn: () => send("installUpdate") });
      } else if (d.manual) {
        if (d.error) toast(tr("Update check failed: ", "فشل فحص التحديثات: ") + d.error, true);
        else if (!d.available) toast(tr(`You're on the latest version (${d.current})`, `لديك أحدث إصدار (${d.current})`));
      }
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
    },
    hidden() {
      hideCtx();
      if (state.modal) closeModal();
      state.q = ""; $("#search").value = ""; state.sel = -1; state.view = "home"; state.animate = true;
      fxHidden();
      render();
    },
  };

  function onHostMessage(e) {
    const m = e.data;
    if (m && handlers[m.type]) { try { handlers[m.type](m.data); } catch (err) { send("log", { msg: m.type + ": " + err }); } }
  }

  function gamesToolsHtml() {
    const cur = state.cfg.settings.gamesSort || "last";
    const chip = (k, l) => `<button class="pchip small ${cur === k ? "on" : ""}" data-gs="${k}">${l}</button>`;
    return `<span class="gsort">${chip("last", "Last played")}${chip("most", "Most played")}${chip("name", "A–Z")}</span><button class="btn small" data-act="addGames">+ Add games</button>`;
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
    left: { x: 0, y: 0, w: 0.5, h: 1, label: "Left half" }, right: { x: 0.5, y: 0, w: 0.5, h: 1, label: "Right half" },
    tl: { x: 0, y: 0, w: 0.5, h: 0.5, label: "Top left" }, tr: { x: 0.5, y: 0, w: 0.5, h: 0.5, label: "Top right" },
    bl: { x: 0, y: 0.5, w: 0.5, h: 0.5, label: "Bottom left" }, br: { x: 0.5, y: 0.5, w: 0.5, h: 0.5, label: "Bottom right" },
    center: { x: 0.15, y: 0.1, w: 0.7, h: 0.8, label: "Centered" }, full: { x: 0, y: 0, w: 1, h: 1, label: "Fill screen" },
    max: { x: 0, y: 0, w: 1, h: 1, maximize: true, label: "Maximized" },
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
    return '<option value="">don’t place</option>' +
      Object.entries(PLACES).map(([k, v]) => `<option value="${k}" ${cur === k ? "selected" : ""}>${esc(v.label)}</option>`).join("");
  }
  function monitorOptions(p) {
    const n = Math.max(1, state.monitors || 1), cur = p ? p.monitor || 0 : 0;
    let o = "";
    for (let i = 0; i < n; i++) o += `<option value="${i}" ${cur === i ? "selected" : ""}>${i === 0 ? "Main screen" : "Screen " + (i + 1)}</option>`;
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
      let name = s.name;
      if (s.id === "wifi" && state.radios.WiFi) name += " — " + state.radios.WiFi.toLowerCase();
      if (s.id === "bluetooth" && state.radios.Bluetooth) name += " — " + state.radios.Bluetooth.toLowerCase();
      return { id: "sys:" + s.id, name, note: s.note, cat: "Quick actions", group: s.group, kind: "action", virtual: "sys", confirm: s.confirm, glyph: SYS_GLYPH[s.group] || "•" };
    });
    if (PREVIEW) {
      const lays = (state.cfg.settings.layouts || []).map((l) => ({
        id: "layout:" + l.id,
        name: "Layout: " + l.name,
        note: `Snap ${(l.items || []).length} window(s)`,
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
        el.textContent = `GPU ${g.util}% · ${(g.memUsedMb / 1024).toFixed(1)}/${(g.memTotalMb / 1024).toFixed(0)} GB`;
        el.classList.toggle("busy", !!g.busy);
        el.title = (g.name || "GPU") + (g.tempC ? ` · ${g.tempC}°C` : "") + (g.hogs && g.hogs.length ? "\nBusy: " + g.hogs.join(", ") : "\nNothing heavy is using it");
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
        appChip.textContent = tr(`Update v${u.latest}`, `تحديث v${u.latest}`);
        appChip.title = u.notes ? `${u.notes}\n\nClick to install` : `Elauncher v${u.latest} available — click to install`;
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
        pkgChip.textContent = tr(`${n} pkg update${n === 1 ? "" : "s"}`, `${n} تحديث حزم`);
        pkgChip.title = tr("Click to review available package updates", "انقر لمراجعة تحديثات الحزم المتوفرة");
      } else {
        pkgChip.hidden = true;
        pkgChip.textContent = "";
      }
    }
  }

  function gpuWarn(d) {
    const who = d.hogs && d.hogs.length ? d.hogs.join(", ") : "something heavy";
    openModal(`<div class="modal" style="width:min(480px,100%)">
      <header><h2>The GPU is busy</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <p style="margin:0 0 10px"><b>${esc(who)}</b> is using your graphics card (${d.util}% load, ${(d.memUsedMb / 1024).toFixed(1)} of ${(d.memTotalMb / 1024).toFixed(0)} GB).</p>
        <p style="margin:0;color:var(--muted)">${esc(d.name)} needs the GPU too, so it will run <b>much</b> slower — an image that normally takes ~15 s can take minutes while a game is open.</p>
      </div>
      <footer><button class="btn" data-close autofocus>Not now</button><button class="btn primary" id="gw-go">Start anyway</button></footer>
    </div>`, (ov) => { ov.querySelector("#gw-go").onclick = () => { closeModal(); send("launch", { id: d.id, admin: false, force: true }); }; });
  }

  // ----- system actions -----
  function runSys(id) {
    const raw = id.startsWith("sys:") ? id.slice(4) : id;
    const a = (state.sysActions || []).find((x) => x.id === raw);
    if (!a) return;
    const go = () => { if (PREVIEW) toast("Preview — would run: " + a.name); else send("sysAction", { id: raw }); };
    if (a.confirm) confirmModal(a.name + "?", a.note || "This changes your system.", "Do it", go); else go();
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
    ctx.innerHTML = `<div class="ci" data-c="open">Open<kbd>Enter</kbd></div><div class="ci" data-c="reveal">Show in folder<kbd>Ctrl+Enter</kbd></div><div class="csep"></div><div class="ci" data-c="copy">Copy path</div>`;
    ctx.hidden = false;
    const r = ctx.getBoundingClientRect();
    ctx.style.left = Math.max(6, Math.min(x, innerWidth - r.width - 6)) + "px";
    ctx.style.top = Math.max(6, Math.min(y, innerHeight - r.height - 6)) + "px";
    ctx.onclick = (ev) => {
      const c = ev.target.closest(".ci"); if (!c) return; hideCtx();
      if (c.dataset.c === "open") openFileHit(id, false);
      else if (c.dataset.c === "reveal") openFileHit(id, true);
      else { try { navigator.clipboard.writeText(path); toast("Path copied"); } catch (_) { toast("Couldn't copy", true); } }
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
    const prov = askProviderInfo(backend);
    const deep = deepAskProvider();
    const showing = a && a.q === t && a.backend === backend;
    let body;
    if (!t) body = '<p class="muted">Type your question after the <kbd>?</kbd> — <kbd>Enter</kbd> asks.</p>';
    else if (!showing) body = `<p>${esc(t)}</p><p class="muted">Press <kbd>Enter</kbd> to ask ${esc(prov.name)}.</p>`;
    else if (a.error) body = `<p>${esc(t)}</p><p class="err">${esc(a.error)}</p>`;
    else body = `<p class="q">${esc(t)}</p><div class="answer ${a.done ? "" : "streaming"}">${a.text ? esc(a.text) : '<span class="muted">thinking…</span>'}</div>`;
    const acts = showing && a.text
      ? `<div class="askacts"><button class="btn small" data-ask="copy">Copy</button><button class="btn small" data-ask="save">Save note</button>${prov.canTerminal ? '<button class="btn small" data-ask="term">Continue in a terminal</button>' : ""}${a.done ? "" : '<button class="btn small" data-ask="stop">Stop</button>'}</div>` : "";
    return `<div class="ask"><div class="askicon">?</div><div style="min-width:0;flex:1">
      <div class="askhead"><b>Ask ${esc(prov.name)}</b>
        <span class="chip2 ${backend === "ollama" ? "ok" : "warn"}">${esc(prov.name)}</span>
        ${deep.id !== backend ? `<small class="muted">?? for ${esc(deep.name)}</small>` : ""}</div>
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
    const sysLine = `Elauncher v${state.version || "2.0.7"} · ${state.systemInfo || "Windows x64"} · lang: ${s.language || "en"}`;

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
      <header><h2>Quick capture</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <textarea id="cap-text" class="in" rows="7" placeholder="Write a quick note…" autofocus style="resize:vertical">${esc(prefill || "")}</textarea>
        <p class="hint" style="margin:8px 0 0">${esc(state.cfg.settings.captureFolder || state.captureFolder || "Notes")} · <kbd>Enter</kbd> saves · <kbd>Shift+Enter</kbd> new line</p>
      </div>
      <footer><button class="btn" data-close>Cancel</button><button class="btn primary" id="cap-save">Save note</button></footer>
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
    const aiStack = state.cfg.apps.find((a) => a.kind === "group" && a.name === "AI stack");
    return [
      { id: "study", name: "Study", pins: find("Obsidian", "Documents", "Downloads"), hideCats: ["Games", "Game tools"], start: "", powerPlan: "", desktopIcons: "" },
      { id: "gaming", name: "Gaming", pins: find("Steam", "Discord"), hideCats: ["Productivity", "Dev"], start: "", powerPlan: "", desktopIcons: "" },
      { id: "work", name: "Work", pins: find("VS Code", "Obsidian", "Ollama"), hideCats: ["Games", "Game tools"], start: aiStack ? aiStack.id : "", powerPlan: "", desktopIcons: "" },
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
        openModal(`<div class="modal" style="width:min(450px,100%)">
          <header><h2>${esc(tr("Close window", "إغلاق النافذة"))}</h2><button type="button" class="x" data-close>×</button></header>
          <div class="content">
            <p style="margin-top:0">${esc(tr("Minimize into the system tray (background apps), minimize to taskbar, or exit completely?", "تصغير إلى شريط التطبيقات الخلفية (الدرج)، أو لشريط المهام، أو إنهاء التطبيق تماماً؟"))}</p>
            <label class="chk" style="margin-top:8px"><input type="checkbox" id="cl-rem"> ${esc(tr("Remember my choice in Settings", "تذكر خياري في الإعدادات"))}</label>
          </div>
          <footer>
            <button type="button" class="btn primary" id="cl-tray">${esc(tr("Minimize to tray", "تصغير للدرج"))}</button>
            <button type="button" class="btn" id="cl-min">${esc(tr("Minimize to taskbar", "تصغير لشريط المهام"))}</button>
            <span class="spacer"></span>
            <button type="button" class="btn danger" id="cl-quit">${esc(tr("Exit app", "إنهاء التطبيق"))}</button>
          </footer>
        </div>`, (ov) => {
          const saveChoice = (act) => {
            const rem = ov.querySelector("#cl-rem");
            if (rem && rem.checked) { state.cfg.settings.closeAction = act; commit(); }
          };
          ov.querySelector("#cl-min").onclick = () => { saveChoice("minimize"); closeModal(); send("minimize"); };
          ov.querySelector("#cl-tray").onclick = () => { saveChoice("tray"); closeModal(); send("hide"); };
          ov.querySelector("#cl-quit").onclick = () => { saveChoice("quit"); closeModal(); send("quit"); };
        });
      },
      packConsent(info) { if (EL.views.services) EL.views.services.openConsent(info); },
      "mod:services"(d) { if (EL.views.services) EL.views.services.onMessage(d); },
      "mod:scanner"(d) {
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
        if (d.cancelled) state.ask.text = state.ask.text || "(stopped)";
        state.animate = false; renderMain();
      },
      recents(d) { showRecents(d); },
      noteSaved(d) { toast("Saved note: " + d.name); },
      openCapture() { if (state.modal) closeModal(); openCapture(); },
      openFeedback(d) { if (state.modal) closeModal(); openFeedback(d); },
      captureHotkeyStatus(d) {
        state.captureStatus = d.status;
        if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
      },
      imported(d) {
        const imp = d.config || {};
        openModal(`<div class="modal" style="width:min(480px,100%)">
          <header><h2>Import “${esc(d.name || "catalog")}”</h2><button class="x" data-close>×</button></header>
          <div class="content"><p style="margin:0">It has <b>${(imp.apps || []).length}</b> entries. <b>Merge</b> adds the ones you don't have. <b>Replace</b> swaps your whole catalog and settings for it (a backup is kept).</p></div>
          <footer><button class="btn" data-close>Cancel</button><button class="btn" id="im-merge">Merge</button><button class="btn danger" id="im-repl">Replace</button></footer>
        </div>`, (ov) => {
          ov.querySelector("#im-merge").onclick = () => { const n = mergeCatalog(imp); commit(); closeModal(); state.animate = true; render(); toast(`Merged ${n} new entries`); };
          ov.querySelector("#im-repl").onclick = () => {
            state.cfg = normalizeCfg(imp); commit(); closeModal(); applyAccent(); state.animate = true; render(); toast("Catalog replaced");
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
    const apps = seedApps();
    handlers.init({
      config: { settings: defaultSettings(), apps, seedVersion: SEED_VERSION, usage: {
        obsidian: { count: 14, last: Date.now() - 3600e3 }, "vs-code": { count: 9, last: Date.now() - 86400e3 },
        comfyui: { count: 3, last: Date.now() - 2 * 3600e3 } } },
      exists: { "lm-studio": false },
      running: ["obsidian", "ollama", "comfyui"], hotkeyStatus: "ok", version: "2.0.7", configDir: "%APPDATA%\\Elauncher",
      brandName: "Elauncher", brandWordmark: "", editionActive: false, hasPacks: false,
    });
    $("#search").focus();

    handlers.updateStatus({ current: "2.0.7", latest: "2.0.7", available: false, manual: false, checkedAt: "2026-12-22 21:00", feed: "(local feed)" });
    fxPreview();
    // preview-only switches for design review:
    //   ?view=all|games|cat:X &list=1 &compact=1 &q=ob &accent=cyan &open=settings|add|edit|ctx|import|games|group|banner
    const p = new URLSearchParams(location.search);
    const s = state.cfg.settings;
    if (!(s.layouts || []).length) {
      s.layouts = [
        { id: "coding-split", name: "Coding split", items: [
          { ref: "vs-code", placement: { monitor: 0, x: 0, y: 0, w: 0.5, h: 1, maximize: false } },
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
      if (o === "catmenu") showCatMenu(120, 200, "Content");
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
