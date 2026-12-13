namespace GameBooster.Core;

public enum Safety
{
    /// <summary>Cache or temp: safe to delete.</summary>
    Safe,
    /// <summary>Yours or an app's: check first (uninstall apps instead of deleting).</summary>
    Careful,
    /// <summary>Windows needs it: never delete here.</summary>
    System,
    Unknown,
}

public sealed record Identity(string Label, Safety Safety);

/// <summary>Says in plain words what a big folder or file is, and whether it is safe to remove.</summary>
public static class FolderIdentity
{
    public static Identity Identify(string path, bool isFolder, string windowsDir, string userProfile)
    {
        var p = path.Replace('/', '\\').TrimEnd('\\');
        var name = p[(p.LastIndexOf('\\') + 1)..];
        var lower = p.ToLowerInvariant();
        var win = windowsDir.TrimEnd('\\').ToLowerInvariant();
        var user = userProfile.TrimEnd('\\').ToLowerInvariant();
        bool Is(string s) => lower == s.ToLowerInvariant();
        bool Has(string s) => lower.Contains(s.ToLowerInvariant());
        bool In(string s) => MoveRules.IsInside(lower, s.ToLowerInvariant());

        if (!isFolder)
        {
            switch (name.ToLowerInvariant())
            {
                case "pagefile.sys": return new(L.P("Virtual memory ng Windows (huwag burahin)", "Windows virtual memory (don't delete)"), Safety.System);
                case "swapfile.sys": return new(L.P("Swap file ng Windows (huwag burahin)", "Windows swap file (don't delete)"), Safety.System);
                case "hiberfil.sys": return new(L.P("Hibernate file. Para tanggalin: patakbuhin ang \"powercfg /h off\" bilang admin", "Hibernate file. To remove: run \"powercfg /h off\" as admin"), Safety.System);
            }
        }

        if (Is(win) || In(win))
        {
            if (Has("\\winsxs")) return new(L.P("Mga component ng Windows (gamitin ang Disk Cleanup, huwag burahin)", "Windows components (use Disk Cleanup, don't delete)"), Safety.System);
            if (Has("\\softwaredistribution\\download")) return new(L.P("Download ng Windows Update (nililinis ng Cleaner)", "Windows Update downloads (Cleaner removes them)"), Safety.Safe);
            if (Has("\\softwaredistribution")) return new(L.P("Mga file ng Windows Update", "Windows Update files"), Safety.System);
            if (Has("\\temp")) return new(L.P("Temp files ng Windows (nililinis ng Cleaner)", "Windows temp files (Cleaner removes them)"), Safety.Safe);
            if (Has("\\installer")) return new(L.P("Installer cache ng mga program (huwag burahin)", "Program installer cache (don't delete)"), Safety.System);
            return new(L.P("System files ng Windows", "Windows system files"), Safety.System);
        }
        if (Has("\\system volume information")) return new(L.P("System Restore points", "System Restore points"), Safety.System);
        if (Has("\\$recycle.bin")) return new(L.P("Recycle Bin (i-empty sa Cleaner)", "Recycle Bin (empty it in Cleaner)"), Safety.Safe);
        if (name.Equals("Windows.old", StringComparison.OrdinalIgnoreCase))
            return new(L.P("Lumang Windows install. Alisin gamit ang Disk Cleanup", "Old Windows install. Remove with Disk Cleanup"), Safety.Careful);
        if (Has("\\recovery") && lower.Length <= 12) return new(L.P("Recovery ng Windows", "Windows recovery"), Safety.System);

        // Games
        if (Has("\\steamapps\\shadercache")) return new(L.P("Shader cache ng Steam (puwedeng burahin, gagawin ulit)", "Steam shader cache (safe, rebuilds)"), Safety.Safe);
        if (Has("\\steamapps\\downloading")) return new(L.P("Steam download na hindi pa tapos", "Unfinished Steam downloads"), Safety.Careful);
        if (Has("\\steamapps\\common")) return new(L.P("Laro sa Steam. Puwedeng ilipat sa ibang drive", "Steam game. You can move it to another drive"), Safety.Careful);
        if (Has("\\steamapps") || Has("\\steam")) return new(L.P("Steam at mga laro nito", "Steam and its games"), Safety.Careful);
        if (Has("mir4") || Has("wemade")) return new(L.P("MIR4 / Wemade. Puwedeng ilipat sa ibang drive", "MIR4 / Wemade. You can move it to another drive"), Safety.Careful);
        if (Has("\\epic games")) return new(L.P("Laro sa Epic Games", "Epic Games game"), Safety.Careful);
        if (Has("\\riot games")) return new(L.P("Riot Games (Valorant, LoL)", "Riot Games (Valorant, LoL)"), Safety.Careful);
        if (Has("\\garena")) return new(L.P("Garena at mga laro nito", "Garena and its games"), Safety.Careful);
        if (Has("\\games") || Has("\\xboxgames")) return new(L.P("Mga laro", "Games"), Safety.Careful);

        // Caches in the user profile
        if (Has("\\appdata\\local\\temp")) return new(L.P("Temporary files (nililinis ng Cleaner)", "Temporary files (Cleaner removes them)"), Safety.Safe);
        if (Has("\\cache") || Has("\\code cache") || Has("\\gpucache") || Has("\\cache2"))
            return new(L.P("Cache (puwedeng burahin, gagawin ulit)", "Cache (safe, rebuilds)"), Safety.Safe);
        if (Has("\\crashdumps") || Has("\\minidump") || Has("\\microsoft\\windows\\wer")) return new(L.P("Crash reports (puwedeng burahin)", "Crash reports (safe to delete)"), Safety.Safe);
        if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) return new(L.P("Mga package ng Node.js (ibabalik ng npm install)", "Node.js packages (npm install brings them back)"), Safety.Careful);
        if (Has("\\google\\chrome")) return new(L.P("Data ng Chrome", "Chrome data"), Safety.Careful);
        if (Has("\\microsoft\\edge")) return new(L.P("Data ng Edge", "Edge data"), Safety.Careful);
        if (Has("\\mozilla")) return new(L.P("Data ng Firefox", "Firefox data"), Safety.Careful);
        if (Has("\\packages") && In(user + "\\appdata\\local")) return new(L.P("Data ng mga Microsoft Store app", "Microsoft Store app data"), Safety.Careful);

        // Program folders
        if (Has("\\windowsapps")) return new(L.P("Mga Microsoft Store app (i-uninstall sa Settings)", "Microsoft Store apps (uninstall in Settings)"), Safety.System);
        if (name.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) && lower.Length <= 25)
            return new(L.P("Mga naka-install na program (i-uninstall, huwag burahin)", "Installed programs (uninstall, don't delete)"), Safety.Careful);
        if (Has("\\program files")) return new(L.P("Naka-install na program. I-uninstall o ilipat, huwag burahin", "Installed program. Uninstall or move it, don't delete"), Safety.Careful);
        if (Has("\\programdata")) return new(L.P("Shared data ng mga app", "Shared app data"), Safety.Careful);

        // Personal folders
        if (Is(user)) return new(L.P("Folder mo (user profile)", "Your user folder"), Safety.Careful);
        foreach (var (folder, fil, en) in new[]
        {
            ("downloads", "Mga download mo (tingnan bago burahin)", "Your downloads (check before deleting)"),
            ("documents", "Mga dokumento mo", "Your documents"),
            ("pictures", "Mga picture mo", "Your pictures"),
            ("videos", "Mga video mo", "Your videos"),
            ("music", "Mga kanta mo", "Your music"),
            ("desktop", "Desktop mo", "Your desktop"),
            ("onedrive", "OneDrive files", "OneDrive files"),
        })
            if (Is(user + "\\" + folder)) return new(L.P(fil, en), Safety.Careful);
        if (Is(user + "\\appdata")) return new(L.P("Settings at data ng mga app", "App settings and data"), Safety.Careful);
        if (Is(user + "\\appdata\\local")) return new(L.P("Data at cache ng mga app", "App data and caches"), Safety.Careful);
        if (Is(user + "\\appdata\\roaming")) return new(L.P("Settings ng mga app", "App settings"), Safety.Careful);

        if (!isFolder)
        {
            var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
            switch (ext)
            {
                case ".iso": case ".img": return new(L.P("Disk image (ISO)", "Disk image (ISO)"), Safety.Careful);
                case ".zip": case ".rar": case ".7z": return new(L.P("Naka-zip na file", "Archive"), Safety.Careful);
                case ".exe": case ".msi":
                    return Has("\\downloads") ? new(L.P("Installer na na-download (puwedeng burahin kung naka-install na)", "Downloaded installer (safe if already installed)"), Safety.Careful)
                                              : new(L.P("Program", "Program"), Safety.Careful);
                case ".mp4": case ".mkv": case ".avi": case ".mov": return new(L.P("Video", "Video"), Safety.Careful);
                case ".vhd": case ".vhdx": case ".vmdk": return new(L.P("Virtual disk", "Virtual disk"), Safety.Careful);
                case ".pak": case ".ucas": case ".utoc": case ".bundle": return new(L.P("File ng laro", "Game data file"), Safety.Careful);
                case ".tmp": case ".log": case ".dmp": return new(L.P("Temp, log o crash file", "Temp, log or crash file"), Safety.Safe);
            }
        }
        return new(isFolder ? L.P("Folder", "Folder") : L.P("File", "File"), Safety.Unknown);
    }

    /// <summary>Delete (to Recycle Bin) is offered only where it can't break Windows or an installed app.</summary>
    public static bool CanDelete(string path, Identity id, string windowsDir, string userProfile)
    {
        if (id.Safety == Safety.System) return false;
        var p = path.Replace('/', '\\').TrimEnd('\\');
        if (p.Length <= 3) return false;
        if (MoveRules.IsInside(p, windowsDir)) return false;
        foreach (var root in new[] { "\\Program Files", "\\Program Files (x86)", "\\ProgramData" })
            if (MoveRules.IsInside(p, p[..2] + root)) return false;
        // The profile and its top folders themselves stay; things inside them can go.
        var user = userProfile.TrimEnd('\\');
        if (string.Equals(p, user, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(System.IO.Path.GetDirectoryName(p), user, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(p, user + "\\AppData\\Local", StringComparison.OrdinalIgnoreCase) || string.Equals(p, user + "\\AppData\\Roaming", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.EndsWith("\\Temp", StringComparison.OrdinalIgnoreCase)) return false; // use the Cleaner for that
        return MoveRules.WhyNot(p, windowsDir, userProfile) is null;
    }
}
