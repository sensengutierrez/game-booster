namespace GameBooster.Core;

/// <summary>What a profile does. The Windows layer carries out each step.</summary>
public sealed record BoostPlan(
    BoostProfile Profile,
    bool TrimAppMemory,
    bool PurgeStandbyList,
    bool FreezeApps,
    bool HighPerformancePower,
    bool PauseBackgroundServices,
    GamePriority GamePriority)
{
    /// <summary>Windows services paused in High and restarted on Restore.</summary>
    public static readonly IReadOnlyList<string> ServicesToPause = new[]
    {
        "wuauserv", // Windows Update
        "WSearch",  // Search indexing (heavy disk use on old HDDs)
        "DoSvc",    // Delivery Optimization (update downloads)
    };

    /// <summary>Freeze only apps using at least this much RAM; tiny ones are not worth the risk.</summary>
    public const long MinFreezeBytes = 30L * 1024 * 1024;

    public static BoostPlan For(BoostProfile profile) => profile switch
    {
        BoostProfile.Medium => new BoostPlan(profile,
            TrimAppMemory: true,
            PurgeStandbyList: true,
            FreezeApps: false,
            HighPerformancePower: false,
            PauseBackgroundServices: false,
            GamePriority: GamePriority.AboveNormal),
        BoostProfile.High => new BoostPlan(profile,
            TrimAppMemory: true,
            PurgeStandbyList: true,
            FreezeApps: true,
            HighPerformancePower: true,
            PauseBackgroundServices: true,
            GamePriority: GamePriority.High),
        _ => throw new ArgumentOutOfRangeException(nameof(profile)),
    };

    /// <summary>Processes whose memory gets trimmed (Medium and High).</summary>
    public static IReadOnlyList<ProcInfo> TrimTargets(IEnumerable<ProcInfo> procs, ProcessClassifier c) =>
        procs.Where(p => ProcessClassifier.IsFreezable(c.Classify(p))).ToList();

    /// <summary>Processes to freeze in this plan, biggest RAM users first.</summary>
    public IReadOnlyList<ProcInfo> FreezeTargets(IEnumerable<ProcInfo> procs, ProcessClassifier c)
    {
        if (!FreezeApps) return Array.Empty<ProcInfo>();
        return procs
            .Where(p => ProcessClassifier.IsFreezable(c.Classify(p)) && p.WorkingSetBytes >= MinFreezeBytes)
            .OrderByDescending(p => p.WorkingSetBytes)
            .ToList();
    }

    public static string Describe(BoostProfile profile) => profile switch
    {
        BoostProfile.Medium =>
            "Linisin ang RAM ng background apps at standby memory. Above Normal priority ang laro. Walang i-freeze.",
        BoostProfile.High =>
            "Medium + i-freeze ang lahat ng hindi naka-whitelist na apps, High Performance power plan, pause ng Windows Update at Search indexing. High priority ang laro.",
        _ => "",
    };
}
