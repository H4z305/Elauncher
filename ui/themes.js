(function (root) {
  "use strict";

  const ACCENTS = {
    amber: "#e8a23a",
    cyan: "#3ac7e8",
    violet: "#a78bfa",
    green: "#5fd38d",
    rose: "#f06a8a",
    sand: "#e9e6df",
  };

  const PRESETS = {
    "amber-terminal": {
      id: "amber-terminal",
      name: "Amber Terminal",
      nameAr: "طرفية العنبر",
      scheme: "dark",
      defaultAccent: "amber",
      vars: {
        bg: "#0a0b0d",
        bgMain: "#0d0f12",
        panel: "#121419",
        panel2: "#0f1115",
        hover: "#181b22",
        active: "#1c212b",
        border: "#22262f",
        border2: "#2c313c",
        text: "#e9e6df",
        muted: "#a4a9b5",
        muted2: "#878d99",
        ok: "#5fd38d",
        danger: "#ef756b",
      },
    },
    graphite: {
      id: "graphite",
      name: "Graphite",
      nameAr: "غرافيت",
      scheme: "dark",
      defaultAccent: "cyan",
      vars: {
        bg: "#0e1014",
        bgMain: "#12151b",
        panel: "#171b22",
        panel2: "#14171e",
        hover: "#1e232d",
        active: "#232a36",
        border: "#2a303c",
        border2: "#363e4d",
        text: "#eef1f6",
        muted: "#a6aebd",
        muted2: "#8e97a8",
        ok: "#5fd38d",
        danger: "#f0786e",
      },
    },
    paper: {
      id: "paper",
      name: "Paper (light)",
      nameAr: "ورقي (فاتح)",
      scheme: "light",
      defaultAccentHex: "#8c4c00",
      defaultAccent: "amber",
      vars: {
        bg: "#f4f1ea",
        bgMain: "#faf8f3",
        panel: "#ffffff",
        panel2: "#f6f3ec",
        hover: "#ece7dc",
        active: "#e4ddcf",
        border: "#d8d1c2",
        border2: "#b5ab96",
        text: "#1c1b18",
        muted: "#4e493f",
        muted2: "#5b554a",
        ok: "#136b3f",
        danger: "#b42318",
      },
    },
    "high-contrast": {
      id: "high-contrast",
      name: "High contrast",
      nameAr: "تباين عالٍ",
      scheme: "dark",
      defaultAccentHex: "#ffd166",
      defaultAccent: "amber",
      vars: {
        bg: "#000000",
        bgMain: "#000000",
        panel: "#0a0a0a",
        panel2: "#050505",
        hover: "#1a1a1a",
        active: "#242424",
        border: "#8a8a8a",
        border2: "#b5b5b5",
        text: "#ffffff",
        muted: "#e0e0e0",
        muted2: "#c2c2c2",
        ok: "#6ff0a2",
        danger: "#ff8078",
      },
    },
  };

  function parseHex(hex) {
    const clean = String(hex || "").trim().replace(/^#/, "");
    if (!/^[0-9a-fA-F]{6}$/.test(clean)) return null;
    return [
      parseInt(clean.slice(0, 2), 16),
      parseInt(clean.slice(2, 4), 16),
      parseInt(clean.slice(4, 6), 16),
    ];
  }

  function toHex(rgb) {
    return "#" + rgb.map((v) => Math.max(0, Math.min(255, Math.round(v))).toString(16).padStart(2, "0")).join("");
  }

  function relativeLuminance(rgb) {
    const lin = rgb.map((c) => {
      const s = c / 255;
      return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
    });
    return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2];
  }

  function contrastRatio(c1, c2) {
    const rgb1 = Array.isArray(c1) ? c1 : parseHex(c1);
    const rgb2 = Array.isArray(c2) ? c2 : parseHex(c2);
    if (!rgb1 || !rgb2) return 0;
    const l1 = relativeLuminance(rgb1);
    const l2 = relativeLuminance(rgb2);
    const hi = Math.max(l1, l2);
    const lo = Math.min(l1, l2);
    return (hi + 0.05) / (lo + 0.05);
  }

  function pickOnAccent(accentHex) {
    const dark = "#11100c";
    const light = "#ffffff";
    return contrastRatio(accentHex, dark) >= contrastRatio(accentHex, light) ? dark : light;
  }

  function adjustAccentForSurface(accentHex, surfaceHex, scheme) {
    let rgb = parseHex(accentHex);
    if (!rgb) return accentHex;
    if (contrastRatio(rgb, surfaceHex) >= 4.6) return toHex(rgb);

    // Lighten on dark themes, darken on light themes until >= 4.6:1
    const target = scheme === "light" ? [0, 0, 0] : [255, 255, 255];
    for (let step = 1; step <= 40; step++) {
      const t = step / 40;
      const mixed = rgb.map((c, i) => Math.round(c + (target[i] - c) * t));
      if (contrastRatio(mixed, surfaceHex) >= 4.6) return toHex(mixed);
    }
    return scheme === "light" ? "#4a2800" : "#ffffff";
  }

  function resolveTheme(settings) {
    const s = settings || {};
    const t = s.theme || {};
    const presetId = PRESETS[t.preset] ? t.preset : "amber-terminal";
    const preset = PRESETS[presetId];

    let accentHex = parseHex(t.accentHex) ? toHex(parseHex(t.accentHex)) : "";
    if (!accentHex) {
      if (s.accent && ACCENTS[s.accent]) accentHex = ACCENTS[s.accent];
      else if (preset.defaultAccentHex) accentHex = preset.defaultAccentHex;
      else accentHex = ACCENTS[preset.defaultAccent] || ACCENTS.amber;
    }

    // In paper light mode, if the user didn't pick a custom accent hex, use a high-contrast preset accent when default amber is selected
    if (presetId === "paper" && !parseHex(t.accentHex) && (!s.accent || s.accent === "amber")) {
      accentHex = preset.defaultAccentHex;
    }
    if (presetId === "high-contrast" && !parseHex(t.accentHex) && (!s.accent || s.accent === "amber")) {
      accentHex = preset.defaultAccentHex;
    }

    const accentRgb = parseHex(accentHex) || [232, 162, 58];
    const accentTextHex = adjustAccentForSurface(accentHex, preset.vars.active, preset.scheme);
    const onAccentHex = pickOnAccent(accentHex);

    const backdrop = t.backdrop || s.backdrop || "mica";
    const density = t.density || (s.compact ? "compact" : "cozy");
    const scale = Math.max(0.8, Math.min(1.75, Number(t.scale) || 1.25));
    const radius = Math.max(0, Math.min(24, Number.isFinite(Number(t.radius)) ? Number(t.radius) : 12));

    const r = s.rail || {};
    const railStyle = r.style === "pills" || r.style === "minimal" ? r.style : "flat";
    const railWidth = Math.max(156, Math.min(260, Number(r.width) || 196));
    const railCounts = r.showCounts !== false;
    const railCompact = !!r.compact;

    return {
      presetId,
      preset,
      scheme: preset.scheme,
      vars: preset.vars,
      accentHex,
      accentRgb,
      accentTextHex,
      onAccentHex,
      backdrop,
      density,
      railStyle,
      railWidth,
      railCounts,
      railCompact,
      uiFont: String(t.uiFont || "").trim(),
      monoFont: String(t.monoFont || "").trim(),
      scale,
      radius,
    };
  }

  function applyTheme(settings, opts) {
    if (typeof document === "undefined") return resolveTheme(settings);
    const resolved = resolveTheme(settings);
    const docEl = document.documentElement;
    const isPreview = opts && opts.preview;

    docEl.dataset.theme = resolved.presetId;
    docEl.dataset.scheme = resolved.scheme;
    docEl.dataset.density = resolved.density;
    docEl.dataset.railStyle = resolved.railStyle;
    docEl.dataset.railCounts = resolved.railCounts ? "on" : "off";
    docEl.dataset.railCompact = resolved.railCompact ? "on" : "off";
    docEl.style.colorScheme = resolved.scheme;
    docEl.style.setProperty("--rail-w", `${resolved.railWidth}px`);

    const v = resolved.vars;
    docEl.style.setProperty("--bg", v.bg);
    docEl.style.setProperty("--bg-main", v.bgMain);
    docEl.style.setProperty("--panel", v.panel);
    docEl.style.setProperty("--panel-2", v.panel2);
    docEl.style.setProperty("--hover", v.hover);
    docEl.style.setProperty("--active", v.active);
    docEl.style.setProperty("--border", v.border);
    docEl.style.setProperty("--border-2", v.border2);
    docEl.style.setProperty("--text", v.text);
    docEl.style.setProperty("--muted", v.muted);
    docEl.style.setProperty("--muted-2", v.muted2);
    docEl.style.setProperty("--ok", v.ok);
    docEl.style.setProperty("--danger", v.danger);

    docEl.style.setProperty("--accent-rgb", resolved.accentRgb.join(", "));
    docEl.style.setProperty("--accent-text", resolved.accentTextHex);
    docEl.style.setProperty("--on-accent", resolved.onAccentHex);
    // The app enlarges the whole page, see MainWindow.ApplyZoom. A plain browser has no such setting, so only the text grows there.
    docEl.style.setProperty("--ui-scale", String(isPreview ? resolved.scale : 1));
    docEl.style.setProperty("--radius", `${resolved.radius}px`);

    if (resolved.uiFont) {
      docEl.style.setProperty("--sans", `${resolved.uiFont}, "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif`);
    } else {
      docEl.style.removeProperty("--sans");
    }
    if (resolved.monoFont) {
      docEl.style.setProperty("--mono", `${resolved.monoFont}, "Cascadia Code", "Cascadia Mono", Consolas, monospace`);
    } else {
      docEl.style.removeProperty("--mono");
    }

    docEl.classList.toggle("glass", !isPreview && resolved.backdrop !== "solid");
    return resolved;
  }

  const api = {
    ACCENTS,
    PRESETS,
    parseHex,
    toHex,
    relativeLuminance,
    contrastRatio,
    pickOnAccent,
    adjustAccentForSurface,
    resolveTheme,
    applyTheme,
  };

  if (typeof module !== "undefined" && module.exports) {
    module.exports = api;
  } else {
    const EL = (root.EL = root.EL || { views: {}, settings: {} });
    EL.themes = api;
  }
})(typeof window !== "undefined" ? window : globalThis);
