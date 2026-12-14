using FarmAdvisor.Core;

namespace FarmAdvisor;

/// <summary>
/// Fetches and caches Universalis prices off the UI thread. The window reads
/// <see cref="Snapshot"/>, which is swapped in one piece when a fetch finishes.
/// </summary>
public sealed class MarketService : IDisposable
{
    public sealed record PriceSnapshot(
        string World,
        DateTimeOffset FetchedAt,
        IReadOnlyDictionary<uint, MarketStats> Stats);

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly UniversalisClient client;
    private CancellationTokenSource? cts;

    public MarketService()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FarmAdvisor-Dalamud/0.1");
        client = new UniversalisClient(http);
    }

    public PriceSnapshot? Snapshot { get; private set; }
    public bool IsFetching { get; private set; }
    public string? Progress { get; private set; }
    public string? LastError { get; private set; }

    public bool IsStale(string world, TimeSpan maxAge) =>
        Snapshot is null || Snapshot.World != world || DateTimeOffset.UtcNow - Snapshot.FetchedAt > maxAge;

    /// <summary>Starts a background fetch for the given items, replacing any fetch in progress.</summary>
    public void Refresh(string world, uint? worldId, IReadOnlyCollection<uint> itemIds)
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        IsFetching = true;
        LastError = null;
        Progress = "Starting…";

        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<(int Done, int Total)>(p => Progress = $"Batch {p.Done}/{p.Total}");
                var stats = await client.GetAggregatedAsync(world, worldId, itemIds, progress, token);
                if (token.IsCancellationRequested) return;
                Snapshot = new PriceSnapshot(world, DateTimeOffset.UtcNow, stats);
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
