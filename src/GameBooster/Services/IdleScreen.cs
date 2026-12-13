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

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Window> _overlays = new();
    private bool _active;
    private uint _inputAtStart;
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

    private static uint LastInput()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref i) ? i.dwTime : (uint)Environment.TickCount;
    }

    private void Tick()
    {
        var last = LastInput();
        if (_active)
        {
            if (last != _inputAtStart) Wake();
            return;
        }
        if (!App.Settings.IdleScreen) return;
        var idleMs = unchecked((uint)Environment.TickCount - last);
        if (idleMs >= App.Settings.IdleMinutes * 60_000u) Sleep();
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
            w.SourceInitialized += (_, _) => Native.MakeClickThroughToolWindow(new WindowInteropHelper(w).Handle);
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
        panel.RenderTransform = move;
        var rnd = new Random();
        var ticks = 0;
        void Update()
        {
            var now = DateTime.Now;
            time.Text = now.ToString("HH:mm");
            date.Text = now.ToString("dddd, MMMM d", L.En ? System.Globalization.CultureInfo.GetCultureInfo("en-US") : System.Globalization.CultureInfo.GetCultureInfo("fil-PH"));
            // Drift a little every minute so nothing burns into the screen.
            if (ticks++ % 60 == 0)
            {
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(rnd.Next(-120, 121), TimeSpan.FromSeconds(4)));
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rnd.Next(-80, 81), TimeSpan.FromSeconds(4)));
            }
        }
        Update();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => Update();
        t.Start();
        panel.Unloaded += (_, _) => t.Stop();
        return panel;
    }
}
