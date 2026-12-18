using FarmAdvisor.Core;

namespace BagAdvisor;

/// <summary>
/// Fetches and caches Universalis prices (NQ and HQ) off the UI thread. The
/// window reads <see cref="Snapshot"/>, which is swapped in one piece when a
/// fetch finishes.
/// </summary>
public sealed class PriceService : IDisposable
{
    public sealed record PriceSnapshot(
        string World,
        DateTimeOffset FetchedAt,
        IReadOnlySet<uint> Requested,
        IReadOnlyDictionary<uint, TieredStats> Stats);

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly UniversalisClient client;
    private CancellationTokenSource? cts;

    public PriceService()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BagAdvisor-Dalamud/0.1");
        client = new UniversalisClient(http);
    }

    public PriceSnapshot? Snapshot { get; private set; }
    public bool IsFetching { get; private set; }
    public string? Progress { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>Stale when old, for another world, or missing any of <paramref name="itemIds"/>.</summary>
    public bool IsStale(string world, TimeSpan maxAge, IEnumerable<uint> itemIds) =>
        Snapshot is null || Snapshot.World != world ||
        DateTimeOffset.UtcNow - Snapshot.FetchedAt > maxAge ||
        itemIds.Any(id => !Snapshot.Requested.Contains(id));

    /// <summary>Starts a background fetch for the given items, replacing any fetch in progress.</summary>
    public void Refresh(string world, uint? worldId, IReadOnlyCollection<uint> itemIds)
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        IsFetching = true;
        LastError = null;
        Progress = "Starting…";
        var requested = itemIds.ToHashSet();

        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<(int Done, int Total)>(p => Progress = $"Batch {p.Done}/{p.Total}");
                var stats = await client.GetAggregatedTiersAsync(world, worldId, requested, progress, token);
                if (token.IsCancellationRequested) return;
                Snapshot = new PriceSnapshot(world, DateTimeOffset.UtcNow, requested, stats);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer refresh.
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Plugin.Log.Warning(ex, "Universalis fetch failed");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    IsFetching = false;
                    Progress = null;
                }
            }
        }, token);
    }

    public void Dispose()
    {
        cts?.Cancel();
        http.Dispose();
    }
}
