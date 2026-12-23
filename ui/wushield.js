(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const wuState = {
    loading: false,
    busy: false,
    status: null,
    logs: [],
    noDrivers: true,
    showEvents: false,
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function refreshStatus() {
    wuState.loading = true;
    if (EL.PREVIEW) {
      wuState.loading = false;
      wuState.status = {
        editionId: "Core",
        productName: "Windows 11 Home",
        displayVersion: "25H2",
        isHomeEdition: true,
        editionNote: "Windows Home (EditionID=Core) may ignore some Windows Update policies. The launcher reports what is set and what actually happened in the event log.",
        mode: "manual",
        classification: "Manual-Only (set outside the launcher)",
        ownedByLauncher: false,
        revertedByWindows: false,
        excludeDrivers: true,
        policies: [
          { keyPath: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate", name: "ExcludeWUDriversInQualityUpdate", value: "1", valueKind: "DWord", ownedByLauncher: true, description: "Exclude driver updates from Windows Update quality updates" },
          { keyPath: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate", name: "TargetReleaseVersion", value: "25H2", valueKind: "String", ownedByLauncher: false, description: "Target Windows release version" },
          { keyPath: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU", name: "AUOptions", value: "2", valueKind: "DWord", ownedByLauncher: true, description: "Automatic Updates option (2 = notify for download and auto install)" },
          { keyPath: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU", name: "NoAutoRebootWithLoggedOnUsers", value: "1", valueKind: "DWord", ownedByLauncher: true, description: "Prevent automatic reboot while a user is signed in" },
        ],
        services: [
          { name: "wuauserv", status: "Stopped", startType: "Manual", startCode: 3 },
          { name: "UsoSvc", status: "Running", startType: "Automatic", startCode: 2 },
          { name: "WaaSMedicSvc", status: "Stopped", startType: "Manual", startCode: 3 },
        ],
        reboot: { rebootRequired: false, cbsRebootPending: false, pendingFileRename: false, anyPending: false },
        events: [],
        evidenceLine: "Last non-Defender WU download event (ID 44): none.",
        snapshots: [],
        latestSnapshot: null,
      };
      renderChip();
      return;
    }
    EL.mod("wushield", "status", {});
  }

  function renderChip() {
    const { $ } = EL;
    const chip = $("#wuChip");
    if (!chip) return;
    const s = wuState.status;
    if (!s) {
      chip.textContent = "";
      chip.hidden = true;
      return;
    }

    chip.hidden = false;
    if (s.reboot && (s.reboot.rebootRequired || s.reboot.cbsRebootPending)) {
      chip.textContent = t("⟳ WU Reboot", "⟳ التحديث: إعادة تشغيل");
      chip.className = "chip2 warn";
    } else if (s.revertedByWindows) {
      chip.textContent = t("⚠ WU Reverted", "⚠ التحديث: تراجع Windows");
      chip.className = "chip2 bad";
    } else if (s.mode === "manual") {
      chip.textContent = t("🛡 WU Manual", "🛡 التحديث: يدوي");
      chip.className = "chip2 ok";
    } else if (s.mode === "disable") {
      chip.textContent = t("⛔ WU Disabled", "⛔ التحديث: معطّل");
      chip.className = "chip2 warn";
    } else if (s.mode === "default") {
      chip.textContent = t("⚠ WU Auto", "⚠ التحديث: تلقائي");
      chip.className = "chip2 warn";
    } else {
      chip.textContent = t("🛡 WU Custom", "🛡 التحديث: مخصص");
      chip.className = "chip2 ok";
    }
    chip.title = `${EL.loc(s.classification)} — ${t("click to manage Windows Update Shield", "انقر لإدارة درع تحديث Windows")}`;
  }

  function renderModalBody() {
    const { esc } = EL;
    const s = wuState.status;
    if (!s) return `<div class="empty" style="padding:26px">${esc(t("Reading Windows Update policies, services, and event log…", "جارٍ قراءة سياسات تحديث Windows والخدمات وسجل الأحداث…"))}</div>`;

    const tone = s.revertedByWindows ? "bad" : s.mode === "manual" ? "ok" : "warn";
    let html = `<div class="wu-body">`;

    html += `<div class="wu-head-card">
      <div>
        <div class="wu-mode-row">
          <span class="chip2 ${tone}">${esc(EL.loc(s.classification))}</span>
          <span class="chip">${esc(s.productName || "Windows")} ${esc(s.displayVersion || "")} (${esc(s.editionId || "?")})</span>
          ${s.reboot && (s.reboot.rebootRequired || s.reboot.cbsRebootPending) ? `<span class="chip warn">${esc(t("Restart required", "إعادة التشغيل مطلوبة"))}</span>` : ""}
          ${s.reboot && s.reboot.pendingFileRename ? `<span class="chip dim">${esc(t("Pending file rename", "إعادة تسمية ملفات معلقة"))}</span>` : ""}
        </div>
        <div class="hint" style="margin:6px 0 0">${esc(EL.loc(s.evidenceLine || ""))}</div>
      </div>
      <button type="button" class="btn small" id="wu-refresh" ${wuState.loading || wuState.busy ? "disabled" : ""}>${esc(t("Refresh", "تحديث"))}</button>
    </div>`;

    if (s.isHomeEdition && s.editionNote) {
      html += `<div class="wu-note">${esc(EL.loc(s.editionNote))}</div>`;
    }

    if (s.revertedByWindows) {
      html += `<div class="sc-error">${esc(t("Windows (WaaSMedicSvc) reverted wuauserv out of Disabled state.", "أعاد نظام Windows تفعيل خدمة wuauserv تلقائياً."))}</div>`;
    }

    html += `<div class="setgroup">${esc(t("Mode controls (UAC on click)", "أوضاع الحماية (تتطلب موافقة UAC)"))}</div>
    <div class="wu-modes">
      <div class="wu-mode-box">
        <b>${esc(t("Manual-Only Lock (recommended)", "قفل التحديث اليدوي (موصى به)"))}</b>
        <small>${esc(t("Sets AUOptions=2, NoAutoRebootWithLoggedOnUsers=1, NoAutoUpdate=0. Store & Defender keep working.", "يضبط الإشعار قبل التنزيل ومنع إعادة التشغيل التلقائي. يعمل المتجر و Defender بشكل طبيعي."))}</small>
        <label class="chk" style="margin:6px 0;font-size:.78rem"><input type="checkbox" id="wu-nodrv" ${wuState.noDrivers ? "checked" : ""}> ${esc(t("Exclude driver updates (keep GPU driver)", "استبعاد تحديثات التعريفات"))}</label>
        <button type="button" class="btn primary small" data-wu-set="manual" ${wuState.busy ? "disabled" : ""}>${esc(t("Apply Manual-Only", "تطبيق القفل اليدوي"))}</button>
      </div>
      <div class="wu-mode-box">
        <b>${esc(t("Full Disable", "تعطيل كامل"))}</b>
        <small>${esc(t("Sets NoAutoUpdate=1 and disables/stops wuauserv. Warning: Microsoft Store & WU Defender definitions stop.", "يعطّل خدمة التحديث بالكامل. تحذير: تتوقف تحديثات المتجر وتواقيع Defender عبر WU."))}</small>
        <div style="display:flex;gap:6px;flex-wrap:wrap;margin-top:8px">
          <button type="button" class="btn danger small" data-wu-set="disable" ${wuState.busy ? "disabled" : ""}>${esc(t("Apply Full Disable", "تطبيق التعطيل الكامل"))}</button>
          <button type="button" class="btn small" id="wu-defender" ${wuState.busy ? "disabled" : ""}>${esc(t("Update Defender definitions", "تحديث تواقيع Defender"))}</button>
        </div>
      </div>
      <div class="wu-mode-box">
        <b>${esc(t("Restore / Windows Default", "استعادة / الافتراضي"))}</b>
        <small>${esc(s.latestSnapshot ? t(`Snapshot ${s.latestSnapshot} available (+ standalone .reg backup).`, `تتوفر لقطة ${s.latestSnapshot} للاستعادة.`) : t("Removes launcher-owned policy values and sets wuauserv to Manual.", "يزيل قيم السياسات المملوكة للمشغّل فقط دون المساس بالبقية."))}</small>
        <div style="display:flex;gap:6px;flex-wrap:wrap;margin-top:8px">
          ${s.latestSnapshot ? `<button type="button" class="btn small" id="wu-restore" data-snap="${esc(s.latestSnapshot)}" ${wuState.busy ? "disabled" : ""}>${esc(t("Restore previous", "استعادة اللقطة"))}</button>` : ""}
          ${s.originalSnapshot ? `<button type="button" class="btn small" id="wu-original" data-snap="${esc(s.originalSnapshot)}" ${wuState.busy ? "disabled" : ""}>${esc(t("Restore my original settings", "استعادة إعداداتي الأصلية"))}</button>` : ""}
          <button type="button" class="btn small" data-wu-set="default" ${wuState.busy ? "disabled" : ""}>${esc(t("Windows Default", "افتراضي Windows"))}</button>
        </div>
      </div>
    </div>`;

    html += `<div class="wu-apply-bar">
      <button type="button" class="btn primary" id="wu-apply-now" ${wuState.busy ? "disabled" : ""}>${esc(wuState.busy ? t("Working…", "جارٍ التنفيذ…") : t("Check & install Windows updates now", "فحص وتثبيت تحديثات Windows الآن"))}</button>
      ${s.reboot && (s.reboot.rebootRequired || s.reboot.cbsRebootPending) ? `<button type="button" class="btn danger" id="wu-restart-pc">${esc(t("Restart PC now", "إعادة تشغيل الجهاز"))}</button>` : ""}
      <button type="button" class="btn" id="wu-open-win">${esc(t("Windows Settings", "إعدادات Windows"))}</button>
    </div>`;

    html += `<div class="setgroup">${esc(t("Services", "الخدمات"))}</div>
    <div class="wiz-chips">
      ${(s.services || []).map((sv) => `<span class="chip ${sv.status === "Running" ? "ok" : sv.startType === "Disabled" ? "warn" : ""}">${esc(sv.name)}: ${esc(EL.loc(sv.status))} (${esc(EL.loc(sv.startType))})</span>`).join("")}
    </div>`;

    html += `<div class="setgroup">${esc(t(`Policy inventory (${fmtNum((s.policies || []).length)})`, `جرد السياسات (${fmtNum((s.policies || []).length)})`))}</div>
    <div class="implist wu-pols">
      ${(s.policies || []).length ? s.policies.map((p) => `<div class="improw">
        <div style="min-width:0">
          <span class="in-name">${esc(p.name)}</span> = <code>${esc(p.value)}</code>
          <span class="chip ${p.ownedByLauncher ? "ok" : "dim"}">${esc(p.ownedByLauncher ? t("launcher-owned", "مملوك للمشغّل") : t("external", "خارجي"))}</span>
          <div class="hint" style="margin:2px 0 0;font-size:.74rem">${esc(EL.loc(p.description))}</div>
        </div>
      </div>`).join("") : `<div class="improw"><span class="muted">${esc(t("No Windows Update policy keys present.", "لا توجد مفاتيح سياسات مسجلة."))}</span></div>`}
    </div>`;

    if (wuState.logs.length) {
      html += `<div class="setgroup">${esc(t("Elevation log", "سجل التنفيذ"))}</div>
        <pre class="up-console">${esc(wuState.logs.slice(-100).join("\n"))}</pre>`;
    }

    if ((s.events || []).length) {
      html += `<div style="margin-top:10px">
        <button type="button" class="btn small" id="wu-ev-toggle">${esc(t("WindowsUpdateClient event log", "سجل أحداث WindowsUpdateClient"))} (${fmtNum(s.events.length)}) ${wuState.showEvents ? "▾" : "▸"}</button>
        ${wuState.showEvents ? `<div class="implist" style="margin-top:6px;max-height:180px;overflow-y:auto">${s.events.map((ev) =>
          `<div class="improw"><div style="font-size:.76rem"><code>ID ${fmtNum(ev.eventId)}</code> ${ev.isDefender ? `<span class="chip dim">Defender</span>` : ""} ${esc(ev.message)}</div></div>`
        ).join("")}</div>` : ""}
      </div>`;
    }

    html += `</div>`;
    return html;
  }

  function openModal() {
    const { esc, openModal: showModal } = EL;
    refreshStatus();
    showModal(`<div class="modal" style="width:min(760px,100%);max-height:calc(100vh - 36px)">
      <header><h2>🛡 ${esc(t("Windows Update Shield", "درع تحديث Windows"))}</h2><button class="x" data-close>×</button></header>
      <div class="content" id="wu-modal-content">${renderModalBody()}</div>
      <footer><span class="spacer"></span><button class="btn" data-close>${esc(t("Close", "إغلاق"))}</button></footer>
    </div>`, (ov) => {
      bindModal(ov);
    });
  }

  function rerenderModalIfOpen() {
    const content = document.querySelector("#wu-modal-content");
    if (!content) return;
    content.innerHTML = renderModalBody();
    const modal = content.closest(".modal");
    if (modal) bindModal(modal);
  }

  function confirmSetMode(mode) {
    const noDrv = wuState.noDrivers;
    const summary = mode === "manual"
      ? t(
          `Writes HKLM\\...\\AU: NoAutoUpdate=0, AUOptions=2, NoAutoRebootWithLoggedOnUsers=1${noDrv ? ", and ExcludeWUDriversInQualityUpdate=1" : ""}. External policies stay untouched. Creates snapshot + .reg backup first.`,
          "سيكتب قيم القفل اليدوي في سجل النظام فقط دون المساس بالسياسات الخارجية، مع حفظ لقطة استعادة أولاً.")
      : mode === "disable"
        ? t(
            "Writes AU\\NoAutoUpdate=1 and sets wuauserv to Disabled + Stopped. Store & WU-delivered Defender definitions will stop until restored.",
            "سيضبط NoAutoUpdate=1 ويعطّل خدمة wuauserv. تتوقف تحديثات المتجر و Defender عبر WU حتى الاستعادة.")
        : t(
            "Removes launcher-owned policy values and sets wuauserv to Manual. External policies stay untouched.",
            "سيزيل قيم السياسات المملوكة للمشغّل فقط ويعيد wuauserv إلى الوضع اليدوي.");

    EL.confirmModal(t(`Switch WU Shield to ${mode}?`, `تغيير وضع الدرع إلى ${mode}؟`), summary, t("Continue (UAC)", "متابعة (UAC)"), () => {
      wuState.busy = true;
      wuState.logs = [];
      openModal();
      EL.mod("wushield", "set", { mode, noDrivers: noDrv });
    });
  }

  function bindModal(root) {
    const ref = root.querySelector("#wu-refresh");
    if (ref) ref.onclick = () => refreshStatus();

    const nodrv = root.querySelector("#wu-nodrv");
    if (nodrv) nodrv.onchange = (e) => { wuState.noDrivers = e.target.checked; };

    root.querySelectorAll("[data-wu-set]").forEach((b) => {
      b.onclick = () => confirmSetMode(b.dataset.wuSet);
    });

    for (const rest of root.querySelectorAll("#wu-restore, #wu-original")) {
      rest.onclick = () => {
        const snap = rest.dataset.snap;
        EL.confirmModal(t("Restore WU snapshot?", "استعادة لقطة تحديث Windows؟"), t(`Restores launcher-owned values from snapshot ${snap}.`, `استعادة القيم من اللقطة ${snap}.`), t("Restore (UAC)", "استعادة (UAC)"), () => {
          wuState.busy = true;
          wuState.logs = [];
          openModal();
          EL.mod("wushield", "restore", { snapshot: snap });
        });
      };
    }

    const applyNow = root.querySelector("#wu-apply-now");
    if (applyNow) {
      applyNow.onclick = () => {
        EL.confirmModal(t("Check & install Windows updates?", "فحص وتثبيت تحديثات Windows؟"), t("Searches for, downloads and installs every pending Windows update, drivers included. Will never reboot automatically. To choose single updates, use the Updates page.", "يبحث عن كل تحديثات Windows المعلّقة وينزّلها ويثبّتها، ومنها التعريفات، دون إعادة تشغيل تلقائية. لاختيار تحديثات بعينها استخدم صفحة التحديثات."), t("Run (UAC)", "تشغيل (UAC)"), () => {
          wuState.busy = true;
          wuState.logs = [];
          openModal();
          EL.mod("wushield", "apply", {});
        });
      };
    }

    const defBtn = root.querySelector("#wu-defender");
    if (defBtn) {
      defBtn.onclick = () => {
        wuState.busy = true;
        rerenderModalIfOpen();
        EL.mod("wushield", "defenderUpdate", {});
      };
    }

    const rstPc = root.querySelector("#wu-restart-pc");
    if (rstPc) {
      rstPc.onclick = () => {
        EL.confirmModal(t("Restart PC?", "إعادة تشغيل الجهاز؟"), t("Restarts Windows in 10 seconds (cancel with shutdown /a).", "إعادة التشغيل خلال 10 ثوانٍ."), t("Restart", "إعادة تشغيل"), () => {
          EL.closeModal();
          EL.send("sysAction", { id: "restart-pc" });
        });
      };
    }

    const openWin = root.querySelector("#wu-open-win");
    if (openWin) openWin.onclick = () => EL.mod("wushield", "openSettings", {});

    const evToggle = root.querySelector("#wu-ev-toggle");
    if (evToggle) evToggle.onclick = () => { wuState.showEvents = !wuState.showEvents; rerenderModalIfOpen(); };
  }

  function settingsHtml() {
    const { esc } = EL;
    const s = wuState.status;
    return `<div class="set">
      <div class="lbl"><b>${esc(t("Windows Update Shield", "درع تحديث Windows"))}</b>
        <small>${esc(s ? `${s.classification} · ${s.editionId || ""}` : t("Inspect Windows Update policies, lock manual-only mode, or check updates.", "فحص سياسات تحديث Windows أو القفل اليدوي."))}</small>
      </div>
      <button class="btn" id="st-wushield">${esc(t("Manage…", "إدارة…"))}</button>
    </div>`;
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "log") {
      if (data.line) wuState.logs.push(data.line);
      rerenderModalIfOpen();
      return;
    }

    if (data.event === "defenderDone") {
      wuState.busy = false;
      EL.toast(data.message || t("Defender signature update finished.", "انتهى تحديث تواقيع Defender."), !data.ok);
      rerenderModalIfOpen();
      return;
    }

    wuState.loading = false;
    wuState.busy = false;
    if (data.status) wuState.status = data.status;
    if (data.message && (data.event === "setDone" || data.event === "restoreDone" || data.event === "applyDone")) {
      EL.toast(data.message, !data.ok && !data.cancelled);
    }
    renderChip();
    rerenderModalIfOpen();
  }

  EL.views.wushield = {
    state: wuState,
    refreshStatus,
    getStatus: () => wuState.status,
    renderChip,
    openModal,
    settingsHtml,
    onMessage,
  };
})();
