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
    kinlink: { en: "Live Kinlink tile on Home: who is online and what is waiting for you.", ar: "بطاقة Kinlink حية في الصفحة الرئيسية: من المتصل وما ينتظرك." },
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
      ais: ["local"],
      work: ["coding"],
      experience: "some",
      subscriptions: ["local"],
      budget: "balanced",
      privacy: "local",
      notification: "inbox",
      workspace: "create",
      layout: "projects",
      scan: "skip",
      dailyLimit: "50000",
      root: "",
    },
    onboardProblems: {},
    onboardScan: null,
    onboardPlan: null,
    onboardApply: null,
    onboardHealth: null,
    onboardUndone: null,
    onboardBusy: "",      // the running step, or empty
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
    if (s.ai.workspaceRoot) wiz.onboardAnswers.root = s.ai.workspaceRoot;
    // Kinlink may have been installed since the last look.
    if (wiz.onboardDetect && !wiz.onboardDetect.available) wiz.onboardDetect = null;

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
    const oldBody = host.querySelector("#wiz-body");
    const scroll = oldBody && oldBody.dataset.step === step.id ? oldBody.scrollTop : 0;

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
        <div class="wiz-body" id="wiz-body" data-step="${step.id}">${renderStepBody(step.id)}</div>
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
    host.querySelector("#wiz-body").scrollTop = scroll;
  }

  function stepTitle(id) {
    return {
      language: t("Choose your language", "اختر لغتك"),
      look: t("Pick your look", "اختر المظهر"),
      hotkeys: t("Set your hotkeys", "ضبط الاختصارات"),
      scanner: t("Find your programs", "البحث عن برامجك"),
      desktop: t("Keep your desktop clean", "الحفاظ على نظافة سطح المكتب"),
      ai: t("AI connections & workspace", "اتصالات الذكاء ومساحة العمل"),
      updates: t("Updates for your programs", "تحديثات برامجك"),
      modules: t("Choose modules", "اختيار الوحدات"),
      review: t("Review & apply", "المراجعة والتطبيق"),
    }[id] || "";
  }

  function stepSub(id) {
    return {
      language: t("You can switch between English and Arabic at any time in Settings.", "يمكنك التبديل بين الإنجليزية والعربية في أي وقت من الإعدادات."),
      look: t("Every change previews live. Pick the contrast and material that fits your screen.", "تظهر كل التغييرات مباشرة. اختر التباين والخامة المناسبة لشاشتك."),
      hotkeys: t("Global shortcuts summon the launcher or open quick note capture from anywhere.", "تستدعي الاختصارات العامة المشغّل أو الملاحظات السريعة من أي مكان."),
      scanner: t("This is what is installed on this PC, sorted. The usual programs are ticked. Change what you like, then add them.", "هذا ما هو مثبّت على هذا الجهاز، مصنّفاً. البرامج المعتادة محددة. غيّر ما تريد ثم أضفها."),
      desktop: t("Move shortcuts into a tidy folder instead of deleting them, and watch for installer clutter.", "نقل الاختصارات إلى مجلد منظم دون حذفها، ومراقبة الاختصارات الجديدة."),
      ai: t("Detects local AI CLIs and servers without running them, plus optional workspace generation.", "يكتشف أدوات وخوادم الذكاء المحلية دون تشغيلها، مع منشئ مساحة العمل الاختياري."),
      updates: t("Choose where Elauncher looks for updates of your programs. It never installs them by itself.", "اختر أين يبحث Elauncher عن تحديثات برامجك. لا يثبّتها من نفسه أبداً."),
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
        <div class="set"><div class="lbl"><b>${esc(t("Size", "الحجم"))}</b><small>${esc(t("Everything grows together, not only the text.", "يكبر كل شيء معاً، وليس النص فقط."))}</small></div>
          <div class="seg">${[1, 1.25, 1.5].map((z) => `<button type="button" data-wiz-scale="${z}" class="${((s.theme && s.theme.scale) || 1.25) === z ? "on" : ""}">${Math.round(z * 100)}%</button>`).join("")}</div></div>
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
        <div class="set"><div class="lbl"><b>${esc(t("Watch desktop for new shortcuts", "مراقبة الاختصارات الجديدة على سطح المكتب"))}</b><small>${esc(t(`${fmtNum(deskCount)} shortcut(s) currently on your desktop.`, `يوجد حالياً ${EL.arCount(deskCount, "shortcut")} على سطح المكتب.`))}</small></div>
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
        <div class="setgroup">${esc(t("Where to look", "أماكن البحث"))}</div>
        ${wiz.pkgLoading ? `<div class="hint">${esc(t("Detecting package managers…", "جارٍ اكتشاف مديري الحزم…"))}</div>` : ""}
        <div class="wiz-chips">
          ${wiz.pkgManagers.map((m) => {
            const on = upd.sources && upd.sources[m.id] !== undefined ? !!upd.sources[m.id] : m.detected;
            return `<label class="wiz-pill ${m.detected ? "det" : ""}">
              <input type="checkbox" data-wiz-pkg="${esc(m.id)}" ${on ? "checked" : ""} ${m.detected ? "" : "disabled"}>
              <span>${esc(EL.loc(m.name))}</span>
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
          <b>${esc(t("Windows Update Shield", "درع تحديث Windows"))}</b>
          <p>${esc(t("Setup does not change Windows Update. If you want to decide yourself when Windows updates, open the shield later from Updates.", "لا يغيّر الإعداد تحديثات Windows. إن أردت أن تقرر بنفسك متى يُحدَّث Windows، فافتح الدرع لاحقاً من التحديثات."))}</p>
        </div>
      </div>`;
    }

    if (id === "modules") {
      const mods = (EL.state.modules || []).filter((m) => m.optional);
      return `<div class="wiz-section">
        ${mods.map((m) => {
          const desc = MODULE_DESCS[m.id] || { en: m.state, ar: m.state };
          return `<div class="set">
            <div class="lbl"><b>${esc(EL.loc(m.name))}</b><small>${esc(t(desc.en, desc.ar))} ${m.id === "kinlink" && EL.views.kinlink ? esc(EL.views.kinlink.moduleNote()) : ""}</small></div>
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
        <div class="set"><div class="lbl"><b>${esc(t("Theme & material", "السمة والخامة"))}</b></div><span>${esc(t(...((p) => [p.en, p.ar])(THEME_PRESETS.find((p) => s.theme && p.id === s.theme.preset) || THEME_PRESETS[0])))}</span></div>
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
            `<option value="${esc(p.id)}" ${(s.askBackend || "ollama") === p.id ? "selected" : ""}>${esc(EL.loc(p.name))}</option>`
          ).join("")}
        </select></div>`;
    }

    html += `<div class="setgroup">${esc(t("AI workspace builder", "منشئ مساحة عمل الذكاء"))}</div>`;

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

  // ───────────────────────── workspace builder ─────────────────────────
  // The questions come from the engine. Only the words for its choice ids live here; an id we do not know
  // yet is shown as it is.
  const OB_LABELS = {
    ais: {
      claude: ["Claude", "Claude"], codex: ["Codex", "Codex"], orca: ["Orca", "Orca"], gemini: ["Gemini", "Gemini"],
      copilot: ["GitHub Copilot", "GitHub Copilot"], local: ["Local models", "نماذج محلية"],
      mcp: ["Another MCP client", "عميل MCP آخر"], help: ["Help me get started", "ساعدني على البدء"],
    },
    work: {
      coding: ["Coding", "البرمجة"], study: ["Study", "الدراسة"], research: ["Research", "البحث"], writing: ["Writing", "الكتابة"],
      design: ["Design", "التصميم"], content: ["Content and media", "المحتوى والإعلام"],
      business: ["Business and operations", "الأعمال والعمليات"], data: ["Data", "البيانات"], teaching: ["Teaching", "التدريس"],
      other: ["Something else", "مجال آخر"],
    },
    experience: { new: ["New to AI", "جديد على الذكاء الاصطناعي"], some: ["Some experience", "لدي بعض الخبرة"], power: ["Power user", "مستخدم متقدم"] },
    subscriptions: {
      none: ["No paid plan", "لا أدفع لأي اشتراك"], unknown: ["Not sure", "لست متأكداً"], claude: ["Claude Pro or Max", "Claude Pro أو Max"],
      codex: ["ChatGPT with Codex", "ChatGPT مع Codex"], openai: ["OpenAI API credits", "رصيد OpenAI API"], google: ["Google AI plan", "اشتراك Google AI"],
      github: ["GitHub Copilot plan", "اشتراك GitHub Copilot"], orca: ["Orca", "Orca"], api: ["Other API keys", "مفاتيح API أخرى"],
      local: ["Local only, no plan", "محلي فقط، بلا اشتراك"],
    },
    budget: { strict: ["Strict cap", "سقف صارم"], balanced: ["Balanced", "متوازن"], unlimited: ["Best quality", "أفضل جودة"] },
    privacy: { local: ["On this PC only", "على هذا الجهاز فقط"], approved: ["This PC and the AI providers I chose", "هذا الجهاز ومزوّدو الذكاء الذين اخترتهم"] },
    notification: { inbox: ["In Kinlink only", "داخل Kinlink فقط"], desktop: ["Tray icon alert", "تنبيه في شريط المهام"], telegram: ["Telegram", "تيليجرام"], ntfy: ["ntfy", "ntfy"] },
    workspace: { keep: ["Keep mine as it is", "أبقِ مساحتي كما هي"], preview: ["Preview changes only", "معاينة التغييرات فقط"], create: ["Create a workspace", "إنشاء مساحة عمل"] },
    layout: { projects: ["Projects", "مشاريع"], pipeline: ["Repeatable pipeline", "خط عمل متكرر"], both: ["Both", "الاثنان معاً"] },
    scan: { skip: ["Skip", "تخطي"], "opt-in": ["Look at names in the folder", "الاطلاع على الأسماء في المجلد"] },
  };

  // Answered here instead of asked: the language step already ran, Elauncher is Windows-only, invitations
  // are reviewed in Kinlink's own window, and the plan is always previewed before anything is written.
  const OB_FIXED = { language: () => lang(), os: () => "windows", connect: () => "skip", review: () => "preview" };

  // These say "nothing else applies", so they do not sit beside other picks.
  const OB_ALONE = { ais: ["help"], subscriptions: ["none", "unknown"] };

  const OB_ERRORS = [
    ["choose an existing parent directory", "The folder above it doesn't exist. Pick a place inside a folder that already exists.", "المجلد الأعلى منه غير موجود. اختر مكاناً داخل مجلد موجود."],
    ["choose an absolute local folder", "Use a full path that starts with a drive letter, such as C:\\Workspaces\\my-ai.", "اكتب مساراً كاملاً يبدأ بحرف القرص، مثل C:\\Workspaces\\my-ai."],
    ["home-wide access refused", "Pick a folder inside your user folder, not the user folder itself.", "اختر مجلداً داخل مجلد المستخدم، لا مجلد المستخدم نفسه."],
    ["excluded root", "Private places such as Documents, Downloads, Desktop and cloud folders are not scanned. Pick a projects folder.", "لا تُفحص الأماكن الخاصة مثل المستندات والتنزيلات وسطح المكتب ومجلدات السحابة. اختر مجلد مشاريع."],
    ["visible directory required", "That folder doesn't exist yet or is hidden.", "هذا المجلد غير موجود بعد أو مخفي."],
    ["local drive required", "Use a folder on this PC's own drive, not a network or removable drive.", "استخدم مجلداً على قرص هذا الجهاز، لا قرص شبكة ولا قرصاً خارجياً."],
    ["ambiguous", "Type the plain full path, without .., ~ or a trailing dot.", "اكتب المسار الكامل بصيغته العادية، دون .. أو ~ أو نقطة في آخره."],
    ["redirected path refused", "That path goes through a shortcut or link. Use the real folder.", "يمر هذا المسار عبر اختصار أو رابط. استخدم المجلد الحقيقي."],
    ["invalid workspace", "That path is a file, not a folder.", "هذا المسار ملف وليس مجلداً."],
    ["folder conflict", "A file is in the way where a folder is needed. Rename it or choose another folder.", "يوجد ملف في مكان يحتاج إلى مجلد. غيّر اسمه أو اختر مجلداً آخر."],
    ["stale or modified plan", "The folder changed after the plan was made. Preview the plan again.", "تغيّر المجلد بعد إعداد الخطة. عاين الخطة مرة أخرى."],
    ["journal mismatch", "The folder changed after the plan was made. Preview the plan again.", "تغيّر المجلد بعد إعداد الخطة. عاين الخطة مرة أخرى."],
    ["no matching journal", "The undo record is missing or was changed, so it can't be undone safely.", "سجل التراجع مفقود أو معدّل، لذا لا يمكن التراجع بأمان."],
    ["choose an existing workspace", "The workspace folder no longer exists.", "مجلد مساحة العمل لم يعد موجوداً."],
    ["looks like a secret", "This looks like a key or password. Don't put secrets here.", "يبدو هذا مفتاحاً أو كلمة مرور. لا تكتب الأسرار هنا."],
    ["characters that are not allowed", "Use plain words only, without symbols such as < > [ ] { } or backticks.", "استخدم كلمات عادية فقط، دون رموز مثل < > [ ] { }."],
  ];

  const OB_HEALTH = {
    instructions: ["Instructions", "التعليمات"], skills: ["Skills", "المهارات"], memory: ["Memory", "الذاكرة"], structure: ["Folders", "المجلدات"],
    secrets: ["Secrets", "الأسرار"], size: ["Size", "الحجم"], links: ["Links", "الروابط"], stages: ["Pipeline stages", "مراحل خط العمل"],
  };
  const OB_FIXES_AR = {
    "Create this directory.": "أنشئ هذا المجلد.",
    "Create a nonempty index with links to reviewed entries.": "أنشئ فهرساً فيه روابط للعناصر التي راجعتها.",
    "Add concise scope, approval and verification rules.": "أضف قواعد مختصرة للنطاق والموافقات والتحقق.",
    "Compare both entry points and align their shared rules.": "قارن ملفي التعليمات ووحّد قواعدهما المشتركة.",
    "Move credentials to a private store and rotate exposed values.": "انقل بيانات الدخول إلى مكان خاص، وغيّر أي قيمة انكشفت.",
    "Remove the suspected token and rotate it if genuine.": "احذف الرمز المشتبه به، وغيّره إن كان حقيقياً.",
    "Repair the missing or out-of-scope relative link.": "أصلح الرابط المفقود أو الذي يشير إلى خارج مساحة العمل.",
    "Add SKILL.md with a name and description.": "أضف ملف SKILL.md فيه اسم ووصف.",
    "Add name and description to the skill front matter.": "أضف الاسم والوصف في رأس ملف المهارة.",
  };

  const pair = (p, fallback) => (p ? t(p[0], p[1]) : fallback);
  const obLabel = (qid, choice) => pair(OB_LABELS[qid] && OB_LABELS[qid][choice], choice);
  const picks = (id) => [].concat(wiz.onboardAnswers[id] || []);
  const obQuestions = () => (wiz.onboardQuestions && wiz.onboardQuestions.questions) || [];
  const obTextShown = (x) => !!x.when && picks(x.when.id).includes(x.when.value);
  const obAsked = (q) => !OB_FIXED[q.id] && !(q.id === "layout" && wiz.onboardAnswers.workspace === "keep");

  function western(v) {
    return String(v == null ? "" : v)
      .replace(/[\u0660-\u0669]/g, (c) => c.charCodeAt(0) - 0x660)
      .replace(/[\u06f0-\u06f9]/g, (c) => c.charCodeAt(0) - 0x6f0);
  }

  function engineError(msg) {
    const hit = OB_ERRORS.find(([k]) => String(msg).includes(k));
    return hit ? t(hit[1], hit[2]) : String(msg);
  }

  // Keeps only answers this engine offers, and fills the rest from its own defaults.
  function fitAnswers() {
    const a = wiz.onboardAnswers;
    for (const q of obQuestions()) {
      const ok = picks(q.id).filter((c) => (q.choices || []).includes(c));
      if (q.multiple) a[q.id] = ok;
      else a[q.id] = ok.length ? ok[0] : q.default;
    }
  }

  // The engine refuses unknown fields, a text without its choice, and a limit without a strict cap.
  function obPayload() {
    const a = wiz.onboardAnswers;
    const out = { schemaVersion: wiz.onboardQuestions.schemaVersion, templateVersion: wiz.onboardQuestions.templateVersion, root: a.root.trim() };
    for (const q of obQuestions()) {
      const v = OB_FIXED[q.id] ? OB_FIXED[q.id]() : a[q.id];
      if (v !== undefined) out[q.id] = v;
    }
    for (const x of wiz.onboardQuestions.texts || []) if (obTextShown(x)) out[x.id] = a[x.id].trim();
    if (a.budget === "strict") out.dailyLimit = Number(western(a.dailyLimit));
    return out;
  }

  // Gaps the engine would refuse, reported beside the field they belong to.
  function obProblems() {
    const a = wiz.onboardAnswers, bad = {};
    if (!a.root.trim()) bad.root = t("Choose a folder first.", "اختر مجلداً أولاً.");
    for (const q of obQuestions())
      if (obAsked(q) && q.required !== false && !picks(q.id).length) bad[q.id] = t("Choose at least one.", "اختر واحداً على الأقل.");
    for (const x of wiz.onboardQuestions.texts || []) {
      if (!obTextShown(x)) continue;
      const v = String(a[x.id] || "").trim();
      if (!v) bad[x.id] = t("Write a few words, or untick this choice.", "اكتب بضع كلمات، أو ألغِ تحديد هذا الخيار.");
      else if ([...v].length > x.max) bad[x.id] = t(`Use ${fmtNum(x.max)} characters or fewer.`, `الحد الأقصى ${fmtNum(x.max)} حرفاً.`);
    }
    if (a.budget === "strict" && !/^[1-9]\d{0,8}$/.test(western(a.dailyLimit).trim()))
      bad.dailyLimit = t("Enter a whole number from 1 to 999999999.", "أدخل عدداً صحيحاً من 1 إلى 999999999.");
    return bad;
  }

  function resetOutcome() {
    wiz.onboardPlan = wiz.onboardApply = wiz.onboardHealth = wiz.onboardUndone = null;
    wiz.onboardError = "";
  }

  // A plan belongs to the answers it was made from. Typing drops it without redrawing the field.
  function answersChanged() {
    resetOutcome();
    const old = EL.$("#wiz-ob-outcome");
    if (old) old.innerHTML = "";
  }

  function healthHtml(h) {
    const { esc } = EL;
    const issues = (h && h.issues) || [];
    return `<div class="wiz-card-info ob-health">
      <b>${esc(t(`Workspace health: ${fmtNum(h && h.score)} of 100`, `سلامة مساحة العمل: ${fmtNum(h && h.score)} من 100`))}</b>
      ${issues.length
        ? `<ul>${issues.map((i) => `<li><span class="chip">${esc(pair(OB_HEALTH[i.category], i.category))}</span> <code dir="ltr">${esc(i.path || ".")}</code>
            <span>${esc(t(i.fix, i.fix_ar || OB_FIXES_AR[i.fix] || i.fix))}</span></li>`).join("")}</ul>`
        : `<p>${esc(t("Nothing to fix.", "لا يوجد ما يحتاج إلى إصلاح."))}</p>`}
      ${h && h.partial ? `<p>${esc(t("The folder is large, so only part of it was checked.", "المجلد كبير، لذا فُحص جزء منه فقط."))}</p>` : ""}
    </div>`;
  }
  const canAutoFix = (h) => ((h && h.issues) || []).some((i) => i.auto === true);

  function renderOnboardEngineFlow() {
    const { esc } = EL;
    const a = wiz.onboardAnswers;
    const off = wiz.onboardBusy ? "disabled" : "";
    const problem = (id) => (wiz.onboardProblems[id] ? `<div class="wiz-q-err" role="alert">${esc(wiz.onboardProblems[id])}</div>` : "");

    if (!wiz.onboardQuestions) {
      return `<div class="wiz-onboard-box">${errorHtml()}
        <div class="set"><div class="lbl"><b>${esc(t("Ready to build your workspace", "جاهز لبناء مساحة عملك"))}</b>
          <small>${esc(t("Answer a few questions, review every file, then create it. Nothing is written before you confirm.", "أجب عن بضعة أسئلة، وراجع كل ملف، ثم أنشئها. لا يُكتب شيء قبل تأكيدك."))}</small></div>
          <button type="button" class="btn primary" id="wiz-ob-load" ${off}>${esc(wiz.onboardBusy ? t("Loading…", "جارٍ التحميل…") : t("Start", "ابدأ"))}</button></div></div>`;
    }

    const textField = (x) => `<label class="f wiz-q-text"><span>${esc(t(x.en, x.ar || x.en))}</span>
        <input class="in" data-ob-text="${esc(x.id)}" maxlength="${fmtNum(x.max)}" value="${esc(a[x.id] || "")}" ${off}></label>${problem(x.id)}`;
    const texts = wiz.onboardQuestions.texts || [];

    let html = `<div class="wiz-onboard-box">
      <label class="f"><span>${esc(t("Workspace folder", "مجلد مساحة العمل"))}</span>
        <div class="pathrow"><input class="in" id="wiz-ob-root" dir="ltr" value="${esc(a.root)}" placeholder="C:\\Workspaces\\my-ai-workspace" ${off}>
        <button type="button" class="btn" id="wiz-ob-pick-root" ${off}>${esc(t("Browse…", "استعراض…"))}</button></div></label>${problem("root")}`;

    for (const q of obQuestions().filter(obAsked)) {
      const chosen = picks(q.id);
      html += `<div class="wiz-q" role="group" aria-label="${esc(t(q.en, q.ar || q.en))}">
        <div class="wiz-q-lbl">${esc(t(q.en, q.ar || q.en))}</div>
        <div class="wiz-q-opts">${(q.choices || []).map((c) =>
          `<button type="button" class="pchip ${chosen.includes(c) ? "on" : ""}" aria-pressed="${chosen.includes(c)}" data-ob-q="${esc(q.id)}" data-ob-c="${esc(c)}" data-ob-m="${q.multiple ? "1" : "0"}" ${off}>${esc(obLabel(q.id, c))}</button>`).join("")}</div>
        ${problem(q.id)}
        ${texts.filter((x) => x.when && x.when.id === q.id && obTextShown(x)).map(textField).join("")}
        ${q.id === "budget" && a.budget === "strict" ? `<label class="f wiz-q-text"><span>${esc(t("Daily token limit", "الحد اليومي من الرموز"))}</span>
          <input class="in" id="wiz-ob-limit" inputmode="numeric" dir="ltr" value="${esc(western(a.dailyLimit))}" ${off}></label>${problem("dailyLimit")}` : ""}
      </div>`;
    }

    const busy = (kind, label) => (wiz.onboardBusy === kind ? t("Working…", "جارٍ العمل…") : label);
    html += `<div class="wiz-ob-actions">
        ${a.scan === "opt-in" ? `<button type="button" class="btn" id="wiz-ob-scan" ${off}>${esc(busy("scan", t("Scan the folder", "فحص المجلد")))}</button>` : ""}
        <button type="button" class="btn primary" id="wiz-ob-plan" ${off}>${esc(busy("plan", t("Preview plan", "معاينة الخطة")))}</button>
      </div>`;

    const scan = wiz.onboardScan;
    if (scan && a.scan === "opt-in") {
      const found = scan.findings || [];
      html += `<div class="setgroup">${esc(t(`Found in the folder: ${fmtNum(found.length)}`, `الموجود في المجلد: ${fmtNum(found.length)}`))}</div>
        <ul class="ob-files">${found.map((f) => `<li><code dir="ltr">${esc(f.path)}</code>
          <span class="muted">${esc(f.reason === "project marker" ? t("Marker file", "ملف مؤشر") : f.reason === "project candidate" ? t("Project folder", "مجلد مشروع") : f.reason)}</span></li>`).join("")
          || `<li class="muted">${esc(t("No projects found.", "لم يُعثر على مشاريع."))}</li>`}</ul>`;
    }

    return html + `<div id="wiz-ob-outcome" aria-live="polite">${errorHtml()}${outcomeHtml(off, busy)}</div></div>`;
  }

  function errorHtml() {
    return wiz.onboardError ? `<div class="sc-error" role="alert">${EL.esc(engineError(wiz.onboardError))}</div>` : "";
  }

  function outcomeHtml(off, busy) {
    const { esc } = EL;
    const btn = (id, kind, label, cls) => `<button type="button" class="btn ${cls || ""}" id="${id}" ${off}>${esc(busy(kind, label))}</button>`;

    if (wiz.onboardUndone) {
      const kept = (wiz.onboardUndone.preserved || []).length;
      return `<div class="wiz-card-info"><b>${esc(t("Workspace undone", "تم التراجع عن مساحة العمل"))}</b>
        <p>${esc(t(`Files removed: ${fmtNum((wiz.onboardUndone.removed || []).length)}.`, `الملفات المحذوفة: ${fmtNum((wiz.onboardUndone.removed || []).length)}.`))}
        ${kept ? esc(t(`Kept because you changed them: ${fmtNum(kept)}.`, `أُبقيت لأنك عدّلتها: ${fmtNum(kept)}.`)) : ""}</p></div>`;
    }

    const plan = wiz.onboardPlan;
    if (!plan) return "";
    const mode = plan.answers && plan.answers.workspace;
    const files = Object.entries(plan.files || {});
    const by = (action) => files.filter(([, f]) => f.action === action);
    const made = wiz.onboardApply;

    if (made) {
      const h = wiz.onboardHealth;
      return `<div class="wiz-card-info"><b class="status-ok">${esc(mode === "keep" ? t("Workspace remembered", "تم حفظ مساحة العمل") : t("Workspace ready", "مساحة العمل جاهزة"))}</b>
          <p><code dir="ltr">${esc(plan.answers.root)}</code></p>
          ${mode === "keep" ? "" : `<p>${esc(t(`Files created: ${fmtNum((made.created || []).length)}.`, `الملفات المنشأة: ${fmtNum((made.created || []).length)}.`))}</p>`}</div>
        ${h ? healthHtml(h) : ""}
        <div class="wiz-ob-actions">
          ${btn("wiz-ob-health", "health", h ? t("Check again", "إعادة الفحص") : t("Check health", "فحص السلامة"))}
          ${canAutoFix(h) ? btn("wiz-ob-fix", "fix", t("Fix what's safe", "إصلاح ما هو آمن"), "primary") : ""}
          ${made.rollbackId ? btn("wiz-ob-undo", "rollback", t("Undo workspace", "التراجع عن مساحة العمل"), "danger") : ""}
        </div>`;
    }

    if (mode === "keep") {
      return `<div class="wiz-card-info"><b>${esc(t("Your folder stays as it is", "سيبقى مجلدك كما هو"))}</b>
          <p>${esc(t("Nothing is written. Elauncher only remembers the folder for health checks.", "لن يُكتب شيء. سيحفظ Elauncher المجلد لفحص سلامته فقط."))}</p></div>
        <div class="wiz-ob-actions">${btn("wiz-ob-apply", "apply", t("Use this workspace", "استخدام هذه المساحة"), "primary")}</div>`;
    }

    const stages = files.map(([p]) => /^stages\/([^/]+)\/CONTEXT\.md$/.exec(p)).filter(Boolean).map((m) => m[1]);
    const create = by("create"), mine = by("skip"), same = by("unchanged");
    const tag = { create: t("New", "جديد"), skip: t("Yours, kept", "ملفك، يبقى"), unchanged: t("Already there", "موجود مسبقاً") };
    return `<div class="setgroup">${esc(t("Plan", "الخطة"))}</div>
      <div class="wiz-chips">
        <span class="chip ok">${esc(t(`New files: ${fmtNum(create.length)}`, `ملفات جديدة: ${fmtNum(create.length)}`))}</span>
        <span class="chip">${esc(t(`New folders: ${fmtNum((plan.directories || []).length)}`, `مجلدات جديدة: ${fmtNum((plan.directories || []).length)}`))}</span>
        ${same.length ? `<span class="chip">${esc(t(`Already there: ${fmtNum(same.length)}`, `موجودة مسبقاً: ${fmtNum(same.length)}`))}</span>` : ""}
        ${mine.length ? `<span class="chip">${esc(t(`Your own files, not touched: ${fmtNum(mine.length)}`, `ملفاتك، لن تتغير: ${fmtNum(mine.length)}`))}</span>` : ""}
      </div>
      ${stages.length ? `<div class="wiz-q-lbl">${esc(t("Pipeline stages", "مراحل خط العمل"))}</div>
        <ol class="ob-stages" dir="ltr">${stages.map((x) => `<li><code>${esc(x)}</code></li>`).join("")}</ol>` : ""}
      <details class="ob-details"><summary>${esc(t("See every file", "عرض كل الملفات"))}</summary>
        <ul class="ob-files">${files.map(([p, f]) => `<li><code dir="ltr">${esc(p)}</code> <span class="muted">${esc(tag[f.action] || f.action)}</span></li>`).join("")}</ul></details>
      ${mode === "preview"
        ? `<div class="hint">${esc(t("Preview only, so nothing is written. Choose “Create a workspace” to make these files.", "هذه معاينة فقط ولن يُكتب شيء. اختر «إنشاء مساحة عمل» لإنشاء هذه الملفات."))}</div>`
        : `<div class="wiz-ob-actions">${btn("wiz-ob-apply", "apply", t("Create workspace", "إنشاء مساحة العمل"), "primary")}</div>`}`;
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
      host.querySelectorAll("[data-wiz-scale]").forEach((b) => {
        b.onclick = () => { const s = cfgSettings(); s.theme = s.theme || {}; s.theme.scale = +b.dataset.wizScale; EL.commit(); render(); };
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
      const redraw = () => {
        const slot = EL.$("#wiz-scanner-slot");
        if (slot && wiz.active && STEPS[wiz.step].id === "scanner") EL.views.scanner.mountInWizard(slot, redraw);
      };
      redraw();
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
    const a = wiz.onboardAnswers;
    const run = (kind, verb, args) => {
      wiz.onboardBusy = kind; wiz.onboardError = "";
      render();
      EL.mod("onboard", verb, args);
    };
    const on = (id, fn) => { const b = host.querySelector(id); if (b) b.onclick = fn; };

    on("#wiz-ob-load", () => run("questions", "questions", {}));
    on("#wiz-ob-pick-root", () =>
      EL.send("pickFolderPath", { target: "onboardRoot", title: t("Choose AI workspace folder", "اختر مجلد مساحة عمل الذكاء") }));

    const typed = (sel, key) => host.querySelectorAll(sel).forEach((i) => {
      i.oninput = () => {
        const id = key || i.dataset.obText;
        a[id] = i.value;
        delete wiz.onboardProblems[id];
        const note = i.closest("label").nextElementSibling;
        if (note && note.matches(".wiz-q-err")) note.remove();
        answersChanged();
      };
    });
    typed("#wiz-ob-root", "root");
    typed("#wiz-ob-limit", "dailyLimit");
    typed("[data-ob-text]");

    host.querySelectorAll("[data-ob-q]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.obQ, choice = b.dataset.obC;
        if (b.dataset.obM === "1") {
          const alone = OB_ALONE[id] || [];
          const had = picks(id);
          if (had.includes(choice)) a[id] = had.filter((c) => c !== choice);
          else if (alone.includes(choice)) a[id] = [choice];
          else a[id] = had.filter((c) => !alone.includes(c)).concat(choice);
        } else {
          a[id] = choice;
        }
        resetOutcome();
        delete wiz.onboardProblems[id];
        render();
        const again = [...document.querySelectorAll("[data-ob-q]")].find((x) => x.dataset.obQ === id && x.dataset.obC === choice);
        if (again) again.focus({ preventScroll: true });
      };
    });

    on("#wiz-ob-scan", () => run("scan", "scan", { path: a.root.trim(), pathTools: false }));
    on("#wiz-ob-plan", () => {
      resetOutcome();
      wiz.onboardProblems = obProblems();
      if (!Object.keys(wiz.onboardProblems).length) return run("plan", "plan", { answers: obPayload() });
      render();
      const first = document.querySelector(".wiz-q-err");
      if (first) first.scrollIntoView({ block: "center" });
    });
    on("#wiz-ob-apply", () => run("apply", "apply", { plan: wiz.onboardPlan }));
    on("#wiz-ob-undo", () => run("rollback", "rollback", { plan: wiz.onboardPlan }));
    on("#wiz-ob-health", () => run("health", "health", { path: wiz.onboardPlan.answers.root }));
    on("#wiz-ob-fix", () => run("fix", "health", { path: wiz.onboardPlan.answers.root, fix: true }));
  }

  function finishSetup(addSelectedPrograms) {
    const s = EL.state.cfg.settings;
    s.setupDone = true;

    // Saved first: a list that is saved after the programs were added would not have them.
    EL.commit();
    EL.flush();
    if (addSelectedPrograms && EL.views.scanner) {
      const items = EL.views.scanner.getSelectedItems().filter((i) => !i.inCatalog);
      if (items.length && !EL.PREVIEW) EL.mod("scanner", "addSelected", { items });
    }
    close();
    EL.toast(t("Setup complete", "اكتمل الإعداد"));
  }

  function onOnboardMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;
    const mine = !!wiz.onboardBusy;   // Settings runs health checks through the same module
    wiz.onboardLoading = false;
    wiz.onboardBusy = "";

    if (data.error) {
      if (!wiz.active) return;
      wiz.onboardError = data.error;
      if (!wiz.onboardDetect) wiz.onboardDetect = { available: false };
    } else if (data.event === "detected") {
      wiz.onboardDetect = data;
    } else if (data.event === "questions") {
      wiz.onboardQuestions = data.payload;
      fitAnswers();
    } else if (data.event === "scan") {
      wiz.onboardScan = data.payload;
    } else if (data.event === "plan") {
      wiz.onboardPlan = data.payload;
    } else if (data.event === "applied" && wiz.onboardPlan) {
      wiz.onboardApply = data.payload;
      rememberWorkspace(wiz.onboardPlan.answers.root, data.payload.rollbackId || wiz.onboardPlan.digest || "");
    } else if (data.event === "rolledBack") {
      resetOutcome();
      wiz.onboardUndone = data.payload;
      rememberWorkspace("", "");
    } else if (data.event === "health" && mine) {
      wiz.onboardHealth = data.payload;
    }
    if (!wiz.active) return;
    render();
    const out = EL.$("#wiz-ob-outcome");
    if (out && out.firstElementChild) out.scrollIntoView({ block: "start" });
  }

  // The host saved the same values; this copy keeps the wizard's own final save from undoing them.
  function rememberWorkspace(root, planId) {
    const ai = EL.state.cfg.settings.ai;
    ai.workspaceRoot = root;
    ai.lastPlanId = planId;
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
    delete wiz.onboardProblems.root;
    resetOutcome();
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
    healthHtml,
    canAutoFix,
    engineError,
  };
})();
