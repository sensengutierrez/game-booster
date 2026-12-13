namespace GameBooster.Core;

/// <summary>A folder that Game Booster moved to another drive and linked back.</summary>
public sealed class MovedFolder
{
    public string Original { get; set; } = "";
    public string Target { get; set; } = "";
    public long Bytes { get; set; }
    public DateTime MovedAt { get; set; }
}

public sealed class MovedList
{
    public List<MovedFolder> Items { get; set; } = new();
}

/// <summary>Which folders are safe to move off a drive. Pure path rules, so they can be tested.</summary>
public static class MoveRules
{
    /// <summary>Returns why the folder can't be moved, or null if it can.</summary>
    public static string? WhyNot(string folder, string windowsDir, string userProfile)
    {
        string N(string p) => p.Replace('/', '\\').TrimEnd('\\');
        var f = N(folder);
        if (f.Length < 3 || f[1] != ':') return L.P("Hindi buong path ang napili.", "Not a full path.");

        var parts = f.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return L.P("Hindi puwedeng ilipat ang buong drive.", "Can't move a whole drive.");

        var win = N(windowsDir);
        var user = N(userProfile);
        var drive = f[..2];
        string[] exact =
        {
            win, drive + "\\Program Files", drive + "\\Program Files (x86)", drive + "\\ProgramData",
            drive + "\\Users", user, user + "\\AppData", user + "\\AppData\\Local", user + "\\AppData\\Roaming",
            user + "\\AppData\\LocalLow", user + "\\Desktop", user + "\\Documents", user + "\\Downloads",
            drive + "\\Recovery", drive + "\\System Volume Information", drive + "\\$Recycle.Bin", drive + "\\Boot",
        };
        foreach (var e in exact)
            if (string.Equals(f, N(e), StringComparison.OrdinalIgnoreCase))
                return L.P("Pang-system na folder ito. Pumili ng folder ng mismong laro o app sa loob nito.",
                           "This is a system folder. Pick the game's or app's own folder inside it.");

        if (IsInside(f, win))
            return L.P("Nasa loob ng Windows folder. Hindi ito ginagalaw.", "Inside the Windows folder. Never touched.");
        if (f.Contains("\\WindowsApps", StringComparison.OrdinalIgnoreCase) || f.Contains("\\ModifiableWindowsApps", StringComparison.OrdinalIgnoreCase))
            return L.P("Microsoft Store app ito. Ilipat ito sa Settings > Apps ng Windows.", "This is a Microsoft Store app. Move it from Windows Settings > Apps.");
        foreach (var bad in new[] { "\\Common Files", "\\Windows Defender", "\\Microsoft\\Edge", "\\GameBooster" })
            if (f.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return L.P("Hindi puwedeng ilipat ang folder na ito.", "This folder can't be moved.");
        return null;
    }

    public static bool IsInside(string path, string folder)
    {
        var p = path.Replace('/', '\\').TrimEnd('\\') + "\\";
        var d = folder.Replace('/', '\\').TrimEnd('\\') + "\\";
        return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Where a folder goes on the new drive: X:\GameBooster Moved\C\Program Files\Game.</summary>
    public static string TargetFor(string folder, string targetDriveRoot)
    {
        var f = folder.Replace('/', '\\').TrimEnd('\\');
        var rest = f[0] + f[2..];
        return targetDriveRoot.TrimEnd('\\') + "\\GameBooster Moved\\" + rest.TrimStart('\\');
    }

    /// <summary>Space needed on the target: the files plus 1 GB to spare.</summary>
    public static bool EnoughSpace(long folderBytes, long freeBytes) => freeBytes >= folderBytes + 1024L * 1024 * 1024;
}
