namespace LevelAdvisor.Core;

/// <summary>
/// How your gathers compare with the EXP table: the median of measured ÷
/// expected over your recent gathers, per job. It folds in what the table
/// doesn't know (level difference, gear, buffs the game applies), so the
/// plan's gather counts match what you actually get.
/// </summary>
public static class Calibration
{
    /// <summary>Gathers measured before the factor is used.</summary>
    public const int MinSamples = 5;

    /// <summary>Recent gathers kept per job.</summary>
    public const int MaxSamples = 40;

    /// <summary>Adds one measured gather (measured ÷ expected), dropping the oldest beyond the cap.</summary>
    /// <returns>False when the ratio is implausible (a quest or first-gather bonus at the same moment) and was not kept.</returns>
    public static bool Add(List<double> samples, double ratio)
    {
        if (double.IsNaN(ratio) || ratio < 0.2 || ratio > 5) return false;
        samples.Add(ratio);
        while (samples.Count > MaxSamples) samples.RemoveAt(0);
        return true;
    }

    /// <summary>The factor to apply: the median ratio, or 1 with too few samples.</summary>
    public static double Factor(IReadOnlyList<double>? samples)
    {
        if (samples is null || samples.Count < MinSamples) return 1;
        var sorted = samples.OrderBy(s => s).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}

/// <summary>
/// EXP per hour from the gains seen in a recent window, for the session line
/// and the time to the next level.
/// </summary>
public sealed class ExpRate
{
    private readonly TimeSpan window;
    private readonly List<(DateTimeOffset At, long Gain)> gains = [];

    public ExpRate(TimeSpan window) => this.window = window;

    /// <summary>All EXP seen since the plugin started.</summary>
    public long SessionTotal { get; private set; }

    public void Add(DateTimeOffset at, long gain)
    {
        if (gain <= 0) return;
        gains.Add((at, gain));
        SessionTotal += gain;
    }

    /// <summary>
    /// EXP per hour over the window, counted from the first gain in it (at
    /// least two minutes, so a single gain doesn't read as a huge rate). Null
    /// when nothing was gained in the window.
    /// </summary>
    public double? PerHour(DateTimeOffset now)
    {
        gains.RemoveAll(g => now - g.At > window);
        if (gains.Count == 0) return null;
        var span = Math.Max((now - gains[0].At).TotalHours, 2.0 / 60);
        return gains.Sum(g => g.Gain) / span;
    }

    /// <summary>Time to gain <paramref name="exp"/> at the current rate; null with no rate.</summary>
    public TimeSpan? TimeFor(long exp, DateTimeOffset now) =>
        PerHour(now) is { } rate and > 0 ? TimeSpan.FromHours(exp / rate) : null;
}
