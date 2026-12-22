using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EmilyLauncher.Core;

/// <summary>
/// User-scoped DPAPI secret storage in %APPDATA%\EmilyLauncher\secrets.bin (via Paths.SecretsPath).
/// API keys are never written to config.json or logs.
/// </summary>
internal static class Secrets
{
    private static readonly object Gate = new();
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Elauncher.Secrets.v1");

    public static string? Get(string key, string? secretsPath = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (Gate)
        {
            var map = LoadMap(secretsPath ?? Paths.SecretsPath);
            return map.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : null;
        }
    }

    public static bool Has(string key, string? secretsPath = null) =>
        Get(key, secretsPath) is not null;

    public static void Set(string key, string? value, string? secretsPath = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Secret key cannot be empty.", nameof(key));

        var path = secretsPath ?? Paths.SecretsPath;
        lock (Gate)
        {
            var map = LoadMap(path);
            if (string.IsNullOrWhiteSpace(value))
                map.Remove(key);
            else
                map[key] = value.Trim();

            SaveMap(path, map);
        }
    }

    public static bool Delete(string key, string? secretsPath = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var path = secretsPath ?? Paths.SecretsPath;
        lock (Gate)
        {
            var map = LoadMap(path);
            if (!map.Remove(key)) return false;
            SaveMap(path, map);
            return true;
        }
    }

    public static string Mask(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var s = value.Trim();
        if (s.Length <= 6) return "••••";
        return $"{s[..3]}••••{s[^4..]}";
    }

    private static Dictionary<string, string> LoadMap(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var encrypted = File.ReadAllBytes(path);
            if (encrypted.Length == 0)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var plainBytes = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return parsed is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveMap(string path, Dictionary<string, string> map)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(map);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encrypted = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);

        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(encrypted);
                fs.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null, true);
            else File.Move(tmp, path);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
