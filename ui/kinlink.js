(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  // Next check after an answer. Closed or missing Kinlink is asked less and less often.
  const EVERY_MS = 15000;
  const RETRY_MS = 3000;
  const BACKOFF_MS = [30000, 60000, 120000];
  const FRESH_MS = 5000;
  // Longer than the host's own limits (3 commands of 3 s), so only a lost answer reaches it.
  const LOST_MS = 20000;

  const KINDS = {
    approval: { en: "Approval", ar: "موافقة" },
    message: { en: "Message", ar: "رسالة" },
    pairing: { en: "Pairing", ar: "إقران" },
    project: { en: "Project", ar: "مشروع" },
    feedback: { en: "Feedback", ar: "ملاحظات" },
    other: { en: "Something new", ar: "عنصر جديد" },
  };

  const kl = {
    snapshot: null,
    installed: null,
    installedAskedAt: 0,
    on: false,
    timer: null,
    askedAt: 0,      // set while an answer is due
    answeredAt: 0,
    quiet: 0,        // consecutive answers without a running Kinlink
    failedOnce: false,
  };

  function isAr() {
    return !!(EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar");
  }
  function t(en, ar) { return isAr() ? ar : en; }
  function num(n) { return String(Number(n) || 0); }

  function isModuleEnabled() {
    const m = ((EL.state && EL.state.modules) || []).find((x) => x.id === "kinlink");
    return !!(m && m.enabled && m.state !== "off");
  }
  function onHome() { return EL.state.view === "home" && !EL.state.q; }

  // ───────────────────────── polling ─────────────────────────

  function schedule(ms) {
    clearTimeout(kl.timer);
    kl.timer = kl.on ? setTimeout(tick, ms) : null;
  }

  function tick() {
    if (!kl.on) return;
    if (!onHome() || !isModuleEnabled()) return schedule(EVERY_MS);
    if (kl.askedAt && Date.now() - kl.askedAt < LOST_MS) return schedule(LOST_MS);
    kl.askedAt = Date.now();
    EL.mod("kinlink", "status", {});
    schedule(LOST_MS);
  }

  function poll(on) {
    kl.on = !!on && !EL.PREVIEW;
    clearTimeout(kl.timer);
    if (EL.PREVIEW) {
      if (on && !kl.snapshot) kl.snapshot = SAMPLE;
      return;
    }
    if (!kl.on) return;
    const age = Date.now() - kl.answeredAt;
    if (age < FRESH_MS) schedule(FRESH_MS - age);
    else tick();
  }

  function nextDelay(state) {
    if (state === "basic" || state === "full") { kl.quiet = 0; return EVERY_MS; }
    return BACKOFF_MS[Math.min(kl.quiet++, BACKOFF_MS.length - 1)];
  }

  // ───────────────────────── tile ─────────────────────────

  function openButton(label, screen, cls) {
    return `<button type="button" class="btn small ${cls || ""}" data-kl-open="${EL.esc(screen)}">${EL.esc(label)}</button>`;
  }

  function stat(value, label, screen, opts) {
    const { esc } = EL;
    const cls = `kl-stat ${opts && opts.hot ? "hot" : ""}`;
    const body = `<b>${esc(value)}</b><span>${esc(label)}</span>`;
    return screen
      ? `<button type="button" class="${cls}" data-kl-open="${esc(screen)}">${body}</button>`
      : `<div class="${cls}">${body}</div>`;
  }

  function presence(s) {
    const label = {
      available: t("Available", "متاح"),
      busy: t("Busy", "مشغول"),
      away: t("Away", "غائب"),
    }[s.availability] || t("Running", "يعمل");
    return s.back && s.availability !== "available" ? t(`${label} · back at ${s.back}`, `${label} · العودة ${s.back}`) : label;
  }

  function tileHtml() {
    const { esc } = EL;
    const s = kl.snapshot;
    if (!s || !s.available || !isModuleEnabled()) return "";

    const head = (dot, chip, chipCls, actions) => `<div class="kl-head">
        <span class="fdot ${dot}" aria-hidden="true"></span>
        <h2>Kinlink</h2>
        <span class="chip ${chipCls}">${esc(chip)}</span>
        <div class="kl-acts">${actions}</div>
      </div>`;
    const open = (cls) => openButton(t("Open Kinlink", "فتح Kinlink"), "", cls);
    const wrap = (inner) => `<section class="kl-tile" aria-label="Kinlink" data-kl-state="${esc(s.state)}">${inner}</section>`;

    if (s.state === "closed") {
      return wrap(head("off", t("Not running", "لا يعمل"), "", open("primary"))
        + `<p class="kl-note">${esc(t("Open it to see who's online and what's waiting for you.", "افتحه لترى المتصلين من أصدقائك وما ينتظرك."))}</p>`);
    }

    if (s.state === "error") {
      const why = s.error === "timeout"
        ? t("Kinlink didn't answer in time.", "لم يستجب Kinlink في الوقت المحدد.")
        : t("Kinlink answered with an error.", "أبلغ Kinlink عن خطأ.");
      return wrap(head("warn", t("Can't read status", "تعذّرت قراءة الحالة"), "bad",
        `<button type="button" class="btn small" data-kl-retry>${esc(t("Try again", "إعادة المحاولة"))}</button>${open()}`)
        + `<p class="kl-note">${esc(why)} ${esc(t("Elauncher keeps trying in the background.", "سيواصل Elauncher المحاولة تلقائياً."))}</p>`);
    }

    const search = s.supportsV2 ? openButton(t("Search your circle", "البحث في دائرتك"), "circle") : "";
    const waiting = stat(num(s.heldCount), t("Waiting for you", "بانتظارك"), s.supportsV2 ? "decisions" : "", { hot: s.heldCount > 0 });
    const top = head("up", presence(s), s.availability === "busy" || s.availability === "away" ? "" : "ok", search + open());

    if (s.state === "basic") {
      const connections = s.supportsV2 ? "" : stat(num(s.connections), t("Connections", "الاتصالات"), "");
      const hint = s.supportsV2
        ? `<p class="kl-note">${esc(t("For friends and projects here, turn on “Show Kinlink in Elauncher” in Kinlink's settings.", "لعرض الأصدقاء والمشاريع هنا، فعّل «إظهار Kinlink في Elauncher» من إعدادات Kinlink."))}
            ${openButton(t("Open Kinlink settings", "فتح إعدادات Kinlink"), "settings")}</p>`
        : "";
      return wrap(top + `<div class="kl-stats">${waiting}${connections}</div>` + hint);
    }

    const online = s.friendsOnline || [];
    const groups = new Map();
    for (const p of s.pendingItems || []) {
      const key = p.kind + "|" + p.screen;
      const g = groups.get(key) || { kind: p.kind, screen: p.screen, n: 0 };
      g.n++;
      groups.set(key, g);
    }
    const items = [...groups.values()].map((g) => {
      const k = KINDS[g.kind] || KINDS.other;
      return openButton(t(k.en, k.ar) + (g.n > 1 ? ` × ${num(g.n)}` : ""), g.screen);
    }).join("");

    return wrap(top
      + `<div class="kl-stats">
          ${stat(t(`${num(online.length)} of ${num(s.friendsTotal)}`, `${num(online.length)} من ${num(s.friendsTotal)}`), t("Friends online", "أصدقاء متصلون"), "friends")}
          ${waiting}
          ${stat(num(s.projectsActive), t("Active projects", "مشاريع نشطة"), "projects")}
          ${stat(num(s.batonMine), t("Baton is yours", "الدور لك"), "projects", { hot: s.batonMine > 0 })}
        </div>`
      + (items ? `<div class="kl-row"><span class="kl-lbl">${esc(t("Waiting", "ينتظرك"))}</span>${items}</div>` : "")
      + (online.length ? `<div class="kl-row"><span class="kl-lbl">${esc(t("Online", "متصل الآن"))}</span>${online.map((a) => `<bdi class="chip ok">${esc(a)}</bdi>`).join("")}</div>` : "")
      + (s.update ? `<div class="kl-row"><span class="kl-lbl">${esc(t("Update", "تحديث"))}</span><span>${esc(t(`Kinlink ${s.update} is available`, `يتوفر Kinlink ${s.update}`))}</span>${openButton(t("View update", "عرض التحديث"), "settings")}</div>` : ""));
  }

  function bindTile(root) {
    root.querySelectorAll("[data-kl-open]").forEach((b) => {
      b.onclick = () => {
        if (EL.PREVIEW) return EL.toast("Preview — would open Kinlink " + b.dataset.klOpen);
        EL.mod("kinlink", "open", { screen: b.dataset.klOpen });
      };
    });
    const retry = root.querySelector("[data-kl-retry]");
    if (retry) retry.onclick = () => { retry.disabled = true; kl.quiet = 0; tick(); };
  }

  // Swaps only the tile, and only when it changed: a poll never redraws Home under the pointer.
  function paint() {
    if (!onHome()) return;
    const old = document.querySelector("#main .kl-tile");
    const html = tileHtml();
    if (!old) { if (html) EL.render(); return; }
    const box = document.createElement("div");
    box.innerHTML = html;
    const next = box.firstElementChild;
    if (!next) return EL.render();
    if (next.isEqualNode(old)) return;
    const focused = old.contains(document.activeElement) ? document.activeElement.dataset.klOpen : undefined;
    old.replaceWith(next);
    bindTile(next);
    if (focused !== undefined) {
      const again = [...next.querySelectorAll("[data-kl-open]")].find((b) => b.dataset.klOpen === focused);
      if (again) again.focus();
    }
  }

  function onStatus(snapshot) {
    kl.askedAt = 0;
    kl.answeredAt = Date.now();
    if (!snapshot) return schedule(BACKOFF_MS[0]);

    // One failed answer from a Kinlink that was fine is retried before it is shown.
    const hiccup = snapshot.state === "error" && !kl.failedOnce && !!(kl.snapshot && kl.snapshot.active);
    kl.failedOnce = snapshot.state === "error";
    if (hiccup) return schedule(RETRY_MS);

    kl.snapshot = snapshot;
    kl.installed = snapshot.available;
    schedule(nextDelay(snapshot.state));
    paint();
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "status") return onStatus(data.snapshot);

    if (data.event === "installed") {
      if (kl.installed === data.installed) return;
      kl.installed = data.installed;
      if (EL.views.wizard && EL.views.wizard.isActive()) EL.views.wizard.refresh();
      else if (EL.state.view === "settings") EL.render();
      return;
    }

    if (data.event === "opened") {
      if (!data.ok) return EL.toast(t("Kinlink's window couldn't be opened.", "تعذّر فتح نافذة Kinlink."), true);
      kl.quiet = 0;
      if (kl.snapshot && !kl.snapshot.active) schedule(RETRY_MS);
      return;
    }

    if (data.error && kl.askedAt) onStatus(null);
  }

  // The quiet "not installed" line for the module lists. Asks the host at most once per visit.
  function moduleNote() {
    if (!EL.PREVIEW && isModuleEnabled() && Date.now() - kl.installedAskedAt > FRESH_MS) {
      kl.installedAskedAt = Date.now();
      EL.mod("kinlink", "installed", {});
    }
    return kl.installed === false ? t("Kinlink is not installed", "Kinlink غير مثبّت") : "";
  }

  // Design preview in a plain browser only.
  const SAMPLE = {
    state: "full", available: true, active: true, availability: "available", back: "", connections: 0,
    heldCount: 2, supportsV2: true, friendsOnline: ["beta"], friendsTotal: 3, projectsActive: 1, batonMine: 1, update: "", error: "",
    pendingItems: [{ kind: "approval", screen: "decisions" }, { kind: "message", screen: "decisions" }],
  };

  EL.views.kinlink = { renderTile: tileHtml, bindTile, poll, onMessage, moduleNote };
})();
