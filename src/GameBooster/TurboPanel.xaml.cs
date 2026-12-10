using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

/// <summary>
/// The in-game overlay. Sits on the right edge, on top of a windowed or borderless game.
/// Updates once a second only while it is visible.
/// </summary>
public partial class TurboPanel : Window
{
    private static readonly Brush Active = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x1C));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly LiveStats _stats = new();
    private readonly SystemMonitor _cpu = new();
    private readonly MainWindow _main;
    private bool _busy;

    public TurboPanel(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        _timer.Tick += async (_, _) => await RefreshAsync();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { _timer.Start(); _ = RefreshAsync(); BuildQuickApps(); MarkMode(); }
            else _timer.Stop();
        };
    }

    /// <summary>Shows the panel at the right edge of the screen the mouse is on.</summary>
    public void ShowPanel()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 8;
        Top = area.Top + 40;
        Show();
        Activate();
    }

    public void Toggle()
    {
        if (IsVisible) Hide();
        else ShowPanel();
    }

    private async Task RefreshAsync()
    {
        ClockText.Text = DateTime.Now.ToString("h:mm");
        var cpu = _cpu.GetCpuPercent();
        await Task.Run(_stats.Sample);
        var mem = SystemMonitor.GetMemory();

        CpuText.Text = $"{cpu:0}";
        CpuArc.Data = Gauges.Arc(cpu, 48, 48, 44);
        GpuText.Text = $"{_stats.GpuPercent:0}";
        GpuArc.Data = Gauges.Arc(_stats.GpuPercent, 48, 48, 44);
        BattText.Text = _stats.BatteryPercent is int b ? $"{(_stats.Charging ? "⚡" : "🔋")} {b}%" : "";
        NetText.Text = _stats.NetKBps >= 1024 ? $"🌐 {_stats.NetKBps / 1024:0.0} MB/s" : $"🌐 {_stats.NetKBps:0.0} KB/s";
        RamText.Text = $"RAM {mem.UsedPercent:0}%  ·  {mem.AvailableBytes / 1073741824.0:0.0} GB " + L.P("libre", "free");
    }

    private void MarkMode()
    {
        var boosted = App.Engine.HasSomethingToRestore;
        foreach (var b in new[] { ModeMedium, ModeHigh, ModeOff })
            b.Foreground = Brushes.White;
        if (!boosted) ModeOff.Foreground = Active;
        StatusText.Text = boosted ? L.P("Naka-boost", "Boosted") : "Normal mode";
    }

    private async void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button b) return;
        _busy = true;
        try
        {
            if ((string)b.Tag == "Off")
            {
                StatusText.Text = L.P("Nire-restore...", "Restoring...");
                var n = await Task.Run(App.Engine.Restore);
                StatusText.Text = L.P($"Normal mode. Na-unfreeze ang {n} app.", $"Normal mode. Unfroze {n} apps.");
                MarkMode();
                return;
            }
            var profile = (string)b.Tag == "Medium" ? BoostProfile.Medium : BoostProfile.High;
            StatusText.Text = L.P($"Nagbo-boost ({profile})...", $"Boosting ({profile})...");
            var r = await Task.Run(() => App.Engine.Boost(profile, App.Settings, null));
            foreach (var m in new[] { ModeMedium, ModeHigh, ModeOff }) m.Foreground = Brushes.White;
            b.Foreground = Active;
            StatusText.Text = L.P($"{profile}: +{r.FreedBytes / 1048576:N0} MB, {r.Frozen} na-freeze", $"{profile}: +{r.FreedBytes / 1048576:N0} MB, {r.Frozen} frozen");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Error: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private async void CleanRam_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        StatusText.Text = L.P("Nililinis ang RAM...", "Cleaning RAM...");
        var r = await Task.Run(() => App.Engine.Boost(BoostProfile.Medium, App.Settings, null));
        StatusText.Text = L.P($"+{r.FreedBytes / 1048576:N0} MB na-free", $"+{r.FreedBytes / 1048576:N0} MB freed");
        _busy = false;
    }

    private async void FreezeTop_Click(object sender, RoutedEventArgs e)
    {
        var cls = App.Engine.MakeClassifier(App.Settings);
        var procs = await Task.Run(App.Monitor.GetProcesses);
        var frozen = App.Engine.FrozenPids;
        var top = procs
            .Where(p => ProcessClassifier.IsFreezable(cls.Classify(p)) && !frozen.Contains(p.Pid))
            .OrderByDescending(p => p.WorkingSetBytes)
            .FirstOrDefault();
        if (top is null) { StatusText.Text = L.P("Walang app na pwedeng i-freeze.", "No app can be frozen."); return; }
        StatusText.Text = App.Engine.FreezeOne(top, cls)
            ? L.P($"Na-freeze: {top.Name} ({top.WorkingSetBytes / 1048576:N0} MB)", $"Frozen: {top.Name} ({top.WorkingSetBytes / 1048576:N0} MB)")
            : L.P($"Hindi ma-freeze ang {top.Name}", $"Can't freeze {top.Name}");
        MarkMode();
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var n = await Task.Run(App.Engine.Restore);
        StatusText.Text = L.P($"Na-restore ang {n} app.", $"Restored {n} apps.");
        MarkMode();
    }

    private void OpenBooster_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Show();
        _main.Activate();
    }

    private void BuildQuickApps()
    {
        QuickApps.Children.Clear();
        var items = App.Settings.Games.Select(g => (g.Name, Path: g.ExePath, Color: (Color)ColorConverter.ConvertFromString("#FF9F1C")))
            .Concat(App.Settings.QuickApps.Select((a, i) => (a.Name, a.Path, Color: EdgeColors.For(a, i))))
            .Take(8);
        foreach (var (name, path, color) in items)
        {
            var icon = IconHelper.Get(path);
            var btn = new Button { Style = (Style)FindResource("TileBtn"), Width = 64, ToolTip = name };
            btn.Content = icon is not null
                ? new Image { Source = icon, Width = 30, Height = 30 }
                : new TextBlock { Text = name.Length > 0 ? name[..1] : "?", Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.Bold };
            var p = path;
            btn.Click += (_, _) =>
            {
                try
                {
                    Hide();
                    LaunchFx.Play(name, icon, color);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = System.IO.Path.GetDirectoryName(p) ?? "",
                    })?.Dispose();
                    StatusText.Text = L.P($"Binubuksan: {name}", $"Opening: {name}");
                }
                catch (Exception ex)
                {
                    StatusText.Text = L.P($"Hindi mabuksan: {ex.Message}", $"Can't open: {ex.Message}");
                }
            };
            QuickApps.Children.Add(btn);
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Hide();
    }

    // Clicking back into the game hides the panel, like a phone game overlay.
    private void Window_Deactivated(object? sender, EventArgs e) => Hide();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _stats.Dispose();
        base.OnClosed(e);
    }
}
