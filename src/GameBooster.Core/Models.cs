namespace GameBooster.Core;

/// <summary>Boost level. Max is planned for Phase 2.</summary>
public enum BoostProfile
{
    Medium,
    High,
}

public enum ProcessCategory
{
    /// <summary>System, security, driver, launcher or the booster itself. Never touched.</summary>
    Protected,
    /// <summary>User chose to keep it running (e.g. Discord, music).</summary>
    Whitelisted,
    /// <summary>A game from the Games list.</summary>
    Game,
    /// <summary>Background user app with no window. Safe to freeze.</summary>
    SafeToFreeze,
    /// <summary>User app with a window (browser, etc.). Can be frozen in High.</summary>
    CanFreeze,
}

public enum GamePriority
{
    Normal,
    AboveNormal,
    High,
}

/// <summary>A snapshot of one running process, independent of the OS API.</summary>
public sealed record ProcInfo(
    int Pid,
    string Name,
    int SessionId,
    long WorkingSetBytes,
    bool HasWindow,
    string? Path,
    double CpuPercent = 0);

public sealed class GameEntry
{
    public string Name { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string? Arguments { get; set; }
    public BoostProfile Profile { get; set; } = BoostProfile.High;

    /// <summary>Process name to watch (without .exe). Defaults to the exe's name.</summary>
    public string ProcessName
    {
        get
        {
            var file = ExePath[(ExePath.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
            var dot = file.LastIndexOf('.');
            return dot > 0 ? file[..dot] : file;
        }
    }
}

public sealed class AppSettings
{
    public List<GameEntry> Games { get; set; } = new();

    /// <summary>Apps the booster must never freeze, by process name.</summary>
    public List<string> Whitelist { get; set; } = new() { "discord", "spotify", "obs64" };

    public BoostProfile DefaultProfile { get; set; } = BoostProfile.High;

    /// <summary>Turn off on very old PCs so the animation itself costs nothing.</summary>
    public bool Animations { get; set; } = true;

    public bool DarkMode { get; set; } = true;

    /// <summary>Picture files the user picked. Never shipped with the app.</summary>
    public List<string> Wallpapers { get; set; } = new();
    public int WallpaperSeconds { get; set; } = 12;
    public bool ElectricEffect { get; set; } = true;

    /// <summary>True once the built-in wallpapers were set up on first run.</summary>
    public bool WallpaperDefaultsApplied { get; set; }

    /// <summary>How solid the panels are over a wallpaper, 40 to 100 percent.</summary>
    public int PanelOpacity { get; set; } = 72;

    /// <summary>Apps pinned to the side panel (games are shown there too).</summary>
    public List<QuickApp> QuickApps { get; set; } = new();
    public bool SideExpanded { get; set; }

    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>Minimize goes to the tray instead of the taskbar.</summary>
    public bool MinimizeToTray { get; set; } = true;
    /// <summary>The X button hides to the tray; Exit is in the tray menu.</summary>
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    /// <summary>Exe path whose tray icon we already set to always show (Windows 11).</summary>
    public string? TrayPinnedPath { get; set; }

    /// <summary>"fil" or "en".</summary>
    public string Language { get; set; } = "en";
    /// <summary>v0.6.0 made English the default once; after that the user's pick stays.</summary>
    public bool EnglishDefaultApplied { get; set; }
    public bool StartWithWindows { get; set; }

    public bool EdgePanel { get; set; } = true;
    /// <summary>"Right", "Left" or "Bottom" (landscape row).</summary>
    public string EdgeDock { get; set; } = "Right";
    /// <summary>Where the handle sits along the edge, 0 to 1.</summary>
    public double EdgePos { get; set; } = 0.35;
    public bool Sounds { get; set; } = true;
    public bool LaunchAnimation { get; set; } = true;
    /// <summary>Boost on its own when the PC slows down.</summary>
    public bool AutoBoost { get; set; } = true;
    /// <summary>"Refresh" (clean RAM only, nothing frozen), "Medium" or "High".</summary>
    public string AutoBoostLevel { get; set; } = "Refresh";
    public bool AutoBoostNotify { get; set; } = true;
    /// <summary>Dim the screen and show a clock when nobody uses the PC.</summary>
    public bool IdleScreen { get; set; } = true;
    /// <summary>While boosted: Defender scans use little CPU, scheduled scans and maintenance wait.</summary>
    public bool SecurityGameMode { get; set; } = true;
    /// <summary>While playing: Defender skips the game's folder (asked once; off by default).</summary>
    public bool ExcludeGameFolder { get; set; }
    /// <summary>When started with Windows, wait this long before loading (seconds).</summary>
    public int StartupDelaySeconds { get; set; } = 45;
    public int IdleMinutes { get; set; } = 3;
    /// <summary>Laptop backlight while dimmed, in percent.</summary>
    public int IdleBrightness { get; set; } = 10;
    public bool IdleClock { get; set; } = true;
    /// <summary>Clock animation: Drift, Bounce, Breathe, Float or Drop.</summary>
    public string? IdleClockStyle { get; set; } = "Drift";
    /// <summary>Count input from a phone remote / remote-desktop app (TanawPC, AnyDesk...) as someone using the PC.</summary>
    public bool IdleCountRemote { get; set; } = true;

    // Screen recorder
    public string RecMode { get; set; } = "Record";
    public int RecFps { get; set; } = 30;
    public bool RecLight { get; set; }
    public int RecMonitor { get; set; }
    public bool RecSystemAudio { get; set; } = true;
    public string? RecMic { get; set; }
    public string? RecFolder { get; set; }
    /// <summary>Encoder that worked on this PC, and the settings it was tested with ("fps|light|monitor").</summary>
    public string? RecPipeline { get; set; }
    public string? RecPipelineKey { get; set; }
    public string LiveServer { get; set; } = "";
    /// <summary>Stream key, encrypted for this Windows user (DPAPI).</summary>
    public string? LiveKeyProtected { get; set; }
    public int LiveKbps { get; set; } = 4500;
    /// <summary>Brightness to put back if the app closed while the screen was dimmed.</summary>
    public int? IdleRestoreBrightness { get; set; }
    public int LastRating { get; set; }
}

public sealed class QuickApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>Circle color on the edge panel, like "#2196F3". Empty picks one by position.</summary>
    public string? Color { get; set; }
    /// <summary>Boost (default profile) before opening, like a game.</summary>
    public bool Boost { get; set; }
}

/// <summary>Processes the booster froze, saved to disk so a crash can still restore them.</summary>
public sealed class FrozenState
{
    public List<FrozenProc> Processes { get; set; } = new();
    public string? PreviousPowerPlan { get; set; }
    public List<string> StoppedServices { get; set; } = new();
    /// <summary>Defender scan settings before the boost (null = not changed).</summary>
    public int? DefenderCpuLoad { get; set; }
    public bool? DefenderLowCpuPriority { get; set; }
    /// <summary>Game folders added to Defender's exclusions for the boost only.</summary>
    public List<string> DefenderExclusions { get; set; } = new();
    public List<string> DisabledTasks { get; set; } = new();

    public bool IsEmpty =>
        Processes.Count == 0 && PreviousPowerPlan is null && StoppedServices.Count == 0
        && DefenderCpuLoad is null && DefenderLowCpuPriority is null && DefenderExclusions.Count == 0 && DisabledTasks.Count == 0;
}

public sealed record FrozenProc(int Pid, string Name);
