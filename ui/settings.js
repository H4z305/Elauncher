(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const SECTIONS = [
    { id: "general", en: "General", ar: "العامة" },
    { id: "appearance", en: "Appearance", ar: "المظهر" },
    { id: "keymap", en: "Hotkeys & Keys", ar: "الاختصارات والمفاتيح" },
    { id: "catalog", en: "Catalog & Desktop", ar: "الفهرس وسطح المكتب" },
    { id: "ai", en: "AI Connections", ar: "اتصالات الذكاء" },
    { id: "updates", en: "Updates", ar: "التحديثات" },
    { id: "modules", en: "Modules & Packs", ar: "الوحدات والحزم" },
    { id: "privacy", en: "Privacy", ar: "الخصوصية" },
    { id: "backup", en: "Backup & Profiles", ar: "النسخ والملفات" },
    { id: "credits", en: "Credits & Notices", ar: "الحقوق والإسناد" },
    { id: "advanced", en: "Advanced", ar: "متقدم" },
  ];

  const DEFAULT_IN_APP = {
    "app:add": "Ctrl+KeyN",
    "app:settings": "Ctrl+Comma",
    "app:toggleView": "Ctrl+KeyG",
    "app:toggleCompact": "Ctrl+KeyM",
    "app:focusSearch": "Ctrl+KeyL",
    "app:tidy": "Ctrl+KeyT",
    "app:fullscreen": "F11",
    "app:quit": "Ctrl+KeyQ",
  };

  const IN_APP_LABELS = [
    { id: "app:add", en: "Add an app", ar: "إضافة تطبيق" },
    { id: "app:settings", en: "Open Settings", ar: "فتح الإعدادات" },
    { id: "app:toggleView", en: "Toggle Grid / List", ar: "تبديل الشبكة / القائمة" },
    { id: "app:toggleCompact", en: "Toggle Compact mode", ar: "تبديل الوضع المكثف" },
    { id: "app:focusSearch", en: "Focus Search bar", ar: "التركيز على البحث" },
    { id: "app:tidy", en: "Tidy desktop", ar: "تنظيم سطح المكتب" },
    { id: "app:fullscreen", en: "Full screen", ar: "ملء الشاشة" },
    { id: "app:quit", en: "Quit Elauncher", ar: "إنهاء Elauncher" },
  ];

  const CAT_PALETTE = {
    amber: "232,162,58", orange: "255,140,66", rose: "240,106,138", pink: "236,120,214", violet: "167,139,250",
    blue: "96,150,255", cyan: "58,199,232", teal: "46,196,182", green: "95,211,141", lime: "178,222,70", sand: "233,230,223",
  };

  const PLACES = {
    left: { x: 0, y: 0, w: 0.5, h: 1, en: "Left half", ar: "النصف الأيسر" },
    right: { x: 0.5, y: 0, w: 0.5, h: 1, en: "Right half", ar: "النصف الأيمن" },
    tl: { x: 0, y: 0, w: 0.5, h: 0.5, en: "Top left", ar: "أعلى اليسار" },
    tr: { x: 0.5, y: 0, w: 0.5, h: 0.5, en: "Top right", ar: "أعلى اليمين" },
    bl: { x: 0, y: 0.5, w: 0.5, h: 0.5, en: "Bottom left", ar: "أسفل اليسار" },
    br: { x: 0.5, y: 0.5, w: 0.5, h: 0.5, en: "Bottom right", ar: "أسفل اليمين" },
    center: { x: 0.15, y: 0.1, w: 0.7, h: 0.8, en: "Centered", ar: "وسط الشاشة" },
    full: { x: 0, y: 0, w: 1, h: 1, en: "Fill screen", ar: "ملء الشاشة" },
    max: { x: 0, y: 0, w: 1, h: 1, maximize: true, en: "Maximized", ar: "مكبر" },
  };

  const setState = {
    tab: "general",
    prevView: "home",
    capturingKey: null,
    healthLoading: false,
    healthResult: null,
    healthError: "",
    logsSummary: null,
    selftestLoading: false,
    selftestResult: null,
    resetStage: 0,
    editingLayoutId: null,
    editingProfileId: null,
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function ensureSettingsShape() {
    const s = EL.state.cfg.settings;
    if (!s.theme) s.theme = { preset: "amber-terminal", accentHex: "", backdrop: s.backdrop || "mica", density: "cozy", uiFont: "", monoFont: "", scale: 1.25, radius: 12 };
    if (!s.keymap) s.keymap = {};
    if (!Array.isArray(s.layouts)) s.layouts = [];
    if (!Array.isArray(s.profiles)) s.profiles = [];
    if (!s.ai) s.ai = { providers: [], defaultAsk: "ollama", deepAsk: "", workspaceRoot: "", lastPlanId: "" };
    if (!s.updater) s.updater = { sources: {}, excludedIds: [], holds: {}, cadence: "weekly" };
    if (!s.catColors) s.catColors = {};
    if (EL.ensureRail) EL.ensureRail(s);
    else if (!s.rail) s.rail = { style: "flat", width: 196, showCounts: true, compact: false, categoriesCollapsed: false, categoryOrder: [], hiddenCategories: [], hiddenTabs: [] };
    return s;
  }

  function normalizeChord(raw) {
    if (!raw) return "";
    let ctrl = false, alt = false, shift = false, win = false, key = "";
    for (const part of String(raw).split("+").map((x) => x.trim()).filter(Boolean)) {
      const lo = part.toLowerCase();
      if (lo === "ctrl" || lo === "control") ctrl = true;
      else if (lo === "alt") alt = true;
      else if (lo === "shift") shift = true;
      else if (lo === "win" || lo === "meta" || lo === "super") win = true;
      else {
        if (part.length === 1 && /[a-z]/i.test(part)) key = "Key" + part.toUpperCase();
        else if (part.length === 1 && /[0-9]/.test(part)) key = "Digit" + part;
        else if (/^key[a-z]$/i.test(part)) key = "Key" + part[3].toUpperCase();
        else if (/^digit[0-9]$/i.test(part)) key = "Digit" + part[5];
        else if (/^f([1-9]|1\d|2[0-4])$/i.test(part)) key = "F" + part.slice(1);
        else key = ({
          ",": "Comma", ".": "Period", "/": "Slash", "\\": "Backslash", ";": "Semicolon",
          "'": "Quote", "`": "Backquote", "-": "Minus", "=": "Equal", "[": "BracketLeft", "]": "BracketRight",
          " ": "Space", space: "Space", comma: "Comma", period: "Period",
        }[lo] || part);
      }
    }
    if (!key) return "";
    const out = [];
    if (ctrl) out.push("Ctrl");
    if (alt) out.push("Alt");
    if (shift) out.push("Shift");
    if (win) out.push("Win");
    out.push(key);
    return out.join("+");
  }

  function effectiveBindings(s) {
    const map = {};
    if (s.hotkey) map["global:summon"] = s.hotkey;
    if (s.captureHotkey) map["global:capture"] = s.captureHotkey;
    for (const [k, v] of Object.entries(DEFAULT_IN_APP)) map[k] = v;
    for (const [k, v] of Object.entries(s.keymap || {})) {
      if (!v) delete map[k];
      else map[k] = v;
    }
    if (s.keymap && s.keymap["global:summon"]) map["global:summon"] = s.keymap["global:summon"];
    if (s.keymap && s.keymap["global:capture"]) map["global:capture"] = s.keymap["global:capture"];
    const validLayouts = new Set((s.layouts || []).map((l) => "layout:" + l.id));
    for (const k of Object.keys(map)) {
      if (k.startsWith("layout:") && !validLayouts.has(k)) delete map[k];
    }
    return map;
  }

  function detectKeyConflicts(s) {
    const map = effectiveBindings(s);
    const byChord = new Map();
    for (const [act, chord] of Object.entries(map)) {
      const norm = normalizeChord(chord);
      if (!norm) continue;
      if (!byChord.has(norm)) byChord.set(norm, []);
      byChord.get(norm).push(act);
    }
    const conflicts = new Map();
    for (const [norm, acts] of byChord.entries()) {
      if (acts.length > 1) conflicts.set(norm, acts);
    }
    return { map, conflicts };
  }

  function actionDisplayName(act, s) {
    if (act === "global:summon") return t("Summon launcher", "استدعاء المشغّل");
    if (act === "global:capture") return t("Quick capture", "التقاط ملاحظة سريعة");
    if (act.startsWith("layout:")) {
      const lid = act.slice(7);
      const lay = (s.layouts || []).find((x) => x.id === lid);
      return t(`Layout: ${lay ? lay.name : lid}`, `تخطيط: ${lay ? lay.name : lid}`);
    }
    const item = IN_APP_LABELS.find((x) => x.id === act);
    return item ? t(item.en, item.ar) : act;
  }

  function open(tab) {
    if (tab && SECTIONS.some((x) => x.id === tab)) setState.tab = tab;
    if (EL.state.view !== "settings") {
      setState.prevView = EL.state.view || "home";
      EL.state.view = "settings";
    }
    EL.state.q = "";
    const sr = EL.$("#search");
    if (sr) sr.value = "";
    loadTabSideData(setState.tab);
    EL.render();
  }

  function close() {
    setState.capturingKey = null;
    setState.resetStage = 0;
    EL.state.view = setState.prevView && setState.prevView !== "settings" ? setState.prevView : "home";
    EL.render();
  }

  function loadTabSideData(tabId) {
    if (tabId === "ai" && EL.views.ai) EL.views.ai.ensureStarted();
    if (tabId === "updates") {
      if (EL.views.updates && !EL.views.updates.state.scanned && !EL.views.updates.state.loading) {
        EL.views.updates.ensureStarted();
      }
      if (EL.views.wushield && !EL.views.wushield.getStatus()) {
        EL.views.wushield.refreshStatus();
      }
    }
    if (tabId === "privacy" && !setState.logsSummary) {
      if (EL.PREVIEW) {
        setState.logsSummary = {
          logsDir: "%APPDATA%\\Elauncher\\logs",
          dataDir: "%APPDATA%\\Elauncher",
          files: [
            { name: "launcher.log", sizeBytes: 14280, modified: "2026-12-22 02:10" },
            { name: "updates-20261222.ndjson", sizeBytes: 2410, modified: "2026-12-22 01:45" },
          ],
        };
      } else {
        EL.send("getLogsSummary");
      }
    }
  }

  function render() {
    const { esc } = EL;
    const s = ensureSettingsShape();
    const activeTab = SECTIONS.find((x) => x.id === setState.tab) || SECTIONS[0];

    const navHtml = SECTIONS.map((sec) => {
      const sel = sec.id === activeTab.id;
      return `<button type="button" role="tab" id="set-tab-${sec.id}" class="settings-tab" aria-selected="${sel}" tabindex="${sel ? "0" : "-1"}" data-set-tab="${sec.id}">
        <span>${esc(t(sec.en, sec.ar))}</span>
      </button>`;
    }).join("");

    return `<section class="settings-deck" aria-label="${esc(t("Settings", "الإعدادات"))}">
      <aside class="settings-nav">
        <div class="settings-nav-head">
          <button type="button" class="btn small" id="set-back" aria-label="${esc(t("Back to launcher", "العودة إلى المشغّل"))}">${isAr() ? "→" : "←"} ${esc(t("Back", "رجوع"))}</button>
          <h1>${esc(t("Settings", "الإعدادات"))}</h1>
        </div>
        <div class="settings-tablist" role="tablist" aria-orientation="vertical" aria-label="${esc(t("Settings sections", "أقسام الإعدادات"))}">
          ${navHtml}
        </div>
        <div class="settings-nav-foot">
          <span>${esc(EL.state.brandName || "Elauncher")} v${esc(EL.state.version || "2.2.0")}</span>
          <div class="settings-nav-links">
            <button type="button" class="btn small" id="set-nav-fb">${esc(t("Feedback", "ملاحظات"))}</button>
            <button type="button" class="btn small" id="set-nav-star">${esc(t("★ Star", "★ نجمة"))}</button>
          </div>
        </div>
      </aside>
      <div class="settings-panel" role="tabpanel" aria-labelledby="set-tab-${activeTab.id}" tabindex="0" id="set-panel">
        <div class="settings-panel-head">
          <h2>${esc(t(activeTab.en, activeTab.ar))}</h2>
          <span class="muted">${esc(sectionSubtitle(activeTab.id))}</span>
        </div>
        <div class="settings-panel-body">
          ${renderSection(activeTab.id, s)}
        </div>
      </div>
    </section>`;
  }

  function sectionSubtitle(id) {
    return {
      general: t("Language, startup behavior, layout mode, and setup wizard", "اللغة وسلوك التشغيل ومعالج الإعداد"),
      appearance: t("Theme presets, window material, typography, sidebar layout, and category colors", "السمات وخامة النافذة والخطوط وتخصيص الشريط الجانبي وألوان الفئات"),
      keymap: t("Global hotkeys, saved layout triggers, and in-app keyboard shortcuts", "الاختصارات العامة ومفاتيح التخطيطات واختصارات التطبيق"),
      catalog: t("Desktop tidy rules, icon visibility, scanner, and file search", "تنظيم سطح المكتب والأيقونات والفاحص والبحث في الملفات"),
      ai: t("Detected AI providers, default backends, MCP/skills inventory, and workspace health", "مزودو الذكاء والافتراضيات ومهارات MCP وصحة مساحة العمل"),
      updates: t("App updater, Setup Updater sources, check cadence, and Windows Update Shield", "تحديثات المشغّل ومصادر الحزم ودرع تحديث Windows"),
      modules: t("Optional built-in modules, declarative packs, and VIP branding status", "الوحدات الاختيارية والحزم التصرّيحية وحالة الهوية"),
      privacy: t("Local-only storage guarantees, secret encryption, and log files", "ضمانات الخصوصية المحلية وتشفير الأسرار وملفات السجل"),
      backup: t("Focus profiles, saved window layouts, portable .elprofile.json, and catalog backups", "ملفات التركيز وتخطيطات النوافذ وتصدير الملف الشخصي والنسخ الاحتياطي"),
      credits: t("Open-source licenses, external CLI creators, and trademark attribution notices", "تراخيص المصادر المفتوحة وأسماء المطورين وحقوق العلامات التجارية"),
      advanced: t("Taskbar recovery, self-test diagnostics, CLI reference, and catalog reset", "استعادة شريط المهام والفحص الذاتي وأدوات سطر الأوامر وإعادة الضبط"),
    }[id] || "";
  }

  function sw(key, on, labelId) {
    return `<button type="button" class="switch ${on ? "on" : ""}" data-set-sw="${key}" role="switch" aria-checked="${!!on}" ${labelId ? `aria-labelledby="${labelId}"` : ""}></button>`;
  }

  function renderSection(id, s) {
    if (id === "general") return renderGeneral(s);
    if (id === "appearance") return renderAppearance(s);
    if (id === "keymap") return renderKeymap(s);
    if (id === "catalog") return renderCatalog(s);
    if (id === "ai") return renderAi(s);
    if (id === "updates") return renderUpdates(s);
    if (id === "modules") return renderModules(s);
    if (id === "privacy") return renderPrivacy(s);
    if (id === "backup") return renderBackup(s);
    if (id === "credits") return renderCredits();
    if (id === "advanced") return renderAdvanced(s);
    return "";
  }

  function renderGeneral(s) {
    const { esc } = EL;
    return `
      <div class="set"><div class="lbl" id="lbl-lang"><b>${esc(t("Language", "اللغة"))}</b><small>${esc(t("Applies English (LTR) or Arabic (RTL) with Western digits 0-9.", "تطبيق الإنجليزية أو العربية (من اليمين لليسار) مع أرقام 0-9."))}</small></div>
        <div class="seg lang" role="group" aria-labelledby="lbl-lang">
          <button type="button" data-set-lang="en" class="${(s.language || "en") === "en" ? "on" : ""}">English</button>
          <button type="button" data-set-lang="ar" class="${s.language === "ar" ? "on" : ""}">العربية (RTL)</button>
        </div></div>
      <div class="set"><div class="lbl"><b>${esc(t("First-run setup wizard", "معالج الإعداد الأول"))}</b><small>${esc(t("Walk through language, theme, hotkeys, program scan, and AI workspace setup again.", "إعادة تشغيل معالج اللغة والمظهر والاختصارات والفحص ومساحة العمل."))}</small></div>
        <button type="button" class="btn" id="set-wizard">${esc(t("Run setup wizard", "تشغيل معالج الإعداد"))}</button></div>
      <div class="set"><div class="lbl" id="lbl-sw-win"><b>${esc(t("Start with Windows", "التشغيل مع Windows"))}</b><small>${esc(t("Starts quietly in the tray with no window until summoned.", "يبدأ بهدوء في شريط المهام دون نافذة حتى تستدعيه."))}</small></div>
        ${sw("startWithWindows", s.startWithWindows, "lbl-sw-win")}</div>
      <div class="set"><div class="lbl" id="lbl-sw-tb"><b>${esc(t("Show in Windows taskbar", "إظهار في شريط المهام"))}</b><small>${esc(t("Keep a normal app button on the Windows taskbar while open or minimized.", "يُبقي أيقونة التطبيق في شريط مهام Windows عند الفتح أو التصغير."))}</small></div>
        ${sw("showInTaskbar", s.showInTaskbar !== false, "lbl-sw-tb")}</div>
      <div class="set"><div class="lbl"><b><label for="set-close-act">${esc(t("When clicking Close (×)", "عند النقر على إغلاق (×)"))}</label></b><small>${esc(t("Also in the ⋯ menu at the top. Shift+click on × always asks.", "يوجد أيضاً في قائمة ⋯ في الأعلى. النقر مع Shift على × يسأل دائماً."))}</small></div>
        <select class="in sc-select" id="set-close-act">
          <option value="tray" ${(s.closeAction || "tray") === "tray" ? "selected" : ""}>${esc(t("Hide in the tray", "الإخفاء في شريط النظام"))}</option>
          <option value="ask" ${s.closeAction === "ask" ? "selected" : ""}>${esc(t("Ask every time", "السؤال كل مرة"))}</option>
          <option value="minimize" ${s.closeAction === "minimize" ? "selected" : ""}>${esc(t("Minimize to the taskbar", "التصغير إلى شريط المهام"))}</option>
          <option value="quit" ${s.closeAction === "quit" ? "selected" : ""}>${esc(t("Quit", "الإنهاء"))}</option>
        </select></div>
      <div class="set"><div class="lbl" id="lbl-sw-blur"><b>${esc(t("Hide when clicking away (Spotlight mode)", "الإخفاء عند النقر خارج النافذة"))}</b><small>${esc(t("Off = stays open like a normal desktop app. On = hides when losing focus.", "معطّل = يبقى مفتوحاً مثل التطبيقات العادية. مفعّل = يختفي عند فقدان التركيز."))}</small></div>
        ${sw("hideOnBlur", !!s.hideOnBlur, "lbl-sw-blur")}</div>
      <div class="set"><div class="lbl" id="lbl-sw-close"><b>${esc(t("Close after launching an app", "الإغلاق بعد تشغيل تطبيق"))}</b><small>${esc(t("Hides the launcher right after an app opens.", "يخفي المشغّل فور فتح التطبيق."))}</small></div>
        ${sw("closeAfterLaunch", s.closeAfterLaunch, "lbl-sw-close")}</div>
      <div class="set"><div class="lbl" id="lbl-sw-clock"><b>${esc(t("Show clock in status bar", "إظهار الساعة في شريط الحالة"))}</b></div>
        ${sw("showClock", s.showClock, "lbl-sw-clock")}</div>
      <div class="set"><div class="lbl" id="lbl-view"><b>${esc(t("Default view", "طريقة العرض الافتراضية"))}</b></div>
        <div class="seg" role="group" aria-labelledby="lbl-view">
          <button type="button" data-set-view="grid" class="${s.view === "grid" ? "on" : ""}">${esc(t("Cards", "بطاقات"))}</button>
          <button type="button" data-set-view="list" class="${s.view === "list" ? "on" : ""}">${esc(t("List", "قائمة"))}</button>
        </div></div>
      <div class="set"><div class="lbl" id="lbl-sw-comp"><b>${esc(t("Compact side panel", "وضع اللوحة الجانبية المكثفة"))}</b><small>${esc(t("Narrow single-column launcher mode.", "وضع عمود واحد ضيق."))}</small></div>
        ${sw("compact", s.compact, "lbl-sw-comp")}</div>
      <div class="set"><div class="lbl"><b><label for="set-stale">${esc(t("Mark entries unused after (days)", "تمييز العناصر غير المستخدمة بعد (أيام)"))}</label></b><small>${esc(t("Apps not opened within this period appear under Unused.", "التطبيقات التي لم تُفتح خلال هذه المدة تظهر في غير مستخدم."))}</small></div>
        <input class="in" id="set-stale" type="number" min="14" max="720" value="${fmtNum(s.staleDays || 90)}" style="width:96px"></div>
      <div class="setgroup">${esc(t("Feedback & GitHub", "الملاحظات و GitHub"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Send feedback or report a bug", "إرسال ملاحظات أو بلاغ عطل"))}</b><small>${esc(t("Opens an in-app form that pre-fills a GitHub issue with safe version and OS details.", "يفتح نموذجاً يجهّز بلاغ GitHub تلقائياً بمعلومات الإصدار والنظام الآمنة فقط."))}</small></div>
        <button type="button" class="btn primary" id="set-feedback">${esc(t("Send feedback…", "إرسال ملاحظات…"))}</button></div>
      <div class="set"><div class="lbl"><b>${esc(t("Star H4z305/Elauncher on GitHub", "منح H4z305/Elauncher نجمة على GitHub"))}</b><small>${esc(t("Support the open-source project, browse open issues, or view release notes.", "ادعم المشروع مفتوح المصدر أو تصفح البلاغات وسجل الإصدارات."))}</small></div>
        <div style="display:flex;gap:6px;flex-wrap:wrap">
          <button type="button" class="btn small" id="set-issues">${esc(t("Issues", "البلاغات"))}</button>
          <button type="button" class="btn small" id="set-releases">${esc(t("Releases", "الإصدارات"))}</button>
          <button type="button" class="btn small primary" id="set-star">${esc(t("★ Star on GitHub", "★ نجمة على GitHub"))}</button>
        </div></div>

      <div class="setgroup">${esc(t("Account & Exit", "الهوية والإنهاء"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Edition Key (optional)", "مفتاح الإصدار (اختياري)"))}</b><small>${esc(EL.state.editionActive ? t(`Active edition: ${EL.state.brandName || "Unlocked"} — persists automatically across updates.`, `الإصدار نشط: ${EL.state.brandName || "مفعّل"} — محفوظ مع التحديثات.`) : t("Enter an optional key to unlock private branding (persists across future updates).", "أدخل مفتاحاً لتفعيل هوية مخصصة (يبقى مفعّلاً مع كل تحديث)."))}</small></div>
        <div style="display:flex;gap:6px;align-items:center">
          <input class="in" id="set-ed-key" type="password" placeholder="${esc(t("Enter edition key…", "أدخل المفتاح…"))}" style="width:175px;font-family:var(--mono)">
          <button type="button" class="btn small primary" id="set-ed-act">${esc(t("Activate", "تفعيل"))}</button>
          ${EL.state.editionActive ? `<button type="button" class="btn small" id="set-ed-clr">${esc(t("Clear", "إزالة"))}</button>` : ""}
        </div></div>
      <div class="set"><div class="lbl"><b>${esc(t("Quit Elauncher", "إنهاء Elauncher"))}</b><small>${esc(t("Ends it completely. Ctrl+Q does the same.", "ينهيه بالكامل. Ctrl+Q يفعل الشيء نفسه."))}</small></div>
        <button type="button" class="btn danger" id="set-quit">${esc(t("Quit", "إنهاء"))}</button></div>
    `;
  }

  function renderAppearance(s) {
    const { esc } = EL;
    const th = s.theme;
    const presets = EL.themes ? Object.values(EL.themes.PRESETS) : [];
    const accents = EL.themes ? EL.themes.ACCENTS : { amber: "#e8a23a", cyan: "#3ac7e8", violet: "#a78bfa", green: "#5fd38d", rose: "#f06a8a", sand: "#e9e6df" };
    const resolved = EL.themes ? EL.themes.resolveTheme(s) : { accentHex: "#e8a23a", scale: 1.25, radius: 12 };
    const cats = Array.from(new Set(EL.state.cfg.apps.filter((a) => !a.archived).map((a) => a.cat))).sort();

    return `
      <div class="setgroup">${esc(t("Theme presets (WCAG AA >= 4.5:1)", "سمات الألوان (تباين >= 4.5:1)"))}</div>
      <div class="theme-grid">
        ${presets.map((p) => {
          const on = th.preset === p.id;
          return `<button type="button" class="theme-card ${on ? "on" : ""}" data-set-preset="${esc(p.id)}" aria-pressed="${on}">
            <div class="theme-swatch-bar" style="background:${p.vars.bg};border-color:${p.vars.border2}">
              <span style="background:${p.vars.panel}"></span>
              <span style="background:${p.defaultAccentHex || accents[p.defaultAccent]}"></span>
              <span style="background:${p.vars.text}"></span>
            </div>
            <b>${esc(isAr() ? p.nameAr : p.name)}</b>
            <small>${esc(p.scheme === "light" ? t("Light", "فاتح") : t("Dark", "داكن"))}</small>
          </button>`;
        }).join("")}
      </div>

      <div class="set"><div class="lbl" id="lbl-bd"><b>${esc(t("Window material", "خامة النافذة"))}</b><small>${esc(t("Mica and Acrylic tint from your wallpaper on Windows 11.", "يعكس Mica و Acrylic خلفية سطح المكتب على Windows 11."))}</small></div>
        <div class="seg" role="group" aria-labelledby="lbl-bd">
          <button type="button" data-set-bd="mica" class="${th.backdrop === "mica" ? "on" : ""}">Mica</button>
          <button type="button" data-set-bd="acrylic" class="${th.backdrop === "acrylic" ? "on" : ""}">Acrylic</button>
          <button type="button" data-set-bd="solid" class="${th.backdrop === "solid" ? "on" : ""}">${esc(t("Solid", "صلب"))}</button>
        </div></div>

      <div class="set"><div class="lbl"><b>${esc(t("Accent colour", "اللون المميز"))}</b><small>${esc(t("Pick a preset swatch or set any custom hex colour.", "اختر لوناً جاهزاً أو حدد لوناً مخصصاً."))}</small></div>
        <div class="accent-custom">
          <div class="swatches">
            ${Object.entries(accents).map(([k, hex]) =>
              `<button type="button" class="swatch ${!th.accentHex && s.accent === k ? "on" : ""}" data-set-acc="${esc(k)}" aria-label="${esc(EL.loc(k))}" title="${esc(EL.loc(k))}" style="background:${hex}"></button>`
            ).join("")}
          </div>
          <input type="color" id="set-acc-picker" value="${esc(resolved.accentHex)}" aria-label="${esc(t("Custom accent color picker", "منتقي اللون المميز"))}">
          <input type="text" class="in" id="set-acc-hex" value="${esc(th.accentHex || "")}" placeholder="#e8a23a" aria-label="${esc(t("Custom accent hex", "رمز اللون الست عشري"))}" style="width:96px;font-family:var(--mono)">
          ${th.accentHex ? `<button type="button" class="btn small" id="set-acc-reset">${esc(t("Reset", "إعادة"))}</button>` : ""}
        </div></div>

      <div class="set"><div class="lbl" id="lbl-den"><b>${esc(t("Density", "كثافة العناصر"))}</b></div>
        <div class="seg" role="group" aria-labelledby="lbl-den">
          <button type="button" data-set-den="compact" class="${th.density === "compact" ? "on" : ""}">${esc(t("Compact", "مكثف"))}</button>
          <button type="button" data-set-den="cozy" class="${th.density === "cozy" ? "on" : ""}">${esc(t("Cozy", "متوازن"))}</button>
          <button type="button" data-set-den="comfortable" class="${th.density === "comfortable" ? "on" : ""}">${esc(t("Comfortable", "مريح"))}</button>
        </div></div>

      <div class="setgroup">${esc(t("Typography, Scale & Radius", "الخطوط والحجم والزوايا"))}</div>
      <div class="row2" style="margin-top:8px">
        <label class="f"><span>${esc(t("UI FONT", "خط الواجهة"))}</span>
          <input class="in" id="set-uifont" value="${esc(th.uiFont || "")}" placeholder="Segoe UI Variable Text, Cairo"></label>
        <label class="f"><span>${esc(t("MONOSPACE FONT", "الخط أحادي العرض"))}</span>
          <input class="in" id="set-monofont" value="${esc(th.monoFont || "")}" placeholder="Cascadia Code, Consolas"></label>
      </div>
      <div class="row2">
        <label class="f"><span>${esc(t("SIZE OF EVERYTHING", "حجم كل شيء"))} (<b id="set-scale-val">${Math.round((th.scale || 1.25) * 100)}%</b>)</span>
          <input id="set-scale" type="range" min="0.8" max="1.75" step="0.05" value="${Number(th.scale || 1.25).toFixed(2)}" list="scale-stops">
          <datalist id="scale-stops"><option value="1"></option><option value="1.25"></option><option value="1.5"></option></datalist></label>
        <label class="f"><span>${esc(t("CORNER RADIUS", "استدارة الزوايا"))} (<b id="set-rad-val">${fmtNum(th.radius != null ? th.radius : 12)}px</b>)</span>
          <input id="set-radius" type="range" min="0" max="20" step="1" value="${fmtNum(th.radius != null ? th.radius : 12)}"></label>
      </div>

      <div class="setgroup">${esc(t("Category palette", "ألوان الفئات"))}</div>
      <div class="set"><div class="lbl" id="lbl-catcol"><b>${esc(t("Colour-code categories", "تلوين الفئات تلقائياً"))}</b><small>${esc(t("Gives each category a subtle accent in the rail and grid.", "يمنح كل فئة لوناً مميزاً في الشريط الجانبي والشبكة."))}</small></div>
        ${sw("colorCategories", s.colorCategories, "lbl-catcol")}</div>
      ${s.colorCategories && cats.length ? `<div class="cat-pal-list">
        ${cats.map((c) => {
          const cur = s.catColors[c] || "";
          return `<div class="cat-pal-row">
            <span>${esc(EL.loc(c))}</span>
            <div class="swatches">
              ${Object.entries(CAT_PALETTE).map(([pk, rgb]) =>
                `<button type="button" class="swatch ${cur === pk ? "on" : ""}" data-set-catpal="${esc(c)}" data-set-catcol="${esc(pk)}" aria-label="${esc(EL.loc(c) + " " + EL.loc(pk))}" style="background:rgb(${rgb})"></button>`
              ).join("")}
              <button type="button" class="btn small" data-set-catpal="${esc(c)}" data-set-catcol="">${esc(t("Auto", "تلقائي"))}</button>
            </div>
          </div>`;
        }).join("")}
      </div>` : ""}

      <div class="setgroup" id="set-sidebar">${esc(t("Sidebar & Navigation Rail", "الشريط الجانبي والتنقل"))}</div>
      ${renderSidebarCustomizer(s)}
    `;
  }

  function renderSidebarCustomizer(s) {
    const { esc } = EL;
    const r = s.rail || { style: "flat", width: 196, showCounts: true, compact: false, categoriesCollapsed: false, categoryOrder: [], hiddenCategories: [], hiddenTabs: [] };
    const rsw = (key, on, labelId) =>
      `<button type="button" class="switch ${on ? "on" : ""}" data-set-rail-sw="${key}" role="switch" aria-checked="${!!on}" ${labelId ? `aria-labelledby="${labelId}"` : ""}></button>`;
    const apps = (EL.state.cfg.apps || []).filter((a) => !a.archived);
    const orderedCats = (EL.catOrder ? EL.catOrder() : Array.from(new Set(apps.map((a) => a.cat)))).filter((c) => c !== "Games");
    const hiddenCats = new Set(r.hiddenCategories || []);
    const hiddenTabs = new Set(r.hiddenTabs || []);
    const optTabs = EL.RAIL_OPTIONAL_TABS || [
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

    return `
      <div class="set"><div class="lbl" id="lbl-rstyle"><b>${esc(t("Sidebar style", "نمط الشريط الجانبي"))}</b><small>${esc(t("Flat borderless rows, rounded pills, or ultra-minimal highlight.", "صفوف مسطحة بدون حدود أو كبسولات مستديرة أو تمييز بسيط."))}</small></div>
        <div class="seg" role="group" aria-labelledby="lbl-rstyle">
          <button type="button" data-set-rail-style="flat" class="${r.style === "flat" ? "on" : ""}">${esc(t("Flat", "مسطح"))}</button>
          <button type="button" data-set-rail-style="pills" class="${r.style === "pills" ? "on" : ""}">${esc(t("Pills", "كبسولات"))}</button>
          <button type="button" data-set-rail-style="minimal" class="${r.style === "minimal" ? "on" : ""}">${esc(t("Minimal", "بسيط"))}</button>
        </div></div>

      <div class="set"><div class="lbl"><b><label for="set-rail-width">${esc(t("Sidebar width", "عرض الشريط الجانبي"))}</label></b><small>${esc(t("Adjust left navigation rail width.", "ضبط عرض القائمة الجانبية."))}</small></div>
        <div style="display:flex;align-items:center;gap:10px">
          <span id="set-rail-wval" style="font-family:var(--mono);font-size:.8rem;color:var(--muted);min-width:42px;text-align:end">${fmtNum(r.width || 196)}px</span>
          <input id="set-rail-width" type="range" min="156" max="260" step="4" value="${fmtNum(r.width || 196)}" style="width:160px">
        </div></div>

      <div class="set"><div class="lbl" id="lbl-rcnt"><b>${esc(t("Show item counts", "إظهار أعداد التطبيقات"))}</b><small>${esc(t("Display app counts next to categories and utility views.", "عرض عدد العناصر بجانب الفئات والأقسام."))}</small></div>
        ${rsw("showCounts", r.showCounts !== false, "lbl-rcnt")}</div>

      <div class="set"><div class="lbl" id="lbl-rcmp"><b>${esc(t("Compact sidebar rows", "صفوف جانبية مكثفة"))}</b><small>${esc(t("Tighter spacing so more categories fit without scrolling.", "تباعد أقل لعرض فئات أكثر دون تمرير."))}</small></div>
        ${rsw("compact", !!r.compact, "lbl-rcmp")}</div>

      <div class="set"><div class="lbl" id="lbl-rcol"><b>${esc(t("Collapse categories list", "طي قائمة الفئات"))}</b><small>${esc(t("Hide category items behind the Categories header in the sidebar.", "إخفاء الفئات تحت عنوان الفئات لتقليل الازدحام."))}</small></div>
        ${rsw("categoriesCollapsed", !!r.categoriesCollapsed, "lbl-rcol")}</div>

      <div class="set" style="flex-direction:column;align-items:stretch;gap:6px">
        <div class="lbl"><b>${esc(t("Visible sidebar sections", "الأقسام الظاهرة في الشريط الجانبي"))}</b><small>${esc(t("Toggle optional utility and status tabs. Home, All apps, and Settings stay pinned.", "أظهر أو أخفِ الأقسام الاختيارية. تبقى الرئيسية وكل التطبيقات والإعدادات ثابتة."))}</small></div>
        <div class="rail-tab-grid">
          ${optTabs.map((tb) => {
            const on = !hiddenTabs.has(tb.id);
            return `<button type="button" class="rail-tab-chip ${on ? "on" : ""}" data-rail-tab-tog="${esc(tb.id)}" aria-pressed="${on}">${on ? "✓" : "+"} ${esc(t(tb.en, tb.ar))}</button>`;
          }).join("")}
        </div>
      </div>

      <div class="set" style="flex-direction:column;align-items:stretch;gap:6px">
        <div style="display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap">
          <div class="lbl"><b>${esc(t("Categories (order, rename & hide)", "الفئات (ترتيب وإعادة تسمية وإخفاء)"))}</b><small>${esc(t("You can also drag categories or right-click any item directly on the sidebar.", "يمكنك أيضاً سحب الفئات أو النقر بالزر الأيمن مباشرة في الشريط الجانبي."))}</small></div>
          <button type="button" class="btn small" id="set-rail-reset">${esc(t("Reset sidebar", "إعادة ضبط الشريط"))}</button>
        </div>
        ${orderedCats.length ? `<div class="rail-cat-list">
          ${orderedCats.map((c, idx) => {
            const isHidden = hiddenCats.has(c);
            const cnt = apps.filter((a) => a.cat === c).length;
            const dotSt = EL.catStyle ? EL.catStyle(c) : "";
            return `<div class="rail-cat-row ${isHidden ? "is-hidden" : ""}" style="${dotSt}">
              <span class="cdot"></span>
              <span class="rail-cat-name">${esc(EL.loc(c))}</span>
              <span class="rail-cat-cnt">${fmtNum(cnt)}</span>
              <button type="button" class="btn small" data-rail-cat-mv="${esc(c)}" data-dir="-1" ${idx === 0 ? "disabled" : ""} aria-label="${esc(t("Move up", "لأعلى"))}">↑</button>
              <button type="button" class="btn small" data-rail-cat-mv="${esc(c)}" data-dir="1" ${idx === orderedCats.length - 1 ? "disabled" : ""} aria-label="${esc(t("Move down", "لأسفل"))}">↓</button>
              <button type="button" class="btn small" data-rail-cat-ren="${esc(c)}">${esc(t("Rename", "تسمية"))}</button>
              <button type="button" class="btn small" data-rail-cat-hide="${esc(c)}">${esc(isHidden ? t("Show", "إظهار") : t("Hide", "إخفاء"))}</button>
            </div>`;
          }).join("")}
        </div>` : `<small class="muted">${esc(t("No custom categories yet.", "لا توجد فئات بعد."))}</small>`}
      </div>
    `;
  }

  function renderKeymap(s) {
    const { esc, fmtHotkey } = EL;
    const { map, conflicts } = detectKeyConflicts(s);
    const layStatuses = EL.state.layoutHotkeyStatuses || {};

    const globalStatus = (id) => {
      const chord = map[id] || "";
      const norm = normalizeChord(chord);
      if (norm && conflicts.has(norm)) return `<span class="status-bad">● ${esc(t("duplicate", "مكرر"))}</span>`;
      if (id === "global:summon") {
        if (EL.state.hotkeyStatus === "ok") return `<span class="status-ok">● ${esc(t("registered", "مسجّل"))}</span>`;
        if (EL.state.hotkeyStatus === "in-use") return `<span class="status-bad">● ${esc(t("in use by another app", "مستخدم بتطبيق آخر"))}</span>`;
        if (EL.state.hotkeyStatus === "invalid") return `<span class="status-bad">● ${esc(t("invalid", "غير صالح"))}</span>`;
      } else if (id === "global:capture") {
        if (EL.state.captureStatus === "ok") return `<span class="status-ok">● ${esc(t("registered", "مسجّل"))}</span>`;
        if (EL.state.captureStatus === "in-use") return `<span class="status-bad">● ${esc(t("in use by another app", "مستخدم بتطبيق آخر"))}</span>`;
        if (EL.state.captureStatus === "invalid") return `<span class="status-bad">● ${esc(t("invalid", "غير صالح"))}</span>`;
      } else if (id.startsWith("layout:")) {
        const st = layStatuses[id.slice(7)] || (chord ? "ok" : "off");
        if (st === "ok") return `<span class="status-ok">● ${esc(t("registered", "مسجّل"))}</span>`;
        if (st === "conflict") return `<span class="status-bad">● ${esc(t("conflict", "تعارض"))}</span>`;
        if (st === "in-use") return `<span class="status-bad">● ${esc(t("in use", "مستخدم"))}</span>`;
        if (st === "invalid") return `<span class="status-bad">● ${esc(t("invalid", "غير صالح"))}</span>`;
      }
      return "";
    };

    const row = (id, label, desc, global) => {
      const chord = map[id] || "";
      const norm = normalizeChord(chord);
      const isConflict = norm && conflicts.has(norm);
      const isCap = setState.capturingKey === id;
      return `<div class="set keymap-row ${isConflict ? "has-conflict" : ""}">
        <div class="lbl"><b>${esc(label)}</b><small>${esc(desc)} ${global ? globalStatus(id) : (isConflict ? `<span class="status-bad">● ${esc(t("duplicate", "مكرر"))}</span>` : "")}</small></div>
        <div class="keymap-acts">
          <button type="button" class="btn hk ${isCap ? "cap" : ""}" data-km-cap="${esc(id)}">${esc(isCap ? t("press keys…", "اضغط المفاتيح…") : (chord ? fmtHotkey(chord) : t("Not set", "غير معيّن")))}</button>
          ${chord ? `<button type="button" class="btn small" data-km-clr="${esc(id)}" aria-label="${esc(t("Clear", "مسح"))}">×</button>` : ""}
        </div>
      </div>`;
    };

    let html = "";
    if (conflicts.size > 0) {
      html += `<div class="conflict-banner" role="alert">
        <b>${esc(t("Hotkey conflict detected", "تم اكتشاف تعارض في الاختصارات"))}</b>
        <ul>${Array.from(conflicts.entries()).map(([ch, acts]) =>
          `<li><code>${esc(fmtHotkey(ch))}</code> → ${acts.map((a) => esc(actionDisplayName(a, s))).join(" · ")}</li>`
        ).join("")}</ul>
      </div>`;
    }

    html += `<div class="setgroup">${esc(t("Global hotkeys (work from anywhere)", "الاختصارات العامة (تعمل من أي مكان)"))}</div>`;
    html += row("global:summon", t("Summon / hide launcher", "استدعاء / إخفاء المشغّل"), t("Must include Ctrl, Alt, Shift, or Win.", "يجب تضمين Ctrl أو Alt أو Shift أو Win."), true);
    html += row("global:capture", t("Quick note capture", "التقاط ملاحظة سريعة"), t("Summons the launcher directly to quick capture.", "يفتح التقاط الملاحظات مباشرة."), true);

    if (s.layouts.length) {
      html += `<div class="setgroup">${esc(t("Saved window layout hotkeys", "اختصارات تخطيطات النوافذ المحفوظة"))}</div>`;
      for (const lay of s.layouts) {
        html += row("layout:" + lay.id, lay.name, t(`${fmtNum((lay.items || []).length)} window(s)`, `${EL.arCount((lay.items || []).length, "window", true)}`), true);
      }
    } else {
      html += `<div class="hint">${esc(t("Create Saved Window Layouts in Backup & Profiles to assign global snap hotkeys to them.", "أنشئ تخطيطات نوافذ في النسخ والملفات لتعيين اختصارات عامة لها."))}</div>`;
    }

    html += `<div class="setgroup">${esc(t("In-app shortcuts", "اختصارات داخل التطبيق"))}
      <button type="button" class="btn small" id="km-reset" style="margin-inline-start:auto">${esc(t("Reset defaults", "استعادة الافتراضي"))}</button></div>`;
    for (const item of IN_APP_LABELS) {
      html += row(item.id, t(item.en, item.ar), t("Active while launcher is focused.", "يعمل أثناء التركيز على المشغّل."), false);
    }
    return html;
  }

  function renderCatalog(s) {
    const { esc } = EL;
    return `
      <div class="set"><div class="lbl"><b>${esc(t("Tidy folder", "مجلد التنظيم"))}</b><small id="set-tf">${esc(s.tidyFolder || "(not set)")}</small></div>
        <button type="button" class="btn" id="set-tf-pick">${esc(t("Change…", "تغيير…"))}</button></div>
      <div class="set"><div class="lbl" id="lbl-wd"><b>${esc(t("Watch desktop", "مراقبة سطح المكتب"))}</b><small>${esc(t("Notifies when an installer drops a new shortcut.", "ينبّه عند إضافة اختصار جديد على سطح المكتب."))}</small></div>
        ${sw("watchDesktop", s.watchDesktop, "lbl-wd")}</div>
      <div class="set"><div class="lbl" id="lbl-at"><b>${esc(t("Auto-tidy new shortcuts", "تنظيم الاختصارات الجديدة تلقائياً"))}</b><small>${esc(t("Moves new desktop shortcuts into Inbox without asking.", "ينقل الاختصارات الجديدة إلى الوارد تلقائياً."))}</small></div>
        ${sw("autoTidy", s.autoTidy, "lbl-at")}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Desktop icons", "أيقونات سطح المكتب"))}</b><small>${esc(t("Hide every desktop icon for a clean desktop.", "إخفاء جميع أيقونات سطح المكتب."))}</small></div>
        <button type="button" class="btn" id="set-icons">${esc(EL.state.iconsVisible ? t("Hide icons", "إخفاء الأيقونات") : t("Show icons", "إظهار الأيقونات"))}</button></div>
      <div class="set"><div class="lbl"><b>${esc(t("Desktop shortcuts right now", "اختصارات سطح المكتب الحالية"))}</b><small>${esc(t(`${fmtNum(EL.state.deskCount || 0)} loose shortcut(s) found.`, `تم العثور على ${EL.arCount(EL.state.deskCount || 0, "shortcut", true)}.`))}</small></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn primary" id="set-tidy-now">${esc(t("Tidy desktop…", "تنظيم سطح المكتب…"))}</button>
          ${s.lastImportBatch ? `<button type="button" class="btn danger" id="set-undo-import">${esc(t("Undo last", "تراجع"))}</button>` : ""}
        </div></div>
      <div class="set"><div class="lbl"><b>${esc(t("Scan and sort", "الفحص والتصنيف"))}</b><small>${esc(t("See what is installed, or sort your list again.", "عرض ما هو مثبّت، أو إعادة تصنيف قائمتك."))}</small></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn" id="set-open-scan">${esc(t("Scan PC", "فحص البرامج"))}</button>
          <button type="button" class="btn" id="set-open-org">${esc(t("Organise", "تنظيم"))}</button>
        </div></div>
      <div class="set"><div class="lbl" id="lbl-fs"><b>${esc(t("Search files while typing", "البحث في الملفات أثناء الكتابة"))}</b><small>${esc(t("Uses Everything; or start a search with /.", "يستخدم Everything؛ أو ابدأ البحث بـ /."))}</small></div>
        ${sw("fileSearch", s.fileSearch, "lbl-fs")}</div>
      <div class="set"><div class="lbl"><b><label for="set-cap-dir">${esc(t("Quick capture notes folder", "مجلد الملاحظات السريعة"))}</label></b><small>${esc(t("Leave blank for the default Notes folder.", "اتركه فارغاً لاستخدام مجلد الملاحظات الافتراضي."))}</small></div>
        <div class="pathrow" style="width:min(340px,100%)">
          <input class="in" id="set-cap-dir" value="${esc(s.captureFolder || "")}" placeholder="${esc(EL.state.captureFolder || "Default Notes")}">
          <button type="button" class="btn small" id="set-cap-save">${esc(t("Save", "حفظ"))}</button>
        </div></div>
    `;
  }

  function renderAi(s) {
    const { esc } = EL;
    const aiSnap = EL.views.ai && EL.views.ai.render ? null : null;
    const askList = EL.state.askProviders || [{ id: "ollama", name: "Local (Ollama)" }];
    const aiCfg = s.ai || {};
    const wsRoot = aiCfg.workspaceRoot || "";

    let healthHtml = `<div class="set">
      <div class="lbl"><b>${esc(t("Workspace health check", "فحص صحة مساحة العمل"))}</b>
        <small>${esc(wsRoot || t("No AI workspace root configured yet.", "لم يتم تعيين مجلد مساحة عمل بعد."))}</small></div>
      <div style="display:flex;gap:8px">
        <button type="button" class="btn" id="set-ai-health" ${setState.healthLoading || !wsRoot ? "disabled" : ""}>${esc(setState.healthLoading ? t("Checking…", "جارٍ الفحص…") : t("Check health", "فحص الصحة"))}</button>
        <button type="button" class="btn" id="set-ai-hub">${esc(t("Open AI Hub", "فتح مركز الذكاء"))}</button>
      </div></div>`;
    if (setState.healthError) healthHtml += `<div class="sc-error">${esc(EL.views.wizard.engineError(setState.healthError))}</div>`;
    if (setState.healthResult) {
      healthHtml += EL.views.wizard.healthHtml(setState.healthResult);
      if (EL.views.wizard.canAutoFix(setState.healthResult))
        healthHtml += `<div class="wiz-ob-actions"><button type="button" class="btn primary" id="set-ai-health-fix" ${setState.healthLoading ? "disabled" : ""}>${esc(t("Fix what's safe", "إصلاح ما هو آمن"))}</button></div>`;
    }

    const aiViewHtml = EL.views.ai ? EL.views.ai.render() : "";
    return `${healthHtml}
      <div class="set"><div class="lbl"><b>${esc(t("Quick ? / ?? defaults", "افتراضيات ? و ??"))}</b><small>${esc(t("? asks your default backend; ?? asks your deep backend.", "? يسأل المزود الافتراضي؛ ?? يسأل المزود المتقدم."))}</small></div>
        <div class="seg">
          ${askList.map((p) => `<button type="button" data-set-ask="${esc(p.id)}" class="${(aiCfg.defaultAsk || s.askBackend || "ollama") === p.id ? "on" : ""}">${esc(EL.loc(p.name))}</button>`).join("")}
        </div></div>
      <div class="settings-embedded-ai">${aiViewHtml}</div>`;
  }

  function renderUpdates(s) {
    const { esc } = EL;
    const u = EL.state.update;
    const upState = EL.views.updates ? EL.views.updates.state : null;
    const sources = (upState && upState.sources && upState.sources.length)
      ? upState.sources
      : ["winget", "choco", "npm", "pnpm", "rustup", "cargo", "uv", "pip", "scoop", "windowsupdate"]
          .map((id) => ({ id, name: id, detected: true, enabled: (s.updater.sources || {})[id] !== false }));

    const wuStatus = EL.views.wushield && EL.views.wushield.getStatus ? EL.views.wushield.getStatus() : null;

    return `
      <div class="setgroup">${esc(t("Launcher updates", "تحديثات المشغّل"))}</div>
      <div class="set" style="align-items:flex-start"><div class="lbl self-update"><b>Elauncher ${esc(EL.state.version || "2.2.0")}</b><div data-upd-body>${EL.care.updateBody(u)}</div></div>
        <div style="display:flex;gap:8px;flex-shrink:0">
          <button type="button" class="btn" id="up-check">${esc(t("Check now", "فحص الآن"))}</button>
          <span data-upd-btns>${EL.care.updateButtons(u)}</span>
        </div></div>
      <div class="set"><div class="lbl" id="lbl-autoup"><b>${esc(t("Keep Elauncher up to date", "إبقاء Elauncher محدّثاً"))}</b><small>${esc(t("Looks for a new version at the start and every 6 hours, and downloads it in the background. It installs when you quit or restart it, never while you are using it.", "يبحث عن إصدار جديد عند التشغيل وكل 6 ساعات وينزّله في الخلفية. يُثبَّت عند الإنهاء أو إعادة التشغيل، وليس أثناء استخدامك له."))}</small></div>
        ${sw("autoUpdate", s.autoUpdate, "lbl-autoup")}</div>
      <div class="set" style="flex-direction:column;align-items:stretch;gap:6px"><div class="lbl"><b><label for="up-feed-in">${esc(t("Update feed (GitHub URL or local latest.json)", "مصدر التحديثات (رابط GitHub أو ملف latest.json)"))}</label></b><small>${esc(u && u.feed ? u.feed : "https://github.com/H4z305/Elauncher/releases/latest/download/latest.json")}</small></div>
        <div class="pathrow">
          <input class="in" id="up-feed-in" value="${esc(s.updateFeed || "")}" placeholder="${esc(t("Leave blank for GitHub Releases (H4z305/Elauncher)", "اتركه فارغاً لإصدارات GitHub الافتراضية"))}">
          <button type="button" class="btn small" id="up-feed-save">${esc(t("Save", "حفظ"))}</button>
          <button type="button" class="btn small" id="up-feed-pick">${esc(t("Browse…", "استعراض…"))}</button>
          ${s.updateFeed ? `<button type="button" class="btn small" id="up-feed-reset">${esc(t("Default", "افتراضي"))}</button>` : ""}
        </div></div>

      <div class="setgroup">${esc(t("App updates", "تحديثات التطبيقات"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Ask before restarting after updates", "اسألني قبل إعادة التشغيل بعد التحديث"))}</b><small>${esc(t("Hold installer auto-restarts while updating all apps and prompt whether to restart or keep working.", "منع المثبتات من إعادة تشغيل الجهاز تلقائياً أثناء تحديث البرامج وسؤالك قبل إعادة التشغيل."))}</small></div>
        <input type="checkbox" id="set-up-noreboot" ${s.updater.preventAutoRestart !== false ? "checked" : ""}></div>
      <div class="set"><div class="lbl"><b>${esc(t("Close background apps that installers start", "إغلاق تطبيقات الخلفية التي تشغّلها المثبتات"))}</b><small>${esc(t("Off by default. Asks apps that an update started without a window, such as tray apps, to close. Apps with a window and apps you started stay open, and nothing is closed by force.", "متوقف افتراضياً. يطلب من التطبيقات التي شغّلها التحديث دون نافذة، كتطبيقات شريط النظام، أن تُغلق. أما ما له نافذة وما شغّلته أنت فيبقى مفتوحاً، ولا يُغلق شيء بالقوة."))}</small></div>
        <input type="checkbox" id="set-up-nolaunch" ${s.updater.preventAutoLaunch === true ? "checked" : ""}></div>
      <div class="set"><div class="lbl"><b>${esc(t("Never-update blocklist", "قائمة الحظر (عدم التحديث أبداً)"))}</b><small>${esc(t("Packages matching these rules are skipped automatically during Update all.", "تُتخطى الحزم المطابقة تلقائياً عند تحديث الكل."))}</small></div>
        <div class="up-bl-form">
          <input class="in" id="set-up-bl-in" type="text" placeholder="${esc(t("e.g. onedrive", "مثال: onedrive"))}">
          <button type="button" class="btn small" id="set-up-bl-add">${esc(t("Add", "إضافة"))}</button>
        </div></div>
      <div class="up-bl-chips" style="padding:4px 0 8px">
        ${(Array.isArray(s.updater.blocklist) ? s.updater.blocklist : ["onedrive", "python"]).map((r) =>
          `<span class="up-bl-chip"><span>${esc(r)}</span><button type="button" data-set-bl-del="${esc(r)}" title="${esc(t("Remove", "إزالة"))}">×</button></span>`
        ).join("")}
      </div>
      <div class="set"><div class="lbl" id="lbl-cad"><b>${esc(t("Background check cadence", "وتيرة الفحص الخلفي"))}</b><small>${esc(t("List-only background scan + notification badge; never auto-installs or restarts.", "فحص خلفي للقائمة فقط مع تنبيه؛ لا يثبّت أو يعيد التشغيل تلقائياً."))}</small></div>
        <div class="seg" role="group" aria-labelledby="lbl-cad">
          <button type="button" data-set-cad="manual" class="${(s.updater.cadence || "weekly") === "manual" ? "on" : ""}">${esc(t("Manual", "يدوي"))}</button>
          <button type="button" data-set-cad="daily" class="${s.updater.cadence === "daily" ? "on" : ""}">${esc(t("Daily", "يومي"))}</button>
          <button type="button" data-set-cad="weekly" class="${(s.updater.cadence || "weekly") === "weekly" ? "on" : ""}">${esc(t("Weekly", "أسبوعي"))}</button>
        </div></div>
      <div class="set"><div class="lbl"><b>${esc(t("Package sources", "مصادر الحزم"))}</b><small>${esc(t("Choose which package managers Setup Updater scans.", "اختر مديري الحزم للفحص."))}</small></div>
        <button type="button" class="btn" id="set-open-updates">${esc(t("Open Updates view", "فتح التحديثات"))}</button></div>
      <div class="up-sources" style="padding:8px 0">
        ${sources.map((src) => `<label class="wiz-pill ${src.detected ? "det" : ""}">
          <input type="checkbox" data-set-upsrc="${esc(src.id)}" ${src.enabled ? "checked" : ""} ${!src.detected ? "disabled" : ""}>
          <span>${esc(src.name)}</span>
        </label>`).join("")}
      </div>

      <div class="setgroup">${esc(t("Windows Update Shield", "درع تحديث Windows"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Shield status", "حالة الدرع"))}</b>
        <small>${esc(wuStatus ? `${EL.loc(wuStatus.classification)} · ${wuStatus.editionId || ""}` : t("Inspect Windows Update policies, lock manual-only mode, or run Windows Update.", "فحص سياسات تحديث Windows أو القفل اليدوي."))}</small></div>
        <button type="button" class="btn primary" id="set-wushield">${esc(t("Manage WU Shield…", "إدارة درع WU…"))}</button></div>
      ${wuStatus ? `<div class="hint">${esc(EL.loc(wuStatus.evidenceLine || ""))}</div>` : ""}
    `;
  }

  function renderModules() {
    const { esc } = EL;
    const mods = EL.state.modules || [];
    const packs = (EL.state.services && EL.state.services.packs) || [];
    const brand = EL.state.brandName || "Elauncher";
    const isVip = EL.state.hasPacks && brand !== "Elauncher";

    return `
      <div class="set"><div class="lbl"><b>${esc(t("Branding status", "حالة الهوية"))}</b>
        <small>${esc(isVip ? t(`VIP pack branding active: ${brand}`, `هوية الحزمة المخصصة نشطة: ${brand}`) : t("Universal mode (Elauncher)", "الوضع العام (Elauncher)"))}</small></div>
        <span class="chip ${isVip ? "ok" : "dim"}">${esc(brand)}</span></div>

      <div class="setgroup">${esc(t("Built-in modules", "الوحدات المدمجة"))}</div>
      ${mods.map((m) => {
        const note = m.id === "kinlink" && EL.views.kinlink ? EL.views.kinlink.moduleNote() : "";
        const dotCls = note ? "off" : m.state === "ok" ? "up" : m.state === "degraded" ? "warn" : "off";
        return `<div class="set">
          <div class="lbl"><b><span class="fdot ${dotCls}"></span> ${esc(EL.loc(m.name))}</b><small>${esc(note || m.error || EL.loc(m.state))}</small></div>
          ${m.optional
            ? `<button type="button" class="switch ${m.enabled ? "on" : ""}" data-set-mod="${esc(m.id)}" role="switch" aria-checked="${!!m.enabled}"></button>`
            : `<span class="chip dim">${esc(t("core", "أساسي"))}</span>`}
        </div>`;
      }).join("")}

      <div class="setgroup">${esc(t("Declarative service packs (.pack.json)", "حزم الخدمات التصريحية"))}
        <button type="button" class="btn small primary" id="set-pack-import" style="margin-inline-start:auto">${esc(t("Import pack…", "استيراد حزمة…"))}</button></div>
      ${packs.length ? `<div class="implist" style="margin-top:8px">
        ${packs.map((p) => `<div class="improw">
          <div class="meta" style="min-width:0;flex:1">
            <div class="nm"><span class="fdot ${p.state === "ok" ? "up" : p.state === "disabled" ? "off" : "warn"}"></span> ${esc(p.name || p.id)} <span class="chip dim">v${esc(p.version || "1.0")}</span></div>
            <div class="nt">${esc(p.error || `${fmtNum(p.serviceCount || 0)} service(s) · ${p.state}`)}</div>
          </div>
          <div style="display:flex;gap:6px">
            ${p.state === "hash-mismatch" ? `<button type="button" class="btn small" data-set-pk="reapprove" data-pk-path="${esc(p.path)}">${esc(t("Re-approve", "إعادة اعتماد"))}</button>` : ""}
            <button type="button" class="btn small" data-set-pk="toggle" data-pk-id="${esc(p.id)}" data-pk-on="${p.enabled ? "0" : "1"}">${esc(p.enabled ? t("Disable", "تعطيل") : t("Enable", "تفعيل"))}</button>
            <button type="button" class="btn small danger" data-set-pk="remove" data-pk-id="${esc(p.id)}">${esc(t("Remove", "إزالة"))}</button>
          </div>
        </div>`).join("")}
      </div>` : `<div class="hint">${esc(t("No packs imported. Packs add services, VIP branding, or custom providers with SHA-256 consent.", "لا توجد حزم مستوردة. تضيف الحزم خدمات وهوية مخصصة بموافقة SHA-256."))}</div>`}
    `;
  }

  function renderPrivacy() {
    const { esc } = EL;
    const ls = setState.logsSummary;
    const files = (ls && ls.files) || [];
    return `
      <div class="wiz-card-info" style="margin-top:0">
        <b>${esc(t("Local-only data ownership", "ملكية البيانات المحلية بالكامل"))}</b>
        <p>${esc(t("Your catalog, usage history, layouts, and settings live locally on this PC. API keys are encrypted per-user with Windows DPAPI in secrets.bin (never written to config.json or exported profiles). AI organisation strips all file paths, usernames, and secrets before sending any prompt.", "تُحفظ إعداداتك وفهرسك محلياً على هذا الجهاز فقط. تُشفّر مفاتيح API عبر Windows DPAPI في secrets.bin ولا تُكتب في config.json أو ملفات التصدير. كما يزيل التنظيم الذكي جميع المسارات وأسماء المستخدمين قبل إرسال أي طلب."))}</p>
      </div>

      <div class="set" style="margin-top:10px"><div class="lbl"><b>${esc(t("Logs & data folders", "مجلدات السجلات والبيانات"))}</b>
        <small>${esc((ls && ls.logsDir) || "%APPDATA%\\Elauncher\\logs")}</small></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn" id="set-open-logs">${esc(t("Open logs folder", "فتح مجلد السجلات"))}</button>
          <button type="button" class="btn" id="set-open-cfg">${esc(t("Open data folder", "فتح مجلد البيانات"))}</button>
        </div></div>

      <div class="setgroup">${esc(t("Recent log files", "ملفات السجل الأخيرة"))}</div>
      ${files.length ? `<div class="implist" style="margin-top:8px">
        ${files.map((f) => `<div class="improw">
          <span class="in-name">${esc(f.name)}</span>
          <span class="in-sub">${fmtNum(Math.max(1, Math.round((f.sizeBytes || 0) / 1024)))} KB · ${esc(f.modified || "")}</span>
        </div>`).join("")}
      </div>` : `<div class="hint">${esc(t("No log files recorded yet.", "لا توجد ملفات سجل بعد."))}</div>`}
    `;
  }

  function renderBackup(s) {
    const { esc } = EL;
    const profs = s.profiles || [];
    const lays = s.layouts || [];
    const editLay = lays.find((l) => l.id === setState.editingLayoutId) || null;
    const editProf = profs.find((p) => p.id === setState.editingProfileId) || null;

    let html = `
      <div class="setgroup">${esc(t("Portable settings profile (*.elprofile.json)", "ملف الإعدادات المحمول (*.elprofile.json)"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Export / Import profile bundle", "تصدير / استيراد ملف الإعدادات"))}</b>
        <small>${esc(t("Contains settings, theme, keymap, saved layouts, and focus profiles ONLY — zero catalog paths, zero DPAPI secrets.", "يحتوي على الإعدادات والسمة والمفاتيح والتخطيطات وملفات التركيز فقط — دون أي مسارات برامج أو أسرار DPAPI."))}</small></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn primary" id="set-exp-prof">${esc(t("Export .elprofile.json", "تصدير ملف"))}</button>
          <button type="button" class="btn" id="set-imp-prof">${esc(t("Import .elprofile.json", "استيراد ملف"))}</button>
        </div></div>

      <div class="setgroup">${esc(t("Full catalog & automatic backups", "الفهرس الكامل والنسخ التلقائية"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Full catalog (.json)", "الفهرس الكامل (.json)"))}</b><small>${esc(t("Includes all apps, paths, pins, and settings. Daily backups kept for 14 days.", "يشمل جميع التطبيقات والمسارات والإعدادات. تُحفظ نسخ يومية لمدة 14 يوماً."))}</small></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn" id="set-exp-cat">${esc(t("Export catalog…", "تصدير الفهرس…"))}</button>
          <button type="button" class="btn" id="set-imp-cat">${esc(t("Import catalog…", "استيراد الفهرس…"))}</button>
          <button type="button" class="btn" id="set-open-bak">${esc(t("Backups", "النسخ"))}</button>
        </div></div>

      <div class="setgroup">${esc(t(`Saved window layouts (${fmtNum(lays.length)})`, `تخطيطات النوافذ المحفوظة (${fmtNum(lays.length)})`))}
        <div style="margin-inline-start:auto;display:flex;gap:6px">
          <button type="button" class="btn small" id="set-lay-capture">${esc(t("Capture open windows", "التقاط النوافذ المفتوحة"))}</button>
          <button type="button" class="btn small primary" id="set-lay-new">${esc(t("+ New layout", "+ تخطيط جديد"))}</button>
        </div></div>
    `;

    if (lays.length) {
      html += `<div class="implist" style="margin-top:8px">
        ${lays.map((l) => `<div class="improw">
          <div class="meta" style="min-width:0;flex:1">
            <div class="nm">${esc(l.name)} <span class="chip dim">${fmtNum((l.items || []).length)} ${esc(t("app(s)", "تطبيق"))}</span>
              ${s.keymap && s.keymap["layout:" + l.id] ? `<span class="chip">${esc(EL.fmtHotkey(s.keymap["layout:" + l.id]))}</span>` : ""}</div>
            <div class="nt">${esc((l.items || []).map((it) => it.ref).join(" · "))}</div>
          </div>
          <div style="display:flex;gap:6px">
            <button type="button" class="btn small primary" data-lay-snap="${esc(l.id)}">${esc(t("Snap", "تطبيق"))}</button>
            <button type="button" class="btn small" data-lay-edit="${esc(l.id)}">${esc(t("Edit", "تعديل"))}</button>
            <button type="button" class="btn small danger" data-lay-del="${esc(l.id)}">${esc(t("Delete", "حذف"))}</button>
          </div>
        </div>`).join("")}
      </div>`;
    } else {
      html += `<div class="hint">${esc(t("No saved window layouts yet. Capture open windows or create one manually.", "لا توجد تخطيطات محفوظة بعد."))}</div>`;
    }

    if (editLay) html += renderLayoutEditor(editLay);

    html += `<div class="setgroup">${esc(t(`Focus profiles (${fmtNum(profs.length)})`, `ملفات التركيز (${fmtNum(profs.length)})`))}
      <button type="button" class="btn small primary" id="set-prof-new" style="margin-inline-start:auto">${esc(t("+ New profile", "+ ملف جديد"))}</button></div>`;

    if (profs.length) {
      html += `<div class="implist" style="margin-top:8px">
        ${profs.map((p) => {
          const active = s.activeProfile === p.id;
          return `<div class="improw">
            <div class="meta" style="min-width:0;flex:1">
              <div class="nm">${esc(EL.loc(p.name))} ${active ? `<span class="chip ok">${esc(t("active", "نشط"))}</span>` : ""}
                ${p.theme && p.theme.preset ? `<span class="chip dim">${esc(p.theme.preset)}</span>` : ""}
                ${p.layout ? `<span class="chip dim">${esc(t("layout: ", "تخطيط: ") + p.layout)}</span>` : ""}</div>
              <div class="nt">${fmtNum((p.pins || []).length)} ${esc(t("pins", "مثبّت"))} · ${fmtNum((p.hideCats || []).length)} ${esc(t("hidden", "مخفي"))}</div>
            </div>
            <div style="display:flex;gap:6px">
              <button type="button" class="btn small ${active ? "on" : ""}" data-prof-act="${esc(p.id)}">${esc(active ? t("Deactivate", "إلغاء") : t("Activate", "تفعيل"))}</button>
              <button type="button" class="btn small" data-prof-edit="${esc(p.id)}">${esc(t("Edit", "تعديل"))}</button>
              <button type="button" class="btn small danger" data-prof-del="${esc(p.id)}">${esc(t("Delete", "حذف"))}</button>
            </div>
          </div>`;
        }).join("")}
      </div>`;
    }

    if (editProf) html += renderProfileEditor(editProf, s);
    return html;
  }

  function placeKeyOf(p) {
    if (!p) return "full";
    if (p.maximize) return "max";
    for (const [k, v] of Object.entries(PLACES)) {
      if (!v.maximize && Math.abs(v.x - p.x) < 0.02 && Math.abs(v.y - p.y) < 0.02 && Math.abs(v.w - p.w) < 0.02 && Math.abs(v.h - p.h) < 0.02) return k;
    }
    return "center";
  }

  function renderLayoutEditor(lay) {
    const { esc } = EL;
    const apps = EL.state.cfg.apps.filter((a) => !a.archived && a.kind !== "group").sort((a, b) => a.name.localeCompare(b.name));
    const mons = Math.max(1, EL.state.monitors || 1);
    return `<div class="ai-box layout-editor" style="margin-top:10px">
      <div class="ai-subhead"><b>${esc(t("Edit layout", "تعديل التخطيط"))}: ${esc(lay.name)}</b></div>
      <label class="f"><span>${esc(t("LAYOUT NAME", "اسم التخطيط"))}</span>
        <input class="in" id="le-name" value="${esc(lay.name)}"></label>
      <div id="le-items">
        ${(lay.items || []).map((it, idx) => {
          const pk = placeKeyOf(it.placement);
          const mon = (it.placement && it.placement.monitor) || 0;
          return `<div class="le-row" data-le-i="${idx}">
            <select class="in le-ref">
              ${apps.map((a) => `<option value="${esc(a.id)}" ${it.ref === a.id ? "selected" : ""}>${esc(a.name)}</option>`).join("")}
            </select>
            <select class="in le-place">
              ${Object.entries(PLACES).map(([k, v]) => `<option value="${k}" ${pk === k ? "selected" : ""}>${esc(t(v.en, v.ar))}</option>`).join("")}
            </select>
            <select class="in le-mon">
              ${Array.from({ length: mons }, (_, mi) => `<option value="${mi}" ${mon === mi ? "selected" : ""}>${esc(mi === 0 ? t("Main screen", "الشاشة الرئيسية") : t(`Screen ${mi + 1}`, `شاشة ${mi + 1}`))}</option>`).join("")}
            </select>
            <button type="button" class="btn small danger le-rm">×</button>
          </div>`;
        }).join("")}
      </div>
      <div style="display:flex;gap:8px;justify-content:flex-end">
        <button type="button" class="btn small" id="le-add">${esc(t("+ Add window", "+ إضافة نافذة"))}</button>
        <span class="spacer" style="flex:1"></span>
        <button type="button" class="btn small" id="le-cancel">${esc(t("Close", "إغلاق"))}</button>
        <button type="button" class="btn small primary" id="le-save">${esc(t("Save layout", "حفظ التخطيط"))}</button>
      </div>
    </div>`;
  }

  function renderProfileEditor(prof, s) {
    const { esc } = EL;
    const apps = EL.state.cfg.apps.filter((a) => !a.archived).sort((a, b) => a.name.localeCompare(b.name));
    const cats = Array.from(new Set(apps.map((a) => a.cat))).sort();
    const presets = EL.themes ? Object.values(EL.themes.PRESETS) : [];
    const th = prof.theme || {};
    return `<div class="ai-box profile-editor" style="margin-top:10px">
      <div class="ai-subhead"><b>${esc(t("Edit focus profile", "تعديل ملف التركيز"))}: ${esc(prof.name)}</b></div>
      <div class="row2">
        <label class="f"><span>${esc(t("PROFILE NAME", "اسم الملف"))}</span><input class="in" id="pe-name" value="${esc(prof.name)}"></label>
        <label class="f"><span>${esc(t("SNAP SAVED LAYOUT", "تطبيق تخطيط نوافذ"))}</span>
          <select class="in" id="pe-layout">
            <option value="">${esc(t("None", "لا شيء"))}</option>
            ${(s.layouts || []).map((l) => `<option value="${esc(l.id)}" ${prof.layout === l.id ? "selected" : ""}>${esc(l.name)}</option>`).join("")}
          </select></label>
      </div>
      <div class="row2">
        <label class="f"><span>${esc(t("THEME PRESET OVERRIDE", "تخصيص السمة"))}</span>
          <select class="in" id="pe-preset">
            <option value="">${esc(t("Keep current", "الاحتفاظ بالحالي"))}</option>
            ${presets.map((pr) => `<option value="${esc(pr.id)}" ${th.preset === pr.id ? "selected" : ""}>${esc(isAr() ? pr.nameAr : pr.name)}</option>`).join("")}
          </select></label>
        <label class="f"><span>${esc(t("BACKDROP OVERRIDE", "تخصيص الخامة"))}</span>
          <select class="in" id="pe-backdrop">
            <option value="">${esc(t("Keep current", "الاحتفاظ بالحالي"))}</option>
            <option value="mica" ${th.backdrop === "mica" ? "selected" : ""}>Mica</option>
            <option value="acrylic" ${th.backdrop === "acrylic" ? "selected" : ""}>Acrylic</option>
            <option value="solid" ${th.backdrop === "solid" ? "selected" : ""}>${esc(t("Solid", "صلب"))}</option>
          </select></label>
      </div>
      <div class="row2">
        <label class="f"><span>${esc(t("START ON ACTIVATE", "تشغيل عند التفعيل"))}</span>
          <select class="in" id="pe-start">
            <option value="">${esc(t("Nothing", "لا شيء"))}</option>
            ${apps.map((a) => `<option value="${esc(a.id)}" ${prof.start === a.id ? "selected" : ""}>${esc(a.name)}</option>`).join("")}
          </select></label>
        <label class="f"><span>${esc(t("DESKTOP ICONS", "أيقونات سطح المكتب"))}</span>
          <select class="in" id="pe-icons">
            <option value="" ${!prof.desktopIcons ? "selected" : ""}>${esc(t("Don't change", "دون تغيير"))}</option>
            <option value="hide" ${prof.desktopIcons === "hide" ? "selected" : ""}>${esc(t("Hide", "إخفاء"))}</option>
            <option value="show" ${prof.desktopIcons === "show" ? "selected" : ""}>${esc(t("Show", "إظهار"))}</option>
          </select></label>
      </div>
      <div class="f"><span>${esc(t("PINNED APPS", "التطبيقات المثبتة"))}</span>
        <div class="checks tall">${apps.map((a) => `<label class="chk"><input type="checkbox" class="pe-pin" value="${esc(a.id)}" ${(prof.pins || []).includes(a.id) ? "checked" : ""}> ${esc(a.name)}</label>`).join("")}</div></div>
      <div class="f"><span>${esc(t("HIDDEN CATEGORIES", "الفئات المخفية"))}</span>
        <div class="checks">${cats.map((c) => `<label class="chk"><input type="checkbox" class="pe-hide" value="${esc(c)}" ${(prof.hideCats || []).includes(c) ? "checked" : ""}> ${esc(EL.loc(c))}</label>`).join("")}</div></div>
      <div style="display:flex;gap:8px;justify-content:flex-end">
        <button type="button" class="btn small" id="pe-cancel">${esc(t("Close", "إغلاق"))}</button>
        <button type="button" class="btn small primary" id="pe-save">${esc(t("Save profile", "حفظ الملف"))}</button>
      </div>
    </div>`;
  }

  function renderCredits() {
    const { esc } = EL;
    const rows = [
      ["Microsoft WebView2 & .NET WPF", "Microsoft Corporation", "MIT / Microsoft WebView2 SDK"],
      ["Microsoft.Data.Sqlite & SQLitePCLRaw", ".NET Foundation / Eric Sink", "MIT / Apache-2.0 / Public Domain"],
      ["Everything CLI (tools/es.exe)", "David Carpenter / voidtools", "Freeware / MIT CLI client"],
      ["WinGet & Windows Update Agent", "Microsoft Corporation", "External system CLI / COM integration"],
      ["Chocolatey", "Chocolatey Software, Inc.", "External CLI (user-installed)"],
      ["Scoop", "Luke Sampson & Scoop contributors", "External CLI (MIT, user-installed)"],
      ["npm / pnpm", "npm, Inc. & OpenJS / Zoltan Kochan", "External CLIs (user-installed)"],
      ["uv & pip", "Astral Software Inc. / PyPA", "External Python tools (user-installed)"],
      ["Cargo & Rustup", "The Rust Project Developers", "External Rust tools (MIT/Apache-2.0)"],
      ["Topgrade", "r-darwish & topgrade-rs contributors", "External CLI (GPL-3.0, user-installed)"],
      ["Revo Uninstaller", "VS Revo Group", "Optional shortcut to user-installed app (no Revo code bundled)"],
      ["Steam & Epic Games", "Valve Corporation / Epic Games", "Local game library & protocol integration"],
      ["Ollama, LM Studio, Claude, Codex, Gemini, Copilot, OpenCode, Aider", "Ollama, Element Labs, Anthropic, OpenAI, Google, GitHub, Anomaly Innovations, Paul Gauthier", "Optional external CLIs / endpoints"],
    ];
    return `
      <div class="setgroup">${esc(t("Copyright & Trademark Notice", "إشعار حقوق النشر والعلامات التجارية"))}</div>
      <div class="hint" style="margin-bottom:10px">${esc(t(
        "Elauncher does not redistribute, fork, or claim ownership of any third-party applications, installers, or logos. Application icons are extracted locally from programs already installed on your PC. All product names and trademarks belong to their respective creators.",
        "لا يعيد المشغّل توزيع أو نسخ أي برامج أو شعارات تابعة لجهات خارجية ولا يدّعي ملكيتها. تُقرأ الأيقونات محلياً فقط من البرامج المثبتة على جهازك، وتبقى جميع الأسماء والعلامات مملوكة لمطوريها."
      ))}</div>
      <div class="setgroup">${esc(t("Libraries & External Integrations", "المكتبات والتكاملات الخارجية"))}</div>
      <div class="implist">
        ${rows.map(([name, author, note]) => `<div class="improw up-row">
          <div>
            <b>${esc(name)}</b>
            <div class="in-sub">${esc(author)}</div>
          </div>
          <span class="chip dim">${esc(EL.loc(note))}</span>
        </div>`).join("")}
      </div>
    `;
  }

  function renderAdvanced() {
    const { esc } = EL;
    return `
      <div class="setgroup">${esc(t("Recovery", "الاستعادة"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Restore Windows taskbar", "استعادة شريط مهام Windows"))}</b><small>${esc(t("Bring back the Windows taskbar if another tool hid it.", "يُعيد إظهار شريط المهام إذا أخفته أداة أخرى."))}</small></div>
        <button type="button" class="btn" id="set-restore-tb">${esc(t("Restore taskbar", "استعادة شريط المهام"))}</button></div>

      <div class="setgroup">${esc(t("Diagnostics", "التشخيص"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Run self-test", "تشغيل الفحص الذاتي"))}</b><small>${esc(t("Runs internal catalog, tidy, capture, and pack checks.", "يفحص سلامة الفهرس والتنظيم والالتقاط والحزم."))}</small></div>
        <button type="button" class="btn" id="set-selftest" ${setState.selftestLoading ? "disabled" : ""}>${esc(setState.selftestLoading ? t("Running…", "جارٍ الفحص…") : t("Run selftest", "تشغيل الفحص"))}</button></div>
      ${setState.selftestResult ? `<pre class="up-console">${esc(JSON.stringify(setState.selftestResult, null, 2))}</pre>` : ""}

      <div class="set"><div class="lbl"><b>${esc(t("Command line interface", "سطر الأوامر"))}</b>
        <small><code>elauncher --list</code> · <code>--scan --json</code> · <code>--updates --json</code> · <code>--wu-status --json</code> · <code>--ai --json</code> · <code>--modules --json</code></small></div></div>

      <div class="setgroup">${esc(t("Danger zone", "منطقة الخطر"))}</div>
      <div class="set"><div class="lbl"><b>${esc(t("Reset catalog", "إعادة ضبط الفهرس"))}</b>
        <small>${esc(t("Removes every entry and pin from Elauncher. Your programs stay installed. Then scan this PC to fill the list again.", "يزيل كل العناصر والتثبيتات من Elauncher، وتبقى برامجك مثبتة. بعدها افحص هذا الجهاز لملء القائمة من جديد."))}</small></div>
        ${setState.resetStage === 0
          ? `<button type="button" class="btn danger" id="set-reset-1">${esc(t("Reset catalog…", "إعادة ضبط الفهرس…"))}</button>`
          : `<div style="display:flex;gap:8px;align-items:center">
              <button type="button" class="btn" id="set-reset-cancel">${esc(t("Cancel", "إلغاء"))}</button>
              <button type="button" class="btn danger" id="set-reset-2">${esc(t("Confirm reset now", "تأكيد إعادة الضبط نهائياً"))}</button>
            </div>`}
      </div>
    `;
  }

  function bind(mainEl) {
    const s = ensureSettingsShape();

    const backBtn = mainEl.querySelector("#set-back");
    if (backBtn) backBtn.onclick = () => close();

    const tabs = Array.from(mainEl.querySelectorAll("[data-set-tab]"));
    tabs.forEach((btn, idx) => {
      btn.onclick = () => {
        setState.tab = btn.dataset.setTab;
        setState.resetStage = 0;
        loadTabSideData(setState.tab);
        EL.render();
      };
      btn.onkeydown = (e) => {
        let next = -1;
        if (e.key === "ArrowDown") next = (idx + 1) % tabs.length;
        else if (e.key === "ArrowUp") next = (idx - 1 + tabs.length) % tabs.length;
        else if (e.key === "Home") next = 0;
        else if (e.key === "End") next = tabs.length - 1;
        if (next >= 0) {
          e.preventDefault();
          const targetId = tabs[next].dataset.setTab;
          setState.tab = targetId;
          loadTabSideData(targetId);
          EL.render();
          const nf = EL.$(`#set-tab-${targetId}`);
          if (nf) nf.focus();
        }
      };
    });

    mainEl.querySelectorAll("[data-set-sw]").forEach((b) => {
      b.onclick = () => {
        const k = b.dataset.setSw;
        s[k] = !s[k];
        if (k === "compact") {
          s.theme.density = s.compact ? "compact" : "cozy";
          EL.send("compact", { on: s.compact });
        }
        EL.commit();
        EL.applyAccent();
        EL.render();
      };
    });

    // General
    mainEl.querySelectorAll("[data-set-lang]").forEach((b) => {
      b.onclick = () => {
        s.language = b.dataset.setLang;
        EL.commit();
        if (EL.views.wizard) EL.views.wizard.applyDirectionAndTheme();
        EL.render();
      };
    });
    const wizBtn = mainEl.querySelector("#set-wizard");
    if (wizBtn) wizBtn.onclick = () => { if (EL.views.wizard) EL.views.wizard.open(); };
    mainEl.querySelectorAll("[data-set-view]").forEach((b) => {
      b.onclick = () => { s.view = b.dataset.setView; EL.commit(); EL.render(); };
    });
    const staleIn = mainEl.querySelector("#set-stale");
    if (staleIn) staleIn.onchange = () => { s.staleDays = Math.max(14, parseInt(staleIn.value, 10) || 90); EL.commit(); EL.render(); };
    const clAct = mainEl.querySelector("#set-close-act");
    if (clAct) clAct.onchange = () => { s.closeAction = clAct.value; EL.commit(); EL.render(); };
    const navFb = mainEl.querySelector("#set-nav-fb");
    if (navFb) navFb.onclick = () => { if (EL.openFeedback) EL.openFeedback(); };
    const navStar = mainEl.querySelector("#set-nav-star");
    if (navStar) navStar.onclick = () => { if (EL.starRepo) EL.starRepo(); };
    const fbBtn = mainEl.querySelector("#set-feedback");
    if (fbBtn) fbBtn.onclick = () => { if (EL.openFeedback) EL.openFeedback(); };
    const issBtn = mainEl.querySelector("#set-issues");
    if (issBtn) issBtn.onclick = () => { if (EL.openRepoUrl) EL.openRepoUrl(EL.GITHUB_ISSUES_URL); };
    const relBtn = mainEl.querySelector("#set-releases");
    if (relBtn) relBtn.onclick = () => { if (EL.openRepoUrl) EL.openRepoUrl(EL.GITHUB_RELEASES_URL); };
    const starBtn = mainEl.querySelector("#set-star");
    if (starBtn) starBtn.onclick = () => { if (EL.starRepo) EL.starRepo(); };

    const edAct = mainEl.querySelector("#set-ed-act");
    const edIn = mainEl.querySelector("#set-ed-key");
    if (edAct) edAct.onclick = () => {
      const k = edIn ? edIn.value.trim() : "";
      if (!k) return EL.toast(t("Enter an edition key.", "أدخل مفتاح الإصدار."), true);
      if (!EL.PREVIEW) EL.send("activateKey", { key: k });
      else EL.toast("Preview — would activate key");
    };
    const edClr = mainEl.querySelector("#set-ed-clr");
    if (edClr) edClr.onclick = () => { if (!EL.PREVIEW) EL.send("deactivateKey"); };
    const quitBtn = mainEl.querySelector("#set-quit");
    if (quitBtn) quitBtn.onclick = () => { EL.flush(); EL.send("quit"); };

    // Appearance
    mainEl.querySelectorAll("[data-set-preset]").forEach((b) => {
      b.onclick = () => {
        s.theme.preset = b.dataset.setPreset;
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-set-bd]").forEach((b) => {
      b.onclick = () => {
        s.theme.backdrop = b.dataset.setBd;
        s.backdrop = b.dataset.setBd;
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-set-acc]").forEach((b) => {
      b.onclick = () => {
        s.accent = b.dataset.setAcc;
        s.theme.accentHex = "";
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    const accPick = mainEl.querySelector("#set-acc-picker");
    if (accPick) accPick.oninput = (e) => {
      s.theme.accentHex = e.target.value;
      const hx = mainEl.querySelector("#set-acc-hex");
      if (hx) hx.value = e.target.value;
      EL.applyAccent();
      EL.commit();
    };
    const accHex = mainEl.querySelector("#set-acc-hex");
    if (accHex) accHex.onchange = () => {
      const v = accHex.value.trim();
      if (!v) { s.theme.accentHex = ""; EL.applyAccent(); EL.commit(); EL.render(); return; }
      const normalized = v.startsWith("#") ? v : "#" + v;
      if (/^#[0-9a-fA-F]{6}$/.test(normalized)) {
        s.theme.accentHex = normalized.toLowerCase();
        EL.applyAccent();
        EL.commit();
        EL.render();
      } else {
        EL.toast(t("Enter a 6-digit hex color like #e8a23a.", "أدخل رمز لون سداسي عشري مثل #e8a23a."), true);
      }
    };
    const accReset = mainEl.querySelector("#set-acc-reset");
    if (accReset) accReset.onclick = () => { s.theme.accentHex = ""; EL.applyAccent(); EL.commit(); EL.render(); };
    mainEl.querySelectorAll("[data-set-den]").forEach((b) => {
      b.onclick = () => {
        s.theme.density = b.dataset.setDen;
        s.compact = b.dataset.setDen === "compact";
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    const uiFont = mainEl.querySelector("#set-uifont");
    if (uiFont) uiFont.onchange = () => { s.theme.uiFont = uiFont.value.trim(); EL.applyAccent(); EL.commit(); };
    const monoFont = mainEl.querySelector("#set-monofont");
    if (monoFont) monoFont.onchange = () => { s.theme.monoFont = monoFont.value.trim(); EL.applyAccent(); EL.commit(); };
    const scaleIn = mainEl.querySelector("#set-scale");
    if (scaleIn) {
      scaleIn.oninput = () => { mainEl.querySelector("#set-scale-val").textContent = Math.round(scaleIn.value * 100) + "%"; };
      // Applied when the slider is let go. Before that it would move away from under the mouse.
      scaleIn.onchange = () => { s.theme.scale = parseFloat(scaleIn.value) || 1.25; EL.applyAccent(); EL.commit(); };
    }
    const radIn = mainEl.querySelector("#set-radius");
    if (radIn) radIn.oninput = () => {
      s.theme.radius = parseInt(radIn.value, 10) || 0;
      const rv = mainEl.querySelector("#set-rad-val");
      if (rv) rv.textContent = s.theme.radius + "px";
      EL.applyAccent();
      EL.commit();
    };
    mainEl.querySelectorAll("[data-set-catpal]").forEach((b) => {
      b.onclick = () => {
        const cat = b.dataset.setCatpal, col = b.dataset.setCatcol;
        if (col) s.catColors[cat] = col; else delete s.catColors[cat];
        EL.commit();
        EL.render();
      };
    });

    // Appearance -> Sidebar customization
    mainEl.querySelectorAll("[data-set-rail-style]").forEach((b) => {
      b.onclick = () => {
        s.rail.style = b.dataset.setRailStyle;
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    const railWidthIn = mainEl.querySelector("#set-rail-width");
    if (railWidthIn) railWidthIn.oninput = () => {
      s.rail.width = Math.max(156, Math.min(260, parseInt(railWidthIn.value, 10) || 196));
      const wv = mainEl.querySelector("#set-rail-wval");
      if (wv) wv.textContent = s.rail.width + "px";
      EL.applyAccent();
      EL.commit();
    };
    mainEl.querySelectorAll("[data-set-rail-sw]").forEach((b) => {
      b.onclick = () => {
        const k = b.dataset.setRailSw;
        s.rail[k] = !(k === "showCounts" ? s.rail.showCounts !== false : !!s.rail[k]);
        EL.applyAccent();
        EL.commit();
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-rail-tab-tog]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.railTabTog;
        const arr = s.rail.hiddenTabs || (s.rail.hiddenTabs = []);
        const idx = arr.indexOf(id);
        if (idx >= 0) arr.splice(idx, 1); else arr.push(id);
        EL.commit();
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-rail-cat-mv]").forEach((b) => {
      b.onclick = () => {
        if (EL.moveCategory) EL.moveCategory(b.dataset.railCatMv, parseInt(b.dataset.dir, 10) || 0);
      };
    });
    mainEl.querySelectorAll("[data-rail-cat-ren]").forEach((b) => {
      b.onclick = () => {
        if (EL.openRenameCategory) EL.openRenameCategory(b.dataset.railCatRen);
      };
    });
    mainEl.querySelectorAll("[data-rail-cat-hide]").forEach((b) => {
      b.onclick = () => {
        if (EL.toggleRailCategory) EL.toggleRailCategory(b.dataset.railCatHide);
      };
    });
    const railResetBtn = mainEl.querySelector("#set-rail-reset");
    if (railResetBtn) railResetBtn.onclick = () => { if (EL.resetRail) EL.resetRail(); };

    // Keymap
    mainEl.querySelectorAll("[data-km-cap]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.kmCap;
        setState.capturingKey = id;
        EL.state.capturing = id === "global:capture" ? "capture" : id === "global:summon" ? true : "keymap:" + id;
        EL.state.onHotkeyCaptured = (chord) => {
          setState.capturingKey = null;
          if (chord) {
            if (id === "global:summon") { s.hotkey = chord; s.keymap["global:summon"] = chord; }
            else if (id === "global:capture") { s.captureHotkey = chord; s.keymap["global:capture"] = chord; }
            else { s.keymap[id] = chord; }
            EL.commit();
          }
          if (EL.state.view === "settings") EL.render();
        };
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-km-clr]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.kmClr;
        if (id === "global:summon" || id === "global:capture") {
          EL.toast(t("Summon and Capture hotkeys cannot be blank — assign another chord instead.", "لا يمكن ترك اختصار الاستدعاء أو الالتقاط فارغاً."), true);
          return;
        }
        s.keymap[id] = "";
        EL.commit();
        EL.render();
      };
    });
    const kmReset = mainEl.querySelector("#km-reset");
    if (kmReset) kmReset.onclick = () => {
      for (const [k, v] of Object.entries(DEFAULT_IN_APP)) s.keymap[k] = v;
      EL.commit();
      EL.render();
      EL.toast(t("In-app shortcuts reset", "تمت استعادة الاختصارات الافتراضية"));
    };

    // Catalog & Desktop
    const tfPick = mainEl.querySelector("#set-tf-pick");
    if (tfPick) tfPick.onclick = () => EL.send("pickTidyFolder");
    const iconsBtn = mainEl.querySelector("#set-icons");
    if (iconsBtn) iconsBtn.onclick = () => { if (EL.PREVIEW) { EL.state.iconsVisible = !EL.state.iconsVisible; EL.render(); } else EL.send("toggleDesktopIcons"); };
    const tidyNow = mainEl.querySelector("#set-tidy-now");
    if (tidyNow) tidyNow.onclick = () => { if (EL.openImport) EL.openImport(); };
    const undoImp = mainEl.querySelector("#set-undo-import");
    if (undoImp) undoImp.onclick = () => { if (EL.undoImport) EL.undoImport(); };
    const openScan = mainEl.querySelector("#set-open-scan");
    if (openScan) openScan.onclick = () => { EL.state.view = "scanner"; EL.render(); };
    const openOrg = mainEl.querySelector("#set-open-org");
    if (openOrg) openOrg.onclick = () => { EL.state.view = "organize"; EL.render(); };
    const capSave = mainEl.querySelector("#set-cap-save");
    if (capSave) capSave.onclick = () => {
      const inp = mainEl.querySelector("#set-cap-dir");
      s.captureFolder = inp ? inp.value.trim() : "";
      EL.commit();
      EL.toast(t("Capture folder saved", "تم حفظ مجلد الملاحظات"));
    };

    // AI
    if (setState.tab === "ai" && EL.views.ai) {
      const aiHost = mainEl.querySelector(".settings-embedded-ai");
      if (aiHost) EL.views.ai.bind(aiHost);
    }
    mainEl.querySelectorAll("[data-set-ask]").forEach((b) => {
      b.onclick = () => {
        s.askBackend = b.dataset.setAsk;
        s.ai.defaultAsk = b.dataset.setAsk;
        EL.commit();
        EL.render();
      };
    });
    const aiHubBtn = mainEl.querySelector("#set-ai-hub");
    if (aiHubBtn) aiHubBtn.onclick = () => { EL.state.view = "ai"; EL.render(); };
    const checkHealth = (fix) => {
      setState.healthLoading = true;
      setState.healthError = "";
      EL.render();
      if (EL.PREVIEW) {
        setTimeout(() => { setState.healthLoading = false; setState.healthResult = { score: 100, issues: [] }; EL.render(); }, 100);
        return;
      }
      EL.mod("onboard", "health", { path: s.ai.workspaceRoot || "", fix });
    };
    const aiHealthBtn = mainEl.querySelector("#set-ai-health");
    if (aiHealthBtn) aiHealthBtn.onclick = () => checkHealth(false);
    const aiFixBtn = mainEl.querySelector("#set-ai-health-fix");
    if (aiFixBtn) aiFixBtn.onclick = () => checkHealth(true);

    // Updates
    const upChk = mainEl.querySelector("#up-check");
    if (upChk) upChk.onclick = () => { if (EL.PREVIEW) EL.toast("Preview — checked"); else EL.send("checkUpdate"); };
    const upFeedSave = mainEl.querySelector("#up-feed-save");
    if (upFeedSave) upFeedSave.onclick = () => {
      const inp = mainEl.querySelector("#up-feed-in");
      const val = inp ? inp.value.trim() : "";
      s.updateFeed = val;
      if (!EL.PREVIEW) EL.send("setUpdateFeed", { feed: val });
      else EL.commit();
      EL.render();
      EL.toast(t("Update feed saved", "تم حفظ مصدر التحديثات"));
    };
    const upFeedPick = mainEl.querySelector("#up-feed-pick");
    if (upFeedPick) upFeedPick.onclick = () => EL.send("pickUpdateFeed");
    const upFeedReset = mainEl.querySelector("#up-feed-reset");
    if (upFeedReset) upFeedReset.onclick = () => {
      s.updateFeed = "";
      if (!EL.PREVIEW) EL.send("setUpdateFeed", { feed: "" });
      else EL.commit();
      EL.render();
      EL.toast(t("Using GitHub Releases feed", "تمت استعادة مصدر GitHub الافتراضي"));
    };
    mainEl.querySelectorAll("[data-set-cad]").forEach((b) => {
      b.onclick = () => { s.updater.cadence = b.dataset.setCad; EL.commit(); EL.render(); };
    });
    const upNoReboot = mainEl.querySelector("#set-up-noreboot");
    if (upNoReboot) {
      upNoReboot.onchange = () => {
        s.updater.preventAutoRestart = upNoReboot.checked;
        if (!EL.PREVIEW) EL.mod("updater", "setPreventAutoRestart", { enabled: upNoReboot.checked });
        EL.commit();
      };
    }
    const upNoLaunch = mainEl.querySelector("#set-up-nolaunch");
    if (upNoLaunch) {
      upNoLaunch.onchange = () => {
        s.updater.preventAutoLaunch = upNoLaunch.checked;
        if (!EL.PREVIEW) EL.mod("updater", "setPreventAutoLaunch", { enabled: upNoLaunch.checked });
        EL.commit();
      };
    }
    const setBlAdd = mainEl.querySelector("#set-up-bl-add");
    const setBlIn = mainEl.querySelector("#set-up-bl-in");
    const addSetBl = () => {
      const rule = setBlIn ? setBlIn.value.trim() : "";
      if (!rule) return;
      s.updater.blocklist = Array.isArray(s.updater.blocklist) ? s.updater.blocklist : ["onedrive", "python"];
      if (!s.updater.blocklist.some((x) => x.toLowerCase() === rule.toLowerCase()))
        s.updater.blocklist.push(rule);
      if (!EL.PREVIEW) EL.mod("updater", "blocklistAdd", { rule });
      else EL.commit();
      EL.render();
    };
    if (setBlAdd) setBlAdd.onclick = addSetBl;
    if (setBlIn) setBlIn.onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); addSetBl(); } };
    mainEl.querySelectorAll("[data-set-bl-del]").forEach((btn) => {
      btn.onclick = () => {
        const rule = btn.dataset.setBlDel;
        s.updater.blocklist = (Array.isArray(s.updater.blocklist) ? s.updater.blocklist : ["onedrive", "python"])
          .filter((x) => x.toLowerCase() !== String(rule).toLowerCase());
        if (!EL.PREVIEW) EL.mod("updater", "blocklistRemove", { rule });
        else EL.commit();
        EL.render();
      };
    });
    mainEl.querySelectorAll("[data-set-upsrc]").forEach((chk) => {
      chk.onchange = () => {
        const id = chk.dataset.setUpsrc;
        s.updater.sources[id] = chk.checked;
        if (!EL.PREVIEW) EL.mod("updater", "setSource", { sourceId: id, enabled: chk.checked });
        EL.commit();
      };
    });
    const openUpd = mainEl.querySelector("#set-open-updates");
    if (openUpd) openUpd.onclick = () => { EL.state.view = "updates"; EL.render(); };
    const wuBtn = mainEl.querySelector("#set-wushield");
    if (wuBtn) wuBtn.onclick = () => { if (EL.views.wushield) EL.views.wushield.openModal(); };

    // Modules & Packs
    mainEl.querySelectorAll("[data-set-mod]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.setMod;
        const m = (EL.state.modules || []).find((x) => x.id === id);
        if (!m) return;
        const on = !m.enabled;
        m.enabled = on;
        if (!EL.PREVIEW) EL.send("setModuleEnabled", { id, enabled: on });
        EL.render();
      };
    });
    const pkImp = mainEl.querySelector("#set-pack-import");
    if (pkImp) pkImp.onclick = () => EL.send("pickPackFile");
    mainEl.querySelectorAll("[data-set-pk]").forEach((b) => {
      b.onclick = () => {
        const act = b.dataset.setPk;
        if (act === "reapprove") EL.mod("services", "inspectPack", { path: b.dataset.pkPath });
        else if (act === "toggle") EL.mod("services", "togglePack", { id: b.dataset.pkId, enabled: b.dataset.pkOn === "1" });
        else if (act === "remove") {
          EL.confirmModal(t("Remove pack?", "إزالة الحزمة؟"), t("Removes this pack from config (file on disk is kept).", "يزيل الحزمة من الإعدادات دون حذف الملف."), t("Remove", "إزالة"), () => {
            EL.mod("services", "removePack", { id: b.dataset.pkId });
          });
        }
      };
    });

    // Privacy
    const openLogs = mainEl.querySelector("#set-open-logs");
    if (openLogs) openLogs.onclick = () => EL.send("openLogsDir");
    const openCfg = mainEl.querySelector("#set-open-cfg");
    if (openCfg) openCfg.onclick = () => EL.send("openConfigDir");

    // Backup & Profiles
    const expProf = mainEl.querySelector("#set-exp-prof");
    if (expProf) expProf.onclick = () => {
      if (EL.PREVIEW) return EL.toast("Preview — would export *.elprofile.json");
      EL.send("exportProfile");
    };
    const impProf = mainEl.querySelector("#set-imp-prof");
    if (impProf) impProf.onclick = () => {
      if (EL.PREVIEW) return EL.toast("Preview — would import *.elprofile.json");
      EL.send("importProfile");
    };
    const expCat = mainEl.querySelector("#set-exp-cat");
    if (expCat) expCat.onclick = () => EL.send("exportCatalog");
    const impCat = mainEl.querySelector("#set-imp-cat");
    if (impCat) impCat.onclick = () => EL.send("importCatalog");
    const openBak = mainEl.querySelector("#set-open-bak");
    if (openBak) openBak.onclick = () => EL.send("openBackups");

    const layCap = mainEl.querySelector("#set-lay-capture");
    if (layCap) layCap.onclick = () => {
      if (EL.PREVIEW) {
        onCapturedLayout({ items: [{ ref: "visual-studio-code", placement: { monitor: 0, x: 0, y: 0, w: 0.5, h: 1, maximize: false } }] });
        return;
      }
      EL.send("captureLayout");
    };
    const layNew = mainEl.querySelector("#set-lay-new");
    if (layNew) layNew.onclick = () => {
      const firstApp = EL.state.cfg.apps.find((a) => !a.archived && a.kind !== "group");
      const id = "layout-" + Date.now().toString(36);
      s.layouts.push({
        id,
        name: t("New layout", "تخطيط جديد"),
        items: firstApp ? [{ ref: firstApp.id, placement: { monitor: 0, x: 0, y: 0, w: 0.5, h: 1, maximize: false } }] : [],
      });
      setState.editingLayoutId = id;
      EL.commit();
      EL.render();
    };
    mainEl.querySelectorAll("[data-lay-snap]").forEach((b) => {
      b.onclick = () => {
        if (EL.PREVIEW) return EL.toast("Preview — would snap layout " + b.dataset.laySnap);
        EL.send("snapLayout", { id: b.dataset.laySnap });
      };
    });
    mainEl.querySelectorAll("[data-lay-edit]").forEach((b) => {
      b.onclick = () => { setState.editingLayoutId = b.dataset.layEdit; EL.render(); };
    });
    mainEl.querySelectorAll("[data-lay-del]").forEach((b) => {
      b.onclick = () => {
        const lid = b.dataset.layDel;
        s.layouts = s.layouts.filter((x) => x.id !== lid);
        if (s.keymap) delete s.keymap["layout:" + lid];
        if (setState.editingLayoutId === lid) setState.editingLayoutId = null;
        EL.commit();
        EL.render();
      };
    });
    bindLayoutEditor(mainEl, s);

    const profNew = mainEl.querySelector("#set-prof-new");
    if (profNew) profNew.onclick = () => {
      const id = "prof-" + Date.now().toString(36);
      s.profiles.push({ id, name: t("Focus mode", "وضع تركيز"), pins: [], hideCats: [], start: "", powerPlan: "", desktopIcons: "", theme: null, layout: "" });
      setState.editingProfileId = id;
      EL.commit();
      EL.render();
    };
    mainEl.querySelectorAll("[data-prof-act]").forEach((b) => {
      b.onclick = () => { if (EL.activateProfile) EL.activateProfile(b.dataset.profAct); };
    });
    mainEl.querySelectorAll("[data-prof-edit]").forEach((b) => {
      b.onclick = () => { setState.editingProfileId = b.dataset.profEdit; EL.render(); };
    });
    mainEl.querySelectorAll("[data-prof-del]").forEach((b) => {
      b.onclick = () => {
        const pid = b.dataset.profDel;
        s.profiles = s.profiles.filter((x) => x.id !== pid);
        if (s.activeProfile === pid) s.activeProfile = "";
        if (setState.editingProfileId === pid) setState.editingProfileId = null;
        EL.commit();
        EL.render();
      };
    });
    bindProfileEditor(mainEl, s);

    // Advanced
    const rtb = mainEl.querySelector("#set-restore-tb");
    if (rtb) rtb.onclick = () => EL.send("restoreTaskbar");
    const stBtn = mainEl.querySelector("#set-selftest");
    if (stBtn) stBtn.onclick = () => {
      if (EL.PREVIEW) { setState.selftestResult = { ok: true, preview: true }; EL.render(); return; }
      setState.selftestLoading = true;
      EL.render();
      EL.send("runSelftest");
    };
    const r1 = mainEl.querySelector("#set-reset-1");
    if (r1) r1.onclick = () => { setState.resetStage = 1; EL.render(); };
    const rc = mainEl.querySelector("#set-reset-cancel");
    if (rc) rc.onclick = () => { setState.resetStage = 0; EL.render(); };
    const r2 = mainEl.querySelector("#set-reset-2");
    if (r2) r2.onclick = () => {
      setState.resetStage = 0;
      if (EL.resetCatalog) EL.resetCatalog();
      EL.render();
    };
  }

  function bindLayoutEditor(mainEl, s) {
    const lay = (s.layouts || []).find((l) => l.id === setState.editingLayoutId);
    if (!lay) return;
    const cancel = mainEl.querySelector("#le-cancel");
    if (cancel) cancel.onclick = () => { setState.editingLayoutId = null; EL.render(); };
    const add = mainEl.querySelector("#le-add");
    if (add) add.onclick = () => {
      const firstApp = EL.state.cfg.apps.find((a) => !a.archived && a.kind !== "group");
      lay.items.push({ ref: firstApp ? firstApp.id : "", placement: { monitor: 0, x: 0, y: 0, w: 0.5, h: 1, maximize: false } });
      EL.render();
    };
    mainEl.querySelectorAll(".le-rm").forEach((b) => {
      b.onclick = () => {
        const idx = +b.closest(".le-row").dataset.leI;
        lay.items.splice(idx, 1);
        EL.render();
      };
    });
    const save = mainEl.querySelector("#le-save");
    if (save) save.onclick = () => {
      const name = (mainEl.querySelector("#le-name").value || "").trim();
      if (!name) return EL.toast(t("Enter a layout name.", "أدخل اسم التخطيط."), true);
      const items = [];
      mainEl.querySelectorAll(".le-row").forEach((row) => {
        const ref = row.querySelector(".le-ref").value;
        const pk = row.querySelector(".le-place").value;
        const mon = parseInt(row.querySelector(".le-mon").value, 10) || 0;
        const p = PLACES[pk] || PLACES.full;
        if (ref) items.push({ ref, placement: { monitor: mon, x: p.x, y: p.y, w: p.w, h: p.h, maximize: !!p.maximize } });
      });
      if (!items.length) return EL.toast(t("Add at least one window placement.", "أضف نافذة واحدة على الأقل."), true);
      lay.name = name;
      lay.items = items;
      setState.editingLayoutId = null;
      EL.commit();
      EL.render();
      EL.toast(t(`Saved layout “${name}”`, `تم حفظ التخطيط «${name}»`));
    };
  }

  function bindProfileEditor(mainEl, s) {
    const prof = (s.profiles || []).find((p) => p.id === setState.editingProfileId);
    if (!prof) return;
    const cancel = mainEl.querySelector("#pe-cancel");
    if (cancel) cancel.onclick = () => { setState.editingProfileId = null; EL.render(); };
    const save = mainEl.querySelector("#pe-save");
    if (save) save.onclick = () => {
      const name = (mainEl.querySelector("#pe-name").value || "").trim();
      if (!name) return EL.toast(t("Enter a profile name.", "أدخل اسم الملف."), true);
      prof.name = name;
      prof.layout = mainEl.querySelector("#pe-layout").value || "";
      prof.start = mainEl.querySelector("#pe-start").value || "";
      prof.desktopIcons = mainEl.querySelector("#pe-icons").value || "";
      const preset = mainEl.querySelector("#pe-preset").value || "";
      const backdrop = mainEl.querySelector("#pe-backdrop").value || "";
      prof.theme = (preset || backdrop) ? { preset: preset || s.theme.preset || "amber-terminal", backdrop: backdrop || s.theme.backdrop || "mica" } : null;
      prof.pins = Array.from(mainEl.querySelectorAll(".pe-pin:checked")).map((c) => c.value);
      prof.hideCats = Array.from(mainEl.querySelectorAll(".pe-hide:checked")).map((c) => c.value);
      setState.editingProfileId = null;
      EL.commit();
      EL.render();
      EL.toast(t(`Saved profile “${name}”`, `تم حفظ الملف «${name}»`));
    };
  }

  function onCapturedLayout(d) {
    const items = (d && d.items) || [];
    if (!items.length) {
      EL.toast(t("No open windows matched entries in your catalog.", "لم تطابق أي نافذة مفتوحة تطبيقات الفهرس."), true);
      return;
    }
    const s = ensureSettingsShape();
    const id = "layout-" + Date.now().toString(36);
    s.layouts.push({
      id,
      name: t(`Workspace ${fmtNum(s.layouts.length + 1)}`, `مساحة ${fmtNum(s.layouts.length + 1)}`),
      items,
    });
    setState.editingLayoutId = id;
    EL.commit();
    EL.render();
    EL.toast(t(`Captured ${fmtNum(items.length)} open window(s)`, `تم التقاط ${EL.arCount(items.length, "window", true)} مفتوحة`));
  }

  function onMessage(type, d) {
    if (type === "logsSummary") {
      setState.logsSummary = d || { logsDir: "", files: [] };
      if (EL.state.view === "settings" && setState.tab === "privacy") EL.render();
    } else if (type === "selftestResult") {
      setState.selftestLoading = false;
      setState.selftestResult = d || {};
      if (EL.state.view === "settings" && setState.tab === "advanced") EL.render();
    } else if (type === "capturedLayout") {
      onCapturedLayout(d);
    } else if (type === "editionKeyResult") {
      if (d && d.ok) {
        EL.toast(d.editionActive ? t(`Activated ${d.brandName}`, `تم تفعيل ${d.brandName}`) : t("Edition key cleared", "تمت إزالة المفتاح"));
      } else {
        EL.toast(t("Invalid edition key", "مفتاح الإصدار غير صالح"), true);
      }
      if (EL.state.view === "settings" && setState.tab === "general") EL.render();
    } else if (type === "mod:onboard" && d && d.data) {
      const payload = d.data;
      if (payload.event === "health") {
        setState.healthLoading = false;
        setState.healthResult = payload.payload;
        if (EL.state.view === "settings" && setState.tab === "ai") EL.render();
      } else if (payload.error && setState.healthLoading) {
        setState.healthLoading = false;
        setState.healthError = payload.error;
        if (EL.state.view === "settings" && setState.tab === "ai") EL.render();
      }
    }
  }

  EL.views.settings = {
    open,
    close,
    render,
    bind,
    onMessage,
    normalizeChord,
    detectKeyConflicts,
    effectiveBindings,
    DEFAULT_IN_APP,
  };
})();
