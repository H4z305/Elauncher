using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Core;

public sealed record CurrencySnapshot(
    string Source,
    string UpdatedAtUtc,
    bool IsLive,
    Dictionary<string, double> RatesUsd);

/// <summary>
/// Offline-first USD-base currency conversion rates with optional 6h cached refresh from open.er-api.com.
/// </summary>
internal static class CurrencyRates
{
    private const string LiveFeedUrl = "https://open.er-api.com/v6/latest/USD";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static IReadOnlyDictionary<string, double> BaselineUsd => Baseline;

    private static readonly Dictionary<string, double> Baseline = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = 1.0,
        ["SAR"] = 3.75,
        ["AED"] = 3.6725,
        ["QAR"] = 3.64,
        ["KWD"] = 0.307,
        ["BHD"] = 0.376,
        ["OMR"] = 0.3845,
        ["JOD"] = 0.709,
        ["EGP"] = 49.5,
        ["MAD"] = 10.0,
        ["TND"] = 3.12,
        ["DZD"] = 134.0,
        ["IQD"] = 1310.0,
        ["EUR"] = 0.95,
        ["GBP"] = 0.79,
        ["JPY"] = 154.0,
        ["CAD"] = 1.43,
        ["AUD"] = 1.59,
        ["CHF"] = 0.89,
        ["CNY"] = 7.28,
        ["INR"] = 85.0,
        ["KRW"] = 1445.0,
        ["TRY"] = 35.1,
        ["BRL"] = 6.1,
        ["MXN"] = 20.2,
        ["SGD"] = 1.35,
        ["HKD"] = 7.77,
        ["NZD"] = 1.76,
        ["SEK"] = 11.0,
        ["NOK"] = 11.3,
        ["DKK"] = 7.08,
        ["PLN"] = 4.08,
        ["ZAR"] = 18.2,
        ["IDR"] = 16150.0,
        ["MYR"] = 4.48,
        ["PHP"] = 58.5,
        ["THB"] = 34.4,
        ["VND"] = 25400.0,
        ["PKR"] = 278.0,
        ["BDT"] = 119.5,
        ["NGN"] = 1545.0,
        ["RUB"] = 101.0,
    };

    private static string CachePath => Path.Combine(Paths.LocalDir, "currency-rates.json");

    public static CurrencySnapshot GetCachedOrBaseline(string? cacheFile = null)
    {
        var path = cacheFile ?? CachePath;
        try
        {
            if (File.Exists(path))
            {
                var parsed = JsonSerializer.Deserialize<CurrencySnapshot>(File.ReadAllText(path), JsonOpts);
                if (parsed?.RatesUsd is { Count: >= 10 })
                {
                    var merged = new Dictionary<string, double>(Baseline, StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in parsed.RatesUsd)
                        if (kv.Value > 0) merged[kv.Key.ToUpperInvariant()] = kv.Value;
                    return parsed with { RatesUsd = merged };
                }
            }
        }
        catch { }

        return new CurrencySnapshot(
            Source: "built-in baseline",
            UpdatedAtUtc: "",
            IsLive: false,
            RatesUsd: new Dictionary<string, double>(Baseline, StringComparer.OrdinalIgnoreCase));
    }

    public static async Task<CurrencySnapshot> RefreshIfStaleAsync(bool force = false, CancellationToken ct = default, string? cacheFile = null)
    {
        var current = GetCachedOrBaseline(cacheFile);
        if (!force && !string.IsNullOrWhiteSpace(current.UpdatedAtUtc) &&
            DateTimeOffset.TryParse(current.UpdatedAtUtc, out var ts) &&
            DateTimeOffset.UtcNow - ts < TimeSpan.FromHours(6))
        {
            return current;
        }

        try
        {
            using var resp = await Http.GetAsync(LiveFeedUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return current;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("rates", out var ratesEl) || ratesEl.ValueKind != JsonValueKind.Object)
                return current;

            var merged = new Dictionary<string, double>(Baseline, StringComparer.OrdinalIgnoreCase);
            foreach (var prop in ratesEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var v) && v > 0)
                    merged[prop.Name.ToUpperInvariant()] = v;
            }

            var snap = new CurrencySnapshot("open.er-api.com", DateTimeOffset.UtcNow.ToString("O"), true, merged);
            var target = cacheFile ?? CachePath;
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(target, JsonSerializer.Serialize(snap, JsonOpts));
            return snap;
        }
        catch
        {
            return current;
        }
    }

    public static bool TryConvert(double amount, string fromCode, string toCode, CurrencySnapshot snap, out double result)
    {
        result = 0;
        if (snap.RatesUsd is null) return false;
        if (!snap.RatesUsd.TryGetValue(fromCode.Trim(), out var rFrom) || rFrom <= 0) return false;
        if (!snap.RatesUsd.TryGetValue(toCode.Trim(), out var rTo) || rTo <= 0) return false;
        result = amount * (rTo / rFrom);
        return double.IsFinite(result);
    }
}
