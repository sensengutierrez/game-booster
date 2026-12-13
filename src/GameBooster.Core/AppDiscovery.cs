using System.Text.RegularExpressions;

namespace GameBooster.Core;

/// <summary>An installed app or game found on the PC.</summary>
public sealed record InstalledApp(string Name, string? Exe, string? Folder, string Source, string? SteamAppId = null,
    string? Uninstall = null, string? Publisher = null);

/// <summary>Text parsing and exe-guessing used to find installed apps. Pure, so it can be tested.</summary>
public static class AppDiscovery
{
    private static readonly Regex KeyValue = new("\"(?<k>[^\"]+)\"\\s+\"(?<v>(?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

    /// <summary>All values of a key in Steam's VDF/ACF text (libraryfolders.vdf, appmanifest_*.acf).</summary>
    public static List<string> VdfValues(string text, string key) =>
        KeyValue.Matches(text)
            .Where(m => string.Equals(m.Groups["k"].Value, key, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Groups["v"].Value.Replace("\\\\", "\\"))
            .ToList();

    public static (string? appId, string? name, string? installDir) ParseAcf(string text) =>
        (VdfValues(text, "appid").FirstOrDefault(), VdfValues(text, "name").FirstOrDefault(), VdfValues(text, "installdir").FirstOrDefault());

    /// <summary>Steam tools that aren't games.</summary>
    public static bool IsSteamTool(string name) =>
        Regex.IsMatch(name, "redistributable|steamworks|proton|steam linux runtime|directx|vc\\+\\+|soundtrack|dedicated server|sdk",
            RegexOptions.IgnoreCase);

    /// <summary>Entries from "Apps & features" that aren't apps a person launches.</summary>
    public static bool IsNoise(string name) =>
        Regex.IsMatch(name,
            "^(update for|security update|hotfix)|\\(KB\\d+\\)|redistributable|runtime|\\bdriver\\b|chipset|\\bsdk\\b|framework|visual c\\+\\+|webview2 runtime|windows software development|^microsoft (edge update|update health)|bonjour|vs_|\\binstaller\\b",
            RegexOptions.IgnoreCase);

    private static readonly Regex BadExe = new(
        "unins|uninst|setup|install|crash|report|redist|vc_?redist|dxsetup|directx|helper|updater|update|ue4prereq|prereq|easyanticheat|battleye|eac_|cefprocess|cef_|webhelper|errorreport|bugreport|diagnostic|benchmark|config|launcherpatcher|7z|unitycrash|dotnet",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Score for "is this the exe that starts the game or app?". Higher is better; below 0 means never.
    /// Prefers exes near the top of the folder whose name looks like the game's name.
    /// </summary>
    public static int ExeScore(string relativePath, string appName, long bytes)
    {
        var file = relativePath[(relativePath.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        var stem = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        if (BadExe.IsMatch(stem)) return -1;
        var depth = relativePath.Count(c => c == '\\' || c == '/');
        var score = 50 - depth * 12;
        string Squash(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
        var n = Squash(appName);
        var st = Squash(stem.Replace("-Win64-Shipping", "").Replace("-Shipping", ""));
        if (n.Length > 0 && st.Length > 0)
        {
            if (n == st) score += 60;
            else if (n.Contains(st) || st.Contains(n)) score += 35;
            else if (n.Length >= 3 && st.Length >= 3 && n[..3] == st[..3]) score += 15;
        }
        if (stem.Contains("launcher", StringComparison.OrdinalIgnoreCase)) score += 5;
        if (bytes > 20L << 20) score += 10;
        if (bytes < 200 * 1024) score -= 10;
        return score;
    }

    private static readonly HashSet<string> SubFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "bin32", "bin64", "binaries", "win64", "win32", "x64", "x86", "amd64", "release", "shipping",
        "client", "game", "app", "launcher", "windows", "windowsnoeditor", "data", "exe",
    };

    private static readonly string[] Containers =
    {
        "program files", "program files (x86)", "common", "steamapps", "steamlibrary", "games", "game",
        "epic games", "riot games", "garena", "wemade", "xboxgames", "users", "appdata", "local", "roaming", "programs",
    };

    /// <summary>
    /// The whole game's folder from the folder of its exe. Unreal games keep the exe deep inside
    /// (MIR4\MIR4\Binaries\Win64), so moving only that folder would leave most of the game behind.
    /// Walks up past folders like Binaries/Win64/bin, and past the Unreal project folder when an
    /// "Engine" folder sits beside it. Never goes up into Program Files, steamapps\common and similar.
    /// </summary>
    public static string InstallRoot(string folder, Func<string, bool> dirExists)
    {
        var f = folder.Replace('/', '\\').TrimEnd('\\');
        string? Parent(string p)
        {
            var i = p.LastIndexOf('\\');
            return i > 2 ? p[..i] : null;
        }
        string Name(string p) => p[(p.LastIndexOf('\\') + 1)..];
        bool IsContainer(string? p) => p is null || p.Length <= 3 || Containers.Contains(Name(p).ToLowerInvariant());

        // Up past Binaries\Win64 and the like, and past a "...Launcher" folder (C:\Wemade\Mir4Global\Mir4Launcher).
        while ((SubFolders.Contains(Name(f)) || Name(f).EndsWith("launcher", StringComparison.OrdinalIgnoreCase)) && !IsContainer(Parent(f)))
            f = Parent(f)!;
        // Unreal: <Root>\<Project>\Binaries + <Root>\Engine. The game is <Root>.
        var up = Parent(f);
        if (!IsContainer(up) && dirExists(up + "\\Engine") && !string.Equals(Name(f), "Engine", StringComparison.OrdinalIgnoreCase))
            f = up!;
        return f;
    }

    /// <summary>The exe path from a registry DisplayIcon value like "\"C:\\App\\app.exe\",0".</summary>
    public static string? ExeFromIcon(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon)) return null;
        var s = displayIcon.Trim();
        var comma = s.LastIndexOf(',');
        if (comma > 2 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma];
        s = s.Trim().Trim('"');
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !BadExe.IsMatch(s[(s.LastIndexOf('\\') + 1)..]) ? s : null;
    }
}
