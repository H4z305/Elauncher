(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });
  let pollTimer = null;

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }
  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }
  const ACTIONS = { start: "تشغيل", stop: "إيقاف", restart: "إعادة تشغيل", open: "فتح", logs: "السجلات" };
  function actName(a) { return t(a[0].toUpperCase() + a.slice(1), ACTIONS[a] || a); }

  function render() {
    const { state, esc } = EL;
    const f = state.services;
    if (!f) return `<div class="empty"><h3>${esc(t("Checking services…", "جارٍ فحص الخدمات…"))}</h3></div>`;
    const items = f.items || [];
    const board = f.board;
    const packs = f.packs || [];
    const dot = (s) => `<span class="fdot ${esc(s)}"></span>`;

    let html = `<section class="section" style="--cat-rgb:232,162,58">
      <div class="sechead"><b>${esc(t("Services", "الخدمات"))}</b><span>${esc(t("updated", "تحديث"))} ${esc(f.at || "")}</span>
        <button type="button" class="btn small" data-svc="import">${esc(t("Import pack…", "استيراد حزمة…"))}</button>
        <button type="button" class="btn small" data-svc="refresh">${esc(t("Refresh", "تحديث"))}</button></div>`;

    if (!items.length) {
      html += `<div class="empty"><h3>${esc(t("No service packs active", "لا توجد حزم خدمات نشطة"))}</h3><p>${esc(t("Import a .pack.json file to monitor services and run controls here.", "استورد ملف .pack.json لمراقبة الخدمات والتحكم بها هنا."))}</p>
        <button type="button" class="btn primary" data-svc="import">${esc(t("Import pack…", "استيراد حزمة…"))}</button></div>`;
    } else {
      html += `<div class="grid fleet">${items.map((i) => `<div class="card fleetcard ${esc(i.state)}" data-sid="${esc(i.id)}">
          <div class="ico">${dot(i.state)}</div>
          <div class="meta"><div class="nm">${esc(i.name)}</div><div class="nt">${esc(EL.loc(i.detail))}</div></div>
          <div class="badge fa">${(i.actions || []).map((a) =>
            `<button type="button" class="btn small" data-svc="${esc(a)}" data-pid="${esc(i.packId || "")}" data-sid="${esc(i.id)}">${esc(actName(a))}</button>`
          ).join("")}</div>
        </div>`).join("")}</div>`;
    }
    html += `</section>`;

    if (board && board.lines && board.lines.length) {
      html += `<section class="section"><div class="sechead"><b>${esc(board.title || t("Board", "اللوحة"))}</b><span>${esc(board.sourceName || "")}</span></div>
        <ul class="hotlist">${board.lines.map((ln) => `<li>${esc(ln)}</li>`).join("")}</ul></section>`;
    }

    if (packs.length) {
      html += `<section class="section"><div class="sechead"><b>${esc(t("Installed packs", "الحزم المثبتة"))}</b><span>${fmtNum(packs.length)}</span></div>
        <div class="grid fleet">${packs.map((p) => `<div class="card fleetcard ${p.state === "ok" ? "up" : p.state === "disabled" ? "off" : "warn"}">
          <div class="ico">${dot(p.state === "ok" ? "up" : p.state === "disabled" ? "off" : "warn")}</div>
          <div class="meta"><div class="nm">${esc(p.name || p.id)} ${p.version ? `<small class="muted">v${esc(p.version)}</small>` : ""}</div>
            <div class="nt">${esc(p.error || (p.state === "ok" ? `${fmtNum(p.serviceCount)} ${t("services", "خدمات")}` : EL.loc(p.state)))}</div></div>
          <div class="badge fa">
            ${p.state === "hash-mismatch" ? `<button type="button" class="btn small" data-pack-act="reapprove" data-pack-path="${esc(p.path)}">${esc(t("Re-approve", "إعادة اعتماد"))}</button>` : ""}
            <button type="button" class="btn small" data-pack-act="toggle" data-pack-id="${esc(p.id)}" data-pack-on="${p.enabled ? "0" : "1"}">${esc(p.enabled ? t("Disable", "تعطيل") : t("Enable", "تفعيل"))}</button>
            <button type="button" class="btn small danger" data-pack-act="remove" data-pack-id="${esc(p.id)}">${esc(t("Remove", "إزالة"))}</button>
          </div>
        </div>`).join("")}</div></section>`;
    }
    return html;
  }

  function renderChip() {
    const { state, $ } = EL;
    const f = $("#servicesChip");
    if (!f) return;
    const items = (state.services && state.services.items) || [];
    if (!items.length) { f.textContent = ""; f.hidden = true; return; }
    const watch = items.filter((i) => i.state !== "off");
    const up = watch.filter((i) => i.state === "up").length;
    const bad = watch.some((i) => i.state === "down");
    const warn = watch.some((i) => i.state === "warn");
    f.hidden = false;
    f.textContent = `${state.brandName || t("Services", "الخدمات")} ${up}/${watch.length}`;
    f.className = "chip2 " + (bad ? "bad" : warn ? "warn" : "ok");
    f.title = t("Services — click for details", "الخدمات — انقر للتفاصيل");
  }

  function poll(on) {
    clearInterval(pollTimer);
    pollTimer = null;
    if (!on || EL.PREVIEW || !EL.state.hasPacks) return;
    EL.mod("services", "status", {});
    pollTimer = setInterval(() => EL.mod("services", "status", {}), 30000);
  }

  function openConsent(info) {
    const { esc, openModal, closeModal } = EL;
    const vars = Object.entries(info.vars || {});
    const cmds = info.commands || [];
    const targets = info.pathsAndTargets || [];
    const cuts = info.shortcuts || [];
    openModal(`<div class="modal" style="width:min(620px,100%);max-height:calc(100vh - 40px)">
      <header><h2>${esc(t(`Import service pack: ${info.name}`, `استيراد حزمة خدمات: ${info.name}`))}</h2><button class="x" data-close>×</button></header>
      <div class="content">
        <p class="hint" style="margin-top:0">${esc(t("Approving this pack binds consent to its SHA-256 checksum. If the file changes on disk, it is disabled until re-approved.", "ترتبط موافقتك ببصمة SHA-256 لهذه الحزمة. إذا تغيّر الملف على القرص فستُعطّل حتى تعتمدها من جديد."))}</p>
        <div class="set"><div class="lbl"><b>${esc(t("Pack ID & version", "معرّف الحزمة وإصدارها"))}</b><small>${esc(info.id)} · v${esc(info.version || "1.0.0")}${info.brandName ? ` · ${esc(t("Brand", "الاسم التجاري"))}: ${esc(info.brandName)}` : ""}</small></div></div>
        <div class="set"><div class="lbl"><b>SHA-256</b><small><code>${esc(info.sha256)}</code></small></div></div>
        ${vars.length ? `<div class="setgroup">${esc(t("Variables", "المتغيرات"))}</div>` + vars.map(([k, v]) =>
          `<label class="f"><span>${esc(k.toUpperCase())}</span><input class="in pack-var" data-var="${esc(k)}" value="${esc(v)}"></label>`
        ).join("") : ""}
        ${targets.length ? `<div class="setgroup">${esc(t("Read-only probes", "فحوص للقراءة فقط"))} (${targets.length})</div><div class="checks tall" style="display:block;font:0.75rem var(--mono)">${targets.map((x) => `<div>${esc(x)}</div>`).join("")}</div>` : ""}
        ${cuts.length ? `<div class="setgroup">${esc(t("Shortcuts it adds to your launcher", "اختصارات تضيفها إلى المشغّل"))} (${fmtNum(cuts.length)})</div><div class="checks tall" id="pk-cuts" style="display:block;font:0.75rem var(--mono)">${cuts.map((c) => `<div><bdi>${esc(c)}</bdi></div>`).join("")}</div>` : ""}
        ${cmds.length ? `<div class="setgroup">${esc(t("Commands & actions", "الأوامر والإجراءات"))} (${cmds.length})</div><div class="checks tall" style="display:block;font:0.75rem var(--mono)">${cmds.map((c) => `<div>${esc(c)}</div>`).join("")}</div>` : ""}
      </div>
      <footer>
        <button class="btn" data-close>${esc(t("Cancel", "إلغاء"))}</button>
        <button class="btn primary" id="pk-approve">${esc(t("Approve & enable", "اعتماد وتفعيل"))}</button>
      </footer>
    </div>`, (ov) => {
      ov.querySelector("#pk-approve").onclick = () => {
        const outVars = {};
        ov.querySelectorAll(".pack-var").forEach((inp) => { outVars[inp.dataset.var] = inp.value; });
        closeModal();
        EL.mod("services", "approvePack", { path: info.path, sha256: info.sha256, vars: outVars, mergeSeed: true });
      };
    });
  }

  function handleClick(target) {
    const svcBtn = target.closest("[data-svc]");
    if (svcBtn) {
      const act = svcBtn.dataset.svc;
      if (act === "refresh") { if (!EL.PREVIEW) EL.mod("services", "status", {}); return true; }
      if (act === "import") { EL.send("pickPackFile"); return true; }
      const id = svcBtn.dataset.sid, packId = svcBtn.dataset.pid || "";
      const run = () => {
        if (EL.PREVIEW) EL.toast(`Preview — would ${act} ${id}`);
        else EL.mod("services", "act", { packId, id, action: act });
      };
      if (act === "stop" || act === "restart") {
        EL.confirmModal(t(`${actName(act)} ${id}?`, `${actName(act)} ${id}؟`), t("This service will be briefly unavailable.", "لن تكون هذه الخدمة متاحة لفترة وجيزة."), actName(act), run);
      } else run();
      return true;
    }

    const packBtn = target.closest("[data-pack-act]");
    if (packBtn) {
      const act = packBtn.dataset.packAct;
      if (act === "reapprove") EL.mod("services", "inspectPack", { path: packBtn.dataset.packPath });
      else if (act === "toggle") EL.mod("services", "togglePack", { id: packBtn.dataset.packId, enabled: packBtn.dataset.packOn === "1" });
      else if (act === "remove") {
        EL.confirmModal(t("Remove pack?", "إزالة الحزمة؟"), t("Removes this pack from your launcher config. The pack file itself is not deleted.", "يزيل هذه الحزمة من إعدادات المشغّل دون حذف ملفها."), t("Remove", "إزالة"), () => {
          EL.mod("services", "removePack", { id: packBtn.dataset.packId });
        });
      }
      return true;
    }
    return false;
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.error) { EL.toast(data.error, true); return; }
    if (data.needsConsent) {
      const steps = (data.steps || []).map((s) => "• " + s).join("\n");
      EL.confirmModal(t(`Run ${data.action} on ${data.name}?`, `تنفيذ «${actName(data.action)}» على ${data.name}؟`), t(`First-time approval for:\n${steps}`, `موافقة لأول مرة على:\n${steps}`), t("Approve & run", "اعتماد وتنفيذ"), () => {
        EL.mod("services", "act", { packId: data.packId, id: data.id, action: data.action, approved: true });
      });
      return;
    }
    if (data.event === "packInspected" && data.info) { openConsent(data.info); return; }
    if (data.event === "packApproved") {
      EL.toast(data.message || t("Pack enabled", "تم تفعيل الحزمة"), data.ok === false);
      if (data.status) EL.state.services = data.status;
      EL.render();
      return;
    }
    if (data.event === "packToggled" || data.event === "packRemoved") {
      if (data.status) EL.state.services = data.status;
      EL.render();
      return;
    }
    if (data.status && data.ok !== undefined) {
      if (data.message) EL.toast(data.message, !data.ok);
      EL.state.services = data.status;
      renderChip();
      if (EL.state.view === "services" && !EL.state.q) EL.render();
      return;
    }
    if (data.items || data.packs) {
      EL.state.services = data;
      renderChip();
      if (EL.state.view === "services" && !EL.state.q) {
        EL.state.animate = false;
        EL.render();
      }
    }
  }

  EL.views.services = { render, renderChip, poll, openConsent, handleClick, onMessage };
})();
