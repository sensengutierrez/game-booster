namespace GameBooster.Core;

/// <summary>
/// Decides when Auto Boost should run. It needs the slowdown to last a few checks in a row
/// (a short spike is ignored), and after it runs it waits out a cooldown so it never keeps boosting.
/// </summary>
public sealed class AutoBoostPolicy
{
    public double RamPercent { get; init; } = 85;
    public long MinFreeBytes { get; init; } = 700L * 1024 * 1024;
    public double CpuPercent { get; init; } = 92;
    public int RamChecks { get; init; } = 3;
    public int CpuChecks { get; init; } = 8;
    public TimeSpan Cooldown { get; init; } = TimeSpan.FromMinutes(5);

    private int _ramHits, _cpuHits;
    private DateTime _last = DateTime.MinValue;

    public DateTime LastRun => _last;

    /// <summary>Feed one reading. Returns a reason when it is time to boost, otherwise null.</summary>
    public string? Check(double ramUsedPercent, long freeBytes, double cpuPercent, DateTime now)
    {
        var ramLow = ramUsedPercent >= RamPercent || freeBytes < MinFreeBytes;
        _ramHits = ramLow ? _ramHits + 1 : 0;
        _cpuHits = cpuPercent >= CpuPercent ? _cpuHits + 1 : 0;

        if (now - _last < Cooldown) return null;

        string? reason = null;
        if (_ramHits >= RamChecks)
            reason = L.P($"RAM {ramUsedPercent:0}% na ({freeBytes / 1048576:N0} MB na lang ang libre)",
                         $"RAM at {ramUsedPercent:0}% ({freeBytes / 1048576:N0} MB free)");
        else if (_cpuHits >= CpuChecks)
            reason = L.P($"CPU {cpuPercent:0}% nang matagal", $"CPU at {cpuPercent:0}% for a while");
        if (reason is null) return null;

        _last = now;
        _ramHits = _cpuHits = 0;
        return reason;
    }
}
