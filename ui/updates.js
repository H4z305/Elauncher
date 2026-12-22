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
    q: "",
    showHidden: false,
    selectedKeys: new Set(),
    runElevated: false,
    createRestorePoint: false,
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

  function filteredItems() {
    const q = upState.q.trim().toLowerCase();
    return upState.items.filter((it) => {
      if (!upState.showHidden && (it.excluded || it.held)) return false;
      if (upState.filterSrc !== "all" && it.source !== upState.filterSrc) return false;
      if (q) {
        const hay = `${it.name} ${it.id} ${it.source} ${it.current} ${it.available}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function render() {
    const { esc } = EL;
    const rows = filteredItems();
    const eligible = upState.items.filter((i) => !i.excluded && !i.held);
    const selectedCount = eligible.filter((i) => upState.selectedKeys.has(itemKey(i))).length;
    const hiddenCount = upState.items.filter((i) => i.excluded || i.held).length;
    const wuStatus = EL.views.wushield && EL.views.wushield.getStatus ? EL.views.wushield.getStatus() : null;

    let html = `<section class="section">
      <div class="sechead">
        <b>${esc(t("Setup Updater", "محدّث النظام"))}</b>
        <span>${esc(t(`${fmtNum(eligible.length)} pending`, `${fmtNum(eligible.length)} متاح للتحديث`))}</span>
        <button type="button" class="btn small" id="up-wu-open">${esc(wuStatus ? `🛡 ${wuStatus.classification}` : t("WU Shield", "درع تحديث Windows"))}</button>
        <button type="button" class="btn small" id="up-rescan" ${upState.loading || upState.applying ? "disabled" : ""}>${esc(upState.loading ? t("Scanning…", "جارٍ الفحص…") : t("Scan updates", "فحص التحديثات"))}</button>
      </div>`;

    html += `<div class="up-wrap">
      <div class="sc-toolbar">
        <input class="in sc-search" id="up-q" type="search" value="${esc(upState.q)}" placeholder="${esc(t("Filter packages, IDs, sources…", "تصفية الحزم والمعرّفات والمصادر…"))}">
        <select class="in sc-select" id="up-src" aria-label="${esc(t("Filter by source", "تصفية حسب المصدر"))}">
          <option value="all" ${upState.filterSrc === "all" ? "selected" : ""}>${esc(t("All sources", "كل المصادر"))}</option>
          ${upState.sources.filter((s) => s.detected && s.enabled).map((s) =>
            `<option value="${esc(s.id)}" ${upState.filterSrc === s.id ? "selected" : ""}>${esc(s.name)}</option>`
          ).join("")}
        </select>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-show-hidden" ${upState.showHidden ? "checked" : ""}> ${esc(t(`Excluded/held (${fmtNum(hiddenCount)})`, `المستبعد/المثبت (${fmtNum(hiddenCount)})`))}</label>
      </div>`;

    if (upState.sources.length) {
      html += `<div class="up-sources">${upState.sources.map((s) =>
        `<label class="wiz-pill ${s.detected ? "det" : ""}" title="${esc(s.detected ? s.name : t("Not installed on PATH", "غير مثبت"))}">
          <input type="checkbox" data-up-src-toggle="${esc(s.id)}" ${s.enabled ? "checked" : ""} ${!s.detected || upState.applying ? "disabled" : ""}>
          <span>${esc(s.name)}</span>
          ${!s.detected ? `<small>${esc(t("absent", "غير موجود"))}</small>` : ""}
        </label>`
      ).join("")}</div>`;
    }

    const errEntries = Object.entries(upState.errors || {});
    if (errEntries.length) {
      html += `<div class="sc-error">${errEntries.map(([src, msg]) => `<div><b>${esc(src)}:</b> ${esc(msg)}</div>`).join("")}</div>`;
    }

    html += `<div class="sc-actions-bar">
      <div class="up-opts">
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-elev" ${upState.runElevated ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Run winget elevated (one UAC prompt)", "تشغيل winget بصلاحيات المسؤول"))}</label>
        <label class="chk" style="font-size:.78rem"><input type="checkbox" id="up-rp" ${upState.createRestorePoint ? "checked" : ""} ${upState.applying ? "disabled" : ""}> ${esc(t("Create restore point first", "إنشاء نقطة استعادة أولاً"))}</label>
      </div>
      <div class="sc-bulk">
        <button type="button" class="btn small" id="up-sel-vis" ${upState.applying ? "disabled" : ""}>${esc(t("Select visible", "تحديد الظاهر"))}</button>
        <button type="button" class="btn small" id="up-sel-none" ${upState.applying ? "disabled" : ""}>${esc(t("Clear", "مسح"))}</button>
        <button type="button" class="btn primary small" id="up-apply" ${upState.applying || !eligible.length ? "disabled" : ""}>
          ${esc(upState.applying
            ? t("Updating…", "جارٍ التحديث…")
            : selectedCount > 0
              ? t(`Update selected (${fmtNum(selectedCount)})`, `تحديث المحدد (${fmtNum(selectedCount)})`)
              : t(`Update all (${fmtNum(eligible.length)})`, `تحديث الكل (${fmtNum(eligible.length)})`))}
        </button>
      </div>
    </div>`;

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
          <div class="up-ghead"><b>${esc(srcMeta ? srcMeta.name : src)}</b><span>${fmtNum(list.length)}</span></div>
          <div class="implist">`;

        for (const it of list) {
          const k = itemKey(it);
          const checked = upState.selectedKeys.has(k);
          const disabled = it.excluded || it.held || upState.applying;
          const flags = (it.flags || []).map((f) => {
            const cls = f === "app-running" || f === "reboot-likely" ? "warn" : "";
            return `<span class="chip ${cls}">${esc(f)}</span>`;
          }).join("");
          const adminChip = it.needsAdmin ? `<span class="chip">UAC</span>` : "";
          const holdChip = it.held ? `<span class="chip warn">${esc(t(`held v${it.heldMajor}`, `مثبت v${it.heldMajor}`))}</span>` : "";
          const exclChip = it.excluded ? `<span class="chip dim">${esc(t("excluded", "مستبعد"))}</span>` : "";
          const maj = extractMajor(it.available);
          const noteUrl = upState.notesCache[k] || it.notesUrl;

          html += `<div class="improw up-row ${it.excluded || it.held ? "sc-disabled" : ""}">
            <label>
              <input type="checkbox" data-up-key="${esc(k)}" ${checked ? "checked" : ""} ${disabled ? "disabled" : ""}>
              <span class="in-name">${esc(it.name)}</span>
              <span class="chip dim">${esc(it.id)}</span>
              <span class="up-ver">${esc(it.current)} → <b>${esc(it.available)}</b></span>
              ${adminChip}${flags}${holdChip}${exclChip}
            </label>
            <div class="up-row-acts">
              ${noteUrl
                ? `<a class="btn small up-link" href="${esc(noteUrl)}" target="_blank" rel="noopener">${esc(t("Notes", "ملاحظات"))}</a>`
                : `<button type="button" class="btn small" data-up-notes="${esc(k)}">${esc(t("Notes", "ملاحظات"))}</button>`}
              ${maj ? `<button type="button" class="btn small" data-up-hold="${esc(k)}" data-up-maj="${esc(maj)}" data-up-held="${it.held ? "1" : "0"}">${esc(it.held ? t("Unhold", "إلغاء التثبيت") : t(`Hold v${maj}`, `تثبيت v${maj}`))}</button>` : ""}
              <button type="button" class="btn small" data-up-excl="${esc(k)}" data-up-is-excl="${it.excluded ? "1" : "0"}">${esc(it.excluded ? t("Include", "تضمين") : t("Exclude", "استبعاد"))}</button>
            </div>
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

    const showHidden = mainEl.querySelector("#up-show-hidden");
    if (showHidden) showHidden.onchange = (e) => { upState.showHidden = e.target.checked; EL.render(); };

    const rescan = mainEl.querySelector("#up-rescan");
    if (rescan) rescan.onclick = () => scan();

    const wuBtn = mainEl.querySelector("#up-wu-open");
    if (wuBtn) wuBtn.onclick = () => { if (EL.views.wushield) EL.views.wushield.openModal(); };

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
        const target = picked.length > 0 ? picked : eligible;
        if (!target.length) return;
        upState.applying = true;
        upState.logs = [`Starting sequential update for ${target.length} item(s)...`];
        upState.lastResult = null;
        EL.render();
        if (EL.PREVIEW) {
          setTimeout(() => {
            onMessage({ event: "applyDone", ok: true, okCount: target.length, failCount: 0, remainingItems: [], tidiedCount: 0 });
          }, 300);
          return;
        }
        EL.mod("updater", "apply", {
          keys: target.map(itemKey),
          runElevated: upState.runElevated,
          createRestorePoint: upState.createRestorePoint,
        });
      };
    }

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

    if (data.event === "settingsUpdated") {
      upState.items = data.items || upState.items;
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

    if (data.event === "itemDone") {
      if (data.line) upState.logs.push(`${data.ok ? "✓" : "✗"} [${data.source}] ${data.id}: ${data.line}`);
      return;
    }

    if (data.event === "applyDone") {
      upState.applying = false;
      upState.lastResult = data;
      if (Array.isArray(data.remainingItems)) upState.items = data.remainingItems;
      upState.selectedKeys.clear();
      EL.toast(data.ok
        ? t(`Updated ${fmtNum(data.okCount || 0)} package(s)`, `تم تحديث ${fmtNum(data.okCount || 0)} حزمة`)
        : t(`Finished with ${fmtNum(data.failCount || 0)} failure(s)`, `انتهى مع ${fmtNum(data.failCount || 0)} فشل`), !data.ok);
      EL.render();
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
