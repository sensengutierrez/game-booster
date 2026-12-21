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
using Forms = System.Windows.Forms;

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
    private EdgePanel? _edge;
    private IdleScreen? _idle;
    private RecordPanel? _recPanel;
    private bool _exiting;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int HotkeyId = 0xB005, WM_HOTKEY = 0x0312, RecHotkeyId = 0xB006;
    private const uint VK_R = 0x52;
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
            L.P($"{ProtectedProcesses.All.Count} system, security, driver, anti-cheat at game launcher processes ang hindi kailanman gagalawin. Kasama rin ang lahat ng Windows services at mga app sa loob ng Windows folder.",
            $"{ProtectedProcesses.All.Count} system, security, driver, anti-cheat and game launcher processes are never touched, plus all Windows services and apps inside the Windows folder.");
        DataInfo.Text = L.P($"Settings at restore file: {App.DataDir}", $"Settings and restore file: {App.DataDir}");
        RefreshWhitelist();
        RefreshGames();

        (App.Settings.DarkMode ? ThemeDark : ThemeLight).IsChecked = true;
        ElectricToggle.IsChecked = App.Settings.ElectricEffect;
        AutoUpdToggle.IsChecked = App.Settings.AutoCheckUpdates;
        _wall = new WallpaperController(WallA, WallB, WallDim, Electric);
        PanelSlider.Value = App.Settings.PanelOpacity;
        PanelSliderText.Text = $"{App.Settings.PanelOpacity}%";
        if (App.StartHidden)
        {
            // Started with Windows: load the pictures only when the window is first opened.
            DependencyPropertyChangedEventHandler? first = null;
            first = (_, _) => { if (!IsVisible) return; IsVisibleChanged -= first; ApplyWallpaper(); };
            IsVisibleChanged += first;
        }
        else ApplyWallpaper();
        SetSideExpanded(App.Settings.SideExpanded);
        BuildStars();
        UpdInfo.Text = L.P($"Version {Updater.Current}. Kinukuha ang update mula sa {Updater.RepoUrl}/releases", $"Version {Updater.Current}. Updates come from {Updater.RepoUrl}/releases");
        TrayMinToggle.IsChecked = App.Settings.MinimizeToTray;
        TrayCloseToggle.IsChecked = App.Settings.CloseToTray;
        SoundToggle.IsChecked = App.Settings.Sounds;
        LaunchAnimToggle.IsChecked = App.Settings.LaunchAnimation;
        StartupToggle.IsChecked = App.Settings.StartWithWindows;
        (L.En ? LangEn : LangFil).IsChecked = true;
        EdgeToggle.IsChecked = App.Settings.EdgePanel;
        AutoBoostToggle.IsChecked = App.Settings.AutoBoost;
        IdleToggle.IsChecked = App.Settings.IdleScreen;
        IdleClockToggle.IsChecked = App.Settings.IdleClock;
        IdleRemoteToggle.IsChecked = App.Settings.IdleCountRemote;
        foreach (var st in IdleScreen.ClockStyles)
            IdleStyleBox.Items.Add(new ComboBoxItem { Content = ClockStyleName(st), Tag = st });
        IdleStyleBox.SelectedItem = IdleStyleBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == App.Settings.IdleClockStyle) ?? IdleStyleBox.Items[0];
        SecurityToggle.IsChecked = App.Settings.SecurityGameMode;
        ExcludeToggle.IsChecked = App.Settings.ExcludeGameFolder;
        foreach (var m in new[] { 1, 2, 3, 5, 10, 15, 30 })
            IdleMinutesBox.Items.Add(new ComboBoxItem { Content = L.P($"{m} minuto", $"{m} min"), Tag = m });
        IdleMinutesBox.SelectedItem = IdleMinutesBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == App.Settings.IdleMinutes) ?? IdleMinutesBox.Items[2];
        IdleBrightSlider.Value = App.Settings.IdleBrightness;
        IdleBrightText.Text = $"{App.Settings.IdleBrightness}%";
        BuildRepairButtons();
        AutoNotifyToggle.IsChecked = App.Settings.AutoBoostNotify;
        (App.Settings.AutoBoostLevel switch { "Medium" => AutoMedium, "High" => AutoHigh, _ => AutoRefresh }).IsChecked = true;
        (App.Settings.EdgeDock switch { "Left" => DockLeft, "Bottom" => DockBottom, _ => DockRight }).IsChecked = true;
        if (L.En) UiText.Translate(this);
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
            _edge?.Close();
            _idle?.Wake();
            if (_hotkeyOk) UnregisterHotKey(new System.Windows.Interop.WindowInteropHelper(this).Handle, HotkeyId);
            UnregisterHotKey(new System.Windows.Interop.WindowInteropHelper(this).Handle, RecHotkeyId);
        };
        if (App.Settings.AutoCheckUpdates)
            Loaded += async (_, _) => { await Task.Delay(4000); await CheckUpdateAsync(silent: true); };

        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _ready = true;
        ShowEdgePanel(App.Settings.EdgePanel);
        _idle = new IdleScreen();
        _recPanel = new RecordPanel { Notify = (a, b) => { if (!IsVisible) _tray?.ShowTip(a, b); } };
        RecordTab.Content = _recPanel;
        OnTick();
        StartIdleSpin();
        Closing += OnClosingWindow;
        Root.SizeChanged += (_, _) => FitToWindow();
    }

    // Layout is designed for about 1000 x 640. In a smaller window (restored, or a laptop at 125% scaling)
    // shrink everything evenly instead of squeezing the text.
    private const double DesignW = 1000, DesignH = 640;

    private void FitToWindow()
    {
        var w = Root.ActualWidth;
        var h = Root.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var scale = Math.Clamp(Math.Min(w / DesignW, h / DesignH), 0.66, 1.0);
        if (Math.Abs(UiScale.ScaleX - scale) < 0.005) return;
        UiScale.ScaleX = UiScale.ScaleY = scale;
    }

    // ---------- live stats ----------

    private void OnTick()
    {
        var mem = SystemMonitor.GetMemory();
        _lastCpu = App.Monitor.GetCpuPercent();
        var score = HealthAnalyzer.Score(mem.UsedPercent, _lastCpu);

        HdrRam.Text = $"RAM {mem.UsedPercent:0}%  ·  {mem.AvailableBytes / 1073741824.0:0.0} GB " + L.P("libre", "free");
        HdrCpu.Text = $"CPU {_lastCpu:0}%";
        CheckAutoBoost(mem);
        HdrHealth.Text = $"Health {score}";
        HdrHealth.Foreground = (Brush)FindResource(score >= 80 ? "Good" : score >= 55 ? "Warn" : "Bad");

        if (!_busy)
        {
            GaugeBig.Text = $"{mem.UsedPercent:0}%";
            DrawArc(mem.UsedPercent);
        }

        if (Tabs.SelectedItem == AnalyzerTab && ++_tick % 2 == 0) RefreshAnalyzer();
        if (_session is not null) TickSession();
        if (Tabs.SelectedItem == SettingsTab && IsVisible) UpdateIdleNow();

        // Use less CPU ourselves when nobody is looking or a game is running.
        var quiet = _session is not null || !IsVisible || WindowState == WindowState.Minimized;
        var want = TimeSpan.FromSeconds(quiet ? 5 : 2);
        if (_timer.Interval != want) _timer.Interval = want;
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
        GaugeSmall.Text = L.P("Nagbo-boost...", "Boosting...");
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
        GaugeSmall.Text = L.P("RAM ginagamit", "RAM in use");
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

    private async Task<BoostResult?> RunBoostAsync(BoostProfile profile, string? gameProcessName, string? gameFolder = null)
    {
        if (_busy) return null;
        _busy = true;
        BoostBtn.IsEnabled = RestoreBtn.IsEnabled = false;
        StartBoostAnimation();
        try
        {
            var minShow = Task.Delay(App.Settings.Animations ? 1800 : 0);
            var work = Task.Run(() => App.Engine.Boost(profile, App.Settings, gameProcessName, gameFolder));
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
            BoostLog.Text = L.P("Nagka-error habang nagbo-boost: ", "Error while boosting: ") + ex.Message;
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
            L.P($"RAM na-free: {r.FreedBytes / 1048576:N0} MB", $"RAM freed: {r.FreedBytes / 1048576:N0} MB"),
            L.P($"Na-trim ang RAM ng {r.Trimmed} background apps", $"Trimmed the RAM of {r.Trimmed} background apps"),
        };
        if (r.Profile == BoostProfile.High) lines.Add(L.P($"Na-freeze: {r.Frozen} apps", $"Frozen: {r.Frozen} apps"));
        if (r.StandbyPurged) lines.Add(L.P("Nalinis ang standby RAM", "Standby RAM cleared"));
        if (r.PowerSwitched) lines.Add("Power plan: High Performance");
        if (r.ServicesPaused > 0) lines.Add(L.P($"Na-pause: {r.ServicesPaused} background services", $"Paused: {r.ServicesPaused} background services"));
        lines.AddRange(r.Notes);
        return string.Join("\n", lines);
    }

    private async void RestoreBtn_Click(object sender, RoutedEventArgs e) => await RestoreAllAsync(L.P("Na-restore", "Restored"));

    private async Task RestoreAllAsync(string prefix)
    {
        RestoreBtn.IsEnabled = false;
        var n = await Task.Run(App.Engine.Restore);
        RestoreBtn.IsEnabled = true;
        GaugeFreed.Text = "";
        BoostLog.Text = L.P($"{prefix}: {n} app ang na-unfreeze. Ibinalik ang power plan at services.", $"{prefix}: unfroze {n} apps. Power plan and services are back.");
        if (Tabs.SelectedItem == AnalyzerTab) RefreshAnalyzer();
    }

    // ---------- games ----------

    private void RefreshGames()
    {
        GamesList.ItemsSource = null;
        GamesList.ItemsSource = App.Settings.Games;
        GamesEmpty.Visibility = App.Settings.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshSide();
    }

    /// <summary>Shows the list of installed apps and games. Returns the pick, "browse" or nothing.</summary>
    private (InstalledApp? app, bool browse) PickInstalled(string title, AppPicker.Mode mode)
    {
        var w = new AppPicker(this, title, mode);
        if (w.ShowDialog() != true) return (null, false);
        return (w.Picked, w.Browse);
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var (app, browse) = PickInstalled(L.P("Magdagdag ng laro", "Add a game"), AppPicker.Mode.App);
        if (app?.Exe is { } exe)
        {
            if (App.Settings.Games.Any(g => string.Equals(g.ExePath, exe, StringComparison.OrdinalIgnoreCase))) return;
            App.Settings.Games.Add(new GameEntry { Name = app.Name, ExePath = exe, Profile = _profile });
            App.SaveSettings();
            RefreshGames();
            EdgeAppsChanged();
            return;
        }
        if (!browse) return;
        var dlg = new OpenFileDialog { Filter = L.P("Laro (*.exe)|*.exe", "Game (*.exe)|*.exe"), Title = L.P("Piliin ang .exe ng laro", "Pick the game's .exe") };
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
        EdgeAppsChanged();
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
            MessageBox.Show(this, L.P($"Naglalaro ka pa ng {_session.GameName}. Tapusin muna iyon.", $"You are still playing {_session.GameName}. Finish that first."), "Game Booster");
            return;
        }
        if (!File.Exists(g.ExePath))
        {
            MessageBox.Show( L.P("Hindi makita ang file:\n", "File not found:\n") + g.ExePath, "Game Booster");
            return;
        }

        Tabs.SelectedIndex = 0;
        var r = await RunBoostAsync(g.Profile, g.ProcessName, AppCatalog.Root(System.IO.Path.GetDirectoryName(g.ExePath)));
        if (r is null) return;

        var session = new GameSession(g, BoostPlan.For(g.Profile).GamePriority);
        if (!session.Launch())
        {
            await RestoreAllAsync(L.P("Hindi nabuksan ang laro, na-restore", "The game did not open, restored"));
            return;
        }
        _session = session;
        SetOwnPriority(true);
        PauseOrResumeEffects();
        SessionBar.Visibility = Visibility.Visible;
        SessionText.Text = L.P($"Binubuksan ang {g.Name} ({g.Profile})...", $"Opening {g.Name} ({g.Profile})...");
    }

    private static void SetOwnPriority(bool low)
    {
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = low ? System.Diagnostics.ProcessPriorityClass.BelowNormal : System.Diagnostics.ProcessPriorityClass.Normal; }
        catch { }
    }

    private void TickSession()
    {
        var s = _session!;
        switch (s.Tick())
        {
            case SessionState.WaitingForGame:
                SessionText.Text = L.P($"Hinihintay bumukas ang {s.GameName}...", $"Waiting for {s.GameName} to open...");
                break;
            case SessionState.Running:
                SessionText.Text = L.P($"Naglalaro: {s.GameName}  ·  {s.PlayTime:hh\\:mm\\:ss}  ·  naka-boost", $"Playing: {s.GameName}  ·  {s.PlayTime:hh\\:mm\\:ss}  ·  boosted");
                break;
            case SessionState.Ended:
                _session = null;
                SetOwnPriority(false);
                PauseOrResumeEffects();
                SessionBar.Visibility = Visibility.Collapsed;
                _ = RestoreAllAsync(L.P($"Tapos na ang {s.GameName} ({s.PlayTime:hh\\:mm\\:ss}), na-restore", $"{s.GameName} finished ({s.PlayTime:hh\\:mm\\:ss}), restored"));
                break;
            case SessionState.GameNotFound:
                _session = null;
                SetOwnPriority(false);
                PauseOrResumeEffects();
                SessionBar.Visibility = Visibility.Visible;
                SessionText.Text = L.P("Hindi ko makita ang process ng laro (baka launcher ang napili). Naka-boost pa rin; pindutin ang Restore pagkatapos.", "Can't find the game's process (maybe a launcher was picked). Still boosted; press Restore when done.");
                break;
        }
    }

    private async void EndSession_Click(object sender, RoutedEventArgs e)
    {
        _session = null;
        SetOwnPriority(false);
        PauseOrResumeEffects();
        SessionBar.Visibility = Visibility.Collapsed;
        await RestoreAllAsync(L.P("Na-restore", "Restored"));
    }

    // ---------- analyzer ----------

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || e.Source != Tabs) return;
        if (L.En) Dispatcher.BeginInvoke(() => UiText.Translate(this), System.Windows.Threading.DispatcherPriority.Loaded);
        if (Tabs.SelectedItem == AnalyzerTab) RefreshAnalyzer();
        if (Tabs.SelectedItem == SettingsTab && !_storeLoaded) _ = LoadStoreAsync();
        if (Tabs.SelectedItem == MoveTab) RefreshMoveTab();
        if (Tabs.SelectedItem == CleanTab && DiskDrive.Items.Count == 0) FillDiskDrives();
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
                    Status = frozen.Contains(p.Pid) ? L.P("Naka-freeze", "Frozen") : L.P("Tumatakbo", "Running"),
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
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = L.P("Pumili muna ng app sa listahan.", "Pick an app from the list first."); return; }
        var cls = App.Engine.MakeClassifier(App.Settings);
        AnStatus.Text = App.Engine.FreezeOne(row.Info, cls)
            ? L.P($"Na-freeze ang {row.Name}.", $"Froze {row.Name}.")
            : L.P($"Hindi pwedeng i-freeze ang {row.Name} ({row.Label}).", $"{row.Name} can't be frozen ({row.Label}).");
        RefreshAnalyzer();
    }

    private void ResumeSel_Click(object sender, RoutedEventArgs e)
    {
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = L.P("Pumili muna ng app sa listahan.", "Pick an app from the list first."); return; }
        App.Engine.ResumeOne(row.Info.Pid);
        AnStatus.Text = L.P($"Tumatakbo na ulit ang {row.Name}.", $"{row.Name} is running again.");
        RefreshAnalyzer();
    }

    private void WhitelistSel_Click(object sender, RoutedEventArgs e)
    {
        if (ProcGrid.SelectedItem is not ProcRow row) { AnStatus.Text = L.P("Pumili muna ng app sa listahan.", "Pick an app from the list first."); return; }
        AddToWhitelist(row.Name);
        AnStatus.Text = L.P($"Naka-whitelist na ang {row.Name}.", $"{row.Name} is now whitelisted.");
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
            MessageBox.Show(this, L.P("Mag-Restore muna bago i-restart bilang Admin.", "Restore first before restarting as Admin."), "Game Booster");
            return;
        }
        App.RestartElevated();
    }

    private async void OnClosingWindow(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_exiting && !App.ShuttingDown && App.Settings.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        if (_recPanel?.IsRecording == true)
        {
            // Finish and save the video first, then close.
            e.Cancel = true;
            await _recPanel.StopIfRunningAsync();
            Dispatcher.BeginInvoke(Close);
            return;
        }
        if (_session is null && !App.Engine.HasSomethingToRestore) return;
        var answer = MessageBox.Show(this,
            L.P("Naka-boost pa. Kapag isinara ang Game Booster, ire-restore ang lahat ng apps. Isara na?", "Still boosted. Closing Game Booster will restore all apps. Close now?"),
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
        WallInfo.Text = _wall.HasPictures ? $"{App.Settings.Wallpapers.Count} picture(s)" : L.P("Walang wallpaper", "No wallpaper");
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
        var next = new MenuItem { Header = L.P("Susunod na wallpaper", "Next wallpaper"), IsEnabled = _wall.HasPictures };
        next.Click += (_, _) => _wall.Next();
        var pick = new MenuItem { Header = L.P("Pumili ng sariling picture...", "Pick your own picture...") };
        pick.Click += (_, _) => PickWallpaper_Click(this, new RoutedEventArgs());
        var settings = new MenuItem { Header = L.P("Wallpaper settings (gawa natin, linaw, effects)", "Wallpaper settings (ours, opacity, effects)") };
        settings.Click += (_, _) => Tabs.SelectedItem = SettingsTab;
        var off = new MenuItem { Header = L.P("Alisin ang wallpaper", "Remove wallpaper"), IsEnabled = _wall.HasPictures };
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
            Title = L.P("Pumili ng pictures para sa wallpaper", "Pick pictures for the wallpaper"),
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
                async () => await PlayFromEdge(g, playFx: true), null));
        foreach (var a in App.Settings.QuickApps)
            SideItems.Children.Add(SideButton(a.Name, a.Path, L.P($"Buksan: {a.Name}", $"Open: {a.Name}"), isGame: false,
                () => LaunchQuick(a, EdgeColors.For(a, App.Settings.QuickApps.IndexOf(a))),
                () => { App.Settings.QuickApps.Remove(a); App.SaveSettings(); EdgeAppsChanged(); }));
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
            var remove = new MenuItem { Header = L.P("Tanggalin sa side panel", "Remove from side panel") };
            remove.Click += (_, _) => onRemove();
            menu.Items.Add(remove);
            btn.ContextMenu = menu;
        }
        return btn;
    }

    private void AddQuickApp_Click(object sender, RoutedEventArgs e) => AddQuickAppFromEdge();

    public void AddQuickAppFromEdge()
    {
        var (app, browse) = PickInstalled(L.P("Magdagdag ng app", "Add an app"), AppPicker.Mode.App);
        if (app?.Exe is { } exe)
        {
            if (App.Settings.QuickApps.Any(a => string.Equals(a.Path, exe, StringComparison.OrdinalIgnoreCase))) return;
            App.Settings.QuickApps.Add(new QuickApp { Name = app.Name, Path = exe });
            App.SaveSettings();
            EdgeAppsChanged();
            return;
        }
        if (!browse) return;
        var dlg = new OpenFileDialog { Filter = "Apps (*.exe;*.lnk)|*.exe;*.lnk", Title = L.P("Pumili ng app para sa side panel", "Pick an app for the side panel"), DereferenceLinks = true };
        var ok = IsVisible ? dlg.ShowDialog(this) : dlg.ShowDialog();
        if (ok != true) return;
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
        EdgeAppsChanged();
    }

    /// <summary>Side panel, edge panel and Turbo Panel share one app list; redraw them together.</summary>
    public void EdgeAppsChanged()
    {
        RefreshSide();
        _edge?.Relayout();
    }

    /// <summary>Open a quick app with the pop animation and sound, boosting first if it is marked ⚡.</summary>
    public async Task LaunchQuick(QuickApp a, Color color)
    {
        LaunchFx.Play(a.Name, IconHelper.Get(a.Path), color);
        if (a.Boost && _session is null)
            await RunBoostAsync(App.Settings.DefaultProfile, null);
        LaunchQuickApp(a);
    }

    public async Task PlayFromEdge(GameEntry g, bool playFx = false)
    {
        if (playFx && _session is null)
            LaunchFx.Play(g.Name, IconHelper.Get(g.ExePath), (Color)ColorConverter.ConvertFromString("#FF9F1C"));
        await PlayAsync(g);
    }

    private void ShowEdgePanel(bool on)
    {
        if (on)
        {
            _edge ??= new EdgePanel(this);
            _edge.Relayout();
            _edge.Show();
        }
        else
        {
            _edge?.Collapse();
            _edge?.Hide();
        }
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
            MessageBox.Show(this, L.P($"Hindi mabuksan ang {a.Name}: {ex.Message}", $"Can't open {a.Name}: {ex.Message}"), "Game Booster");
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
                UpdInfo.Text = L.P($"Version {Updater.Current}. Latest ka na.", $"Version {Updater.Current}. You are up to date.");
                return;
            }
            UpdInfo.Text = L.P($"May bagong version: {_update.Tag}. Pindutin ang I-update sa taas.", $"New version available: {_update.Tag}. Press Update at the top.");
            UpdateText.Text = L.P($"Bagong update {_update.Tag}", $"New update {_update.Tag}");
            UpdateBanner.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            if (!silent) UpdInfo.Text = L.P("Hindi maka-check ng update: ", "Can't check for updates: ") + ex.Message;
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
            MessageBox.Show(this, L.P("Tapusin muna ang laro bago mag-update.", "Finish the game before updating."), "Game Booster");
            return;
        }
        UpdateText.Text = L.P("Dina-download...", "Downloading...");
        try
        {
            if (_update.SetupUrl is not null && Updater.InstalledBySetup)
            {
                // Installed in Program Files: the new Setup replaces it (one admin prompt), then reopens the app.
                var setup = await Updater.DownloadSetupAsync(_update);
                UpdateText.Text = L.P("Ini-install...", "Installing...");
                if (!App.HandOffAndStart(setup, elevated: true, args: "/SILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOCANCEL"))
                    UpdateText.Text = L.P("Kinansela ang update", "Update cancelled");
                return;
            }
            var exe = await Updater.DownloadAsync(_update);
            var target = Updater.Install(exe);
            App.HandOffAndStart(target);
        }
        catch (Exception ex)
        {
            UpdateText.Text = L.P("Hindi natuloy ang update", "Update failed");
            var go = MessageBox.Show(this,
                L.P($"Hindi ma-update nang automatic ({ex.Message}).\nBuksan ang download page para i-update nang manual?", $"Can't update automatically ({ex.Message}).\nOpen the download page to update manually?"),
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
        FbStatus.Text = L.P("Binuksan sa browser. Pindutin ang Submit new issue doon (kailangan naka-login sa GitHub).", "Opened in your browser. Press Submit new issue there (you need to be signed in to GitHub).");
    }

    private void FbCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Feedback.Body(FbKind, _stars, FbText.Text));
            FbStatus.Text = L.P("Nakopya. Pwede mong i-paste kahit saan.", "Copied. You can paste it anywhere.");
        }
        catch
        {
            FbStatus.Text = L.P("Hindi makopya ngayon, subukan ulit.", "Can't copy right now, try again.");
        }
    }

    // ---------- Turbo Panel ----------

    private void RegisterTurboHotkey()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        _hotkeyOk = RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_G);
        RegisterHotKey(hwnd, RecHotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_R);
        System.Windows.Interop.HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && w.ToInt32() == HotkeyId)
            {
                ToggleTurbo();
                handled = true;
            }
            else if (msg == WM_HOTKEY && w.ToInt32() == RecHotkeyId)
            {
                _ = _recPanel?.ToggleAsync();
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
        StoreStatus.Text = L.P("Kinukuha ang listahan...", "Loading the list...");
        try
        {
            var apps = await AppStore.LoadAsync();
            UpdateInfo? latest = null;
            try { latest = await Updater.CheckAsync(); } catch { }
            foreach (var a in apps)
            {
                if (a.Status == "soon")
                {
                    a.ButtonText = L.P("Malapit na", "Coming soon");
                    a.CanClick = false;
                }
                else if (a.Status == "none")
                {
                    a.ButtonText = L.P("Wala pang download", "No download yet");
                    a.CanClick = false;
                }
                else if (a.IsSelf)
                {
                    _update ??= latest;
                    a.ButtonText = latest is null ? L.P("Naka-install ✓", "Installed ✓") : L.P($"I-update ({latest.Tag})", $"Update ({latest.Tag})");
                    a.CanClick = latest is not null;
                    a.Note = L.P($"Naka-install: v{Updater.Current}", $"Installed: v{Updater.Current}");
                }
            }
            StoreList.ItemsSource = apps;
            StoreStatus.Text = L.P($"Mada-download sa {AppStore.DownloadDir}", $"Downloads go to {AppStore.DownloadDir}");
            _storeLoaded = true;
        }
        catch (Exception ex)
        {
            StoreStatus.Text = L.P("Hindi makuha ang listahan (may internet ba?): ", "Can't load the list (are you online?): ") + ex.Message;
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
        app.ButtonText = L.P("Hinahanap...", "Looking...");
        try
        {
            var target = await AppStore.ResolveAsync(app);
            if (target is null)
            {
                app.ButtonText = L.P("Wala pang download", "No download yet");
                app.Note = L.P("Wala pang release ang app na ito. Subukan ulit sa susunod.", "This app has no release yet. Try again later.");
                return;
            }
            var progress = new Progress<double>(p => app.ButtonText = $"{p * 100:0}%");
            app.LocalPath = await AppStore.DownloadAsync(target.Value.url, target.Value.fileName, progress);
            app.ButtonText = L.P("Buksan", "Open");
            var isApk = app.LocalPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);
            app.Note = L.P($"{target.Value.tag} na-download sa: {app.LocalPath}", $"{target.Value.tag} downloaded to: {app.LocalPath}")
                       + (isApk ? L.P("\nPara sa phone ito: ilipat ang .apk sa phone (USB, Bluetooth o Messenger) at i-install doon.", "\nThis is for your phone: move the .apk to the phone (USB, Bluetooth or Messenger) and install it there.") : "");
        }
        catch (Exception ex)
        {
            app.ButtonText = L.P("Subukan ulit", "Try again");
            app.Note = L.P("Hindi na-download: ", "Download failed: ") + ex.Message;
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
        _tray.BuildMenu += BuildTrayMenu;
        PinTrayIconLater();
    }

    /// <summary>Windows 11 hides new tray icons under "^". Make ours always visible, once per exe location.</summary>
    private async void PinTrayIconLater()
    {
        var exe = Environment.ProcessPath;
        if (exe is null || string.Equals(App.Settings.TrayPinnedPath, exe, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var wait in new[] { 5, 30, 120 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            if (await Task.Run(TrayPin.PromoteSelf))
            {
                App.Settings.TrayPinnedPath = exe;
                App.SaveSettings();
                return;
            }
        }
    }

    /// <summary>Built fresh each time it opens, so it is always in the current language and state.</summary>
    private void BuildTrayMenu(Forms.ContextMenuStrip menu)
    {
        Forms.ToolStripMenuItem Item(string text, Action click, bool? check = null)
        {
            var it = new Forms.ToolStripMenuItem(text);
            if (check is not null) it.Checked = check.Value;
            it.Click += (_, _) => Dispatcher.BeginInvoke(click);
            return it;
        }

        menu.Items.Add(Item(L.P("Buksan ang Game Booster", "Open Game Booster"), ShowFromTray));
        menu.Items.Add(Item("Turbo Panel (Ctrl+Shift+G)", () => { _turbo ??= new TurboPanel(this); _turbo.ShowPanel(); }));
        menu.Items.Add(Item((_recPanel?.IsRecording == true ? L.P("■ Ihinto ang recording", "■ Stop recording") : L.P("● Mag-record ng screen", "● Record screen")) + " (Ctrl+Shift+R)", () => _ = _recPanel?.ToggleAsync()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("Boost: Medium", () => TrayBoost(BoostProfile.Medium)));
        menu.Items.Add(Item("Boost: High", () => TrayBoost(BoostProfile.High)));
        menu.Items.Add(Item(L.P("Restore lahat", "Restore all"), async () =>
        {
            await RestoreAllAsync(L.P("Na-restore", "Restored"));
            if (!IsVisible) _tray?.ShowTip("Game Booster", L.P("Na-restore ang lahat ng apps.", "All apps restored."));
        }));
        menu.Items.Add(new Forms.ToolStripSeparator());

        var set = new Forms.ToolStripMenuItem(L.P("Settings", "Settings"));
        var lang = new Forms.ToolStripMenuItem("Wika / Language");
        lang.DropDownItems.Add(Item("Filipino", () => SetLanguage(false), !L.En));
        lang.DropDownItems.Add(Item("English", () => SetLanguage(true), L.En));
        set.DropDownItems.Add(lang);

        var edge = new Forms.ToolStripMenuItem(L.P("Edge panel", "Edge panel"));
        edge.DropDownItems.Add(Item(L.T("Ipakita ang edge panel"), () => EdgeToggle.IsChecked = !App.Settings.EdgePanel, App.Settings.EdgePanel));
        edge.DropDownItems.Add(new Forms.ToolStripSeparator());
        edge.DropDownItems.Add(Item(L.T("Kanan"), () => DockRight.IsChecked = true, App.Settings.EdgeDock == "Right"));
        edge.DropDownItems.Add(Item(L.T("Kaliwa"), () => DockLeft.IsChecked = true, App.Settings.EdgeDock == "Left"));
        edge.DropDownItems.Add(Item(L.T("Ibaba (pahiga)"), () => DockBottom.IsChecked = true, App.Settings.EdgeDock == "Bottom"));
        set.DropDownItems.Add(edge);

        set.DropDownItems.Add(Item("Idle screen", () => IdleToggle.IsChecked = !App.Settings.IdleScreen, App.Settings.IdleScreen));
        set.DropDownItems.Add(Item(L.P("Orasan sa idle screen", "Idle screen clock"), () => IdleClockToggle.IsChecked = !App.Settings.IdleClock, App.Settings.IdleClock));
        set.DropDownItems.Add(Item("Auto Boost", () => AutoBoostToggle.IsChecked = !App.Settings.AutoBoost, App.Settings.AutoBoost));
        set.DropDownItems.Add(Item(L.T("Tunog kapag nagbubukas ng app"), () => SoundToggle.IsChecked = !App.Settings.Sounds, App.Settings.Sounds));
        set.DropDownItems.Add(Item(L.T("Animation kapag nagbubukas ng app"), () => LaunchAnimToggle.IsChecked = !App.Settings.LaunchAnimation, App.Settings.LaunchAnimation));
        set.DropDownItems.Add(Item("Dark mode", () => (App.Settings.DarkMode ? ThemeLight : ThemeDark).IsChecked = true, App.Settings.DarkMode));
        set.DropDownItems.Add(Item(L.T("Kusang bumukas pag-start ng Windows (sa tray)"), () => StartupToggle.IsChecked = !App.Settings.StartWithWindows, App.Settings.StartWithWindows));
        set.DropDownItems.Add(Item(L.T("I-hide sa tray kapag na-minimize"), () => TrayMinToggle.IsChecked = !App.Settings.MinimizeToTray, App.Settings.MinimizeToTray));
        set.DropDownItems.Add(Item(L.P("Ang X ay papunta sa tray", "X sends to the tray"), () => TrayCloseToggle.IsChecked = !App.Settings.CloseToTray, App.Settings.CloseToTray));
        set.DropDownItems.Add(new Forms.ToolStripSeparator());
        set.DropDownItems.Add(Item(L.P("Lahat ng settings...", "All settings..."), () => { ShowFromTray(); Tabs.SelectedItem = SettingsTab; }));
        menu.Items.Add(set);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("Exit", () =>
        {
            _exiting = true;
            ShowFromTray();
            Close();
        }));
    }

    private async void TrayBoost(BoostProfile p)
    {
        var r = await RunBoostAsync(p, null);
        if (r is not null && !IsVisible)
            _tray?.ShowTip($"Boost: {p}", L.P($"+{r.FreedBytes / 1048576:N0} MB na-free, {r.Frozen} na-freeze", $"+{r.FreedBytes / 1048576:N0} MB freed, {r.Frozen} frozen"));
    }

    // ---------- language, sounds, edge panel ----------

    private void Fx_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.Sounds = SoundToggle.IsChecked == true;
        App.Settings.LaunchAnimation = LaunchAnimToggle.IsChecked == true;
        var start = StartupToggle.IsChecked == true;
        if (start != App.Settings.StartWithWindows)
        {
            App.Settings.StartWithWindows = start;
            Services.Startup.Set(start);
        }
        App.SaveSettings();
        if (sender == SoundToggle && App.Settings.Sounds) Sounds.Launch();
    }

    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        SetLanguage(LangEn.IsChecked == true);
    }

    private void SetLanguage(bool en)
    {
        if (L.En == en) return;
        L.En = en;
        App.Settings.Language = en ? "en" : "fil";
        App.SaveSettings();
        (en ? LangEn : LangFil).IsChecked = true;
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        UiText.Translate(this);
        ProtectedInfo.Text =
            L.P($"{ProtectedProcesses.All.Count} system, security, driver, anti-cheat at game launcher processes ang hindi kailanman gagalawin. Kasama rin ang lahat ng Windows services at mga app sa loob ng Windows folder.",
            $"{ProtectedProcesses.All.Count} system, security, driver, anti-cheat and game launcher processes are never touched, plus all Windows services and apps inside the Windows folder.");
        DataInfo.Text = L.P($"Settings at restore file: {App.DataDir}", $"Settings and restore file: {App.DataDir}");
        UpdInfo.Text = L.P($"Version {Updater.Current}. Kinukuha ang update mula sa {Updater.RepoUrl}/releases", $"Version {Updater.Current}. Updates come from {Updater.RepoUrl}/releases");
        ApplyProfileLook();
        RefreshWhitelist();
        RefreshGames();
        ApplyWallpaper();
        BuildStars();
        if (_recPanel is { IsRecording: false }) _recPanel.Build();
        BuildRepairButtons();
        EdgeAppsChanged();
        if (_storeLoaded) { _storeLoaded = false; if (Tabs.SelectedItem == SettingsTab) _ = LoadStoreAsync(); }
        if (_turbo is not null) UiText.Translate(_turbo);
        Dispatcher.BeginInvoke(() => UiText.Translate(this), System.Windows.Threading.DispatcherPriority.Loaded);
        OnTick();
    }

    // ---------- Auto Boost ----------

    private readonly AutoBoostPolicy _autoPolicy = new();
    private bool _autoRunning;

    private void CheckAutoBoost(MemorySnapshot mem)
    {
        if (!App.Settings.AutoBoost || _busy || _autoRunning || !_ready) return;
        var reason = _autoPolicy.Check(mem.UsedPercent, mem.AvailableBytes, _lastCpu, DateTime.Now);
        if (reason is not null) _ = AutoBoostAsync(reason);
    }

    private async Task AutoBoostAsync(string reason)
    {
        _autoRunning = true;
        try
        {
            var game = _session is not null ? App.Settings.Games.FirstOrDefault(g => g.Name == _session.GameName)?.ProcessName : null;
            BoostResult? r;
            if (App.Settings.AutoBoostLevel is "Medium" or "High")
                r = await RunBoostAsync(App.Settings.AutoBoostLevel == "High" ? BoostProfile.High : BoostProfile.Medium, game);
            else
                r = await Task.Run(() => App.Engine.Refresh(App.Settings, game));
            if (r is null) return;
            var msg = L.P($"{reason}. Na-free ang {r.FreedBytes / 1048576:N0} MB.", $"{reason}. Freed {r.FreedBytes / 1048576:N0} MB.");
            BoostLog.Text = $"Auto Boost ({DateTime.Now:t}): {msg}";
            if (App.Settings.AutoBoostNotify) _tray?.ShowTip("Auto Boost", msg);
        }
        catch { }
        finally { _autoRunning = false; }
    }

    private void AutoBoost_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.AutoBoost = AutoBoostToggle.IsChecked == true;
        App.Settings.AutoBoostNotify = AutoNotifyToggle.IsChecked == true;
        App.Settings.AutoBoostLevel = AutoHigh.IsChecked == true ? "High" : AutoMedium.IsChecked == true ? "Medium" : "Refresh";
        App.SaveSettings();
    }

    // ---------- Move C: to another drive ----------

    private string? _moveFolder, _moveRoot;

    private void MoveUseRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_moveRoot is not null) _ = SelectMoveFolder(_moveRoot);
    }
    private CancellationTokenSource? _moveCts;
    private int _measureId;

    private void RefreshMoveTab()
    {
        MoveGameButtons.Children.Clear();
        foreach (var g in App.Settings.Games)
        {
            var dir = System.IO.Path.GetDirectoryName(g.ExePath);
            if (dir is null || !dir.StartsWith("C:", StringComparison.OrdinalIgnoreCase)) continue;
            var root = AppCatalog.Root(dir)!;
            var b = new Button { Style = (Style)FindResource("Btn"), Content = g.Name, ToolTip = root };
            b.Click += (_, _) => _ = SelectMoveFolder(root);
            MoveGameButtons.Children.Add(b);
        }
        RefreshMovedList();
    }

    private void FullDelete_Click(object sender, RoutedEventArgs e)
    {
        var (app, browse) = PickInstalled(L.P("Full delete: piliin ang app o laro", "Full delete: pick the app or game"), AppPicker.Mode.Uninstall);
        if (app is null && browse)
        {
            var dlg = new OpenFolderDialog { Title = L.P("Piliin ang folder na buburahin", "Pick the folder to delete") };
            if (dlg.ShowDialog(this) != true) return;
            var f = dlg.FolderName.TrimEnd('\\');
            app = new InstalledApp(System.IO.Path.GetFileName(f), null, f, "Folder");
        }
        if (app is null) return;
        var w = new FullDeleteWindow(this, app);
        w.ShowDialog();
        if (w.Deleted)
        {
            RefreshGames();
            EdgeAppsChanged();
            RefreshMoveTab();
        }
    }

    private void MovePick_Click(object sender, RoutedEventArgs e)
    {
        var (app, browse) = PickInstalled(L.P("Piliin ang ililipat", "Pick what to move"), AppPicker.Mode.Folder);
        if (app?.Folder is { } folder) _ = SelectMoveFolder(folder);
        else if (browse) PickMoveFolder(null);
    }

    private void PickMoveFolder(string? start)
    {
        var dlg = new OpenFolderDialog { Title = L.P("Piliin ang folder ng laro o app (ang buong folder nito)", "Pick the game's or app's folder (its whole folder)") };
        if (start is not null && Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != true) return;
        _ = SelectMoveFolder(dlg.FolderName);
    }

    private async Task SelectMoveFolder(string folder)
    {
        _moveFolder = folder.TrimEnd('\\');
        MoveSource.Text = _moveFolder;
        // Picked only part of a game (like its Binaries\Win64 folder)? Offer the whole game folder.
        _moveRoot = AppCatalog.Root(_moveFolder);
        var partial = _moveRoot is not null && !string.Equals(_moveRoot, _moveFolder, StringComparison.OrdinalIgnoreCase);
        MoveRootHint.Visibility = partial ? Visibility.Visible : Visibility.Collapsed;
        if (partial)
            MoveRootText.Text = L.P($"Bahagi lang ito ng laro. Ang buong laro ay nasa:\n{_moveRoot}", $"This is only part of the game. The whole game is in:\n{_moveRoot}");
        MoveGo.IsEnabled = false;
        MoveDrive.Items.Clear();
        foreach (var d in AppMover.TargetDrives(_moveFolder))
            MoveDrive.Items.Add(new ComboBoxItem
            {
                Content = $"{d.Name}  {(string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : d.VolumeLabel + "  ")}" + L.P($"({AppMover.Gb(d.AvailableFreeSpace)} libre)", $"({AppMover.Gb(d.AvailableFreeSpace)} free)"),
                Tag = d,
            });
        if (MoveDrive.Items.Count > 0) MoveDrive.SelectedIndex = 0;

        var why = MoveRules.WhyNot(_moveFolder, Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (why is not null) { MoveSize.Text = why; return; }
        if (MoveDrive.Items.Count == 0) { MoveSize.Text = L.P("Walang ibang drive na mapaglilipatan (D:, E: ...).", "No other drive to move to (D:, E: ...)."); return; }

        var id = ++_measureId;
        MoveSize.Text = L.P("Kinukuwenta ang laki...", "Measuring size...");
        var (bytes, files, links) = await Task.Run(() => AppMover.Measure(_moveFolder));
        if (id != _measureId) return;
        MoveSize.Text = $"{AppMover.Gb(bytes)} · {files:N0} files" + (links ? "\n" + AppMover.LinkInsideMessage(_moveFolder) : "");
        MoveGo.IsEnabled = !links;
    }

    private async void MoveGo_Click(object sender, RoutedEventArgs e)
    {
        if (_moveFolder is null || (MoveDrive.SelectedItem as ComboBoxItem)?.Tag is not DriveInfo drive) return;
        if (AppMover.PreCheck(_moveFolder, drive) is { } why) { MoveStatus.Text = why; return; }
        if (AppMover.Leftover(_moveFolder, drive) is { bytes: > 0 } left)
        {
            if (MessageBox.Show(this,
                    L.P($"May naiwang kopya mula sa naunang subok:\n{left.path}\n({AppMover.Gb(left.bytes)})\n\nHindi ito ginagamit ng laro. Burahin ito para makapagsimula ulit?",
                        $"A copy is left over from an earlier try:\n{left.path}\n({AppMover.Gb(left.bytes)})\n\nThe game doesn't use it. Delete it to start fresh?"),
                    "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { await Task.Run(() => AppMover.ClearLeftover(left.path)); }
            catch (Exception ex) { MoveStatus.Text = ex.Message; return; }
        }
        var ok = MessageBox.Show(this,
            L.P($"Ililipat ang\n{_moveFolder}\npapunta sa\n{MoveRules.TargetFor(_moveFolder, drive.RootDirectory.FullName)}\n\nMay link na maiiwan sa dating lugar kaya gagana pa rin ang laro. Huwag patayin ang PC habang naglilipat. Ituloy?",
                $"Move\n{_moveFolder}\nto\n{MoveRules.TargetFor(_moveFolder, drive.RootDirectory.FullName)}\n\nA link stays in the old place so the game keeps working. Don't turn off the PC while moving. Continue?"),
            "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        await RunMove(async (p, ct) =>
        {
            var item = await AppMover.MoveAsync(_moveFolder, drive, p, ct);
            MoveStatus.Text = L.P($"Tapos! Nasa {item.Target} na. {AppMover.Gb(item.Bytes)} ang nabawas sa C:.", $"Done! Now on {item.Target}. Freed {AppMover.Gb(item.Bytes)} on C:.");
            _moveFolder = null;
            MoveSource.Text = L.T("Wala pang napiling folder.");
            MoveSize.Text = "";
            MoveGo.IsEnabled = false;
        });
    }

    private async Task RunMove(Func<IProgress<MoveProgress>, CancellationToken, Task> work)
    {
        _moveCts = new CancellationTokenSource();
        MoveGo.IsEnabled = false;
        MoveCancel.Visibility = Visibility.Visible;
        MoveBar.Visibility = Visibility.Visible;
        MoveBar.Value = 0;
        MovedItems.IsEnabled = false;
        var progress = new Progress<MoveProgress>(p =>
        {
            MoveBar.Value = p.Total > 0 ? 1000.0 * p.Done / p.Total : 0;
            MoveStatus.Text = L.P($"Kinokopya {AppMover.Gb(p.Done)} / {AppMover.Gb(p.Total)}: {p.File}", $"Copying {AppMover.Gb(p.Done)} / {AppMover.Gb(p.Total)}: {p.File}");
        });
        try
        {
            await work(progress, _moveCts.Token);
            Sounds.Launch();
        }
        catch (OperationCanceledException)
        {
            MoveStatus.Text = L.P("Itinigil. Ibinalik sa dati ang lahat.", "Stopped. Everything was put back.");
        }
        catch (Exception ex)
        {
            MoveStatus.Text = L.P("Hindi natuloy (walang nasira, ibinalik sa dati): ", "Didn't finish (nothing broken, put back): ") + ex.Message;
        }
        finally
        {
            MoveCancel.Visibility = Visibility.Collapsed;
            MoveBar.Visibility = Visibility.Collapsed;
            MovedItems.IsEnabled = true;
            MoveGo.IsEnabled = _moveFolder is not null;
            RefreshMovedList();
        }
    }

    private void MoveCancel_Click(object sender, RoutedEventArgs e) => _moveCts?.Cancel();

    private void RefreshMovedList()
    {
        MovedItems.Children.Clear();
        var list = AppMover.Cleaned().Items;
        MovedEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var m in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var back = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Ibalik", "Move back"), Margin = new Thickness(8, 0, 0, 0) };
            var open = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Buksan", "Open"), Margin = new Thickness(8, 0, 0, 0) };
            var del = new Button { Style = (Style)FindResource("Btn"), Content = L.P("🗑 Burahin", "🗑 Delete"), Margin = new Thickness(8, 0, 0, 0),
                ToolTip = L.P("Burahin ang folder sa dalawang drive (pati ang link)", "Delete the folder on both drives (and the link)") };
            DockPanel.SetDock(del, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            DockPanel.SetDock(open, Dock.Right);
            var item = m;
            open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.Target}\"") { UseShellExecute = true })?.Dispose(); } catch { } };
            back.Click += async (_, _) =>
            {
                var ok = MessageBox.Show(this, L.P($"Ibabalik ang {item.Original} sa dating drive. Ituloy?", $"Move {item.Original} back to its old drive. Continue?"),
                    "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ok != MessageBoxResult.Yes) return;
                await RunMove(async (p, ct) =>
                {
                    await AppMover.MoveBackAsync(item, p, ct);
                    MoveStatus.Text = L.P($"Naibalik na sa {item.Original}.", $"Moved back to {item.Original}.");
                });
            };
            del.Click += (_, _) =>
            {
                var w = new FullDeleteWindow(this, new InstalledApp(System.IO.Path.GetFileName(item.Original), null, item.Original, "Folder"));
                w.ShowDialog();
                if (w.Deleted) { RefreshGames(); EdgeAppsChanged(); }
                RefreshMovedList();
            };
            row.Children.Add(del);
            row.Children.Add(back);
            row.Children.Add(open);
            var linked = AppMover.IsLink(item.Original);
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = item.Original, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock
                    {
                        Text = $"→ {item.Target}  ·  {AppMover.Gb(item.Bytes)}  ·  {item.MovedAt:d}" + (linked ? "" : L.P("  ·  WALANG LINK", "  ·  LINK MISSING")),
                        Foreground = (Brush)FindResource(linked ? "Muted" : "Bad"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            });
            MovedItems.Children.Add(row);
        }
    }

    // ---------- Windows Security ----------

    private void Security_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (sender == ExcludeToggle && ExcludeToggle.IsChecked == true && !App.Settings.ExcludeGameFolder)
        {
            var ok = MessageBox.Show(this, L.P(
                "Hindi i-scan ng Defender ang folder ng laro habang naglalaro. Mas magaan, pero kung may virus sa folder na iyon, hindi ito mahuhuli habang naka-boost.\n\nTatanggalin ang exclusion pag Restore o pag tapos ang laro. Ituloy?",
                "Defender will skip the game's folder while you play. Lighter, but malware inside that folder won't be caught while boosted.\n\nThe exclusion is removed on Restore or when the game ends. Continue?"),
                "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ok != MessageBoxResult.Yes) { _ready = false; ExcludeToggle.IsChecked = false; _ready = true; return; }
        }
        App.Settings.SecurityGameMode = SecurityToggle.IsChecked == true;
        App.Settings.ExcludeGameFolder = ExcludeToggle.IsChecked == true;
        App.SaveSettings();
    }

    // ---------- Idle screen ----------

    private void Idle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.IdleScreen = IdleToggle.IsChecked == true;
        App.Settings.IdleClock = IdleClockToggle.IsChecked == true;
        App.Settings.IdleCountRemote = IdleRemoteToggle.IsChecked == true;
        App.SaveSettings();
    }

    private static string ClockStyleName(string style) => style switch
    {
        "Bounce" => L.P("Bounce (tumatalbog sa gilid)", "Bounce (hits the edges)"),
        "Breathe" => L.P("Breathe (lumalaki at lumiliit)", "Breathe (grows and shrinks)"),
        "Float" => L.P("Float (lumulutang)", "Float (floats and sways)"),
        "Drop" => L.P("Drop (bumabagsak bawat minuto)", "Drop (falls in every minute)"),
        _ => L.P("Drift (default, dahan-dahang lumilipat)", "Drift (default, moves slowly)"),
    };

    private void IdleStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || (IdleStyleBox.SelectedItem as ComboBoxItem)?.Tag is not string st) return;
        App.Settings.IdleClockStyle = st;
        App.SaveSettings();
    }

    private void IdleMinutes_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || (IdleMinutesBox.SelectedItem as ComboBoxItem)?.Tag is not int m) return;
        App.Settings.IdleMinutes = m;
        App.SaveSettings();
        UpdateIdleNow();
    }

    private void IdleBright_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IdleBrightText is null) return;
        IdleBrightText.Text = $"{(int)IdleBrightSlider.Value}%";
        if (!_ready) return;
        App.Settings.IdleBrightness = (int)IdleBrightSlider.Value;
        App.SaveSettings();
    }

    /// <summary>Live "no input for 0:42 of 3:00" next to the After box, to see it counting even with a game open.</summary>
    private void UpdateIdleNow()
    {
        if (_idle is null || IdleNowText is null) return;
        var idle = _idle.IdleFor;
        IdleNowText.Text = L.P($"Walang galaw: {(int)idle.TotalMinutes}:{idle.Seconds:00} / {App.Settings.IdleMinutes}:00", $"No input: {(int)idle.TotalMinutes}:{idle.Seconds:00} / {App.Settings.IdleMinutes}:00");
    }

    private async void IdleTest_Click(object sender, RoutedEventArgs e)
    {
        // Give the mouse a moment to rest, otherwise the click itself wakes it.
        await Task.Delay(800);
        _idle?.Sleep();
    }

    // ---------- Health check ----------

    private async void HealthCheck_Click(object sender, RoutedEventArgs e)
    {
        HealthBtn.IsEnabled = false;
        HealthList.Children.Clear();
        HealthScore.Text = "";
        HealthList.Children.Add(new TextBlock { Text = L.P("Sinusuri...", "Checking..."), Foreground = (Brush)FindResource("Muted") });
        try
        {
            var items = await Task.Run(HealthCheck.Run);
            HealthList.Children.Clear();
            var score = HealthRules.Score(items.Select(i => i.item));
            HealthScore.Text = $"{score}/100";
            HealthScore.Foreground = (Brush)FindResource(score >= 85 ? "Good" : score >= 65 ? "Warn" : "Bad");
            foreach (var group in items.GroupBy(i => i.group))
            {
                HealthList.Children.Add(new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
                foreach (var (_, it) in group) HealthList.Children.Add(HealthRow(it));
            }
            if (!Admin.IsAdmin())
                HealthList.Children.Add(new TextBlock { Text = L.P("Tip: may ilang sukat (init, battery) na lalabas lang kapag Run as Admin.", "Tip: some readings (temperature, battery) only show with Run as Admin."), Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        }
        catch (Exception ex)
        {
            HealthList.Children.Clear();
            HealthList.Children.Add(new TextBlock { Text = ex.Message });
        }
        finally { HealthBtn.IsEnabled = true; }
    }

    private FrameworkElement HealthRow(HealthItem it)
    {
        var (brush, mark) = it.Level switch
        {
            Level.Good => ("Good", "✓"),
            Level.Warn => ("Warn", "!"),
            Level.Bad => ("Bad", "✕"),
            _ => ("Muted", "i"),
        };
        var dock = new DockPanel();
        var dot = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = (Brush)FindResource(brush), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = mark, Foreground = Brushes.Black, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DockPanel.SetDock(dot, Dock.Left);
        dock.Children.Add(dot);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = $"{it.Title}  ·  {it.Detail}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (it.Advice is not null)
            text.Children.Add(new TextBlock { Text = it.Advice, Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        dock.Children.Add(text);
        return new Border { Background = (Brush)FindResource("Panel"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 4), Child = dock };
    }

    // ---------- Repair ----------

    private CancellationTokenSource? _repairCts;
    private readonly List<Button> _repairBtns = new();
    private Func<Task>? _runSfc, _runDism;

    private delegate Task<Advice?> RepairWork(IProgress<string> log, IProgress<double> pct, CancellationToken ct, Func<string> output);

    private void BuildRepairButtons()
    {
        RepairButtons.Children.Clear();
        _repairBtns.Clear();
        Func<Task> Add(string title, string info, bool admin, RepairWork work)
        {
            var b = new Button { Style = (Style)FindResource("Btn"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            b.Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = title + (admin ? "  (Admin)" : ""), FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = info, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted") },
                },
            };
            async Task Go()
            {
                if (admin && !Admin.IsAdmin())
                {
                    RepairLog.Text = L.P("Kailangan ng admin. Pindutin ang Run as Admin sa taas, tapos subukan ulit.", "Needs admin. Press Run as Admin at the top, then try again.");
                    return;
                }
                await RunRepair(title, work);
            }
            b.Click += async (_, _) => await Go();
            _repairBtns.Add(b);
            RepairButtons.Children.Add(b);
            return Go;
        }
        Add(L.P("Ayusin ang mga icon", "Fix app icons"),
            L.P("Para sa mga app na walang picture o mali ang logo. Inaayos din ang sirang shortcut.", "For apps with a blank or wrong icon. Also finds broken shortcuts."),
            false, async (log, _, _, _) =>
            {
                await Repair.RebuildIconCacheAsync(log);
                return await ShortcutAdvice(log);
            });
        _runSfc = Add(L.P("Ayusin ang system files (SFC)", "Repair system files (SFC)"),
            L.P("Hinahanap at inaayos ang sirang file ng Windows.", "Finds and fixes broken Windows files."),
            true, async (log, pct, ct, output) => RepairAdvice.ForSfc(output(), await Repair.SfcAsync(log, pct, ct)));
        _runDism = Add(L.P("Ayusin ang Windows image (DISM)", "Repair Windows image (DISM)"),
            L.P("Kapag hindi naayos ng SFC. Kailangan ng internet. Patakbuhin ulit ang SFC pagkatapos.", "When SFC can't fix it. Needs internet. Run SFC again after."),
            true, async (log, pct, ct, output) => RepairAdvice.ForDism(output(), await Repair.DismAsync(log, pct, ct)));
        var startupBtn = new Button { Style = (Style)FindResource("Btn"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6),
            Content = new StackPanel { Children = {
                new TextBlock { Text = L.P("Startup apps (pabilisin ang pagbukas ng PC)", "Startup apps (faster PC startup)"), FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = L.P("I-off ang mga app na hindi kailangang bumukas agad pag-start ng Windows.", "Turn off apps that don't need to open when Windows starts."), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted") } } } };
        startupBtn.Click += (_, _) => new StartupWindow(this).ShowDialog();
        RepairButtons.Children.Add(startupBtn);
        Add(L.P("Suriin ang drivers", "Check drivers"),
            L.P("Hinahanap ang device na may error, sira o kulang na driver.", "Finds devices with errors and broken or missing drivers."),
            false, async (log, _, _, _) => DriverAdvice(await Task.Run(DriverCheck.Run), log));
        Add(L.P("Ayusin ang internet (Flush DNS)", "Fix internet (Flush DNS)"),
            L.P("Para sa site o laro na ayaw mag-connect kahit may internet.", "For a site or game that won't connect even with internet."),
            false, async (log, _, _, _) =>
            {
                await Repair.FlushDnsAsync(log);
                return new Advice(L.P("Tapos. Subukan ulit ang site o laro.", "Done. Try the site or game again."),
                    new[] { L.P("Kung ayaw pa rin, i-restart ang router at ang PC.", "If it still won't connect, restart the router and the PC.") }, Level.Good);
            });
    }

    private List<ShortcutIssue> _shortcutIssues = new();

    private async Task<Advice> ShortcutAdvice(IProgress<string> log)
    {
        log.Report(L.P("Sinusuri ang mga shortcut sa taskbar, Start at desktop...", "Checking taskbar, Start and desktop shortcuts..."));
        _shortcutIssues = await Task.Run(ShortcutCheck.Scan);
        foreach (var i in _shortcutIssues)
            log.Report($"• {i.Name}{(i.OnTaskbar ? " (taskbar)" : "")}: {i.Problem}");
        if (_shortcutIssues.Count == 0)
            return new(L.P("Na-reset ang icons at walang sirang shortcut.", "Icons were reset and no shortcut is broken."),
                new[] { L.P("Kung may blangko pa ring icon, i-restart ang PC.", "If an icon is still blank, restart the PC."),
                        L.P("Kung blangko pa rin pagkatapos: right-click ang icon sa taskbar > Unpin from taskbar, tapos buksan ang app sa Start at i-pin ulit.", "If it's still blank after: right-click the taskbar icon > Unpin from taskbar, then open the app from Start and pin it again.") },
                Level.Good, Restart: true);
        var fixable = _shortcutIssues.Count(i => i.CanFix);
        var steps = new List<string>();
        if (fixable > 0) steps.Add(L.P($"Pindutin ang Fix shortcuts: {fixable} ang kayang ayusin agad (lumipat lang ng folder ang app, gaya ng Discord).", $"Press Fix shortcuts: {fixable} can be fixed now (the app just moved folders, like Discord does)."));
        if (_shortcutIssues.Any(i => !i.CanFix))
        {
            steps.Add(L.P("Sa iba: right-click ang blangkong icon sa taskbar > Unpin from taskbar.", "For the others: right-click the blank taskbar icon > Unpin from taskbar."));
            steps.Add(L.P("Buksan ang app mula sa Start, right-click ang icon nito sa taskbar > Pin to taskbar.", "Open the app from Start, right-click its taskbar icon > Pin to taskbar."));
            steps.Add(L.P("Kung wala na ang app sa Start, i-install ito ulit.", "If the app isn't in Start anymore, reinstall it."));
        }
        return new(L.P($"{_shortcutIssues.Count} sirang shortcut ang nakita (iyan ang blangkong icon).", $"Found {_shortcutIssues.Count} broken shortcuts (those are the blank icons)."), steps, Level.Warn, Next: fixable > 0 ? "shortcuts" : null);
    }

    private static Advice DriverAdvice((List<DriverProblem> problems, List<string> unsigned) r, IProgress<string> log)
    {
        foreach (var p in r.problems) log.Report($"✕ {p.Device} [{p.Class}] code {p.Code}: {p.What}. {p.Fix}");
        foreach (var u in r.unsigned) log.Report(L.P($"! Hindi signed ang driver: {u}", $"! Unsigned driver: {u}"));
        if (r.problems.Count == 0 && r.unsigned.Count == 0)
            return new(L.P("Maayos ang lahat ng drivers.", "All drivers look fine."), Array.Empty<string>(), Level.Good);
        var steps = new List<string>();
        if (r.problems.Count > 0)
        {
            steps.Add(L.P($"{r.problems.Count} device ang may problema. Nasa log sa ibaba ang ayos ng bawat isa.", $"{r.problems.Count} devices have a problem. The log below says how to fix each."));
            steps.Add(L.P("Pinakamadali: Windows Update > Advanced options > Optional updates, i-install ang driver updates.", "Easiest: Windows Update > Advanced options > Optional updates, install the driver updates."));
            steps.Add(L.P("Para sa HP: buksan ang HP Support Assistant at i-update ang drivers.", "For HP: open HP Support Assistant and update drivers."));
            steps.Add(L.P("Kung sira ang driver: Device Manager > right-click ang device > Uninstall device, tapos i-restart.", "If a driver is corrupt: Device Manager > right-click the device > Uninstall device, then restart."));
        }
        if (r.unsigned.Count > 0)
            steps.Add(L.P("May driver na hindi signed. Kadalasan ok lang, pero mas ligtas kumuha ng bago mula sa gumawa.", "Some drivers aren't signed. Usually fine, but a newer one from the maker is safer."));
        return new(r.problems.Count > 0 ? L.P("May device na may problema.", "Some devices have a problem.") : L.P("Walang sira, pero may hindi signed na driver.", "Nothing broken, but some drivers are unsigned."),
            steps, r.problems.Count > 0 ? Level.Bad : Level.Warn, Next: "drivers");
    }

    private async Task RunRepair(string title, RepairWork work)
    {
        _repairCts = new CancellationTokenSource();
        foreach (var b in _repairBtns) b.IsEnabled = false;
        RepairGuide.Visibility = Visibility.Collapsed;
        RepairBar.Visibility = RepairStop.Visibility = Visibility.Visible;
        RepairBar.IsIndeterminate = true;
        RepairLog.Text = title + "\n";
        var all = new System.Text.StringBuilder();
        var ui = new Progress<string>(l => { RepairLog.AppendText(l + "\n"); RepairLog.ScrollToEnd(); });
        var log = new SyncLog(l => { lock (all) all.AppendLine(l); ((IProgress<string>)ui).Report(l); });
        var pct = new Progress<double>(p => { RepairBar.IsIndeterminate = false; RepairBar.Value = p; });
        Advice? advice = null;
        try
        {
            advice = await work(log, pct, _repairCts.Token, () => { lock (all) return all.ToString(); });
            Sounds.Launch();
        }
        catch (OperationCanceledException) { RepairLog.AppendText(L.P("Itinigil.\n", "Stopped.\n")); }
        catch (Exception ex) { RepairLog.AppendText(ex.Message + "\n"); }
        finally
        {
            foreach (var b in _repairBtns) b.IsEnabled = true;
            RepairBar.Visibility = RepairStop.Visibility = Visibility.Collapsed;
        }
        if (advice is not null) ShowGuide(advice);
    }

    private sealed class SyncLog(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    /// <summary>The "what now?" card after a repair.</summary>
    private void ShowGuide(Advice a)
    {
        GuideTitle.Text = a.Title;
        RepairGuide.BorderBrush = (Brush)FindResource(a.Level switch { Level.Good => "Good", Level.Warn => "Warn", Level.Bad => "Bad", _ => "Line" });
        GuideSteps.Children.Clear();
        var n = 1;
        foreach (var s in a.Steps)
            GuideSteps.Children.Add(new TextBlock { Text = $"{n++}. {s}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        GuideButtons.Children.Clear();
        Button B(string text, Func<Task> click)
        {
            var b = new Button { Style = (Style)FindResource("Btn"), Content = text, Margin = new Thickness(0, 0, 8, 4) };
            b.Click += async (_, _) => await click();
            GuideButtons.Children.Add(b);
            return b;
        }
        if (a.Next == "dism" && _runDism is not null) B(L.P("Run DISM", "Run DISM"), _runDism);
        if (a.Next == "sfc" && _runSfc is not null) B(L.P("Run SFC again", "Run SFC again"), _runSfc);
        if (a.Next == "shortcuts")
            B(L.P("Fix shortcuts", "Fix shortcuts"), async () =>
            {
                var fixedN = await Task.Run(() => ShortcutCheck.Fix(_shortcutIssues));
                var log = new SyncLog(l => RepairLog.AppendText(l + "\n"));
                log.Report(L.P($"Naayos ang {fixedN} shortcut.", $"Fixed {fixedN} shortcuts."));
                await Repair.RebuildIconCacheAsync(log);
                ShowGuide(await ShortcutAdvice(log));
            });
        if (a.Next == "drivers")
        {
            B(L.P("Buksan ang Device Manager", "Open Device Manager"), () => { Open("devmgmt.msc"); return Task.CompletedTask; });
            B(L.P("Optional updates", "Optional updates"), () => { Open("ms-settings:windowsupdate-optionalupdates"); return Task.CompletedTask; });
        }
        if (a.Steps.Any(s => s.Contains("Unpin"))) B(L.P("Buksan ang taskbar shortcuts", "Open taskbar shortcuts"), () => { Open(ShortcutCheck.TaskbarDir); return Task.CompletedTask; });
        if (a.Restart) B(L.P("⟳ Restart now", "⟳ Restart now"), () => { RestartPc(); return Task.CompletedTask; });
        RepairGuide.Visibility = Visibility.Visible;
    }

    private static void Open(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    private void RestartPc()
    {
        if (MessageBox.Show(this, L.P("I-restart na ang PC? I-save muna ang ginagawa mo sa ibang apps.", "Restart the PC now? Save your work in other apps first."),
                "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { App.Engine.Restore(); } catch { }
        try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); } catch { }
    }

    private void RepairStop_Click(object sender, RoutedEventArgs e) => _repairCts?.Cancel();

    // ---------- Cleaner ----------

    private void Orphans_Click(object sender, RoutedEventArgs e)
    {
        new OrphansWindow(this).ShowDialog();
        RefreshGames();
        EdgeAppsChanged();
    }

    private List<JunkGroup>? _junk;
    private readonly Dictionary<JunkGroup, CheckBox> _junkChecks = new();

    private async void JunkScan_Click(object sender, RoutedEventArgs e)
    {
        JunkScanBtn.IsEnabled = JunkCleanBtn.IsEnabled = false;
        JunkList.Children.Clear();
        _junkChecks.Clear();
        JunkStatus.Text = L.P("Hinahanap ang junk...", "Looking for junk...");
        try
        {
            _junk = await Task.Run(() => JunkCleaner.Scan(CancellationToken.None));
            var admin = Admin.IsAdmin();
            foreach (var g in _junk)
            {
                var locked = g.NeedsAdmin && !admin;
                var cb = new CheckBox
                {
                    IsChecked = g.Recommended && !locked && g.Bytes > 0,
                    IsEnabled = !locked && g.Bytes > 0,
                    Margin = new Thickness(0, 6, 0, 0),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = $"{g.Name}  ·  {AppMover.Gb(g.Bytes)}" + (g.Files.Count > 0 ? $"  ·  {g.Files.Count:N0} files" : ""), FontWeight = FontWeights.SemiBold },
                            new TextBlock
                            {
                                Text = locked ? L.P("Kailangan ng Run as Admin.", "Needs Run as Admin.") : g.Info,
                                Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                            },
                        },
                    },
                };
                cb.Checked += (_, _) => UpdateJunkTotal();
                cb.Unchecked += (_, _) => UpdateJunkTotal();
                if (g.Files.Count > 0)
                    cb.ToolTip = string.Join("\n", g.Files.Take(15)) + (g.Files.Count > 15 ? $"\n... +{g.Files.Count - 15}" : "");
                _junkChecks[g] = cb;
                JunkList.Children.Add(cb);
            }
            UpdateJunkTotal();
        }
        catch (Exception ex) { JunkStatus.Text = ex.Message; }
        finally { JunkScanBtn.IsEnabled = true; }
    }

    private void UpdateJunkTotal()
    {
        var sel = _junkChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        var total = sel.Sum(g => g.Bytes);
        JunkCleanBtn.IsEnabled = sel.Count > 0;
        JunkStatus.Text = sel.Count == 0
            ? L.P("Walang napili.", "Nothing selected.")
            : L.P($"Mapapalaya: {AppMover.Gb(total)}. I-hover ang bawat isa para makita ang mga file.", $"Can free: {AppMover.Gb(total)}. Hover each one to see the files.");
    }

    private async void JunkClean_Click(object sender, RoutedEventArgs e)
    {
        var sel = _junkChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        if (sel.Count == 0) return;
        var names = string.Join("\n• ", sel.Select(g => $"{g.Name} ({AppMover.Gb(g.Bytes)})"));
        if (MessageBox.Show(this, L.P($"Buburahin ang:\n• {names}\n\nAng mga file na ginagamit pa ay lalaktawan. Ituloy?", $"Delete:\n• {names}\n\nFiles still in use are skipped. Continue?"),
                "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        JunkScanBtn.IsEnabled = JunkCleanBtn.IsEnabled = false;
        var progress = new Progress<string>(n => JunkStatus.Text = L.P($"Nililinis: {n}...", $"Cleaning: {n}..."));
        try
        {
            var freed = await Task.Run(() => JunkCleaner.Clean(sel, progress, CancellationToken.None));
            JunkList.Children.Clear();
            _junkChecks.Clear();
            JunkStatus.Text = L.P($"Tapos! Na-free ang {AppMover.Gb(freed)}.", $"Done! Freed {AppMover.Gb(freed)}.");
            Sounds.Launch();
        }
        catch (Exception ex) { JunkStatus.Text = ex.Message; }
        finally { JunkScanBtn.IsEnabled = true; }
    }

    // ---------- Disk map ----------

    private DiskNode? _diskRoot, _diskAt;
    private List<DiskNode> _bigFiles = new();
    private CancellationTokenSource? _diskCts;

    private void FillDiskDrives()
    {
        DiskDrive.Items.Clear();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                var used = d.TotalSize - d.AvailableFreeSpace;
                DiskDrive.Items.Add(new ComboBoxItem
                {
                    Content = $"{d.Name}  {AppMover.Gb(used)} / {AppMover.Gb(d.TotalSize)}",
                    Tag = d.RootDirectory.FullName,
                });
            }
            catch { }
        }
        if (DiskDrive.Items.Count > 0) DiskDrive.SelectedIndex = 0;
    }

    private async void DiskScan_Click(object sender, RoutedEventArgs e)
    {
        if ((DiskDrive.SelectedItem as ComboBoxItem)?.Tag is not string root) return;
        _diskCts = new CancellationTokenSource();
        DiskScanBtn.IsEnabled = false;
        DiskStopBtn.Visibility = Visibility.Visible;
        DiskList.Children.Clear();
        var progress = new Progress<string>(t => DiskPath.Text = t);
        try
        {
            var (top, big) = await Task.Run(() => DiskScanner.Scan(root, progress, _diskCts.Token));
            _diskRoot = _diskAt = top;
            _bigFiles = big;
            ShowDisk();
            if (!Admin.IsAdmin())
                DiskPath.Text += L.P("  ·  (May mga folder na admin lang ang makakabasa)", "  ·  (Some folders need admin to read)");
        }
        catch (OperationCanceledException) { DiskPath.Text = L.P("Itinigil.", "Stopped."); }
        catch (Exception ex) { DiskPath.Text = ex.Message; }
        finally
        {
            DiskScanBtn.IsEnabled = true;
            DiskStopBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void DiskStop_Click(object sender, RoutedEventArgs e) => _diskCts?.Cancel();
    private void DiskView_Checked(object sender, RoutedEventArgs e) { if (_ready) ShowDisk(); }

    private void DiskUp_Click(object sender, RoutedEventArgs e)
    {
        if (_diskAt?.Parent is null) return;
        _diskAt = _diskAt.Parent;
        ShowDisk();
    }

    private void ShowDisk()
    {
        DiskList.Children.Clear();
        if (_diskAt is null) return;
        var files = DiskViewFiles.IsChecked == true;
        DiskUpBtn.IsEnabled = !files && _diskAt.Parent is not null;
        if (files)
        {
            DiskPath.Text = L.P($"Pinakamalaking file sa {_diskRoot!.Path}", $"Biggest files on {_diskRoot!.Path}");
            var max = _bigFiles.Count > 0 ? _bigFiles[0].Bytes : 1;
            foreach (var f in _bigFiles) DiskList.Children.Add(DiskRow(f, max, showPath: true));
            if (_bigFiles.Count == 0) DiskList.Children.Add(new TextBlock { Text = L.P("Walang file na higit 50 MB.", "No files over 50 MB."), Foreground = (Brush)FindResource("Muted") });
            return;
        }
        DiskPath.Text = $"{_diskAt.Path}  ·  {AppMover.Gb(_diskAt.Bytes)}";
        var top = _diskAt.Children.Count > 0 ? _diskAt.Children[0].Bytes : 1;
        foreach (var c in _diskAt.Children.Take(60)) DiskList.Children.Add(DiskRow(c, Math.Max(top, 1), showPath: false));
        var rest = _diskAt.Bytes - _diskAt.Children.Sum(c => c.Bytes);
        if (rest > 0)
            DiskList.Children.Add(new TextBlock { Text = L.P($"Iba pang maliliit na file at folder: {AppMover.Gb(rest)}", $"Other small files and folders: {AppMover.Gb(rest)}"), Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(4, 6, 0, 0) });
    }

    private FrameworkElement DiskRow(DiskNode n, long max, bool showPath)
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var id = FolderIdentity.Identify(n.Path, n.IsFolder, win, user);
        var badge = id.Safety switch
        {
            Safety.Safe => ("Good", L.P("Ligtas burahin", "Safe to delete")),
            Safety.System => ("Bad", L.P("System, huwag burahin", "System, don't delete")),
            Safety.Careful => ("Warn", L.P("Tingnan muna", "Check first")),
            _ => ("Muted", ""),
        };

        var row = new Border
        {
            Background = (Brush)FindResource("Panel"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4),
            Cursor = n.IsFolder && !showPath ? System.Windows.Input.Cursors.Hand : null,
        };
        var dock = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(actions, Dock.Right);
        Button Act(string text, string tip, Action click)
        {
            var b = new Button { Style = (Style)FindResource("Btn"), Content = text, ToolTip = tip, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(4, 0, 0, 0) };
            b.Click += (_, ev) => { ev.Handled = true; click(); };
            return b;
        }
        actions.Children.Add(Act("📂", L.P("Ipakita sa File Explorer", "Show in File Explorer"), () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{n.Path}\"") { UseShellExecute = true })?.Dispose(); } catch { }
        }));
        if (n.IsFolder && n.Path.StartsWith("C:", StringComparison.OrdinalIgnoreCase)
            && MoveRules.WhyNot(n.Path, win, user) is null && id.Safety != Safety.Safe)
            actions.Children.Add(Act(L.P("Ilipat", "Move"), L.P("Ilipat sa ibang drive nang hindi nasisira", "Move to another drive without breaking it"), () =>
            {
                Tabs.SelectedItem = MoveTab;
                _ = SelectMoveFolder(n.Path);
            }));
        if (FolderIdentity.CanDelete(n.Path, id, win, user))
            actions.Children.Add(Act("🗑", L.P("Ilipat sa Recycle Bin", "Send to Recycle Bin"), () => DeleteDiskNode(n, id)));
        dock.Children.Add(actions);

        var info = new StackPanel();
        var title = new DockPanel();
        var size = new TextBlock { Text = AppMover.Gb(n.Bytes), FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(size, Dock.Right);
        title.Children.Add(size);
        title.Children.Add(new TextBlock
        {
            Text = (n.IsFolder ? "📁 " : "📄 ") + (showPath ? n.Path : n.Name) + (n.Denied ? L.P("  (bawal basahin)", "  (no access)") : ""),
            TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold,
        });
        info.Children.Add(title);
        var line2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        line2.Children.Add(new TextBlock { Text = id.Label, Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        if (badge.Item2.Length > 0)
            line2.Children.Add(new TextBlock { Text = "  ·  " + badge.Item2, Foreground = (Brush)FindResource(badge.Item1), FontSize = 12 });
        info.Children.Add(line2);
        info.Children.Add(new Border
        {
            Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = (Brush)FindResource(id.Safety == Safety.System ? "Bad" : "Cyan"), Opacity = 0.7,
            Width = Math.Max(3, 360.0 * n.Bytes / Math.Max(1, max)),
        });
        dock.Children.Add(info);
        row.Child = dock;

        if (n.IsFolder && !showPath)
            row.MouseLeftButtonUp += (_, _) => { _diskAt = n; ShowDisk(); };
        return row;
    }

    private void DeleteDiskNode(DiskNode n, Identity id)
    {
        var running = AppMover.RunningInside(n.IsFolder ? n.Path : System.IO.Path.GetDirectoryName(n.Path) ?? n.Path);
        if (n.IsFolder && running.Count > 0)
        {
            MessageBox.Show(this, L.P($"Bukas pa ang: {string.Join(", ", running)}. Isara muna.", $"Still running: {string.Join(", ", running)}. Close it first."), "Game Booster");
            return;
        }
        var warn = id.Safety == Safety.Safe ? "" : L.P("\n\nHindi ito junk. Siguraduhing hindi mo na ito kailangan.", "\n\nThis isn't junk. Make sure you don't need it.");
        if (MessageBox.Show(this,
                L.P($"Ilipat sa Recycle Bin ang\n{n.Path}\n({AppMover.Gb(n.Bytes)})?{warn}\n\nMababawi pa ito sa Recycle Bin.", $"Send to the Recycle Bin:\n{n.Path}\n({AppMover.Gb(n.Bytes)})?{warn}\n\nYou can still restore it from the Recycle Bin."),
                "Game Booster", MessageBoxButton.YesNo, id.Safety == Safety.Safe ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            DiskScanner.ToRecycleBin(n.Path, n.IsFolder);
            // Take it off the map and the totals above it.
            n.Parent?.Children.Remove(n);
            _bigFiles.Remove(n);
            for (var p = n.Parent; p is not null; p = p.Parent) p.Bytes -= n.Bytes;
            if (n.IsFolder) _bigFiles.RemoveAll(f => MoveRules.IsInside(f.Path, n.Path));
            ShowDisk();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.P("Hindi nabura: ", "Couldn't delete: ") + ex.Message, "Game Booster");
        }
    }

    private void Edge_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.EdgePanel = EdgeToggle.IsChecked == true;
        App.Settings.EdgeDock = DockLeft.IsChecked == true ? "Left" : DockBottom.IsChecked == true ? "Bottom" : "Right";
        App.SaveSettings();
        ShowEdgePanel(App.Settings.EdgePanel);
        _edge?.Relayout();
    }

    private void HideToTray()
    {
        Hide();
        _tray?.Refresh();
        if (!App.Settings.TrayHintShown)
        {
            _tray?.ShowTip(L.P("Nasa tray ang Game Booster", "Game Booster is in the tray"), L.P("Tuloy pa rin ito. I-click ang icon para buksan, o Ctrl+Shift+G para sa Turbo Panel.", "It keeps running. Click the icon to open it, or Ctrl+Shift+G for the Turbo Panel."));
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
