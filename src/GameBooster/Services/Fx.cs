using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GameBooster.Core;

namespace GameBooster.Services;

/// <summary>Short sounds made for the app (shipped inside the exe).</summary>
public static class Sounds
{
    private static readonly Dictionary<string, SoundPlayer> Cache = new();

    public static void Panel() => Play("panel.wav");
    public static void Launch() => Play("launch.wav");

    private static void Play(string file)
    {
        if (!App.Settings.Sounds) return;
        try
        {
            if (!Cache.TryGetValue(file, out var p))
            {
                var res = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Sounds/{file}"));
                if (res is null) return;
                var ms = new System.IO.MemoryStream();
                using (res.Stream) res.Stream.CopyTo(ms);
                ms.Position = 0;
                Cache[file] = p = new SoundPlayer(ms);
                p.Load();
            }
            p.Play();
        }
        catch
        {
            // No audio device: stay quiet.
        }
    }
}

/// <summary>
/// The "opening app" animation: the app's icon pops out of a colored circle with a ring burst
/// in the middle of the screen, then fades. Click-through, about one second.
/// </summary>
public static class LaunchFx
{
    public static void Play(string name, ImageSource? icon, Color color)
    {
        Sounds.Launch();
        if (!App.Settings.LaunchAnimation) return;

        const double size = 320;
        var area = SystemParameters.WorkArea;
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
            Width = size, Height = size + 50,
            Left = area.Left + (area.Width - size) / 2, Top = area.Top + (area.Height - size) / 2 - 40,
            IsHitTestVisible = false,
        };
        w.SourceInitialized += (_, _) => Native.MakeClickThroughToolWindow(new WindowInteropHelper(w).Handle);

        var root = new Grid();
        var stage = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        var ring = new System.Windows.Shapes.Ellipse
        {
            Width = 140, Height = 140, Stroke = new SolidColorBrush(color), StrokeThickness = 6,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.4, 0.4),
        };
        var ring2 = new System.Windows.Shapes.Ellipse
        {
            Width = 140, Height = 140, Stroke = Brushes.White, StrokeThickness = 2, Opacity = 0.7,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.4, 0.4),
        };
        var bubble = new Border
        {
            Width = 120, Height = 120, CornerRadius = new CornerRadius(60),
            Background = EdgeColors.Gradient(color),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(3),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.3, 0.3),
            Child = icon is not null
                ? new Image { Source = icon, Width = 64, Height = 64 }
                : new TextBlock { Text = name.Length > 0 ? name[..1].ToUpperInvariant() : "?", FontSize = 54, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        stage.Children.Add(ring);
        stage.Children.Add(ring2);
        stage.Children.Add(bubble);
        var label = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x10, 0x13, 0x18)), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 16, 6),
            Child = new TextBlock { Text = L.P($"Binubuksan ang {name}...", $"Opening {name}..."), Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold },
        };
        root.Children.Add(stage);
        root.Children.Add(label);
        w.Content = root;
        w.Show();

        var ease = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut };
        var pop = new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease };
        ((ScaleTransform)bubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        ((ScaleTransform)bubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, pop);

        void Burst(System.Windows.Shapes.Ellipse e, int delay, double to)
        {
            var grow = new DoubleAnimation(0.4, to, TimeSpan.FromMilliseconds(700)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            ((ScaleTransform)e.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            ((ScaleTransform)e.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(700)) { BeginTime = TimeSpan.FromMilliseconds(delay) });
        }
        Burst(ring, 120, 2.2);
        Burst(ring2, 220, 1.8);

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(950) };
        fade.Completed += (_, _) => w.Close();
        root.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

public static class EdgeColors
{
    public static readonly string[] Palette =
        { "#2196F3", "#E91E63", "#FFA000", "#5C6BC0", "#43A047", "#7E57C2", "#26A69A", "#EC407A", "#00ACC1", "#FF7043" };

    public static Color For(Core.QuickApp a, int index)
    {
        var hex = string.IsNullOrWhiteSpace(a.Color) ? Palette[index % Palette.Length] : a.Color!;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return (Color)ColorConverter.ConvertFromString(Palette[0]); }
    }

    public static string Next(string? current)
    {
        var i = Array.FindIndex(Palette, p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
        return Palette[(i + 1) % Palette.Length];
    }

    /// <summary>A glossy circle fill: lighter on top.</summary>
    public static Brush Gradient(Color c)
    {
        Color light = Color.FromRgb((byte)Math.Min(255, c.R + 50), (byte)Math.Min(255, c.G + 50), (byte)Math.Min(255, c.B + 50));
        var b = new LinearGradientBrush(light, c, 90);
        b.Freeze();
        return b;
    }
}

/// <summary>Switches every fixed text in a window between Filipino and English, and back.</summary>
public static class UiText
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<string, string>> Originals = new();

    public static void Translate(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        Walk(root, seen);
    }

    private static void Walk(DependencyObject d, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        Apply(d);
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject c) Walk(c, seen);
        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), seen);
        }
    }

    private static void Apply(DependencyObject d)
    {
        switch (d)
        {
            case TextBlock tb when !System.Windows.Data.BindingOperations.IsDataBound(tb, TextBlock.TextProperty):
                tb.Text = Swap(tb, "Text", tb.Text);
                break;
            case HeaderedContentControl h when h.Header is string hs:
                h.Header = Swap(h, "Header", hs);
                break;
            case ContentControl cc when cc.Content is string s && !System.Windows.Data.BindingOperations.IsDataBound(cc, ContentControl.ContentProperty):
                cc.Content = Swap(cc, "Content", s);
                break;
        }
        if (d is FrameworkElement fe && fe.ToolTip is string tip)
            fe.ToolTip = Swap(fe, "ToolTip", tip);
    }

    private static string Swap(object o, string prop, string current)
    {
        var map = Originals.GetOrCreateValue(o);
        if (!map.TryGetValue(prop, out var original))
        {
            // First visit: if the text is a known Filipino text, remember it as the original.
            if (!L.Map.ContainsKey(current)) return current;
            map[prop] = original = current;
        }
        return L.T(original);
    }
}

public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Set(bool on)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("GameBooster", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("GameBooster", throwOnMissingValue: false);
        }
        catch
        {
            // Blocked by policy: leave it.
        }
    }
}
