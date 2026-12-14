using System.Net;
using System.Text.Json;

namespace FarmAdvisor.Core;

/// <summary>
/// Client for Universalis's aggregated endpoint
/// (GET /api/v2/aggregated/{world}/{ids}, up to 100 ids per call), which returns
/// cheapest listing, average sale price and daily sale velocity in one cheap,
/// cached response.
/// </summary>
public sealed class UniversalisClient(HttpClient http)
{
    public const int BatchSize = 100;
    private const string Base = "https://universalis.app/api/v2/aggregated";

    // Universalis allows ~25 req/s; sequential calls with a gap stay well under it.
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(150);

    public async Task<Dictionary<uint, MarketStats>> GetAggregatedAsync(
        string world,
        uint? worldId,
        IReadOnlyCollection<uint> itemIds,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken ct = default)
    {
        var result = new Dictionary<uint, MarketStats>();
        var batches = itemIds.Distinct().Chunk(BatchSize).ToList();
        for (var i = 0; i < batches.Count; i++)
        {
            if (i > 0) await Task.Delay(Spacing, ct);
            var url = $"{Base}/{Uri.EscapeDataString(world)}/{string.Join(',', batches[i])}";
            var json = await GetWithRetryAsync(url, ct);
            foreach (var (id, stats) in AggregatedParser.Parse(json, worldId))
                result[id] = stats;
            progress?.Report((i + 1, batches.Count));
        }
        return result;
    }

    private async Task<string> GetWithRetryAsync(string url, CancellationToken ct)
    {
        using var res = await http.GetAsync(url, ct);
        if (res.StatusCode == HttpStatusCode.TooManyRequests)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            using var retry = await http.GetAsync(url, ct);
            retry.EnsureSuccessStatusCode();
            return await retry.Content.ReadAsStringAsync(ct);
        }
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct);
    }
}

public static class AggregatedParser
{
    /// <summary>
    /// Parses an aggregated response. Reads the NQ "world" figures only.
    /// <paramref name="worldId"/> picks that world's upload time; without it the
    /// newest upload time listed is used.
    /// </summary>
    public static Dictionary<uint, MarketStats> Parse(string json, uint? worldId = null)
    {
        var result = new Dictionary<uint, MarketStats>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var r in results.EnumerateArray())
        {
            if (!r.TryGetProperty("itemId", out var idEl)) continue;
            var id = idEl.GetUInt32();
            r.TryGetProperty("nq", out var nq);

            result[id] = new MarketStats(
                id,
                WorldNumber(nq, "minListing", "price"),
                WorldNumber(nq, "averageSalePrice", "price"),
                WorldNumber(nq, "dailySaleVelocity", "quantity") ?? 0,
                UploadTime(r, worldId));
        }
        return result;
    }

    private static double? WorldNumber(JsonElement tier, string field, string valueName)
    {
        if (tier.ValueKind != JsonValueKind.Object) return null;
        if (!tier.TryGetProperty(field, out var f) || f.ValueKind != JsonValueKind.Object) return null;
        if (!f.TryGetProperty("world", out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!w.TryGetProperty(valueName, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        return v.GetDouble();
    }

    private static DateTimeOffset? UploadTime(JsonElement r, uint? worldId)
    {
        if (!r.TryGetProperty("worldUploadTimes", out var ups) || ups.ValueKind != JsonValueKind.Array)
            return null;

        long? best = null;
        foreach (var u in ups.EnumerateArray())
        {
            if (!u.TryGetProperty("timestamp", out var tsEl) || tsEl.ValueKind != JsonValueKind.Number) continue;
            var ts = tsEl.GetInt64();
            if (worldId is uint wid)
            {
                if (u.TryGetProperty("worldId", out var widEl) && widEl.GetUInt32() == wid) return FromMs(ts);
                continue;
            }
            if (best is null || ts > best) best = ts;
        }
        return best is long b ? FromMs(b) : null;
    }

    private static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);
}
