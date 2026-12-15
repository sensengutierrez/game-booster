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
        "DiagTrack", // Telemetry: sends usage data in the background
        "WerSvc",   // Error reporting: wakes up to collect crash data
    };

    /// <summary>
    /// Scheduled Windows jobs that can start mid-game and eat CPU or disk. Turned off for the
    /// boost and turned back on by Restore (only the ones that were on).
    /// </summary>
    public static readonly IReadOnlyList<string> TasksToPause = new[]
    {
        @"\Microsoft\Windows\Windows Defender\Windows Defender Scheduled Scan",
        @"\Microsoft\Windows\Windows Defender\Windows Defender Cache Maintenance",
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
        @"\Microsoft\Windows\Defrag\ScheduledDefrag",
    };

    /// <summary>CPU limit for Defender scans during a boost (Windows' default is 50%).</summary>
    public const int DefenderScanCpuDuringBoost = 10;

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
            L.P("Linisin ang RAM ng background apps at standby memory. Above Normal priority ang laro. Walang i-freeze.", "Cleans background apps' RAM and standby memory. The game gets Above Normal priority. Nothing is frozen."),
        BoostProfile.High =>
            L.P("Medium + i-freeze ang lahat ng hindi naka-whitelist na apps, High Performance power plan, pause ng Windows Update at Search indexing. High priority ang laro.", "Medium + freezes all apps not on the whitelist, High Performance power plan, pauses Windows Update and Search indexing. The game gets High priority."),
        _ => "",
    };
}
