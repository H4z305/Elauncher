// Looking after entries: where a program really is, what to do when it is gone, what the upgrade changed, and our own updates.
(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });
  const S = () => EL.state;
  const tr = (en, ar) => EL.tr(en, ar);
  const te = (en, ar) => EL.esc(EL.tr(en, ar));

  function copy(text) {
    navigator.clipboard.writeText(text).then(() => EL.toast(tr("Path copied", "تم نسخ المسار")), () => EL.toast(tr("Couldn't copy", "تعذّر النسخ"), true));
  }

  // ───────────────────────── file location ─────────────────────────
  // Filled by the host when somebody asks, see fileInfo().
  const locationHtml = (id) => `<div class="fileloc" data-file-of="${EL.esc(id)}">${locationBody(id)}</div>`;

  function locationBody(id) {
    const { esc } = EL, a = EL.byId(id), file = S().files[id];
    if (!a) return "";
    if (file === undefined) return `<span class="muted">${te("Looking for the program file…", "جارٍ البحث عن ملف البرنامج…")}</span>`;
    if (S().offline.has(id)) return `<span class="muted">${te("It is on a drive that is not connected.", "على قرص غير موصول.")}</span>`;
    if (!file) return `<span class="muted">${te("The program file could not be found.", "تعذّر العثور على ملف البرنامج.")}</span>`;
    return `<code dir="ltr">${esc(file)}</code>
      <div class="fileloc-acts"><button type="button" class="btn small" data-loc-open="${esc(file)}">${te("Open file location", "فتح موقع الملف")}</button>
      <button type="button" class="btn small" data-loc-copy="${esc(file)}">${te("Copy path", "نسخ المسار")}</button></div>`;
  }

  function askLocation(id) {
    if (S().files[id] === undefined) {
      if (EL.PREVIEW) fileInfo({ id, file: "C:\\Program Files\\Example\\example.exe" }); else EL.send("fileInfo", { id });
    }
  }

  function fileInfo(d) {
    S().files[d.id] = d.file || "";
    if (d.offline) S().offline.add(d.id);
    document.querySelectorAll("[data-file-of]").forEach((el) => { if (el.dataset.fileOf === d.id) el.innerHTML = locationBody(d.id); });
  }

  function openDetails(id) {
    const { esc, loc } = EL, a = EL.byId(id);
    if (!a) return;
    const u = S().cfg.usage[id], url = S().icons[id];
    const when = u && u.last ? new Date(u.last).toLocaleDateString(tr("en-GB", "ar-EG-u-nu-latn"), { year: "numeric", month: "long", day: "numeric" }) : tr("Not yet", "ليس بعد");
    const row = (label, value) => `<div class="det"><span>${esc(label)}</span><div>${value}</div></div>`;
    EL.openModal(`<div class="modal" id="details" style="width:min(620px,100%)">
      <header><h2>${esc(EL.appName(a))}</h2><button class="x" data-close aria-label="${te("Close", "إغلاق")}">×</button></header>
      <div class="content">
        ${url || a.note ? `<div class="det-head">${url ? `<img src="${esc(url)}" alt="" width="48" height="48">` : ""}<span class="muted">${esc(loc(a.note))}</span></div>` : ""}
        ${row(tr("Category", "الفئة"), esc(loc(a.cat)))}
        ${a.kind === "url" && !/^(steam|com\.epicgames)/i.test(a.path) ? "" : row(tr("Program file", "ملف البرنامج"), locationHtml(id))}
        ${row(tr("Started with", "طريقة التشغيل"), `<code dir="ltr">${esc(a.path + (a.args ? " " + a.args : ""))}</code>`)}
        ${row(tr("Last opened", "آخر فتح"), esc(when))}
      </div>
      <footer><button class="btn" id="det-edit">${te("Edit…", "تعديل…")}</button><span class="spacer"></span><button class="btn" data-close>${te("Close", "إغلاق")}</button><button class="btn primary" id="det-open" autofocus>${te("Open", "فتح")}</button></footer>
    </div>`, (ov) => {
      ov.querySelector("#det-edit").onclick = () => { EL.closeModal(); EL.openEditor(a); };
      ov.querySelector("#det-open").onclick = () => { EL.closeModal(); EL.launch(id); };
    });
    askLocation(id);
  }

  // ───────────────────────── missing ─────────────────────────
  const looking = new Set();

  function missingHtml() {
    const { esc, isMissing, isOffline } = EL;
    const apps = S().cfg.apps.filter((a) => !a.archived), gone = apps.filter(isMissing), away = apps.filter(isOffline);
    if (!gone.length && !away.length) return `<div class="empty"><h3>${te("Everything is where it should be", "كل شيء في مكانه")}</h3><p>${te("No app is missing.", "لا يوجد تطبيق مفقود.")}</p></div>`;
    const name = (a) => `<div class="care-name"><b>${esc(EL.appName(a))}</b><code dir="ltr">${esc(a.path)}</code></div>`;
    let h = "";
    if (gone.length) {
      h += `<section class="section page"><div class="sechead"><b>${te("Missing", "مفقود")}</b><span>${gone.length}</span></div>
        <div class="sc-actions-bar"><span class="muted">${te("These programs are no longer where they were. They may have moved, or were uninstalled.", "لم تعد هذه البرامج في مكانها. ربما نُقلت أو أُزيلت.")}</span>
          <button type="button" class="btn small" data-care="remove-all">${te("Remove all missing", "إزالة كل المفقود")}</button></div>
        <div class="care-list">${gone.map((a) => `<div class="care-row" data-id="${esc(a.id)}">${name(a)}
          <div class="care-acts"><button type="button" class="btn small primary" data-care="find" ${looking.has(a.id) ? "disabled" : ""}>${looking.has(a.id) ? te("Looking…", "جارٍ البحث…") : te("Find it again", "البحث عنه")}</button>
            <button type="button" class="btn small" data-care="file">${a.kind === "folder" ? te("Choose folder…", "اختيار مجلد…") : te("Choose file…", "اختيار ملف…")}</button>
            <button type="button" class="btn small" data-care="remove">${te("Remove", "إزالة")}</button></div></div>`).join("")}</div></section>`;
    }
    if (away.length) {
      h += `<section class="section page"><div class="sechead"><b>${te("Drive not connected", "القرص غير موصول")}</b><span>${away.length}</span></div>
        <div class="hint">${te("These will work again when you connect the drive or network place they are on.", "ستعمل من جديد عند توصيل القرص أو موقع الشبكة الذي توجد عليه.")}</div>
        <div class="care-list">${away.map((a) => `<div class="care-row" data-id="${esc(a.id)}">${name(a)}<div class="care-acts"><button type="button" class="btn small" data-care="remove">${te("Remove", "إزالة")}</button></div></div>`).join("")}</div></section>`;
    }
    return h;
  }

  function care(what, id) {
    const a = EL.byId(id);
    if (what === "remove-all") return EL.selection.remove(S().cfg.apps.filter((x) => !x.archived && EL.isMissing(x)));
    if (!a) return;
    if (what === "remove") return EL.selection.remove([a]);
    if (what === "file") { S().pickTarget = "relink:" + id; return EL.send(a.kind === "folder" ? "pickFolder" : "pickFile"); }
    looking.add(id);
    EL.render();
    if (EL.PREVIEW) return setTimeout(() => foundAgain({ id, matches: [] }), 300);
    EL.mod("scanner", "findAgain", { id });
  }

  function relink(id, to) {
    const a = EL.byId(id);
    if (!a) return;
    Object.assign(a, { path: to.exe || to.path, args: to.args || "" });
    if (to.kind && a.kind !== "folder") a.kind = /:\/\//.test(a.path) ? "url" : "app";
    S().exists[id] = true;
    delete S().files[id];
    EL.commit(); EL.render();
    EL.toast(tr(`Found ${a.name} again`, `عُثر على ${a.name} من جديد`));
  }

  function foundAgain(d) {
    looking.delete(d.id);
    EL.render();
    const a = EL.byId(d.id), list = d.matches || [], { esc } = EL;
    if (!a) return;
    if (!list.length) return EL.toast(tr(`${a.name} was not found on this PC. If you know where it is, choose the file.`, `لم يُعثر على ${a.name} في هذا الجهاز. إن كنت تعرف مكانه فاختر الملف.`), true);
    EL.openModal(`<div class="modal" style="width:min(640px,100%)">
      <header><h2>${te(`Is this ${a.name}?`, `هل هذا هو ${a.name}؟`)}</h2><button class="x" data-close aria-label="${te("Close", "إغلاق")}">×</button></header>
      <div class="content"><div class="care-list">${list.map((m, i) => `<div class="care-row"><div class="care-name"><b>${esc(m.name)}</b><code dir="ltr">${esc(m.file || m.exe)}</code></div>
        <div class="care-acts"><button type="button" class="btn small ${i ? "" : "primary"}" data-hit="${i}" ${i ? "" : "autofocus"}>${te("Use this", "استخدام هذا")}</button></div></div>`).join("")}</div></div>
      <footer><button class="btn" data-close>${te("None of these", "ليس أياً منها")}</button></footer></div>`, (ov) => {
      ov.querySelectorAll("[data-hit]").forEach((b) => { b.onclick = () => { EL.closeModal(); relink(d.id, list[+b.dataset.hit]); }; });
    });
  }

  // ───────────────────────── after the upgrade ─────────────────────────
  function noticeHtml() {
    const n = S().cfg.notice;
    if (!n || S().view !== "home" || S().q) return "";
    const removed = (n.removed || []).length, lines = [];
    if (removed) lines.push(`<li>${te(`Removed ${removed} programs that Elauncher once listed by itself and that are not on this PC.`, `أُزيل ${EL.arCount(removed, "program", true)} كان Elauncher يضيفها من نفسه وليست على هذا الجهاز.`)} <button type="button" class="btn small" data-act="noticeUndo">${te("Undo", "تراجع")}</button></li>`);
    if (n.resized) lines.push(`<li>${te("Everything is a little larger now (125%). Change it under Settings, Appearance.", "أصبح كل شيء أكبر قليلاً (125%). يمكنك تغييره من الإعدادات، المظهر.")}</li>`);
    if (n.resorted) lines.push(`<li>${te("Programs are sorted into clearer categories. What you sorted yourself stayed where it was.", "صُنّفت البرامج في فئات أوضح، وبقي ما صنّفته بنفسك في مكانه.")}</li>`);
    return lines.length ? `<div class="notice" role="note"><ul>${lines.join("")}</ul><button type="button" class="btn small" data-act="noticeOk">${te("OK", "حسناً")}</button></div>` : "";
  }

  // ───────────────────────── our own update ─────────────────────────
  function updateLine(u) {
    if (!u || u.state === "unknown") return tr("Not checked yet.", "لم يُفحص بعد.");
    if (u.failed && u.failed === u.latest && u.state !== "installing") return tr(`Version ${u.failed} could not be installed. ${u.current} still works as before.`, `تعذّر تثبيت الإصدار ${u.failed}. ما زال الإصدار ${u.current} يعمل كما كان.`);
    return {
      current: tr(`You have the latest version. Checked ${u.checkedAt}.`, `لديك أحدث إصدار. آخر فحص ${u.checkedAt}.`),
      available: tr(`Version ${u.latest} is available.`, `يتوفر الإصدار ${u.latest}.`),
      downloading: tr(`Downloading version ${u.latest}: ${Math.max(0, u.percent)}%`, `جارٍ تنزيل الإصدار ${u.latest}: ${Math.max(0, u.percent)}%`),
      ready: tr(`Version ${u.latest} is ready. It installs when you quit Elauncher, or right now.`, `الإصدار ${u.latest} جاهز. يُثبَّت عند إنهاء Elauncher، أو الآن.`),
      installing: tr("Installing. Elauncher opens again in a moment.", "جارٍ التثبيت. سيُفتح Elauncher من جديد بعد لحظات."),
      error: tr("That did not work: ", "لم ينجح ذلك: ") + EL.loc(u.error),
    }[u.state] || "";
  }

  function updateButtons(u) {
    if (!u || !u.available || u.state === "installing" || u.state === "downloading") return "";
    return u.state === "ready"
      ? `<button type="button" class="btn primary" data-upd="install">${te("Restart to update", "إعادة التشغيل للتحديث")}</button>`
      : `<button type="button" class="btn primary" data-upd="download">${u.state === "error" ? te("Try again", "المحاولة من جديد") : te("Download", "تنزيل")}</button>`;
  }

  function updateBody(u) {
    const news = String((u && u.notes) || "").replace(/^v?\d+(\.\d+)+:\s*/, "").split(/\r?\n+/).map((l) => l.replace(/^[#*\-\s]+/, "").trim()).filter(Boolean).slice(0, 14);
    return `<p role="status" aria-live="polite">${EL.esc(updateLine(u))}</p>
      ${u && u.state === "downloading" ? `<div class="up-pbar"><div class="up-pfill" style="width:${Math.max(0, u.percent)}%"></div></div>` : ""}
      ${u && u.available && news.length ? `<h3>${te("What’s new", "ما الجديد")}</h3><ul class="news" dir="auto">${news.map((l) => `<li>${EL.esc(l)}</li>`).join("")}</ul>` : ""}`;
  }

  function openUpdate() {
    const u = S().update;
    EL.openModal(`<div class="modal" id="self-update" style="width:min(520px,100%)">
      <header><h2>${EL.esc(u && u.available ? `Elauncher ${u.latest}` : tr("Elauncher updates", "تحديثات Elauncher"))}</h2><button class="x" data-close aria-label="${te("Close", "إغلاق")}">×</button></header>
      <div class="content" data-upd-body>${updateBody(u)}</div>
      <footer><button type="button" class="btn" data-upd="notes">${te("All release notes", "كل ملاحظات الإصدارات")}</button><span class="spacer"></span><button type="button" class="btn" data-close>${te("Later", "لاحقاً")}</button><span data-upd-btns>${updateButtons(u)}</span></footer>
    </div>`);
  }

  function updateChanged(u) {
    document.querySelectorAll("[data-upd-body]").forEach((el) => { el.innerHTML = updateBody(u); });
    document.querySelectorAll("[data-upd-btns]").forEach((el) => { el.innerHTML = updateButtons(u); });
  }

  // One listener for the buttons above, wherever they are shown.
  document.addEventListener("click", (e) => {
    const t = e.target.closest("[data-loc-open],[data-loc-copy],[data-care],[data-upd]");
    if (!t) return;
    if (t.dataset.locOpen) return EL.send("openFile", { path: t.dataset.locOpen, reveal: true });
    if (t.dataset.locCopy) return copy(t.dataset.locCopy);
    if (t.dataset.care) { const row = t.closest("[data-id]"); return care(t.dataset.care, row && row.dataset.id); }
    if (t.dataset.upd === "notes") return EL.openRepoUrl(EL.GITHUB_RELEASES_URL);
    if (t.dataset.upd === "download") return EL.send("downloadUpdate");
    EL.flush();
    EL.send("installUpdate");
  });

  EL.care = { copy, locationHtml, askLocation, fileInfo, openDetails, missingHtml, foundAgain, relink, noticeHtml, openUpdate, updateChanged, updateLine, updateButtons, updateBody };
})();
