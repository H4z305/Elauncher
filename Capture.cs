using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using EmilyLauncher.Core;

namespace EmilyLauncher;

/// <summary>Generic quick-capture writer: saves markdown notes to a folder or delegates to a pack-defined command target.</summary>
internal static class Capture
{
    private static string Slug(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var r = new string(chars).Trim('-');
        while (r.Contains("--")) r = r.Replace("--", "-");
        return r.Length > 48 ? r[..48].TrimEnd('-') : r.Length == 0 ? "note" : r;
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

    public static string DefaultFolder((LoadedPack Pack, PackCapture Capture)? packCapture)
    {
        if (packCapture is { } pc && !string.IsNullOrWhiteSpace(pc.Capture.Folder))
            return PackLoader.Expand(pc.Capture.Folder, pc.Pack.EffectiveVars);
        return Paths.CaptureDefault;
    }

    public static string Save(
        string folder,
        string title,
        string body,
        string source,
        string[] tags,
        (LoadedPack Pack, PackCapture Capture)? packCapture = null)
    {
        if (string.IsNullOrWhiteSpace(folder))
            folder = DefaultFolder(packCapture);

        folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(folder));
        var stamp = DateTime.Now;
        var first = body.Trim().Split('\n')[0].Trim();
        var name = string.IsNullOrWhiteSpace(title) ? (first.Length > 60 ? first[..60] : first) : title;
        var file = Path.Combine(folder, $"{stamp:yyyy-MM-dd HHmm} {Slug(name)}-{Guid.NewGuid().ToString("N")[..8]}.md");
        for (int n = 2; File.Exists(file); n++)
            file = Path.Combine(folder, $"{stamp:yyyy-MM-dd HHmm} {Slug(name)}-{n}.md");

        var sb = new StringBuilder();
        sb.Append("---\ntype: note\n");
        sb.Append($"title: \"{Esc(name)}\"\n");
        sb.Append($"created: {stamp:yyyy-MM-ddTHH:mm:sszzz}\n");
        sb.Append($"source: {source}\n");
        sb.Append("tags: [" + string.Join(", ", tags) + "]\n---\n\n");
        sb.Append(body.Trim()).Append('\n');
        var content = sb.ToString();

        if (packCapture is { } pc && pc.Capture.Run.Count > 0)
        {
            var vars = pc.Pack.EffectiveVars;
            var baseDir = PackLoader.Expand(pc.Capture.BaseDir, vars);
            bool matchesBase = string.IsNullOrWhiteSpace(baseDir) ||
                file.StartsWith(Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (matchesBase)
            {
                WriteViaCommand(file, content, pc.Capture, vars);
                return file;
            }
        }

        Directory.CreateDirectory(folder);
        File.WriteAllText(file, content, new UTF8Encoding(false));
        return file;
    }

    private static void WriteViaCommand(string file, string content, PackCapture spec, IReadOnlyDictionary<string, string> vars)
    {
        var inputTemp = Path.Combine(Path.GetTempPath(), "el-capture-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(inputTemp, content, new UTF8Encoding(false));
        try
        {
            var baseDir = PackLoader.Expand(spec.BaseDir, vars);
            var relPath = !string.IsNullOrWhiteSpace(baseDir)
                ? Path.GetRelativePath(baseDir, file).Replace('\\', '/')
                : file.Replace('\\', '/');

            var exe = PackLoader.Expand(spec.Run[0], vars);
            if (!Path.IsPathRooted(exe)) exe = Catalog.OnPath(exe) ?? exe;

            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = string.IsNullOrWhiteSpace(spec.Cwd) ? Environment.CurrentDirectory : PackLoader.Expand(spec.Cwd, vars),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = string.Equals(spec.Stdin, "body", StringComparison.OrdinalIgnoreCase),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            for (int i = 1; i < spec.Run.Count; i++)
            {
                var arg = PackLoader.Expand(spec.Run[i], vars)
                    .Replace("{relpath}", relPath, StringComparison.Ordinal)
                    .Replace("{input}", inputTemp, StringComparison.Ordinal)
                    .Replace("{file}", file, StringComparison.Ordinal);
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi) ?? throw new IOException("Could not start capture target.");
            if (psi.RedirectStandardInput)
            {
                process.StandardInput.Write(content);
                process.StandardInput.Close();
            }
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                throw new IOException("The capture writer timed out; the note was not confirmed saved.");
            }
            var result = output.GetAwaiter().GetResult().Trim();
            var detail = error.GetAwaiter().GetResult().Trim();
            if (process.ExitCode != 0) throw new IOException(detail.Length > 0 ? detail : result);
            if (result.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(result);
                if (doc.RootElement.TryGetProperty("error", out var err))
                    throw new IOException(err.ToString());
            }
        }
        finally
        {
            try { File.Delete(inputTemp); } catch { }
        }
    }
}
