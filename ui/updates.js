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
    preventAutoRestart: true,
    preventAutoLaunch: false,
    stopping: false,
    previewTimer: null,
    blocklist: ["onedrive", "python"],
    restartGuard: null,
    restartPrompt: null,
    restartCountdown: false,
    tracker: [],
    failedMap: new Map(),
    logs: [],
    lastResult: null,
    summary: null,
    optionsOpen: false,
    sourcesOpen: false,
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

  const wanted = (i) => !i.excluded && !i.held && !i.skipped;
  const pendingCount = () => upState.items.filter(wanted).length;

  function scan() {
    upState.loading = true;
    upState.lastResult = null;
    upState.summary = null;
    upState.tracker = [];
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

  function visibleItems() {
    const q = upState.q.trim().toLowerCase();
    return upState.items.filter((it) => (upState.showHidden ? !wanted(it) : wanted(it)) &&
      (upState.filterSrc === "all" || it.source === upState.filterSrc) &&
      (!q || `${it.name} ${it.id} ${it.source}`.toLowerCase().includes(q)))
      .sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));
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

  const sourceName = (id) => { const s = upState.sources.find((x) => x.id === id); return EL.loc(s ? s.name : id); };
  const rowOf = (key) => (upState.tracker || []).find((r) => r.key.toLowerCase() === String(key).toLowerCase());
  const canAdmin = (source) => source === "winget" || source === "choco" || source === "windows-update";
  const canShowInstaller = (source) => source === "winget";

  // What went wrong and what to do about it, in one sentence. The words come from UpdaterExec.FailureReason.
  function reasonText(reason) {
    return {
      admin: t("It needs administrator rights.", "يحتاج إلى صلاحيات المسؤول."),
      "in-use": t("The program was open, or something held on to its files. Close it and try again.", "كان البرنامج مفتوحاً أو كانت ملفاته قيد الاستخدام. أغلقه ثم حاول من جديد."),
      busy: t("Another installation was running. Try again in a moment.", "كان هناك تثبيت آخر جارياً. حاول بعد لحظات."),
      network: t("The download did not work. Check the internet connection.", "لم ينجح التنزيل. تحقق من الاتصال بالإنترنت."),
      damaged: t("The downloaded file was damaged or not the expected one, so it was not installed.", "كان الملف الذي نُزّل تالفاً أو غير المتوقع، فلم يُثبَّت."),
      "no-installer": t("There is no installer that works without its own window. Try it with the installer’s window.", "لا يوجد مثبّت يعمل دون نافذته. جرّب مع نافذة المثبّت."),
      "not-found": t("The package was not found any more.", "لم يعد من الممكن العثور على الحزمة."),
      disk: t("There is not enough free space.", "لا توجد مساحة كافية على القرص."),
      cancelled: t("It was cancelled.", "أُلغي."),
      restart: t("Windows has to restart first.", "يجب إعادة تشغيل Windows أولاً."),
      policy: t("A rule on this PC does not allow it.", "تمنعه سياسة على هذا الجهاز."),
      timeout: t("It took too long and was stopped.", "استغرق وقتاً طويلاً فأُوقف."),
    }[reason] || t("The installer reported a problem.", "أبلغ المثبّت عن مشكلة.");
  }

  function startApplyTargets(target, opts) {
    if (!target || !target.length || upState.applying) return;
    const o = opts || {};
    upState.applying = true;
    upState.stopping = false;
    upState.summary = null;
    for (const it of target) upState.failedMap.delete(itemKey(it).toLowerCase());
    upState.tracker = target.map((it) => ({ key: itemKey(it), source: it.source, id: it.id, name: it.name || it.id, status: "queued", stage: "queued", percent: 0, detail: "" }));
    upState.logs = [`Updating ${target.length} item(s)${o.interactive ? " with the installer's window" : o.runElevated ? " as administrator" : ""}...`];
    upState.lastResult = null;
    EL.render();
    if (EL.PREVIEW) return previewRun(target);
    EL.mod("updater", "apply", {
      keys: target.map(itemKey),
      runElevated: typeof o.runElevated === "boolean" ? o.runElevated : upState.runElevated,
      createRestorePoint: upState.createRestorePoint,
      preventAutoRestart: getPreventAutoRestart(),
      preventAutoLaunch: getPreventAutoLaunch(),
      interactive: !!o.interactive,
    });
  }

  function previewRun(target) {
    let i = 0, failed = 0;
    const step = () => {
      if (i >= target.length || upState.stopping) return onMessage({ event: "applyDone", ok: !failed, cancelled: upState.stopping, okCount: i - failed, failCount: failed, remainingItems: upState.items.filter((x) => { const r = rowOf(itemKey(x)); return !r || r.status !== "done"; }), tidiedCount: 0 });
      const cur = target[i++], key = itemKey(cur), ok = i !== 2;
      if (!ok) failed++;
      onMessage({ event: "itemStart", key, source: cur.source, id: cur.id, stage: "downloading", percent: 35 });
      upState.previewTimer = setTimeout(() => { onMessage({ event: "itemDone", key, source: cur.source, id: cur.id, ok, reason: ok ? "" : "in-use", line: "" }); step(); }, 250);
    };
    step();
  }

  // ───────────────────────── one row ─────────────────────────
  function stageText(r) {
    return {
      done: t("Updated", "تم التحديث"), reboot: t("Updated. Finishes when Windows restarts.", "تم التحديث. يكتمل عند إعادة تشغيل Windows."),
      verifying: t("Checking the download…", "جارٍ التحقق من الملف…"), installing: t("Installing…", "جارٍ التثبيت…"),
      downloading: typeof r.percent === "number" && r.percent > 0 ? t(`Downloading ${fmtNum(r.percent)}%`, `جارٍ التنزيل ${fmtNum(r.percent)}%`) : t("Downloading…", "جارٍ التنزيل…"),
      queued: t("Waiting", "في الانتظار"),
    }[r.stage] || "";
  }

  function stateHtml(it) {
    const { esc } = EL, k = itemKey(it), r = rowOf(k), fail = upState.failedMap.get(k.toLowerCase());
    if (r && r.status === "done") return `<div class="up-state ok"><span aria-hidden="true">✓</span> ${esc(stageText(r))}</div>`;
    if (r && upState.applying && r.status !== "failed") {
      const busy = r.status === "active", sure = typeof r.percent === "number" && r.percent > 0 && r.stage === "downloading";
      return `<div class="up-state"><span>${esc(stageText(r))}</span>${busy ? `<div class="up-pbar sm"><div class="up-pfill ${sure ? "" : "indet"}" style="width:${sure ? fmtNum(r.percent) : 38}%"></div></div>` : ""}</div>`;
    }
    if (!fail) return "";
    const again = upState.applying ? "" : `<div class="up-again">
      ${fail.reason === "admin" && canAdmin(it.source) ? "" : `<button type="button" class="btn small" data-up-retry="${esc(k)}">${esc(t("Try again", "المحاولة من جديد"))}</button>`}
      ${canAdmin(it.source) ? `<button type="button" class="btn small" data-up-retry-admin="${esc(k)}">${esc(t("Try as administrator", "المحاولة كمسؤول"))}</button>` : ""}
      ${canShowInstaller(it.source) ? `<button type="button" class="btn small" data-up-retry-ui="${esc(k)}">${esc(t("Show the installer’s window", "إظهار نافذة المثبّت"))}</button>` : ""}</div>`;
    return `<div class="up-state bad"><span><span aria-hidden="true">✕</span> ${esc(t("Not updated.", "لم يُحدَّث."))} ${esc(reasonText(fail.reason))}</span>${again}</div>`;
  }

  function rowHtml(it) {
    const { esc } = EL, k = itemKey(it), off = !wanted(it);
    const flag = {
      major: t("big change", "تغيير كبير"), "reboot-likely": t("may need a restart", "قد يحتاج إلى إعادة تشغيل"),
      "app-running": t("open right now", "مفتوح الآن"), "dev-runtime": t("other programs may rely on it", "قد تعتمد عليه برامج أخرى"),
    };
    const why = it.skipped ? t("this version skipped", "تم تخطي هذا الإصدار") : it.held ? t(`stays on version ${it.heldMajor}`, `يبقى على الإصدار ${it.heldMajor}`)
      : it.blocklisted ? t("matches your never-update list", "ضمن قائمة عدم التحديث") : it.excluded ? t("never updated", "لا يُحدَّث أبداً") : "";
    return `<div class="improw up-item" data-up-row="${esc(k)}">
      <label><input type="checkbox" data-up-key="${esc(k)}" ${upState.selectedKeys.has(k) && !off ? "checked" : ""} ${off || upState.applying ? "disabled" : ""}>
        <span class="up-main"><span class="in-name">${esc(it.name)}</span>
          <span class="up-sub"><span class="up-ver" dir="ltr">${esc(EL.loc(it.current))} → <b>${esc(it.available)}</b></span><span>${esc(sourceName(it.source))}</span>
          ${it.needsAdmin ? `<span>${esc(t("asks for administrator rights", "يطلب صلاحيات المسؤول"))}</span>` : ""}${(it.flags || []).filter((f) => flag[f]).map((f) => `<span class="up-flag">${esc(flag[f])}</span>`).join("")}${why ? `<span class="up-flag">${esc(why)}</span>` : ""}</span></span></label>
      <div class="up-right" data-up-state>${stateHtml(it)}</div>
      ${off
        ? it.blocklisted && !it.skipped ? "" : `<button type="button" class="btn small" data-up-allow="${esc(k)}">${esc(t("Offer again", "عرضه من جديد"))}</button>`
        : `<button type="button" class="tbtn up-menu" data-up-menu="${esc(k)}" aria-haspopup="menu" title="${esc(t("More", "المزيد"))}" aria-label="${esc(t(`More for ${it.name}`, `المزيد حول ${it.name}`))}" ${upState.applying ? "disabled" : ""}>⋯</button>`}
    </div>`;
  }

  function openRowMenu(it, at) {
    const k = itemKey(it), maj = extractMajor(it.available), r = at.getBoundingClientRect();
    EL.showMenu(r.left, r.bottom + 4, [
      { label: t(`Skip version ${it.available}`, `تخطي الإصدار ${it.available}`), run: () => change(it, "skip") },
      { label: t("Never update this app", "عدم تحديث هذا التطبيق أبداً"), run: () => change(it, "never") },
      maj ? { label: t(`Stay below version ${maj}`, `البقاء دون الإصدار ${maj}`), run: () => change(it, "hold", maj) } : undefined, null,
      { label: t("What changed", "ما الذي تغيّر"), run: () => EL.mod("updater", "releaseNotes", { source: it.source, id: it.id }) },
    ]);
  }

  function change(it, what, major) {
    const k = itemKey(it);
    upState.selectedKeys.delete(k);
    upState.failedMap.delete(k.toLowerCase());
    if (EL.PREVIEW) { it.skipped = what === "skip"; it.excluded = what === "never"; it.held = what === "hold"; return EL.render(); }
    if (what === "skip") EL.mod("updater", "skipVersion", { key: k, skip: true });
    if (what === "never") EL.mod("updater", "exclude", { key: k, exclude: true });
    if (what === "hold") EL.mod("updater", "holdMajor", { key: k, major, hold: true });
    EL.toast({ skip: t(`${it.name}: you will hear about the next version.`, `${it.name}: ستُعرض عليك النسخة التالية.`), never: t(`${it.name} is never updated from here.`, `لن يُحدَّث ${it.name} من هنا.`), hold: t(`${it.name} stays below version ${major}.`, `يبقى ${it.name} دون الإصدار ${major}.`) }[what],
      false, { label: t("Undo", "تراجع"), fn: () => allow(k) });
  }

  function allow(key) {
    const it = upState.items.find((x) => itemKey(x) === key);
    if (EL.PREVIEW) { if (it) it.skipped = it.excluded = it.held = false; return EL.render(); }
    EL.mod("updater", "skipVersion", { key, skip: false });
    EL.mod("updater", "exclude", { key, exclude: false });
    EL.mod("updater", "holdMajor", { key, hold: false });
  }

  // ───────────────────────── summary and overall progress ─────────────────────────
  function overall() {
    const rows = upState.tracker, over = rows.filter((r) => r.status === "done" || r.status === "failed").length;
    const sum = rows.reduce((n, r) => n + (r.status === "done" || r.status === "failed" ? 100 : r.status === "active" && typeof r.percent === "number" ? r.percent * 0.8 : 0), 0);
    return { total: rows.length, over, pct: rows.length ? Math.round(sum / rows.length) : 0, now: rows.find((r) => r.status === "active") };
  }
  function progressHtml() {
    const { esc } = EL, o = overall();
    return `<div class="up-now" role="status"><div><b>${esc(t(`${fmtNum(o.over)} of ${fmtNum(o.total)} done`, `اكتمل ${fmtNum(o.over)} من ${fmtNum(o.total)}`))}</b> <span class="muted">${esc(o.now ? o.now.name : "")}</span></div>
      <button type="button" class="btn small" data-up-stop ${upState.stopping ? "disabled" : ""}>${esc(upState.stopping ? t("Stopping…", "جارٍ الإيقاف…") : t("Stop", "إيقاف"))}</button>
      <div class="up-pbar"><div class="up-pfill" style="width:${fmtNum(o.pct)}%"></div></div></div>`;
  }
  function summaryHtml() {
    const { esc } = EL, s = upState.summary;
    if (!s) return "";
    const line = (label, list) => list.length ? `<li><b>${esc(label)}</b> ${esc(list.join(t(", ", "، ")))}</li>` : "";
    return `<div class="notice up-summary" role="status"><div style="flex:1"><b>${esc(s.failed.length
      ? t(`${fmtNum(s.done.length)} updated, ${fmtNum(s.failed.length)} not`, `تم تحديث ${fmtNum(s.done.length)}، ولم يُحدَّث ${fmtNum(s.failed.length)}`)
      : s.stopped ? t("Stopped", "توقّف") : t(`All ${fmtNum(s.done.length)} updated`, `تم تحديث الكل (${fmtNum(s.done.length)})`))}</b>
      <ul>${line(t("Updated:", "تم تحديث:"), s.done)}${line(t("Not updated:", "لم يُحدَّث:"), s.failed)}${line(t("Not started:", "لم يبدأ:"), s.waiting)}${line(t("Closed in the background:", "أُغلق في الخلفية:"), s.closed)}</ul></div>
      ${s.failed.length ? `<button type="button" class="btn small" id="up-retry-all">${esc(t("Try the failed ones again", "إعادة محاولة ما فشل"))}</button>` : ""}
      <button type="button" class="btn small" id="up-sum-ok">${esc(t("OK", "حسناً"))}</button></div>`;
  }

  function patch(key) {
    const now = document.querySelector(".up-now");
    if (now) now.outerHTML = progressHtml();
    const it = upState.items.find((x) => itemKey(x).toLowerCase() === String(key).toLowerCase());
    const row = it && [...document.querySelectorAll("[data-up-row]")].find((n) => n.dataset.upRow === itemKey(it));
    if (row) row.querySelector("[data-up-state]").innerHTML = stateHtml(it);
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
      if (it.isMicrosoft) {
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
            EL.views.scanner.state.q = "Microsoft";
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
    const rows = visibleItems(), free = upState.items.filter(wanted), hidden = upState.items.length - free.length;
    const picked = free.filter((i) => upState.selectedKeys.has(itemKey(i))).length, shown = rows.filter(wanted), on = shown.filter((i) => upState.selectedKeys.has(itemKey(i))).length;
    const wu = EL.views.wushield && EL.views.wushield.getStatus ? EL.views.wushield.getStatus() : null;
    const failedSources = Object.entries(upState.errors || {});

    let html = `<section class="section"><div class="sechead"><b>${esc(t("App updates", "تحديثات التطبيقات"))}</b></div><div class="up-wrap">
      <div class="sc-bar">
        <button type="button" class="btn primary" id="up-apply" ${upState.applying || !picked ? "disabled" : ""}>${esc(upState.applying ? t("Updating…", "جارٍ التحديث…") : picked ? t(`Update ${fmtNum(picked)}`, `تحديث ${EL.arCount(picked, "program", true)}`) : t("Choose what to update", "اختر ما تحدّثه"))}</button>
        <input class="in sc-search" id="up-q" type="search" value="${esc(upState.q)}" placeholder="${esc(t("Search updates", "ابحث في التحديثات"))}" aria-label="${esc(t("Search updates", "ابحث في التحديثات"))}">
        ${hidden || upState.showHidden ? `<label class="chk"><input type="checkbox" id="up-show-hidden" ${upState.showHidden ? "checked" : ""}> ${esc(t(`Show skipped and blocked (${fmtNum(hidden)})`, `إظهار المتخطّى والمحظور (${fmtNum(hidden)})`))}</label>` : ""}
        <button type="button" class="btn small" id="up-rescan" ${upState.loading || upState.applying ? "disabled" : ""}>${esc(upState.loading ? t("Checking…", "جارٍ الفحص…") : t("Check again", "إعادة الفحص"))}</button>
      </div>`;
    html += upState.applying ? progressHtml() : summaryHtml();
    html += renderRestartBanner();
    if (upState.lastResult && upState.lastResult.tidiedCount > 0) {
      html += `<div class="banner" style="cursor:default"><div><b>${fmtNum(upState.lastResult.tidiedCount)}</b> ${esc(t("new desktop shortcuts were moved into Inbox", "اختصارات جديدة على سطح المكتب نُقلت إلى الوارد"))}</div><span></span>
        <button type="button" class="btn small" id="up-undo-tidy" data-batch="${esc(upState.lastResult.tidyBatch)}">${esc(t("Undo", "تراجع"))}</button></div>`;
    }

    if (upState.loading && !upState.items.length) {
      html += `<div class="empty"><h3>${esc(t("Checking for updates…", "جارٍ البحث عن تحديثات…"))}</h3><p>${esc(t("This can take a minute. You can keep using Elauncher.", "قد يستغرق ذلك دقيقة. يمكنك متابعة استخدام Elauncher."))}</p></div>`;
    } else if (!rows.length) {
      html += `<div class="empty"><h3>${esc(upState.q ? t("Nothing matches", "لا توجد نتائج") : t("Everything is up to date", "كل شيء محدّث"))}</h3></div>`;
    } else {
      html += `<div class="implist up-list">${upState.showHidden ? "" : `<label class="improw up-all"><input type="checkbox" id="up-all" ${on && on === shown.length ? "checked" : ""} ${on && on < shown.length ? "data-some" : ""} ${upState.applying ? "disabled" : ""}> <b>${esc(on === shown.length ? t("Select none", "إلغاء تحديد الكل") : t("Select all", "تحديد الكل"))}</b><span class="muted">${fmtNum(on)} / ${fmtNum(shown.length)}</span></label>`}${rows.map(rowHtml).join("")}</div>`;
    }
    if (failedSources.length) html += `<div class="hint">${esc(t("Could not be checked: ", "تعذّر فحص: "))}${failedSources.map(([src, msg]) => `<span title="${esc(msg)}">${esc(sourceName(src))}</span>`).join(t(", ", "، "))}</div>`;

    html += `<details class="up-options" ${upState.optionsOpen ? "open" : ""}><summary>${esc(t("Options", "خيارات"))}</summary>
      <div class="up-opts">
        <label class="chk"><input type="checkbox" id="up-no-reboot" ${getPreventAutoRestart() ? "checked" : ""}> ${esc(t("Ask before restarting the PC", "السؤال قبل إعادة تشغيل الجهاز"))}</label>
        <label class="chk"><input type="checkbox" id="up-no-launch" ${getPreventAutoLaunch() ? "checked" : ""}> ${esc(t("Close background apps that installers start", "إغلاق تطبيقات الخلفية التي تشغّلها المثبتات"))}</label>
        <label class="chk"><input type="checkbox" id="up-elev" ${upState.runElevated ? "checked" : ""}> ${esc(t("Run WinGet as administrator (asks once)", "تشغيل WinGet كمسؤول (يسأل مرة واحدة)"))}</label>
        <label class="chk"><input type="checkbox" id="up-rp" ${upState.createRestorePoint ? "checked" : ""}> ${esc(t("Create a restore point first", "إنشاء نقطة استعادة أولاً"))}</label>
      </div>
      ${upState.sources.length ? `<div class="setgroup">${esc(t("Where to look", "أماكن البحث"))}</div><div class="up-sources">${upState.sources.map((s) => `<label class="wiz-pill ${s.detected ? "det" : ""}">
          <input type="checkbox" data-up-src-toggle="${esc(s.id)}" ${s.enabled ? "checked" : ""} ${!s.detected || upState.applying ? "disabled" : ""}> <span>${esc(EL.loc(s.name))}</span>${s.detected ? "" : `<small>${esc(t("not installed", "غير مثبّت"))}</small>`}</label>`).join("")}</div>` : ""}
      ${renderBlocklistPanel()}
      <div class="sc-bulk"><button type="button" class="btn small" id="up-startup-open">${esc(t("Startup apps…", "تطبيقات بدء التشغيل…"))}</button>
        <button type="button" class="btn small" id="up-wu-open">${esc(wu ? t("Windows Update Shield: ", "درع تحديث Windows: ") + EL.loc(wu.classification) : t("Windows Update Shield", "درع تحديث Windows"))}</button>
        <button type="button" class="btn small" id="up-view-credits">${esc(t("Credits & Notices", "الحقوق والإسناد"))}</button></div>
      ${topgradeHtml()}
      ${upState.logs.length ? `<div class="up-console-wrap"><div class="up-ghead"><b>${esc(t("Log", "السجل"))}</b><button type="button" class="btn small" id="up-clear-log">${esc(t("Clear", "مسح"))}</button></div><pre class="up-console" id="up-console" dir="ltr">${esc(upState.logs.slice(-200).join("\n"))}</pre></div>` : ""}
    </details>`;
    return html + "</div></section>";
  }

  function topgradeHtml() {
    const { esc } = EL;
    if (!upState.topgrade || !upState.topgrade.detected) return "";
    return `<div class="up-adv"><button type="button" class="btn small" id="up-tg-toggle">topgrade ${upState.topgradeOpen ? "▾" : "▸"}</button>
      ${upState.topgradeOpen ? `<div class="up-adv-body"><div class="hint">${esc(upState.topgrade.configPath ? t(`Using config: ${upState.topgrade.configPath}`, `الملف المستخدم: ${upState.topgrade.configPath}`) : t("Uses default topgrade configuration.", "يستخدم إعدادات topgrade الافتراضية."))}</div>
        <div class="sc-bulk" style="margin:8px 0"><button type="button" class="btn small" id="up-tg-dry" ${upState.topgradeLoading ? "disabled" : ""}>${esc(upState.topgradeLoading ? t("Running dry-run…", "جارٍ المعاينة…") : t("Dry-run preview", "معاينة تجريبية"))}</button>
          <button type="button" class="btn small" id="up-tg-run">${esc(t("Run topgrade in terminal", "تشغيل topgrade في الطرفية"))}</button></div>
        ${upState.topgradeOutput ? `<pre class="up-console" dir="ltr">${esc(upState.topgradeOutput)}</pre>` : ""}</div>` : ""}</div>`;
  }

  function bind(mainEl) {
    const on = (sel, fn) => { const el = mainEl.querySelector(sel); if (el) el.onclick = fn; };
    const qInput = mainEl.querySelector("#up-q");
    if (qInput) qInput.oninput = (e) => {
      upState.q = e.target.value;
      const caret = e.target.selectionStart;
      EL.render();
      const next = mainEl.querySelector("#up-q");
      next.focus(); next.setSelectionRange(caret, caret);
    };
    const showHidden = mainEl.querySelector("#up-show-hidden");
    if (showHidden) showHidden.onchange = (e) => { upState.showHidden = e.target.checked; EL.render(); };
    const options = mainEl.querySelector(".up-options");
    if (options) options.ontoggle = () => { upState.optionsOpen = options.open; };
    on("#up-rescan", () => scan());
    on("#up-startup-open", () => EL.views.uninstall.openStartupManager());
    on("#up-wu-open", () => EL.views.wushield.openModal());
    on("#up-view-credits", () => EL.openSettings("credits"));
    on("#up-sum-ok", () => { upState.summary = null; EL.render(); });
    on("#up-apply", () => startApplyTargets(upState.items.filter((i) => wanted(i) && upState.selectedKeys.has(itemKey(i)))));
    on("#up-retry-all", () => startApplyTargets(upState.items.filter((i) => wanted(i) && upState.failedMap.has(itemKey(i).toLowerCase()))));
    const all = mainEl.querySelector("#up-all");
    if (all) {
      all.indeterminate = all.hasAttribute("data-some");
      all.onchange = () => { for (const it of visibleItems()) if (wanted(it)) upState.selectedKeys[all.checked ? "add" : "delete"](itemKey(it)); EL.render(); };
    }
    mainEl.querySelectorAll("[data-up-key]").forEach((chk) => {
      chk.onchange = () => {
        upState.selectedKeys[chk.checked ? "add" : "delete"](chk.dataset.upKey);
        const key = chk.dataset.upKey;
        EL.render();
        const again = [...document.querySelectorAll("[data-up-key]")].find((c) => c.dataset.upKey === key);
        if (again) again.focus();
      };
    });
    // Rows change while an update runs, so their buttons are handled here once.
    const wrap = mainEl.querySelector(".up-wrap");
    wrap.onclick = (e) => {
      const b = e.target.closest("[data-up-menu],[data-up-allow],[data-up-retry],[data-up-retry-admin],[data-up-retry-ui],[data-up-stop]");
      if (!b) return;
      const d = b.dataset, item = (k) => upState.items.find((x) => itemKey(x) === k);
      if (d.upMenu) openRowMenu(item(d.upMenu), b);
      else if (d.upAllow) allow(d.upAllow);
      else if (d.upRetry) startApplyTargets([item(d.upRetry)]);
      else if (d.upRetryAdmin) startApplyTargets([item(d.upRetryAdmin)], { runElevated: true });
      else if (d.upRetryUi) startApplyTargets([item(d.upRetryUi)], { interactive: true });
      else if (!upState.stopping) { upState.stopping = true; patch(""); if (!EL.PREVIEW) EL.mod("updater", "cancelApply", {}); }
    };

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

    mainEl.querySelectorAll("[data-up-src-toggle]").forEach((chk) => {
      chk.onchange = () => {
        EL.mod("updater", "setSource", { sourceId: chk.dataset.upSrcToggle, enabled: chk.checked });
        scan();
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

    const consoleEl = mainEl.querySelector("#up-console");
    if (consoleEl) consoleEl.scrollTop = consoleEl.scrollHeight;
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;
    const show = () => { if (EL.state.view === "updates" && !EL.state.q) EL.render(); };

    if (data.error) {
      upState.loading = false;
      upState.applying = false;
      EL.toast(data.error, true);
      return show();
    }

    if (data.event === "scanDone") {
      const first = !upState.scanned;
      const before = new Set(upState.items.map(itemKey));
      upState.loading = false;
      upState.scanned = true;
      upState.items = data.items || [];
      upState.sources = data.sources || [];
      upState.errors = data.errors || {};
      if (data.topgrade) upState.topgrade = data.topgrade;
      if (typeof data.preventAutoRestart === "boolean") upState.preventAutoRestart = data.preventAutoRestart;
      if (typeof data.preventAutoLaunch === "boolean") upState.preventAutoLaunch = data.preventAutoLaunch;
      if (Array.isArray(data.blocklist)) setBlocklist(data.blocklist);
      if (data.restartGuard) upState.restartGuard = data.restartGuard;
      // Ticked to begin with, except what deserves a second look.
      const careful = (i) => (i.flags || []).some((f) => f === "app-running" || f === "dev-runtime" || f === "major") || i.source === "windows-update";
      for (const it of upState.items) if ((first || !before.has(itemKey(it))) && wanted(it) && !careful(it)) upState.selectedKeys.add(itemKey(it));
      const there = new Set(upState.items.filter(wanted).map((i) => itemKey(i).toLowerCase()));
      for (const k of [...upState.failedMap.keys()]) if (!there.has(k)) upState.failedMap.delete(k);
      const n = pendingCount();
      if (data.background && n > 0 && EL.state.view !== "updates") {
        EL.toast(t(`Updates for ${fmtNum(n)} programs`, `تحديثات متوفرة: ${EL.arCount(n, "program")}`), false, { label: t("Review", "مراجعة"), fn: () => { EL.state.view = "updates"; EL.render(); } });
      }
      return EL.render();
    }

    if (data.event === "settingsUpdated" || data.event === "blocklistUpdated") {
      upState.items = data.items || upState.items;
      if (Array.isArray(data.blocklist)) setBlocklist(data.blocklist);
      for (const it of upState.items) if (!wanted(it)) { upState.failedMap.delete(itemKey(it).toLowerCase()); upState.selectedKeys.delete(itemKey(it)); }
      return EL.render();
    }

    if (data.event === "log") {
      if (data.line) upState.logs.push(data.line);
      if (upState.logs.length > 500) upState.logs = upState.logs.slice(-400);
      const con = document.querySelector("#up-console");
      if (con) { con.textContent = upState.logs.slice(-200).join("\n"); con.scrollTop = con.scrollHeight; }
      return;
    }

    if (data.event === "applyStart" && Array.isArray(data.items)) {
      upState.applying = true;
      upState.tracker = data.items.map((it) => ({ key: it.key, source: it.source, id: it.id, name: it.name || it.id, status: "queued", stage: "queued", percent: 0, detail: "" }));
      return show();
    }

    if (data.event === "itemStart" || data.event === "itemProgress" || data.event === "itemDone") {
      const key = data.key || `${data.source}:${data.id}`, row = rowOf(key);
      if (row && data.event !== "itemDone" && row.status !== "done" && row.status !== "failed") {
        row.status = "active";
        row.stage = data.stage || row.stage;
        row.percent = typeof data.percent === "number" ? data.percent : row.stage === "downloading" ? row.percent : null;
      } else if (row && data.event === "itemDone") {
        row.status = data.ok ? "done" : "failed";
        row.stage = data.ok ? (data.rebootRequired ? "reboot" : "done") : "failed";
        row.percent = 100;
      }
      if (data.event === "itemDone") {
        if (data.ok) upState.failedMap.delete(key.toLowerCase()); else upState.failedMap.set(key.toLowerCase(), { key, reason: data.reason || "unknown", message: data.line || "" });
        if (data.line) upState.logs.push(`${data.ok ? "OK" : "FAILED"} [${data.source}] ${data.id}: ${data.line}`);
      }
      return patch(key);
    }

    if (data.event === "applyDone") {
      const names = (st) => upState.tracker.filter((r) => r.status === st).map((r) => r.name);
      upState.applying = false;
      upState.stopping = false;
      upState.lastResult = data;
      upState.summary = upState.tracker.length ? { done: names("done"), failed: names("failed"), waiting: upState.tracker.filter((r) => r.status === "queued" || r.status === "active").map((r) => r.name), closed: data.autoClosed || [], stopped: !!data.cancelled } : null;
      if (Array.isArray(data.remainingItems)) upState.items = data.remainingItems;
      upState.tracker = [];
      upState.selectedKeys.clear();
      if (data.restartPrompt) {
        upState.restartPrompt = data.restartPrompt;
        if (data.restartPrompt.guard) upState.restartGuard = data.restartPrompt.guard;
      }
      if (EL.state.view !== "updates") EL.toast(data.failCount ? t(`${fmtNum(data.okCount)} programs updated, ${fmtNum(data.failCount)} not`, `تم تحديث ${fmtNum(data.okCount)}، ولم يُحدَّث ${fmtNum(data.failCount)}`) : t(`${fmtNum(data.okCount || 0)} programs updated`, `تم تحديث ${EL.arCount(data.okCount || 0, "program", true)}`), !!data.failCount);
      EL.render();
      if (data.restartPrompt && data.restartPrompt.shouldAsk && data.restartPrompt.recommended) openRestartModal(data.restartPrompt, data);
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
      if (!data.ok) EL.toast(t("This program does not say where its release notes are.", "لا يذكر هذا البرنامج مكان ملاحظات إصداره."));
      return;
    }

    if (data.event === "topgradeDryRun") {
      upState.topgradeLoading = false;
      upState.topgradeOutput = data.output || t("(no output)", "(لا يوجد مخرجات)");
      EL.render();
      return;
    }

    if (data.event === "topgradeRun" && data.message) EL.toast(data.message, !data.ok);
  }

  function setBlocklist(list) {
    upState.blocklist = list;
    const u = EL.state.cfg && EL.state.cfg.settings.updater;
    if (u) u.blocklist = list;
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
