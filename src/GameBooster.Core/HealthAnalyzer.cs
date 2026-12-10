namespace GameBooster.Core;

public sealed record HealthReport(int Score, string Rating, IReadOnlyList<string> Advice);

public static class HealthAnalyzer
{
    /// <summary>0 to 100: 100 means lots of free RAM and an idle CPU.</summary>
    public static int Score(double ramUsedPercent, double cpuPercent)
    {
        var s = 100.0
                - Math.Max(0, ramUsedPercent - 50) * 1.2
                - Math.Max(0, cpuPercent - 40) * 0.8;
        return (int)Math.Round(Math.Clamp(s, 0, 100));
    }

    public static string Rating(int score) => score switch
    {
        >= 80 => L.P("Maayos", "Good"),
        >= 55 => L.P("Medyo mabigat", "A bit heavy"),
        >= 30 => L.P("Mabigat", "Heavy"),
        _ => L.P("Sobrang bigat", "Very heavy"),
    };

    public static HealthReport Analyze(
        double ramUsedPercent,
        double cpuPercent,
        long totalRamBytes,
        IEnumerable<ProcInfo> procs,
        ProcessClassifier classifier)
    {
        var score = Score(ramUsedPercent, cpuPercent);
        var advice = new List<string>();

        if (totalRamBytes > 0 && totalRamBytes <= 4L * 1024 * 1024 * 1024)
            advice.Add(L.P("4 GB pababa ang RAM mo: gamitin ang High profile bago maglaro.", "You have 4 GB of RAM or less: use the High profile before playing."));
        if (ramUsedPercent >= 80)
            advice.Add(L.P($"Mataas ang RAM usage ({ramUsedPercent:0}%). Mag-boost bago maglaro.", $"RAM usage is high ({ramUsedPercent:0}%). Boost before playing."));
        if (cpuPercent >= 70)
            advice.Add(L.P($"Abala ang CPU ({cpuPercent:0}%). Tingnan ang top apps sa ibaba.", $"The CPU is busy ({cpuPercent:0}%). Check the top apps below."));

        var heavy = procs
            .Where(p => ProcessClassifier.IsFreezable(classifier.Classify(p)))
            .OrderByDescending(p => p.WorkingSetBytes)
            .Take(3)
            .Where(p => p.WorkingSetBytes >= 300L * 1024 * 1024);
        foreach (var p in heavy)
            advice.Add(L.P($"{p.Name} ay kumakain ng {p.WorkingSetBytes / (1024 * 1024):N0} MB. I-freeze bago maglaro?", $"{p.Name} is using {p.WorkingSetBytes / (1024 * 1024):N0} MB. Freeze it before playing?"));

        if (advice.Count == 0)
            advice.Add(L.P("Maayos ang system. Pwede nang maglaro.", "The system looks good. Ready to play."));

        return new HealthReport(score, Rating(score), advice);
    }
}
