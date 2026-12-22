using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EmilyLauncher.Core;

public sealed record EditionBranding(
    string BrandName,
    string Wordmark,
    string ShortcutName);

/// <summary>
/// Cryptographically sealed optional edition key unlock stored in per-user DPAPI Secrets.
/// Public builds contain only ciphertext bytes authenticated with AES-256-GCM.
/// </summary>
internal static class EditionKey
{
    private const string SecretKeyName = "edition:key";
    private const string KeyDomain = "elauncher-edition-v1|";
    private const string AadString = "elauncher.edition.v1";

    private const string BuiltInSealedBlob =
        "FAb+WdPpphvn1BWDLQ49lDqVUEiMHIxatlp0x5o55l2rcsn2xBtTyWe6WnQaqThIoTk044dF0BocbRWO7FKKkX19UH8dxynb0MdEruw4Hy+QchjQGw4BYj1a9riecD+Abt1S7NfAsqBdbylzOw==";

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static string NormalizeKey(string? raw) =>
        (raw ?? "").Trim().ToUpperInvariant();

    public static EditionBranding? GetActiveBranding(string? secretsPath = null)
    {
        var saved = Secrets.Get(SecretKeyName, secretsPath);
        if (string.IsNullOrWhiteSpace(saved)) return null;
        return TryUnseal(saved, BuiltInSealedBlob, out var b) ? b : null;
    }

    public static bool TryActivate(string? rawKey, out EditionBranding? branding, string? secretsPath = null)
    {
        branding = null;
        var norm = NormalizeKey(rawKey);
        if (norm.Length == 0)
        {
            Secrets.Delete(SecretKeyName, secretsPath);
            return false;
        }
        if (!TryUnseal(norm, BuiltInSealedBlob, out branding) || branding is null)
            return false;
        Secrets.Set(SecretKeyName, norm, secretsPath);
        return true;
    }

    public static void Deactivate(string? secretsPath = null) =>
        Secrets.Delete(SecretKeyName, secretsPath);

    public static string Seal(string rawKey, EditionBranding branding)
    {
        var norm = NormalizeKey(rawKey);
        var key = DeriveKey(norm);
        var plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(branding, JsonOpts));
        var aad = Encoding.UTF8.GetBytes(AadString);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];

        using (var gcm = new AesGcm(key, 16))
            gcm.Encrypt(nonce, plaintext, cipher, tag, aad);

        var combined = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, combined, nonce.Length + tag.Length, cipher.Length);
        return Convert.ToBase64String(combined);
    }

    public static bool TryUnseal(string rawKey, string blobBase64, out EditionBranding? branding)
    {
        branding = null;
        var norm = NormalizeKey(rawKey);
        if (norm.Length == 0 || string.IsNullOrWhiteSpace(blobBase64))
            return false;

        try
        {
            var raw = Convert.FromBase64String(blobBase64.Trim());
            if (raw.Length <= 28) return false;
            var nonce = raw.AsSpan(0, 12);
            var tag = raw.AsSpan(12, 16);
            var cipher = raw.AsSpan(28);
            var plain = new byte[cipher.Length];
            var aad = Encoding.UTF8.GetBytes(AadString);
            var key = DeriveKey(norm);

            using (var gcm = new AesGcm(key, 16))
                gcm.Decrypt(nonce, cipher, tag, plain, aad);

            branding = JsonSerializer.Deserialize<EditionBranding>(plain, JsonOpts);
            return branding is not null && !string.IsNullOrWhiteSpace(branding.BrandName);
        }
        catch
        {
            branding = null;
            return false;
        }
    }

    private static byte[] DeriveKey(string normalizedKey) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(KeyDomain + normalizedKey));

    public static void SyncBrandedShortcut(EditionBranding? active)
    {
        if (active is null || string.IsNullOrWhiteSpace(active.ShortcutName)) return;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;
        try
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var lnk = Path.Combine(programs, active.ShortcutName + ".lnk");
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return;
            dynamic? sh = Activator.CreateInstance(t);
            if (sh is null) return;
            try
            {
                dynamic sc = sh.CreateShortcut(lnk);
                sc.TargetPath = exe;
                sc.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
                sc.IconLocation = exe + ",0";
                sc.Description = active.BrandName;
                sc.Save();
            }
            finally
            {
                try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh); } catch { }
            }
        }
        catch { }
    }
}
