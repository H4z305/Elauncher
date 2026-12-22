(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const STEPS = [
    { id: "language", en: "Language", ar: "اللغة" },
    { id: "look", en: "Look", ar: "المظهر" },
    { id: "hotkeys", en: "Hotkeys", ar: "الاختصارات" },
    { id: "scanner", en: "Programs", ar: "البرامج" },
    { id: "desktop", en: "Desktop", ar: "سطح المكتب" },
    { id: "ai", en: "AI & Workspace", ar: "الذكاء ومساحة العمل" },
    { id: "updates", en: "Updates", ar: "التحديثات" },
    { id: "modules", en: "Modules", ar: "الوحدات" },
    { id: "review", en: "Review", ar: "المراجعة" },
  ];

  const THEME_PRESETS = [
    { id: "amber-terminal", en: "Amber Terminal", ar: "طرفية العنبر", accent: "amber" },
    { id: "graphite", en: "Graphite", ar: "غرافيت", accent: "cyan" },
    { id: "paper", en: "Paper (Light)", ar: "ورقي (فاتح)", accent: "amber" },
    { id: "high-contrast", en: "High Contrast", ar: "تباين عالٍ", accent: "sand" },
  ];

  const ACCENTS = {
    amber: "232,162,58",
    cyan: "58,199,232",
    violet: "167,139,250",
    green: "95,211,141",
    rose: "240,106,138",
    sand: "233,230,223",
  };

  const MODULE_DESCS = {
    services: { en: "Monitor and control local services from declarative .pack.json packs.", ar: "مراقبة الخدمات المحلية والتحكم بها عبر حزم .pack.json." },
    games: { en: "Steam and Epic Games library shelf with cover art and playtime.", ar: "مكتبة ألعاب Steam و Epic مع الأغلفة ووقت اللعب." },
    gpu: { en: "Live GPU load/VRAM chip and warning before starting heavy AI apps.", ar: "مؤشر حمل بطاقة الرسوميات وتنبيه قبل تشغيل تطبيقات الذكاء الثقيلة." },
    files: { en: "Instant local file search via Everything using /query.", ar: "بحث فوري عن الملفات المحلية عبر /query." },
    kinlink: { en: "Kinlink companion status tile on Home.", ar: "بطاقة حالة Kinlink في الصفحة الرئيسية." },
  };

  const wiz = {
    active: false,
    step: 0,
    aiLoading: false,
    aiInfo: null,
    pkgLoading: false,
    pkgManagers: [],
    onboardLoading: false,
    onboardDetect: null,
    onboardQuestions: null,
    onboardAnswers: {
      schemaVersion: 2,
      templateVersion: 2,
      language: "en",
      ais: ["local"],
      os: "windows",
      work: ["coding"],
      experience: "some",
      subscriptions: ["local"],
      budget: "balanced",
      privacy: "local",
      notification: "inbox",
      workspace: "create",
      layout: "projects",
      scan: "skip",
      connect: "skip",
      review: "preview",
      root: "",
    },
    onboardScan: null,
    onboardPlan: null,
    onboardPreview: null,
    onboardApply: null,
    onboardBusy: false,
    onboardError: "",
  };

  function lang() {
    return (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar") ? "ar" : "en";
  }

  function isAr() { return lang() === "ar"; }
  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function applyDirectionAndTheme() {
    const l = lang();
    document.documentElement.lang = l;
    document.documentElement.dir = l === "ar" ? "rtl" : "ltr";
    document.body.classList.toggle("rtl", l === "ar");

    const s = EL.state && EL.state.cfg && EL.state.cfg.settings;
    if (!s) return;
    const preset = (s.theme && s.theme.preset) || "amber-terminal";
    document.documentElement.dataset.theme = preset;
    const density = (s.theme && s.theme.density) || "cozy";
    document.documentElement.dataset.density = density;
    if (typeof EL.applyAccent === "function") EL.applyAccent();
  }

  function open() {
    wiz.active = true;
    wiz.step = 0;
    const s = EL.state.cfg.settings;
    if (!s.theme) s.theme = { preset: "amber-terminal", backdrop: s.backdrop || "mica", density: "cozy" };
    if (!s.updater) s.updater = { sources: {}, excludedIds: [], holds: {}, cadence: "manual" };
    if (!s.ai) s.ai = { providers: [], defaultAsk: "ollama", deepAsk: "", workspaceRoot: "", lastPlanId: "" };
    wiz.onboardAnswers.language = lang();
    if (s.ai.workspaceRoot) wiz.onboardAnswers.root = s.ai.workspaceRoot;

    const host = EL.$("#wizardHost");
    const body = EL.$("#body");
    if (body) body.hidden = true;
    if (host) host.hidden = false;
    document.body.classList.add("wizard-open");
    applyDirectionAndTheme();
    render();
  }

  function close() {
    wiz.active = false;
    const host = EL.$("#wizardHost");
    const body = EL.$("#body");
    if (host) { host.hidden = true; host.innerHTML = ""; }
    if (body) body.hidden = false;
    document.body.classList.remove("wizard-open");
    EL.render();
  }

  function loadStepData(stepId) {
    if (stepId === "ai") {
      if (!wiz.aiInfo && !wiz.aiLoading) {
        wiz.aiLoading = true;
        if (EL.PREVIEW) {
          wiz.aiLoading = false;
          wiz.aiInfo = {
            clis: [
              { id: "claude", detected: true, path: "claude.cmd" },
              { id: "codex", detected: true, path: "codex.cmd" },
              { id: "gemini", detected: true, path: "gemini.cmd" },
              { id: "agy", detected: false, path: "" },
              { id: "orca", detected: true, path: "orca.exe" },
            ],
            ollama: { available: true, models: ["qwen2.5:14b-instruct"] },
            lmStudio: { available: false },
          };
        } else {
          EL.mod("scanner", "detectAi", {});
        }
      }
      if (!wiz.onboardDetect && !wiz.onboardLoading) {
        wiz.onboardLoading = true;
        if (EL.PREVIEW) {
          wiz.onboardLoading = false;
          wiz.onboardDetect = { available: false, kind: "none", message: "AI workspace builder opens here once Kinlink's onboarding engine is installed." };
        } else {
          EL.mod("onboard", "detect", {});
        }
      }
    }
    if (stepId === "updates" && !wiz.pkgManagers.length && !wiz.pkgLoading) {
      wiz.pkgLoading = true;
      if (EL.PREVIEW) {
        wiz.pkgLoading = false;
        wiz.pkgManagers = [
          { id: "winget", name: "WinGet", detected: true },
          { id: "choco", name: "Chocolatey", detected: true },
          { id: "npm", name: "npm", detected: true },
          { id: "pnpm", name: "pnpm", detected: true },
          { id: "rustup", name: "rustup", detected: true },
          { id: "cargo", name: "Cargo", detected: true },
          { id: "uv", name: "uv", detected: true },
          { id: "scoop", name: "Scoop", detected: false },
        ];
      } else {
        EL.mod("scanner", "detectPkgManagers", {});
      }
    }
  }

  function render() {
    if (!wiz.active) return;
    const host = EL.$("#wizardHost");
    if (!host) return;
    applyDirectionAndTheme();

    const step = STEPS[wiz.step];
    loadStepData(step.id);

    const railHtml = STEPS.map((st, idx) => {
      const cls = idx === wiz.step ? "active" : idx < wiz.step ? "done" : "";
      return `<button type="button" class="wiz-step ${cls}" data-wiz-step="${idx}" aria-current="${idx === wiz.step ? "step" : "false"}">
        <span class="wiz-num">${fmtNum(idx + 1)}</span>
        <span class="wiz-lbl">${EL.esc(t(st.en, st.ar))}</span>
      </button>`;
    }).join("");

    host.innerHTML = `<div class="wiz-shell">
      <aside class="wiz-rail" aria-label="${EL.esc(t("Setup steps", "خطوات الإعداد"))}">
        <div class="wiz-brand-note">${EL.esc(t("First-run setup", "إعداد التشغيل الأول"))}</div>
        <div class="wiz-steps">${railHtml}</div>
        <button type="button" class="btn small wiz-skip-all" id="wiz-skip-all">${EL.esc(t("Skip setup", "تخطي الإعداد"))}</button>
      </aside>
      <div class="wiz-pane">
        <div class="wiz-head">
          <div class="wiz-kicker">${EL.esc(t(`Step ${fmtNum(wiz.step + 1)} of ${fmtNum(STEPS.length)}`, `الخطوة ${fmtNum(wiz.step + 1)} من ${fmtNum(STEPS.length)}`))}</div>
          <h1 class="wiz-title">${EL.esc(stepTitle(step.id))}</h1>
          <p class="wiz-sub">${EL.esc(stepSub(step.id))}</p>
        </div>
        <div class="wiz-body" id="wiz-body">${renderStepBody(step.id)}</div>
        <footer class="wiz-foot">
          <button type="button" class="btn" id="wiz-back" ${wiz.step === 0 ? "disabled" : ""}>${EL.esc(t("Back", "رجوع"))}</button>
          <span class="spacer"></span>
          ${wiz.step < STEPS.length - 1 ? `<button type="button" class="btn" id="wiz-skip">${EL.esc(t("Skip", "تخطي"))}</button>` : ""}
          ${wiz.step < STEPS.length - 1
            ? `<button type="button" class="btn primary" id="wiz-next">${EL.esc(t("Next", "التالي"))}</button>`
            : `<button type="button" class="btn primary" id="wiz-finish">${EL.esc(t("Finish & launch", "إنهاء وتشغيل"))}</button>`}
        </footer>
      </div>
    </div>`;

    bindEvents(host, step.id);
  }

  function stepTitle(id) {
    return {
      language: t("Choose your language", "اختر لغتك"),
      look: t("Pick your look", "اختر المظهر"),
      hotkeys: t("Set your hotkeys", "ضبط الاختصارات"),
      scanner: t("Find your programs", "البحث عن برامجك"),
      desktop: t("Keep your desktop clean", "الحفاظ على نظافة سطح المكتب"),
      ai: t("AI connections & workspace", "اتصالات الذكاء ومساحة العمل"),
      updates: t("Updates & Windows Update preview", "التحديثات ومعاينة تحديث Windows"),
      modules: t("Choose modules", "اختيار الوحدات"),
      review: t("Review & apply", "المراجعة والتطبيق"),
    }[id] || "";
  }

  function stepSub(id) {
    return {
      language: t("You can switch between English and Arabic at any time in Settings.", "يمكنك التبديل بين الإنجليزية والعربية في أي وقت من الإعدادات."),
      look: t("Every change previews live. Pick the contrast and material that fits your screen.", "تظهر كل التغييرات مباشرة. اختر التباين والخامة المناسبة لشاشتك."),
      hotkeys: t("Global shortcuts summon the launcher or open quick note capture from anywhere.", "تستدعي الاختصارات العامة المشغّل أو الملاحظات السريعة من أي مكان."),
      scanner: t("Results are auto-categorized and unchecked by default, except recently opened Start Menu apps.", "النتائج مصنّفة تلقائياً وغير محددة مسبقاً باستثناء تطبيقات قائمة ابدأ المفتوحة حديثاً."),
      desktop: t("Move shortcuts into a tidy folder instead of deleting them, and watch for installer clutter.", "نقل الاختصارات إلى مجلد منظم دون حذفها، ومراقبة الاختصارات الجديدة."),
      ai: t("Detects local AI CLIs and servers without running them, plus optional workspace generation.", "يكتشف أدوات وخوادم الذكاء المحلية دون تشغيلها، مع منشئ مساحة العمل الاختياري."),
      updates: t("Preview discovered package managers. Windows Update stays untouched in Stage S2.", "معاينة مديري الحزم المكتشفين. تبقى إعدادات تحديث Windows كما هي في هذه المرحلة."),
      modules: t("Switch built-in modules on or off. Core launcher features stay active.", "تفعيل أو تعطيل الوحدات المدمجة. تبقى الميزات الأساسية مفعّلة."),
      review: t("Confirm your choices below. Selected programs will be added to your catalog.", "راجع اختياراتك أدناه. ستتم إضافة البرامج المحددة إلى فهرسك."),
    }[id] || "";
  }

  function renderStepBody(id) {
    const { esc } = EL;
    const s = EL.state.cfg.settings;

    if (id === "language") {
      const cur = lang();
      return `<div class="wiz-cards2">
        <button type="button" class="wiz-choice ${cur === "en" ? "on" : ""}" data-wiz-lang="en">
          <b>English</b>
          <small>Left-to-right · Standard Western digits 0–9</small>
        </button>
        <button type="button" class="wiz-choice ${cur === "ar" ? "on" : ""}" data-wiz-lang="ar">
          <b>العربية</b>
          <small>من اليمين إلى اليسار (RTL) · أرقام قياسية 0–9</small>
        </button>
      </div>`;
    }

    if (id === "look") {
      const preset = (s.theme && s.theme.preset) || "amber-terminal";
      const density = (s.theme && s.theme.density) || "cozy";
      return `<div class="wiz-section">
        <div class="setgroup">${esc(t("Theme preset", "نمط السمة"))}</div>
        <div class="wiz-cards4">
          ${THEME_PRESETS.map((p) => `<button type="button" class="wiz-choice ${preset === p.id ? "on" : ""}" data-wiz-preset="${p.id}">
            <b>${esc(t(p.en, p.ar))}</b>
          </button>`).join("")}
        </div>
        <div class="set"><div class="lbl"><b>${esc(t("Accent colour", "اللون المميز"))}</b></div>
          <div class="swatches">${Object.keys(ACCENTS).map((k) =>
            `<button type="button" class="swatch ${s.accent === k ? "on" : ""}" data-wiz-acc="${k}" aria-label="${esc(k)}" style="background:rgb(${ACCENTS[k]})"></button>`
          ).join("")}</div></div>
        <div class="set"><div class="lbl"><b>${esc(t("Window material", "خامة النافذة"))}</b><small>${esc(t("Mica and Acrylic tint from your desktop wallpaper on Windows 11.", "تأثير Mica و Acrylic يعكس خلفية سطح المكتب في Windows 11."))}</small></div>
          <div class="seg"><button type="button" data-wiz-bd="mica" class="${s.backdrop === "mica" ? "on" : ""}">Mica</button><button type="button" data-wiz-bd="acrylic" class="${s.backdrop === "acrylic" ? "on" : ""}">Acrylic</button><button type="button" data-wiz-bd="solid" class="${s.backdrop === "solid" ? "on" : ""}">${esc(t("Solid", "داكن صلب"))}</button></div></div>
        <div class="set"><div class="lbl"><b>${esc(t("Layout", "تخطيط العرض"))}</b></div>
          <div class="seg"><button type="button" data-wiz-view="grid" class="${s.view === "grid" ? "on" : ""}">${esc(t("Cards", "بطاقات"))}</button><button type="button" data-wiz-view="list" class="${s.view === "list" ? "on" : ""}">${esc(t("List", "قائمة"))}</button></div></div>
        <div class="set"><div class="lbl"><b>${esc(t("Density", "كثافة العناصر"))}</b></div>
          <div class="seg">
            <button type="button" data-wiz-den="compact" class="${density === "compact" ? "on" : ""}">${esc(t("Compact", "مكثف"))}</button>
            <button type="button" data-wiz-den="cozy" class="${density === "cozy" ? "on" : ""}">${esc(t("Cozy", "متوازن"))}</button>
            <button type="button" data-wiz-den="comfortable" class="${density === "comfortable" ? "on" : ""}">${esc(t("Comfortable", "مريح"))}</button>
          </div></div>
      </div>`;
    }

    if (id === "hotkeys") {
      const hkStatus = EL.state.hotkeyStatus === "ok"
        ? `<span class="status-ok">● ${esc(t("registered", "مسجّل"))}</span>`
        : EL.state.hotkeyStatus === "in-use"
          ? `<span class="status-bad">● ${esc(t("in use by another app", "مستخدم من تطبيق آخر"))}</span>`
          : EL.state.hotkeyStatus === "invalid"
            ? `<span class="status-bad">● ${esc(t("invalid", "غير صالح"))}</span>` : "";
      const capStatus = EL.state.captureStatus === "ok"
        ? `<span class="status-ok">● ${esc(t("registered", "مسجّل"))}</span>`
        : EL.state.captureStatus === "in-use"
          ? `<span class="status-bad">● ${esc(t("in use by another app", "مستخدم من تطبيق آخر"))}</span>` : "";
      return `<div class="wiz-section">
        <div class="set"><div class="lbl"><b>${esc(t("Summon launcher", "استدعاء المشغّل"))}</b><small>${esc(t("Click and press a modifier + key.", "انقر ثم اضغط مفتاح تعديل + حرف."))} ${hkStatus}</small></div>
          <button type="button" class="btn hk" id="wiz-hk">${esc(EL.fmtHotkey ? EL.fmtHotkey(s.hotkey) : s.hotkey)}</button></div>
        <div class="set"><div class="lbl"><b>${esc(t("Quick capture note", "التقاط ملاحظة سريعة"))}</b><small>${esc(t("Opens note capture from anywhere.", "يفتح التقاط الملاحظات من أي مكان."))} ${capStatus}</small></div>
          <button type="button" class="btn hk" id="wiz-hk2">${esc(EL.fmtHotkey ? EL.fmtHotkey(s.captureHotkey) : s.captureHotkey)}</button></div>
        <div class="set"><div class="lbl"><b>${esc(t("Close after launching", "الإغلاق بعد التشغيل"))}</b><small>${esc(t("Hides the launcher after starting an app.", "يخفي المشغّل مباشرة بعد فتح التطبيق."))}</small></div>
          <button type="button" class="switch ${s.closeAfterLaunch ? "on" : ""}" data-wiz-sw="closeAfterLaunch" role="switch" aria-checked="${!!s.closeAfterLaunch}"></button></div>
      </div>`;
    }

    if (id === "scanner") {
      return `<div id="wiz-scanner-slot"></div>`;
    }

    if (id === "desktop") {
      const deskCount = EL.state.deskCount || 0;
      return `<div class="wiz-section">
        <div class="set"><div class="lbl"><b>${esc(t("Tidy folder", "مجلد التنظيم"))}</b><small>${esc(s.tidyFolder || "%LOCALAPPDATA%\\Elauncher\\Shortcuts")}</small></div>
          <button type="button" class="btn" id="wiz-pick-tidy">${esc(t("Change…", "تغيير…"))}</button></div>
        <div class="set"><div class="lbl"><b>${esc(t("Watch desktop for new shortcuts", "مراقبة الاختصارات الجديدة على سطح المكتب"))}</b><small>${esc(t(`${fmtNum(deskCount)} shortcut(s) currently on your desktop.`, `يوجد حالياً ${fmtNum(deskCount)} اختصار على سطح المكتب.`))}</small></div>
          <button type="button" class="switch ${s.watchDesktop ? "on" : ""}" data-wiz-sw="watchDesktop" role="switch" aria-checked="${!!s.watchDesktop}"></button></div>
        <div class="set"><div class="lbl"><b>${esc(t("Auto-tidy new shortcuts", "تنظيم الاختصارات الجديدة تلقائياً"))}</b><small>${esc(t("Moves installer shortcuts into Inbox automatically (always undoable).", "ينقل اختصارات المثبّتات إلى الوارد تلقائياً (قابل للتراجع دائماً)."))}</small></div>
          <button type="button" class="switch ${s.autoTidy ? "on" : ""}" data-wiz-sw="autoTidy" role="switch" aria-checked="${!!s.autoTidy}"></button></div>
        <div class="set"><div class="lbl"><b>${esc(t("Desktop icons", "أيقونات سطح المكتب"))}</b><small>${esc(t("Toggle Windows desktop icon visibility.", "إظهار أو إخفاء أيقونات سطح المكتب."))}</small></div>
          <button type="button" class="btn" id="wiz-icons">${esc(EL.state.iconsVisible ? t("Hide icons", "إخفاء الأيقونات") : t("Show icons", "إظهار الأيقونات"))}</button></div>
      </div>`;
    }

    if (id === "ai") {
      return renderAiAndOnboardStep();
    }

    if (id === "updates") {
      const upd = s.updater || { sources: {}, cadence: "weekly" };
      const cadence = upd.cadence || "weekly";
      return `<div class="wiz-section">
        <div class="setgroup">${esc(t("Package manager sources (preview)", "مديرو الحزم المكتشفون (معاينة)"))}</div>
        ${wiz.pkgLoading ? `<div class="hint">${esc(t("Detecting package managers…", "جارٍ اكتشاف مديري الحزم…"))}</div>` : ""}
        <div class="wiz-chips">
          ${wiz.pkgManagers.map((m) => {
            const on = upd.sources && upd.sources[m.id] !== undefined ? !!upd.sources[m.id] : m.detected;
            return `<label class="wiz-pill ${m.detected ? "det" : ""}">
              <input type="checkbox" data-wiz-pkg="${esc(m.id)}" ${on ? "checked" : ""} ${m.detected ? "" : "disabled"}>
              <span>${esc(m.name)}</span>
              <small>${esc(m.detected ? t("detected", "مكتشف") : t("not found", "غير موجود"))}</small>
            </label>`;
          }).join("")}
        </div>
        <div class="set"><div class="lbl"><b>${esc(t("Update check cadence", "وتيرة فحص التحديثات"))}</b><small>${esc(t("Background checks are list-only (no automatic installs).", "الفحص الخلفي للقائمة فقط دون تثبيت تلقائي."))}</small></div>
          <div class="seg">
            <button type="button" data-wiz-cad="manual" class="${cadence === "manual" ? "on" : ""}">${esc(t("Manual", "يدوي"))}</button>
            <button type="button" data-wiz-cad="daily" class="${cadence === "daily" ? "on" : ""}">${esc(t("Daily", "يومي"))}</button>
            <button type="button" data-wiz-cad="weekly" class="${cadence === "weekly" ? "on" : ""}">${esc(t("Weekly", "أسبوعي"))}</button>
          </div></div>
        <div class="wiz-card-info">
          <b>${esc(t("Windows Update Shield (preview)", "درع تحديث Windows (معاينة)"))}</b>
          <p>${esc(t("Default: leave Windows Update settings as-is. Full Manual-Only Lock and revert controls arrive in Stage S3 and never alter Windows Update without an explicit click and UAC prompt.", "الافتراضي: ترك إعدادات تحديث Windows كما هي. ستصل أدوات القفل اليدوي والاستعادة في المرحلة S3 ولن تعدّل النظام دون موافقتك الصريحة."))}</p>
        </div>
      </div>`;
    }

    if (id === "modules") {
      const mods = (EL.state.modules || []).filter((m) => m.optional);
      return `<div class="wiz-section">
        ${mods.map((m) => {
          const desc = MODULE_DESCS[m.id] || { en: m.state, ar: m.state };
          return `<div class="set">
            <div class="lbl"><b>${esc(m.name)}</b><small>${esc(t(desc.en, desc.ar))}</small></div>
            <button type="button" class="switch ${m.enabled ? "on" : ""}" data-wiz-mod="${esc(m.id)}" role="switch" aria-checked="${!!m.enabled}"></button>
          </div>`;
        }).join("")}
      </div>`;
    }

    if (id === "review") {
      const selectedProgs = EL.views.scanner ? EL.views.scanner.getSelectedItems() : [];
      const enabledMods = (EL.state.modules || []).filter((m) => m.enabled).map((m) => m.name);
      return `<div class="wiz-section">
        <div class="set"><div class="lbl"><b>${esc(t("Language", "اللغة"))}</b></div><span>${isAr() ? "العربية (RTL)" : "English"}</span></div>
        <div class="set"><div class="lbl"><b>${esc(t("Theme & material", "السمة والخامة"))}</b></div><span>${esc((s.theme && s.theme.preset) || "amber-terminal")} · ${esc(s.accent)} · ${esc(s.backdrop)}</span></div>
        <div class="set"><div class="lbl"><b>${esc(t("Hotkeys", "الاختصارات"))}</b></div><span><code>${esc(s.hotkey)}</code> · <code>${esc(s.captureHotkey)}</code></span></div>
        <div class="set"><div class="lbl"><b>${esc(t("Programs to add", "البرامج المحددة للإضافة"))}</b></div><span>${fmtNum(selectedProgs.length)}</span></div>
        <div class="set"><div class="lbl"><b>${esc(t("Desktop tidy folder", "مجلد تنظيم سطح المكتب"))}</b></div><span><code>${esc(s.tidyFolder || "%LOCALAPPDATA%\\Elauncher\\Shortcuts")}</code></span></div>
        <div class="set"><div class="lbl"><b>${esc(t("AI workspace", "مساحة عمل الذكاء"))}</b></div><span>${esc(s.ai && s.ai.workspaceRoot ? s.ai.workspaceRoot : t("Not created (optional)", "غير منشأة (اختياري)"))}</span></div>
        <div class="set"><div class="lbl"><b>${esc(t("Active modules", "الوحدات المفعّلة"))}</b></div><span>${esc(enabledMods.join(", "))}</span></div>
      </div>`;
    }

    return "";
  }

  function renderAiAndOnboardStep() {
    const { esc } = EL;
    const s = EL.state.cfg.settings;
    const ai = wiz.aiInfo;
    const ob = wiz.onboardDetect;

    let html = `<div class="wiz-section">
      <div class="setgroup">${esc(t("Detected AI tools (read-only PATH check)", "أدوات الذكاء المكتشفة (فحص PATH دون تشغيل)"))}</div>`;

    if (wiz.aiLoading || !ai) {
      html += `<div class="hint">${esc(t("Checking PATH and local AI endpoints…", "جارٍ فحص PATH والخوادم المحلية…"))}</div>`;
    } else {
      const detectedClis = (ai.clis || []).filter((c) => c.detected);
      html += `<div class="wiz-chips">
        ${(ai.clis || []).map((c) => `<span class="chip ${c.detected ? "ok" : "dim"}">${esc(c.id)}${c.detected ? " ✓" : ""}</span>`).join("")}
        <span class="chip ${ai.ollama && ai.ollama.available ? "ok" : "dim"}">Ollama ${ai.ollama && ai.ollama.available ? `✓ (${fmtNum((ai.ollama.models || []).length)})` : "off"}</span>
        <span class="chip ${ai.lmStudio && ai.lmStudio.available ? "ok" : "dim"}">LM Studio ${ai.lmStudio && ai.lmStudio.available ? "✓" : "off"}</span>
      </div>`;
      html += `<div class="set"><div class="lbl"><b>${esc(t("Default Ask AI provider", "المزود الافتراضي لـ Ask AI"))}</b><small>${esc(t(`${fmtNum(detectedClis.length)} CLI(s) found on PATH.`, `تم العثور على ${fmtNum(detectedClis.length)} أداة في PATH.`))}</small></div>
        <select class="in" id="wiz-ask-def" style="width:auto;min-width:180px">
          ${(EL.state.askProviders || [{ id: "ollama", name: "Local (Ollama)" }]).map((p) =>
            `<option value="${esc(p.id)}" ${(s.askBackend || "ollama") === p.id ? "selected" : ""}>${esc(p.name)}</option>`
          ).join("")}
        </select></div>`;
    }

    html += `<div class="setgroup">${esc(t("AI Workspace Builder (kinlink-onboard)", "منشئ مساحة عمل الذكاء (kinlink-onboard)"))}</div>`;

    if (wiz.onboardLoading || !ob) {
      html += `<div class="hint">${esc(t("Checking for onboarding engine…", "جارٍ التحقق من محرك الإعداد…"))}</div>`;
    } else if (!ob.available) {
      html += `<div class="wiz-card-info" id="wiz-onboard-unavailable">
        <b>${esc(t("AI workspace builder not available yet", "منشئ مساحة عمل الذكاء غير متوفر حالياً"))}</b>
        <p>${esc(t("AI workspace builder opens here once Kinlink's onboarding engine is installed. You can continue setup smoothly without it.", "يفتح منشئ مساحة عمل الذكاء هنا بمجرد تثبيت محرك Kinlink للإعداد. يمكنك متابعة باقي خطوات الإعداد بسلاسة."))}</p>
      </div>`;
    } else {
      html += renderOnboardEngineFlow();
    }

    html += `</div>`;
    return html;
  }

  function renderOnboardEngineFlow() {
    const { esc } = EL;
    const ans = wiz.onboardAnswers;
    let html = `<div class="wiz-onboard-box">`;
    if (wiz.onboardError) html += `<div class="sc-error">${esc(wiz.onboardError)}</div>`;

    if (!wiz.onboardQuestions) {
      html += `<div class="set"><div class="lbl"><b>${esc(t("Onboarding engine ready", "محرك الإعداد جاهز"))}</b><small>${esc(wiz.onboardDetect.executablePath || "")}</small></div>
        <button type="button" class="btn primary" id="wiz-ob-load" ${wiz.onboardBusy ? "disabled" : ""}>${esc(wiz.onboardBusy ? t("Loading…", "جارٍ التحميل…") : t("Load workspace questions", "تحميل أسئلة مساحة العمل"))}</button></div>`;
    } else {
      const qs = wiz.onboardQuestions.questions || [];
      html += `<label class="f"><span>${esc(t("WORKSPACE ROOT FOLDER", "مجلد جذر مساحة العمل"))}</span>
        <div class="pathrow"><input class="in" id="wiz-ob-root" value="${esc(ans.root || "")}" placeholder="C:\\Workspaces\\my-ai-workspace">
        <button type="button" class="btn" id="wiz-ob-pick-root">${esc(t("Browse…", "استعراض…"))}</button></div></label>`;

      for (const q of qs.filter((x) => x.id !== "language")) {
        const label = isAr() ? (q.ar || q.en) : q.en;
        const val = ans[q.id];
        html += `<div class="wiz-q">
          <div class="wiz-q-lbl">${esc(label)}</div>
          <div class="wiz-q-opts">
            ${(q.choices || []).map((c) => {
              const on = q.multiple ? Array.isArray(val) && val.includes(c) : val === c;
              return `<button type="button" class="pchip small ${on ? "on" : ""}" data-ob-q="${esc(q.id)}" data-ob-c="${esc(c)}" data-ob-m="${q.multiple ? "1" : "0"}">${esc(c)}</button>`;
            }).join("")}
          </div>
        </div>`;
      }

      if (ans.budget === "strict") {
        html += `<label class="f"><span>${esc(t("DAILY TOKEN LIMIT (STRICT BUDGET)", "الحد اليومي للرموز"))}</span>
          <input class="in" id="wiz-ob-limit" type="number" min="1000" value="${fmtNum(ans.dailyLimit || 50000)}"></label>`;
      }

      html += `<div class="wiz-ob-actions">
        <button type="button" class="btn" id="wiz-ob-scan" ${wiz.onboardBusy || !ans.root ? "disabled" : ""}>${esc(t("Optional: scan root", "اختياري: فحص المجلد"))}</button>
        <button type="button" class="btn primary" id="wiz-ob-plan" ${wiz.onboardBusy || !ans.root ? "disabled" : ""}>${esc(t("Preview plan", "معاينة الخطة"))}</button>
      </div>`;

      if (wiz.onboardScan && Array.isArray(wiz.onboardScan.findings)) {
        html += `<div class="setgroup">${esc(t(`Scan findings (${fmtNum(wiz.onboardScan.findings.length)})`, `نتائج الفحص (${fmtNum(wiz.onboardScan.findings.length)})`))}</div>
          <div class="checks tall" style="display:block">${wiz.onboardScan.findings.map((f) =>
            `<div><code>${esc(f.path)}</code> — <span class="muted">${esc(f.reason)}</span></div>`
          ).join("") || esc(t("No findings.", "لا توجد نتائج."))}</div>`;
      }

      if (wiz.onboardPlan) {
        const files = wiz.onboardPlan.files || [];
        const conflicts = wiz.onboardPlan.conflicts || [];
        html += `<div class="setgroup">${esc(t(`Plan preview · ${fmtNum(files.length)} file(s)`, `معاينة الخطة · ${fmtNum(files.length)} ملف`))}</div>
          <div class="hint">${esc(t("Digest", "البصمة"))}: <code>${esc((wiz.onboardPlan.digest || "").slice(0, 16))}</code> · ${esc(t("Conflicts", "التعارضات"))}: ${fmtNum(conflicts.length)}</div>
          <div class="wiz-ob-actions">
            <button type="button" class="btn primary" id="wiz-ob-apply" ${wiz.onboardBusy ? "disabled" : ""}>${esc(t("Apply workspace plan", "تطبيق خطة مساحة العمل"))}</button>
          </div>`;
      }

      if (wiz.onboardApply) {
        html += `<div class="wiz-card-info"><b class="status-ok">${esc(t("Workspace applied", "تم تطبيق مساحة العمل"))}</b>
          <p>${esc(t("Rollback ID", "معرّف التراجع"))}: <code>${esc(wiz.onboardApply.rollbackId || "")}</code></p></div>`;
      }
    }

    html += `</div>`;
    return html;
  }

  function bindEvents(host, stepId) {
    const cfgSettings = () => EL.state.cfg.settings;

    host.querySelectorAll("[data-wiz-step]").forEach((b) => {
      b.onclick = () => { wiz.step = +b.dataset.wizStep; render(); };
    });

    const back = host.querySelector("#wiz-back");
    if (back) back.onclick = () => { if (wiz.step > 0) { wiz.step--; render(); } };

    const skip = host.querySelector("#wiz-skip");
    if (skip) skip.onclick = () => { if (wiz.step < STEPS.length - 1) { wiz.step++; render(); } };

    const next = host.querySelector("#wiz-next");
    if (next) next.onclick = () => { if (wiz.step < STEPS.length - 1) { wiz.step++; render(); } };

    const skipAll = host.querySelector("#wiz-skip-all");
    if (skipAll) skipAll.onclick = () => finishSetup(false);

    const finish = host.querySelector("#wiz-finish");
    if (finish) finish.onclick = () => finishSetup(true);

    if (stepId === "language") {
      host.querySelectorAll("[data-wiz-lang]").forEach((b) => {
        b.onclick = () => {
          const s = cfgSettings();
          const l = b.dataset.wizLang;
          s.language = l;
          wiz.onboardAnswers.language = l;
          EL.commit();
          render();
        };
      });
    }

    if (stepId === "look") {
      host.querySelectorAll("[data-wiz-preset]").forEach((b) => {
        b.onclick = () => {
          const s = cfgSettings();
          const p = THEME_PRESETS.find((x) => x.id === b.dataset.wizPreset);
          s.theme = s.theme || {};
          s.theme.preset = b.dataset.wizPreset;
          if (p && p.accent) s.accent = p.accent;
          EL.commit();
          render();
        };
      });
      host.querySelectorAll("[data-wiz-acc]").forEach((b) => {
        b.onclick = () => { cfgSettings().accent = b.dataset.wizAcc; EL.commit(); render(); };
      });
      host.querySelectorAll("[data-wiz-bd]").forEach((b) => {
        b.onclick = () => {
          const s = cfgSettings();
          s.backdrop = b.dataset.wizBd;
          if (s.theme) s.theme.backdrop = s.backdrop;
          EL.commit();
          render();
        };
      });
      host.querySelectorAll("[data-wiz-view]").forEach((b) => {
        b.onclick = () => { cfgSettings().view = b.dataset.wizView; EL.commit(); render(); };
      });
      host.querySelectorAll("[data-wiz-den]").forEach((b) => {
        b.onclick = () => {
          const s = cfgSettings();
          s.theme = s.theme || {};
          s.theme.density = b.dataset.wizDen;
          s.compact = b.dataset.wizDen === "compact";
          EL.commit();
          render();
        };
      });
    }

    if (stepId === "hotkeys") {
      const hk = host.querySelector("#wiz-hk");
      const hk2 = host.querySelector("#wiz-hk2");
      if (hk) hk.onclick = () => startWizHotkey("hotkey", hk);
      if (hk2) hk2.onclick = () => startWizHotkey("captureHotkey", hk2);
    }

    if (stepId === "scanner") {
      const slot = host.querySelector("#wiz-scanner-slot");
      if (slot && EL.views.scanner) {
        EL.views.scanner.mountInWizard(slot, () => {
          const currentSlot = EL.$("#wiz-scanner-slot");
          if (currentSlot && wiz.active && STEPS[wiz.step].id === "scanner") {
            EL.views.scanner.mountInWizard(currentSlot, arguments.callee);
          }
        });
      }
    }

    if (stepId === "desktop") {
      const pickTidy = host.querySelector("#wiz-pick-tidy");
      if (pickTidy) pickTidy.onclick = () => EL.send("pickTidyFolder");
      const icons = host.querySelector("#wiz-icons");
      if (icons) icons.onclick = () => {
        if (EL.PREVIEW) { EL.state.iconsVisible = !EL.state.iconsVisible; render(); }
        else EL.send("toggleDesktopIcons");
      };
    }

    if (stepId === "ai") {
      const askDef = host.querySelector("#wiz-ask-def");
      if (askDef) askDef.onchange = (e) => {
        const s = cfgSettings();
        s.askBackend = e.target.value;
        s.ai = s.ai || {};
        s.ai.defaultAsk = e.target.value;
        EL.commit();
      };
      wireOnboardEvents(host);
    }

    if (stepId === "updates") {
      host.querySelectorAll("[data-wiz-pkg]").forEach((chk) => {
        chk.onchange = () => {
          const s = cfgSettings();
          s.updater = s.updater || { sources: {}, excludedIds: [], holds: {}, cadence: "manual" };
          s.updater.sources[chk.dataset.wizPkg] = chk.checked;
          EL.commit();
        };
      });
      host.querySelectorAll("[data-wiz-cad]").forEach((b) => {
        b.onclick = () => {
          const s = cfgSettings();
          s.updater = s.updater || { sources: {}, excludedIds: [], holds: {}, cadence: "manual" };
          s.updater.cadence = b.dataset.wizCad;
          EL.commit();
          render();
        };
      });
    }

    if (stepId === "modules") {
      host.querySelectorAll("[data-wiz-mod]").forEach((b) => {
        b.onclick = () => {
          const id = b.dataset.wizMod;
          const m = (EL.state.modules || []).find((x) => x.id === id);
          if (!m) return;
          const on = !m.enabled;
          m.enabled = on;
          if (!EL.PREVIEW) EL.send("setModuleEnabled", { id, enabled: on });
          render();
        };
      });
    }

    host.querySelectorAll("[data-wiz-sw]").forEach((b) => {
      b.onclick = () => {
        const s = cfgSettings();
        const k = b.dataset.wizSw;
        s[k] = !s[k];
        EL.commit();
        render();
      };
    });
  }

  function startWizHotkey(which, btn) {
    EL.state.capturing = which === "captureHotkey" ? "capture" : true;
    EL.state.onHotkeyCaptured = () => {
      EL.state.onHotkeyCaptured = null;
      if (wiz.active) render();
    };
    btn.classList.add("cap");
    btn.textContent = t("press the keys…", "اضغط المفاتيح…");
  }

  function wireOnboardEvents(host) {
    const obLoad = host.querySelector("#wiz-ob-load");
    if (obLoad) obLoad.onclick = () => {
      wiz.onboardBusy = true; wiz.onboardError = ""; render();
      EL.mod("onboard", "questions", {});
    };

    const rootInp = host.querySelector("#wiz-ob-root");
    if (rootInp) rootInp.oninput = (e) => { wiz.onboardAnswers.root = e.target.value; };

    const pickRoot = host.querySelector("#wiz-ob-pick-root");
    if (pickRoot) pickRoot.onclick = () => {
      EL.send("pickFolderPath", { target: "onboardRoot", title: t("Choose AI workspace folder", "اختر مجلد مساحة عمل الذكاء") });
    };

    const limInp = host.querySelector("#wiz-ob-limit");
    if (limInp) limInp.oninput = (e) => { wiz.onboardAnswers.dailyLimit = parseInt(e.target.value, 10) || 50000; };

    host.querySelectorAll("[data-ob-q]").forEach((b) => {
      b.onclick = () => {
        const qid = b.dataset.obQ, choice = b.dataset.obC, mult = b.dataset.obM === "1";
        if (mult) {
          const arr = Array.isArray(wiz.onboardAnswers[qid]) ? wiz.onboardAnswers[qid].slice() : [];
          const idx = arr.indexOf(choice);
          if (idx >= 0) { if (arr.length > 1) arr.splice(idx, 1); }
          else arr.push(choice);
          wiz.onboardAnswers[qid] = arr;
        } else {
          wiz.onboardAnswers[qid] = choice;
        }
        render();
      };
    });

    const scanBtn = host.querySelector("#wiz-ob-scan");
    if (scanBtn) scanBtn.onclick = () => {
      wiz.onboardBusy = true; wiz.onboardError = ""; render();
      EL.mod("onboard", "scan", { path: wiz.onboardAnswers.root, pathTools: false });
    };

    const planBtn = host.querySelector("#wiz-ob-plan");
    if (planBtn) planBtn.onclick = () => {
      wiz.onboardBusy = true; wiz.onboardError = ""; render();
      EL.mod("onboard", "plan", { answers: wiz.onboardAnswers });
    };

    const applyBtn = host.querySelector("#wiz-ob-apply");
    if (applyBtn) applyBtn.onclick = () => {
      if (!wiz.onboardPlan) return;
      wiz.onboardBusy = true; wiz.onboardError = ""; render();
      EL.mod("onboard", "apply", { plan: wiz.onboardPlan });
    };
  }

  function finishSetup(addSelectedPrograms) {
    const s = EL.state.cfg.settings;
    s.setupDone = true;

    if (addSelectedPrograms && EL.views.scanner) {
      const items = EL.views.scanner.getSelectedItems();
      if (items.length && !EL.PREVIEW) {
        EL.mod("scanner", "addSelected", { items });
      }
    }

    EL.commit();
    close();
    EL.toast(t("Setup complete", "اكتمل الإعداد"));
  }

  function onOnboardMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;
    wiz.onboardLoading = false;
    wiz.onboardBusy = false;

    if (data.error) {
      wiz.onboardError = data.error;
      if (wiz.active) render();
      return;
    }

    if (data.event === "detected") {
      wiz.onboardDetect = data;
      if (wiz.active) render();
      return;
    }
    if (data.event === "questions") {
      wiz.onboardQuestions = data.payload;
      if (data.payload && data.payload.schemaVersion) wiz.onboardAnswers.schemaVersion = data.payload.schemaVersion;
      if (data.payload && data.payload.templateVersion) wiz.onboardAnswers.templateVersion = data.payload.templateVersion;
      if (wiz.active) render();
      return;
    }
    if (data.event === "scan") {
      wiz.onboardScan = data.payload;
      if (wiz.active) render();
      return;
    }
    if (data.event === "plan") {
      wiz.onboardPlan = data.payload;
      if (wiz.active) render();
      return;
    }
    if (data.event === "applied") {
      wiz.onboardApply = data.payload;
      if (wiz.active) render();
      return;
    }
  }

  function onScannerExtraMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;
    if (data.event === "aiDetected") {
      wiz.aiLoading = false;
      wiz.aiInfo = data;
      if (wiz.active && STEPS[wiz.step].id === "ai") render();
    } else if (data.event === "pkgManagers") {
      wiz.pkgLoading = false;
      wiz.pkgManagers = data.sources || [];
      if (wiz.active && STEPS[wiz.step].id === "updates") render();
    }
  }

  function onFolderPicked(path) {
    if (!path) return;
    wiz.onboardAnswers.root = path;
    if (wiz.active) render();
  }

  EL.views.wizard = {
    open,
    close,
    refresh: () => { if (wiz.active) render(); },
    isActive: () => wiz.active,
    applyDirectionAndTheme,
    onOnboardMessage,
    onScannerExtraMessage,
    onFolderPicked,
  };
})();
