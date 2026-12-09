using System.Diagnostics;
using GameBooster.Core;

namespace GameBooster.Services;

public sealed record MemorySnapshot(long TotalBytes, long AvailableBytes)
{
    public long UsedBytes => TotalBytes - AvailableBytes;
    public double UsedPercent => TotalBytes == 0 ? 0 : 100.0 * UsedBytes / TotalBytes;
}

/// <summary>Reads RAM, CPU and the process list. CPU values are averages since the last call.</summary>
public sealed class SystemMonitor
{
    private long _lastIdle, _lastKernel, _lastUser;
    private readonly Dictionary<int, (TimeSpan cpu, DateTime at)> _procCpu = new();
    private readonly Dictionary<int, string?> _pathCache = new();
    private static readonly int Cores = Environment.ProcessorCount;

    public SystemMonitor()
    {
        Native.GetSystemTimes(out _lastIdle, out _lastKernel, out _lastUser);
    }

    public static MemorySnapshot GetMemory()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        return Native.GlobalMemoryStatusEx(ref m)
            ? new MemorySnapshot((long)m.ullTotalPhys, (long)m.ullAvailPhys)
            : new MemorySnapshot(0, 0);
    }

    /// <summary>Total CPU use in percent since the previous call.</summary>
    public double GetCpuPercent()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        long idleD = idle - _lastIdle, kernelD = kernel - _lastKernel, userD = user - _lastUser;
        _lastIdle = idle; _lastKernel = kernel; _lastUser = user;
        long total = kernelD + userD; // kernel time includes idle time
        return total <= 0 ? 0 : Math.Clamp(100.0 * (total - idleD) / total, 0, 100);
    }

    /// <summary>Snapshot of all processes we can see, with CPU % since the last call.</summary>
    public List<ProcInfo> GetProcesses()
    {
        lock (_lock) return ReadProcesses();
    }

    private readonly object _lock = new();

    private List<ProcInfo> ReadProcesses()
    {
        var now = DateTime.UtcNow;
        var list = new List<ProcInfo>();
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    seen.Add(p.Id);
                    double cpu = 0;
                    try
                    {
                        var t = p.TotalProcessorTime;
                        if (_procCpu.TryGetValue(p.Id, out var prev))
                        {
                            var wall = (now - prev.at).TotalMilliseconds;
                            if (wall > 0)
                                cpu = Math.Clamp((t - prev.cpu).TotalMilliseconds / wall / Cores * 100, 0, 100);
                        }
                        _procCpu[p.Id] = (t, now);
                    }
                    catch { /* access denied for protected processes */ }

                    if (!_pathCache.TryGetValue(p.Id, out var path))
                        _pathCache[p.Id] = path = Native.GetProcessPath(p.Id);

                    bool hasWindow = false;
                    try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { }

                    list.Add(new ProcInfo(p.Id, p.ProcessName, p.SessionId, p.WorkingSet64, hasWindow, path, cpu));
                }
                catch
                {
                    // Process exited while we were reading it.
                }
            }
        }

        foreach (var pid in _procCpu.Keys.Where(k => !seen.Contains(k)).ToList()) _procCpu.Remove(pid);
        foreach (var pid in _pathCache.Keys.Where(k => !seen.Contains(k)).ToList()) _pathCache.Remove(pid);
        return list;
    }
}
