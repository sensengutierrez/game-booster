using System.IO;
using GameBooster.Core;
using Microsoft.Win32;

namespace GameBooster.Services;

public enum OrphanKind { Shortcut, Registry, Folder }

/// <summary>Something an already-removed app left behind.</summary>
public sealed record Orphan(string Name, OrphanKind Kind, string Location, DateTime? Modified, long Bytes, string Why,
    RegistryHive Hive = RegistryHive.CurrentUser, RegistryView View = RegistryView.Default, string? RegKey = null)
{
    public bool NeedsAdmin => Kind == OrphanKind.Registry && Hive == RegistryHive.LocalMachine
                              || Kind != OrphanKind.Registry && (AppMover.NeedsAdmin(Location) || Location.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Finds leftovers of apps that are gone: shortcuts whose app no longer exists, "Apps &amp; features"
/// entries whose app folder and uninstaller are both gone, and data folders named after those apps.
/// Anything that still belongs to an installed app is left out.
/// </summary>
public static class OrphanScan
{
    public static List<Orphan> Run()
    {
        var result = new List<Orphan>();
        var installed = SafeInstalled();
        var installedNames = new HashSet<string>(installed.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        bool StillInstalled(string name) =>
            installedNames.Contains(name) || installed.Any(a => a.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) && name.Length >= 4);

        // 1. Shortcuts pointing at nothing (and not fixable by pointing at a newer version).
        var goneNames = new List<string>();
        foreach (var s in ShortcutCheck.Scan().Where(s => s.TargetMissing && !s.CanFix))
        {
            FileInfo fi = new(s.Lnk);
            result.Add(new(s.Name, OrphanKind.Shortcut, s.Lnk, fi.Exists ? fi.LastWriteTime : null, fi.Exists ? fi.Length : 0,
                L.P($"Wala na ang app: {s.Target}", $"App is gone: {s.Target}")));
            goneNames.Add(s.Name);
        }

        // 2. Apps & features entries whose folder and uninstaller are both gone.
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var un = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (un is null) continue;
                foreach (var sub in un.GetSubKeyNames())
                {
                    try
                    {
                        using var k = un.OpenSubKey(sub);
                        var name = (k?.GetValue("DisplayName") as string)?.Trim();
                        if (k is null || string.IsNullOrEmpty(name) || k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                        var uninstall = k.GetValue("UninstallString") as string;
                        if (string.IsNullOrWhiteSpace(uninstall) || uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) continue; // MSI keeps its own records
                        var exe = ExePart(uninstall);
                        var loc = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                        if (exe is null || File.Exists(exe)) continue;
                        if (!string.IsNullOrEmpty(loc) && Directory.Exists(loc)) continue;
                        var root2 = Path.GetPathRoot(exe);
                        if (string.IsNullOrEmpty(root2) || !Directory.Exists(root2)) continue; // drive away
                        var keyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + sub;
                        result.Add(new(name, OrphanKind.Registry, (hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + keyPath, null, 0,
                            L.P("Nakalista pa sa Apps & features pero wala na ang app at uninstaller nito", "Still listed in Apps & features but the app and its uninstaller are gone"),
                            hive, view, keyPath));
                        goneNames.Add(name);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // 3. Data folders named after those gone apps (only when no installed app has that name).
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var name in goneNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (StillInstalled(name)) continue;
            foreach (var c in Leftovers.Candidates(name, null, null,
                         Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), local,
                         Path.Combine(Path.GetDirectoryName(local)!, "LocalLow"),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                         Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(user, "Saved Games")))
            {
                if (c.IsSave || !Directory.Exists(c.Path) || AppMover.IsLink(c.Path)) continue;
                if (MoveRules.WhyNot(c.Path, win, user) is not null) continue;
                if (result.Any(r => string.Equals(r.Location, c.Path, StringComparison.OrdinalIgnoreCase))) continue;
                if (installed.Any(a => a.Folder is not null && (MoveRules.IsInside(a.Folder, c.Path) || MoveRules.IsInside(c.Path, a.Folder)))) continue;
                var di = new DirectoryInfo(c.Path);
                result.Add(new(di.Name, OrphanKind.Folder, c.Path, di.LastWriteTime, AppMover.Measure(c.Path).bytes,
                    L.P($"Naiwang data ng {name} ({c.Kind})", $"Data left by {name} ({c.Kind})")));
            }
        }

        // 4. Empty folders in the program folders (an uninstaller left the folder behind).
        foreach (var rootDir in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(local, "Programs"),
        }.Where(d => d.Length > 0 && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(rootDir).ToList(); } catch { continue; }
            foreach (var d in dirs)
            {
                try
                {
                    if (AppMover.IsLink(d) || MoveRules.WhyNot(d, win, user) is not null || IsSystemOwned(d)) continue;
                    if (Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any()) continue;
                    var di = new DirectoryInfo(d);
                    result.Add(new(di.Name, OrphanKind.Folder, d, di.LastWriteTime, 0, L.P("Walang laman na folder ng naalis na app", "Empty folder of a removed app")));
                }
                catch { }
            }
        }
        return result;
    }

    /// <summary>
    /// Folders Windows itself owns (ModifiableWindowsApps, WindowsApps, Windows Defender...). They look
    /// empty but Windows keeps them on purpose, and only TrustedInstaller may touch them.
    /// </summary>
    private static bool IsSystemOwned(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd('\\'));
        if (name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
            || name.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)
            || name is "Internet Explorer" or "Common Files" or "Reference Assemblies" or "MSBuild" or "Uninstall Information" or "dotnet" or "PackageManagement" or "ModifiableWindowsApps")
            return true;
        try
        {
            var di = new DirectoryInfo(dir);
            if (di.Attributes.HasFlag(FileAttributes.System)) return true;
            var owner = di.GetAccessControl().GetOwner(typeof(System.Security.Principal.NTAccount))?.Value ?? "";
            if (owner.Contains("TrustedInstaller", StringComparison.OrdinalIgnoreCase) || owner.StartsWith("NT AUTHORITY\\SYSTEM", StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch { return true; } // can't tell: leave it alone
        return false;
    }

    private static List<InstalledApp> SafeInstalled()
    {
        try { return AppCatalog.Find(); } catch { return new(); }
    }

    private static string? ExePart(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"')) { var e = cmd.IndexOf('"', 1); return e > 0 ? cmd[1..e] : null; }
        var i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? cmd[..(i + 4)] : null;
    }

    /// <summary>Deletes for good. Returns the ones that failed, by location, with why and what to do.</summary>
    public static Dictionary<string, string> Delete(IEnumerable<Orphan> items)
    {
        var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in items)
        {
            try
            {
                switch (o.Kind)
                {
                    case OrphanKind.Shortcut:
                        File.SetAttributes(o.Location, FileAttributes.Normal);
                        File.Delete(o.Location);
                        break;
                    case OrphanKind.Registry:
                        using (var root = RegistryKey.OpenBaseKey(o.Hive, o.View))
                            root.DeleteSubKeyTree(o.RegKey!, false);
                        break;
                    case OrphanKind.Folder:
                        DeleteForever(o.Location);
                        break;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) { errors[o.Location] = ErrorText.Explain(ex, o.Name); }
        }
        return errors;
    }

    private static void DeleteForever(string folder)
    {
        foreach (var e in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) { if (e is DirectoryInfo) Directory.Delete(e.FullName); else File.Delete(e.FullName); }
            else if (e is DirectoryInfo d) DeleteForever(d.FullName);
            else { e.Attributes = FileAttributes.Normal; e.Delete(); }
        }
        new DirectoryInfo(folder).Attributes = FileAttributes.Directory;
        Directory.Delete(folder, false);
    }
}
