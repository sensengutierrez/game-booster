using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.RegularExpressions;

namespace GameBooster.Services;

public static class Admin
{
    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Starts a new elevated copy (UAC prompt). Returns false if the user said No.</summary>
    public static bool RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}

public static class ProcessControl
{
    public static bool Suspend(int pid) => WithHandle(pid, Native.PROCESS_SUSPEND_RESUME, h => Native.NtSuspendProcess(h) >= 0);
    public static bool Resume(int pid) => WithHandle(pid, Native.PROCESS_SUSPEND_RESUME, h => Native.NtResumeProcess(h) >= 0);

    /// <summary>Moves a process's RAM pages out to standby/pagefile so other programs can use the RAM.</summary>
    public static bool TrimMemory(int pid) =>
        WithHandle(pid, Native.PROCESS_QUERY_LIMITED_INFORMATION | Native.PROCESS_SET_QUOTA, Native.EmptyWorkingSet);

    public static bool SetPriority(int pid, ProcessPriorityClass priority)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.PriorityClass = priority;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool WithHandle(int pid, uint access, Func<IntPtr, bool> action)
    {
        var h = Native.OpenProcess(access, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return action(h); }
        finally { Native.CloseHandle(h); }
    }
}

public static class MemoryCleaner
{
    /// <summary>Clears Windows' standby list (cached files). Admin only; returns false otherwise.</summary>
    public static bool PurgeStandbyList()
    {
        if (!Native.EnablePrivilege("SeProfileSingleProcessPrivilege")) return false;
        int cmd = Native.MemoryPurgeStandbyList;
        return Native.NtSetSystemInformation(Native.SystemMemoryListInformation, ref cmd, sizeof(int)) >= 0;
    }
}

public static class PowerPlan
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private static readonly Regex Guid = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

    public static string? GetActive()
    {
        var (code, output) = Run("/getactivescheme");
        return code == 0 ? Guid.Match(output) is { Success: true } m ? m.Value : null : null;
    }

    public static bool SetActive(string guid) => Run($"/setactive {guid}").code == 0;

    /// <summary>Switches to High Performance, creating it if the PC hides it. Returns the old plan.</summary>
    public static string? SwitchToHighPerformance()
    {
        var previous = GetActive();
        if (previous is null || previous.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase))
            return null;
        if (SetActive(HighPerformance)) return previous;

        // Some laptops hide the plan: copy it from the template.
        var (code, output) = Run($"-duplicatescheme {HighPerformance}");
        if (code == 0 && Guid.Match(output) is { Success: true } m && SetActive(m.Value))
            return previous;
        return null;
    }

    private static (int code, string output) Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powercfg", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            })!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return (p.ExitCode, output);
        }
        catch
        {
            return (-1, "");
        }
    }
}

public static class BackgroundServices
{
    /// <summary>Stops a running service. Admin only. Returns true if we stopped it.</summary>
    public static bool Stop(string name)
    {
        try
        {
            using var sc = new ServiceController(name);
            if (sc.Status != ServiceControllerStatus.Running || !sc.CanStop) return false;
            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Start(string name)
    {
        try
        {
            using var sc = new ServiceController(name);
            if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
        }
        catch
        {
            // Windows will start it again on its own when needed.
        }
    }
}
