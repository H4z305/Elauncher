// Stand-in for Kinlink's kl.exe. It needs no daemon and touches only the folders it is given.
//   --home DIR <command>   prints what DIR/stub.json holds for that command and logs the call in DIR/calls.log
//   onboard <verb> ...     behaves like the real engine: same shapes, same refusals (questions are a real capture)
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const args = process.argv.slice(2);
const here = path.dirname(fileURLToPath(import.meta.url));

function finish(code, out, err = "") {
  if (out) fs.writeSync(1, out + "\n");
  if (err) fs.writeSync(2, err + "\n");
  process.exit(code);
}

if (args[0] === "--home") {
  const [, home, command] = args;
  fs.appendFileSync(path.join(home, "calls.log"), command + "\n");
  const replies = JSON.parse(fs.readFileSync(path.join(home, "stub.json"), "utf8"));
  const reply = replies[command];
  if (replies.error) finish(1, "", "Error: " + replies.error);
  if (reply === undefined) finish(1, "", "Error: window only");
  if (reply && reply.fill) finish(0, "x".repeat(reply.fill));
  finish(0, typeof reply === "string" ? reply : JSON.stringify(reply));
}

const refuse = (error) => finish(1, JSON.stringify({ error }), "Error: onboard failed");
const questions = JSON.parse(fs.readFileSync(path.join(here, "onboard-questions.json"), "utf8"));
const input = () => JSON.parse(fs.readFileSync(0, "utf8"));
// Like the engine, this ignores key order: WebView2 hands objects back with sorted keys.
const sorted = (_, v) => (v && typeof v === "object" && !Array.isArray(v) ? Object.fromEntries(Object.entries(v).sort(([x], [y]) => (x < y ? -1 : 1))) : v);
const digest = (plan) => crypto.createHash("sha256").update(JSON.stringify([plan.answers, plan.files], sorted)).digest("hex");
const after = (flag) => args[args.indexOf(flag) + 1];

function check(a) {
  if (a.schemaVersion !== 2 || a.templateVersion !== 2) refuse("unsupported version");
  for (const x of questions.texts) {
    const chosen = (a[x.when.id] || []).includes(x.when.value);
    if (chosen && a[x.id] === undefined) refuse(`${x.id}: text required`);
    if (!chosen && a[x.id]) refuse(`${x.id}: no matching choice`);
  }
  const known = ["schemaVersion", "templateVersion", "root", "dailyLimit", ...questions.questions.map((q) => q.id), ...questions.texts.map((x) => x.id)];
  if (Object.keys(a).some((k) => !known.includes(k))) refuse("unknown field");
  for (const q of questions.questions) {
    if (q.required === false && a[q.id] === undefined) continue;
    const ok = q.multiple
      ? Array.isArray(a[q.id]) && a[q.id].length > 0 && a[q.id].every((v) => q.choices.includes(v))
      : q.choices.includes(a[q.id]);
    if (!ok) refuse(`invalid ${q.id}`);
  }
  if (a.budget === "strict" && a.dailyLimit === undefined) refuse("strict requires dailyLimit");
  if (a.dailyLimit !== undefined && (!Number.isInteger(a.dailyLimit) || a.dailyLimit < 1 || a.budget === "unlimited")) refuse("invalid dailyLimit");
  if (!path.isAbsolute(a.root || "")) refuse("choose an absolute local folder");
  if (!fs.existsSync(path.dirname(a.root))) refuse("choose an existing parent directory");
}

function makePlan(answers) {
  check(answers);
  const names = ["AGENTS.md", "CLAUDE.md", "README.md", "RULES.md", "memory/README.md", "skills/index.md"];
  if (answers.layout !== "projects") {
    ["brief", ...answers.work.map((w) => (w === "other" ? "custom" : w)), "review", "deliver"]
      .forEach((s, i) => names.push(`stages/0${i + 1}-${s}/CONTEXT.md`));
  }
  const files = {}, conflicts = [], directories = new Set();
  for (const name of answers.workspace === "keep" ? [] : names) {
    const content = `# ${name}\n`, file = path.join(answers.root, name);
    const before = fs.existsSync(file) ? fs.readFileSync(file, "utf8") : null;
    const action = before === null ? "create" : before === content ? "unchanged" : "skip";
    if (action === "skip") conflicts.push(name);
    files[name] = { action, before: before === null ? "absent" : "present", content };
    for (let d = path.posix.dirname(name); d !== "."; d = path.posix.dirname(d))
      if (!fs.existsSync(path.join(answers.root, d))) directories.add(d);
  }
  const plan = { schemaVersion: 2, templateVersion: 2, answers, directories: [...directories].sort(), files, conflicts };
  plan.digest = plan.planId = digest(plan);
  return plan;
}

function health(root, fix) {
  if (!fs.existsSync(root)) refuse("choose an existing workspace");
  const index = path.join(root, "memory", "README.md");
  const created = [];
  if (fix && !fs.existsSync(index)) {
    fs.mkdirSync(path.dirname(index), { recursive: true });
    fs.writeFileSync(index, "# memory/README.md\n");
    created.push("memory/README.md");
  }
  const issues = fs.existsSync(index) ? [] : [
    { category: "structure", check: "structure", path: "memory", fix: "Create this directory.", auto: true },
    { category: "links", check: "links", path: "README.md", fix: "Repair the missing or out-of-scope relative link.", auto: false },
  ];
  return { schemaVersion: 2, score: issues.length ? 80 : 100, categories: {}, max: {}, layout: "pipeline", issues, created, partial: false };
}

const verb = args[1];
const confirmed = args.includes("--confirm");
if (args[0] !== "onboard") finish(1, "", "Error: expected --home DIR");
if (verb === "questions") finish(0, JSON.stringify(questions));
if (verb === "plan") finish(0, JSON.stringify(makePlan(input())));
if (verb === "health" && (confirmed || !args.includes("--fix"))) finish(0, JSON.stringify(health(after("--path"), confirmed)));
if (verb === "scan" && confirmed) {
  if (!fs.existsSync(after("--path"))) refuse("visible directory required");
  finish(0, JSON.stringify({ schemaVersion: 1, findings: [{ path: "app", reason: "project candidate", selected: false }], limitReached: false }));
}
if ((verb === "apply" || verb === "rollback") && confirmed) {
  const plan = input();
  if (plan.digest !== digest(plan)) refuse("stale or modified plan");
  const mine = Object.entries(plan.files).filter(([, f]) => f.action === "create");
  if (verb === "apply") {
    if (plan.answers.workspace === "preview") refuse("preview only");
    for (const [name, f] of mine) {
      fs.mkdirSync(path.dirname(path.join(plan.answers.root, name)), { recursive: true });
      fs.writeFileSync(path.join(plan.answers.root, name), f.content);
    }
    finish(0, JSON.stringify({ created: mine.map(([n]) => n), skipped: plan.conflicts, rollbackId: mine.length ? plan.digest : null }));
  }
  const removed = [], preserved = [];
  for (const [name, f] of mine) {
    const file = path.join(plan.answers.root, name);
    if (fs.existsSync(file) && fs.readFileSync(file, "utf8") === f.content) { fs.rmSync(file); removed.push(name); } else preserved.push(name);
  }
  finish(0, JSON.stringify({ removed, preserved }));
}
refuse("invalid onboard command or missing --confirm");
