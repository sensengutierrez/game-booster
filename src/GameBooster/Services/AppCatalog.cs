using System.IO;
using GameBooster.Core;
using Microsoft.Win32;

namespace GameBooster.Services;

/// <summary>
/// Finds the apps and games on this PC: Steam games (every library), installed programs
/// (the "Apps &amp; features" list) and Start menu shortcuts. Merged so each app shows once.
/// </summary>
public static class AppCatalog
{
    public const string SteamSource = "Steam", InstalledSource = "Installed", StartSource = "Start menu";

    public static List<InstalledApp> Find()
    {
        var all = new List<InstalledApp>();
        try { all.AddRange(Steam()); } catch { }
        try { all.AddRange(Registry()); } catch { }
        try { all.AddRange(StartMenu()); } catch { }

        // One entry per exe; Steam knows games best, then the Start menu, then the registry.
        var result = new List<InstalledApp>();
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in all)
        {
            if (a.Exe is not null && !exes.Add(a.Exe)) { FillFolder(result, a); continue; }
            if (names.TryGetValue(a.Name, out var i))
            {
                // Same name: keep the first, but borrow what it is missing.
                var old = result[i];
                result[i] = old with { Exe = old.Exe ?? a.Exe, Folder = old.Folder ?? a.Folder, Uninstall = old.Uninstall ?? a.Uninstall, Publisher = old.Publisher ?? a.Publisher };
                if (a.Exe is not null) exes.Add(a.Exe);
                continue;
            }
            names[a.Name] = result.Count;
            result.Add(a);
        }
        return result.OrderBy(a => a.Source == SteamSource ? 0 : 1).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void FillFolder(List<InstalledApp> list, InstalledApp a)
    {
        var i = list.FindIndex(x => string.Equals(x.Exe, a.Exe, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) list[i] = list[i] with { Folder = list[i].Folder ?? a.Folder, Uninstall = list[i].Uninstall ?? a.Uninstall, Publisher = list[i].Publisher ?? a.Publisher };
    }

    // ---------- Steam ----------

    private static IEnumerable<InstalledApp> Steam()
    {
        var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                    ?? Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (string.IsNullOrWhiteSpace(steam)) yield break;
        steam = steam.Replace('/', '\\');
        var libs = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf)) libs.AddRange(AppDiscovery.VdfValues(File.ReadAllText(vdf), "path"));

        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                InstalledApp? item = null;
                try
                {
                    var (id, name, dir) = AppDiscovery.ParseAcf(File.ReadAllText(acf));
                    if (name is null || dir is null || AppDiscovery.IsSteamTool(name)) continue;
                    var folder = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(folder)) continue;
                    item = new InstalledApp(name, GuessExe(folder, name), folder, SteamSource, id);
                }
                catch { }
                if (item is not null) yield return item;
            }
        }
    }

    // ---------- Apps & features ----------

    private static IEnumerable<InstalledApp> Registry()
    {
        var views = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
        };
        var steamCommon = "\\steamapps\\common\\";
        foreach (var (hive, view) in views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var un = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (un is null) continue;
            foreach (var sub in un.GetSubKeyNames())
            {
                InstalledApp? item = null;
                try
                {
                    using var k = un.OpenSubKey(sub);
                    if (k is null) continue;
                    var name = (k.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrWhiteSpace(name) || AppDiscovery.IsNoise(name)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (k.GetValue("ParentKeyName") is string) continue;
                    var loc = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"').TrimEnd('\\');
                    var exe = AppDiscovery.ExeFromIcon(k.GetValue("DisplayIcon") as string);
                    if (exe is not null && !File.Exists(exe)) exe = null;
                    if (string.IsNullOrWhiteSpace(loc) || !Directory.Exists(loc)) loc = exe is not null ? Root(Path.GetDirectoryName(exe)) : null;
                    if (loc is not null && loc.Contains(steamCommon, StringComparison.OrdinalIgnoreCase)) continue; // Steam list has it
                    if (loc is not null && loc.Length <= 3) loc = null;
                    exe ??= loc is not null ? GuessExe(loc, name) : null;
                    if (exe is null && loc is null) continue;
                    item = new InstalledApp(name, exe, loc, InstalledSource,
                        Uninstall: (k.GetValue("UninstallString") as string)?.Trim(), Publisher: (k.GetValue("Publisher") as string)?.Trim());
                }
                catch { }
                if (item is not null) yield return item;
            }
        }
    }

    // ---------- Start menu ----------

    private static IEnumerable<InstalledApp> StartMenu()
    {
        var shell = Type.GetTypeFromProgID("WScript.Shell");
        dynamic? ws = shell is not null ? Activator.CreateInstance(shell) : null;
        if (ws is null) yield break;
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            IEnumerable<string> links;
            try { links = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories).ToList(); } catch { continue; }
            foreach (var lnk in links)
            {
                InstalledApp? item = null;
                try
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (System.Text.RegularExpressions.Regex.IsMatch(name, "uninstall|readme|help|manual|website|documentation|release notes|license", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                    string target = ws.CreateShortcut(lnk).TargetPath;
                    if (string.IsNullOrWhiteSpace(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
                    if (MoveRules.IsInside(target, win)) continue; // Windows tools
                    if (AppDiscovery.ExeScore(Path.GetFileName(target), name, 1 << 20) < 0) continue;
                    item = new InstalledApp(name, target, Root(Path.GetDirectoryName(target)), StartSource);
                }
                catch { }
                if (item is not null) yield return item;
            }
        }
    }

    /// <summary>The game's whole folder, not just the folder its exe sits in.</summary>
    public static string? Root(string? folder) => folder is null ? null : AppDiscovery.InstallRoot(folder, Directory.Exists);

    /// <summary>Best guess at the exe that starts the app, looking up to 3 folders deep.</summary>
    public static string? GuessExe(string folder, string name)
    {
        string? best = null;
        var bestScore = int.MinValue;
        var stack = new Stack<(string dir, int depth)>();
        stack.Push((folder, 0));
        var seen = 0;
        while (stack.Count > 0 && seen < 400)
        {
            var (dir, depth) = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.exe"))
                {
                    seen++;
                    long len;
                    try { len = new FileInfo(f).Length; } catch { len = 0; }
                    var s = AppDiscovery.ExeScore(Path.GetRelativePath(folder, f), name, len);
                    if (s >= 0 && s > bestScore) { bestScore = s; best = f; }
                }
                if (depth < 3)
                    foreach (var d in Directory.EnumerateDirectories(dir))
                        if (!new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) stack.Push((d, depth + 1));
            }
            catch { }
        }
        return best;
    }
}
