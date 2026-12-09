using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameBooster.Core;
using GameBooster.Services;
using Microsoft.Win32;
using Shapes = System.Windows.Shapes;

namespace GameBooster;

public sealed class ProcRow
{
    public required ProcInfo Info { get; init; }
    public string Name => Info.Name;
    public double RamMb => Info.WorkingSetBytes / 1048576.0;
    public double Cpu => Info.CpuPercent;
    public required string Label { get; init; }
    public required string Status { get; init; }
}

public partial class MainWindow : Window
{
    private static readonly Color GreenC = Color.FromRgb(0x39, 0xFF, 0x88);
    private static readonly Color OrangeC = Color.FromRgb(0xFF, 0x9F, 0x1C);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private BoostProfile _profile;
    private GameSession? _session;
    private bool _busy, _analyzing, _ready;
    private double _lastCpu;
    private int _tick;
    private WallpaperController _wall = null!;
    private UpdateInfo? _update;
    private int _stars;
    private TurboPanel? _turbo;
    private TrayIcon? _tray;
    private bool _exiting;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int HotkeyId = 0xB005, WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000, VK_G = 0x47;
    private bool _hotkeyOk;

    public MainWindow()
    {
        InitializeComponent();
        BuildBlades();

        _profile = App.Settings.DefaultProfile;
        (_profile == BoostProfile.Medium ? ProfMedium : ProfHigh).IsChecked = true;
        ApplyProfileLook();

        var admin = Admin.IsAdmin();
        AdminBtn.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
        AdminBadge.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;

        AnimToggle.IsChecked = App.Settings.Animations;
        ProtectedInfo.Text =
            $"{ProtectedProcesses.All.Count} system, security, driver, anti-cheat at game launcher processes ang hindi kailanman gagalawin. " +
            "Kasama rin ang lahat ng Windows services at mga app sa loob ng Windows folder.";
        DataInfo.Text = $"Settings at restore file: {App.DataDir}";
        RefreshWhitelist();
        RefreshGames();

        (App.Settings.DarkMode ? ThemeDark : ThemeLight).IsChecked = true;
        ElectricToggle.IsChecked = App.Settings.ElectricEffect;
        AutoUpdToggle.IsChecked = App.Settings.AutoCheckUpdates;
        _wall = new WallpaperController(WallA, WallB, WallDim, Electric);
        PanelSlider.Value = App.Settings.PanelOpacity;
        PanelSliderText.Text = $"{App.Settings.PanelOpacity}%";
        ApplyWallpaper();
        SetSideExpanded(App.Settings.SideExpanded);
        BuildStars();
        UpdInfo.Text = $"Version {Updater.Current}. Kinukuha ang update mula sa {Updater.RepoUrl}/releases";
        TrayMinToggle.IsChecked = App.Settings.MinimizeToTray;
        TrayCloseToggle.IsChecked = App.Settings.CloseToTray;
        SetupTray();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && App.Settings.MinimizeToTray) HideToTray();
            PauseOrResumeEffects();
        };
        IsVisibleChanged += (_, _) => PauseOrResumeEffects();
        SourceInitialized += (_, _) => RegisterTurboHotkey();
        Closed += (_, _) =>
        {
            _tray?.Dispose();
            if (_hotkeyOk) UnregisterHotKey(new System.Windows.Interop.WindowInteropHelper(this).Handle, HotkeyId);
        };
        if (App.Settings.AutoCheckUpdates)
            Loaded += async (_, _) => { await Task.Delay(4000); await CheckUpdateAsync(silent: true); };

        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _ready = true;
        OnTick();
        StartIdleSpin();
        Closing += OnClosingWindow;
    }

    // ---------- live stats ----------

    private void OnTick()
    {
        var mem = SystemMonitor.GetMemory();
        _lastCpu = App.Monitor.GetCpuPercent();
        var score = HealthAnalyzer.Score(mem.UsedPercent, _lastCpu);

        HdrRam.Text = $"RAM {mem.UsedPercent:0}%  ·  {mem.AvailableBytes / 1073741824.0:0.0} GB libre";
        HdrCpu.Text = $"CPU {_lastCpu:0}%";
        HdrHealth.Text = $"Health {score}";
        HdrHealth.Foreground = (Brush)FindResource(score >= 80 ? "Good" : score >= 55 ? "Warn" : "Bad");

        if (!_busy)
        {
            GaugeBig.Text = $"{mem.UsedPercent:0}%";
            DrawArc(mem.UsedPercent);
        }

        if (Tabs.SelectedIndex == 1 && ++_tick % 2 == 0) RefreshAnalyzer();
        if (_session is not null) TickSession();
    }

    private void DrawArc(double percent)
    {
        const double c = 150, r = 135;
        var p = Math.Clamp(percent, 0.5, 99.5) / 100.0;
        var angle = p * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        RamArc.Data = geo;
    }

    // ---------- animation ----------

    private void BuildBlades()
    {
        for (int i = 0; i < 6; i++)
        {
            var blade = new Shapes.Polygon
            {
                Points = new PointCollection { new(100, 100), new(88, 8), new(112, 8), new(118, 60) },
                Fill = (Brush)FindResource("Cyan"),
                RenderTransform = new RotateTransform(i * 60, 100, 100),
            };
            Blades.Children.Add(blade);
        }
    }

    private static DoubleAnimation Spin(double seconds) =>
        new(0, 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };

    private void StartIdleSpin()
    {
        if (!App.Settings.Animations)
        {
            RingRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            BladeRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            return;
        }
        RingRotate.BeginAnimation(RotateTransform.AngleProperty, Spin(24));
        BladeRotate.BeginAnimation(RotateTransform.AngleProperty, Spin(40));
    }

    private void StartBoostAnimation()
    {
        GaugeFreed.Text = "";
        GaugeSmall.Text = "Nagbo-boost...";
        if (!App.Settings.Animations) return;
        _wall.Burst(Gauge.TranslatePoint(new Point(150, 150), Electric));
        RingRotate.BeginAnimation(RotateTransform.AngleProperty, Spin(1.0));
        BladeRotate.BeginAnimation(RotateTransform.AngleProperty, Spin(0.35));
        Blades.BeginAnimation(OpacityProperty, new DoubleAnimation(0.18, 0.7, TimeSpan.FromMilliseconds(400)));
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.06, 0.3, TimeSpan.FromMilliseconds(350))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
    }

    private void StopBoostAnimation()
    {
        GaugeSmall.Text = "RAM ginagamit";
        Blades.BeginAnimation(OpacityProperty, new DoubleAnimation(0.18, TimeSpan.FromMilliseconds(600)));
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.06, TimeSpan.FromMilliseconds(600)));
        StartIdleSpin();
    }

    private async Task CountUp(long mb)
    {
        if (!App.Settings.Animations || mb <= 0)
        {
            GaugeFreed.Text = $"+{mb:N0} MB";
            return;
        }
        const int steps = 30;
        for (int i = 1; i <= steps; i++)
        {
            GaugeFreed.Text = $"+{mb * i / steps:N0} MB";
            await Task.Delay(30);
        }
    }

    // ---------- boost ----------

    private void Profile_Checked(object sender, RoutedEventArgs e)
    {
        _profile = sender == ProfMedium ? BoostProfile.Medium : BoostProfile.High;
        ApplyProfileLook();
        if (App.Settings is not null && App.Settings.DefaultProfile != _profile)
        {
            App.Settings.DefaultProfile = _profile;
            App.SaveSettings();
        }
    }

    private void ApplyProfileLook()
    {
        Application.Current.Resources["Accent"] = new SolidColorBrush(_profile == BoostProfile.Medium ? GreenC : OrangeC);
        ProfileDesc.Text = BoostPlan.Describe(_profile);
    }

    private async void BoostBtn_Click(object sender, RoutedEventArgs e) => await RunBoostAsync(_profile, null);

    private async Task<BoostResult?> RunBoostAsync(BoostProfile profile, string? gameProcessName)
    {
        if (_busy) return null;
        _busy = true;
        BoostBtn.IsEnabled = RestoreBtn.IsEnabled = false;
        StartBoostAnimation();
        try
        {
            var minShow = Task.Delay(App.Settings.Animations ? 1800 : 0);
            var work = Task.Run(() => App.Engine.Boost(profile, App.Settings, gameProcessName));
            if (App.Settings.Animations && _session is null)
            {
                await Task.Delay(700);
                _wall.Burst(Gauge.TranslatePoint(new Point(150, 150), Electric), 8);
            }
            await Task.WhenAll(minShow, work);
            var r = work.Result;

            StopBoostAnimation();
            _busy = false;
            OnTick();
            await CountUp(r.FreedBytes / 1048576);
            BoostLog.Text = FormatResult(r);
            return r;
        }
        catch (Exception ex)
        {
            StopBoostAnimation();
            BoostLog.Text = "Nagka-error habang nagbo-boost: " + ex.Message;
            return null;
        }
        finally
        {
            _busy = false;
            BoostBtn.IsEnabled = RestoreBtn.IsEnabled = true;
        }
    }

    private static string FormatResult(BoostResult r)
    {
        var lines = new List<string>
        {
            $"Profile: {r.Profile}",
            $"RAM na-free: {r.FreedBytes / 1048576:N0} MB",
            $"Na-trim ang RAM ng {r.Trimmed} background apps",
        };
        if (r.Profile == BoostProfile.High) lines.Add($"Na-freeze: {r.Frozen} apps");
        if (r.StandbyPurged) lines.Add("Nalinis ang standby RAM");
        if (r.PowerSwitched) lines.Add("Power plan: High Performance");
        if (r.ServicesPaused > 0) lines.Add($"Na-pause: {r.ServicesPaused} background services");
        lines.AddRange(r.Notes);
        return string.Join("\n", lines);
    }

    private async void RestoreBtn_Click(object sender, RoutedEventArgs e) => await RestoreAllAsync("Na-restore");

    private async Task RestoreAllAsync(string prefix)
    {
        RestoreBtn.IsEnabled = false;
        var n = await Task.Run(App.Engine.Restore);
        RestoreBtn.IsEnabled = true;
        GaugeFreed.Text = "";
        BoostLog.Text = $"{prefix}: {n} app ang na-unfreeze. Ibinalik ang power plan at services.";
        if (Tabs.SelectedIndex == 1) RefreshAnalyzer();
    }

    // ---------- games ----------

    private void RefreshGames()
    {
        GamesList.ItemsSource = null;
        GamesList.ItemsSource = App.Settings.Games;
        GamesEmpty.Visibility = App.Settings.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshSide();
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Laro (*.exe)|*.exe", Title = "Piliin ang .exe ng laro" };
        if (dlg.ShowDialog(this) != true) return;
        if (App.Settings.Games.Any(g => string.Equals(g.ExePath, dlg.FileName, StringComparison.OrdinalIgnoreCase)))
            return;

        string name;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(dlg.FileName);
            name = !string.IsNullOrWhiteSpace(v.ProductName) ? v.ProductName!
                 : !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription!
                 : System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        }
        catch
        {
            name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        }

        App.Settings.Games.Add(new GameEntry { Name = name.Trim(), ExePath = dlg.FileName, Profile = _profile });
        App.SaveSettings();
        RefreshGames();
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GameEntry g) return;
        App.Settings.Games.Remove(g);
        App.SaveSettings();
        RefreshGames();
    }

    private void GameProfile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) App.SaveSettings();
    }

    private async void PlayGame_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameEntry g) await PlayAsync(g);
    }

    private async Task PlayAsync(GameEntry g)
    {
        if (_session is not null)
        {
            MessageBox.Show(this, $"Naglalaro ka pa ng {_session.GameName}. Tapusin muna iyon.", "Game Booster");
            return;
        }
        if (!File.Exists(g.ExePath))
        {
            MessageBox.Show(this, "Hindi makita ang file:\n" + g.ExePath, "Game Booster");
            return;
        }

        Tabs.SelectedIndex = 0;
        var r = await RunBoostAsync(g.Profile, g.ProcessName);
        if (r is null) return;

        var session = new GameSession(g, BoostPlan.For(g.Profile).GamePriority);
        if (!session.Launch())
        {
            await RestoreAllAsync("Hindi nabuksan ang laro, na-restore");
            return;
        }
        _session = session;
        PauseOrResumeEffects();
        SessionBar.Visibility = Visibility.Visible;
        SessionText.Text = $"Binubuksan ang {g.Name} ({g.Profile})...";
    }

    private void TickSession()
    {
        var s = _session!;
        switch (s.Tick())
        {
            case SessionState.WaitingForGame:
                SessionText.Text = $"Hinihintay bumukas ang {s.GameName}...";
                break;
            case SessionState.Running:
                SessionText.Text = $"Naglalaro: {s.GameName}  ·  {s.PlayTime:hh\\:mm\\:ss}  ·  naka-boost";
                break;
            case SessionState.Ended:
                _session = null;
                PauseOrResumeEffects();
                SessionBar.Visibility = Visibility.Collapsed;
                _ = RestoreAllAsync($"Tapos na ang {s.GameName} ({s.PlayTime:hh\\:mm\\:ss}), na-restore");
                break;
            case SessionState.GameNotFound:
                _session = null;
                PauseOrResumeEffects();
                SessionBar.Visibility = Visibility.Visible;
                SessionText.Text = "Hindi ko makita ang process ng laro (baka launcher ang napili). Naka-boost pa rin; pindutin ang Restore pagkatapos.";
                break;
        }
    }

    private async void EndSession_Click(object sender, RoutedEventArgs e)
    {
        _session = null;
        PauseOrResumeEffects();
        SessionBar.Visibility = Visibility.Collapsed;
        await RestoreAllAsync("Na-restore");
    }

    // ---------- analyzer ----------

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || e.Source != Tabs) return;
        if (Tabs.SelectedIndex == 1) RefreshAnalyzer();
        if (Tabs.SelectedIndex == 3 && !_storeLoaded) _ = LoadStoreAsync();
    }

    private async void RefreshAnalyzer()
    {
        if (_analyzing) return;
        _analyzing = true;
        try
        {
            var procs = await Task.Run(App.Monitor.GetProcesses);
            var cls = App.Engine.MakeClassifier(App.Settings);
            var mem = SystemMonitor.GetMemory();
            var health = HealthAnalyzer.Analyze(mem.UsedPercent, _lastCpu, mem.TotalBytes, procs, cls);
            AnScore.Text = health.Score.ToString();
            AnScore.Foreground = (Brush)FindResource(health.Score >= 80 ? "Good" : health.Score >= 55 ? "Warn" : "Bad");
            AnRating.Text = health.Rating;
            AnAdvice.ItemsSource = health.Advice;

            var frozen = App.Engine.FrozenPids;
            var selectedPid = (ProcGrid.SelectedItem as ProcRow)?.Info.Pid;
            var rows = procs
                .Where(p => p.Pid > 4)
                .OrderByDescending(p => p.WorkingSetBytes)
                .Take(40)
                .Select(p => new ProcRow
                {
                    Info = p,
                    Label = ProcessClassifier.Label(cls.Classify(p)),
                    Status = frozen.Contains(p.Pid) ? "Naka-freeze" : "Tumatakbo",
                })
                .ToList();
            ProcGrid.ItemsSource = rows;
            if (selectedPid is int pid) ProcGrid.SelectedItem = rows.FirstOrDefault(r => r.Info.Pid == pid);
        }
        finally
        {
            _analyzing = false;
        }
    }

    private void FreezeSel_Click(object sender, RoutedEventArgs e)
    {
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = "Pumili muna ng app sa listahan."; return; }
        var cls = App.Engine.MakeClassifier(App.Settings);
        AnStatus.Text = App.Engine.FreezeOne(row.Info, cls)
            ? $"Na-freeze ang {row.Name}."
            : $"Hindi pwedeng i-freeze ang {row.Name} ({row.Label}).";
        RefreshAnalyzer();
    }

    private void ResumeSel_Click(object sender, RoutedEventArgs e)
    {
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = "Pumili muna ng app sa listahan."; return; }
        App.Engine.ResumeOne(row.Info.Pid);
        AnStatus.Text = $"Tumatakbo na ulit ang {row.Name}.";
        RefreshAnalyzer();
    }

    private void WhitelistSel_Click(object sender, RoutedEventArgs e)
    {
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = "Pumili muna ng app sa listahan."; return; }
        AddToWhitelist(row.Name);
        AnStatus.Text = $"Naka-whitelist na ang {row.Name}.";
        RefreshAnalyzer();
    }

    // ---------- settings ----------

    private void RefreshWhitelist()
    {
        WhiteList.ItemsSource = null;
        WhiteList.ItemsSource = App.Settings.Whitelist;
    }

    private void AddToWhitelist(string name)
    {
        var n = ProtectedProcesses.Normalize(name);
        if (n.Length == 0 || App.Settings.Whitelist.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
        App.Settings.Whitelist.Add(n);
        App.SaveSettings();
        RefreshWhitelist();
    }

    private void WhiteAdd_Click(object sender, RoutedEventArgs e)
    {
        AddToWhitelist(WhiteInput.Text);
        WhiteInput.Text = "";
    }

    private void WhiteRemove_Click(object sender, RoutedEventArgs e)
    {
        if (WhiteList.SelectedItem is not string s) return;
        App.Settings.Whitelist.Remove(s);
        App.SaveSettings();
        RefreshWhitelist();
    }

    private void AnimToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.Animations = AnimToggle.IsChecked == true;
        App.SaveSettings();
        StartIdleSpin();
        ApplyWallpaper();
    }

    private void AdminBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null || App.Engine.HasSomethingToRestore)
        {
            MessageBox.Show(this, "Mag-Restore muna bago i-restart bilang Admin.", "Game Booster");
            return;
        }
        App.RestartElevated();
    }

    private void OnClosingWindow(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_exiting && !App.ShuttingDown && App.Settings.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        if (_session is null && !App.Engine.HasSomethingToRestore) return;
        var answer = MessageBox.Show(this,
            "Naka-boost pa. Kapag isinara ang Game Booster, ire-restore ang lahat ng apps. Isara na?",
            "Game Booster", MessageBoxButton.YesNo);
        if (answer != MessageBoxResult.Yes) e.Cancel = true;
    }

    // ---------- effects, theme ----------

    /// <summary>Wallpaper and bolts stop while a game runs or the window is minimized.</summary>
    private void PauseOrResumeEffects()
    {
        if (_session is not null || WindowState == WindowState.Minimized || !IsVisible) _wall.Pause();
        else _wall.Resume();
    }

    private void ApplyWallpaper()
    {
        _wall.Configure(App.Settings.Wallpapers, App.Settings.WallpaperSeconds, App.Settings.Animations, App.Settings.ElectricEffect);
        ThemeManager.Apply(App.Settings.DarkMode, _wall.HasPictures, App.Settings.PanelOpacity);
        WallInfo.Text = _wall.HasPictures ? $"{App.Settings.Wallpapers.Count} picture(s)" : "Walang wallpaper";
        BuildBuiltinWalls();
        PauseOrResumeEffects();
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.DarkMode = ThemeDark.IsChecked == true;
        App.SaveSettings();
        ThemeManager.Apply(App.Settings.DarkMode, _wall.HasPictures, App.Settings.PanelOpacity);
    }

    private void PanelSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        App.Settings.PanelOpacity = (int)PanelSlider.Value;
        PanelSliderText.Text = $"{App.Settings.PanelOpacity}%";
        App.SaveSettings();
        ThemeManager.Apply(App.Settings.DarkMode, _wall.HasPictures, App.Settings.PanelOpacity);
    }

    private void BuildBuiltinWalls()
    {
        BuiltinWalls.Children.Clear();
        foreach (var (file, name) in BuiltinWallpapers.All)
        {
            var path = BuiltinWallpapers.PathFor(file);
            var on = App.Settings.Wallpapers.Contains(path, StringComparer.OrdinalIgnoreCase);
            var thumb = new System.Windows.Media.Imaging.BitmapImage();
            thumb.BeginInit();
            thumb.UriSource = new Uri($"pack://application:,,,/Assets/Wallpapers/{file}");
            thumb.DecodePixelWidth = 200;
            thumb.EndInit();
            var card = new StackPanel();
            card.Children.Add(new Border
            {
                Width = 160, Height = 90, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(3),
                BorderBrush = on ? (Brush)FindResource("Cyan") : Brushes.Transparent,
                Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill },
            });
            card.Children.Add(new TextBlock { Text = (on ? "✓ " : "") + name, Margin = new Thickness(2, 4, 0, 0), FontSize = 12 });
            var btn = new Button { Style = (Style)FindResource("SideBtn"), Content = card, Margin = new Thickness(0, 0, 8, 0), ToolTip = on ? "Naka-on" : "I-click para idagdag" };
            btn.Click += (_, _) => ToggleBuiltin(file);
            BuiltinWalls.Children.Add(btn);
        }
    }

    private void ToggleBuiltin(string file)
    {
        var path = BuiltinWallpapers.PathFor(file);
        var existing = App.Settings.Wallpapers.FirstOrDefault(w => string.Equals(w, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) App.Settings.Wallpapers.Remove(existing);
        else if (BuiltinWallpapers.Extract(file) is { } p) App.Settings.Wallpapers.Add(p);
        App.SaveSettings();
        ApplyWallpaper();
    }

    private void WallBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var next = new MenuItem { Header = "Susunod na wallpaper", IsEnabled = _wall.HasPictures };
        next.Click += (_, _) => _wall.Next();
        var pick = new MenuItem { Header = "Pumili ng sariling picture..." };
        pick.Click += (_, _) => PickWallpaper_Click(this, new RoutedEventArgs());
        var settings = new MenuItem { Header = "Wallpaper settings (gawa natin, linaw, effects)" };
        settings.Click += (_, _) => Tabs.SelectedIndex = 3;
        var off = new MenuItem { Header = "Alisin ang wallpaper", IsEnabled = _wall.HasPictures };
        off.Click += (_, _) => ClearWallpaper_Click(this, new RoutedEventArgs());
        menu.Items.Add(next);
        menu.Items.Add(pick);
        menu.Items.Add(settings);
        menu.Items.Add(new Separator());
        menu.Items.Add(off);
        menu.PlacementTarget = WallBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void PickWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            Multiselect = true,
            Title = "Pumili ng pictures para sa wallpaper",
        };
        if (dlg.ShowDialog(this) != true) return;

        // Copy into the app's folder so the wallpaper keeps working if the originals move.
        var dir = System.IO.Path.Combine(App.DataDir, "wallpapers");
        Directory.CreateDirectory(dir);
        foreach (var f in dlg.FileNames)
        {
            try
            {
                var dest = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(f));
                File.Copy(f, dest, overwrite: true);
                if (!App.Settings.Wallpapers.Contains(dest, StringComparer.OrdinalIgnoreCase))
                    App.Settings.Wallpapers.Add(dest);
            }
            catch { /* unreadable file: skip */ }
        }
        App.SaveSettings();
        ApplyWallpaper();
    }

    private void ClearWallpaper_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Wallpapers.Clear();
        App.SaveSettings();
        ApplyWallpaper();
    }

    private void ElectricToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.ElectricEffect = ElectricToggle.IsChecked == true;
        App.SaveSettings();
        ApplyWallpaper();
    }

    // ---------- side panel ----------

    private void SetSideExpanded(bool expanded)
    {
        SideBar.Width = expanded ? 210 : 68;
        var v = expanded ? Visibility.Visible : Visibility.Collapsed;
        SideTitle.Visibility = SideAddText.Visibility = v;
        RefreshSide();
    }

    private void SideToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.SideExpanded = !App.Settings.SideExpanded;
        App.SaveSettings();
        SetSideExpanded(App.Settings.SideExpanded);
    }

    private void RefreshSide()
    {
        SideItems.Children.Clear();
        foreach (var g in App.Settings.Games)
            SideItems.Children.Add(SideButton(g.Name, g.ExePath, $"Boost & Play: {g.Name} ({g.Profile})", isGame: true,
                async () => await PlayAsync(g), null));
        foreach (var a in App.Settings.QuickApps)
            SideItems.Children.Add(SideButton(a.Name, a.Path, $"Buksan: {a.Name}", isGame: false,
                () => { LaunchQuickApp(a); return Task.CompletedTask; },
                () => { App.Settings.QuickApps.Remove(a); App.SaveSettings(); RefreshSide(); }));
    }

    private Button SideButton(string name, string path, string tip, bool isGame, Func<Task> onClick, Action? onRemove)
    {
        var icon = IconHelper.Get(path);
        FrameworkElement pic = icon is not null
            ? new Image { Source = icon, Width = 28, Height = 28 }
            : new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(6),
                Background = (Brush)FindResource("PanelHi"),
                Child = new TextBlock
                {
                    Text = name.Length > 0 ? name[..1].ToUpperInvariant() : "?",
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = FontWeights.Bold,
                },
            };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Grid
        {
            Children =
            {
                pic,
                // Small accent dot marks games (they get boosted before launch).
                new Shapes.Ellipse
                {
                    Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, -3, -3), Fill = (Brush)FindResource(isGame ? "Warn" : "Good"),
                    Visibility = isGame ? Visibility.Visible : Visibility.Collapsed,
                },
            },
        });
        if (App.Settings.SideExpanded)
            row.Children.Add(new TextBlock
            {
                Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 120,
            });

        var btn = new Button { Style = (Style)FindResource("SideBtn"), Content = row, ToolTip = tip };
        btn.Click += async (_, _) => await onClick();
        if (onRemove is not null)
        {
            var menu = new ContextMenu();
            var remove = new MenuItem { Header = "Tanggalin sa side panel" };
            remove.Click += (_, _) => onRemove();
            menu.Items.Add(remove);
            btn.ContextMenu = menu;
        }
        return btn;
    }

    private void AddQuickApp_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Apps (*.exe;*.lnk)|*.exe;*.lnk", Title = "Pumili ng app para sa side panel", DereferenceLinks = true };
        if (dlg.ShowDialog(this) != true) return;
        if (App.Settings.QuickApps.Any(a => string.Equals(a.Path, dlg.FileName, StringComparison.OrdinalIgnoreCase))) return;
        string name;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(dlg.FileName);
            name = !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription!
                 : System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        }
        catch
        {
            name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        }
        App.Settings.QuickApps.Add(new QuickApp { Name = name.Trim(), Path = dlg.FileName });
        App.SaveSettings();
        RefreshSide();
    }

    private void LaunchQuickApp(QuickApp a)
    {
        try
        {
            Process.Start(new ProcessStartInfo(a.Path)
            {
                UseShellExecute = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(a.Path) ?? "",
            })?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Hindi mabuksan ang {a.Name}: {ex.Message}", "Game Booster");
        }
    }

    // ---------- updates ----------

    private void AutoUpd_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.AutoCheckUpdates = AutoUpdToggle.IsChecked == true;
        App.SaveSettings();
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync(silent: false);

    private async Task CheckUpdateAsync(bool silent)
    {
        CheckUpdBtn.IsEnabled = false;
        try
        {
            _update = await Updater.CheckAsync();
            if (_update is null)
            {
                UpdInfo.Text = $"Version {Updater.Current}. Latest ka na.";
                return;
            }
            UpdInfo.Text = $"May bagong version: {_update.Tag}. Pindutin ang I-update sa taas.";
            UpdateText.Text = $"Bagong update {_update.Tag}";
            UpdateBanner.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            if (!silent) UpdInfo.Text = "Hindi maka-check ng update: " + ex.Message;
        }
        finally
        {
            CheckUpdBtn.IsEnabled = true;
        }
    }

    private async void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_update is null) return;
        if (_session is not null)
        {
            MessageBox.Show(this, "Tapusin muna ang laro bago mag-update.", "Game Booster");
            return;
        }
        UpdateText.Text = "Dina-download...";
        try
        {
            var exe = await Updater.DownloadAsync(_update);
            var target = Updater.Install(exe);
            App.HandOffAndStart(target);
        }
        catch (Exception ex)
        {
            UpdateText.Text = "Hindi natuloy ang update";
            var go = MessageBox.Show(this,
                $"Hindi ma-update nang automatic ({ex.Message}).\nBuksan ang download page para i-update nang manual?",
                "Game Booster", MessageBoxButton.YesNo);
            if (go == MessageBoxResult.Yes) OpenUrl(_update.PageUrl);
        }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    // ---------- feedback ----------

    private void BuildStars()
    {
        _stars = App.Settings.LastRating;
        Stars.Children.Clear();
        for (int i = 1; i <= 5; i++)
        {
            var n = i;
            var b = new Button { Style = (Style)FindResource("SideBtn"), Margin = new Thickness(0, 0, 2, 0), ToolTip = $"{n}/5" };
            b.Content = new TextBlock { Text = "★", FontSize = 26 };
            b.Click += (_, _) => { _stars = n; App.Settings.LastRating = n; App.SaveSettings(); PaintStars(); };
            Stars.Children.Add(b);
        }
        PaintStars();
    }

    private void PaintStars()
    {
        for (int i = 0; i < Stars.Children.Count; i++)
            if (Stars.Children[i] is Button { Content: TextBlock t })
                t.Foreground = i < _stars ? (Brush)FindResource("Warn") : (Brush)FindResource("Line");
    }

    private FeedbackKind FbKind => FbBug.IsChecked == true ? FeedbackKind.Bug
        : FbIdea.IsChecked == true ? FeedbackKind.Suggestion : FeedbackKind.Rating;

    private void FbSend_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl(Feedback.IssueUrl(FbKind, _stars, FbText.Text));
        FbStatus.Text = "Binuksan sa browser. Pindutin ang Submit new issue doon (kailangan naka-login sa GitHub).";
    }

    private void FbCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Feedback.Body(FbKind, _stars, FbText.Text));
            FbStatus.Text = "Nakopya. Pwede mong i-paste kahit saan.";
        }
        catch
        {
            FbStatus.Text = "Hindi makopya ngayon, subukan ulit.";
        }
    }

    // ---------- Turbo Panel ----------

    private void RegisterTurboHotkey()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        _hotkeyOk = RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_G);
        System.Windows.Interop.HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && w.ToInt32() == HotkeyId)
            {
                ToggleTurbo();
                handled = true;
            }
            return IntPtr.Zero;
        });
    }

    private void ToggleTurbo()
    {
        _turbo ??= new TurboPanel(this);
        _turbo.Toggle();
    }

    private void TurboPanel_Click(object sender, RoutedEventArgs e)
    {
        _turbo ??= new TurboPanel(this);
        _turbo.ShowPanel();
    }

    // ---------- other apps (store) ----------

    private bool _storeLoaded;

    private async void StoreRefresh_Click(object sender, RoutedEventArgs e) => await LoadStoreAsync();

    private async Task LoadStoreAsync()
    {
        StoreStatus.Text = "Kinukuha ang listahan...";
        try
        {
            var apps = await AppStore.LoadAsync();
            UpdateInfo? latest = null;
            try { latest = await Updater.CheckAsync(); } catch { }
            foreach (var a in apps)
            {
                if (a.Status == "soon")
                {
                    a.ButtonText = "Malapit na";
                    a.CanClick = false;
                }
                else if (a.Status == "none")
                {
                    a.ButtonText = "Wala pang download";
                    a.CanClick = false;
                }
                else if (a.IsSelf)
                {
                    _update ??= latest;
                    a.ButtonText = latest is null ? "Naka-install ✓" : $"I-update ({latest.Tag})";
                    a.CanClick = latest is not null;
                    a.Note = $"Naka-install: v{Updater.Current}";
                }
            }
            StoreList.ItemsSource = apps;
            StoreStatus.Text = $"Mada-download sa {AppStore.DownloadDir}";
            _storeLoaded = true;
        }
        catch (Exception ex)
        {
            StoreStatus.Text = "Hindi makuha ang listahan (may internet ba?): " + ex.Message;
        }
    }

    private async void StoreBtn_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not StoreApp app) return;

        if (app.IsSelf)
        {
            UpdateNow_Click(sender, e);
            return;
        }
        if (app.LocalPath is { } done && (File.Exists(done) || Directory.Exists(done)))
        {
            if (File.Exists(done))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{done}\"") { UseShellExecute = true })?.Dispose();
            else
                OpenUrl(done);
            return;
        }

        app.CanClick = false;
        app.ButtonText = "Hinahanap...";
        try
        {
            var target = await AppStore.ResolveAsync(app);
            if (target is null)
            {
                app.ButtonText = "Wala pang download";
                app.Note = "Wala pang release ang app na ito. Subukan ulit sa susunod.";
                return;
            }
            var progress = new Progress<double>(p => app.ButtonText = $"{p * 100:0}%");
            app.LocalPath = await AppStore.DownloadAsync(target.Value.url, target.Value.fileName, progress);
            app.ButtonText = "Buksan";
            var isApk = app.LocalPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);
            app.Note = $"{target.Value.tag} na-download sa: {app.LocalPath}"
                       + (isApk ? "\nPara sa phone ito: ilipat ang .apk sa phone (USB, Bluetooth o Messenger) at i-install doon." : "");
        }
        catch (Exception ex)
        {
            app.ButtonText = "Subukan ulit";
            app.Note = "Hindi na-download: " + ex.Message;
        }
        finally
        {
            app.CanClick = true;
        }
    }

    // ---------- tray ----------

    private void SetupTray()
    {
        _tray = new TrayIcon();
        _tray.OpenRequested += ShowFromTray;
        _tray.TurboRequested += () => { _turbo ??= new TurboPanel(this); _turbo.ShowPanel(); };
        _tray.BoostRequested += async p =>
        {
            var r = await RunBoostAsync(p, null);
            if (r is not null && !IsVisible)
                _tray?.ShowTip($"Boost: {p}", $"+{r.FreedBytes / 1048576:N0} MB na-free, {r.Frozen} na-freeze");
        };
        _tray.RestoreRequested += async () =>
        {
            await RestoreAllAsync("Na-restore");
            if (!IsVisible) _tray?.ShowTip("Game Booster", "Na-restore ang lahat ng apps.");
        };
        _tray.ExitRequested += () =>
        {
            _exiting = true;
            ShowFromTray();
            Close();
        };
    }

    private void HideToTray()
    {
        Hide();
        if (!App.Settings.TrayHintShown)
        {
            _tray?.ShowTip("Nasa tray ang Game Booster", "Tuloy pa rin ito. I-click ang icon para buksan, o Ctrl+Shift+G para sa Turbo Panel.");
            App.Settings.TrayHintShown = true;
            App.SaveSettings();
        }
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void Tray_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.MinimizeToTray = TrayMinToggle.IsChecked == true;
        App.Settings.CloseToTray = TrayCloseToggle.IsChecked == true;
        App.SaveSettings();
    }
}
