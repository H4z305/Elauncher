(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const orgState = {
    analyzing: false,
    applying: false,
    plan: null,
    lastBatchId: null,
    selectedMoves: new Set(),
    selectedGroups: new Set(),
    selectedArchives: new Set(),
    selectedShortcuts: new Set(),
    providerId: "",
    error: "",
  };

  function effectiveProviderId() {
    const askList = (EL.state && EL.state.askProviders) || [{ id: "ollama", name: "Local (Ollama)" }];
    if (orgState.providerId && askList.some((p) => p.id === orgState.providerId)) return orgState.providerId;
    const s = (EL.state && EL.state.cfg && EL.state.cfg.settings) || {};
    const pref = (s.ai && s.ai.defaultAsk) || s.askBackend || "ollama";
    if (askList.some((p) => p.id === pref)) return pref;
    return (askList[0] && askList[0].id) || "ollama";
  }

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function analyze(useAi) {
    const provId = effectiveProviderId();
    orgState.analyzing = true;
    orgState.error = "";
    if (EL.state.view === "organize") EL.render();

    if (EL.PREVIEW) {
      setTimeout(() => {
        onMessage({
          event: "organizePlan",
          lastBatchId: orgState.lastBatchId,
          plan: previewPlan(useAi),
        });
      }, 150);
      return;
    }

    EL.mod("ai", "organize", { useAi: !!useAi, providerId: provId });
  }

  function previewPlan(useAi) {
    return {
      moves: [
        { key: "obs-studio", name: "OBS Studio", currentCat: "Other", proposedCat: "Content", tags: ["streaming", "recording"], group: "Streaming kit", source: useAi ? "ai" : "rules" },
        { key: "vscode", name: "VS Code", currentCat: "Apps", proposedCat: "Dev", tags: ["editor"], group: null, source: "rules" },
      ],
      smartGroups: useAi ? [
        { name: "Streaming kit", cat: "Content", memberKeys: ["obs-studio", "voicemeeter"], memberNames: ["OBS Studio", "Voicemeeter"], source: "ai" },
      ] : [],
      cleanup: {
        duplicates: [],
        dead: [{ appId: "lm-studio", name: "LM Studio", path: "C:\\Program Files\\LM Studio\\LM Studio.exe" }],
        shortcuts: [{ file: "C:\\Users\\Alice\\Desktop\\OBS Studio.lnk", name: "OBS Studio", coveredAppId: "obs-studio", coveredAppName: "OBS Studio", public: false }],
      },
      usedAi: !!useAi,
      aiProviderId: useAi ? "ollama" : "",
      aiError: "",
    };
  }

  function totalSelected() {
    return orgState.selectedMoves.size + orgState.selectedGroups.size +
      orgState.selectedArchives.size + orgState.selectedShortcuts.size;
  }

  function render() {
    const { esc } = EL;
    const plan = orgState.plan;
    const askList = EL.state.askProviders || [{ id: "ollama", name: "Local (Ollama)" }];
    const activeProvId = effectiveProviderId();
    const usedProvObj = plan && plan.aiProviderId ? askList.find((p) => p.id === plan.aiProviderId) : null;

    let html = `<section class="section org-wrap">
      <div class="sechead">
        <b>${esc(t("Organise & Clean Up", "تنظيم وتنظيف المشغّل"))}</b>
        <span>${esc(t("Review every change before applying — always undoable", "راجع كل تغيير قبل التطبيق — قابل للتراجع دائماً"))}</span>
      </div>

      <div class="org-toolbar">
        <button type="button" class="btn" id="org-run-rules" ${orgState.analyzing ? "disabled" : ""}>${esc(t("Analyse with Rules", "تحليل بالقواعد"))}</button>
        <select class="in sc-select" id="org-prov" aria-label="${esc(t("AI provider", "مزود الذكاء"))}">
          ${askList.map((p) => `<option value="${esc(p.id)}" ${activeProvId === p.id ? "selected" : ""}>${esc(EL.loc(p.name))}</option>`).join("")}
        </select>
        <button type="button" class="btn primary" id="org-run-ai" ${orgState.analyzing ? "disabled" : ""}>${esc(orgState.analyzing ? t("Analysing…", "جارٍ التحليل…") : t("Analyse with AI", "تحليل بالذكاء"))}</button>
        ${plan && plan.usedAi ? `<span class="chip ok">${esc((usedProvObj && usedProvObj.name) || plan.aiProviderId || "AI")}</span>` : ""}
        ${orgState.lastBatchId ? `<button type="button" class="btn" id="org-undo" style="margin-inline-start:auto">${esc(t("Undo organise", "تراجع عن التنظيم"))}</button>` : ""}
      </div>`;

    if (orgState.error) html += `<div class="sc-error">${esc(orgState.error)}</div>`;

    if (!plan) {
      html += `<div class="empty">
        <h3>${esc(t("Ready to review your catalog", "جاهز لمراجعة الفهرس"))}</h3>
        <p>${esc(t("Categorizer rules run locally first. The optional AI pass sends only app names and categories — never paths, usernames, or secrets.", "تعمل قواعد التصنيف محلياً أولاً. ويرسل المسار الذكي أسماء التطبيقات والفئات فقط دون أي مسارات أو أسماء مستخدمين."))}</p>
      </div></section>`;
      return html;
    }

    if (plan.aiError) {
      html += `<div class="wu-note">${esc(t("AI pass unavailable, showing rules-only results: ", "تعذر مسار الذكاء، يتم عرض نتائج القواعد فقط: ") + plan.aiError)}</div>`;
    }

    const moves = plan.moves || [];
    const groups = plan.smartGroups || [];
    const cleanup = plan.cleanup || { duplicates: [], dead: [], shortcuts: [] };
    const dupes = cleanup.duplicates || [];
    const dead = cleanup.dead || [];
    const shortcuts = cleanup.shortcuts || [];

    html += `<div class="sc-actions-bar">
      <div class="sc-bulk">
        <button type="button" class="btn small" id="org-acc-all">${esc(t("Accept all", "قبول الكل"))}</button>
        <button type="button" class="btn small" id="org-rej-all">${esc(t("Reject all", "رفض الكل"))}</button>
      </div>
      <button type="button" class="btn primary" id="org-apply" ${orgState.applying || totalSelected() === 0 ? "disabled" : ""}>
        ${esc(orgState.applying ? t("Applying…", "جارٍ التطبيق…") : t(`Apply selected (${fmtNum(totalSelected())})`, `تطبيق المحدد (${fmtNum(totalSelected())})`))}
      </button>
    </div>`;

    if (moves.length) {
      html += `<div class="setgroup">${esc(t(`Category proposals (${fmtNum(moves.length)})`, `مقترحات التصنيف (${fmtNum(moves.length)})`))}</div>
        <div class="implist sc-list">
          ${moves.map((m) => {
            const on = orgState.selectedMoves.has(m.key);
            return `<div class="improw">
              <label>
                <input type="checkbox" data-org-mv="${esc(m.key)}" ${on ? "checked" : ""}>
                <span class="in-name">${esc(m.name)}</span>
                <span class="chip dim">${esc(m.currentCat)}</span>
                <span>→</span>
                <span class="chip ok">${esc(m.proposedCat)}</span>
                ${(m.tags || []).map((tg) => `<span class="chip">${esc(tg)}</span>`).join("")}
                <span class="chip dim">${esc(m.source)}</span>
              </label>
            </div>`;
          }).join("")}
        </div>`;
    } else {
      html += `<div class="hint">${esc(t("All catalog entries already match their suggested categories.", "جميع العناصر مطابقة لتصنيفاتها المقترحة."))}</div>`;
    }

    if (groups.length) {
      html += `<div class="setgroup">${esc(t(`Smart groups (${fmtNum(groups.length)})`, `المجموعات الذكية (${fmtNum(groups.length)})`))}</div>
        <div class="implist">
          ${groups.map((g, idx) => {
            const on = orgState.selectedGroups.has(idx);
            return `<div class="improw">
              <label>
                <input type="checkbox" data-org-grp="${idx}" ${on ? "checked" : ""}>
                <span class="in-name">▦ ${esc(g.name)}</span>
                <span class="chip dim">${esc(EL.loc(g.cat))}</span>
              </label>
              <span class="in-sub">${esc((g.memberNames || []).join(" · "))}</span>
            </div>`;
          }).join("")}
        </div>`;
    }

    if (shortcuts.length || dupes.length || dead.length) {
      html += `<div class="setgroup">${esc(t("Cleanup suggestions (moves or archives only — never deletes)", "اقتراحات التنظيف (نقل أو أرشفة فقط دون حذف)"))}</div>
        <div class="implist">
          ${shortcuts.map((sc) => {
            const on = orgState.selectedShortcuts.has(sc.file);
            return `<div class="improw">
              <label>
                <input type="checkbox" data-org-sc="${esc(sc.file)}" ${on ? "checked" : ""}>
                <span class="in-name">${esc(sc.name)}</span>
                <span class="chip">${esc(t("Tidy shortcut", "تنظيم اختصار"))}</span>
              </label>
              <span class="in-sub">${esc(t(`Covered by ${sc.coveredAppName}`, `مغطى بواسطة ${sc.coveredAppName}`))}</span>
            </div>`;
          }).join("")}
          ${dupes.map((d) => {
            const on = orgState.selectedArchives.has(d.duplicateId);
            return `<div class="improw">
              <label>
                <input type="checkbox" data-org-ar="${esc(d.duplicateId)}" ${on ? "checked" : ""}>
                <span class="in-name">${esc(d.duplicateName)}</span>
                <span class="chip warn">${esc(t("Archive duplicate", "أرشفة مكرر"))}</span>
              </label>
              <span class="in-sub">${esc(t(`Same target as ${d.keepName}`, `نفس مسار ${d.keepName}`))}</span>
            </div>`;
          }).join("")}
          ${dead.map((d) => {
            const on = orgState.selectedArchives.has(d.appId);
            return `<div class="improw">
              <label>
                <input type="checkbox" data-org-ar="${esc(d.appId)}" ${on ? "checked" : ""}>
                <span class="in-name">${esc(d.name)}</span>
                <span class="chip dim">${esc(t("Archive missing", "أرشفة مفقود"))}</span>
              </label>
              <span class="in-sub">${esc(d.path)}</span>
            </div>`;
          }).join("")}
        </div>`;
    }

    html += `</section>`;
    return html;
  }

  function bind(root) {
    const rRules = root.querySelector("#org-run-rules");
    if (rRules) rRules.onclick = () => analyze(false);
    const rAi = root.querySelector("#org-run-ai");
    if (rAi) rAi.onclick = () => analyze(true);

    const prov = root.querySelector("#org-prov");
    if (prov) prov.onchange = (e) => { orgState.providerId = e.target.value; };

    const undo = root.querySelector("#org-undo");
    if (undo) undo.onclick = () => {
      if (EL.PREVIEW) { orgState.lastBatchId = null; EL.toast("Preview — undone"); EL.render(); return; }
      EL.mod("ai", "undoOrganize", { batchId: orgState.lastBatchId || "" });
    };

    const accAll = root.querySelector("#org-acc-all");
    if (accAll && orgState.plan) accAll.onclick = () => {
      (orgState.plan.moves || []).forEach((m) => orgState.selectedMoves.add(m.key));
      (orgState.plan.smartGroups || []).forEach((_, i) => orgState.selectedGroups.add(i));
      ((orgState.plan.cleanup && orgState.plan.cleanup.shortcuts) || []).forEach((s) => orgState.selectedShortcuts.add(s.file));
      ((orgState.plan.cleanup && orgState.plan.cleanup.duplicates) || []).forEach((d) => orgState.selectedArchives.add(d.duplicateId));
      EL.render();
    };

    const rejAll = root.querySelector("#org-rej-all");
    if (rejAll) rejAll.onclick = () => {
      orgState.selectedMoves.clear();
      orgState.selectedGroups.clear();
      orgState.selectedShortcuts.clear();
      orgState.selectedArchives.clear();
      EL.render();
    };

    root.querySelectorAll("[data-org-mv]").forEach((c) => {
      c.onchange = () => {
        if (c.checked) orgState.selectedMoves.add(c.dataset.orgMv);
        else orgState.selectedMoves.delete(c.dataset.orgMv);
        EL.render();
      };
    });
    root.querySelectorAll("[data-org-grp]").forEach((c) => {
      c.onchange = () => {
        const idx = +c.dataset.orgGrp;
        if (c.checked) orgState.selectedGroups.add(idx);
        else orgState.selectedGroups.delete(idx);
        EL.render();
      };
    });
    root.querySelectorAll("[data-org-sc]").forEach((c) => {
      c.onchange = () => {
        if (c.checked) orgState.selectedShortcuts.add(c.dataset.orgSc);
        else orgState.selectedShortcuts.delete(c.dataset.orgSc);
        EL.render();
      };
    });
    root.querySelectorAll("[data-org-ar]").forEach((c) => {
      c.onchange = () => {
        if (c.checked) orgState.selectedArchives.add(c.dataset.orgAr);
        else orgState.selectedArchives.delete(c.dataset.orgAr);
        EL.render();
      };
    });

    const applyBtn = root.querySelector("#org-apply");
    if (applyBtn && orgState.plan) applyBtn.onclick = () => {
      const moves = (orgState.plan.moves || [])
        .filter((m) => orgState.selectedMoves.has(m.key))
        .map((m) => ({ key: m.key, proposedCat: m.proposedCat }));
      const groups = (orgState.plan.smartGroups || [])
        .filter((_, idx) => orgState.selectedGroups.has(idx));
      const archiveIds = Array.from(orgState.selectedArchives);
      const tidyFiles = Array.from(orgState.selectedShortcuts);

      if (EL.PREVIEW) {
        orgState.lastBatchId = "organise-preview";
        EL.toast(`Preview — applied ${moves.length} move(s), ${groups.length} group(s)`);
        EL.render();
        return;
      }

      orgState.applying = true;
      EL.render();
      EL.mod("ai", "applyOrganize", { moves, groups, archiveIds, tidyFiles });
    };
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "aiStatus" && data.snapshot && data.snapshot.lastOrganiseBatchId) {
      orgState.lastBatchId = data.snapshot.lastOrganiseBatchId;
    }

    if (data.event === "organizePlan") {
      orgState.analyzing = false;
      orgState.plan = data.plan || null;
      orgState.lastBatchId = data.lastBatchId || orgState.lastBatchId;
      orgState.selectedMoves.clear();
      orgState.selectedGroups.clear();
      orgState.selectedArchives.clear();
      orgState.selectedShortcuts.clear();
      if (orgState.plan) {
        (orgState.plan.moves || []).forEach((m) => orgState.selectedMoves.add(m.key));
        ((orgState.plan.cleanup && orgState.plan.cleanup.shortcuts) || []).forEach((s) => orgState.selectedShortcuts.add(s.file));
      }
      if (EL.state.view === "organize") EL.render();
      return;
    }

    if (data.event === "organizeApplied") {
      orgState.applying = false;
      orgState.lastBatchId = data.batchId || null;
      orgState.plan = null;
      EL.toast(t(
        `Organised ${fmtNum(data.updatedApps)} app(s), ${fmtNum(data.createdGroups)} group(s), ${fmtNum(data.tidiedShortcuts)} shortcut(s)`,
        `تم تنظيم ${EL.arCount(data.updatedApps, "app", true)} و ${fmtNum(data.createdGroups)} مجموعة و ${EL.arCount(data.tidiedShortcuts, "shortcut", true)}`
      ));
      if (EL.state.view === "organize") EL.render();
      return;
    }

    if (data.event === "organizeUndone") {
      orgState.lastBatchId = data.lastBatchId || null;
      EL.toast(data.ok ? t(`Undid organise batch (${fmtNum(data.revertedApps)} reverted)`, `تم التراجع عن التنظيم`) : t("Nothing to undo", "لا يوجد شيء للتراجع عنه"));
      if (EL.state.view === "organize") EL.render();
    }
  }

  EL.views.organize = { analyze, render, bind, onMessage };
})();
