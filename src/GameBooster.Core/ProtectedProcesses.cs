namespace GameBooster.Core;

/// <summary>
/// The locked "Huwag galawin" list. Freezing any of these can hang Windows,
/// kill audio/network/input, trip anti-cheat, or break the game's launcher.
/// Users cannot remove entries from this list.
/// </summary>
public static class ProtectedProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows core
        "system", "idle", "registry", "memory compression", "secure system",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "taskhostw",
        "ctfmon", "conhost", "dllhost", "runtimebroker", "audiodg", "spoolsv",
        "wmiprvse", "searchhost", "searchapp", "startmenuexperiencehost",
        "shellexperiencehost", "textinputhost", "tabtip", "lockapp",
        "applicationframehost", "systemsettings", "securityhealthsystray",
        "securityhealthservice", "msmpeng", "nissrv", "mpdefendercoreservice",
        "smartscreen", "sgrmbroker", "useroobebroker", "taskmgr", "werfault",
        "consent", "logonui", "userinit", "dashost", "wudfhost", "mousocoreworker",
        "widgets", "widgetservice", "phoneexperiencehost", "crossdeviceresume",

        // GPU and audio drivers
        "nvcontainer", "nvdisplay.container", "nvidia share", "nvidia web helper",
        "nvsphelper64", "radeonsoftware", "amdrsserv", "amdow", "atieclxx", "atiesrxx",
        "igfxem", "igfxhk", "igfxtray", "igfxcuiservice", "rtkaudiouniversalservice",
        "rtkngui64", "ravbg64", "nahimicsvc64", "nahimicsvc32",

        // Anti-cheat: touching these can get a player flagged
        "vgc", "vgtray", "easyanticheat", "easyanticheat_eos", "beservice",
        "faceitclient", "faceit", "xigncode", "nprotect", "gameguard", "ace-tray",
        "acebase", "sguard64",

        // Game launchers: many games stop if their launcher is frozen
        "steam", "steamservice", "steamwebhelper", "epicgameslauncher",
        "epicwebhelper", "riotclientservices", "riotclientux", "riotclientcrashhandler",
        "battle.net", "agent", "eadesktop", "eabackgroundservice", "origin",
        "upc", "ubisoftconnect", "uplaywebcore", "galaxyclient", "xboxapp",
        "gamingservices", "gamingservicesnet", "xboxpcapp",

        // Mouse, keyboard, headset and overlay tools: freezing them breaks macros, audio or FPS display
        "lghub", "lghub_agent", "lghub_updater", "lghub_system_tray", "razer synapse service",
        "razer synapse 3", "rzsdkservice", "razercentralservice", "icue", "steelseriesgg",
        "steelseriesengine", "steelseriesprism", "armourycrate.service", "armourycrateservice",
        "msiafterburner", "rtss", "nvidia overlay", "voicemeeter", "voicemeeterpro", "voicemeeter8x64",

        // The booster itself
        "gamebooster",
    };

    public static bool Contains(string processName) =>
        Names.Contains(Normalize(processName));

    public static IReadOnlyCollection<string> All => Names;

    /// <summary>Lower-case name without a trailing ".exe".</summary>
    public static string Normalize(string name)
    {
        var n = name.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            n = n[..^4];
        return n.ToLowerInvariant();
    }
}
