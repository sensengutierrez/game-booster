using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameBooster.Core;
using GameBooster.Services;
using Shapes = System.Windows.Shapes;

namespace GameBooster;

/// <summary>
/// Floating panel on the edge of the screen. Collapsed it is a thin handle; hover or click it
/// to slide out round app icons. + adds an app, the pencil turns on edit mode
/// (rename, color, order, boost, remove). Docks right, left or bottom (landscape row).
/// </summary>
public sealed class EdgePanel : Window
{
    private readonly MainWindow _main;
    private readonly Border _handle;
    private readonly Border _panel;
    private readonly StackPanel _items;
    private readonly Grid _root;
    private readonly DispatcherTimer _collapseTimer;
    private bool _expanded, _editing, _dragging, _pressed;
    private Point _pressPoint;

    private string Dock => App.Settings.EdgeDock is "Left" or "Bottom" ? App.Settings.EdgeDock : "Right";
    private bool Horizontal => Dock == "Bottom";

    public EdgePanel(MainWindow main)
    {
        _main = main;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Game Booster Edge";
        SourceInitialized += (_, _) => Native.MakeToolWindow(new WindowInteropHelper(this).Handle);

        _handle = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(190, 0, 229, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Opacity = 0.75,
        };
        _handle.MouseEnter += (_, _) => { if (!_dragging) Expand(); };
        _handle.MouseLeftButtonDown += Handle_Down;
        _handle.MouseMove += Handle_Move;
        _handle.MouseLeftButtonUp += Handle_Up;

        _items = new StackPanel();
        _panel = new Border
        {
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(215, 18, 20, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Child = _items,
            Visibility = Visibility.Collapsed,
            RenderTransform = new ScaleTransform(1, 1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6 },
        };
        _root = new Grid { Margin = new Thickness(4) };
        _root.Children.Add(_panel);
        _root.Children.Add(_handle);
        Content = _root;

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); if (!_editing && !IsMouseOver) Collapse(); };
        MouseLeave += (_, _) => { if (!_editing) _collapseTimer.Start(); };
        MouseEnter += (_, _) => _collapseTimer.Stop();
        SizeChanged += (_, _) => Place();

        Relayout();
    }

    /// <summary>Called after dock, language or app list changes.</summary>
    public void Relayout()
    {
        var h = Horizontal;
        _handle.Width = h ? 90 : 7;
        _handle.Height = h ? 7 : 90;
        _handle.HorizontalAlignment = Dock switch { "Left" => HorizontalAlignment.Left, "Right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        _handle.VerticalAlignment = h ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        _handle.ToolTip = L.P("Edge panel: i-hover o i-click. I-drag para ilipat.", "Edge panel: hover or click. Drag to move.");
        _items.Orientation = h ? Orientation.Horizontal : Orientation.Vertical;
        _panel.Margin = Dock switch
        {
            "Left" => new Thickness(14, 0, 0, 0),
            "Bottom" => new Thickness(0, 0, 0, 14),
            _ => new Thickness(0, 0, 14, 0),
        };
        _panel.RenderTransformOrigin = Dock switch
        {
            "Left" => new Point(0, 0.5),
            "Bottom" => new Point(0.5, 1),
            _ => new Point(1, 0.5),
        };
        Rebuild();
        Place();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : 40, hgt = ActualHeight > 0 ? ActualHeight : 120;
        var pos = Math.Clamp(App.Settings.EdgePos, 0.02, 0.98);
        if (Horizontal)
        {
            Top = area.Bottom - hgt;
            Left = Math.Clamp(area.Left + pos * area.Width - w / 2, area.Left, area.Right - w);
        }
        else
        {
            Left = Dock == "Left" ? area.Left : area.Right - w;
            Top = Math.Clamp(area.Top + pos * area.Height - hgt / 2, area.Top, area.Bottom - hgt);
        }
    }

    // ---------- expand / collapse ----------

    private void Expand()
    {
        _collapseTimer.Stop();
        if (_expanded) return;
        _expanded = true;
        Rebuild();
        _panel.Visibility = Visibility.Visible;
        _handle.Opacity = 0.35;
        Sounds.Panel();
        if (App.Settings.Animations)
        {
            var s = (ScaleTransform)_panel.RenderTransform;
            var ease = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
            if (Horizontal) s.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            else s.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            _panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }
    }

    public void Collapse()
    {
        _editing = false;
        if (!_expanded) return;
        _expanded = false;
        _panel.Visibility = Visibility.Collapsed;
        _handle.Opacity = 0.75;
    }

    // ---------- handle: click toggles, drag moves along the edge ----------

    private void Handle_Down(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        _dragging = false;
        _pressPoint = PointToScreenDip(e.GetPosition(this));
        _handle.CaptureMouse();
    }

    private void Handle_Move(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        var p = PointToScreenDip(e.GetPosition(this));
        if (!_dragging && (p - _pressPoint).Length < 6) return;
        if (!_dragging) { _dragging = true; Collapse(); }
        var area = SystemParameters.WorkArea;
        App.Settings.EdgePos = Horizontal
            ? Math.Clamp((p.X - area.Left) / area.Width, 0.02, 0.98)
            : Math.Clamp((p.Y - area.Top) / area.Height, 0.02, 0.98);
        Place();
    }

    private void Handle_Up(object sender, MouseButtonEventArgs e)
    {
        _handle.ReleaseMouseCapture();
        var wasDrag = _dragging;
        _pressed = _dragging = false;
        if (wasDrag) { App.SaveSettings(); return; }
        if (_expanded) Collapse(); else Expand();
    }

    private Point PointToScreenDip(Point local)
    {
        var px = PointToScreen(local);
        var src = PresentationSource.FromVisual(this);
        return src?.CompositionTarget is { } ct ? ct.TransformFromDevice.Transform(px) : px;
    }

    // ---------- content ----------

    private void Rebuild()
    {
        _items.Children.Clear();
        foreach (var g in App.Settings.Games)
        {
            var color = (Color)ColorConverter.ConvertFromString("#FF9F1C");
            var game = g;
            _items.Children.Add(Row(g.Name, g.ExePath, color, isGame: true, boost: true, null,
                () => { Collapse(); _ = _main.PlayFromEdge(game, playFx: true); }));
        }
        var apps = App.Settings.QuickApps;
        for (var i = 0; i < apps.Count; i++)
        {
            var a = apps[i];
            var color = EdgeColors.For(a, i);
            _items.Children.Add(Row(a.Name, a.Path, color, isGame: false, a.Boost, a,
                () => { Collapse(); _ = _main.LaunchQuick(a, EdgeColors.For(a, apps.IndexOf(a))); }));
        }

        // + add, separator, pencil
        _items.Children.Add(RoundButton("+", "#43A047", L.P("Magdagdag ng app", "Add an app"), () =>
        {
            _editing = true; // keep open while the file picker is up
            _main.AddQuickAppFromEdge();
            _editing = false;
            Rebuild();
        }));
        _items.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            Width = Horizontal ? 1 : 36, Height = Horizontal ? 36 : 1,
            Margin = Horizontal ? new Thickness(6, 0, 6, 0) : new Thickness(0, 6, 0, 6),
            HorizontalAlignment = Dock == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right,
        });
        _items.Children.Add(RoundButton(_editing ? "✓" : "✏", _editing ? "#43A047" : "#FFB300",
            _editing ? L.P("Tapos na", "Done") : L.P("I-edit (pangalan, kulay, ayos)", "Edit (name, color, order)"), () =>
            {
                _editing = !_editing;
                if (_editing) Activate(); // so rename boxes can take typing
                else App.SaveSettings();
                Rebuild();
                _main.EdgeAppsChanged();
            }));
    }

    private FrameworkElement Row(string name, string path, Color color, bool isGame, bool boost, QuickApp? app, Action launch)
    {
        var bubble = Bubble(color, IconHelper.Get(path), name, isGame || boost);
        bubble.ToolTip = isGame ? $"Boost & Play: {name}" : boost ? L.P($"Boost + buksan: {name}", $"Boost + open: {name}") : name;

        FrameworkElement label;
        if (_editing && app is not null)
        {
            var tb = new TextBox
            {
                Text = app.Name, Width = 110, VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
                Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(color), CaretBrush = Brushes.White, Padding = new Thickness(3, 1, 3, 1),
            };
            tb.LostFocus += (_, _) => { var t = tb.Text.Trim(); if (t.Length > 0) app.Name = t; App.SaveSettings(); };
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { var t = tb.Text.Trim(); if (t.Length > 0) app.Name = t; App.SaveSettings(); Keyboard.ClearFocus(); } };
            label = tb;
        }
        else
        {
            label = new TextBlock
            {
                Text = name, Foreground = Brushes.White, FontSize = Horizontal ? 11 : 13, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Horizontal ? 70 : 130,
                Opacity = _editing && app is null ? 0.5 : 1,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.8 },
            };
        }

        if (_editing && app is not null)
        {
            bubble.ToolTip = L.P("I-click para palitan ang kulay", "Click to change color");
            bubble.MouseLeftButtonUp += (_, _) => { app.Color = EdgeColors.Next(app.Color ?? EdgeColors.Palette[App.Settings.QuickApps.IndexOf(app) % EdgeColors.Palette.Length]); App.SaveSettings(); Rebuild(); };
        }
        else if (!_editing)
        {
            bubble.MouseLeftButtonUp += (_, _) => launch();
        }

        var row = new StackPanel { Margin = Horizontal ? new Thickness(5, 0, 5, 0) : new Thickness(0, 4, 0, 4) };
        if (Horizontal)
        {
            row.Orientation = Orientation.Vertical;
            if (_editing && app is not null) row.Children.Add(EditTools(app, horizontal: true));
            row.Children.Add(bubble);
            label.Margin = new Thickness(0, 4, 0, 0);
            row.Children.Add(label);
        }
        else
        {
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = Dock == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            label.Margin = Dock == "Left" ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0);
            var parts = new List<FrameworkElement>();
            if (_editing && app is not null) parts.Add(EditTools(app, horizontal: false));
            parts.Add(label);
            parts.Add(bubble);
            if (Dock == "Left") parts.Reverse();
            foreach (var p in parts) row.Children.Add(p);
        }
        if (!_editing) row.Cursor = Cursors.Hand;
        return row;
    }

    private FrameworkElement EditTools(QuickApp app, bool horizontal)
    {
        var list = App.Settings.QuickApps;
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = horizontal ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(Mini("✕", "#E53935", L.P("Tanggalin", "Remove"), () => { list.Remove(app); Changed(); }));
        sp.Children.Add(Mini(horizontal ? "◀" : "▲", "#546E7A", L.P("Itaas", "Move up"), () => Move(app, -1)));
        sp.Children.Add(Mini(horizontal ? "▶" : "▼", "#546E7A", L.P("Ibaba", "Move down"), () => Move(app, 1)));
        sp.Children.Add(Mini("⚡", app.Boost ? "#FF9F1C" : "#37474F",
            app.Boost ? L.P("Boost bago buksan: ON", "Boost before opening: ON") : L.P("Boost bago buksan: OFF", "Boost before opening: OFF"),
            () => { app.Boost = !app.Boost; Changed(); }));
        return sp;
    }

    private void Move(QuickApp app, int dir)
    {
        var list = App.Settings.QuickApps;
        var i = list.IndexOf(app);
        var j = i + dir;
        if (i < 0 || j < 0 || j >= list.Count) return;
        // Keep the color it has now, even if it came from its old position.
        app.Color ??= EdgeColors.Palette[i % EdgeColors.Palette.Length];
        var other = list[j];
        other.Color ??= EdgeColors.Palette[j % EdgeColors.Palette.Length];
        list[i] = other;
        list[j] = app;
        Changed();
    }

    private void Changed()
    {
        App.SaveSettings();
        Rebuild();
        _main.EdgeAppsChanged();
    }

    private static FrameworkElement Bubble(Color color, ImageSource? icon, string name, bool boostMark)
    {
        var g = new Grid { Width = 48, Height = 48, Cursor = Cursors.Hand };
        g.Children.Add(new Shapes.Ellipse
        {
            Fill = EdgeColors.Gradient(color),
            Stroke = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), StrokeThickness = 1.5,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = color, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.7 },
        });
        // Gloss on the top half.
        g.Children.Add(new Shapes.Ellipse
        {
            Width = 34, Height = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0),
            Fill = new LinearGradientBrush(Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90),
            IsHitTestVisible = false,
        });
        g.Children.Add(icon is not null
            ? new Image { Source = icon, Width = 26, Height = 26, IsHitTestVisible = false }
            : new TextBlock
            {
                Text = name.Length > 0 ? name[..1].ToUpperInvariant() : "?", Foreground = Brushes.White, FontSize = 20,
                FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            });
        if (boostMark)
            g.Children.Add(new TextBlock
            {
                Text = "⚡", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 0)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -2, -2), IsHitTestVisible = false,
            });
        var scale = new ScaleTransform(1, 1);
        g.RenderTransformOrigin = new Point(0.5, 0.5);
        g.RenderTransform = scale;
        g.MouseEnter += (_, _) => { scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(110))); scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(110))); };
        g.MouseLeave += (_, _) => { scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(110))); scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(110))); };
        return g;
    }

    private FrameworkElement RoundButton(string text, string hex, string tip, Action click)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var g = new Grid
        {
            Width = 40, Height = 40, Cursor = Cursors.Hand, ToolTip = tip,
            Margin = Horizontal ? new Thickness(5, 0, 5, 0) : new Thickness(0, 4, 4, 4),
            HorizontalAlignment = Dock == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = Horizontal ? VerticalAlignment.Top : VerticalAlignment.Center,
        };
        if (Dock == "Left") g.Margin = new Thickness(4, 4, 0, 4);
        g.Children.Add(new Shapes.Ellipse { Fill = EdgeColors.Gradient(c), Stroke = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), StrokeThickness = 1.5 });
        g.Children.Add(new TextBlock
        {
            Text = text, Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0),
        });
        g.MouseLeftButtonUp += (_, _) => click();
        return g;
    }

    private static FrameworkElement Mini(string text, string hex, string tip, Action click)
    {
        var b = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(2, 0, 2, 0),
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), Cursor = Cursors.Hand, ToolTip = tip,
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}
