using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class OnboardClientTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _shimPath;

    public OnboardClientTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "el-onboard-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);

        var scriptPath = Path.Combine(_tempDir, "onboard-shim.mjs");
        File.WriteAllText(scriptPath, ShimScript, new UTF8Encoding(false));

        _shimPath = Path.Combine(_tempDir, "kinlink-onboard-shim.cmd");
        File.WriteAllText(_shimPath, $"@echo off\r\nnode \"{scriptPath}\" %*\r\n", Encoding.ASCII);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public async Task Questions_ReturnsEnAndArText()
    {
        var client = new OnboardClient(overrideExecutable: _shimPath);
        using var doc = await client.QuestionsAsync();
        var root = doc.RootElement;

        Assert.Equal(2, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(2, root.GetProperty("templateVersion").GetInt32());
        var questions = root.GetProperty("questions");
        Assert.True(questions.GetArrayLength() >= 2);
        foreach (var q in questions.EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("en").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("ar").GetString()));
        }
    }

    [Fact]
    public async Task Scan_MissingConfirm_ThrowsOnboardExceptionWithExitCode1()
    {
        var client = new OnboardClient(overrideExecutable: _shimPath);
        var scanRoot = Path.Combine(_tempDir, "workspace-scan");
        Directory.CreateDirectory(scanRoot);

        var ex = await Assert.ThrowsAsync<OnboardException>(() =>
            client.InvokeAsync(["scan", "--path", scanRoot], null, TimeSpan.FromSeconds(10)));

        Assert.Equal(1, ex.ExitCode);
        Assert.Contains("missing --confirm", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlanPreviewApplyRollback_RoundTripAndDeterministicDigest()
    {
        var client = new OnboardClient(overrideExecutable: _shimPath);
        var workRoot = Path.Combine(_tempDir, "ws");
        Directory.CreateDirectory(workRoot);

        var answersJson = JsonSerializer.Serialize(new
        {
            schemaVersion = 2,
            templateVersion = 2,
            language = "ar",
            ais = new[] { "claude", "local" },
            os = "windows",
            work = new[] { "coding" },
            experience = "some",
            subscriptions = new[] { "local" },
            budget = "balanced",
            privacy = "local",
            notification = "inbox",
            root = workRoot,
        });

        using var planDoc1 = await client.PlanAsync(answersJson);
        using var planDoc2 = await client.PlanAsync(answersJson);

        var digest1 = planDoc1.RootElement.GetProperty("digest").GetString();
        var digest2 = planDoc2.RootElement.GetProperty("digest").GetString();
        Assert.False(string.IsNullOrWhiteSpace(digest1));
        Assert.Equal(digest1, digest2);

        var planRaw = planDoc1.RootElement.GetRawText();
        using var previewDoc = await client.PreviewAsync(planRaw);
        Assert.True(previewDoc.RootElement.GetProperty("valid").GetBoolean());

        using var applyDoc = await client.ApplyAsync(planRaw);
        Assert.Equal(digest1, applyDoc.RootElement.GetProperty("rollbackId").GetString());
        Assert.True(File.Exists(Path.Combine(workRoot, "README.md")));
        Assert.True(File.Exists(Path.Combine(workRoot, "AGENTS.md")));

        using var rollbackDoc = await client.RollbackAsync(planRaw);
        Assert.True(rollbackDoc.RootElement.GetProperty("rolledBack").GetInt32() >= 2);
        Assert.False(File.Exists(Path.Combine(workRoot, "README.md")));
        Assert.False(File.Exists(Path.Combine(workRoot, "AGENTS.md")));
    }

    [Fact]
    public async Task Preview_ModifiedPlan_IsRejected()
    {
        var client = new OnboardClient(overrideExecutable: _shimPath);
        var workRoot = Path.Combine(_tempDir, "ws-tamper");
        Directory.CreateDirectory(workRoot);

        var answersJson = JsonSerializer.Serialize(new
        {
            schemaVersion = 2,
            templateVersion = 2,
            language = "en",
            root = workRoot,
        });

        using var planDoc = await client.PlanAsync(answersJson);
        var tamperedPlan = planDoc.RootElement.GetRawText().Replace("\"digest\":\"", "\"digest\":\"tampered-");

        var ex = await Assert.ThrowsAsync<OnboardException>(() => client.PreviewAsync(tamperedPlan));
        Assert.Equal(1, ex.ExitCode);
        Assert.Contains("digest mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Invoke_StdoutExceeds4MiB_ThrowsOnboardException()
    {
        var client = new OnboardClient(overrideExecutable: _shimPath);
        var ex = await Assert.ThrowsAsync<OnboardException>(() =>
            client.InvokeAsync(["oversize"], null, TimeSpan.FromSeconds(15)));

        Assert.Contains("4 MiB", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BundledBinary_RequiresMatchingSha256()
    {
        using var pc = new FakePc();   // Kinlink may be installed on the PC that runs the tests
        var toolsDir = Path.Combine(_tempDir, "tools");
        Directory.CreateDirectory(toolsDir);
        var exePath = Path.Combine(toolsDir, "kinlink-onboard.exe");
        var shaPath = Path.Combine(toolsDir, "kinlink-onboard.sha256");
        var payload = Encoding.UTF8.GetBytes("fake-onboard-binary");
        File.WriteAllBytes(exePath, payload);

        var client = new OnboardClient(toolsDir: toolsDir);

        // Missing .sha256 file -> refused
        var missingSha = client.Detect();
        Assert.False(missingSha.Available);
        Assert.Contains("kinlink-onboard.sha256", missingSha.Message, StringComparison.OrdinalIgnoreCase);

        // Wrong .sha256 -> refused
        File.WriteAllText(shaPath, new string('0', 64));
        var wrongSha = client.Detect();
        Assert.False(wrongSha.Available);
        Assert.Contains("SHA-256", wrongSha.Message, StringComparison.OrdinalIgnoreCase);

        // Matching .sha256 -> accepted
        var actualHex = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        File.WriteAllText(shaPath, actualHex + "  kinlink-onboard.exe\n");
        var validSha = client.Detect();
        Assert.True(validSha.Available);
        Assert.Equal("bundled", validSha.Kind);
        Assert.False(validSha.RequiresOnboardSubcommand);
    }

    private const string ShimScript = """
import fs from "node:fs";
import path from "node:path";
import crypto from "node:crypto";

const args = process.argv.slice(2);
const fail = (msg) => {
  process.stdout.write(JSON.stringify({ error: msg }));
  process.exit(1);
};
const readStdin = () => fs.readFileSync(0, "utf8");
const computeDigest = (answers, files) =>
  crypto.createHash("sha256").update(JSON.stringify({ answers, files })).digest("hex");

if (args[0] === "questions") {
  process.stdout.write(JSON.stringify({
    schemaVersion: 2,
    templateVersion: 2,
    questions: [
      { id: "language", en: "Which language?", ar: "ما لغتك؟", choices: ["en", "ar"], multiple: false, required: true },
      { id: "budget", en: "How should usage be managed?", ar: "كيف تريد إدارة الاستهلاك؟", choices: ["strict", "balanced", "unlimited"], multiple: false, required: true }
    ]
  }));
} else if (args[0] === "scan") {
  if (!args.includes("--confirm")) fail("invalid onboard command or missing --confirm");
  const idx = args.indexOf("--path");
  const root = idx >= 0 ? args[idx + 1] : "";
  if (!root || !fs.existsSync(root)) fail("missing root");
  process.stdout.write(JSON.stringify({ schemaVersion: 1, findings: [], limitReached: false }));
} else if (args[0] === "plan") {
  const answers = JSON.parse(readStdin());
  const files = {
    "README.md": `# Workspace (${answers.language || "en"})\n`,
    "AGENTS.md": "# Shared Rules\n"
  };
  const digest = computeDigest(answers, files);
  process.stdout.write(JSON.stringify({ schemaVersion: 2, answers, files, conflicts: [], digest }));
} else if (args[0] === "preview") {
  const plan = JSON.parse(readStdin());
  const expected = computeDigest(plan.answers, plan.files);
  if (plan.digest !== expected) fail("plan digest mismatch");
  process.stdout.write(JSON.stringify({ valid: true, digest: expected, fileCount: Object.keys(plan.files).length }));
} else if (args[0] === "apply") {
  if (!args.includes("--confirm")) fail("missing --confirm");
  const plan = JSON.parse(readStdin());
  const expected = computeDigest(plan.answers, plan.files);
  if (plan.digest !== expected) fail("plan digest mismatch");
  const root = plan.answers.root;
  const created = [];
  for (const [rel, content] of Object.entries(plan.files)) {
    const dest = path.join(root, rel);
    fs.writeFileSync(dest, content, "utf8");
    created.push(rel);
  }
  process.stdout.write(JSON.stringify({ rollbackId: expected, created }));
} else if (args[0] === "rollback") {
  if (!args.includes("--confirm")) fail("missing --confirm");
  const plan = JSON.parse(readStdin());
  const root = plan.answers.root;
  let rolledBack = 0;
  for (const rel of Object.keys(plan.files)) {
    const dest = path.join(root, rel);
    if (fs.existsSync(dest)) {
      fs.unlinkSync(dest);
      rolledBack++;
    }
  }
  process.stdout.write(JSON.stringify({ rolledBack }));
} else if (args[0] === "oversize") {
  process.stdout.write("x".repeat(4 * 1024 * 1024 + 512));
} else {
  fail("invalid onboard command or missing --confirm");
}
""";
}
