(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const upState = {
    loading: false,
    applying: false,
    scanned: false,
    items: [],
    sources: [],
    errors: {},
    topgrade: { detected: false, configPath: "" },
    filterSrc: "all",
    onlyMicrosoft: false,
    q: "",
    showHidden: false,
    selectedKeys: new Set(),
    runElevated: false,
    createRestorePoint: false,
    preventAutoRestart: true,
    preventAutoLaunch: false,
    stopping: false,
    previewTimer: null,
    blocklist: ["onedrive", "python"],
    restartGuard: null,
    restartPrompt: null,
    restartCountdown: false,
    tracker: [],
    trackerOpen: true,
    failedMap: new Map(),
    logs: [],
    lastResult: null,
    notesCache: {},
    topgradeOpen: false,
    topgradeLoading: false,
    topgradeOutput: "",
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }
  function itemKey(it) { return `${it.source}:${it.id}`; }

  function extractMajor(ver) {
    const m = String(ver || "").trim().replace(/^[<>=~^v\s]+/, "").match(/^(\d+)/);
    return m ? m[1] : "";
  }

  function pendingCount() {
    return upState.items.filter((i) => !i.excluded && !i.held).length;
  }

  function scan() {
    upState.loading = true;
    upState.lastResult = null;
    if (EL.state.view === "updates" && !EL.state.q) EL.render();

    if (EL.PREVIEW) {
      setTimeout(() => {
        onMessage({
          event: "scanDone",
          ok: true,
          sources: [
            { id: "winget", name: "WinGet", detected: true, enabled: true },
            { id: "choco", name: "Chocolatey", detected: true, enabled: true },
            { id: "npm", name: "npm (global)", detected: true, enabled: true },
            { id: "uv", name: "uv tools", detected: true, enabled: true },
            { id: "pip", name: "pip (global, off by default)", detected: true, enabled: false },
          ],
          topgrade: { detected: false, configPath: "" },
          errors: {},
          items: [
            { source: "winget", id: "7zip.7zip", name: "7-Zip 25.01 (x64)", current: "25.01", available: "26.06", scope: "machine", needsAdmin: false, flags: ["major"], notesUrl: "", excluded: false, held: false, heldMajor: "" },
            { source: "winget", id: "Git.Git", name: "Git", current: "2.54.0", available: "2.56.1.2", scope: "machine", needsAdmin: false, flags: [], notesUrl: "", excluded: false, held: false, heldMajor: "" },
            { source: "choco", id: "Everything", name: "Everything", current: "1.4.11030", available: "1.4.11032", scope: "machine", needsAdmin: true, flags: [], notesUrl: "https://community.chocolatey.org/packages/Everything", excluded: false, held: false, heldMajor: "" },
            { source: "uv", id: "huggingface-hub", name: "huggingface-hub", current: "1.5.0", available: "2.8.0", scope: "user", needsAdmin: false, flags: ["major"], notesUrl: "https://pypi.org/project/huggingface-hub/", excluded: false, held: false, heldMajor: "" },
          ],
        });
      }, 150);
      return;
    }

    EL.mod("updater", "scan", {});
  }

  function ensureStarted() {
    if (!upState.scanned && !upState.loading) scan();
  }

  function isMicrosoftItem(it) {
    if (!it) return false;
    if (it.isMicrosoft) return true;
    const hay = `${it.id || ""} ${it.name || ""}`;
    return it.source !== "windows-update" && /\bmicrosoft\b|onedrive|msedge|webview2|msteams|powertoys|vcredist|dotnet|office\s?365|\bwsl\b|visual\s?studio|vscode/i.test(hay);
  }

  function filteredItems() {
    const q = upState.q.trim().toLowerCase();
    return upState.items.filter((it) => {
      if (!upState.showHidden && (it.excluded || it.held)) return false;
      if (upState.onlyMicrosoft && !isMicrosoftItem(it)) return false;
      if (upState.filterSrc !== "all" && it.source !== upState.filterSrc) return false;
      if (q) {
        const hay = `${it.name} ${it.id} ${it.source} ${it.current} ${it.available}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function getPreventAutoRestart() {
    const u = EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater;
    if (u && typeof u.preventAutoRestart === "boolean") return u.preventAutoRestart;
    return upState.preventAutoRestart !== false;
  }

  function getPreventAutoLaunch() {
    const u = EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater;
    if (u && typeof u.preventAutoLaunch === "boolean") return u.preventAutoLaunch;
    return upState.preventAutoLaunch === true;
  }

  function getBlocklist() {
    const u = EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater;
    if (u && Array.isArray(u.blocklist)) return u.blocklist;
    return upState.blocklist || ["onedrive", "python"];
  }

  function failedItemsList() {
    const out = [];
    for (const f of upState.failedMap.values()) {
      const cur = upState.items.find((x) => itemKey(x).toLowerCase() === f.key.toLowerCase());
      if (cur && (cur.excluded || cur.held)) continue;
      out.push(cur ? { ...f, source: cur.source, id: cur.id, name: cur.name, current: cur.current, available: cur.available } : f);
    }
    return out;
  }

  function canAdminRetry(source) {
    return source === "winget" || source === "chocolatey" || source === "windows-update";
  }

  function canInteractiveRetry(source) {
    return source === "winget";
  }

  function renderFailedItemButtons(item) {
    const { esc } = EL;
    const k = item.key || itemKey(item);
    return `
      <button type="button" class="btn small primary" data-up-retry="${esc(k)}">${esc(t("Retry", "إعادة المحاولة"))}</button>
      ${canAdminRetry(item.source) ? `<button type="button" class="btn small" data-up-retry-admin="${esc(k)}" title="${esc(t("Retry with administrator privileges", "إعادة المحاولة بصلاحيات المسؤول"))}">${esc(t("Admin", "مسؤول"))}</button>` : ""}
      ${canInteractiveRetry(item.source) ? `<button type="button" class="btn small" data-up-retry-ui="${esc(k)}" title="${esc(t("Run installer interactively (helps when silent upgrade has no matching installer)", "تشغيل المثبت تفاعلياً (مفيد عند فشل التحديث الصامت)"))}">${esc(t("Interactive", "تفاعلي"))}</button>` : ""}
      <button type="button" class="btn small" data-up-block-one="${esc(item.id)}" data-up-block-key="${esc(k)}" title="${esc(t("Never try updating this app again", "عدم محاولة تحديث هذا التطبيق مستقبلاً"))}">${esc(t("Block", "حظر"))}</button>`;
  }

  function renderFailedBanner() {
    if (upState.applying) return "";
    const failed = failedItemsList();
    if (!failed.length) return "";
    const { esc } = EL;
    const adminCount = failed.filter((x) => canAdminRetry(x.source)).length;
    const uiCount = failed.filter((x) => canInteractiveRetry(x.source)).length;
    return `<div class="up-restart-banner warn" id="up-failed-banner">
      <div class="up-rb-text">
        <b>${esc(t(`${fmtNum(failed.length)} failed update(s) ready to retry`, `${fmtNum(failed.length)} تحديث فاشل جاهز لإعادة المحاولة`))}</b>
        <span>${esc(t("Retry normally, run elevated (Admin), open interactive installer for WinGet, or add to blocklist.", "أعد المحاولة عادياً أو كمسؤول أو تفاعلياً عبر WinGet أو أضف للقائمة المحظورة."))}</span>
      </div>
      <div class="sc-bulk">
        <button type="button" class="btn small primary" id="up-retry-all">${esc(t(`Retry failed (${fmtNum(failed.length)})`, `إعادة الفاشلة (${fmtNum(failed.length)})`))}</button>
        ${adminCount > 0 ? `<button type="button" class="btn small" id="up-retry-all-admin">${esc(t(`Retry Admin (${fmtNum(adminCount)})`, `إعادة كمسؤول (${fmtNum(adminCount)})`))}</button>` : ""}
        ${uiCount > 0 ? `<button type="button" class="btn small" id="up-retry-all-ui">${esc(t(`Interactive WinGet (${fmtNum(uiCount)})`, `تفاعلي WinGet (${fmtNum(uiCount)})`))}</button>` : ""}
        <button type="button" class="btn small" id="up-failed-clear">${esc(t("Dismiss", "إخفاء"))}</button>
      </div>
    </div>`;
  }

  function startApplyTargets(target, opts) {
    if (!target || !target.length) return;
    const o = opts || {};
    const runElevated = typeof o.runElevated === "boolean" ? o.runElevated : upState.runElevated;
    const createRestorePoint = typeof o.createRestorePoint === "boolean" ? o.createRestorePoint : upState.createRestorePoint;
    const interactive = !!o.interactive;
    upState.applying = true;
    upState.stopping = false;
    upState.trackerOpen = true;
    for (const it of target) upState.failedMap.delete((it.key || itemKey(it)).toLowerCase());
    upState.tracker = target.map((it) => ({
      key: it.key || itemKey(it),
      source: it.source,
      id: it.id,
      name: it.name || it.id,
      current: it.current || "",
      available: it.available || "",
      status: "queued",
      stage: "queued",
      percent: 0,
      detail: t("Queued", "في الانتظار"),
      ok: null,
      rebootRequired: false,
    }));
    const modeNote = interactive ? " (interactive)" : runElevated ? " (admin)" : "";
    upState.logs = [`Starting sequential update for ${target.length} item(s)${modeNote}...`];
    upState.lastResult = null;
    EL.render();
    if (EL.PREVIEW) {
      let idx = 0;
      const step = () => {
        if (!upState.applying || upState.stopping) {
          onMessage({ event: "applyDone", ok: false, cancelled: true, okCount: idx, failCount: 0, remainingItems: target.slice(idx), tidiedCount: 0 });
          return;
        }
        if (idx >= target.length) {
          onMessage({ event: "applyDone", ok: true, okCount: target.length, failCount: 0, remainingItems: [], tidiedCount: 0 });
          return;
        }
        const cur = target[idx++];
        const k = cur.key || itemKey(cur);
        onMessage({ event: "itemStart", key: k, source: cur.source, id: cur.id, stage: "downloading", percent: 35, line: "14.0 MB / 40.0 MB" });
        upState.previewTimer = setTimeout(() => {
          onMessage({ event: "itemDone", key: k, source: cur.source, id: cur.id, ok: true, line: `${cur.id} updated.` });
          step();
        }, 180);
      };
      upState.previewTimer = setTimeout(step, 80);
      return;
    }
    EL.mod("updater", "apply", {
      keys: target.map((it) => it.key || itemKey(it)),
      runElevated,
      createRestorePoint,
      preventAutoRestart: getPreventAutoRestart(),
      preventAutoLaunch: getPreventAutoLaunch(),
      interactive,
    });
  }

  function trackerStageText(row) {
    if (row.stage === "done") return t("Updated ✓", "تم التحديث ✓");
    if (row.stage === "reboot") return t("Updated (reboot held)", "محدّث (التشغيل معلق)");
    if (row.stage === "failed") return t("Failed ✗", "فشل ✗");
    if (row.stage === "verifying") return t("Verifying…", "جارٍ التحقق…");
    if (row.stage === "installing") return t("Installing…", "جارٍ التثبيت…");
    if (row.stage === "downloading") {
      return typeof row.percent === "number"
        ? t(`Downloading ${fmtNum(row.percent)}%`, `جارٍ التنزيل ${fmtNum(row.percent)}%`)
        : t("Downloading…", "جارٍ التنزيل…");
    }
    return t("Queued", "في الانتظار");
  }

  function computeTrackerSummary() {
    const rows = upState.tracker || [];
    const total = rows.length;
    let done = 0, failed = 0, sum = 0;
    let activeRow = null;
    for (const r of rows) {
      if (r.status === "done") {
        done++;
        sum += 100;
      } else if (r.status === "failed") {
        failed++;
        sum += 100;
      } else if (r.status === "active") {
        if (!activeRow) activeRow = r;
        sum += typeof r.percent === "number" ? r.percent : 15;
      }
    }
    const completed = done + failed;
    const pct = total > 0 ? Math.min(100, Math.round(sum / total)) : 0;
    return { total, done, failed, completed, pct, activeRow };
  }

  function renderTrackerCard() {
    const rows = upState.tracker || [];
    if (!rows.length) return "";
    const { esc } = EL;
    const sum = computeTrackerSummary();
    const title = upState.applying
      ? (sum.activeRow
          ? t(`Updating ${fmtNum(sum.completed + (sum.completed < sum.total ? 1 : 0))} of ${fmtNum(sum.total)} — ${sum.activeRow.name}`,
              `جارٍ التحديث ${fmtNum(sum.completed + (sum.completed < sum.total ? 1 : 0))} من ${fmtNum(sum.total)} — ${sum.activeRow.name}`)
          : t(`Updating ${fmtNum(sum.total)} application(s)…`, `جارٍ تحديث ${EL.arCount(sum.total, "program", true)}…`))
      : t(`Progress summary: ${fmtNum(sum.done)}/${fmtNum(sum.total)} updated`, `ملخص التقدم: تم تحديث ${fmtNum(sum.done)}/${fmtNum(sum.total)}`);

    return `<div class="up-trk-card" id="up-tracker-card">
      <div class="up-trk-head">
        <b id="up-ov-title">${esc(title)}</b>
        <div class="sc-bulk" style="align-items:center">
          <span class="up-trk-counts" id="up-ov-counts">${esc(`${fmtNum(sum.pct)}% · ✓ ${fmtNum(sum.done)}${sum.failed ? ` · ✗ ${fmtNum(sum.failed)}` : ""}`)}</span>
          ${upState.applying ? `<button type="button" class="btn danger small" id="up-trk-stop" ${upState.stopping ? "disabled" : ""}>${esc(upState.stopping ? t("Stopping…", "جارٍ الإيقاف…") : t("Stop", "إيقاف"))}</button>` : ""}
          <button type="button" class="btn small" id="up-trk-toggle">${esc(upState.trackerOpen ? t("Collapse", "طي") : t("Show all", "عرض الكل"))}</button>
          ${!upState.applying ? `<button type="button" class="btn small" id="up-trk-clear">${esc(t("Dismiss", "إخفاء"))}</button>` : ""}
        </div>
      </div>
      <div class="up-pbar"><div class="up-pfill ${sum.failed && !upState.applying && !sum.done ? "bad" : !upState.applying && !sum.failed ? "ok" : ""}" id="up-ov-fill" style="width:${fmtNum(sum.pct)}%"></div></div>
      ${upState.trackerOpen ? `<div class="up-trk-list" id="up-tracker-list">
        ${rows.map((r) => {
          const isIndet = r.status === "active" && typeof r.percent !== "number";
          const fillPct = r.status === "done" || r.status === "failed" ? 100 : (typeof r.percent === "number" ? r.percent : 0);
          const fillCls = r.status === "done" ? "ok" : r.status === "failed" ? "bad" : isIndet ? "indet" : "";
          const badgeCls = r.status === "done" ? "ok" : (r.status === "failed" || r.stage === "reboot") ? "warn" : "";
          return `<div class="up-trk-row ${r.status === "active" ? "active" : ""}" data-trk-key="${esc(r.key)}">
            <div class="up-trk-top">
              <div class="up-trk-info">
                <b>${esc(r.name)}</b>
                <span class="chip dim">${esc(r.source)}</span>
                <span class="up-ver">${esc(EL.loc(r.current))} → <b>${esc(r.available)}</b></span>
              </div>
              <div class="up-trk-right">
                <span class="up-trk-detail" data-trk-detail>${esc(r.detail || "")}</span>
                <span class="chip ${badgeCls}" data-trk-badge>${esc(trackerStageText(r))}</span>
              </div>
            </div>
            <div class="up-pbar sm"><div class="up-pfill ${fillCls}" data-trk-fill style="width:${isIndet ? 38 : fmtNum(fillPct)}%"></div></div>
            ${!upState.applying && r.status === "failed" ? `<div class="up-trk-acts">${renderFailedItemButtons(r)}</div>` : ""}
          </div>`;
        }).join("")}
      </div>` : ""}
    </div>`;
  }

  function patchTrackerRowInDom(key) {
    const sum = computeTrackerSummary();
    const ovTitle = document.querySelector("#up-ov-title");
    const ovCounts = document.querySelector("#up-ov-counts");
    const ovFill = document.querySelector("#up-ov-fill");
    if (ovTitle) {
      ovTitle.textContent = upState.applying
        ? (sum.activeRow
            ? t(`Updating ${fmtNum(sum.completed + (sum.completed < sum.total ? 1 : 0))} of ${fmtNum(sum.total)} — ${sum.activeRow.name}`,
                `جارٍ التحديث ${fmtNum(sum.completed + (sum.completed < sum.total ? 1 : 0))} من ${fmtNum(sum.total)} — ${sum.activeRow.name}`)
            : t(`Updating ${fmtNum(sum.total)} application(s)…`, `جارٍ تحديث ${EL.arCount(sum.total, "program", true)}…`))
        : t(`Progress summary: ${fmtNum(sum.done)}/${fmtNum(sum.total)} updated`, `ملخص التقدم: تم تحديث ${fmtNum(sum.done)}/${fmtNum(sum.total)}`);
    }
    if (ovCounts) ovCounts.textContent = `${fmtNum(sum.pct)}% · ✓ ${fmtNum(sum.done)}${sum.failed ? ` · ✗ ${fmtNum(sum.failed)}` : ""}`;
    if (ovFill) ovFill.style.width = `${fmtNum(sum.pct)}%`;

    if (!key) return;
    const row = (upState.tracker || []).find((r) => r.key.toLowerCase() === String(key).toLowerCase());
    if (!row) return;
    const allRows = Array.from(document.querySelectorAll("#up-tracker-list [data-trk-key]"));
    const el = allRows.find((n) => (n.dataset.trkKey || "").toLowerCase() === row.key.toLowerCase());
    if (!el) return;

    el.className = `up-trk-row ${row.status === "active" ? "active" : ""}`;
    const det = el.querySelector("[data-trk-detail]");
    const badge = el.querySelector("[data-trk-badge]");
    const fill = el.querySelector("[data-trk-fill]");
    if (det) det.textContent = row.detail || "";
    if (badge) {
      const badgeCls = row.status === "done" ? "ok" : (row.status === "failed" || row.stage === "reboot") ? "warn" : "";
      badge.className = `chip ${badgeCls}`;
      badge.textContent = trackerStageText(row);
    }
    if (fill) {
      const isIndet = row.status === "active" && typeof row.percent !== "number";
      const fillPct = row.status === "done" || row.status === "failed" ? 100 : (typeof row.percent === "number" ? row.percent : 0);
      const fillCls = row.status === "done" ? "ok" : row.status === "failed" ? "bad" : isIndet ? "indet" : "";
      fill.className = `up-pfill ${fillCls}`;
      fill.style.width = `${isIndet ? 38 : fmtNum(fillPct)}%`;
    }
    if (row.status === "active" && el.scrollIntoView) {
      try { el.scrollIntoView({ block: "nearest" }); } catch (_) { }
    }
  }

  function renderBlocklistPanel() {
    const { esc } = EL;
    const list = getBlocklist();
    const allMsBlocked = list.some((r) => String(r).toLowerCase() === "microsoft" || String(r).toLowerCase() === "@microsoft");
    return `<div class="up-blocklist-wrap">
      <div class="up-bl-head">
        <b>${esc(t("Never-update blocklist", "قائمة الحظر (عدم التحديث أبداً)"))}</b>
        <div class="up-bl-form">
          <input class="in" id="up-bl-in" type="text" placeholder="${esc(t("Add app or package ID…", "أضف اسم برنامج أو معرّف…"))}">
          <button type="button" class="btn small" id="up-bl-add" ${upState.applying ? "disabled" : ""}>${esc(t("Block", "حظر"))}</button>
          <button type="button" class="btn small" id="up-bl-ms-pick" ${upState.applying ? "disabled" : ""}>${esc(t("Pick Microsoft apps…", "اختيار تطبيقات مايكروسوفت…"))}</button>
          <button type="button" class="btn small ${allMsBlocked ? "primary" : ""}" id="up-bl-ms-all" ${upState.applying ? "disabled" : ""}>${esc(allMsBlocked ? t("Unblock Microsoft all", "إلغاء حظر مايكروسوفت") : t("Block all Microsoft", "حظر كل مايكروسوفت"))}</button>
        </div>
      </div>
      <div class="up-bl-chips">
        ${list.length
          ? list.map((r) => `<span class="up-bl-chip"><span>${esc(r)}</span><button type="button" data-up-bl-del="${esc(r)}" title="${esc(t("Remove from blocklist", "إزالة من الحظر"))}" ${upState.applying ? "disabled" : ""}>×</button></span>`).join("")
          : `<span class="hint">${esc(t("No blocklist rules.", "لا توجد قواعد حظر."))}</span>`}
      </div>
    </div>`;
  }

  function gatherMicrosoftCandidates() {
    const map = new Map();
    const curBl = getBlocklist().map((x) => String(x).toLowerCase());
    const addCandidate = (name, rule, sourceLabel, currentVer, availVer) => {
      const r = String(rule || "").trim();
      if (!r) return;
      const k = r.toLowerCase();
      if (map.has(k)) return;
      const blocked = curBl.some((b) => b === "microsoft" || b === "@microsoft" || k === b || (b.length >= 4 && (k.includes(b) || String(name).toLowerCase().includes(b))));
      map.set(k, { name: name || r, rule: r, source: sourceLabel, current: currentVer || "", available: availVer || "", blocked });
    };

    for (const it of (upState.items || [])) {
      if (isMicrosoftItem(it)) addCandidate(it.name, it.id, it.source, it.current, it.available);
    }

    const scanItems = EL.views.scanner && EL.views.scanner.state && Array.isArray(EL.views.scanner.state.items)
      ? EL.views.scanner.state.items
      : [];
    for (const it of scanItems) {
      if (it.suggestedCat === "Microsoft") {
        const wid = String(it.wingetId || "").trim();
        const rule = wid && !wid.startsWith("ARP\\") && !wid.startsWith("MSIX\\") ? wid : it.name;
        addCandidate(it.name, rule, (it.sources || [])[0] || "pc", "", "");
      }
    }

    const defaults = [
      ["Microsoft OneDrive", "Microsoft.OneDrive"],
      ["Microsoft Edge", "Microsoft.Edge"],
      ["Microsoft Edge WebView2 Runtime", "Microsoft.EdgeWebView2Runtime"],
      ["Microsoft Teams", "Microsoft.Teams"],
      ["Microsoft 365 / Office", "Microsoft.Office"],
      ["Microsoft Copilot", "copilot"],
      ["Windows Subsystem for Linux", "Microsoft.WSL"],
      ["PowerToys", "Microsoft.PowerToys"],
      ["Xbox / Gaming App", "Microsoft.GamingApp"],
      ["Microsoft Store", "Microsoft.WindowsStore"],
    ];
    for (const [n, r] of defaults) addCandidate(n, r, "known", "", "");

    return Array.from(map.values()).sort((a, b) => a.name.localeCompare(b.name));
  }

  function openMicrosoftPickerModal() {
    const { esc } = EL;
    const rows = gatherMicrosoftCandidates();
    const scanEmpty = !(EL.views.scanner && EL.views.scanner.state && EL.views.scanner.state.items && EL.views.scanner.state.items.length);

    const modalHtml = `<div class="modal" style="width:min(660px,100%)">
      <header>
        <h2>${esc(t("Microsoft apps — choose updates to block", "تطبيقات مايكروسوفت — اختر ما تريد حظر تحديثه"))}</h2>
        <button type="button" class="x" data-close>×</button>
      </header>
      <div class="content">
        <p class="hint" style="margin-top:0">${esc(t("All detected Microsoft apps on this PC and pending Microsoft updates are listed below. Checked items will be added to your Never-update blocklist.", "جميع تطبيقات مايكروسوفت المكتشفة والتحديثات المعلقة بالأسفل. المحدد يُضاف لقائمة عدم التحديث أبداً."))}</p>
        <div class="sc-bulk" style="margin-bottom:8px">
          <button type="button" class="btn small" id="ms-pick-all">${esc(t("Select all", "تحديد الكل"))}</button>
          <button type="button" class="btn small" id="ms-pick-none">${esc(t("Clear", "مسح"))}</button>
          ${scanEmpty ? `<button type="button" class="btn small" id="ms-pick-scan">${esc(t("Scan full PC Microsoft apps", "فحص كامل برامج مايكروسوفت"))}</button>` : ""}
        </div>
        <div class="implist" style="max-height:330px;overflow-y:auto" id="ms-pick-list">
          ${rows.map((r, idx) => `<div class="improw">
            <label>
              <input type="checkbox" data-ms-rule="${esc(r.rule)}" ${r.blocked ? "checked" : ""}>
              <span class="in-name">${esc(r.name)}</span>
              <span class="chip dim">${esc(r.rule)}</span>
              ${r.available ? `<span class="up-ver">${esc(EL.loc(r.current))} → <b>${esc(r.available)}</b></span>` : `<span class="chip dim">${esc(r.source)}</span>`}
              ${r.blocked ? `<span class="chip warn">${esc(t("blocked", "محظور"))}</span>` : ""}
            </label>
          </div>`).join("")}
        </div>
      </div>
      <footer>
        <span class="spacer"></span>
        <button type="button" class="btn" data-close>${esc(t("Cancel", "إلغاء"))}</button>
        <button type="button" class="btn primary" id="ms-pick-apply">${esc(t("Block selected", "حظر المحدد"))}</button>
      </footer>
    </div>`;

    EL.openModal(modalHtml, (ov) => {
      const selAll = ov.querySelector("#ms-pick-all");
      if (selAll) selAll.onclick = () => ov.querySelectorAll("[data-ms-rule]").forEach((c) => { c.checked = true; });
      const selNone = ov.querySelector("#ms-pick-none");
      if (selNone) selNone.onclick = () => ov.querySelectorAll("[data-ms-rule]").forEach((c) => { c.checked = false; });
      const scanBtn = ov.querySelector("#ms-pick-scan");
      if (scanBtn) {
        scanBtn.onclick = () => {
          EL.closeModal();
          if (EL.views.scanner) {
            EL.views.scanner.state.filterCat = "Microsoft";
            EL.views.scanner.startScan({ withWinget: true });
          }
          EL.state.view = "scanner";
          EL.render();
        };
      }
      const apply = ov.querySelector("#ms-pick-apply");
      if (apply) {
        apply.onclick = () => {
          const rules = Array.from(ov.querySelectorAll("[data-ms-rule]:checked")).map((c) => c.dataset.msRule).filter(Boolean);
          EL.closeModal();
          if (!rules.length) return;
          if (EL.PREVIEW) {
            const list = getBlocklist().slice();
            for (const r of rules) if (!list.some((x) => x.toLowerCase() === r.toLowerCase())) list.push(r);
            upState.blocklist = list;
            EL.render();
            return;
          }
          EL.mod("updater", "blocklistAddMany", { rules });
          EL.toast(t(`Added ${fmtNum(rules.length)} Microsoft rule(s) to blocklist`, `تمت إضافة ${fmtNum(rules.length)} قاعدة حظر`));
        };
      }
    });
  }

  function renderRestartBanner() {
    const { esc } = EL;
    const g = upState.restartGuard || {};
    const pr = upState.restartPrompt;
    if (!upState.restartCountdown && !g.restartScheduled && !g.shieldActive && !(pr && pr.recommended)) return "";

    if (upState.restartCountdown || g.restartScheduled) {
      return `<div class="up-restart-banner warn">
        <div class="up-rb-text">
          <b>${esc(t("Restart scheduled (10 s)", "تمت جدولة إعادة التشغيل (10 ثوانٍ)"))}</b>
          <span>${esc(t("Your PC will restart shortly unless you cancel.", "سيتم إعادة تشغيل الجهاز قريباً ما لم تقم بالإلغاء."))}</span>
        </div>
        <div class="sc-bulk">
          <button type="button" class="btn primary small" id="up-rb-cancel">${esc(t("Cancel restart", "إلغاء إعادة التشغيل"))}</button>
        </div>
      </div>`;
    }

    const blocked = (g.blockedCount || 0) > 0;
    const cls = blocked || (pr && pr.recommended) ? "warn" : "";
    const title = blocked
      ? t(`Blocked ${fmtNum(g.blockedCount)} automatic restart attempt(s)`, `تم منع ${fmtNum(g.blockedCount)} محاولة إعادة تشغيل تلقائية`)
      : (pr && pr.recommended)
        ? t("Restart recommended — holding auto-restarts", "يُنصح بإعادة التشغيل — التحديثات التلقائية معلقة")
        : t("Post-update restart shield active", "درع منع إعادة التشغيل التلقائي مفعّل");
    const sub = g.shieldActive
      ? t("Late background installers cannot reboot your PC until you choose or release the shield.", "لن تتمكن المثبتات الخلفية من إعادة التشغيل حتى تختار أو توقف الدرع.")
      : t("Updates completed; restart whenever you are ready.", "اكتملت التحديثات؛ يمكنك إعادة التشغيل متى شئت.");

    return `<div class="up-restart-banner ${cls}">
      <div class="up-rb-text">
        <b>${esc(title)}</b>
        <span>${esc(sub)}</span>
      </div>
      <div class="sc-bulk">
        <button type="button" class="btn small" id="up-rb-choose">${esc(t("Choose…", "اختيار…"))}</button>
        <button type="button" class="btn danger small" id="up-rb-now">${esc(t("Restart PC now", "إعادة التشغيل الآن"))}</button>
        ${g.shieldActive ? `<button type="button" class="btn small" id="up-rb-release">${esc(t("Release shield", "إيقاف الدرع"))}</button>` : ""}
      </div>
    </div>`;
  }

  function openRestartModal(promptData, applySummary) {
    if (!EL.openModal) return;
    const { esc } = EL;
    const g = (promptData && promptData.guard) || upState.restartGuard || {};
    const blocked = (promptData && promptData.blockedCount) || g.blockedCount || 0;
    const recommended = !!(promptData && promptData.recommended);
    const reasons = (promptData && Array.isArray(promptData.reasons) ? promptData.reasons : []).filter(Boolean);
    const okCount = applySummary ? (applySummary.okCount || 0) : 0;
    const failCount = applySummary ? (applySummary.failCount || 0) : 0;

    const heading = blocked > 0
      ? t("Blocked automatic restart — Choose now", "تم منع إعادة التشغيل التلقائي — اختر الإجراء")
      : recommended
        ? t("Updates finished — Restart recommended", "اكتملت التحديثات — يُنصح بإعادة التشغيل")
        : t("Updates finished — Restart PC?", "اكتملت التحديثات — هل تريد إعادة التشغيل؟");

    const summaryText = blocked > 0
      ? t(`Blocked ${fmtNum(blocked)} installer restart request(s). Nothing will restart without your approval.`,
          `تم منع ${fmtNum(blocked)} محاولة إعادة تشغيل من المثبت. لن يُعاد تشغيل الجهاز دون موافقتك.`)
      : applySummary
        ? t(`Updated ${fmtNum(okCount)} package(s)${failCount ? ` (${fmtNum(failCount)} failed)` : ""}. Do you want to restart your PC now or keep working?`,
            `تم تحديث ${EL.arCount(okCount, "package", true)}${failCount ? ` (${fmtNum(failCount)} فشل)` : ""}. هل تريد إعادة تشغيل الجهاز الآن أم المتابعة؟`)
        : t("An updater requested a system restart. Do you want to restart now or keep working?",
            "طلب أحد البرامج إعادة تشغيل النظام. هل تريد إعادة التشغيل الآن أم المتابعة؟");

    const modalHtml = `<div class="modal" style="width:min(490px,100%)">
      <header>
        <h2>${esc(heading)}</h2>
        <button class="x" id="up-m-x" title="${esc(t("Keep working", "المتابعة دون إعادة تشغيل"))}">×</button>
      </header>
      <div class="content">
        <p style="margin:0 0 10px">${esc(summaryText)}</p>
        ${reasons.length ? `<ul class="up-restart-reasons">${reasons.map((r) => `<li>${esc(r)}</li>`).join("")}</ul>` : ""}
        <small class="muted">${esc(t("Clicking Keep working cancels pending countdowns and guards against late background installers for 2 minutes.", "الضغط على المتابعة يلغي أي عداد حالي ويحمي الجهاز دقيقتين من المثبتات الخلفية المتأخرة."))}</small>
      </div>
      <footer>
        <button class="btn primary" id="up-m-later">${esc(t("Keep working (Don't restart)", "المتابعة (عدم إعادة التشغيل)"))}</button>
        <button class="btn danger" id="up-m-now">${esc(t("Restart PC now", "إعادة التشغيل الآن"))}</button>
      </footer>
    </div>`;

    const decideLater = () => {
      EL.closeModal();
      upState.restartCountdown = false;
      if (!EL.PREVIEW) EL.mod("updater", "restartDecision", { choice: "later" });
      else EL.toast(t("Staying on Windows without restarting.", "المتابعة دون إعادة تشغيل."));
      EL.render();
    };

    EL.openModal(modalHtml, (ov) => {
      const xBtn = ov.querySelector("#up-m-x");
      const laterBtn = ov.querySelector("#up-m-later");
      const nowBtn = ov.querySelector("#up-m-now");
      ov.onmousedown = (e) => { if (e.target === ov) decideLater(); };
      if (xBtn) xBtn.onclick = decideLater;
      if (laterBtn) laterBtn.onclick = decideLater;
      if (nowBtn) {
        nowBtn.onclick = () => {
          EL.closeModal();
          upState.restartCountdown = true;
          if (!EL.PREVIEW) EL.mod("updater", "restartDecision", { choice: "restart-now" });
          else EL.toast(t("Preview — would schedule PC restart (10 s).", "معاينة — سيتم جدولة إعادة التشغيل."));
          EL.render();
        };
      }
    });
  }

  function render() {
    const { esc } = EL;
    const rows = filteredItems();
    const eligible = upState.items.filter((i) => !i.excluded && !i.held);
    const msCount = upState.items.filter((i) => isMicrosoftItem(i)).length;
    const selectedCount = eligible.filter((i) => upState.selectedKeys.has(itemKey(i))).length;
    const hiddenCount = upState.items.filter((i) => i.excluded || i.held).length;
    const wuStatus = EL.views.wushield && EL.views.wushield.getStatus ? EL.views.wushield.getStatus() : null;

    let html = `<section class="section">
      <div class="sechead">
        <b>${esc(t("Setup Updater", "محدّث النظام"))}</b>
        <span>${esc(t(`${fmtNum(eligible.length)} pending`, `${fmtNum(eligible.length)} متاح للتحديث`))}</span>
        <button type="button" class="btn small" id="up-startup-open">${esc(t("Startup apps…", "تطبيقات بدء التشغيل…"))}</button>
        <button type="button" class="btn small" id="up-wu-open">${esc(wuStatus ? `🛡 ${EL.loc(wuStatus.classification)}` : t("WU Shield", "درع تحديث Windows"))}</button>
        <button type="button" class="btn small" id="up-rescan" ${upState.loading || upState.applying ? "disabled" : ""}>${esc(upState.loading ? t("Scanning…", "جارٍ الفحص…") : t("Scan updates", "فحص التحديثات"))}</button>
      </div>`;

    html += `<div class="up-wrap">
      <div class="sc-toolbar">
        <input class="in sc-search" id="up-q" type="search" value="${esc(upState.q)}" placeholder="${esc(t("Filter packages, IDs, sources…", "تصفية الحزم والمعرّفات والمصادر…"))}">
        <select class="in sc-select" id="up-src" aria-label="${esc(t("Filter by source", "تصفية حسب المصدر"))}">
          <option value="all" ${upState.filterSrc === "all" ? "selected" : ""}>${esc(t("All sources", "كل المصادر"))}</option>
          ${upState.sources.filter((s) => s.detected && s.enabled).map((s) =>
            `<option value="${esc(s.id)}" ${upState.filterSrc === s.id ? "selected" : ""}>${esc(EL.loc(s.name))}</option>`
          ).join("")}
        </select>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-only-ms" ${upState.onlyMicrosoft ? "checked" : ""}> ${esc(t(`Microsoft only (${fmtNum(msCount)})`, `مايكروسوفت فقط (${fmtNum(msCount)})`))}</label>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-show-hidden" ${upState.showHidden ? "checked" : ""}> ${esc(t(`Excluded/held (${fmtNum(hiddenCount)})`, `المستبعد/المثبت (${fmtNum(hiddenCount)})`))}</label>
      </div>`;

    if (upState.sources.length) {
      html += `<div class="up-sources">${upState.sources.map((s) =>
        `<label class="wiz-pill ${s.detected ? "det" : ""}" title="${esc(s.detected ? EL.loc(s.name) : t("Not installed on PATH", "غير مثبت"))}">
          <input type="checkbox" data-up-src-toggle="${esc(s.id)}" ${s.enabled ? "checked" : ""} ${!s.detected || upState.applying ? "disabled" : ""}>
          <span>${esc(EL.loc(s.name))}</span>
          ${!s.detected ? `<small>${esc(t("absent", "غير موجود"))}</small>` : ""}
        </label>`
      ).join("")}</div>`;
    }

    const errEntries = Object.entries(upState.errors || {});
    if (errEntries.length) {
      html += `<div class="sc-error">${errEntries.map(([src, msg]) => `<div><b>${esc(src)}:</b> ${esc(msg)}</div>`).join("")}</div>`;
    }

    const preventRestart = getPreventAutoRestart();
    const preventLaunch = getPreventAutoLaunch();
    html += `<div class="sc-actions-bar">
      <div class="up-opts">
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-no-reboot" ${preventRestart ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Ask before restarting (block auto-reboots)", "اسألني قبل إعادة التشغيل (منع الإعادة التلقائية)"))}</label>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-no-launch" ${preventLaunch ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Close background apps that installers start", "إغلاق تطبيقات الخلفية التي تشغّلها المثبتات"))}</label>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-elev" ${upState.runElevated ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Run winget elevated (one UAC prompt)", "تشغيل winget بصلاحيات المسؤول"))}</label>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-rp" ${upState.createRestorePoint ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Create restore point first", "إنشاء نقطة استعادة أولاً"))}</label>
      </div>
      <div class="sc-bulk">
        <button type="button" class="btn small" id="up-sel-vis" ${upState.applying ? "disabled" : ""}>${esc(t("Select visible", "تحديد الظاهر"))}</button>
        <button type="button" class="btn small" id="up-sel-none" ${upState.applying ? "disabled" : ""}>${esc(t("Clear", "مسح"))}</button>
        ${upState.applying ? `<button type="button" class="btn danger small" id="up-stop" ${upState.stopping ? "disabled" : ""}>${esc(upState.stopping ? t("Stopping…", "جارٍ الإيقاف…") : t("Stop updates", "إيقاف التحديثات"))}</button>` : ""}
        <button type="button" class="btn primary small" id="up-apply" ${upState.applying || !eligible.length ? "disabled" : ""}>
          ${esc(upState.applying
            ? t("Updating…", "جارٍ التحديث…")
            : selectedCount > 0
              ? t(`Update selected (${fmtNum(selectedCount)})`, `تحديث المحدد (${fmtNum(selectedCount)})`)
              : t(`Update all (${fmtNum(eligible.length)})`, `تحديث الكل (${fmtNum(eligible.length)})`))}
        </button>
      </div>
    </div>`;

    html += renderRestartBanner();
    html += renderTrackerCard();
    html += renderFailedBanner();
    html += renderBlocklistPanel();

    if (upState.loading && !upState.items.length) {
      html += `<div class="empty" style="padding:36px 16px"><h3>${esc(t("Checking package managers and Windows Update…", "جارٍ فحص مديري الحزم وتحديثات Windows…"))}</h3></div>`;
    } else if (!rows.length) {
      html += `<div class="empty" style="padding:36px 16px"><h3>${esc(upState.scanned ? t("Everything looks up to date", "كل شيء محدث") : t("No pending updates", "لا توجد تحديثات معلقة"))}</h3></div>`;
    } else {
      const grouped = new Map();
      for (const it of rows) {
        if (!grouped.has(it.source)) grouped.set(it.source, []);
        grouped.get(it.source).push(it);
      }

      for (const [src, list] of grouped.entries()) {
        const srcMeta = upState.sources.find((s) => s.id === src);
        html += `<div class="up-group">
          <div class="up-ghead"><b>${esc(EL.loc(srcMeta ? srcMeta.name : src))}</b><span>${fmtNum(list.length)}</span></div>
          <div class="implist">`;

        for (const it of list) {
          const k = itemKey(it);
          const checked = upState.selectedKeys.has(k);
          const disabled = it.excluded || it.held || upState.applying;
          const flags = (it.flags || []).map((f) => {
            const cls = f === "app-running" || f === "reboot-likely" || f === "dev-runtime" ? "warn" : "";
            return `<span class="chip ${cls}">${esc(EL.loc(f))}</span>`;
          }).join("");
          const adminChip = it.needsAdmin ? `<span class="chip">UAC</span>` : "";
          const holdChip = it.held ? `<span class="chip warn">${esc(t(`held v${it.heldMajor}`, `مثبت v${it.heldMajor}`))}</span>` : "";
          const exclChip = it.blocklisted
            ? `<span class="chip warn">${esc(t("blocklisted", "محظور"))}</span>`
            : it.excluded ? `<span class="chip dim">${esc(t("excluded", "مستبعد"))}</span>` : "";
          const maj = extractMajor(it.available);
          const noteUrl = upState.notesCache[k] || it.notesUrl;
          const failInfo = upState.failedMap.get(k.toLowerCase());
          const failChip = failInfo ? `<span class="chip warn">${esc(t("Failed", "فشل"))}</span>` : "";
          const msChip = isMicrosoftItem(it) ? `<span class="chip">Microsoft</span>` : "";

          html += `<div class="improw up-row ${it.excluded || it.held ? "sc-disabled" : ""}">
            <label>
              <input type="checkbox" data-up-key="${esc(k)}" ${checked ? "checked" : ""} ${disabled ? "disabled" : ""}>
              <span class="in-name">${esc(it.name)}</span>
              <span class="chip dim">${esc(it.id)}</span>
              <span class="up-ver">${esc(EL.loc(it.current))} → <b>${esc(it.available)}</b></span>
              ${msChip}${adminChip}${flags}${holdChip}${exclChip}${failChip}
            </label>
            <div class="up-row-acts">
              ${!upState.applying && failInfo ? renderFailedItemButtons(it) : ""}
              ${!upState.applying && !failInfo && !it.blocklisted ? `<button type="button" class="btn small" data-up-block-one="${esc(it.id)}" data-up-block-key="${esc(k)}" title="${esc(t("Add to Never-update blocklist", "إضافة لقائمة عدم التحديث أبداً"))}">${esc(t("Block", "حظر"))}</button>` : ""}
              ${noteUrl
                ? `<a class="btn small up-link" href="${esc(noteUrl)}" target="_blank" rel="noopener">${esc(t("Notes", "ملاحظات"))}</a>`
                : `<button type="button" class="btn small" data-up-notes="${esc(k)}">${esc(t("Notes", "ملاحظات"))}</button>`}
              ${maj ? `<button type="button" class="btn small" data-up-hold="${esc(k)}" data-up-maj="${esc(maj)}" data-up-held="${it.held ? "1" : "0"}">${esc(it.held ? t("Unhold", "إلغاء التثبيت") : t(`Hold v${maj}`, `تثبيت v${maj}`))}</button>` : ""}
              <button type="button" class="btn small" data-up-excl="${esc(k)}" data-up-is-excl="${it.excluded ? "1" : "0"}">${esc(it.excluded ? t("Include", "تضمين") : t("Exclude", "استبعاد"))}</button>
            </div>
            ${failInfo && failInfo.message ? `<div class="up-fail-msg">${esc(failInfo.message)}</div>` : ""}
          </div>`;
        }
        html += `</div></div>`;
      }
    }

    if (upState.lastResult && upState.lastResult.tidiedCount > 0) {
      html += `<div class="banner">
        <div><b>${fmtNum(upState.lastResult.tidiedCount)}</b> ${esc(t("new desktop shortcut(s) auto-tidied into Inbox", "اختصار جديد على سطح المكتب تم نقله إلى الوارد"))}</div>
        <button type="button" class="btn small" id="up-undo-tidy" data-batch="${esc(upState.lastResult.tidyBatch)}">${esc(t("Undo", "تراجع"))}</button>
      </div>`;
    }

    if (upState.logs.length) {
      html += `<div class="up-console-wrap">
        <div class="up-ghead"><b>${esc(t("Update log", "سجل التحديث"))}</b><button type="button" class="btn small" id="up-clear-log">${esc(t("Clear", "مسح"))}</button></div>
        <pre class="up-console" id="up-console">${esc(upState.logs.slice(-200).join("\n"))}</pre>
      </div>`;
    }

    if (upState.topgrade && upState.topgrade.detected) {
      html += `<div class="up-adv">
        <button type="button" class="btn small" id="up-tg-toggle">${esc(t("Advanced: topgrade", "متقدم: topgrade"))} ${upState.topgradeOpen ? "▾" : "▸"}</button>
        ${upState.topgradeOpen ? `<div class="up-adv-body">
          <div class="hint">${esc(upState.topgrade.configPath ? t(`Using config: ${upState.topgrade.configPath}`, `الملف المستخدم: ${upState.topgrade.configPath}`) : t("Uses default topgrade configuration.", "يستخدم إعدادات topgrade الافتراضية."))}</div>
          <div class="sc-bulk" style="margin:8px 0">
            <button type="button" class="btn small" id="up-tg-dry" ${upState.topgradeLoading ? "disabled" : ""}>${esc(upState.topgradeLoading ? t("Running dry-run…", "جارٍ المعاينة…") : t("Dry-run preview", "معاينة تجريبية"))}</button>
            <button type="button" class="btn small primary" id="up-tg-run">${esc(t("Run topgrade in terminal", "تشغيل topgrade في الطرفية"))}</button>
          </div>
          ${upState.topgradeOutput ? `<pre class="up-console">${esc(upState.topgradeOutput)}</pre>` : ""}
        </div>` : ""}
      </div>`;
    }

    html += `<div class="hint" style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;padding-top:6px;border-top:1px solid var(--border)">
      <span>${esc(t("Integrations invoke your local WinGet (Microsoft), Chocolatey Software, Scoop, npm/pnpm (OpenJS), uv (Astral), pip (PyPA), Cargo (Rust), and topgrade-rs. All trademarks belong to their respective owners.", "التكاملات تستدعي أدواتك المثبتة: WinGet (مايكروسوفت)، Chocolatey، Scoop، npm/pnpm، uv (Astral)، pip، Cargo، وtopgrade-rs. كافة العلامات مملوكة لأصحابها."))}</span>
      <button type="button" class="btn small" id="up-view-credits">${esc(t("Credits & Notices", "الحقوق والإسناد"))}</button>
    </div>`;

    html += `</div></section>`;
    return html;
  }

  function bind(mainEl) {
    const qInput = mainEl.querySelector("#up-q");
    if (qInput) {
      qInput.oninput = (e) => {
        upState.q = e.target.value;
        const caret = e.target.selectionStart;
        EL.render();
        const next = mainEl.querySelector("#up-q");
        if (next) { next.focus(); try { next.setSelectionRange(caret, caret); } catch (_) { } }
      };
    }

    const srcSel = mainEl.querySelector("#up-src");
    if (srcSel) srcSel.onchange = (e) => { upState.filterSrc = e.target.value; EL.render(); };

    const onlyMs = mainEl.querySelector("#up-only-ms");
    if (onlyMs) onlyMs.onchange = (e) => { upState.onlyMicrosoft = e.target.checked; EL.render(); };

    const showHidden = mainEl.querySelector("#up-show-hidden");
    if (showHidden) showHidden.onchange = (e) => { upState.showHidden = e.target.checked; EL.render(); };

    const rescan = mainEl.querySelector("#up-rescan");
    if (rescan) rescan.onclick = () => scan();

    const startupBtn = mainEl.querySelector("#up-startup-open");
    if (startupBtn) startupBtn.onclick = () => { if (EL.views.uninstall && EL.views.uninstall.openStartupManager) EL.views.uninstall.openStartupManager(); };

    const wuBtn = mainEl.querySelector("#up-wu-open");
    if (wuBtn) wuBtn.onclick = () => { if (EL.views.wushield) EL.views.wushield.openModal(); };

    const creditsBtn = mainEl.querySelector("#up-view-credits");
    if (creditsBtn) creditsBtn.onclick = () => { if (EL.openSettings) EL.openSettings("credits"); };

    const requestStop = () => {
      if (!upState.applying || upState.stopping) return;
      upState.stopping = true;
      EL.render();
      if (EL.PREVIEW) {
        if (upState.previewTimer) clearTimeout(upState.previewTimer);
        onMessage({ event: "applyDone", ok: false, cancelled: true, okCount: 0, failCount: 0, remainingItems: upState.items, tidiedCount: 0 });
        return;
      }
      EL.mod("updater", "cancelApply", {});
      EL.toast(t("Stopping updates…", "جارٍ إيقاف التحديثات…"));
    };
    const stopBtn = mainEl.querySelector("#up-stop");
    if (stopBtn) stopBtn.onclick = requestStop;
    const trkStopBtn = mainEl.querySelector("#up-trk-stop");
    if (trkStopBtn) trkStopBtn.onclick = requestStop;

    const noLaunchChk = mainEl.querySelector("#up-no-launch");
    if (noLaunchChk) {
      noLaunchChk.onchange = (e) => {
        const on = e.target.checked;
        upState.preventAutoLaunch = on;
        if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) {
          EL.state.cfg.settings.updater.preventAutoLaunch = on;
        }
        if (!EL.PREVIEW) EL.mod("updater", "setPreventAutoLaunch", { enabled: on });
        EL.render();
      };
    }

    const noRebootChk = mainEl.querySelector("#up-no-reboot");
    if (noRebootChk) {
      noRebootChk.onchange = (e) => {
        const on = e.target.checked;
        upState.preventAutoRestart = on;
        if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) {
          EL.state.cfg.settings.updater.preventAutoRestart = on;
        }
        if (!EL.PREVIEW) EL.mod("updater", "setPreventAutoRestart", { enabled: on });
        EL.render();
      };
    }

    const rbCancel = mainEl.querySelector("#up-rb-cancel");
    if (rbCancel) {
      rbCancel.onclick = () => {
        upState.restartCountdown = false;
        if (!EL.PREVIEW) EL.mod("updater", "restartDecision", { choice: "cancel-restart" });
        EL.render();
      };
    }
    const rbChoose = mainEl.querySelector("#up-rb-choose");
    if (rbChoose) {
      rbChoose.onclick = () => openRestartModal(upState.restartPrompt || { guard: upState.restartGuard, recommended: true }, upState.lastResult);
    }
    const rbNow = mainEl.querySelector("#up-rb-now");
    if (rbNow) {
      rbNow.onclick = () => openRestartModal({
        guard: upState.restartGuard,
        recommended: true,
        reasons: [t("Confirm whether you want to restart your PC right now.", "أكّد ما إذا كنت تريد إعادة تشغيل الجهاز الآن.")],
      }, upState.lastResult);
    }
    const rbRelease = mainEl.querySelector("#up-rb-release");
    if (rbRelease) {
      rbRelease.onclick = () => {
        upState.restartPrompt = null;
        if (!EL.PREVIEW) EL.mod("updater", "restartDecision", { choice: "release" });
        EL.render();
      };
    }

    const elevChk = mainEl.querySelector("#up-elev");
    if (elevChk) elevChk.onchange = (e) => { upState.runElevated = e.target.checked; };

    const rpChk = mainEl.querySelector("#up-rp");
    if (rpChk) rpChk.onchange = (e) => { upState.createRestorePoint = e.target.checked; };

    const selVis = mainEl.querySelector("#up-sel-vis");
    if (selVis) {
      selVis.onclick = () => {
        for (const it of filteredItems()) {
          if (!it.excluded && !it.held) upState.selectedKeys.add(itemKey(it));
        }
        EL.render();
      };
    }

    const selNone = mainEl.querySelector("#up-sel-none");
    if (selNone) selNone.onclick = () => { upState.selectedKeys.clear(); EL.render(); };

    const applyBtn = mainEl.querySelector("#up-apply");
    if (applyBtn) {
      applyBtn.onclick = () => {
        const eligible = upState.items.filter((i) => !i.excluded && !i.held);
        const picked = eligible.filter((i) => upState.selectedKeys.has(itemKey(i)));
        startApplyTargets(picked.length > 0 ? picked : eligible);
      };
    }

    const findTargetByKey = (k) => {
      const low = String(k || "").toLowerCase();
      return upState.items.find((x) => itemKey(x).toLowerCase() === low)
        || upState.failedMap.get(low)
        || (upState.tracker || []).find((x) => x.key.toLowerCase() === low)
        || null;
    };

    const retryAllBtn = mainEl.querySelector("#up-retry-all");
    if (retryAllBtn) retryAllBtn.onclick = () => startApplyTargets(failedItemsList());

    const retryAdminBtn = mainEl.querySelector("#up-retry-all-admin");
    if (retryAdminBtn) retryAdminBtn.onclick = () => startApplyTargets(failedItemsList().filter((x) => canAdminRetry(x.source)), { runElevated: true });

    const retryUiBtn = mainEl.querySelector("#up-retry-all-ui");
    if (retryUiBtn) retryUiBtn.onclick = () => startApplyTargets(failedItemsList().filter((x) => canInteractiveRetry(x.source)), { interactive: true });

    const failedClearBtn = mainEl.querySelector("#up-failed-clear");
    if (failedClearBtn) failedClearBtn.onclick = () => { upState.failedMap.clear(); EL.render(); };

    mainEl.querySelectorAll("[data-up-retry]").forEach((btn) => {
      btn.onclick = () => { const it = findTargetByKey(btn.dataset.upRetry); if (it) startApplyTargets([it]); };
    });
    mainEl.querySelectorAll("[data-up-retry-admin]").forEach((btn) => {
      btn.onclick = () => { const it = findTargetByKey(btn.dataset.upRetryAdmin); if (it) startApplyTargets([it], { runElevated: true }); };
    });
    mainEl.querySelectorAll("[data-up-retry-ui]").forEach((btn) => {
      btn.onclick = () => { const it = findTargetByKey(btn.dataset.upRetryUi); if (it) startApplyTargets([it], { interactive: true }); };
    });
    mainEl.querySelectorAll("[data-up-block-one]").forEach((btn) => {
      btn.onclick = () => {
        const rule = btn.dataset.upBlockOne;
        const k = btn.dataset.upBlockKey;
        if (k) upState.failedMap.delete(k.toLowerCase());
        if (EL.PREVIEW) {
          const list = getBlocklist().slice();
          if (!list.some((x) => x.toLowerCase() === String(rule).toLowerCase())) list.push(rule);
          upState.blocklist = list;
          if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) EL.state.cfg.settings.updater.blocklist = list;
          EL.render();
          return;
        }
        EL.mod("updater", "blocklistAdd", { rule });
      };
    });

    mainEl.querySelectorAll("[data-up-key]").forEach((chk) => {
      chk.onchange = () => {
        const k = chk.dataset.upKey;
        if (chk.checked) upState.selectedKeys.add(k);
        else upState.selectedKeys.delete(k);
        EL.render();
      };
    });

    mainEl.querySelectorAll("[data-up-src-toggle]").forEach((chk) => {
      chk.onchange = () => {
        EL.mod("updater", "setSource", { sourceId: chk.dataset.upSrcToggle, enabled: chk.checked });
        scan();
      };
    });

    mainEl.querySelectorAll("[data-up-excl]").forEach((btn) => {
      btn.onclick = () => {
        const exclude = btn.dataset.upIsExcl !== "1";
        EL.mod("updater", "exclude", { key: btn.dataset.upExcl, exclude });
      };
    });

    mainEl.querySelectorAll("[data-up-hold]").forEach((btn) => {
      btn.onclick = () => {
        const hold = btn.dataset.upHeld !== "1";
        EL.mod("updater", "holdMajor", { key: btn.dataset.upHold, major: btn.dataset.upMaj, hold });
      };
    });

    mainEl.querySelectorAll("[data-up-notes]").forEach((btn) => {
      btn.onclick = () => {
        const k = btn.dataset.upNotes;
        const idx = k.indexOf(":");
        if (idx <= 0) return;
        EL.mod("updater", "releaseNotes", { source: k.slice(0, idx), id: k.slice(idx + 1) });
      };
    });

    const undoTidy = mainEl.querySelector("#up-undo-tidy");
    if (undoTidy) {
      undoTidy.onclick = () => {
        EL.send("undoImport", { batch: undoTidy.dataset.batch });
        upState.lastResult = null;
        EL.render();
      };
    }

    const clrLog = mainEl.querySelector("#up-clear-log");
    if (clrLog) clrLog.onclick = () => { upState.logs = []; EL.render(); };

    const tgToggle = mainEl.querySelector("#up-tg-toggle");
    if (tgToggle) tgToggle.onclick = () => { upState.topgradeOpen = !upState.topgradeOpen; EL.render(); };

    const tgDry = mainEl.querySelector("#up-tg-dry");
    if (tgDry) tgDry.onclick = () => { upState.topgradeLoading = true; EL.render(); EL.mod("updater", "topgradeDryRun", {}); };

    const tgRun = mainEl.querySelector("#up-tg-run");
    if (tgRun) tgRun.onclick = () => EL.mod("updater", "topgradeRun", {});

    const blAdd = mainEl.querySelector("#up-bl-add");
    const blIn = mainEl.querySelector("#up-bl-in");
    const addBlRule = () => {
      const rule = blIn ? blIn.value.trim() : "";
      if (!rule) return;
      if (blIn) blIn.value = "";
      if (EL.PREVIEW) {
        const list = getBlocklist().slice();
        if (!list.some((x) => x.toLowerCase() === rule.toLowerCase())) list.push(rule);
        upState.blocklist = list;
        if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) EL.state.cfg.settings.updater.blocklist = list;
        EL.render();
        return;
      }
      EL.mod("updater", "blocklistAdd", { rule });
    };
    if (blAdd) blAdd.onclick = addBlRule;
    if (blIn) blIn.onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); addBlRule(); } };

    const msPickBtn = mainEl.querySelector("#up-bl-ms-pick");
    if (msPickBtn) msPickBtn.onclick = () => openMicrosoftPickerModal();

    const msAllBtn = mainEl.querySelector("#up-bl-ms-all");
    if (msAllBtn) {
      msAllBtn.onclick = () => {
        const list = getBlocklist();
        const hasMs = list.some((x) => String(x).toLowerCase() === "microsoft" || String(x).toLowerCase() === "@microsoft");
        if (EL.PREVIEW) {
          const next = hasMs ? list.filter((x) => String(x).toLowerCase() !== "microsoft" && String(x).toLowerCase() !== "@microsoft") : list.concat(["microsoft"]);
          upState.blocklist = next;
          if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) EL.state.cfg.settings.updater.blocklist = next;
          EL.render();
          return;
        }
        EL.mod("updater", hasMs ? "blocklistRemove" : "blocklistAdd", { rule: "microsoft" });
      };
    }
    mainEl.querySelectorAll("[data-up-bl-del]").forEach((btn) => {
      btn.onclick = () => {
        const rule = btn.dataset.upBlDel;
        if (EL.PREVIEW) {
          const list = getBlocklist().filter((x) => x.toLowerCase() !== String(rule).toLowerCase());
          upState.blocklist = list;
          if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater) EL.state.cfg.settings.updater.blocklist = list;
          EL.render();
          return;
        }
        EL.mod("updater", "blocklistRemove", { rule });
      };
    });

    const trkToggle = mainEl.querySelector("#up-trk-toggle");
    if (trkToggle) trkToggle.onclick = () => { upState.trackerOpen = !upState.trackerOpen; EL.render(); };

    const trkClear = mainEl.querySelector("#up-trk-clear");
    if (trkClear) trkClear.onclick = () => { upState.tracker = []; EL.render(); };

    const consoleEl = mainEl.querySelector("#up-console");
    if (consoleEl) consoleEl.scrollTop = consoleEl.scrollHeight;
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.error) {
      upState.loading = false;
      upState.applying = false;
      EL.toast(data.error, true);
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "scanDone") {
      upState.loading = false;
      upState.scanned = true;
      upState.items = data.items || [];
      upState.sources = data.sources || [];
      upState.errors = data.errors || {};
      if (data.topgrade) upState.topgrade = data.topgrade;
      if (typeof data.preventAutoRestart === "boolean") upState.preventAutoRestart = data.preventAutoRestart;
      if (typeof data.preventAutoLaunch === "boolean") upState.preventAutoLaunch = data.preventAutoLaunch;
      if (Array.isArray(data.blocklist)) {
        upState.blocklist = data.blocklist;
        if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater)
          EL.state.cfg.settings.updater.blocklist = data.blocklist;
      }
      if (data.restartGuard) upState.restartGuard = data.restartGuard;
      const pendingKeys = new Set(upState.items.filter((i) => !i.excluded && !i.held).map((i) => itemKey(i).toLowerCase()));
      for (const fk of Array.from(upState.failedMap.keys())) {
        if (!pendingKeys.has(fk)) upState.failedMap.delete(fk);
      }
      const n = pendingCount();
      if (data.background && n > 0 && EL.state.view !== "updates") {
        EL.toast(t(`${fmtNum(n)} package update(s) available`, `يتوفر ${fmtNum(n)} تحديث للحزم`), false, {
          label: t("Review", "مراجعة"),
          fn: () => { EL.state.view = "updates"; EL.render(); },
        });
      }
      EL.render();
      return;
    }

    if (data.event === "settingsUpdated" || data.event === "blocklistUpdated") {
      upState.items = data.items || upState.items;
      if (Array.isArray(data.blocklist)) {
        upState.blocklist = data.blocklist;
        if (EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.updater)
          EL.state.cfg.settings.updater.blocklist = data.blocklist;
      }
      for (const cur of upState.items) {
        if (cur.excluded || cur.held) upState.failedMap.delete(itemKey(cur).toLowerCase());
      }
      EL.render();
      return;
    }

    if (data.event === "log") {
      if (data.line) upState.logs.push(data.line);
      if (upState.logs.length > 500) upState.logs = upState.logs.slice(-400);
      const con = document.querySelector("#up-console");
      if (con) {
        con.textContent = upState.logs.slice(-200).join("\n");
        con.scrollTop = con.scrollHeight;
      } else if (EL.state.view === "updates") {
        EL.render();
      }
      return;
    }

    if (data.event === "applyStart" && Array.isArray(data.items)) {
      upState.applying = true;
      upState.trackerOpen = true;
      for (const it of data.items) upState.failedMap.delete((it.key || `${it.source}:${it.id}`).toLowerCase());
      upState.tracker = data.items.map((it) => ({
        key: it.key || `${it.source}:${it.id}`,
        source: it.source,
        id: it.id,
        name: it.name || it.id,
        current: it.current || "",
        available: it.available || "",
        status: "queued",
        stage: "queued",
        percent: 0,
        detail: t("Queued", "في الانتظار"),
        ok: null,
        rebootRequired: false,
      }));
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "itemStart") {
      const k = data.key || `${data.source}:${data.id}`;
      const row = (upState.tracker || []).find((r) => r.key.toLowerCase() === k.toLowerCase());
      if (row) {
        row.status = "active";
        row.stage = data.stage || "downloading";
        row.percent = typeof data.percent === "number" ? data.percent : 0;
        row.detail = data.line || "";
        if (document.querySelector("#up-tracker-card")) patchTrackerRowInDom(k);
        else if (EL.state.view === "updates") EL.render();
      }
      return;
    }

    if (data.event === "itemProgress") {
      const k = data.key || `${data.source}:${data.id}`;
      const row = (upState.tracker || []).find((r) => r.key.toLowerCase() === k.toLowerCase());
      if (row && row.status !== "done" && row.status !== "failed") {
        row.status = "active";
        if (data.stage) row.stage = data.stage;
        if (typeof data.percent === "number") row.percent = data.percent;
        else if (data.stage === "verifying" || data.stage === "installing") row.percent = null;
        if (data.line) row.detail = data.line;
        if (document.querySelector("#up-tracker-card")) patchTrackerRowInDom(k);
      }
      return;
    }

    if (data.event === "itemDone") {
      const k = data.key || `${data.source}:${data.id}`;
      const low = k.toLowerCase();
      const row = (upState.tracker || []).find((r) => r.key.toLowerCase() === low);
      if (row) {
        row.status = data.ok ? "done" : "failed";
        row.stage = data.ok ? (data.rebootRequired ? "reboot" : "done") : "failed";
        row.percent = 100;
        row.ok = !!data.ok;
        row.rebootRequired = !!data.rebootRequired;
        row.detail = data.line || "";
        if (document.querySelector("#up-tracker-card")) patchTrackerRowInDom(k);
      }
      if (data.ok) {
        upState.failedMap.delete(low);
      } else {
        const colon = k.indexOf(":");
        const src = data.source || (row ? row.source : (colon > 0 ? k.slice(0, colon) : ""));
        const id = data.id || (row ? row.id : (colon > 0 ? k.slice(colon + 1) : k));
        upState.failedMap.set(low, {
          key: k,
          source: src,
          id,
          name: (row && row.name) || data.name || id,
          current: (row && row.current) || "",
          available: (row && row.available) || "",
          message: data.line || t("Update failed", "فشل التحديث"),
        });
      }
      if (data.line) upState.logs.push(`${data.ok ? "✓" : "✗"} [${data.source}] ${data.id}: ${data.line}`);
      return;
    }

    if (data.event === "applyDone") {
      upState.applying = false;
      upState.stopping = false;
      upState.lastResult = data;
      if (Array.isArray(data.remainingItems)) upState.items = data.remainingItems;
      upState.selectedKeys.clear();
      if (data.restartPrompt) {
        upState.restartPrompt = data.restartPrompt;
        if (data.restartPrompt.guard) upState.restartGuard = data.restartPrompt.guard;
      }
      const closedNote = Array.isArray(data.autoClosed) && data.autoClosed.length
        ? ` · ${t(`closed ${fmtNum(data.autoClosed.length)} background app(s)`, `أُغلق في الخلفية: ${EL.arCount(data.autoClosed.length, "app")}`)}`
        : "";
      if (data.cancelled) {
        EL.toast(t(`Updates stopped (${fmtNum(data.okCount || 0)} updated)${closedNote}`, `تم إيقاف التحديثات (${fmtNum(data.okCount || 0)} محدّث)${closedNote}`), true);
      } else {
        EL.toast((data.ok
          ? t(`Updated ${fmtNum(data.okCount || 0)} package(s)`, `تم تحديث ${EL.arCount(data.okCount || 0, "package", true)}`)
          : t(`Finished with ${fmtNum(data.failCount || 0)} failure(s)`, `انتهى مع ${fmtNum(data.failCount || 0)} فشل`)) + closedNote, !data.ok);
      }
      EL.render();
      if (data.restartPrompt && data.restartPrompt.shouldAsk) {
        openRestartModal(data.restartPrompt, data);
      }
      return;
    }

    if (data.event === "autoLaunchSettingUpdated") {
      if (typeof data.preventAutoLaunch === "boolean") upState.preventAutoLaunch = data.preventAutoLaunch;
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "stopRequested") {
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "restartGuardState" || data.event === "restartSettingUpdated") {
      if (data.status) {
        upState.restartGuard = data.status;
        upState.restartCountdown = !!data.status.restartScheduled;
      }
      if (typeof data.preventAutoRestart === "boolean") {
        upState.preventAutoRestart = data.preventAutoRestart;
      }
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "restartDecisionDone") {
      if (data.status) {
        upState.restartGuard = data.status;
        upState.restartCountdown = !!data.status.restartScheduled;
      }
      if (data.message) EL.toast(data.message, !data.ok);
      if (EL.state.view === "updates") EL.render();
      return;
    }

    if (data.event === "restartBlocked") {
      if (data.status) upState.restartGuard = data.status;
      upState.logs.push(`🛡 Blocked automatic restart (${data.reason || "installer"}).`);
      EL.toast(t("Blocked an automatic PC restart — choose below.", "تم منع إعادة تشغيل تلقائية — اختر الإجراء أدناه."), true);
      if (EL.state.view === "updates") EL.render();
      openRestartModal({
        guard: data.status || upState.restartGuard,
        blockedCount: data.count || 1,
        recommended: true,
        reasons: [data.reason || t("An installer attempted to reboot Windows automatically.", "حاول أحد المثبتات إعادة تشغيل Windows تلقائياً.")],
      }, upState.lastResult);
      return;
    }

    if (data.event === "releaseNotes") {
      if (data.url) {
        upState.notesCache[`${data.source}:${data.id}`] = data.url;
        EL.render();
      } else {
        EL.toast(t("No release notes URL found.", "لا يوجد رابط لملاحظات الإصدار."));
      }
      return;
    }

    if (data.event === "topgradeDryRun") {
      upState.topgradeLoading = false;
      upState.topgradeOutput = data.output || t("(no output)", "(لا يوجد مخرجات)");
      EL.render();
      return;
    }

    if (data.event === "topgradeRun" && data.message) {
      EL.toast(data.message, !data.ok);
    }
  }

  EL.views.updates = {
    state: upState,
    scan,
    ensureStarted,
    pendingCount,
    render,
    bind,
    onMessage,
  };
})();
