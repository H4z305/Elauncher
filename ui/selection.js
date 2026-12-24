// Selecting several entries: check box, Ctrl and Shift, a box drawn over empty space, the keyboard, and the bar with what can be done.
(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });
  const S = () => EL.state;
  const $ = (s) => document.querySelector(s);
  const pickable = (id) => EL.byId(id) || null;       // files and quick actions cannot be selected
  const chosen = () => [...S().picked].map(EL.byId).filter(Boolean);

  function paint() {
    document.querySelectorAll("#main [role=option]").forEach((c) => {
      const on = S().picked.has(c.dataset.id);
      c.classList.toggle("picked", on);
      c.setAttribute("aria-selected", String(on));
    });
    document.body.classList.toggle("selecting", S().picked.size > 0);
    renderBar();
    EL.renderStatus();
  }

  function toggle(id) {
    if (!pickable(id)) return;
    const p = S().picked;
    if (!p.delete(id)) p.add(id);
    S().anchor = id;
    paint();
  }

  // Everything from the last touched entry to this one, in the order on the screen.
  function range(id) {
    const items = S().items, a = items.indexOf(S().anchor), b = items.indexOf(id);
    if (b < 0) return;
    if (a < 0) { S().anchor = id; S().picked.add(id); return paint(); }
    items.slice(Math.min(a, b), Math.max(a, b) + 1).filter(pickable).forEach((x) => S().picked.add(x));
    paint();
  }

  function all() {
    S().items.filter(pickable).forEach((id) => S().picked.add(id));
    paint();
  }

  function clear() {
    if (!S().picked.size) return;
    S().picked.clear();
    S().anchor = "";
    paint();
    if (document.activeElement && document.activeElement.closest("#selbar")) $("#search").focus();
  }

  // ───────────────────────── the bar ─────────────────────────
  function renderBar() {
    const bar = $("#selbar"), { tr, esc } = EL;
    const p = S().picked;
    for (const id of [...p]) if (!EL.byId(id)) p.delete(id);
    const list = chosen();
    bar.hidden = !list.length;
    document.body.classList.toggle("selecting", list.length > 0);
    if (!list.length) { bar.innerHTML = ""; return; }
    const allPinned = list.every((a) => a.pinned);
    const apps = list.filter((a) => a.kind === "app");
    const had = document.activeElement && document.activeElement.closest("#selbar") ? document.activeElement.dataset.sel : "";
    const btn = (act, label, cls, off) => `<button type="button" class="btn small ${cls || ""}" data-sel="${act}" ${off ? "disabled" : ""}>${esc(label)}</button>`;
    bar.innerHTML = `<b role="status" aria-live="polite">${esc(tr(`${list.length} selected`, `المحدد: ${list.length}`))}</b>
      ${btn("open", tr("Open", "فتح"), "primary")}
      ${btn("pin", allPinned ? tr("Unpin", "إلغاء التثبيت") : tr("Pin", "تثبيت"))}
      ${btn("move", tr("Move to category…", "نقل إلى فئة…"))}
      ${btn("workspace", tr("Add to workspace…", "إضافة إلى مساحة عمل…"))}
      ${btn("remove", tr("Remove from Elauncher", "إزالة من Elauncher"))}
      ${btn("uninstall", tr("Uninstall…", "إلغاء التثبيت من الجهاز…"), "danger", !apps.length)}
      <span class="spacer"></span>
      ${btn("all", tr("Select all", "تحديد الكل"))}${btn("clear", tr("Clear", "إلغاء التحديد"))}`;
    if (had) { const again = bar.querySelector(`[data-sel="${had}"]`); if (again) again.focus(); }
  }

  function open() {
    const list = chosen();
    if (!list.length) return;
    const go = () => {
      const ids = list.map((a) => a.id);
      clear();
      if (EL.PREVIEW) EL.toast("Preview: would open " + ids.join(", ")); else EL.send("launchMany", { ids });
    };
    if (list.length === 1) return go();
    EL.confirmModal(EL.tr(`Open ${list.length} at once?`, `فتح ${EL.arCount(list.length, "entry", true)} معاً؟`), list.map(EL.appName).join(EL.tr(", ", "، ")), EL.tr("Open", "فتح"), go, true);
  }

  function moveTo(cat) {
    const list = chosen(), before = list.map((a) => [a.id, a.cat]);
    list.forEach((a) => { a.cat = cat; });
    clear(); EL.commit(); EL.render();
    EL.toast(EL.tr(`Moved ${list.length} to ${cat}`, `نُقل ${EL.arCount(list.length, "entry", true)} إلى ${EL.loc(cat)}`), false, undo(() => before.forEach(([id, c]) => { const a = EL.byId(id); if (a) a.cat = c; })));
  }

  const undo = (fn) => ({ label: EL.tr("Undo", "تراجع"), fn: () => { fn(); EL.commit(); EL.render(); } });

  function remove(list) {
    const cfg = S().cfg;
    const gone = list.map((a) => ({ a, at: cfg.apps.indexOf(a), usage: cfg.usage[a.id] })).sort((x, y) => x.at - y.at);
    const ids = new Set(list.map((a) => a.id));
    cfg.apps = cfg.apps.filter((a) => !ids.has(a.id));
    ids.forEach((id) => delete cfg.usage[id]);
    S().picked.clear();
    EL.commit(); EL.render();
    EL.toast(list.length === 1
      ? EL.tr(`Removed ${list[0].name}. The program itself is still installed.`, `أُزيل ${list[0].name} من القائمة. البرنامج نفسه ما زال مثبتاً.`)
      : EL.tr(`Removed ${list.length} entries. The programs are still installed.`, `أُزيل ${EL.arCount(list.length, "entry", true)} من القائمة. البرامج نفسها ما زالت مثبتة.`), false,
    undo(() => gone.forEach((g) => { S().cfg.apps.splice(g.at, 0, g.a); if (g.usage) S().cfg.usage[g.a.id] = g.usage; })));
  }

  function addToWorkspace(group) {
    const list = chosen().filter((a) => a.id !== group.id && a.kind !== "group" && !group.items.some((i) => i.ref === a.id));
    list.forEach((a) => group.items.push({ label: a.name, ref: a.id, kind: "app", path: "", args: "", admin: false, place: null }));
    clear(); EL.commit(); EL.render();
    EL.toast(EL.tr(`Added ${list.length} to ${group.name}`, `أُضيف ${EL.arCount(list.length, "entry", true)} إلى ${group.name}`));
  }

  // One program after the other: each one shows what it would remove and asks for itself.
  function uninstall() {
    const queue = chosen().filter((a) => a.kind === "app");
    clear();
    const next = () => { const a = queue.shift(); if (a) EL.uninstallEntry(a, next); };
    next();
  }

  function act(name, at) {
    const { tr, loc } = EL;
    const r = at || { left: innerWidth / 2, top: innerHeight / 2 };
    if (name === "open") return open();
    if (name === "clear") return clear();
    if (name === "all") return all();
    if (name === "remove") return remove(chosen());
    if (name === "uninstall") return uninstall();
    if (name === "pin") {
      const list = chosen(), on = !list.every((a) => a.pinned);
      list.forEach((a) => { a.pinned = on; });
      clear(); EL.commit(); EL.render();
      return EL.toast(on ? tr(`Pinned ${list.length}`, `ثُبّت ${EL.arCount(list.length, "entry", true)}`) : tr(`Unpinned ${list.length}`, `أُلغي تثبيت ${EL.arCount(list.length, "entry", true)}`));
    }
    if (name === "move") {
      const own = EL.catOrder().filter((c) => !CATEGORIES.some((x) => x.id === c) && c !== "Folders" && c !== "Workspaces");
      return EL.showMenu(r.left, r.top, [
        ...own.map((c) => ({ label: loc(c), dot: EL.catStyle(c), run: () => moveTo(c) })), own.length ? null : undefined,
        ...CATEGORIES.map((c) => ({ label: loc(c.id), dot: EL.catStyle(c.id), run: () => moveTo(c.id) })), null,
        { label: tr("New category…", "فئة جديدة…"), run: () => EL.askText(tr("New category", "فئة جديدة"), tr("Name", "الاسم"), tr("Move", "نقل"), moveTo) },
      ]);
    }
    if (name === "workspace") {
      const groups = S().cfg.apps.filter((a) => a.kind === "group" && !a.archived);
      return EL.showMenu(r.left, r.top, [
        ...groups.map((g) => ({ label: g.name, run: () => addToWorkspace(g) })), groups.length ? null : undefined,
        { label: tr("New workspace…", "مساحة عمل جديدة…"), run: () => {
          const items = chosen().filter((a) => a.kind !== "group").map((a) => ({ label: a.name, ref: a.id }));
          clear();
          EL.openEditor(null, { kind: "group", cat: "Workspaces", mode: "all", items });
        } },
      ]);
    }
  }

  // ───────────────────────── mouse ─────────────────────────
  // Returns true when the click was about selecting, so that nothing is started by accident.
  function click(e, card) {
    const id = card.dataset.id;
    if (e.target.closest("[data-act=tick]") || e.ctrlKey || e.metaKey) { toggle(id); return true; }
    if (e.shiftKey) { range(id); return true; }
    if (S().picked.size) { toggle(id); return true; }
    return false;
  }

  let box = null;
  function startBox(e) {
    const main = $("#main");
    if (e.button !== 0 || !main.querySelector("[role=option]")) return;
    if (e.target.closest("[role=option],button,input,select,textarea,a,label,.banner,.kl-tile,.wu-head-card,.ask,.notice")) return;
    const r = main.getBoundingClientRect();
    if (e.clientX > r.left + main.clientWidth + (document.documentElement.dir === "rtl" ? r.width - main.clientWidth : 0) || e.clientY > r.bottom) return;   // the scroll bar
    box = { x: e.clientX, y: e.clientY + main.scrollTop, el: null, keep: e.ctrlKey || e.shiftKey ? new Set(S().picked) : new Set(), last: e };
    e.preventDefault();
  }
  function moveBox(e) {
    if (!box) return;
    box.last = e;
    const main = $("#main"), top = box.y - main.scrollTop;
    if (!box.el) {
      if (Math.abs(e.clientX - box.x) + Math.abs(e.clientY - top) < 6) return;
      box.el = document.createElement("div");
      box.el.className = "selbox";
      document.body.appendChild(box.el);
    }
    const m = main.getBoundingClientRect();
    if (e.clientY > m.bottom - 24) main.scrollTop += 14; else if (e.clientY < m.top + 24) main.scrollTop -= 14;
    const l = Math.min(box.x, e.clientX), r = Math.max(box.x, e.clientX), t = Math.min(box.y - main.scrollTop, e.clientY), b = Math.max(box.y - main.scrollTop, e.clientY);
    const ct = Math.max(t, m.top), cb = Math.min(b, m.bottom);
    Object.assign(box.el.style, { left: l + "px", top: ct + "px", width: r - l + "px", height: Math.max(0, cb - ct) + "px" });
    const p = S().picked;
    p.clear();
    box.keep.forEach((id) => p.add(id));
    main.querySelectorAll("[role=option]").forEach((c) => {
      const k = c.getBoundingClientRect();
      if (k.left < r && k.right > l && k.top < b && k.bottom > t && pickable(c.dataset.id)) p.add(c.dataset.id);
    });
    paint();
  }
  function endBox() {
    if (!box) return;
    if (box.el) box.el.remove(); else if (!box.keep.size) clear();       // a plain click on empty space
    box = null;
  }

  // ───────────────────────── keyboard ─────────────────────────
  // typing: the search field holds text, so the keys belong to it. Returns true when the key was used.
  function key(e, typing) {
    const inBar = document.activeElement && document.activeElement.closest("#selbar");
    const p = S().picked, cur = S().items[S().sel];
    if (e.key === "Escape" && p.size) { clear(); return true; }
    if (inBar) {
      if (e.key !== "ArrowRight" && e.key !== "ArrowLeft") return e.key !== "Escape" ? "native" : false;
      const btns = [...document.querySelectorAll("#selbar button:not([disabled])")], dir = (e.key === "ArrowRight" ? 1 : -1) * (document.documentElement.dir === "rtl" ? -1 : 1);
      btns[(btns.indexOf(document.activeElement) + dir + btns.length) % btns.length].focus();
      return true;
    }
    if (typing) return false;
    if ((e.ctrlKey || e.metaKey) && e.code === "KeyA" && S().items.some(pickable)) { all(); return true; }
    if (e.key === " " && cur && pickable(cur)) { toggle(cur); return true; }
    if (e.key === "Tab" && p.size && !e.shiftKey) { const b = $("#selbar button"); if (b) b.focus(); return true; }
    if (e.key === "Enter" && p.size) { open(); return true; }
    if (e.key === "Delete" && p.size) { remove(chosen()); return true; }
    return false;
  }

  function bind() {
    const main = $("#main");
    main.addEventListener("mousedown", startBox);
    document.addEventListener("mousemove", moveBox);
    document.addEventListener("mouseup", endBox);
    window.addEventListener("blur", endBox);
    main.addEventListener("scroll", () => { if (box && box.el) moveBox(box.last); });
    $("#selbar").addEventListener("click", (e) => {
      const b = e.target.closest("[data-sel]");
      if (b) act(b.dataset.sel, b.getBoundingClientRect());
    });
  }

  function contextMenu(x, y) {
    const { tr } = EL;
    EL.showMenu(x, y, [
      { label: tr(`Open ${S().picked.size}`, `فتح (${S().picked.size})`), run: () => act("open") },
      { label: tr("Pin or unpin", "تثبيت أو إلغاء التثبيت"), run: () => act("pin") },
      { label: tr("Move to category…", "نقل إلى فئة…"), run: () => act("move", { left: x, top: y }) },
      { label: tr("Add to workspace…", "إضافة إلى مساحة عمل…"), run: () => act("workspace", { left: x, top: y }) }, null,
      { label: tr("Remove from Elauncher", "إزالة من Elauncher"), run: () => act("remove") },
      { label: tr("Uninstall…", "إلغاء التثبيت من الجهاز…"), danger: true, run: () => act("uninstall") },
    ]);
  }

  EL.selection = { bind, click, key, clear, range, remove, renderBar, contextMenu };
})();
