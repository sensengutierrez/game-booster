namespace GameBooster.Core;

public enum Level { Good, Warn, Bad, Info }

public sealed record HealthItem(string Title, string Detail, Level Level, string? Advice = null);

/// <summary>Turns PC readings into plain Good / Check / Problem results with advice.</summary>
public static class HealthRules
{
    static string Gb(double bytes) => $"{bytes / (1L << 30):0.0} GB";

    public static HealthItem DiskSpace(string drive, long free, long total)
    {
        var pct = total > 0 ? 100.0 * free / total : 0;
        var detail = L.P($"{Gb(free)} libre sa {Gb(total)} ({pct:0}%)", $"{Gb(free)} free of {Gb(total)} ({pct:0}%)");
        var title = L.P($"Space ng {drive}", $"{drive} space");
        if (pct < 5 || free < 5L << 30)
            return new(title, detail, Level.Bad, L.P("Halos puno na. Gamitin ang Clean tab o ilipat ang mga laro sa Move tab.", "Almost full. Use the Clean tab or move games in the Move tab."));
        if (pct < 15)
            return new(title, detail, Level.Warn, L.P("Kaunti na lang ang space. Bumabagal ang Windows kapag halos puno.", "Getting low. Windows slows down when the drive is nearly full."));
        return new(title, detail, Level.Good);
    }

    /// <summary>Windows' own disk health: 0 healthy, 1 warning, 2 unhealthy.</summary>
    public static HealthItem DiskHealth(string name, string type, int status)
    {
        var title = $"{name} ({type})";
        return status switch
        {
            0 => new(title, L.P("Maayos ang disk", "Disk is healthy"), Level.Good),
            1 => new(title, L.P("May babala ang disk", "Disk reports a warning"), Level.Warn, L.P("I-backup ang mahahalagang file.", "Back up your important files.")),
            2 => new(title, L.P("Sira o masisira na ang disk", "Disk is failing"), Level.Bad, L.P("I-backup agad ang files at palitan ang disk.", "Back up your files now and replace the disk.")),
            _ => new(title, L.P("Hindi alam ang lagay", "Status unknown"), Level.Info),
        };
    }

    public static HealthItem RamUse(double usedPct, long total)
    {
        var title = "RAM";
        var detail = L.P($"{usedPct:0}% gamit sa {Gb(total)}", $"{usedPct:0}% used of {Gb(total)}");
        if (total < 4L << 30) return new(title, detail, Level.Bad, L.P("Kulang sa 4 GB. Malaking tulong ang dagdag na RAM.", "Under 4 GB. More RAM would help a lot."));
        if (usedPct > 90) return new(title, detail, Level.Bad, L.P("Puno ang RAM. Pindutin ang Boost o isara ang ibang apps.", "RAM is full. Press Boost or close some apps."));
        if (usedPct > 80) return new(title, detail, Level.Warn, L.P("Mataas ang gamit. Makakatulong ang Boost.", "High use. Boost can help."));
        return new(title, detail, Level.Good);
    }

    public static HealthItem Temperature(double? celsius)
    {
        var title = L.P("Init ng PC", "PC temperature");
        if (celsius is null or <= 0 or > 150)
            return new(title, L.P("Hindi binibigay ng PC na ito", "This PC doesn't report it"), Level.Info);
        var c = celsius.Value;
        var detail = $"{c:0} °C";
        if (c >= 90) return new(title, detail, Level.Bad, L.P("Sobrang init. Linisin ang fan at butas ng hangin, gumamit ng cooling pad.", "Too hot. Clean the fan and vents, use a cooling pad."));
        if (c >= 80) return new(title, detail, Level.Warn, L.P("Mainit. Siguraduhing hindi natatakpan ang hangin ng laptop.", "Hot. Make sure the laptop's vents aren't blocked."));
        return new(title, detail, Level.Good);
    }

    public static HealthItem BatteryWear(long design, long full, int chargePct)
    {
        var title = L.P("Battery", "Battery");
        if (design <= 0 || full <= 0)
            return new(title, L.P($"{chargePct}% charge", $"{chargePct}% charged"), Level.Info);
        var health = Math.Clamp(100.0 * full / design, 0, 100);
        var detail = L.P($"{health:0}% ng orihinal na kapasidad · {chargePct}% charge", $"{health:0}% of original capacity · {chargePct}% charged");
        if (health < 60) return new(title, detail, Level.Bad, L.P("Luma na ang battery. Mabilis itong maubos; pag-isipang palitan.", "The battery is worn. It drains fast; consider replacing it."));
        if (health < 80) return new(title, detail, Level.Warn, L.P("Medyo luma na ang battery.", "The battery is getting worn."));
        return new(title, detail, Level.Good);
    }

    public static HealthItem Uptime(TimeSpan up)
    {
        var title = L.P("Huling restart", "Last restart");
        var detail = up.TotalDays >= 1 ? L.P($"{up.TotalDays:0} araw na ang nakalipas", $"{up.TotalDays:0} days ago") : L.P($"{up.TotalHours:0} oras na ang nakalipas", $"{up.TotalHours:0} hours ago");
        return up.TotalDays > 7
            ? new(title, detail, Level.Warn, L.P("I-restart ang PC paminsan-minsan para lumuwag ang RAM at matapos ang updates.", "Restart now and then to free RAM and finish updates."))
            : new(title, detail, Level.Good);
    }

    public static HealthItem StartupApps(int count)
    {
        var title = L.P("Apps na bumubukas pag-start", "Apps that start with Windows");
        var detail = L.P($"{count} app", $"{count} apps");
        return count > 12
            ? new(title, detail, Level.Warn, L.P("Marami. I-off ang hindi kailangan sa Task Manager > Startup.", "That's a lot. Turn off the ones you don't need in Task Manager > Startup."))
            : new(title, detail, Level.Good);
    }

    public static int Score(IEnumerable<HealthItem> items) =>
        Math.Clamp(100 - items.Sum(i => i.Level switch { Level.Bad => 20, Level.Warn => 7, _ => 0 }), 0, 100);
}
