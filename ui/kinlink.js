(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const klState = {
    snapshot: null,
    circleResults: null,
    circleQuery: "",
    pollTimer: null,
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function isModuleEnabled() {
    const mods = (EL.state && EL.state.modules) || [];
    const kl = mods.find((m) => m.id === "kinlink");
    return !!(kl && kl.enabled && kl.state !== "off");
  }

  function poll(on) {
    clearInterval(klState.pollTimer);
    klState.pollTimer = null;

    if (!on || EL.PREVIEW) {
      if (EL.PREVIEW && on && isModuleEnabled() && !klState.snapshot) {
        klState.snapshot = {
          available: true,
          active: true,
          availability: "online",
          connections: 2,
          heldCount: 1,
          port: 47221,
          relay: true,
          supportsV2: false,
          friendsOnline: [],
          pendingApprovals: [],
        };
      }
      return;
    }

    if (!isModuleEnabled()) return;
    EL.mod("kinlink", "status", {});
    klState.pollTimer = setInterval(() => {
      if (EL.state.view === "home" && !EL.state.q && isModuleEnabled()) {
        EL.mod("kinlink", "status", {});
      } else {
        poll(false);
      }
    }, 15000);
  }

  function renderTile() {
    const { esc } = EL;
    if (!isModuleEnabled()) return "";
    const s = klState.snapshot;
    if (!s || !s.available) return "";

    const tone = s.active ? "up" : "off";
    const heldLabel = fmtNum(s.heldCount || 0);
    const connLabel = fmtNum(s.connections || 0);

    let v2Html = "";
    if (s.supportsV2) {
      const friends = s.friendsOnline || [];
      const pending = s.pendingApprovals || [];
      v2Html = `<div class="kl-v2">
        ${friends.length ? `<div class="kl-row"><span class="muted">${esc(t("Friends online", "أصدقاء متصلون"))}:</span> ${friends.map((f) => `<span class="chip ok">${esc(f.alias || "")}</span>`).join(" ")}</div>` : ""}
        ${pending.length ? `<div class="kl-row"><span class="muted">${esc(t("Pending", "معلّق"))}:</span> ${pending.slice(0, 3).map((p) => `<span class="chip warn">${esc(p.kind || "request")} · ${esc(p.peer || "")}</span>`).join(" ")}
          <button type="button" class="btn small" data-kl-open="approvals">${esc(t("Open approvals", "فتح الموافقات"))}</button></div>` : ""}
        <div class="kl-search-row">
          <input class="in" id="kl-circle-q" placeholder="${esc(t("Search circle…", "بحث في الدائرة…"))}" value="${esc(klState.circleQuery)}">
        </div>
        ${Array.isArray(klState.circleResults) && klState.circleResults.length ? `<div class="wiz-chips">${klState.circleResults.map((r) => `<span class="chip">${esc(r.alias || r)}</span>`).join("")}</div>` : ""}
      </div>`;
    }

    return `<section class="kl-tile">
      <div class="kl-head">
        <span class="fdot ${tone}"></span>
        <b>Kinlink</b>
        <span class="chip ${s.active ? "ok" : "dim"}">${esc(s.availability || (s.active ? "online" : "offline"))}</span>
        <span class="kl-stat">${esc(t(`${connLabel} connection(s)`, `${connLabel} اتصال`))}</span>
        <span class="kl-stat">${esc(t(`${heldLabel} held`, `${heldLabel} معلّق`))}</span>
        <div class="kl-acts">
          <button type="button" class="btn small" id="kl-open">${esc(t("Open Kinlink", "فتح Kinlink"))}</button>
        </div>
      </div>
      ${v2Html}
    </section>`;
  }

  function bindTile(root) {
    const openBtn = root.querySelector("#kl-open");
    if (openBtn) openBtn.onclick = () => {
      if (EL.PREVIEW) return EL.toast("Preview — would open Kinlink");
      EL.mod("kinlink", "open", {});
    };

    root.querySelectorAll("[data-kl-open]").forEach((b) => {
      b.onclick = () => {
        if (EL.PREVIEW) return EL.toast("Preview — would open Kinlink " + b.dataset.klOpen);
        EL.mod("kinlink", "open", { screen: b.dataset.klOpen });
      };
    });

    const cq = root.querySelector("#kl-circle-q");
    if (cq) cq.onkeydown = (e) => {
      if (e.key === "Enter") {
        klState.circleQuery = cq.value.trim();
        if (klState.circleQuery && !EL.PREVIEW) EL.mod("kinlink", "circleSearch", { q: klState.circleQuery });
      }
    };
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "status") {
      klState.snapshot = data.snapshot || null;
      if (EL.state.view === "home" && !EL.state.q) EL.render();
      return;
    }

    if (data.event === "circleSearch") {
      klState.circleResults = data.items || [];
      if (EL.state.view === "home" && !EL.state.q) EL.render();
      return;
    }

    if (data.event === "opened" && data.ok === false && data.error) {
      EL.toast(data.error, true);
    }
  }

  EL.views.kinlink = { renderTile, bindTile, poll, onMessage };
})();
