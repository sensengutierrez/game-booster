using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using GameBooster.Core;
using Microsoft.Win32;

namespace GameBooster.Services;

/// <summary>Windows repairs: icon cache, system files (SFC), Windows image (DISM), DNS.</summary>
public static class Repair
{
    /// <summary>
    /// Fixes blank or wrong app icons: closes Explorer, deletes Windows' icon cache files, starts
    /// Explorer again. The taskbar disappears for a few seconds. Needs no admin.
    /// </summary>
    public static async Task RebuildIconCacheAsync(IProgress<string> log)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var explorerDir = Path.Combine(local, "Microsoft", "Windows", "Explorer");
        log.Report(L.P("Isinasara ang Explorer (mawawala sandali ang taskbar)...", "Closing Explorer (the taskbar disappears for a moment)..."));
        await RunAsync("taskkill.exe", "/f /im explorer.exe", null, CancellationToken.None);
        await Task.Delay(1500);

        var files = new List<string>();
        var old = Path.Combine(local, "IconCache.db");
        if (File.Exists(old)) files.Add(old);
        if (Directory.Exists(explorerDir))
            files.AddRange(Directory.EnumerateFiles(explorerDir, "iconcache_*.db"));
        int n = 0;
        foreach (var f in files)
        {
            try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); n++; } catch { }
        }
        log.Report(L.P($"Nabura ang {n} icon cache file.", $"Deleted {n} icon cache files."));

        // Ask Windows to refresh icons, then bring Explorer back.
        try { await RunAsync(Path.Combine(Environment.SystemDirectory, "ie4uinit.exe"), "-show", null, CancellationToken.None); } catch { }
        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true })?.Dispose();
        log.Report(L.P("Bukas na ulit ang Explorer. Kung may sira pa ring icon, i-restart ang PC.", "Explorer is back. If an icon is still wrong, restart the PC."));
    }

    /// <summary>System File Checker: finds and fixes broken Windows files. Admin, 10 to 30 minutes.</summary>
    public static Task<int> SfcAsync(IProgress<string> log, IProgress<double> pct, CancellationToken ct) =>
        RunAsync(Path.Combine(Environment.SystemDirectory, "sfc.exe"), "/scannow", line =>
        {
            var m = Regex.Match(line, "(\\d{1,3})\\s*%");
            if (m.Success) pct.Report(double.Parse(m.Groups[1].Value));
            else if (line.Trim().Length > 0) log.Report(line.Trim());
        }, ct, Encoding.Unicode);

    /// <summary>DISM: repairs the Windows image SFC uses (downloads good files). Admin, needs internet.</summary>
    public static Task<int> DismAsync(IProgress<string> log, IProgress<double> pct, CancellationToken ct) =>
        RunAsync(Path.Combine(Environment.SystemDirectory, "dism.exe"), "/Online /Cleanup-Image /RestoreHealth", line =>
        {
            var m = Regex.Match(line, "(\\d{1,3}(?:\\.\\d)?)%");
            if (m.Success) pct.Report(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            else if (line.Trim().Length > 0) log.Report(line.Trim());
        }, ct);

    public static async Task FlushDnsAsync(IProgress<string> log)
    {
        await RunAsync("ipconfig.exe", "/flushdns", l => { if (l.Trim().Length > 0) log.Report(l.Trim()); }, CancellationToken.None);
    }

    /// <summary>Runs a console tool hidden, streaming its output (sfc writes UTF-16 and uses \r for progress).</summary>
    private static async Task<int> RunAsync(string exe, string args, Action<string>? onLine, CancellationToken ct, Encoding? enc = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = enc ?? Encoding.Default,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(exe);
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        var buf = new char[512];
        var sb = new StringBuilder();
        int read;
        while ((read = await p.StandardOutput.ReadAsync(buf, 0, buf.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var c = buf[i];
                if (c == '\0') continue;
                if (c is '\r' or '\n') { if (sb.Length > 0) { onLine?.Invoke(sb.ToString()); sb.Clear(); } }
                else sb.Append(c);
            }
        }
        if (sb.Length > 0) onLine?.Invoke(sb.ToString());
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }
}

/// <summary>Reads the PC's health with WMI and the registry. Anything the PC doesn't report is shown as "not available".</summary>
public static class HealthCheck
{
    public static List<(string group, HealthItem item)> Run()
    {
        var list = new List<(string, HealthItem)>();
        var gDisk = L.P("Disk", "Disk"); var gSys = L.P("System", "System"); var gPow = L.P("Power", "Power");

        // Disk health (Windows Storage)
        try
        {
            using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, MediaType, HealthStatus FROM MSFT_PhysicalDisk");
            foreach (ManagementObject d in s.Get())
            {
                var type = Convert.ToInt32(d["MediaType"] ?? 0) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Disk" };
                list.Add((gDisk, HealthRules.DiskHealth(d["FriendlyName"]?.ToString() ?? "Disk", type, Convert.ToInt32(d["HealthStatus"] ?? -1))));
            }
        }
        catch { }

        foreach (var drv in DriveInfo.GetDrives())
        {
            try
            {
                if (drv.IsReady && drv.DriveType == DriveType.Fixed)
                    list.Add((gDisk, HealthRules.DiskSpace(drv.Name.TrimEnd('\\'), drv.AvailableFreeSpace, drv.TotalSize)));
            }
            catch { }
        }

        var mem = SystemMonitor.GetMemory();
        list.Add((gSys, HealthRules.RamUse(mem.UsedPercent, mem.TotalBytes)));
        list.Add((gSys, HealthRules.Temperature(ReadTemperature())));
        list.Add((gSys, HealthRules.Uptime(TimeSpan.FromMilliseconds(Environment.TickCount64))));
        list.Add((gSys, HealthRules.StartupApps(CountStartupApps())));

        // Battery
        try
        {
            using var b = new ManagementObjectSearcher("SELECT EstimatedChargeRemaining FROM Win32_Battery");
            foreach (ManagementObject o in b.Get())
            {
                var charge = Convert.ToInt32(o["EstimatedChargeRemaining"] ?? 0);
                long design = ReadWmiLong("BatteryStaticData", "DesignedCapacity"), full = ReadWmiLong("BatteryFullChargedCapacity", "FullChargedCapacity");
                list.Add((gPow, HealthRules.BatteryWear(design, full, charge)));
                break;
            }
        }
        catch { }
        return list;
    }

    private static long ReadWmiLong(string cls, string prop)
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", $"SELECT {prop} FROM {cls}");
            foreach (ManagementObject o in s.Get()) return Convert.ToInt64(o[prop] ?? 0);
        }
        catch { }
        return 0;
    }

    /// <summary>ACPI thermal zone, in °C. Many laptops only give it to admin, some never.</summary>
    private static double? ReadTemperature()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double max = 0;
            foreach (ManagementObject o in s.Get())
                max = Math.Max(max, Convert.ToDouble(o["CurrentTemperature"] ?? 0) / 10.0 - 273.15);
            return max > 0 ? max : null;
        }
        catch { return null; }
    }

    private static int CountStartupApps()
    {
        int n = 0;
        foreach (var (hive, path) in new[] { (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run"), (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run"), (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run") })
        {
            try { using var k = hive.OpenSubKey(path); n += k?.ValueCount ?? 0; } catch { }
        }
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
            try { if (Directory.Exists(dir)) n += Directory.EnumerateFiles(dir, "*.lnk").Count(); } catch { }
        return n;
    }
}

public sealed record ShortcutIssue(string Name, string Lnk, string Problem, string? NewTarget, string? NewIcon, bool OnTaskbar, string Target = "", bool TargetMissing = false)
{
    public bool CanFix => NewTarget is not null || NewIcon is not null;
}

/// <summary>Finds shortcuts (taskbar, Start menu, desktop) whose app or icon file is gone: the blank icons.</summary>
public static class ShortcutCheck
{
    public static string TaskbarDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    public static List<ShortcutIssue> Scan()
    {
        var issues = new List<ShortcutIssue>();
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return issues;
        dynamic ws = Activator.CreateInstance(shellType)!;
        var dirs = new (string dir, bool taskbar)[]
        {
            (TaskbarDir, true),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
        };
        foreach (var (dir, taskbar) in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            List<string> links;
            try { links = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories).ToList(); } catch { continue; }
            foreach (var lnk in links)
            {
                try
                {
                    var sc = ws.CreateShortcut(lnk);
                    string target = Environment.ExpandEnvironmentVariables((string)sc.TargetPath ?? "");
                    string iconLoc = (string)sc.IconLocation ?? "";
                    var icon = Environment.ExpandEnvironmentVariables(iconLoc.Split(',')[0].Trim());
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (string.IsNullOrWhiteSpace(target)) continue; // Store apps and special items: no file target
                    if (!File.Exists(target) && !Directory.Exists(target))
                    {
                        // Its drive isn't plugged in (USB, network): not broken, just away.
                        var root = Path.GetPathRoot(target);
                        if (string.IsNullOrEmpty(root) || root.StartsWith("\\\\") || !Directory.Exists(root)) continue;
                        var fix = Newer(target);
                        issues.Add(new(name, lnk, L.P("Wala na ang app sa dating lugar nito", "The app is no longer where the shortcut points"), fix, fix is not null && icon.Length > 0 && !File.Exists(icon) ? fix : null, taskbar, target, true));
                        continue;
                    }
                    if (icon.Length > 0 && !File.Exists(icon))
                    {
                        var fixIcon = Newer(icon) ?? (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null);
                        issues.Add(new(name, lnk, L.P("Nawawala ang icon file", "The icon file is missing"), null, fixIcon, taskbar, target));
                    }
                }
                catch { }
            }
        }
        return issues;
    }

    private static string? Newer(string missing)
    {
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(missing, @"^(.+)\\app-[\d.]+\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success || !Directory.Exists(m.Groups[1].Value)) return null;
            var t = RepairAdvice.NewerVersionedTarget(missing, Directory.EnumerateDirectories(m.Groups[1].Value));
            return t is not null && File.Exists(t) ? t : null;
        }
        catch { return null; }
    }

    /// <summary>Points the shortcut at the app's new folder. Returns how many were fixed.</summary>
    public static int Fix(IEnumerable<ShortcutIssue> issues)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return 0;
        dynamic ws = Activator.CreateInstance(shellType)!;
        int n = 0;
        foreach (var i in issues.Where(i => i.CanFix))
        {
            try
            {
                var sc = ws.CreateShortcut(i.Lnk);
                if (i.NewTarget is not null)
                {
                    sc.TargetPath = i.NewTarget;
                    sc.WorkingDirectory = Path.GetDirectoryName(i.NewTarget);
                }
                if (i.NewIcon is not null) sc.IconLocation = i.NewIcon + ",0";
                sc.Save();
                n++;
            }
            catch { }
        }
        return n;
    }
}

public sealed record DriverProblem(string Device, string Class, int Code, string What, string Fix);

/// <summary>Devices with a problem in Device Manager, and drivers that aren't signed.</summary>
public static class DriverCheck
{
    public static (List<DriverProblem> problems, List<string> unsigned) Run()
    {
        var problems = new List<DriverProblem>();
        var unsigned = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0");
            foreach (ManagementObject o in s.Get())
            {
                var code = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0);
                if (code == 45) continue; // unplugged device, normal
                var (what, fix) = RepairAdvice.DriverCode(code);
                problems.Add(new(o["Name"]?.ToString() ?? "?", o["PNPClass"]?.ToString() ?? "", code, what, fix));
            }
        }
        catch { }
        try
        {
            using var s = new ManagementObjectSearcher("SELECT DeviceName FROM Win32_PnPSignedDriver WHERE IsSigned = FALSE");
            foreach (ManagementObject o in s.Get())
                if (o["DeviceName"]?.ToString() is { Length: > 0 } n) unsigned.Add(n);
        }
        catch { }
        return (problems, unsigned.Distinct().ToList());
    }
}
