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
    return [
      { key: "exe:alacritty", name: "Alacritty", publisher: "Alacritty", exe: "C:\\Program Files\\Alacritty\\alacritty.exe", args: "", kind: "app", sources: ["startmenu", "registry", "cli", "winget"], wingetId: "Alacritty.Alacritty", aumid: null, suggestedCat: "Dev", tags: ["rust", "terminal"], inCatalog: false, recentStartMenu: true },
      { key: "exe:zed", name: "Zed", publisher: "Zed Industries", exe: "C:\\Users\\Alice\\AppData\\Local\\Programs\\Zed\\bin\\zed.exe", args: "", kind: "app", sources: ["cli", "winget"], wingetId: "ZedIndustries.Zed", aumid: null, suggestedCat: "Dev", tags: ["rust", "editor"], inCatalog: false, recentStartMenu: false },
      { key: "exe:topgrade", name: "Topgrade", publisher: "", exe: "C:\\Users\\Alice\\bin\\topgrade.exe", args: "", kind: "cli", sources: ["cli", "winget"], wingetId: "topgrade-rs.topgrade", aumid: null, suggestedCat: "System", tags: ["rust", "cli"], inCatalog: false, recentStartMenu: false },
      { key: "exe:krokiet", name: "Krokiet", publisher: "", exe: "C:\\Users\\Alice\\bin\\krokiet.exe", args: "", kind: "cli", sources: ["cli", "winget"], wingetId: "qarmin.krokiet", aumid: null, suggestedCat: "System", tags: ["rust", "gui"], inCatalog: false, recentStartMenu: false },
      { key: "exe:vscode", name: "VS Code", publisher: "Microsoft", exe: "C:\\Users\\Alice\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe", args: "", kind: "app", sources: ["startmenu", "registry", "cli", "winget"], wingetId: "Microsoft.VisualStudioCode", aumid: null, suggestedCat: "Dev", tags: [], inCatalog: true, recentStartMenu: true },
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
        if (scanState.mode === "wizard") {
          for (const it of scanState.items) {
            if (!it.inCatalog && it.recentStartMenu) scanState.selectedKeys.add(it.key);
          }
        }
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
      EL.toast(t(`Added ${fmtNum(data.added)} program(s) to launcher`, `تمت إضافة ${EL.arCount(data.added, "program", true)} إلى المشغّل`));
      scanState.selectedKeys.clear();
      startScan({ keepSelection: true, withWinget: false });
      EL.render();
    }
  }

  function filteredItems() {
    const q = scanState.q.trim().toLowerCase();
    return scanState.items.filter((it) => {
      if (!scanState.showInCatalog && it.inCatalog) return false;
      if (scanState.filterCat !== "all" && it.suggestedCat !== scanState.filterCat) return false;
      if (scanState.filterSrc !== "all" && !(it.sources || []).includes(scanState.filterSrc)) return false;
      if (q) {
        const hay = `${it.name} ${it.publisher} ${it.suggestedCat} ${it.wingetId || ""} ${it.exe}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function categoryCounts() {
    const map = new Map();
    for (const it of scanState.items) {
      if (!scanState.showInCatalog && it.inCatalog) continue;
      map.set(it.suggestedCat, (map.get(it.suggestedCat) || 0) + 1);
    }
    return Array.from(map.entries()).sort((a, b) => b[1] - a[1]);
  }

  function renderBody(opts) {
    const { esc } = EL;
    opts = opts || {};
    const isWizard = opts.wizard === true;
    const rows = filteredItems();
    const cats = categoryCounts();
    const addableCount = scanState.items.filter((i) => !i.inCatalog).length;
    const selectedItems = getSelectedItems();

    let html = `<div class="sc-wrap">`;
    html += `<div class="sc-toolbar">
      <input class="in sc-search" id="sc-q" type="search" value="${esc(scanState.q)}" placeholder="${esc(t("Filter discovered programs, CLI tools, Winget IDs…", "تصفية البرامج والأدوات المكتشفة…"))}">
      <select class="in sc-select" id="sc-src" aria-label="${esc(t("Filter by source", "تصفية حسب المصدر"))}">
        <option value="all" ${scanState.filterSrc === "all" ? "selected" : ""}>${esc(t("All sources", "كل المصادر"))}</option>
        <option value="startmenu" ${scanState.filterSrc === "startmenu" ? "selected" : ""}>${esc(t("Start Menu", "قائمة ابدأ"))}</option>
        <option value="registry" ${scanState.filterSrc === "registry" ? "selected" : ""}>${esc(t("Registry", "السجل"))}</option>
        <option value="appx" ${scanState.filterSrc === "appx" ? "selected" : ""}>${esc(t("Microsoft Store", "متجر Microsoft"))}</option>
        <option value="cli" ${scanState.filterSrc === "cli" ? "selected" : ""}>${esc(t("CLI / PATH", "سطر الأوامر / PATH"))}</option>
        <option value="games" ${scanState.filterSrc === "games" ? "selected" : ""}>${esc(t("Games", "الألعاب"))}</option>
        <option value="winget" ${scanState.filterSrc === "winget" ? "selected" : ""}>Winget</option>
        <option value="repos" ${scanState.filterSrc === "repos" ? "selected" : ""}>${esc(t("Repos", "المستودعات"))}</option>
      </select>
      <button class="btn small" type="button" id="sc-add-root">${esc(t("+ Dev folder…", "+ مجلد مشاريع…"))}</button>
      ${!isWizard ? `<button class="btn small" type="button" id="sc-startup-open">${esc(t("Startup apps…", "تطبيقات بدء التشغيل…"))}</button>` : ""}
      <button class="btn small" type="button" id="sc-rescan" ${scanState.loading ? "disabled" : ""}>${esc(scanState.loading ? t("Scanning…", "جارٍ الفحص…") : t("Rescan", "إعادة الفحص"))}</button>
    </div>`;

    if (scanState.devRoots.length) {
      html += `<div class="sc-roots">${scanState.devRoots.map((r, i) =>
        `<span class="chip">${esc(r)} <button type="button" class="sc-rm-root" data-rm-root="${i}" aria-label="${esc(t("Remove folder", "إزالة المجلد"))}">×</button></span>`
      ).join("")}</div>`;
    }

    const askList = (EL.state && EL.state.askProviders) || [{ id: "ollama", name: "Local (Ollama)" }];
    const activeAiProv = effectiveAiProviderId();

    html += `<div class="sc-cats">
      <button type="button" class="pchip small ${scanState.filterCat === "all" ? "on" : ""}" data-sc-cat="all">${esc(t("All", "الكل"))} (${fmtNum(addableCount)})</button>
      ${cats.map(([c, count]) =>
        `<button type="button" class="pchip small ${scanState.filterCat === c ? "on" : ""}" data-sc-cat="${esc(c)}">${esc(EL.loc(c))} (${fmtNum(count)})</button>`
      ).join("")}
      <label class="chk sc-toggle-cat"><input type="checkbox" id="sc-show-in" ${scanState.showInCatalog ? "checked" : ""}> ${esc(t("Show already added", "إظهار المضافة مسبقاً"))}</label>
    </div>`;

    if (scanState.error) {
      html += `<div class="sc-error">${esc(scanState.error)}</div>`;
    }

    if (scanState.loading && !scanState.items.length) {
      html += `<div class="empty" style="padding:36px 16px"><h3>${esc(t("Scanning installed programs…", "جارٍ فحص البرامج المثبتة…"))}</h3><p>${esc(t("Checking Start Menu, Registry, Store apps, games, and PATH tools.", "فحص قائمة ابدأ، السجل، تطبيقات المتجر، الألعاب، وأدوات PATH."))}</p></div>`;
    } else if (!rows.length) {
      html += `<div class="empty" style="padding:36px 16px"><h3>${esc(t("No matching programs", "لا توجد برامج مطابقة"))}</h3><p>${esc(t("Adjust your filter or toggle “Show already added”.", "عدّل الفلتر أو فعّل «إظهار المضافة مسبقاً»."))}</p></div>`;
    } else {
      html += `<div class="sc-actions-bar">
        <span class="muted">${esc(t(`${fmtNum(rows.length)} shown · ${fmtNum(selectedItems.length)} selected`, `عرض ${fmtNum(rows.length)} · محدد ${fmtNum(selectedItems.length)}`))}
          ${scanState.wingetLoading ? ` · ${esc(t("matching winget IDs…", "جارٍ مطابقة معرفات winget…"))}` : scanState.totalMs ? ` · ${fmtNum(scanState.totalMs)} ms` : ""}</span>
        <div class="sc-bulk">
          ${!isWizard ? `<select class="in sc-select" id="sc-ai-prov" aria-label="${esc(t("AI provider", "مزود الذكاء"))}" ${scanState.aiCategorizing ? "disabled" : ""}>${askList.map((p) => `<option value="${esc(p.id)}" ${activeAiProv === p.id ? "selected" : ""}>${esc(p.name)}</option>`).join("")}</select><button type="button" class="btn small" id="sc-cat-ai" ${scanState.aiCategorizing || scanState.loading ? "disabled" : ""}>${esc(scanState.aiCategorizing ? t("Categorising…", "جارٍ التصنيف…") : t("Categorise all w/ AI", "تصنيف المتبقي بالذكاء"))}</button>` : ""}
          <button type="button" class="btn small" id="sc-sel-vis">${esc(t("Select visible", "تحديد الظاهر"))}</button>
          <button type="button" class="btn small" id="sc-sel-none">${esc(t("Clear", "مسح التحديد"))}</button>
          ${!isWizard ? `<button type="button" class="btn small" id="sc-block-sel" ${selectedItems.length ? "" : "disabled"}>${esc(t(`Block updates (${fmtNum(selectedItems.length)})`, `حظر تحديثات (${fmtNum(selectedItems.length)})`))}</button>` : ""}
          ${!isWizard ? `<button type="button" class="btn small primary" id="sc-add-sel" ${selectedItems.length ? "" : "disabled"}>${esc(t(`Add selected (${fmtNum(selectedItems.length)})`, `إضافة المحدد (${fmtNum(selectedItems.length)})`))}</button>` : ""}
        </div>
      </div>`;

      html += `<div class="implist sc-list">`;
      for (const it of rows.slice(0, 250)) {
        const checked = scanState.selectedKeys.has(it.key);
        const disabled = it.inCatalog;
        const srcs = (it.sources || []).map((s) => `<span class="chip dim">${esc(EL.loc(s))}</span>`).join("");
        const wg = it.wingetId ? `<span class="chip">${esc(it.wingetId)}</span>` : "";
        const recent = it.recentStartMenu ? `<span class="chip ok">${esc(t("recent", "حديث"))}</span>` : "";
        const addedChip = it.inCatalog ? `<span class="chip">${esc(t("in launcher", "مضاف"))}</span>` : "";
        html += `<div class="improw sc-row ${disabled ? "sc-disabled" : ""}">
          <label>
            <input type="checkbox" data-sc-key="${esc(it.key)}" ${checked ? "checked" : ""} ${disabled ? "disabled" : ""}>
            <span class="in-name">${esc(it.name)}</span>
            <span class="chip dim">${esc(EL.loc(it.suggestedCat))}</span>
            ${recent}${addedChip}${srcs}${wg}
          </label>
          <div class="up-row-acts">
            <span class="in-sub" title="${esc(it.exe)}" style="max-width:210px">${esc(it.exe)}</span>
            ${!isWizard && it.kind !== "folder" && it.kind !== "repo" ? `<button type="button" class="btn small" data-sc-block="${esc(it.key)}" title="${esc(t("Add to Never-update blocklist", "إضافة لقائمة حظر التحديثات"))}">${esc(t("Block upd", "حظر التحديث"))}</button>` : ""}
            ${!isWizard && it.kind === "app" ? `<button type="button" class="btn small" data-sc-uninst="${esc(it.key)}">${esc(t("Uninstall", "إزالة"))}</button>` : ""}
          </div>
        </div>`;
      }
      if (rows.length > 250) {
        html += `<div class="sc-more">${esc(t(`Showing first 250 of ${fmtNum(rows.length)} matches — filter to narrow down.`, `عرض أول 250 من أصل ${fmtNum(rows.length)} — استخدم التصفية للتضييق.`))}</div>`;
      }
      html += `</div>`;
    }

    html += `</div>`;
    return html;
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
        for (const it of filteredItems()) {
          scanState.selectedKeys.add(it.key);
        }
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
    if (addSel) {
      addSel.onclick = () => addSelectedToCatalog();
    }

    const blockSel = container.querySelector("#sc-block-sel");
    if (blockSel) {
      blockSel.onclick = () => blockSelectedUpdates();
    }

    const aiProvSel = container.querySelector("#sc-ai-prov");
    if (aiProvSel) {
      aiProvSel.onchange = (e) => { scanState.aiProviderId = e.target.value; };
    }

    const catAiBtn = container.querySelector("#sc-cat-ai");
    if (catAiBtn) {
      catAiBtn.onclick = () => {
        const todo = scanState.items
          .filter((i) => i.suggestedCat === "Apps" || i.suggestedCat === "Other")
          .slice(0, 120)
          .map((i) => ({ key: i.key, name: i.name, publisher: i.publisher || "", kind: i.kind || "app", cat: i.suggestedCat || "Apps", exe: i.exe || "", wingetId: i.wingetId || "", aumid: i.aumid || "" }));
        if (!todo.length) {
          EL.toast(t("Every discovered program already has a specific category!", "جميع البرامج المكتشفة مصنفة بالفعل!"));
          return;
        }
        scanState.aiCategorizing = true;
        scanState.error = "";
        notifyOrRender();
        if (EL.PREVIEW) {
          setTimeout(() => onScanResult({ event: "categorized", ok: true, moves: todo.map((x) => ({ key: x.key, cat: "System" })) }), 200);
          return;
        }
        EL.mod("scanner", "categorizeAi", { items: todo, providerId: effectiveAiProviderId() });
      };
    }

    container.querySelectorAll("[data-sc-block]").forEach((btn) => {
      btn.onclick = () => {
        const item = scanState.items.find((x) => x.key === btn.dataset.scBlock);
        if (!item) return;
        const rule = cleanBlockRule(item);
        if (EL.PREVIEW) { EL.toast(t(`Preview — blocked updates for ${rule}`, `معاينة — حظر ${rule}`)); return; }
        EL.mod("updater", "blocklistAdd", { rule });
        EL.toast(t(`Blocked updates for ${item.name}`, `تم حظر تحديثات ${item.name}`));
      };
    });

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

  function cleanBlockRule(it) {
    const wid = String(it.wingetId || "").trim();
    if (wid && !wid.startsWith("ARP\\") && !wid.startsWith("MSIX\\")) return wid;
    return String(it.name || "").trim();
  }

  function blockSelectedUpdates() {
    const items = getSelectedItems();
    if (!items.length) return;
    const rules = items.map(cleanBlockRule).filter(Boolean);
    if (EL.PREVIEW) {
      EL.toast(t(`Preview — would block updates for ${fmtNum(rules.length)} app(s)`, `معاينة — سيتم حظر ${EL.arCount(rules.length, "app", true)}`));
      return;
    }
    EL.mod("updater", "blocklistAddMany", { rules });
    EL.toast(t(`Blocked updates for ${fmtNum(rules.length)} selected app(s)`, `تم حظر تحديثات ${EL.arCount(rules.length, "app", true)}`));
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
      <div class="sechead"><b>${EL.esc(t("Program scanner", "فاحص البرامج"))}</b>
        <span>${EL.esc(t("Start Menu · Registry · Store · CLI · Games · Winget", "قائمة ابدأ · السجل · المتجر · سطر الأوامر · الألعاب · Winget"))}</span>
      </div>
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
