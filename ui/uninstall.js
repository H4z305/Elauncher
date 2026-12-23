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
    session: "",
    asked: "",
    needsConfirm: false,
    gone: false,
    leftAlone: [],
    confirming: false,
    backupDir: "",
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
    unState.session = "";
    unState.asked = "";
    unState.needsConfirm = false;
    unState.gone = false;
    unState.leftAlone = [];
    unState.confirming = false;
    unState.backupDir = "";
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
          gone: false,
          leftAlone: [{ path: "C:\\ProgramData\\Example Publisher", reason: "other", other: "Example Viewer" }],
          startup: [
            { id: "reg:HKCU:SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run:SampleApp", name: "SampleApp", command: "\"C:\\Program Files\\Sample App\\app.exe\" --tray", location: "HKCU\\Run", hive: "HKCU" },
          ],
          residues: [
            { id: "folder:C:\\Program Files\\Sample App", kind: "folder", label: "Install folder", path: "C:\\Program Files\\Sample App", sizeBytes: 42000000, checkedByDefault: false, fileCount: 3, files: ["app.exe", "uninstall.exe", "My Projects\\notes.txt"] },
            { id: "appdata:C:\\Users\\Alice\\AppData\\Roaming\\Sample App", kind: "appdata", label: "AppData (Roaming): Sample App", path: "C:\\Users\\Alice\\AppData\\Roaming\\Sample App", sizeBytes: 3100000, checkedByDefault: false },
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
    if (data.session) unState.session = data.session;
    if (data.asked) unState.asked = data.asked;
    if (Array.isArray(data.leftAlone)) unState.leftAlone = data.leftAlone;
    if (data.residues) { unState.needsConfirm = !!data.needsConfirm; unState.gone = !!data.gone; }
    unState.confirming = false;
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
      unState.loading = unState.running = unState.cleaning = false;
      applyInspectionData(data);
      if (data.changed) {
        unState.outcomes = [];
        unState.statusErr = true;
        unState.statusText = t("Nothing was removed: something has changed since this list was shown. This is the new list.", "لم يُزل أي شيء: تغيّر شيء منذ عرض القائمة. هذه هي القائمة الجديدة.");
      }
      renderModal();
      return;
    }

    if (data.event === "uninstallRan") {
      unState.running = false;
      applyInspectionData(data);
      unState.statusText = data.message || "";
      unState.statusErr = !data.ok && data.hasCommand;
      if (data.ok === true && unState.gone) unState.statusText = t("The program is gone. Below is what it left behind.", "أُزيل البرنامج. في الأسفل ما تركه وراءه.");
      else if (data.ok === true) unState.statusText = t("The uninstaller has ended, but the program is still there. It may need a moment: press “Rescan residues”. Nothing is ticked until the program is gone.", "انتهى المزيل، لكن البرنامج ما زال موجوداً. قد يحتاج إلى لحظات: اضغط «إعادة فحص البقايا». لن يُحدَّد أي شيء قبل أن يُزال البرنامج.");
      if (data.ok === true && unState.gone && EL.views.scanner && EL.views.scanner.onAppUninstalled) {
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
      unState.backupDir = data.backupDir || "";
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
        `Removed ${fmtNum(data.okCount || 0)} item(s)${data.failCount ? `, ${fmtNum(data.failCount)} left alone` : ""}${data.removedFromCatalog ? " · removed from launcher" : ""}.`,
        `تمت إزالة ${EL.arCount(data.okCount || 0, "entry", true)}${data.failCount ? `، وتُرك ${EL.arCount(data.failCount, "entry")}` : ""}${data.removedFromCatalog ? " · وحُذف من المشغّل" : ""}.`
      );
      unState.statusErr = (data.failCount || 0) > 0;
      EL.toast(unState.statusText, unState.statusErr);
      renderModal();
      return;
    }

    if (data.event === "startupSet") {
      if (Array.isArray(data.allStartup)) {
        unState.startupMgrItems = data.allStartup;
        const now = new Map(data.allStartup.map((s) => [s.id, s]));
        unState.startup = unState.startup.filter((s) => now.has(s.id)).map((s) => now.get(s.id));
      }
      EL.toast(data.message || "", !data.ok);
      if (unState.startupMgrOpen) renderStartupManagerModal();
      else if (unState.open) renderModal();
      return;
    }

    if (data.event === "uninstallRevoOpened") {
      EL.toast(data.message || t("Opened Revo Uninstaller", "تم فتح Revo Uninstaller"), !data.ok);
    }
  }

  // Why something was not offered, in one sentence (HTML).
  function reasonText(item) {
    const other = `<bdi>${EL.esc(item.other || "")}</bdi>`;
    switch (item.reason) {
      case "other": return t(`${other} uses this too.`, `يستخدمه أيضاً ${other}.`);
      case "vendor": return t("This is the folder of the company, not of this one program.", "هذا مجلد الشركة كلها، لا مجلد هذا البرنامج وحده.");
      case "path": return t("Command-line tools of other programs live here.", "توجد هنا أدوات سطر أوامر لبرامج أخرى.");
      case "shared": return t("Windows, your own files or many programs share this place.", "مكان يشترك فيه Windows أو ملفاتك أو برامج كثيرة.");
      case "deep": return t("As administrator, Elauncher removes only a program's own main folder.", "بصلاحية المسؤول لا يزيل Elauncher إلا المجلد الرئيسي للبرنامج نفسه.");
      default: return t("Nothing shows for certain that this belongs to the program.", "لا شيء يؤكد أن هذا يخص البرنامج.");
    }
  }

  // A folder that is not certainly empty. The files may be the user's own, so only the user ticks it, one by one.
  function holdsFiles(r) { return (r.kind === "folder" || r.kind === "appdata") && (Number(r.fileCount) > 0 || !!r.sizeIsMinimum); }

  // "3 files", "more than 4000 files" and a few names, for one or several folders (HTML).
  function filesText(list) {
    const n = list.reduce((sum, r) => sum + (Number(r.fileCount) || 0), 0);
    const more = list.some((r) => r.sizeIsMinimum);
    const names = list.flatMap((r) => r.files || []).slice(0, 3).map((f) => `<bdi dir="ltr">${EL.esc(f)}</bdi>`);
    const count = !n ? t("files that could not be counted", "ملفات تعذّر عدّها")
      : `${more ? t("more than ", "أكثر من ") : ""}${t(n === 1 ? "1 file" : `${fmtNum(n)} files`, EL.arCount(n, "file", more))}`;
    return `${count}${names.length ? ` (${names.join(t(", ", "، "))}${n > names.length || more ? " …" : ""})` : ""}`;
  }

  function residueRow(r, busy) {
    const { esc } = EL;
    const sz = fmtBytes(r.sizeBytes);
    return `<div class="improw up-row">
      <label>
        <input type="checkbox" data-un-res="${esc(r.id)}" ${unState.selectedResidues.has(r.id) ? "checked" : ""} ${busy ? "disabled" : ""}>
        <span class="in-name">${esc(EL.loc(r.label))}</span>
        <span class="chip dim">${esc(EL.loc(r.kind))}</span>
        ${sz ? `<span class="chip">${r.sizeIsMinimum ? esc(t("more than", "أكثر من")) + " " : ""}<bdi dir="ltr">${esc(sz)}</bdi></span>` : ""}
        ${r.requiresAdmin ? `<span class="chip warn">UAC</span>` : ""}
      </label>
      <span class="in-sub" title="${esc(r.path)}"><bdi>${esc(r.path)}</bdi></span>
      ${holdsFiles(r) ? `<div class="hint" data-un-files style="flex:1 1 100%;margin:2px 0 0;overflow-wrap:anywhere">${t("Still in it:", "ما زال فيه:")} ${filesText([r])}.${unState.gone && r.kind === "folder" && !unState.selectedResidues.has(r.id)
        ? ` ${esc(t("They may be yours or another program's, so this is not ticked.", "قد تكون لك أو لبرنامج آخر، لذلك لم يُحدَّد."))}` : ""}</div>` : ""}
    </div>`;
  }

  // Off keeps the entry, so it can always be switched on again.
  function startupButton(st, attr, busy) {
    const { esc } = EL;
    if (st.canSwitch === false) return `<span class="chip dim">${esc(t("Runs once", "يعمل مرة واحدة"))}</span>`;
    const on = st.on !== false;
    return `<button type="button" class="btn small" ${attr}="${esc(st.id)}" data-st-on="${on ? "0" : "1"}" ${busy ? "disabled" : ""}>${esc(on ? t("Turn off", "إيقاف") : t("Turn on", "تشغيل"))}</button>`;
  }

  function setStartup(btn, id, items) {
    const on = btn.dataset.stOn === "1";
    if (EL.PREVIEW) return items.map((x) => (x.id === id ? Object.assign({}, x, { on }) : x));
    EL.mod("scanner", "startupSet", { id, on });
    return items;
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
    } else if (unState.needsConfirm) {
      body = `<div class="wu-note" style="margin-bottom:10px"><b>${esc(t("Is this the right program?", "هل هذا هو البرنامج المقصود؟"))}</b>
          <div style="margin-top:6px">${t(`You clicked “<bdi>${esc(unState.asked)}</bdi>”. What Windows has under this name or in this place is:`, `نقرت على «<bdi>${esc(unState.asked)}</bdi>». وما وجدناه في Windows بهذا الاسم أو في هذا المكان هو:`)}</div></div>
        <div class="wu-head-card" style="margin-bottom:10px"><div style="min-width:0">
          <b><bdi>${esc(title)}</bdi></b>
          <div class="hint"><bdi>${esc([tgt && tgt.publisher, tgt && tgt.version ? `v${tgt.version}` : ""].filter(Boolean).join(" · "))}</bdi></div>
          ${tgt && tgt.installLocation ? `<div class="hint" style="font-family:var(--mono);font-size:.72rem;margin-top:3px;overflow-wrap:anywhere"><bdi>${esc(tgt.installLocation)}</bdi></div>` : ""}
        </div></div>
        ${tgt && tgt.pathDiffers ? `<div class="hint" style="margin-bottom:8px;overflow-wrap:anywhere">${esc(t("What you clicked is somewhere else:", "أما ما نقرت عليه فموجود في مكان آخر:"))} <bdi style="font-family:var(--mono);font-size:.72rem">${esc(unState.exe)}</bdi></div>` : ""}
        <div class="hint">${esc(t("Nothing happens until you answer. If this is not what you meant, close this window.", "لن يحدث شيء قبل أن تجيب. إن لم يكن هذا ما تقصده فأغلق هذه النافذة."))}</div>`;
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
        body += `<div class="${unState.statusErr ? "sc-error" : "wu-note"}" style="margin-bottom:10px">${esc(EL.loc(unState.statusText))}</div>`;
      }

      if (unState.startup.length) {
        body += `<div class="setgroup" style="margin-top:4px">${esc(t("Windows Startup entries", "إدخالات بدء تشغيل Windows"))}</div>
          <div class="implist" style="margin-bottom:10px">
            ${unState.startup.map((st) => `<div class="improw up-row">
              <div style="min-width:0;flex:1">
                <div class="in-name">${esc(st.name)} <span class="chip dim">${esc(st.hive)}</span></div>
                <div class="in-sub">${esc(st.command)}</div>
              </div>
              ${startupButton(st, "data-un-st", busy)}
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
          ${uninstCmd && !unState.gone ? `<button type="button" class="btn primary small" id="un-run" ${busy ? "disabled" : ""}>${esc(unState.running ? t("Uninstalling…", "جارٍ الإلغاء…") : t("Run Uninstaller + Scan Residues", "تشغيل المزيل + فحص البقايا"))}</button>` : ""}
          <button type="button" class="btn small" id="un-rescan" ${busy ? "disabled" : ""}>${esc(t("Rescan residues", "إعادة فحص البقايا"))}</button>
        </div>
      </div>`;

      const data = unState.residues.filter((r) => r.kind === "appdata");
      const rest = unState.residues.filter((r) => r.kind !== "appdata");
      if (unState.residues.length && !unState.gone) {
        body += `<div class="wu-note" style="margin-bottom:8px">${esc(t("The program is still installed, so nothing is ticked. Run its uninstaller first.", "البرنامج ما زال مثبّتاً، لذلك لم يُحدَّد شيء. شغّل مزيله أولاً."))}</div>`;
      }
      if (rest.length) {
        const selCount = rest.filter((r) => unState.selectedResidues.has(r.id)).length;
        body += `<div class="up-ghead" style="margin-bottom:6px">
          <b>${esc(t(`Leftovers (${fmtNum(rest.length)})`, `البقايا (${fmtNum(rest.length)})`))}</b>
          <span>${esc(t(`${fmtNum(selCount)} selected`, `المحدد: ${fmtNum(selCount)}`))}</span>
          <button type="button" class="btn small" id="un-sel-all" style="margin-inline-start:auto" ${busy ? "disabled" : ""}>${esc(t("All", "الكل"))}</button>
          <button type="button" class="btn small" id="un-sel-none" ${busy ? "disabled" : ""}>${esc(t("None", "بلا"))}</button>
        </div>
        <div class="implist sc-list" style="max-height:230px">${rest.map((r) => residueRow(r, busy)).join("")}</div>`;
      }
      if (data.length) {
        body += `<div class="setgroup" style="margin-top:10px">${esc(t("Your data for this app", "بياناتك في هذا التطبيق"))}</div>
          <div class="hint" style="margin:0 0 6px">${esc(t("Settings, messages or files may be in here. Tick it only if you no longer need them.", "قد تكون هنا إعدادات أو رسائل أو ملفات. لا تحددها إلا إذا لم تعد تحتاجها."))}</div>
          <div class="implist sc-list" style="max-height:160px">${data.map((r) => residueRow(r, busy)).join("")}</div>`;
      }
      if (!unState.residues.length) {
        body += `<div class="hint">${esc(t("Nothing found that certainly belongs to this program.", "لم يُعثر على شيء يخص هذا البرنامج بالتأكيد."))}</div>`;
      }
      if (unState.leftAlone.length) {
        body += `<div class="setgroup" style="margin-top:10px">${esc(t("Left alone", "تُركت كما هي"))}</div>
          <div class="implist" id="un-left">${unState.leftAlone.map((l) => `<div class="improw"><div style="min-width:0">
            <bdi style="font-family:var(--mono);font-size:.72rem;overflow-wrap:anywhere">${esc(l.path)}</bdi>
            <div class="hint" style="margin:2px 0 0">${reasonText(l)}</div></div></div>`).join("")}</div>`;
      }

      if (unState.outcomes.length) {
        body += `<div class="up-console" style="margin-top:10px;max-height:110px">${esc(
          unState.outcomes.map((o) => `${o.ok ? "✓" : "✗"} ${o.path} — ${EL.loc(o.message)}`).join("\n")
        )}</div>`;
        body += `<div class="hint" style="margin-top:6px">${esc(t("To undo: restore folders and shortcuts from the Recycle Bin.", "للتراجع: استعد المجلدات والاختصارات من سلة المحذوفات."))}${unState.backupDir
          ? ` ${esc(t("Registry entries and tasks were backed up first; double-click a .reg file to bring its entries back.", "نُسخت مدخلات السجل والمهام احتياطياً أولاً؛ انقر ملف .reg مرتين لاستعادة مدخلاته."))} <button type="button" class="btn small" id="un-backups">${esc(t("Open backup folder", "فتح مجلد النسخ الاحتياطية"))}</button>` : ""}</div>`;
      }
      body += `<div class="hint" style="margin-top:8px">${esc(t("“Open in Revo Uninstaller” starts Revo Uninstaller (VS Revo Group), if you have it. The rest is Elauncher itself.", "زر Revo Uninstaller يفتح أداة VS Revo Group إن كانت مثبّتة لديك. وما عدا ذلك يقوم به Elauncher نفسه."))}</div>`;
    }

    const full = unState.residues.filter((r) => unState.selectedResidues.has(r.id) && holdsFiles(r));
    const canClean = !busy && (unState.selectedResidues.size > 0 || (unState.removeFromCatalog && unState.appId));
    const html = `<div class="modal" style="width:min(660px,100%);max-height:min(720px,calc(100vh - 36px))">
      <header>
        <h2>${esc(t(`Clean Uninstall — ${title}`, `إزالة شاملة — ${title}`))}</h2>
        <button type="button" class="x" id="un-x">×</button>
      </header>
      <div class="content">${body}</div>
      <footer>
        ${unState.confirming ? `<span id="un-ask" style="margin-inline-end:auto;min-width:0;overflow-wrap:anywhere">${esc(t(`Remove ${fmtNum(unState.selectedResidues.size)} item(s)? Folders and files go to the Recycle Bin.`, `إزالة ${EL.arCount(unState.selectedResidues.size, "entry", true)}؟ تُنقل المجلدات والملفات إلى سلة المحذوفات.`))}${full.length
          ? ` <b>${t("What is still in the folders goes too:", "ويُزال معها ما بقي في المجلدات:")}</b> ${filesText(full)}.` : ""}</span>` : ""}
        <button type="button" class="btn" id="un-close" style="flex:none">${esc(unState.confirming ? t("Cancel", "إلغاء") : t("Close", "إغلاق"))}</button>
        ${unState.loading ? "" : unState.needsConfirm
          ? `<button type="button" class="btn danger" id="un-confirm">${esc(t("Yes, this one", "نعم، هذا هو"))}</button>`
          : `<button type="button" class="btn danger" id="un-clean" style="flex:none" ${canClean ? "" : "disabled"}>${esc(unState.cleaning
            ? t("Cleaning…", "جارٍ التنظيف…")
            : unState.confirming ? t("Yes, remove", "نعم، أزل")
            : t(`Clean Selected (${fmtNum(unState.selectedResidues.size)})`, `تنظيف المحدد (${fmtNum(unState.selectedResidues.size)})`))}</button>`}
      </footer>
    </div>`;

    EL.openModal(html, (ov) => {
      const close = () => { unState.open = false; EL.closeModal(); };
      const xBtn = ov.querySelector("#un-x");
      const clBtn = ov.querySelector("#un-close");
      if (xBtn) xBtn.onclick = close;
      if (clBtn) clBtn.onclick = () => { if (unState.confirming) { unState.confirming = false; renderModal(); } else close(); };
      const okBtn = ov.querySelector("#un-confirm");
      if (okBtn) okBtn.onclick = () => {
        unState.loading = true;
        renderModal();
        if (EL.PREVIEW) { setTimeout(() => onMessage({ event: "uninstallInfo", target: tgt, residues: unState.residues, startup: unState.startup }), 120); return; }
        EL.mod("scanner", "uninstallConfirm", { session: unState.session });
      };
      const bkBtn = ov.querySelector("#un-backups");
      if (bkBtn) bkBtn.onclick = () => { if (!EL.PREVIEW) EL.send("openUninstallBackups"); };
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
          EL.mod("scanner", "uninstallRun", { session: unState.session, quiet: unState.preferQuiet });
        };
      }

      const rescanBtn = ov.querySelector("#un-rescan");
      if (rescanBtn) {
        rescanBtn.onclick = () => {
          unState.loading = true;
          renderModal();
          if (!EL.PREVIEW) {
            EL.mod("scanner", "uninstallRescan", { session: unState.session });
          } else setTimeout(() => onMessage({ event: "uninstallInfo", target: tgt, residues: unState.residues, startup: unState.startup }), 120);
        };
      }

      ov.querySelectorAll("[data-un-st]").forEach((btn) => {
        btn.onclick = () => { unState.startup = setStartup(btn, btn.dataset.unSt, unState.startup); if (EL.PREVIEW) renderModal(); };
      });

      ov.querySelectorAll("[data-un-res]").forEach((chk) => {
        chk.onchange = () => {
          const id = chk.dataset.unRes;
          if (chk.checked) unState.selectedResidues.add(id);
          else unState.selectedResidues.delete(id);
          unState.confirming = false;
          renderModal();
        };
      });

      const sAll = ov.querySelector("#un-sel-all");
      if (sAll) sAll.onclick = () => { unState.residues.filter((r) => r.kind !== "appdata" && !holdsFiles(r)).forEach((r) => unState.selectedResidues.add(r.id)); unState.confirming = false; renderModal(); };
      const sNone = ov.querySelector("#un-sel-none");
      if (sNone) sNone.onclick = () => { unState.selectedResidues.clear(); unState.confirming = false; renderModal(); };

      const cleanBtn = ov.querySelector("#un-clean");
      if (cleanBtn) {
        cleanBtn.onclick = () => {
          const picked = unState.residues.filter((r) => unState.selectedResidues.has(r.id));
          if (picked.length && !unState.confirming) { unState.confirming = true; renderModal(); return; }
          unState.confirming = false;
          unState.cleaning = true;
          renderModal();
          if (EL.PREVIEW) {
            setTimeout(() => onMessage({ event: "uninstallCleaned", okCount: picked.length, failCount: 0, outcomes: picked.map((p) => ({ id: p.id, kind: p.kind, path: p.path, ok: true, message: "Moved to Recycle Bin." })), residues: [], startup: [] }), 200);
            return;
          }
          EL.mod("scanner", "uninstallClean", {
            session: unState.session,
            ids: picked.map((r) => r.id),
            appId: unState.appId,
            removeFromCatalog: unState.removeFromCatalog,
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
        <p class="hint" style="margin-top:0">${esc(t("Apps that start when you sign in to Windows. Turning one off keeps its entry, so you can turn it on again here or in Task Manager.", "تطبيقات تعمل عند تسجيل الدخول إلى Windows. إيقاف أي منها يُبقي مدخله، فيمكنك تشغيله من جديد هنا أو من مدير المهام."))}</p>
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
                  ${startupButton(st, "data-sm-st", false)}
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
      ov.querySelectorAll("[data-sm-st]").forEach((btn) => {
        btn.onclick = () => { unState.startupMgrItems = setStartup(btn, btn.dataset.smSt, unState.startupMgrItems); if (EL.PREVIEW) renderStartupManagerModal(); };
      });
    });
  }

  EL.views.uninstall = {
    open,
    openStartupManager,
    onMessage,
  };
})();
