(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const unState = {
    open: false,
    loading: false,
    running: false,
    cleaning: false,
    appId: "",
    name: "",
    exe: "",
    publisher: "",
    wingetId: "",
    aumid: "",
    kind: "",
    removeFromCatalog: false,
    preferQuiet: false,
    target: null,
    startup: [],
    residues: [],
    selectedResidues: new Set(),
    revoPath: "",
    statusText: "",
    statusErr: false,
    outcomes: [],
    startupMgrOpen: false,
    startupMgrLoading: false,
    startupMgrItems: [],
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function resolveAppKind(tgt) {
    const raw = String((tgt && tgt.appKind) || "").trim().toLowerCase();
    const cmd = String((tgt && (tgt.quietUninstallCommand || tgt.uninstallCommand)) || "").toLowerCase();
    if (raw === "win32" && cmd.includes("msiexec")) return "msi";
    if (raw) return raw;
    if ((tgt && tgt.aumid) || unState.aumid) return "appx";
    if (cmd.includes("msiexec")) return "msi";
    if (tgt && tgt.foundInRegistry) return "win32";
    if ((tgt && tgt.wingetId) || unState.wingetId) return "winget";
    return "portable";
  }

  function appKindBadge(kind) {
    switch (kind) {
      case "appx": return t("Store App", "تطبيق متجر");
      case "msi": return t("MSI Installer", "مثبّت MSI");
      case "winget": return t("WinGet", "WinGet");
      case "win32": return t("Uninstaller", "مزيل التثبيت");
      default: return t("Portable / Folder scan", "محمول / فحص المجلد");
    }
  }

  function fmtBytes(bytes) {
    const b = Number(bytes) || 0;
    if (b <= 0) return "";
    if (b < 1024) return `${b} B`;
    if (b < 1024 * 1024) return `${(b / 1024).toFixed(1)} KB`;
    if (b < 1024 * 1024 * 1024) return `${(b / (1024 * 1024)).toFixed(1)} MB`;
    return `${(b / (1024 * 1024 * 1024)).toFixed(2)} GB`;
  }

  function open(opts) {
    opts = opts || {};
    unState.open = true;
    unState.loading = true;
    unState.running = false;
    unState.cleaning = false;
    unState.appId = opts.appId || "";
    unState.name = opts.name || "";
    unState.exe = opts.exe || "";
    unState.publisher = opts.publisher || "";
    unState.wingetId = opts.wingetId || "";
    unState.aumid = opts.aumid || "";
    unState.kind = opts.kind || "";
    unState.removeFromCatalog = !!opts.appId;
    unState.preferQuiet = false;
    unState.target = null;
    unState.startup = [];
    unState.residues = [];
    unState.selectedResidues = new Set();
    unState.revoPath = "";
    unState.statusText = "";
    unState.statusErr = false;
    unState.outcomes = [];

    renderModal();

    if (EL.PREVIEW) {
      setTimeout(() => {
        onMessage({
          event: "uninstallInfo",
          ok: true,
          revoPath: "C:\\Program Files\\VS Revo Group\\Revo Uninstaller\\RevoUnin.exe",
          target: {
            displayName: unState.name || "Sample App",
            publisher: unState.publisher || "Example Publisher",
            version: "1.0.0",
            installLocation: "C:\\Program Files\\Sample App",
            exePath: unState.exe || "C:\\Program Files\\Sample App\\app.exe",
            uninstallCommand: "\"C:\\Program Files\\Sample App\\uninstall.exe\"",
            quietUninstallCommand: "",
            appKind: unState.aumid ? "appx" : (unState.wingetId ? "winget" : "win32"),
            wingetId: unState.wingetId,
            aumid: unState.aumid,
            needsAdmin: true,
            foundInRegistry: true,
          },
          startup: [
            { id: "reg:HKCU:SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run:SampleApp", name: "SampleApp", command: "\"C:\\Program Files\\Sample App\\app.exe\" --tray", location: "HKCU\\Run", hive: "HKCU" },
          ],
          residues: [
            { id: "folder:C:\\Program Files\\Sample App", kind: "folder", label: "Install folder", path: "C:\\Program Files\\Sample App", sizeBytes: 42000000, checkedByDefault: true },
            { id: "appdata:C:\\Users\\Alice\\AppData\\Roaming\\Sample App", kind: "appdata", label: "AppData (Roaming): Sample App", path: "C:\\Users\\Alice\\AppData\\Roaming\\Sample App", sizeBytes: 3100000, checkedByDefault: true },
          ],
        });
      }, 150);
      return;
    }

    EL.mod("scanner", "uninstallInspect", {
      name: unState.name,
      exe: unState.exe,
      publisher: unState.publisher,
      wingetId: unState.wingetId,
      aumid: unState.aumid,
      kind: unState.kind,
    });
  }

  function applyInspectionData(data) {
    if (data.target) {
      unState.target = data.target;
      if (data.target.wingetId && !unState.wingetId) unState.wingetId = data.target.wingetId;
      if (data.target.aumid && !unState.aumid) unState.aumid = data.target.aumid;
    }
    if (Array.isArray(data.startup)) unState.startup = data.startup;
    if (Array.isArray(data.residues)) {
      unState.residues = data.residues;
      unState.selectedResidues = new Set(
        data.residues.filter((r) => r.checkedByDefault).map((r) => r.id)
      );
    }
    if (typeof data.revoPath === "string") unState.revoPath = data.revoPath;
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "startupList") {
      unState.startupMgrLoading = false;
      unState.startupMgrItems = data.items || [];
      if (unState.startupMgrOpen) renderStartupManagerModal();
      return;
    }

    if (!unState.open && !unState.startupMgrOpen) return;

    if (data.error) {
      unState.loading = false;
      unState.running = false;
      unState.cleaning = false;
      unState.statusText = data.error;
      unState.statusErr = true;
      renderModal();
      return;
    }

    if (data.event === "uninstallInfo") {
      unState.loading = false;
      applyInspectionData(data);
      renderModal();
      return;
    }

    if (data.event === "uninstallRan") {
      unState.running = false;
      applyInspectionData(data);
      unState.statusText = data.message || "";
      unState.statusErr = !data.ok && data.hasCommand;
      if (data.ok === true && EL.views.scanner && EL.views.scanner.onAppUninstalled) {
        const tgt = unState.target;
        EL.views.scanner.onAppUninstalled({
          appId: unState.appId,
          name: (tgt && tgt.displayName) || unState.name,
          exe: (tgt && tgt.exePath) || unState.exe,
          wingetId: (tgt && tgt.wingetId) || unState.wingetId,
          aumid: (tgt && tgt.aumid) || unState.aumid,
          ranOfficial: true,
          folderRemoved: false,
          registryRemoved: false,
          removedFromCatalog: false,
        });
      }
      renderModal();
      return;
    }

    if (data.event === "uninstallCleaned") {
      unState.cleaning = false;
      applyInspectionData(data);
      unState.outcomes = data.outcomes || [];
      let didUpdateCfg = false;
      if (data.removedFromCatalog && data.config && EL.state) {
        const norm = EL.normalizeCfg ? EL.normalizeCfg(data.config) : data.config;
        EL.state.cfg = norm;
        EL.state.ownerPins = Object.fromEntries((norm.apps || []).map((a) => [a.id, !!a.pinned]));
        didUpdateCfg = true;
      }
      if (((data.okCount || 0) > 0 || data.removedFromCatalog) && EL.views.scanner && EL.views.scanner.onAppUninstalled) {
        const tgt = unState.target;
        const folderRemoved = unState.outcomes.some((o) => o.ok && o.kind === "folder");
        const registryRemoved = unState.outcomes.some((o) => o.ok && (o.kind === "registry" || (o.id && o.id.startsWith("regkey:"))));
        EL.views.scanner.onAppUninstalled({
          appId: unState.appId,
          name: (tgt && tgt.displayName) || unState.name,
          exe: (tgt && tgt.exePath) || unState.exe,
          wingetId: (tgt && tgt.wingetId) || unState.wingetId,
          aumid: (tgt && tgt.aumid) || unState.aumid,
          ranOfficial: false,
          folderRemoved,
          registryRemoved,
          removedFromCatalog: !!data.removedFromCatalog,
        });
      }
      if (didUpdateCfg) EL.render();
      unState.statusText = t(
        `Cleaned ${fmtNum(data.okCount || 0)} item(s) to Recycle Bin${data.failCount ? ` (${fmtNum(data.failCount)} failed)` : ""}${data.removedFromCatalog ? " · removed from launcher" : ""}.`,
        `تم نقل ${EL.arCount(data.okCount || 0, "entry", true)} إلى سلة المحذوفات${data.failCount ? ` (${fmtNum(data.failCount)} فشل)` : ""}.`
      );
      unState.statusErr = (data.failCount || 0) > 0;
      EL.toast(unState.statusText, unState.statusErr);
      renderModal();
      return;
    }

    if (data.event === "startupDisabled") {
      applyInspectionData(data);
      if (Array.isArray(data.allStartup)) unState.startupMgrItems = data.allStartup;
      unState.statusText = data.message || "";
      unState.statusErr = !data.ok;
      EL.toast(unState.statusText, !data.ok);
      if (unState.startupMgrOpen) renderStartupManagerModal();
      else if (unState.open) renderModal();
      return;
    }

    if (data.event === "uninstallRevoOpened") {
      EL.toast(data.message || t("Opened Revo Uninstaller", "تم فتح Revo Uninstaller"), !data.ok);
    }
  }

  function renderModal() {
    if (!unState.open || !EL.openModal) return;
    const { esc } = EL;
    const tgt = unState.target;
    const title = (tgt && tgt.displayName) || unState.name || t("Uninstall app", "إزالة البرنامج");
    const busy = unState.loading || unState.running || unState.cleaning;

    let body = "";
    if (unState.loading) {
      body = `<div class="empty" style="padding:28px 10px"><h3>${esc(t("Inspecting app, startup hooks & residues…", "جارٍ فحص البرنامج وبدء التشغيل والبقايا…"))}</h3></div>`;
    } else {
      const kindLabel = appKindBadge(resolveAppKind(tgt));
      const metaBits = [
        tgt && tgt.publisher ? tgt.publisher : unState.publisher,
        tgt && tgt.version ? `v${tgt.version}` : "",
      ].filter(Boolean);

      body += `<div class="wu-head-card" style="margin-bottom:10px">
        <div>
          <b>${esc(title)}</b>
          <div class="hint">${esc(metaBits.join(" · "))}</div>
          ${tgt && tgt.installLocation ? `<div class="hint" style="font-family:var(--mono);font-size:.72rem;margin-top:3px">${esc(tgt.installLocation)}</div>` : ""}
        </div>
        <div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;justify-content:flex-end">
          <span class="chip">${esc(kindLabel)}</span>
          <span class="chip ${unState.startup.length ? "warn" : "ok"}">${esc(unState.startup.length
            ? t(`${fmtNum(unState.startup.length)} startup entry`, `${fmtNum(unState.startup.length)} إدخال بدء تشغيل`)
            : t("No startup entry", "لا يعمل عند بدء التشغيل"))}</span>
        </div>
      </div>`;

      if (unState.statusText) {
        body += `<div class="${unState.statusErr ? "sc-error" : "wu-note"}" style="margin-bottom:10px">${esc(unState.statusText)}</div>`;
      }

      if (unState.startup.length) {
        body += `<div class="setgroup" style="margin-top:4px">${esc(t("Windows Startup entries", "إدخالات بدء تشغيل Windows"))}</div>
          <div class="implist" style="margin-bottom:10px">
            ${unState.startup.map((st) => `<div class="improw up-row">
              <div style="min-width:0;flex:1">
                <div class="in-name">${esc(st.name)} <span class="chip dim">${esc(st.hive)}</span></div>
                <div class="in-sub">${esc(st.command)}</div>
              </div>
              <button type="button" class="btn small" data-un-st-off="${esc(st.id)}" ${busy ? "disabled" : ""}>${esc(t("Disable startup", "تعطيل البدء التلقائي"))}</button>
            </div>`).join("")}
          </div>`;
      }

      const uninstCmd = (tgt && (tgt.quietUninstallCommand || tgt.uninstallCommand)) || "";
      body += `<div class="sc-actions-bar" style="margin-bottom:10px">
        <div class="up-opts">
          ${tgt && tgt.quietUninstallCommand ? `<label class="chk" style="font-size:.78rem"><input type="checkbox" id="un-quiet" ${unState.preferQuiet ? "checked" : ""} ${busy ? "disabled" : ""}> ${esc(t("Silent uninstaller", "إلغاء صامت"))}</label>` : ""}
          ${unState.appId ? `<label class="chk" style="font-size:.78rem"><input type="checkbox" id="un-rm-cat" ${unState.removeFromCatalog ? "checked" : ""} ${busy ? "disabled" : ""}> ${esc(t("Remove from launcher", "إزالة من المشغّل"))}</label>` : ""}
        </div>
        <div class="sc-bulk">
          ${unState.revoPath ? `<button type="button" class="btn small" id="un-revo" ${busy ? "disabled" : ""}>${esc(t("Open in Revo Uninstaller", "فتح في Revo Uninstaller"))}</button>` : ""}
          ${uninstCmd ? `<button type="button" class="btn primary small" id="un-run" ${busy ? "disabled" : ""}>${esc(unState.running ? t("Uninstalling…", "جارٍ الإلغاء…") : t("Run Uninstaller + Scan Residues", "تشغيل المزيل + فحص البقايا"))}</button>` : ""}
          <button type="button" class="btn small" id="un-rescan" ${busy ? "disabled" : ""}>${esc(t("Rescan residues", "إعادة فحص البقايا"))}</button>
        </div>
      </div>`;

      if (unState.residues.length) {
        const selCount = unState.residues.filter((r) => unState.selectedResidues.has(r.id)).length;
        body += `<div class="up-ghead" style="margin-bottom:6px">
          <b>${esc(t(`Detected leftovers (${fmtNum(unState.residues.length)})`, `البقايا المكتشفة (${fmtNum(unState.residues.length)})`))}</b>
          <span>${esc(t(`${fmtNum(selCount)} selected · moves files safely to Recycle Bin`, `محدد ${fmtNum(selCount)} · ينقل الملفات لسلة المحذوفات`))}</span>
          <button type="button" class="btn small" id="un-sel-all" style="margin-inline-start:auto" ${busy ? "disabled" : ""}>${esc(t("All", "الكل"))}</button>
          <button type="button" class="btn small" id="un-sel-none" ${busy ? "disabled" : ""}>${esc(t("None", "بلا"))}</button>
        </div>
        <div class="implist sc-list" style="max-height:230px">
          ${unState.residues.map((r) => {
            const chk = unState.selectedResidues.has(r.id);
            const sz = fmtBytes(r.sizeBytes);
            return `<div class="improw up-row">
              <label>
                <input type="checkbox" data-un-res="${esc(r.id)}" ${chk ? "checked" : ""} ${busy ? "disabled" : ""}>
                <span class="in-name">${esc(EL.loc(r.label))}</span>
                <span class="chip dim">${esc(EL.loc(r.kind))}</span>
                ${sz ? `<span class="chip">${esc(sz)}</span>` : ""}
                ${r.requiresAdmin ? `<span class="chip warn">UAC</span>` : ""}
              </label>
              <span class="in-sub" title="${esc(r.path)}">${esc(r.path)}</span>
            </div>`;
          }).join("")}
        </div>`;
      } else {
        body += `<div class="hint">${esc(t("No residual folders, shortcuts, startup hooks, or HKCU keys detected.", "لم يتم العثور على مجلدات متبقية أو اختصارات أو مفاتيح بدء تشغيل."))}</div>`;
      }

      if (unState.outcomes.length) {
        body += `<div class="up-console" style="margin-top:10px;max-height:110px">${esc(
          unState.outcomes.map((o) => `${o.ok ? "✓" : "✗"} [${o.kind}] ${o.path} — ${o.message}`).join("\n")
        )}</div>`;
      }
      body += `<div class="hint" style="margin-top:8px">${esc(t("Built-in residue scanner and Recycle Bin cleanup use original code; optional “Open in Revo Uninstaller” invokes Revo Uninstaller (VS Revo Group) if installed on your PC.", "الفحص التلقائي ونقل البقايا لسلة المحذوفات يعملان برمجياً بشكل أصلي؛ وزر Revo Uninstaller يفتح أداة VS Revo Group المثبتة على جهازك فقط."))}</div>`;
    }

    const canClean = !busy && (unState.selectedResidues.size > 0 || (unState.removeFromCatalog && unState.appId));
    const html = `<div class="modal" style="width:min(660px,100%);max-height:min(720px,calc(100vh - 36px))">
      <header>
        <h2>${esc(t(`Clean Uninstall — ${title}`, `إزالة شاملة — ${title}`))}</h2>
        <button type="button" class="x" id="un-x">×</button>
      </header>
      <div class="content">${body}</div>
      <footer>
        <button type="button" class="btn" id="un-close">${esc(t("Close", "إغلاق"))}</button>
        ${!unState.loading ? `<button type="button" class="btn danger" id="un-clean" ${canClean ? "" : "disabled"}>${esc(unState.cleaning
          ? t("Cleaning…", "جارٍ التنظيف…")
          : t(`Clean Selected (${fmtNum(unState.selectedResidues.size)})`, `تنظيف المحدد (${fmtNum(unState.selectedResidues.size)})`))}</button>` : ""}
      </footer>
    </div>`;

    EL.openModal(html, (ov) => {
      const close = () => { unState.open = false; EL.closeModal(); };
      const xBtn = ov.querySelector("#un-x");
      const clBtn = ov.querySelector("#un-close");
      if (xBtn) xBtn.onclick = close;
      if (clBtn) clBtn.onclick = close;
      ov.onmousedown = (e) => { if (e.target === ov && !busy) close(); };

      const qChk = ov.querySelector("#un-quiet");
      if (qChk) qChk.onchange = (e) => { unState.preferQuiet = e.target.checked; };
      const rmChk = ov.querySelector("#un-rm-cat");
      if (rmChk) rmChk.onchange = (e) => { unState.removeFromCatalog = e.target.checked; renderModal(); };

      const revoBtn = ov.querySelector("#un-revo");
      if (revoBtn) {
        revoBtn.onclick = () => {
          try { if (navigator.clipboard) navigator.clipboard.writeText(title); } catch (_) { }
          if (EL.PREVIEW) {
            EL.toast(t(`Preview — would open Revo Uninstaller with "${title}" copied`, "معاينة — سيتم فتح Revo Uninstaller"));
            return;
          }
          EL.mod("scanner", "uninstallOpenRevo", { name: title });
        };
      }

      const runBtn = ov.querySelector("#un-run");
      if (runBtn) {
        runBtn.onclick = () => {
          unState.running = true;
          unState.statusText = "";
          renderModal();
          if (EL.PREVIEW) {
            setTimeout(() => onMessage({ event: "uninstallRan", ok: true, hasCommand: true, message: "Preview uninstaller finished.", residues: unState.residues, startup: unState.startup }), 250);
            return;
          }
          EL.mod("scanner", "uninstallRun", {
            name: title,
            exe: (tgt && tgt.exePath) || unState.exe,
            publisher: (tgt && tgt.publisher) || unState.publisher,
            wingetId: (tgt && tgt.wingetId) || unState.wingetId,
            aumid: (tgt && tgt.aumid) || unState.aumid,
            kind: unState.kind,
            quiet: unState.preferQuiet,
          });
        };
      }

      const rescanBtn = ov.querySelector("#un-rescan");
      if (rescanBtn) {
        rescanBtn.onclick = () => {
          unState.loading = true;
          renderModal();
          if (!EL.PREVIEW) {
            EL.mod("scanner", "uninstallInspect", {
              name: title,
              exe: (tgt && tgt.exePath) || unState.exe,
              publisher: (tgt && tgt.publisher) || unState.publisher,
              wingetId: (tgt && tgt.wingetId) || unState.wingetId,
              aumid: (tgt && tgt.aumid) || unState.aumid,
              kind: unState.kind,
            });
          } else setTimeout(() => onMessage({ event: "uninstallInfo", target: tgt, residues: unState.residues, startup: unState.startup }), 120);
        };
      }

      ov.querySelectorAll("[data-un-st-off]").forEach((btn) => {
        btn.onclick = () => {
          const id = btn.dataset.unStOff;
          if (EL.PREVIEW) {
            unState.startup = unState.startup.filter((x) => x.id !== id);
            renderModal();
            return;
          }
          EL.mod("scanner", "startupDisable", {
            id,
            name: title,
            exe: (tgt && tgt.exePath) || unState.exe,
            publisher: (tgt && tgt.publisher) || unState.publisher,
            wingetId: (tgt && tgt.wingetId) || unState.wingetId,
            aumid: (tgt && tgt.aumid) || unState.aumid,
            kind: unState.kind,
          });
        };
      });

      ov.querySelectorAll("[data-un-res]").forEach((chk) => {
        chk.onchange = () => {
          const id = chk.dataset.unRes;
          if (chk.checked) unState.selectedResidues.add(id);
          else unState.selectedResidues.delete(id);
          renderModal();
        };
      });

      const sAll = ov.querySelector("#un-sel-all");
      if (sAll) sAll.onclick = () => { unState.selectedResidues = new Set(unState.residues.map((r) => r.id)); renderModal(); };
      const sNone = ov.querySelector("#un-sel-none");
      if (sNone) sNone.onclick = () => { unState.selectedResidues.clear(); renderModal(); };

      const cleanBtn = ov.querySelector("#un-clean");
      if (cleanBtn) {
        cleanBtn.onclick = () => {
          const picked = unState.residues.filter((r) => unState.selectedResidues.has(r.id));
          unState.cleaning = true;
          renderModal();
          if (EL.PREVIEW) {
            setTimeout(() => onMessage({ event: "uninstallCleaned", okCount: picked.length, failCount: 0, outcomes: picked.map((p) => ({ id: p.id, kind: p.kind, path: p.path, ok: true, message: "Moved to Recycle Bin." })), residues: [], startup: [] }), 200);
            return;
          }
          EL.mod("scanner", "uninstallClean", {
            appId: unState.appId,
            appName: title,
            exe: (tgt && tgt.exePath) || unState.exe,
            publisher: (tgt && tgt.publisher) || unState.publisher,
            wingetId: (tgt && tgt.wingetId) || unState.wingetId,
            aumid: (tgt && tgt.aumid) || unState.aumid,
            kind: unState.kind,
            removeFromCatalog: unState.removeFromCatalog,
            items: picked.map((r) => ({ id: r.id, kind: r.kind, label: r.label, path: r.path })),
          });
        };
      }
    });
  }

  function openStartupManager() {
    unState.open = false;
    unState.startupMgrOpen = true;
    unState.startupMgrLoading = true;
    unState.startupMgrItems = [];
    renderStartupManagerModal();
    if (EL.PREVIEW) {
      setTimeout(() => onMessage({
        event: "startupList",
        ok: true,
        items: [
          { id: "reg:HKCU:SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run:SampleTray", name: "SampleTray", command: "\"C:\\Program Files\\Sample\\tray.exe\"", location: "HKCU\\Run", hive: "HKCU" },
        ],
      }), 120);
      return;
    }
    EL.mod("scanner", "startupList", {});
  }

  function renderStartupManagerModal() {
    if (!unState.startupMgrOpen || !EL.openModal) return;
    const { esc } = EL;
    const rows = unState.startupMgrItems || [];
    const html = `<div class="modal" style="width:min(680px,100%);max-height:min(720px,calc(100vh - 36px))">
      <header>
        <h2>${esc(t("Windows Startup Apps", "تطبيقات بدء تشغيل Windows"))}</h2>
        <button type="button" class="x" id="sm-x">×</button>
      </header>
      <div class="content">
        <p class="hint" style="margin-top:0">${esc(t("Apps registered to launch automatically when Windows signs in. Disable any you don't want opening on startup.", "التطبيقات التي تعمل تلقائياً عند دخول Windows. عطّل ما لا تريد فتحه تلقائياً."))}</p>
        ${unState.startupMgrLoading
          ? `<div class="empty" style="padding:24px 10px"><h3>${esc(t("Scanning Windows Startup entries…", "جارٍ فحص قائمة بدء التشغيل…"))}</h3></div>`
          : !rows.length
            ? `<div class="empty" style="padding:24px 10px"><h3>${esc(t("No user startup entries found", "لا توجد إدخالات بدء تشغيل"))}</h3></div>`
            : `<div class="implist sc-list" style="max-height:360px">
                ${rows.map((st) => `<div class="improw up-row">
                  <div style="min-width:0;flex:1">
                    <div class="in-name">${esc(st.name)} <span class="chip dim">${esc(st.hive)}</span> <span class="chip">${esc(st.location)}</span></div>
                    <div class="in-sub">${esc(st.command)}</div>
                  </div>
                  <button type="button" class="btn small danger" data-sm-off="${esc(st.id)}">${esc(t("Disable startup", "تعطيل"))}</button>
                </div>`).join("")}
              </div>`}
      </div>
      <footer>
        <button type="button" class="btn small" id="sm-refresh" ${unState.startupMgrLoading ? "disabled" : ""}>${esc(t("Refresh", "تحديث"))}</button>
        <span class="spacer"></span>
        <button type="button" class="btn" id="sm-close">${esc(t("Close", "إغلاق"))}</button>
      </footer>
    </div>`;

    EL.openModal(html, (ov) => {
      const close = () => { unState.startupMgrOpen = false; EL.closeModal(); };
      const x = ov.querySelector("#sm-x");
      const cl = ov.querySelector("#sm-close");
      if (x) x.onclick = close;
      if (cl) cl.onclick = close;
      ov.onmousedown = (e) => { if (e.target === ov) close(); };
      const ref = ov.querySelector("#sm-refresh");
      if (ref) ref.onclick = () => openStartupManager();
      ov.querySelectorAll("[data-sm-off]").forEach((btn) => {
        btn.onclick = () => {
          const id = btn.dataset.smOff;
          if (EL.PREVIEW) {
            unState.startupMgrItems = unState.startupMgrItems.filter((x) => x.id !== id);
            renderStartupManagerModal();
            return;
          }
          EL.mod("scanner", "startupDisable", { id });
        };
      });
    });
  }

  EL.views.uninstall = {
    open,
    openStartupManager,
    onMessage,
  };
})();
