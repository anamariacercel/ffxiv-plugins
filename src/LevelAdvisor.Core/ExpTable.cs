namespace LevelAdvisor.Core;

/// <summary>
/// The game's experience tables, indexed by level: EXP to the next level
/// (ParamGrow), EXP for one gather of an item of a level (GatheringExp), and
/// the Grand Company supply and provisioning rewards (GCSupplyDutyReward).
/// </summary>
public sealed class ExpTable
{
    private readonly long[] toNext;
    private readonly int[] gatherExp;
    private readonly (long Supply, long Provisioning)[] gcRewards;

    /// <param name="toNext">Index = level: EXP from that level to the next.</param>
    /// <param name="gatherExp">Index = item level: EXP for one gather.</param>
    /// <param name="gcRewards">Index = mission level: NQ supply and provisioning EXP.</param>
    /// <param name="maxLevel">The level cap.</param>
    public ExpTable(IReadOnlyList<long> toNext, IReadOnlyList<int> gatherExp,
        IReadOnlyList<(long Supply, long Provisioning)> gcRewards, int maxLevel)
    {
        this.toNext = toNext.ToArray();
        this.gatherExp = gatherExp.ToArray();
        this.gcRewards = gcRewards.ToArray();
        MaxLevel = maxLevel;
    }

    public int MaxLevel { get; }

    /// <summary>EXP from <paramref name="level"/> to the next; 0 at the cap.</summary>
    public long ToNext(int level) =>
        level >= MaxLevel || level < 0 || level >= toNext.Length ? 0 : toNext[level];

    public int GatherExp(int itemLevel) =>
        itemLevel <= 0 || itemLevel >= gatherExp.Length ? 0 : gatherExp[itemLevel];

    public long SupplyExp(int missionLevel) =>
        missionLevel <= 0 || missionLevel >= gcRewards.Length ? 0 : gcRewards[missionLevel].Supply;

    public long ProvisioningExp(int missionLevel) =>
        missionLevel <= 0 || missionLevel >= gcRewards.Length ? 0 : gcRewards[missionLevel].Provisioning;

    /// <summary>
    /// Adds EXP the way the game does: what's past a level carries into the
    /// next, over as many levels as it covers, and stops at the cap.
    /// </summary>
    public (int Level, long Exp) Add(int level, long exp, long gain)
    {
        exp += Math.Max(0, gain);
        while (level < MaxLevel)
        {
            var need = ToNext(level);
            if (need <= 0 || exp < need) break;
            exp -= need;
            level++;
        }
        if (level >= MaxLevel) exp = 0;
        return (level, exp);
    }

    /// <summary>EXP gained between two readings of a job, across level-ups. 0 if it went down.</summary>
    public long Between(int fromLevel, long fromExp, int toLevel, long toExp)
    {
        if (toLevel < fromLevel) return 0;
        if (toLevel == fromLevel) return Math.Max(0, toExp - fromExp);
        var total = ToNext(fromLevel) - fromExp;
        for (var l = fromLevel + 1; l < toLevel; l++) total += ToNext(l);
        return Math.Max(0, total + toExp);
    }

    /// <summary>Levels gained, as a fraction: 1.5 = one and a half levels.</summary>
    public double LevelsGained(int level, long exp, long gain)
    {
        var (newLevel, newExp) = Add(level, exp, gain);
        var start = level + Fraction(level, exp);
        var end = newLevel + Fraction(newLevel, newExp);
        return end - start;
    }

    private double Fraction(int level, long exp)
    {
        var need = ToNext(level);
        return need <= 0 ? 0 : (double)exp / need;
    }
}
