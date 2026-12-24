(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const scanState = {
    loading: false,
    wingetLoading: false,
    aiCategorizing: false,
    items: [],
    timingsMs: null,
    totalMs: 0,
    error: "",
    filterCat: "all",
    filterSrc: "all",
    q: "",
    showInCatalog: false,
    showHelpers: false,
    moreOpen: false,
    selectedKeys: new Set(),
    devRoots: [],
    initializedDefaults: false,
    mode: "view", // "view" | "wizard"
    aiProviderId: "",
    onChange: null,
  };

  function effectiveAiProviderId() {
    const askList = (EL.state && EL.state.askProviders) || [{ id: "ollama", name: "Local (Ollama)" }];
    if (scanState.aiProviderId && askList.some((p) => p.id === scanState.aiProviderId)) return scanState.aiProviderId;
    const s = (EL.state && EL.state.cfg && EL.state.cfg.settings) || {};
    const pref = (s.ai && s.ai.defaultAsk) || s.askBackend || "ollama";
    if (askList.some((p) => p.id === pref)) return pref;
    return (askList[0] && askList[0].id) || "ollama";
  }

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) {
    return isAr() ? ar : en;
  }

  function fmtNum(n) {
    return String(Number(n) || 0);
  }

  function startScan(opts) {
    opts = opts || {};
    scanState.loading = true;
    scanState.wingetLoading = false;
    scanState.error = "";
    if (!opts.keepSelection) {
      scanState.initializedDefaults = false;
      scanState.selectedKeys = new Set();
    }
    notifyOrRender();

    if (EL.PREVIEW) {
      setTimeout(() => {
        onScanResult({
          event: "scanDone",
          includeWinget: true,
          totalMs: 420,
          timingsMs: { startmenu: 90, registry: 140, appx: 60, cli: 35, games: 40, winget: 310 },
          items: previewItems(),
        });
      }, 150);
      return;
    }

    EL.mod("scanner", "scan", {
      includeWinget: false,
      devRoots: scanState.devRoots,
    });

    if (opts.withWinget !== false) {
      scanState.wingetLoading = true;
      EL.mod("scanner", "scan", {
        includeWinget: true,
        devRoots: scanState.devRoots,
      });
    }
  }

  function previewItems() {
    const it = (name, cat, file, x) => Object.assign({ key: "exe:" + name, name, publisher: "", exe: file, args: "", file, kind: "app", sources: ["startmenu"], wingetId: null, aumid: null, suggestedCat: cat, tags: [], inCatalog: false, helper: false, suggested: true }, x);
    return [
      it("Alacritty", "Development", "C:\\Program Files\\Alacritty\\alacritty.exe", { publisher: "Alacritty" }),
      it("Visual Studio Code", "Development", "C:\\Users\\Alice\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe", { inCatalog: true }),
      it("Discord", "Communication", "C:\\Users\\Alice\\AppData\\Local\\Discord\\app-1.0.9\\Discord.exe", { exe: "C:\\Users\\Alice\\AppData\\Local\\Discord\\Update.exe", args: "--processStart Discord.exe" }),
      it("Spotify", "Media", "C:\\Users\\Alice\\AppData\\Roaming\\Spotify\\Spotify.exe"),
      it("ripgrep", "Command line tools", "C:\\Users\\Alice\\scoop\\apps\\ripgrep\\current\\rg.exe", { kind: "cli", suggested: false }),
      it("Vulkan Runtime", "System and drivers", "C:\\Windows\\System32\\vulkaninfo.exe", { helper: true, suggested: false }),
      it("Garden Diary", "Other", "", { exe: "garden.exe", suggested: false }),
    ];
  }

  function onScanResult(data) {
    if (!data) return;
    if (data.error) {
      scanState.loading = false;
      scanState.wingetLoading = false;
      scanState.error = data.error;
      notifyOrRender();
      return;
    }

    if (data.event === "scanDone") {
      scanState.loading = false;
      if (data.includeWinget) scanState.wingetLoading = false;
      scanState.items = data.items || [];
      scanState.timingsMs = data.timingsMs || {};
      scanState.totalMs = data.totalMs || 0;

      if (!scanState.initializedDefaults) {
        scanState.initializedDefaults = true;
        // Somebody who starts out gets a sensible choice. Later on, nothing is ticked that they did not tick.
        if (scanState.mode === "wizard" || !EL.state.cfg.apps.some((a) => a.kind !== "folder"))
          for (const it of scanState.items) if (!it.inCatalog && it.suggested) scanState.selectedKeys.add(it.key);
      }
      notifyOrRender();
      return;
    }

    if (data.event === "categorized") {
      scanState.aiCategorizing = false;
      if (data.error) {
        scanState.error = data.error;
      }
      if (data.moves && data.moves.length) {
        const moveMap = new Map((data.moves || []).map((m) => [m.key, m.cat]));
        let changed = 0;
        for (const it of scanState.items) {
          if (moveMap.has(it.key)) {
            it.suggestedCat = moveMap.get(it.key);
            changed++;
          }
        }
        if (!data.error) {
          EL.toast(changed
            ? t(`Categorised ${fmtNum(changed)} uncategorised app(s)`, `تم تصنيف ${EL.arCount(changed, "app", true)}`)
            : t("No additional categories changed", "لا توجد تغييرات تصنيف إضافية"));
        }
      } else if (!data.error) {
        EL.toast(t("No additional categories changed", "لا توجد تغييرات تصنيف إضافية"));
      }
      notifyOrRender();
      return;
    }

    if (data.event === "added") {
      if (data.config) {
        const norm = EL.normalizeCfg ? EL.normalizeCfg(data.config) : data.config;
        EL.state.cfg = norm;
        EL.state.ownerPins = Object.fromEntries((norm.apps || []).map((a) => [a.id, !!a.pinned]));
      }
      EL.toast(t(`Added ${fmtNum(data.added)} programs`, `تمت إضافة ${EL.arCount(data.added, "program", true)}`), false,
        scanState.mode === "wizard" ? null : { label: t("Show", "عرض"), fn: () => { EL.state.view = "all"; EL.render(); } });
      for (const it of scanState.items) if (scanState.selectedKeys.has(it.key)) it.inCatalog = true;
      scanState.selectedKeys.clear();
      EL.render();
      notifyOrRender();
    }
  }

  const helperCount = () => scanState.items.filter((i) => i.helper && !i.inCatalog).length;
  // Not listed until asked for: helpers, and what is in the launcher already.
  const listed = (it) => (scanState.showInCatalog || !it.inCatalog) && (scanState.showHelpers || !it.helper || scanState.selectedKeys.has(it.key));

  function filteredItems() {
    const q = scanState.q.trim().toLowerCase();
    return scanState.items.filter((it) => {
      if (!listed(it)) return false;
      if (scanState.filterCat !== "all" && it.suggestedCat !== scanState.filterCat) return false;
      if (scanState.filterSrc !== "all" && !(it.sources || []).includes(scanState.filterSrc)) return false;
      return !q || `${it.name} ${it.publisher} ${it.suggestedCat} ${EL.loc(it.suggestedCat)} ${it.wingetId || ""} ${it.file || it.exe}`.toLowerCase().includes(q);
    });
  }

  function categoryCounts() {
    const map = new Map();
    for (const it of scanState.items) if (listed(it)) map.set(it.suggestedCat, (map.get(it.suggestedCat) || 0) + 1);
    return Array.from(map.entries());      // the host sends them in the order of the categories
  }

  function rowHtml(it, isWizard) {
    const { esc } = EL;
    const checked = scanState.selectedKeys.has(it.key);
    const file = it.file || "";
    return `<div class="improw sc-row ${it.inCatalog ? "sc-disabled" : ""}">
      <label>
        <input type="checkbox" data-sc-key="${esc(it.key)}" ${checked ? "checked" : ""} ${it.inCatalog ? "disabled" : ""}>
        <span class="sc-what"><span class="in-name">${esc(it.name)}</span>
          <span class="sc-file" dir="ltr" title="${esc(file || it.exe)}">${file ? esc(file) : esc(t("Program file not found", "لم يُعثر على ملف البرنامج"))}</span></span>
        ${it.inCatalog ? `<span class="chip">${esc(t("added", "مضاف"))}</span>` : ""}${it.helper ? `<span class="chip dim">${esc(t("helper", "مكوّن مساعد"))}</span>` : ""}
      </label>
      <div class="up-row-acts">
        ${file ? `<button type="button" class="btn small" data-loc-open="${esc(file)}">${esc(t("Open file location", "فتح موقع الملف"))}</button><button type="button" class="btn small" data-loc-copy="${esc(file)}">${esc(t("Copy path", "نسخ المسار"))}</button>` : ""}
        ${!isWizard && (it.kind === "app" || it.kind === "store") ? `<button type="button" class="btn small" data-sc-uninst="${esc(it.key)}">${esc(t("Uninstall…", "إلغاء التثبيت…"))}</button>` : ""}
      </div>
    </div>`;
  }

  function renderBody(opts) {
    const { esc } = EL;
    const isWizard = !!(opts && opts.wizard);
    const rows = filteredItems();
    const cats = categoryCounts();
    const total = cats.reduce((n, c) => n + c[1], 0);
    const selected = getSelectedItems().filter((i) => !i.inCatalog);
    const helpers = helperCount();
    const chip = (id, label, n) => `<button type="button" class="pchip small ${scanState.filterCat === id ? "on" : ""}" data-sc-cat="${esc(id)}" aria-pressed="${scanState.filterCat === id}">${esc(label)} <bdi>${fmtNum(n)}</bdi></button>`;

    let html = `<div class="sc-wrap">`;
    if (scanState.loading && !scanState.items.length) {
      return html + `<div class="empty"><h3>${esc(t("Looking at your programs…", "جارٍ فحص برامجك…"))}</h3><p>${esc(t("Nothing is started or changed. This takes a few seconds.", "لا يُشغَّل شيء ولا يتغير شيء. يستغرق ذلك ثواني قليلة."))}</p></div></div>`;
    }

    html += `<div class="sc-bar">
      <button type="button" class="btn primary" id="sc-add-sel" ${selected.length ? "" : "disabled"}>${esc(selected.length ? t(`Add ${fmtNum(selected.length)} programs`, `إضافة ${EL.arCount(selected.length, "program", true)}`) : t("Choose what to add", "اختر ما تضيفه"))}</button>
      <button type="button" class="btn small" id="sc-sel-vis">${esc(t("Select all shown", "تحديد كل الظاهر"))}</button>
      <button type="button" class="btn small" id="sc-sel-none" ${scanState.selectedKeys.size ? "" : "disabled"}>${esc(t("Select none", "إلغاء التحديد"))}</button>
      <input class="in sc-search" id="sc-q" type="search" value="${esc(scanState.q)}" placeholder="${esc(t("Search by name or folder", "ابحث بالاسم أو المجلد"))}" aria-label="${esc(t("Search the programs found", "البحث في البرامج التي عُثر عليها"))}">
      <button class="btn small" type="button" id="sc-rescan" ${scanState.loading ? "disabled" : ""}>${esc(scanState.loading ? t("Scanning…", "جارٍ الفحص…") : t("Scan again", "إعادة الفحص"))}</button>
    </div>
    <div class="sc-cats">${chip("all", t("All", "الكل"), total)}${cats.map(([c, n]) => chip(c, EL.loc(c), n)).join("")}</div>
    <div class="sc-opts">
      ${helpers || scanState.showHelpers ? `<label class="chk"><input type="checkbox" id="sc-show-help" ${scanState.showHelpers ? "checked" : ""}> ${esc(t(`Show runtimes, drivers and helpers (${fmtNum(helpers)})`, `إظهار المكوّنات والتعريفات المساعدة (${fmtNum(helpers)})`))}</label>` : ""}
      <label class="chk"><input type="checkbox" id="sc-show-in" ${scanState.showInCatalog ? "checked" : ""}> ${esc(t("Show what is already added", "إظهار ما أُضيف من قبل"))}</label>
      ${isWizard ? "" : `<details class="sc-more-opts" ${scanState.moreOpen ? "open" : ""}><summary>${esc(t("More", "المزيد"))}</summary><div class="sc-toolbar">
        <select class="in sc-select" id="sc-src" aria-label="${esc(t("Filter by source", "تصفية حسب المصدر"))}">
          ${[["all", t("Found anywhere", "من أي مكان")], ["startmenu", t("Start menu", "قائمة ابدأ")], ["registry", t("Windows’ list of installed apps", "قائمة Windows للتطبيقات المثبتة")], ["appx", t("Microsoft Store", "متجر Microsoft")], ["cli", t("Command line (PATH)", "سطر الأوامر (PATH)")], ["games", t("Game stores", "متاجر الألعاب")], ["winget", "WinGet"], ["repos", t("Project folders", "مجلدات المشاريع")]].map(([v, l]) => `<option value="${v}" ${scanState.filterSrc === v ? "selected" : ""}>${esc(l)}</option>`).join("")}
        </select>
        <button class="btn small" type="button" id="sc-add-root">${esc(t("Add a project folder…", "إضافة مجلد مشاريع…"))}</button>
        <button class="btn small" type="button" id="sc-startup-open">${esc(t("Startup apps…", "تطبيقات بدء التشغيل…"))}</button>
        ${aiControls()}
      </div></details>`}
    </div>`;

    if (scanState.devRoots.length) {
      html += `<div class="sc-roots">${scanState.devRoots.map((r, i) =>
        `<span class="chip" dir="ltr">${esc(r)} <button type="button" class="sc-rm-root" data-rm-root="${i}" aria-label="${esc(t("Remove folder", "إزالة المجلد"))}">×</button></span>`
      ).join("")}</div>`;
    }
    if (scanState.error) html += `<div class="sc-error">${esc(EL.loc(scanState.error))}</div>`;

    if (!rows.length) {
      const done = !scanState.q && scanState.filterCat === "all" && scanState.items.some((i) => i.inCatalog);
      return html + `<div class="empty"><h3>${esc(done ? t("Everything found is already added", "كل ما عُثر عليه مضاف بالفعل") : t("Nothing matches", "لا توجد نتائج"))}</h3>${done ? "" : `<p>${esc(t("Try another word or category.", "جرّب كلمة أو فئة أخرى."))}</p>`}</div></div>`;
    }

    const groups = new Map();
    for (const it of rows.slice(0, 600)) { if (!groups.has(it.suggestedCat)) groups.set(it.suggestedCat, []); groups.get(it.suggestedCat).push(it); }
    for (const [cat, list] of groups) {
      const free = list.filter((i) => !i.inCatalog), on = free.filter((i) => scanState.selectedKeys.has(i.key)).length;
      html += `<section class="sc-group" style="${EL.catStyle(cat)}"><label class="sc-ghead"><input type="checkbox" data-sc-group="${esc(cat)}" ${free.length && on === free.length ? "checked" : ""} ${on && on < free.length ? "data-some" : ""} ${free.length ? "" : "disabled"}>
        <span class="cdot"></span><b>${esc(EL.loc(cat))}</b><span class="muted">${fmtNum(on)} / ${fmtNum(free.length)}</span></label>
        <div class="implist sc-list">${list.map((it) => rowHtml(it, isWizard)).join("")}</div></section>`;
    }
    if (rows.length > 600) html += `<div class="sc-more">${esc(t(`The first 600 of ${fmtNum(rows.length)} are shown. Search to see the rest.`, `يُعرض أول 600 من ${fmtNum(rows.length)}. استخدم البحث لرؤية الباقي.`))}</div>`;
    return html + `</div>`;
  }

  // Optional help for what no rule could sort. Sends names only, see Organizer.SanitizeField.
  function aiControls() {
    const { esc } = EL, left = scanState.items.filter((i) => i.suggestedCat === "Other" && !i.helper).length;
    if (!left) return "";
    const askList = (EL.state && EL.state.askProviders) || [];
    const cur = effectiveAiProviderId();
    return `<select class="in sc-select" id="sc-ai-prov" aria-label="${esc(t("AI provider", "مزود الذكاء"))}" ${scanState.aiCategorizing ? "disabled" : ""}>${askList.map((p) => `<option value="${esc(p.id)}" ${cur === p.id ? "selected" : ""}>${esc(EL.loc(p.name))}</option>`).join("")}</select>
      <button type="button" class="btn small" id="sc-cat-ai" ${scanState.aiCategorizing || scanState.loading ? "disabled" : ""}>${esc(scanState.aiCategorizing ? t("Asking…", "جارٍ السؤال…") : t(`Ask AI about “Other” (${fmtNum(left)})`, `سؤال الذكاء عن «أخرى» (${fmtNum(left)})`))}</button>`;
  }

  function wireEvents(container, opts) {
    opts = opts || {};
    const qInput = container.querySelector("#sc-q");
    if (qInput) {
      qInput.oninput = (e) => {
        scanState.q = e.target.value;
        const caret = e.target.selectionStart;
        notifyOrRender();
        const next = container.querySelector("#sc-q");
        if (next) {
          next.focus();
          try { next.setSelectionRange(caret, caret); } catch (_) { }
        }
      };
    }

    const srcSel = container.querySelector("#sc-src");
    if (srcSel) srcSel.onchange = (e) => { scanState.filterSrc = e.target.value; notifyOrRender(); };

    const showIn = container.querySelector("#sc-show-in");
    if (showIn) showIn.onchange = (e) => { scanState.showInCatalog = e.target.checked; notifyOrRender(); };
    const showHelp = container.querySelector("#sc-show-help");
    if (showHelp) showHelp.onchange = (e) => { scanState.showHelpers = e.target.checked; notifyOrRender(); };
    const more = container.querySelector(".sc-more-opts");
    if (more) more.ontoggle = () => { scanState.moreOpen = more.open; };
    container.querySelectorAll("[data-sc-group]").forEach((chk) => {
      chk.indeterminate = chk.hasAttribute("data-some");
      chk.onchange = () => {
        for (const it of filteredItems()) if (it.suggestedCat === chk.dataset.scGroup && !it.inCatalog) scanState.selectedKeys[chk.checked ? "add" : "delete"](it.key);
        notifyOrRender();
      };
    });

    const rescan = container.querySelector("#sc-rescan");
    if (rescan) rescan.onclick = () => startScan({ keepSelection: true });

    const stOpen = container.querySelector("#sc-startup-open");
    if (stOpen) stOpen.onclick = () => { if (EL.views.uninstall && EL.views.uninstall.openStartupManager) EL.views.uninstall.openStartupManager(); };

    const addRoot = container.querySelector("#sc-add-root");
    if (addRoot) {
      addRoot.onclick = () => {
        if (EL.PREVIEW) {
          const fake = "C:\\Projects";
          if (!scanState.devRoots.includes(fake)) scanState.devRoots.push(fake);
          startScan({ keepSelection: true, withWinget: false });
          return;
        }
        EL.send("pickFolderPath", { target: "scannerRoot", title: t("Choose a development root folder (depth 2)", "اختر مجلد مشاريع للفحص (عمق 2)") });
      };
    }

    container.querySelectorAll("[data-rm-root]").forEach((btn) => {
      btn.onclick = () => {
        scanState.devRoots.splice(+btn.dataset.rmRoot, 1);
        startScan({ keepSelection: true, withWinget: false });
      };
    });

    container.querySelectorAll("[data-sc-cat]").forEach((btn) => {
      btn.onclick = () => { scanState.filterCat = btn.dataset.scCat; notifyOrRender(); };
    });

    container.querySelectorAll("[data-sc-key]").forEach((chk) => {
      chk.onchange = () => {
        const k = chk.dataset.scKey;
        if (chk.checked) scanState.selectedKeys.add(k);
        else scanState.selectedKeys.delete(k);
        notifyOrRender();
      };
    });

    const selVis = container.querySelector("#sc-sel-vis");
    if (selVis) {
      selVis.onclick = () => {
        for (const it of filteredItems()) if (!it.inCatalog) scanState.selectedKeys.add(it.key);
        notifyOrRender();
      };
    }

    const selNone = container.querySelector("#sc-sel-none");
    if (selNone) {
      selNone.onclick = () => {
        scanState.selectedKeys.clear();
        notifyOrRender();
      };
    }

    const addSel = container.querySelector("#sc-add-sel");
    if (addSel) addSel.onclick = () => addSelectedToCatalog();

    const aiProvSel = container.querySelector("#sc-ai-prov");
    if (aiProvSel) {
      aiProvSel.onchange = (e) => { scanState.aiProviderId = e.target.value; };
    }

    const catAiBtn = container.querySelector("#sc-cat-ai");
    if (catAiBtn) {
      catAiBtn.onclick = () => {
        const todo = scanState.items
          .filter((i) => i.suggestedCat === "Other" && !i.helper)
          .slice(0, 120)
          .map((i) => ({ key: i.key, name: i.name, publisher: i.publisher || "", kind: i.kind || "app", cat: i.suggestedCat || "Other", exe: i.exe || "", wingetId: i.wingetId || "", aumid: i.aumid || "" }));
        if (!todo.length) {
          EL.toast(t("Every discovered program already has a specific category!", "جميع البرامج المكتشفة مصنفة بالفعل!"));
          return;
        }
        scanState.aiCategorizing = true;
        scanState.error = "";
        notifyOrRender();
        if (EL.PREVIEW) {
          setTimeout(() => onScanResult({ event: "categorized", ok: true, moves: todo.map((x) => ({ key: x.key, cat: "Utilities" })) }), 200);
          return;
        }
        EL.mod("scanner", "categorizeAi", { items: todo, providerId: effectiveAiProviderId() });
      };
    }

    container.querySelectorAll("[data-sc-uninst]").forEach((btn) => {
      btn.onclick = () => {
        const k = btn.dataset.scUninst;
        const item = scanState.items.find((x) => x.key === k);
        if (!item) return;
        if (!EL.views.uninstall || typeof EL.views.uninstall.open !== "function") {
          EL.toast(t("Clean Uninstall view is unavailable.", "أداة الإزالة الشاملة غير متاحة."), true);
          return;
        }
        const appId = findCatalogAppId(item);
        EL.views.uninstall.open({
          appId,
          name: item.name,
          exe: item.exe || "",
          publisher: item.publisher || "",
          wingetId: item.wingetId || "",
          aumid: item.aumid || "",
          kind: item.kind || "app",
        });
      };
    });
  }

  function findCatalogAppId(item) {
    if (!item || !item.inCatalog) return "";
    const apps = (EL.state && EL.state.cfg && EL.state.cfg.apps) || [];
    const itemExe = String(item.exe || "").trim().toLowerCase();
    const itemName = String(item.name || "").trim().toLowerCase();
    if (itemExe) {
      const byExe = apps.find((a) => String(a.path || "").trim().toLowerCase() === itemExe);
      if (byExe) return byExe.id || "";
    }
    if (itemName) {
      const byName = apps.find((a) => String(a.name || "").trim().toLowerCase() === itemName);
      if (byName) return byName.id || "";
    }
    return "";
  }

  function matchesUninstalledItem(it, info) {
    if (!it || !info) return false;
    const infoExe = String(info.exe || "").trim().toLowerCase();
    const itExe = String(it.exe || "").trim().toLowerCase();
    if (infoExe && itExe && infoExe === itExe) return true;

    const infoWg = String(info.wingetId || "").trim().toLowerCase();
    const itWg = String(it.wingetId || "").trim().toLowerCase();
    if (infoWg && itWg && infoWg === itWg) return true;

    const infoAumid = String(info.aumid || "").trim().toLowerCase();
    const itAumid = String(it.aumid || "").trim().toLowerCase();
    if (infoAumid && itAumid && infoAumid === itAumid) return true;

    const infoName = String(info.name || "").trim().toLowerCase();
    const itName = String(it.name || "").trim().toLowerCase();
    if (infoName && itName && infoName === itName) return true;

    return false;
  }

  function onAppUninstalled(info) {
    if (!info) return;
    const shouldPrune = !!(info.ranOfficial || info.folderRemoved || info.registryRemoved);
    let changed = false;

    if (shouldPrune) {
      const before = scanState.items.length;
      scanState.items = scanState.items.filter((it) => {
        const hit = matchesUninstalledItem(it, info);
        if (hit) scanState.selectedKeys.delete(it.key);
        return !hit;
      });
      if (scanState.items.length !== before) changed = true;
    }

    if (info.removedFromCatalog) {
      const apps = (EL.state && EL.state.cfg && EL.state.cfg.apps) || [];
      const catExes = new Set(apps.map((a) => String(a.path || "").trim().toLowerCase()).filter(Boolean));
      const catNames = new Set(apps.map((a) => String(a.name || "").trim().toLowerCase()).filter(Boolean));
      for (const it of scanState.items) {
        if (it.inCatalog) {
          const exe = String(it.exe || "").trim().toLowerCase();
          const name = String(it.name || "").trim().toLowerCase();
          const stillIn = (exe && catExes.has(exe)) || (name && catNames.has(name));
          if (!stillIn || matchesUninstalledItem(it, info)) {
            it.inCatalog = false;
            changed = true;
          }
        }
      }
    }

    if (changed) notifyOrRender();
  }

  function getSelectedItems() {
    return scanState.items.filter((it) => scanState.selectedKeys.has(it.key));
  }

  function addSelectedToCatalog() {
    const items = getSelectedItems().filter((it) => !it.inCatalog);
    if (!items.length) return;
    if (EL.PREVIEW) {
      EL.toast(t(`Preview — would add ${fmtNum(items.length)} program(s)`, `معاينة — سيتم إضافة ${EL.arCount(items.length, "program", true)}`));
      scanState.selectedKeys.clear();
      notifyOrRender();
      return;
    }
    EL.flush();
    EL.mod("scanner", "addSelected", { items });
  }

  function notifyOrRender() {
    if (scanState.mode === "wizard" && typeof scanState.onChange === "function") {
      scanState.onChange();
    } else if (EL.state.view === "scanner" && !EL.state.q) {
      EL.render();
    }
  }

  function renderStandalone() {
    scanState.mode = "view";
    scanState.onChange = null;
    const header = `<section class="section">
      <div class="sechead"><b>${EL.esc(t("Programs on this PC", "البرامج على هذا الجهاز"))}</b></div>
      ${renderBody({ wizard: false })}
    </section>`;
    return header;
  }

  function bindStandalone(mainEl) {
    wireEvents(mainEl, { wizard: false });
  }

  function ensureStartedForStandalone() {
    scanState.mode = "view";
    scanState.onChange = null;
    if (!scanState.items.length && !scanState.loading) {
      startScan({ withWinget: true });
    }
  }

  function mountInWizard(container, onChange) {
    scanState.mode = "wizard";
    scanState.onChange = onChange;
    if (!scanState.items.length && !scanState.loading) {
      startScan({ withWinget: true });
    }
    container.innerHTML = renderBody({ wizard: true });
    wireEvents(container, { wizard: true });
  }

  function onFolderPicked(path) {
    if (!path) return;
    if (!scanState.devRoots.includes(path)) {
      scanState.devRoots.push(path);
      if (EL.state && EL.state.cfg && EL.state.cfg.settings) {
        EL.state.cfg.settings.scannerRoots = scanState.devRoots.slice();
      }
      startScan({ keepSelection: true, withWinget: false });
    }
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;
    if (data.event === "scanDone" || data.event === "added" || data.event === "categorized" || data.error) {
      onScanResult(data);
    }
  }

  EL.views.scanner = {
    state: scanState,
    startScan,
    render: renderStandalone,
    bind: bindStandalone,
    ensureStarted: ensureStartedForStandalone,
    mountInWizard,
    getSelectedItems,
    onFolderPicked,
    onAppUninstalled,
    onMessage,
  };
})();
