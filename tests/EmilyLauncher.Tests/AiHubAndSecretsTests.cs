using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Ai.Providers;
using EmilyLauncher.Modules.Kinlink;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class AiHubAndSecretsTests
{
    [Fact]
    public void Secrets_DpapiRoundTrip_EncryptsAndDeletesCleanly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "el-secrets-" + Guid.NewGuid().ToString("N")[..8]);
        var secretsPath = Path.Combine(dir, "secrets.bin");
        try
        {
            const string rawSecret = "sk-test-9876543210-supersecret";
            Secrets.Set("ai:custom-openai", rawSecret, secretsPath);

            Assert.True(File.Exists(secretsPath));
            Assert.True(Secrets.Has("ai:custom-openai", secretsPath));
            Assert.Equal(rawSecret, Secrets.Get("ai:custom-openai", secretsPath));
            Assert.Equal("sk-••••cret", Secrets.Mask(rawSecret));

            // Encrypted file on disk must never contain the plaintext API key
            var rawBytes = File.ReadAllBytes(secretsPath);
            var rawText = Encoding.UTF8.GetString(rawBytes);
            Assert.DoesNotContain(rawSecret, rawText, StringComparison.Ordinal);

            Assert.True(Secrets.Delete("ai:custom-openai", secretsPath));
            Assert.False(Secrets.Has("ai:custom-openai", secretsPath));
            Assert.Null(Secrets.Get("ai:custom-openai", secretsPath));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void McpParser_ReadsNamesAndCommandBasenamesOnly_IgnoresEnvArgsAndSecrets()
    {
        var home = Path.Combine(Path.GetTempPath(), "el-mcp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(home, ".codex"));
        Directory.CreateDirectory(Path.Combine(home, ".gemini"));
        Directory.CreateDirectory(Path.Combine(home, ".claude", "skills", "demo-skill"));

        try
        {
            File.WriteAllText(Path.Combine(home, ".claude.json"), """
            {
              "mcpServers": {
                "filesystem": {
                  "command": "C:\\Tools\\node\\npx.cmd",
                  "args": ["-y", "@modelcontextprotocol/server-filesystem", "--token=ghp_supersecret12345"],
                  "env": {
                    "GITHUB_TOKEN": "ghp_supersecret12345",
                    "API_KEY": "sk-proj-secretvalue999"
                  }
                },
                "api_key_leak": {
                  "command": "node",
                  "env": { "FOO": "bar" }
                }
              }
            }
            """);

            File.WriteAllText(Path.Combine(home, ".codex", "config.toml"), """
            model = "gpt-5"

            [mcp_servers.context7]
            command = "C:\\Program Files\\nodejs\\npx.cmd"
            args = ["-y", "@upstash/context7-mcp", "--api-key", "ctx7_secret_token"]
            bearer_token_env_var = "CTX7_SECRET"

            [mcp_servers.context7.env]
            OPENAI_API_KEY = "sk-never-read-this"

            [mcp_servers."my-docs"]
            command = "uvx"
            """);

            File.WriteAllText(Path.Combine(home, ".gemini", "settings.json"), """
            {
              "mcpServers": {
                "playwright": {
                  "command": "npx",
                  "args": ["@playwright/mcp", "--secret", "pw_secret_val"],
                  "env": { "PW_AUTH": "very-secret-auth" }
                }
              }
            }
            """);

            File.WriteAllText(Path.Combine(home, ".claude", "skills", "demo-skill", "SKILL.md"), """
            ---
            name: demo-skill
            description: Helps inspect project structure safely.
            ---
            Body text that should not matter if over 1KB.
            """);

            var mcps = AiHub.ReadMcpInventory(home);
            Assert.Equal(4, mcps.Count);
            Assert.Contains(mcps, m => m.Source == "claude" && m.Name == "filesystem" && m.Command == "npx.cmd");
            Assert.Contains(mcps, m => m.Source == "codex" && m.Name == "context7" && m.Command == "npx.cmd");
            Assert.Contains(mcps, m => m.Source == "codex" && m.Name == "my-docs" && m.Command == "uvx");
            Assert.Contains(mcps, m => m.Source == "gemini" && m.Name == "playwright" && m.Command == "npx");

            // Secret-named server must be dropped and no secret/env/arg strings may appear anywhere
            Assert.DoesNotContain(mcps, m => m.Name.Contains("api_key", StringComparison.OrdinalIgnoreCase));
            var serialized = string.Join(" | ", mcps);
            Assert.DoesNotContain("ghp_supersecret", serialized);
            Assert.DoesNotContain("sk-proj-secret", serialized);
            Assert.DoesNotContain("ctx7_secret_token", serialized);
            Assert.DoesNotContain("sk-never-read-this", serialized);
            Assert.DoesNotContain("very-secret-auth", serialized);
            Assert.DoesNotContain("Program Files", serialized);

            var skills = AiHub.ReadSkillsInventory(home);
            var sk = Assert.Single(skills);
            Assert.Equal("claude", sk.Source);
            Assert.Equal("demo-skill", sk.Name);
            Assert.Equal("Helps inspect project structure safely.", sk.Description);
        }
        finally
        {
            try { Directory.Delete(home, true); } catch { }
        }
    }

    [Fact]
    public async Task CliProvider_RefusesWhenReadOnlyFlagsMissingOrUnsupported()
    {
        bool executed = false;
        Task<string> FakeExec(string exe, string[] args, string cwd, string prompt, CancellationToken ct)
        {
            executed = true;
            return Task.FromResult("should never run");
        }

        // 1) Unknown / unsupported CLI (orca has SupportsReadOnly=false)
        var unsupported = new CliProvider("orca", "orca.exe", () => null, execRunner: FakeExec);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unsupported.AskAsync("hello", null, CancellationToken.None));
        Assert.False(executed);

        // 2) Known CLI whose --help output does NOT prove required read-only flags
        var missingFlags = new CliProvider(
            "claude",
            "claude.exe",
            () => null,
            helpProbe: (_, _, _) => Task.FromResult("Usage: claude [options]\n  --version  show version"),
            execRunner: FakeExec);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => missingFlags.AskAsync("hello", null, CancellationToken.None));
        Assert.Contains("read-only", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(executed);

        // 3) Known CLI whose --help proves all required read-only flags -> succeeds with configured cwd
        string capturedCwd = "";
        string[] capturedArgs = [];
        var wsDir = Path.Combine(Path.GetTempPath(), "el-cli-ws-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(wsDir);
        try
        {
            var verified = new CliProvider(
                "codex",
                "codex.cmd",
                () => wsDir,
                helpProbe: (_, _, _) => Task.FromResult("Usage: codex exec\n  -s, --sandbox <read-only>\n  --ephemeral"),
                execRunner: (_, args, cwd, prompt, _) =>
                {
                    capturedArgs = args;
                    capturedCwd = cwd;
                    return Task.FromResult("ok: " + prompt);
                });

            var reply = await verified.AskAsync("summarize", null, CancellationToken.None);
            Assert.Equal("ok: summarize", reply);
            Assert.Equal(wsDir, capturedCwd);
            Assert.Contains("read-only", capturedArgs);
            Assert.Contains("--ephemeral", capturedArgs);
        }
        finally
        {
            try { Directory.Delete(wsDir, true); } catch { }
        }
    }

    [Fact]
    public async Task KinlinkModule_WhenAbsent_StaysCleanOffWithoutErrors()
    {
        var emptyHome = Path.Combine(Path.GetTempPath(), "el-kl-absent-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(emptyHome);
        bool ranCommand = false;
        bool loggedError = false;

        try
        {
            var mod = new KinlinkModule(
                homeOverride: () => emptyHome,
                klOverride: _ => null,
                commandRunner: (_, _, _, _) =>
                {
                    ranCommand = true;
                    return Task.FromResult((0, "{}", ""));
                });

            Assert.False(mod.DefaultEnabled);
            Assert.False(mod.IsInstalled(new Config()));

            var ctx = new ModuleContext(() => new Config(), () => { }, (_, _) => { }, (_, ex) => { if (ex is not null) loggedError = true; });
            await mod.StartAsync(ctx, CancellationToken.None);
            var snap = await mod.PollAsync(new Config(), CancellationToken.None);

            Assert.False(snap.Available);
            Assert.False(snap.Active);
            Assert.Equal("off", snap.Availability);
            Assert.Equal("", snap.Error);
            Assert.False(ranCommand);
            Assert.False(loggedError);
        }
        finally
        {
            try { Directory.Delete(emptyHome, true); } catch { }
        }
    }

    [Fact]
    public async Task KinlinkModule_FallsBackToV1CleanlyOnTileInvalidCommand()
    {
        var fakeHome = Path.Combine(Path.GetTempPath(), "el-kl-v1-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(fakeHome);
        File.WriteAllText(Path.Combine(fakeHome, "pipe"), "token");
        int tileCalls = 0;

        try
        {
            var mod = new KinlinkModule(
                homeOverride: () => fakeHome,
                klOverride: _ => @"C:\fake\kl.exe",
                commandRunner: (_, args, _, _) =>
                {
                    var sub = args.Length > 2 ? args[2] : "";
                    if (sub == "status")
                        return Task.FromResult((0, "{\"availability\":\"online\",\"connections\":3,\"port\":47221,\"relay\":true}", ""));
                    if (sub == "preview")
                        return Task.FromResult((0, "{\"count\":2}", ""));
                    if (sub == "tile")
                    {
                        tileCalls++;
                        return Task.FromResult((1, "", "error: invalid command 'tile'"));
                    }
                    return Task.FromResult((1, "", "unknown"));
                });

            Assert.True(mod.IsInstalled(new Config()));
            var snap1 = await mod.PollAsync(new Config(), CancellationToken.None);
            Assert.True(snap1.Available);
            Assert.True(snap1.Active);
            Assert.Equal("online", snap1.Availability);
            Assert.Equal(3, snap1.Connections);
            Assert.Equal(2, snap1.HeldCount);
            Assert.False(snap1.SupportsV2);

            // Second poll should not keep retrying `tile` after invalid command fallback
            await mod.PollAsync(new Config(), CancellationToken.None);
            Assert.Equal(1, tileCalls);
        }
        finally
        {
            try { Directory.Delete(fakeHome, true); } catch { }
        }
    }
}
