(function () {
  "use strict";

  const EL = (window.EL = window.EL || { views: {}, settings: {} });

  const aiState = {
    loading: false,
    loaded: false,
    checkingId: "",
    savingEndpoint: false,
    snapshot: null,
    filterSkill: "",
    epForm: { id: "", name: "", endpoint: "", model: "", apiKey: "" },
    error: "",
  };

  function isAr() {
    return EL.state && EL.state.cfg && EL.state.cfg.settings && EL.state.cfg.settings.language === "ar";
  }

  function t(en, ar) { return isAr() ? ar : en; }
  function fmtNum(n) { return String(Number(n) || 0); }

  function ensureStarted() {
    if (!aiState.loaded && !aiState.loading) refresh();
  }

  function refresh() {
    aiState.loading = true;
    aiState.error = "";
    if (EL.PREVIEW) {
      setTimeout(() => {
        aiState.loading = false;
        aiState.loaded = true;
        aiState.snapshot = previewSnapshot();
        if (EL.state.view === "ai") EL.render();
      }, 100);
      return;
    }
    EL.mod("ai", "status", {});
  }

  function previewSnapshot() {
    return {
      providers: [
        { id: "claude", kind: "cli", name: "Claude Code", target: "claude.exe", version: "", status: "ok", canAskReadOnly: true, canStream: false },
        { id: "codex", kind: "cli", name: "Codex CLI", target: "codex.cmd", version: "", status: "ok", canAskReadOnly: true, canStream: false },
        { id: "gemini", kind: "cli", name: "Gemini CLI", target: "gemini.cmd", version: "", status: "ok", canAskReadOnly: true, canStream: false },
        { id: "ollama-http", kind: "ollama", name: "Ollama (local server)", target: "http://127.0.0.1:11434", version: "", status: "ok", canAskReadOnly: true, canStream: true },
        { id: "lmstudio", kind: "openai", name: "LM Studio (local server)", target: "http://127.0.0.1:1234/v1", version: "", status: "unreachable", canAskReadOnly: false, canStream: true },
      ],
      ollamaAvailable: true,
      ollamaModels: ["qwen2.5:14b-instruct"],
      lmStudioAvailable: false,
      lmStudioModels: [],
      customEndpoints: [],
      mcpServers: [
        { source: "claude", name: "filesystem", command: "npx" },
        { source: "codex", name: "context7", command: "npx" },
      ],
      skills: [
        { source: "agents", id: "architect", name: "architect", description: "Sketch types, signatures, and module structure before writing code." },
        { source: "claude", id: "security-best-practices", name: "security-best-practices", description: "Language and framework security best-practice guidance." },
      ],
      lastOrganiseBatchId: null,
    };
  }

  function render() {
    const { esc } = EL;
    const snap = aiState.snapshot;
    const s = EL.state.cfg.settings;
    const aiCfg = s.ai || { providers: [], defaultAsk: "ollama", deepAsk: "", workspaceRoot: "" };

    let html = `<section class="section ai-wrap">
      <div class="sechead">
        <b>${esc(t("AI Connections Hub", "مركز اتصالات الذكاء الاصطناعي"))}</b>
        <span>${snap ? esc(t(`${fmtNum((snap.providers || []).filter((p) => p.status === "ok").length)} ready`, `${fmtNum((snap.providers || []).filter((p) => p.status === "ok").length)} جاهز`)) : ""}</span>
        <button type="button" class="btn small" id="ai-refresh" ${aiState.loading ? "disabled" : ""}>${esc(aiState.loading ? t("Scanning…", "جارٍ الفحص…") : t("Refresh", "تحديث"))}</button>
      </div>`;

    if (aiState.error) html += `<div class="sc-error">${esc(aiState.error)}</div>`;

    if (!snap) {
      html += `<div class="empty"><h3>${esc(t("Inspecting AI connections…", "جارٍ فحص اتصالات الذكاء…"))}</h3></div></section>`;
      return html;
    }

    const clis = (snap.providers || []).filter((p) => p.kind === "cli");
    const servers = (snap.providers || []).filter((p) => p.kind === "ollama" || p.kind === "openai");
    const packs = (snap.providers || []).filter((p) => p.kind === "pack");

    html += `<div class="setgroup">${esc(t("CLI tools on PATH (version checked only on click)", "أدوات CLI على PATH (يُفحص الإصدار عند النقر فقط)"))}</div>
      <div class="grid fleet">
        ${clis.map((p) => `<div class="card fleetcard ${p.status === "ok" ? "up" : "off"}">
          <div class="ico"><span class="fdot ${p.status === "ok" ? "up" : "off"}"></span></div>
          <div class="meta">
            <div class="nm">${esc(p.name)} ${p.canAskReadOnly ? `<span class="chip ok">${esc(t("read-only", "للقراءة فقط"))}</span>` : ""}</div>
            <div class="nt">${esc(p.status === "ok" ? (p.version ? `v: ${p.version}` : p.target) : t("Not found on PATH", "غير موجود في PATH"))}</div>
          </div>
          <div class="badge fa">
            ${p.status === "ok" ? `<button type="button" class="btn small" data-ai-ver="${esc(p.id)}" ${aiState.checkingId === p.id ? "disabled" : ""}>${esc(aiState.checkingId === p.id ? "…" : (p.version ? t("Recheck", "إعادة فحص") : t("Check version", "فحص الإصدار")))}</button>` : ""}
          </div>
        </div>`).join("")}
      </div>`;

    html += `<div class="setgroup">${esc(t("Local & HTTP servers", "الخوادم المحلية وخوادم HTTP"))}</div>
      <div class="grid fleet">
        ${servers.map((p) => `<div class="card fleetcard ${p.status === "ok" ? "up" : "off"}">
          <div class="ico"><span class="fdot ${p.status === "ok" ? "up" : "off"}"></span></div>
          <div class="meta">
            <div class="nm">${esc(p.name)}</div>
            <div class="nt">${esc(p.target)}${p.id === "ollama-http" && snap.ollamaAvailable ? ` · ${esc(t(`${fmtNum((snap.ollamaModels || []).length)} model(s)`, EL.arCount((snap.ollamaModels || []).length, "model")))}` : ""}${p.version ? ` · v${esc(p.version)}` : ""}</div>
          </div>
          <div class="badge fa">
            ${p.id === "ollama-http" && snap.ollamaAvailable ? `<button type="button" class="btn small" data-ai-ver="ollama-http" ${aiState.checkingId === "ollama-http" ? "disabled" : ""}>${esc(p.version ? t("Recheck", "إعادة فحص") : t("Check version", "فحص الإصدار"))}</button>` : ""}
          </div>
        </div>`).join("")}
        ${packs.map((p) => `<div class="card fleetcard up">
          <div class="ico"><span class="fdot up"></span></div>
          <div class="meta"><div class="nm">${esc(p.name)} <span class="chip">${esc(t("pack", "حزمة"))}</span></div><div class="nt">${esc(t("Configured by active pack", "مُعرّف عبر حزمة مفعّلة"))}</div></div>
        </div>`).join("")}
      </div>`;

    // Ask routing defaults
    const askList = EL.state.askProviders || [{ id: "ollama", name: "Local (Ollama)" }];
    html += `<div class="setgroup">${esc(t("Ask routing & workspace", "توجيه الأسئلة ومساحة العمل"))}</div>
      <div class="ai-box">
        <div class="row2">
          <label class="f"><span>${esc(t("DEFAULT ASK (?)", "الافتراضي لـ (?)"))}</span>
            <select class="in" id="ai-def-ask">
              ${askList.map((p) => `<option value="${esc(p.id)}" ${(aiCfg.defaultAsk || s.askBackend || "ollama") === p.id ? "selected" : ""}>${esc(EL.loc(p.name))}</option>`).join("")}
            </select></label>
          <label class="f"><span>${esc(t("DEEP ASK (??)", "المتقدم لـ (??)"))}</span>
            <select class="in" id="ai-deep-ask">
              <option value="">${esc(t("Auto (pack / secondary)", "تلقائي"))}</option>
              ${askList.map((p) => `<option value="${esc(p.id)}" ${(aiCfg.deepAsk || "") === p.id ? "selected" : ""}>${esc(EL.loc(p.name))}</option>`).join("")}
            </select></label>
        </div>
        <div class="row2">
          <label class="f"><span>${esc(t("LOCAL OLLAMA MODEL", "نموذج Ollama المحلي"))}</span>
            <input class="in" id="ai-local-model" list="ai-ollama-models" value="${esc(s.localModel || "qwen2.5:14b-instruct")}">
            <datalist id="ai-ollama-models">${(snap.ollamaModels || []).map((m) => `<option value="${esc(m)}">`).join("")}</datalist></label>
          <label class="f"><span>${esc(t("CLI WORKING DIRECTORY", "مجلد عمل أدوات CLI"))}</span>
            <div class="pathrow"><input class="in" id="ai-ws-root" value="${esc(aiCfg.workspaceRoot || "")}" placeholder="${esc(t("Optional workspace root…", "مجلد مساحة العمل (اختياري)…"))}">
            <button type="button" class="btn small" id="ai-ws-save">${esc(t("Save", "حفظ"))}</button></div></label>
        </div>
      </div>`;

    // Custom OpenAI-compatible endpoints (DPAPI secrets)
    const eps = snap.customEndpoints || [];
    html += `<div class="setgroup">${esc(t("Custom OpenAI-compatible endpoints (keys encrypted with Windows DPAPI)", "نقاط نهاية متوافقة مع OpenAI (المفاتيح مشفّرة بـ DPAPI)"))}</div>
      <div class="ai-box">
        ${eps.length ? `<div class="implist" style="margin-bottom:10px">${eps.map((ep) => `<div class="improw">
          <div class="meta" style="min-width:0;flex:1">
            <div class="nm">${esc(ep.name)} <span class="chip dim">${esc(ep.model || "default")}</span> <span class="chip ${ep.hasApiKey ? "ok" : "dim"}">${ep.hasApiKey ? esc(ep.maskedKey) : esc(t("no key", "بدون مفتاح"))}</span></div>
            <div class="nt">${esc(ep.endpoint)}</div>
          </div>
          <button type="button" class="btn small danger" data-ai-rm-ep="${esc(ep.id)}">${esc(t("Remove", "إزالة"))}</button>
        </div>`).join("")}</div>` : ""}
        <div class="row2">
          <label class="f"><span>${esc(t("NAME", "الاسم"))}</span><input class="in" id="ai-ep-name" placeholder="OpenRouter / Local vLLM" value="${esc(aiState.epForm.name)}"></label>
          <label class="f"><span>${esc(t("ENDPOINT URL", "رابط نقطة النهاية"))}</span><input class="in" id="ai-ep-url" placeholder="https://api.example.com/v1" value="${esc(aiState.epForm.endpoint)}"></label>
        </div>
        <div class="row2">
          <label class="f"><span>${esc(t("MODEL", "النموذج"))}</span><input class="in" id="ai-ep-model" placeholder="gpt-4o-mini" value="${esc(aiState.epForm.model)}"></label>
          <label class="f"><span>${esc(t("API KEY (stored in secrets.bin, never config.json)", "مفتاح API (يُحفظ مشفّراً في secrets.bin)"))}</span><input class="in" id="ai-ep-key" type="password" autocomplete="off" placeholder="sk-..." value="${esc(aiState.epForm.apiKey)}"></label>
        </div>
        <div style="display:flex;justify-content:flex-end;gap:8px">
          <button type="button" class="btn primary small" id="ai-ep-add" ${aiState.savingEndpoint ? "disabled" : ""}>${esc(t("Save endpoint", "حفظ نقطة النهاية"))}</button>
        </div>
      </div>`;

    // What your AIs can do (MCP & Skills, names + descriptions only)
    const mcps = snap.mcpServers || [];
    const skills = snap.skills || [];
    const q = aiState.filterSkill.trim().toLowerCase();
    const filteredSkills = skills.filter((sk) => !q || `${sk.name} ${sk.description} ${sk.source}`.toLowerCase().includes(q));

    html += `<div class="setgroup">${esc(t("What your AIs can do (read-only names only — env & secrets never read)", "ما تستطيع أدوات الذكاء فعله (الأسماء فقط دون المتغيرات السرية)"))}</div>
      <div class="ai-box">
        <div class="ai-subhead"><b>${esc(t("MCP Servers", "خوادم MCP"))}</b> <span class="chip dim">${fmtNum(mcps.length)}</span></div>
        ${mcps.length ? `<div class="wiz-chips">${mcps.map((m) =>
          `<span class="wiz-pill"><b>${esc(m.name)}</b> <small>${esc(m.source)}${m.command ? ` · ${esc(m.command)}` : ""}</small></span>`
        ).join("")}</div>` : `<div class="hint">${esc(t("No MCP server names found in Claude, Codex, or Gemini configs.", "لم يتم العثور على خوادم MCP."))}</div>`}

        <div class="ai-subhead" style="margin-top:10px">
          <b>${esc(t("Installed Skills", "المهارات المثبّتة"))}</b> <span class="chip dim">${fmtNum(skills.length)}</span>
          <input class="in ai-skill-q" id="ai-skill-q" placeholder="${esc(t("Filter skills…", "تصفية المهارات…"))}" value="${esc(aiState.filterSkill)}">
        </div>
        ${filteredSkills.length ? `<div class="implist sc-list" style="margin-top:8px">${filteredSkills.slice(0, 80).map((sk) =>
          `<div class="improw">
            <div class="meta" style="min-width:0;flex:1">
              <div class="nm">${esc(sk.name)} <span class="chip dim">${esc(sk.source)}</span></div>
              ${sk.description ? `<div class="nt">${esc(sk.description)}</div>` : ""}
            </div>
          </div>`
        ).join("")}</div>` : `<div class="hint">${esc(t("No skills match.", "لا توجد مهارات مطابقة."))}</div>`}
      </div>`;

    html += `</section>`;
    return html;
  }

  function bind(root) {
    const refBtn = root.querySelector("#ai-refresh");
    if (refBtn) refBtn.onclick = () => refresh();

    root.querySelectorAll("[data-ai-ver]").forEach((b) => {
      b.onclick = () => {
        const id = b.dataset.aiVer;
        aiState.checkingId = id;
        EL.render();
        if (EL.PREVIEW) {
          setTimeout(() => {
            aiState.checkingId = "";
            const p = aiState.snapshot.providers.find((x) => x.id === id);
            if (p) p.version = "2.1.1 (preview)";
            EL.render();
          }, 120);
          return;
        }
        EL.mod("ai", "checkVersion", { id });
      };
    });

    const saveDefaults = () => {
      const def = (root.querySelector("#ai-def-ask") || {}).value || "ollama";
      const deep = (root.querySelector("#ai-deep-ask") || {}).value || "";
      const model = ((root.querySelector("#ai-local-model") || {}).value || "").trim() || "qwen2.5:14b-instruct";
      const wsRoot = ((root.querySelector("#ai-ws-root") || {}).value || "").trim();
      const s = EL.state.cfg.settings;
      s.askBackend = def;
      s.localModel = model;
      s.ai = s.ai || {};
      s.ai.defaultAsk = def;
      s.ai.deepAsk = deep;
      s.ai.workspaceRoot = wsRoot;
      if (!EL.PREVIEW) EL.mod("ai", "setDefaults", { defaultAsk: def, deepAsk: deep, localModel: model, workspaceRoot: wsRoot });
      EL.toast(t("AI defaults saved", "تم حفظ إعدادات الذكاء"));
    };

    const wsSave = root.querySelector("#ai-ws-save");
    if (wsSave) wsSave.onclick = saveDefaults;
    const defSel = root.querySelector("#ai-def-ask");
    if (defSel) defSel.onchange = saveDefaults;
    const deepSel = root.querySelector("#ai-deep-ask");
    if (deepSel) deepSel.onchange = saveDefaults;

    const epName = root.querySelector("#ai-ep-name");
    const epUrl = root.querySelector("#ai-ep-url");
    const epModel = root.querySelector("#ai-ep-model");
    const epKey = root.querySelector("#ai-ep-key");
    if (epName) epName.oninput = (e) => { aiState.epForm.name = e.target.value; };
    if (epUrl) epUrl.oninput = (e) => { aiState.epForm.endpoint = e.target.value; };
    if (epModel) epModel.oninput = (e) => { aiState.epForm.model = e.target.value; };
    if (epKey) epKey.oninput = (e) => { aiState.epForm.apiKey = e.target.value; };

    const addEp = root.querySelector("#ai-ep-add");
    if (addEp) addEp.onclick = () => {
      if (!aiState.epForm.endpoint.trim()) return EL.toast(t("Enter an endpoint URL.", "أدخل رابط نقطة النهاية."), true);
      aiState.savingEndpoint = true;
      EL.render();
      if (EL.PREVIEW) {
        aiState.savingEndpoint = false;
        aiState.snapshot.customEndpoints.push({
          id: "custom-" + Date.now(), name: aiState.epForm.name || "Custom", kind: "openai",
          endpoint: aiState.epForm.endpoint, model: aiState.epForm.model, hasApiKey: !!aiState.epForm.apiKey, maskedKey: "sk-••••demo",
        });
        aiState.epForm = { id: "", name: "", endpoint: "", model: "", apiKey: "" };
        EL.render();
        return;
      }
      EL.mod("ai", "saveEndpoint", {
        name: aiState.epForm.name,
        kind: "openai",
        endpoint: aiState.epForm.endpoint,
        model: aiState.epForm.model,
        apiKey: aiState.epForm.apiKey,
      });
    };

    root.querySelectorAll("[data-ai-rm-ep]").forEach((b) => {
      b.onclick = () => {
        if (!EL.PREVIEW) EL.mod("ai", "removeEndpoint", { id: b.dataset.aiRmEp });
      };
    });

    const skQ = root.querySelector("#ai-skill-q");
    if (skQ) skQ.oninput = (e) => {
      aiState.filterSkill = e.target.value;
      EL.render();
      const nf = EL.$("#ai-skill-q");
      if (nf) { nf.focus(); nf.setSelectionRange(nf.value.length, nf.value.length); }
    };
  }

  function onMessage(payload) {
    const data = payload && payload.data ? payload.data : payload;
    if (!data) return;

    if (data.event === "aiStatus") {
      aiState.loading = false;
      aiState.loaded = true;
      aiState.snapshot = data.snapshot || null;
      if (EL.state.view === "ai") EL.render();
      return;
    }

    if (data.event === "versionChecked") {
      aiState.checkingId = "";
      if (data.snapshot) aiState.snapshot = data.snapshot;
      if (data.ok) EL.toast(`${data.id}: ${data.version}`);
      else EL.toast(data.error || "Version check failed.", true);
      if (EL.state.view === "ai") EL.render();
      return;
    }

    if (data.event === "endpointSaved") {
      aiState.savingEndpoint = false;
      if (data.ok === false) { EL.toast(data.error || "Failed to save endpoint.", true); EL.render(); return; }
      aiState.epForm = { id: "", name: "", endpoint: "", model: "", apiKey: "" };
      if (data.snapshot) aiState.snapshot = data.snapshot;
      EL.toast(t("Endpoint saved securely", "تم حفظ نقطة النهاية بأمان"));
      if (EL.state.view === "ai") EL.render();
      return;
    }

    if (data.event === "endpointRemoved") {
      if (data.snapshot) aiState.snapshot = data.snapshot;
      EL.toast(t("Endpoint removed", "تمت إزالة نقطة النهاية"));
      if (EL.state.view === "ai") EL.render();
      return;
    }
  }

  EL.views.ai = { ensureStarted, refresh, render, bind, onMessage };
})();
