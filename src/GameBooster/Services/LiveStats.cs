using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace GameBooster.Services;

/// <summary>GPU use, battery and network speed for the Turbo Panel. Call Sample() about once a second.</summary>
public sealed class LiveStats : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    private List<PerformanceCounter> _gpu = new();
    private DateTime _gpuRefreshed = DateTime.MinValue;
    private long _lastBytes = -1;
    private DateTime _lastNetAt;

    public double GpuPercent { get; private set; }
    public int? BatteryPercent { get; private set; }
    public bool Charging { get; private set; }
    public double NetKBps { get; private set; }

    public void Sample()
    {
        SampleGpu();
        SampleBattery();
        SampleNet();
    }

    /// <summary>Sum of the 3D engine use of every process (what Task Manager shows as GPU 3D).</summary>
    private void SampleGpu()
    {
        try
        {
            // Processes come and go, so refresh the counter list every 10 s.
            if (DateTime.UtcNow - _gpuRefreshed > TimeSpan.FromSeconds(10))
            {
                foreach (var c in _gpu) c.Dispose();
                var cat = new PerformanceCounterCategory("GPU Engine");
                _gpu = cat.GetInstanceNames()
                    .Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                    .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, readOnly: true))
                    .ToList();
                foreach (var c in _gpu) c.NextValue(); // first read is always 0
                _gpuRefreshed = DateTime.UtcNow;
                return;
            }
            double sum = 0;
            foreach (var c in _gpu)
            {
                try { sum += c.NextValue(); } catch { /* process ended */ }
            }
            GpuPercent = Math.Clamp(sum, 0, 100);
        }
        catch
        {
            GpuPercent = 0; // counters unavailable on this PC
        }
    }

    private void SampleBattery()
    {
        if (GetSystemPowerStatus(out var s) && s.BatteryLifePercent <= 100 && (s.BatteryFlag & 128) == 0)
        {
            BatteryPercent = s.BatteryLifePercent;
            Charging = s.ACLineStatus == 1;
        }
        else
        {
            BatteryPercent = null; // desktop, no battery
        }
    }

    private void SampleNet()
    {
        try
        {
            long total = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var st = ni.GetIPStatistics();
                total += st.BytesReceived + st.BytesSent;
            }
            var now = DateTime.UtcNow;
            if (_lastBytes >= 0)
            {
                var secs = (now - _lastNetAt).TotalSeconds;
                if (secs > 0) NetKBps = Math.Max(0, (total - _lastBytes) / 1024.0 / secs);
            }
            _lastBytes = total;
            _lastNetAt = now;
        }
        catch
        {
            NetKBps = 0;
        }
    }

    public void Dispose()
    {
        foreach (var c in _gpu) c.Dispose();
        _gpu.Clear();
    }
}
