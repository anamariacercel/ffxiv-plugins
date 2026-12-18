using System.Collections.Concurrent;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Looks up, once per item and in the background, which NPCs sell it and
/// which monsters drop it and where they spawn (Garland Tools). Only item
/// and monster ids are sent.
/// </summary>
internal sealed class SourceService : IDisposable
{
    private const string ItemBase = "https://www.garlandtools.org/db/doc/item/en/3/";
    private const string MobBase = "https://www.garlandtools.org/db/doc/mob/en/2/";

    /// <summary>Monster pages read per item, at most: enough for the useful ones.</summary>
    private const int MaxMobPages = 12;

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly ConcurrentDictionary<uint, Lookup> lookups = new();
    private readonly CancellationTokenSource cts = new();

    public SourceService()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SupplyAdvisor-Dalamud/1.0");
    }

    public sealed class Lookup
    {
        private volatile ItemSources? sources;
        private volatile string? error;

        /// <summary>Set once the item page is read, then replaced as monster pages add spawn spots.</summary>
        public ItemSources? Sources { get => sources; set => sources = value; }

        public string? Error { get => error; set => error = value; }
        public bool Loading => Sources == null && Error == null;
    }

    /// <summary>The item's sources; starts the lookup on first call. Safe to call every frame.</summary>
    public Lookup Get(uint itemId)
    {
        if (lookups.TryGetValue(itemId, out var known)) return known;
        var lookup = new Lookup();
        if (!lookups.TryAdd(itemId, lookup)) return lookups[itemId];
        _ = FetchAsync(itemId, lookup);
        return lookup;
    }

    /// <summary>Forgets a failed lookup so the next <see cref="Get"/> tries again.</summary>
    public void Retry(uint itemId)
    {
        if (lookups.TryGetValue(itemId, out var l) && l.Error != null) lookups.TryRemove(itemId, out _);
    }

    private async Task FetchAsync(uint itemId, Lookup lookup)
    {
        try
        {
            var json = await http.GetStringAsync($"{ItemBase}{itemId}.json", cts.Token);
            var sources = GarlandParser.Parse(json);
            lookup.Sources = sources;

            // Spawn spots and quest-only flags are on each monster's own page.
            var mobs = sources.Mobs.ToList();
            for (var i = 0; i < mobs.Count && i < MaxMobPages; i++)
            {
                try
                {
                    var page = await http.GetStringAsync($"{MobBase}{mobs[i].MobId}.json", cts.Token);
                    mobs[i] = GarlandParser.WithMobPage(mobs[i], page);
                    lookup.Sources = sources with { Mobs = mobs.ToList() };
                }
                catch (Exception e) when (!cts.IsCancellationRequested)
                {
                    // A missing or slow monster page only loses that monster's spot.
                    Plugin.Log.Debug($"Supply Advisor: no page for monster {mobs[i].MobId}: {e.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"Supply Advisor: couldn't look up sources of item {itemId}: {e.Message}");
            lookup.Error = "Couldn't reach Garland Tools";
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        http.Dispose();
        cts.Dispose();
    }
}
