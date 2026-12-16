using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GameBooster.Services;

/// <summary>
/// Knows when a person last touched the real mouse or keyboard. Games, macros and auto-play tools
/// can send fake input that Windows counts as "someone is here", so the idle screen never started
/// while a game ran. Raw Input tells them apart: fake input comes with no device.
/// </summary>
public sealed class RealInput : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER { public uint Type; public uint Size; public IntPtr Device; public IntPtr WParam; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint command, out RAWINPUTHEADER data, ref uint size, uint headerSize);

    private const int WM_INPUT = 0x00FF;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_HEADER = 0x10000005;

    private readonly HwndSource? _src;

    /// <summary>Environment.TickCount64 of the last real mouse move, click or key press.</summary>
    public long LastTick { get; private set; } = Environment.TickCount64;

    /// <summary>False if Windows refused (then the caller falls back to GetLastInputInfo).</summary>
    public bool Working { get; }

    public RealInput()
    {
        try
        {
            // A hidden message-only window that receives input even when another app is in front.
            _src = new HwndSource(new HwndSourceParameters("GameBooster.Input") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _src.AddHook(WndProc);
            var devices = new[]
            {
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = RIDEV_INPUTSINK, Target = _src.Handle }, // mouse and touchpad
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = RIDEV_INPUTSINK, Target = _src.Handle }, // keyboard
            };
            Working = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }
        catch
        {
            Working = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT)
        {
            var size = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            if (GetRawInputData(lParam, RID_HEADER, out var h, ref size, size) != uint.MaxValue && h.Device != IntPtr.Zero)
                LastTick = Environment.TickCount64; // a real device; fake (injected) input has none
        }
        return IntPtr.Zero;
    }

    public void Dispose() => _src?.Dispose();
}
