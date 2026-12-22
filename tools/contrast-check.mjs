import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const require = createRequire(import.meta.url);
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const themes = require(path.join(__dirname, "..", "ui", "themes.js"));

const MIN_AA = 4.5;
const failures = [];
const rows = [];

for (const presetId of Object.keys(themes.PRESETS)) {
  const resolved = themes.resolveTheme({ theme: { preset: presetId } });
  const v = resolved.vars;

  const checks = [
    ["text / bg", v.text, v.bg],
    ["text / bgMain", v.text, v.bgMain],
    ["text / panel", v.text, v.panel],
    ["text / active", v.text, v.active],
    ["muted / bg", v.muted, v.bg],
    ["muted / bgMain", v.muted, v.bgMain],
    ["muted / panel", v.muted, v.panel],
    ["muted / active", v.muted, v.active],
    ["muted2 / bg", v.muted2, v.bg],
    ["muted2 / panel", v.muted2, v.panel],
    ["accentText / bg", resolved.accentTextHex, v.bg],
    ["accentText / panel", resolved.accentTextHex, v.panel],
    ["accentText / active", resolved.accentTextHex, v.active],
    ["onAccent / accent", resolved.onAccentHex, resolved.accentHex],
    ["ok / panel", v.ok, v.panel],
    ["danger / panel", v.danger, v.panel],
  ];

  let minRatio = Infinity;
  for (const [label, fg, bg] of checks) {
    const ratio = themes.contrastRatio(fg, bg);
    if (ratio < minRatio) minRatio = ratio;
    const pass = ratio >= MIN_AA;
    rows.push({ presetId, label, fg, bg, ratio: Number(ratio.toFixed(2)), pass });
    if (!pass) {
      failures.push(`${presetId} [${label}] ${fg} on ${bg} = ${ratio.toFixed(2)}:1 (< ${MIN_AA}:1)`);
    }
  }

  console.log(`${presetId.padEnd(16)} min=${minRatio.toFixed(2)}:1  accent=${resolved.accentHex}  accentText=${resolved.accentTextHex}  onAccent=${resolved.onAccentHex}`);
}

if (failures.length > 0) {
  console.error("\nCONTRAST CHECK FAILED:");
  for (const f of failures) console.error("  " + f);
  process.exit(1);
}

console.log(`\nOK: All ${rows.length} text/background contrast checks across ${Object.keys(themes.PRESETS).length} presets passed (>= ${MIN_AA}:1).`);
process.exit(0);
