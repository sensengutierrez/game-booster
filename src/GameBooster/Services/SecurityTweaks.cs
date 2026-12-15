using System.Diagnostics;
using System.Text;

namespace GameBooster.Services;

/// <summary>
/// Windows Security (Defender) and scheduled maintenance, made gentle while gaming. Nothing is
/// turned off: real-time protection stays on. Scans just use less CPU and wait until after the game.
/// Admin only. Every change is written down first and undone by Restore.
/// </summary>
public static class SecurityTweaks
{
    /// <summary>Current Defender scan CPU limit and low-priority flag, or null if it can't be read.</summary>
    public static (int cpu, bool low)? GetDefenderScan()
    {
        var o = Ps("$p = Get-MpPreference; '{0}|{1}' -f $p.ScanAvgCPULoadFactor, $p.EnableLowCpuPriority");
        var parts = o?.Trim().Split('|');
        if (parts is { Length: 2 } && int.TryParse(parts[0], out var cpu) && bool.TryParse(parts[1], out var low)) return (cpu, low);
        return null;
    }

    public static bool SetDefenderScan(int cpu, bool low) =>
        Ps($"Set-MpPreference -ScanAvgCPULoadFactor {Math.Clamp(cpu, 0, 100)} -EnableLowCpuPriority ${low.ToString().ToLowerInvariant()}; 'ok'")?.Trim() == "ok";

    public static bool IsExcluded(string folder) =>
        (Ps("(Get-MpPreference).ExclusionPath -join [char]10") ?? "").Split('\n').Any(l => string.Equals(l.Trim().TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    public static bool AddExclusion(string folder) => Ps($"Add-MpPreference -ExclusionPath {Quote(folder)}; 'ok'")?.Trim() == "ok";
    public static bool RemoveExclusion(string folder) => Ps($"Remove-MpPreference -ExclusionPath {Quote(folder)}; 'ok'")?.Trim() == "ok";

    /// <summary>True if the scheduled task exists and is turned on.</summary>
    public static bool TaskEnabled(string task)
    {
        var o = Run("schtasks.exe", $"/Query /TN \"{task}\" /FO CSV /NH");
        return o is not null && o.Contains('"') && !o.Contains("Disabled", StringComparison.OrdinalIgnoreCase);
    }

    public static bool SetTask(string task, bool enabled) =>
        Run("schtasks.exe", $"/Change /TN \"{task}\" {(enabled ? "/Enable" : "/Disable")}") is not null;

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    // -EncodedCommand avoids every quoting problem with paths and PowerShell symbols.
    private static string? Ps(string command) =>
        Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(command)));

    private static string? Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            });
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return null; }
            return p.ExitCode == 0 ? output : null;
        }
        catch { return null; }
    }
}
