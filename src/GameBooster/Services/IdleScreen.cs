using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameBooster.Core;

namespace GameBooster.Services;

/// <summary>Laptop screen brightness through WMI (works on most laptops, not on desktop monitors).</summary>
public static class Brightness
{
    public static int? Get()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    public static void Set(int percent)
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject o in s.Get())
                o.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)Math.Clamp(percent, 0, 100) });
        }
        catch { }
    }
}

/// <summary>
/// When nobody touches the mouse or keyboard for a while (a game left grinding, a download),
/// the screen fades down slowly and a dim, colored digital clock appears. Apps keep running.
/// Any mouse move or key press brings the screen straight back.
/// </summary>
public sealed class IdleScreen
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);

    /// <summary>Remote-control apps that move the mouse and type for you (your phone remote included).</summary>
    private static readonly string[] RemoteApps =
    {
        "TanawPC", "AnyDesk", "TeamViewer", "TeamViewer_Service", "parsecd", "rustdesk", "sunshine",
        "remoting_host", "winvnc", "tvnserver", "vncserver", "scrcpy",
    };

    private readonly bool _admin = Admin.IsAdmin();
    private long _remoteCheckedAt = long.MinValue;
    private bool _remoteRunning;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Window> _overlays = new();
    private readonly RealInput _real = new();
    private bool _active;
    private long _inputAtStart;
    private int? _saved;
    private CancellationTokenSource? _fade;

    public bool IsActive => _active;

    public IdleScreen()
    {
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        // A crash or power cut while dimmed: put the brightness back on the next start.
        if (App.Settings.IdleRestoreBrightness is int b and > 0)
        {
            Task.Run(() => Brightness.Set(b));
            App.Settings.IdleRestoreBrightness = null;
            App.SaveSettings();
        }
    }

    /// <summary>TickCount64 of the last real input (Raw Input), or Windows' own idle timer as a fallback.</summary>
    private long LastInput()
    {
        var all = WindowsLastInput();
        if (!_real.Working) return all;
        // Raw Input can't see two kinds of real use, so then every input counts:
        // a phone remote or remote-desktop app (it types and clicks for you), and a game running as admin
        // while Game Booster isn't (Windows hides its input from us).
        if ((App.Settings.IdleCountRemote && RemoteRunning()) || ForegroundHidden()) return Math.Max(_real.LastTick, all);
        return _real.LastTick;
    }

    private static long WindowsLastInput()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref i)) return Environment.TickCount64;
        var idleMs = unchecked((uint)Environment.TickCount - i.dwTime);
        return Environment.TickCount64 - idleMs;
    }

    private bool RemoteRunning()
    {
        var now = Environment.TickCount64;
        if (now - _remoteCheckedAt < 10_000) return _remoteRunning;
        _remoteCheckedAt = now;
        try
        {
            if (System.Windows.Forms.SystemInformation.TerminalServerSession) return _remoteRunning = true;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in System.Diagnostics.Process.GetProcesses()) { names.Add(p.ProcessName); p.Dispose(); }
            _remoteRunning = RemoteApps.Any(names.Contains);
        }
        catch { _remoteRunning = false; }
        return _remoteRunning;
    }

    /// <summary>True when the app in front runs as admin (or is protected) and Game Booster doesn't.</summary>
    private bool ForegroundHidden()
    {
        if (_admin) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid == 0) return false;
        var h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(h, 0x0008 /* TOKEN_QUERY */, out var token)) return true;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, 4, out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(h); }
    }

    /// <summary>How long nobody has touched the mouse or keyboard (shown in Settings).</summary>
    public TimeSpan IdleFor => TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - LastInput()));

    private void Tick()
    {
        var last = LastInput();
        if (_active)
        {
            if (last > _inputAtStart) Wake();
            return;
        }
        if (!App.Settings.IdleScreen) return;
        // Read the setting every time, so a new "After" time works at once.
        if (Environment.TickCount64 - last >= Math.Clamp(App.Settings.IdleMinutes, 1, 120) * 60_000L) Sleep();
    }

    /// <summary>Starts the dim screen now (also used by the Try it button).</summary>
    public void Sleep()
    {
        if (_active) return;
        _active = true;
        _inputAtStart = LastInput();
        _fade?.Cancel();
        _fade = new CancellationTokenSource();
        var ct = _fade.Token;

        foreach (var w in BuildOverlays()) { _overlays.Add(w); w.Show(); }

        var target = Math.Clamp(App.Settings.IdleBrightness, 0, 100);
        Task.Run(async () =>
        {
            var now = Brightness.Get();
            if (now is null || now <= target) return;
            _saved = now;
            App.Settings.IdleRestoreBrightness = now;
            Application.Current.Dispatcher.Invoke(App.SaveSettings);
            // iPhone-like: a slow, smooth slide down over about 3 seconds.
            const int steps = 20;
            for (var i = 1; i <= steps && !ct.IsCancellationRequested; i++)
            {
                var t = i / (double)steps;
                var eased = 1 - Math.Pow(1 - t, 3);
                Brightness.Set((int)Math.Round(now.Value + (target - now.Value) * eased));
                await Task.Delay(150);
            }
        });
    }

    public void Wake()
    {
        if (!_active) return;
        _active = false;
        _fade?.Cancel();
        var saved = _saved;
        _saved = null;
        if (saved is int b)
        {
            Task.Run(() => Brightness.Set(b));
            App.Settings.IdleRestoreBrightness = null;
            App.SaveSettings();
        }
        foreach (var w in _overlays.ToList())
        {
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            anim.Completed += (_, _) => w.Close();
            w.BeginAnimation(UIElement.OpacityProperty, anim);
        }
        _overlays.Clear();
    }

    private IEnumerable<Window> BuildOverlays()
    {
        // One per monitor; the clock goes on the main one.
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? new Window());
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var b = screen.Bounds;
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
                Left = b.Left / dpi.DpiScaleX, Top = b.Top / dpi.DpiScaleY, Width = b.Width / dpi.DpiScaleX, Height = b.Height / dpi.DpiScaleY,
                Opacity = 0,
            };
            w.SourceInitialized += (_, _) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                Native.MakeClickThroughToolWindow(h);
                Native.ExcludeFromCapture(h); // a recording or live stream shows the game, not the dim layer
            };
            var root = new Grid();
            // Without laptop brightness control this black layer does the dimming.
            root.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Brushes.Black, Opacity = 0.72 });
            if (screen.Primary && App.Settings.IdleClock) root.Children.Add(Clock());
            w.Content = root;
            w.Loaded += (_, _) => w.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
            yield return w;
        }
    }

    public static readonly string[] ClockStyles = { "Drift", "Bounce", "Breathe", "Float", "Drop" };

    private static FrameworkElement Clock()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        var s1 = new GradientStop(Color.FromRgb(0x00, 0xE5, 0xFF), 0);
        var s2 = new GradientStop(Color.FromRgb(0xB3, 0x5C, 0xFF), 1);
        brush.GradientStops.Add(s1);
        brush.GradientStops.Add(s2);
        // Colors drift slowly.
        Color[] cycle = { Color.FromRgb(0x00, 0xE5, 0xFF), Color.FromRgb(0xB3, 0x5C, 0xFF), Color.FromRgb(0xFF, 0x4D, 0x9D), Color.FromRgb(0xFF, 0x9F, 0x1C), Color.FromRgb(0x39, 0xFF, 0x88) };
        ColorAnimationUsingKeyFrames Keys(int offset)
        {
            var a = new ColorAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(cycle.Length * 12) };
            for (var i = 0; i <= cycle.Length; i++)
                a.KeyFrames.Add(new LinearColorKeyFrame(cycle[(i + offset) % cycle.Length], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(i * 12))));
            return a;
        }
        s1.BeginAnimation(GradientStop.ColorProperty, Keys(0));
        s2.BeginAnimation(GradientStop.ColorProperty, Keys(1));

        var time = new TextBlock { FontFamily = new FontFamily("Segoe UI Light"), FontSize = 170, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center };
        var date = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 26, Foreground = brush, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -10, 0, 0) };
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.55 };
        panel.Children.Add(time);
        panel.Children.Add(date);
        var move = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        panel.RenderTransform = new TransformGroup { Children = { scale, move } };
        var style = App.Settings.IdleClockStyle ?? "Drift";
        var rnd = new Random();
        var ticks = 0;
        var lastMinute = -1;
        void Update()
        {
            var now = DateTime.Now;
            time.Text = now.ToString("HH:mm");
            date.Text = now.ToString("dddd, MMMM d", L.En ? System.Globalization.CultureInfo.GetCultureInfo("en-US") : System.Globalization.CultureInfo.GetCultureInfo("fil-PH"));
            if (style == "Drift" && ticks % 60 == 0)
            {
                // Drift a little every minute so nothing burns into the screen.
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(rnd.Next(-120, 121), TimeSpan.FromSeconds(4)));
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rnd.Next(-80, 81), TimeSpan.FromSeconds(4)));
            }
            if (style == "Drop" && now.Minute != lastMinute)
            {
                // Each new minute falls in from above and bounces on the floor.
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-420, rnd.Next(-60, 61), TimeSpan.FromSeconds(1.6))
                    { EasingFunction = new BounceEase { Bounces = 4, Bounciness = 2.2, EasingMode = EasingMode.EaseOut } });
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(rnd.Next(-140, 141), TimeSpan.FromSeconds(0.01)));
            }
            lastMinute = now.Minute;
            ticks++;
        }
        panel.Loaded += (_, _) =>
        {
            if (style == "Bounce") StartBounce(panel, move, scale, rnd);
            if (style == "Breathe")
            {
                var grow = new DoubleAnimation(1, 1.08, TimeSpan.FromSeconds(3.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.35, 0.65, TimeSpan.FromSeconds(3.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            }
            if (style == "Float")
            {
                var rot = new RotateTransform();
                ((TransformGroup)panel.RenderTransform).Children.Insert(0, rot);
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-30, 30, TimeSpan.FromSeconds(3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-90, 90, TimeSpan.FromSeconds(11)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-2.5, 2.5, TimeSpan.FromSeconds(4.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            }
        };
        Update();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => Update();
        t.Start();
        panel.Unloaded += (_, _) => t.Stop();
        return panel;
    }

    /// <summary>
    /// Bounce: the clock glides across the screen and bounces off the edges with a squish,
    /// and every hit gives it a little jump. Each glide is one GPU animation, so it costs almost no CPU.
    /// </summary>
    private static void StartBounce(FrameworkElement panel, TranslateTransform move, ScaleTransform scale, Random rnd)
    {
        if (panel.Parent is not FrameworkElement host) return;
        var maxX = Math.Max(0, (host.ActualWidth - panel.ActualWidth) / 2 - 20);
        var maxY = Math.Max(0, (host.ActualHeight - panel.ActualHeight) / 2 - 20);
        double x = 0, y = 0, dx = rnd.Next(0, 2) == 0 ? -1 : 1, dy = rnd.Next(0, 2) == 0 ? -1 : 1;
        const double speed = 90; // pixels per second
        void Next()
        {
            if (!panel.IsLoaded) return;
            // Time until the next wall, on whichever side comes first.
            var tx = dx > 0 ? (maxX - x) / speed : (x + maxX) / speed;
            var ty = dy > 0 ? (maxY - y) / speed : (y + maxY) / speed;
            var t = Math.Max(0.05, Math.Min(tx, ty));
            var nx = x + dx * speed * t;
            var ny = y + dy * speed * t;
            var hitX = tx <= ty;
            var ax = new DoubleAnimation(x, nx, TimeSpan.FromSeconds(t));
            var ay = new DoubleAnimation(y, ny, TimeSpan.FromSeconds(t));
            ax.Completed += (_, _) =>
            {
                x = nx; y = ny;
                if (hitX) dx = -dx; else dy = -dy;
                // Squish against the wall, then spring back.
                var squashX = new DoubleAnimationUsingKeyFrames();
                squashX.KeyFrames.Add(new EasingDoubleKeyFrame(hitX ? 0.86 : 1.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
                squashX.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)), new ElasticEase { Oscillations = 3, Springiness = 4 }));
                var squashY = new DoubleAnimationUsingKeyFrames();
                squashY.KeyFrames.Add(new EasingDoubleKeyFrame(hitX ? 1.12 : 0.86, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
                squashY.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)), new ElasticEase { Oscillations = 3, Springiness = 4 }));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, squashX);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, squashY);
                Next();
            };
            move.BeginAnimation(TranslateTransform.XProperty, ax);
            move.BeginAnimation(TranslateTransform.YProperty, ay);
        }
        Next();
    }
}
