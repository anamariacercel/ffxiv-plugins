using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Where players have seen each monster, from Teamcraft's monster data. The
/// file (about 10 MB) is downloaded the first time a monster needs placing,
/// kept in the plugin's config folder and fetched again once a week.
/// </summary>
internal sealed class SightingService : IDisposable
{
    private const string Url =
        "https://raw.githubusercontent.com/ffxiv-teamcraft/ffxiv-teamcraft/staging/libs/data/src/lib/json/monsters.json";

    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    private readonly string cachePath;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly CancellationTokenSource cts = new();
    private volatile Dictionary<uint, List<Sighting>>? sightings;
    private Task? loading;

    public SightingService(string configDirectory)
    {
        cachePath = Path.Combine(configDirectory, "monster-sightings.json");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SupplyAdvisor-Dalamud/1.0");
    }

    /// <summary>Set when the data couldn't be loaded at all.</summary>
    public string? Error { get; private set; }

    public bool Loading => sightings == null && Error == null && loading != null;

    /// <summary>A monster's sightings, by BNpcName row; null while loading or when never seen. Starts loading on first call.</summary>
    public IReadOnlyList<Sighting>? For(uint bnpcNameId)
    {
        var data = sightings;
        if (data == null)
        {
            loading ??= Task.Run(LoadAsync);
            return null;
        }
        return data.TryGetValue(bnpcNameId, out var list) ? list : null;
    }

    public void Retry()
    {
        if (Error == null) return;
        Error = null;
        loading = Task.Run(LoadAsync);
    }

    private async Task LoadAsync()
    {
        var cached = File.Exists(cachePath);
        var fresh = cached && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < MaxAge;
        if (!fresh)
        {
            try
            {
                var bytes = await http.GetByteArrayAsync(Url, cts.Token);
                // Parse before saving, so a broken download never replaces a good file.
                var parsed = SightingsParser.Parse(new MemoryStream(bytes));
                await File.WriteAllBytesAsync(cachePath, bytes, cts.Token);
                sightings = parsed;
                Plugin.Log.Information($"Supply Advisor: monster sightings for {parsed.Count} monsters downloaded.");
                return;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                Plugin.Log.Warning($"Supply Advisor: couldn't download monster sightings: {e.Message}");
                if (!cached)
                {
                    Error = "Couldn't download monster spawn data";
                    return;
                }
            }
        }

        try
        {
            await using var file = File.OpenRead(cachePath);
            sightings = SightingsParser.Parse(file);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"Supply Advisor: couldn't read {cachePath}: {e.Message}");
            Error = "Couldn't read monster spawn data";
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        http.Dispose();
        cts.Dispose();
    }
}
