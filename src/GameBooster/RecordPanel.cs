using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

/// <summary>
/// The Record tab: a light screen recorder (graphics-chip encoder) that saves clear .mp4 videos,
/// and can go live to TikTok or any RTMP server, or both at once.
/// </summary>
public sealed class RecordPanel : UserControl
{
    private readonly ScreenRecorder _rec = new();
    private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromSeconds(1) };
    private RecIndicator? _indicator;
    private bool _busy;
    private List<string> _mics = new();

    private RadioButton _modeRec = null!, _modeLive = null!, _modeBoth = null!;
    private ComboBox _quality = null!, _fps = null!, _monitor = null!, _micBox = null!, _kbps = null!;
    private CheckBox _sysAudio = null!, _mic = null!;
    private TextBlock _folder = null!, _status = null!, _time = null!, _engine = null!;
    private TextBox _server = null!;
    private PasswordBox _key = null!;
    private Button _start = null!;
    private ProgressBar _bar = null!;

    /// <summary>Tray tips from the main window.</summary>
    public Action<string, string>? Notify { get; set; }
    public bool IsRecording => _rec.IsRunning;

    public RecordPanel()
    {
        _rec.Ended += r => { OnStopped(r); };
        _ui.Tick += (_, _) => UpdateLive();
        Build();
    }

    private static string FolderPath => string.IsNullOrWhiteSpace(App.Settings.RecFolder) ? ScreenRecorder.DefaultFolder : App.Settings.RecFolder!;

    // ---------- layout ----------

    public void Build()
    {
        var s = App.Settings;
        var grid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });

        var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        left.Children.Add(Title(L.P("Screen recorder", "Screen recorder")));
        left.Children.Add(Muted(L.P(
            "Magaan: ang video encoder ng graphics chip mo (Intel Quick Sync sa karamihan ng laptop) ang gumagawa ng video, kaya sa laro pa rin ang CPU. Malinaw: buong laki ng screen mo, mataas na bitrate.",
            "Light: your graphics chip's own video encoder (Intel Quick Sync on most laptops) makes the video, so the CPU stays with the game. Clear: your screen's full size at a high bitrate.")));

        left.Children.Add(Label(L.P("Gagawin", "Mode")));
        var modes = new WrapPanel();
        _modeRec = Radio(L.P("Record lang", "Record only"), "RecMode");
        _modeLive = Radio(L.P("Live lang", "Live only"), "RecMode");
        _modeBoth = Radio(L.P("Record + Live", "Record + Live"), "RecMode");
        (s.RecMode switch { "Live" => _modeLive, "Both" => _modeBoth, _ => _modeRec }).IsChecked = true;
        foreach (var r in new[] { _modeRec, _modeLive, _modeBoth }) { r.Checked += (_, _) => SaveChoices(); modes.Children.Add(r); }
        left.Children.Add(modes);

        left.Children.Add(Label(L.P("Linaw at bilis", "Quality")));
        var q = new WrapPanel();
        _quality = Combo(220, (L.P("Malinaw (buong laki ng screen)", "Clear (full screen size)"), false), (L.P("Magaan (720p)", "Light (720p)"), true));
        Select(_quality, s.RecLight);
        _fps = Combo(90, ("30 fps", 30), ("60 fps", 60));
        Select(_fps, s.RecFps);
        q.Children.Add(_quality);
        q.Children.Add(_fps);
        left.Children.Add(q);

        left.Children.Add(Label(L.P("Screen", "Screen")));
        var screens = System.Windows.Forms.Screen.AllScreens;
        _monitor = Combo(260, screens.Select((sc, i) => ($"{L.P("Screen", "Screen")} {i + 1}  ({sc.Bounds.Width}×{sc.Bounds.Height}){(sc.Primary ? L.P(", pangunahin", ", main") : "")}", (object)i)).ToArray());
        Select(_monitor, Math.Min(s.RecMonitor, screens.Length - 1));
        left.Children.Add(_monitor);

        left.Children.Add(Label(L.P("Tunog", "Sound")));
        _sysAudio = Check(L.P("Tunog ng PC (laro, music)", "PC sound (game, music)"), s.RecSystemAudio);
        left.Children.Add(_sysAudio);
        var micRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        _mic = Check(L.P("Mikropono", "Microphone"), s.RecMic is not null);
        _micBox = new ComboBox { Width = 260, Margin = new Thickness(10, 0, 0, 0) };
        micRow.Children.Add(_mic);
        micRow.Children.Add(_micBox);
        left.Children.Add(micRow);

        left.Children.Add(Label(L.P("Saan ise-save", "Save to")));
        _folder = new TextBlock { Text = FolderPath, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        left.Children.Add(_folder);
        var fb = new WrapPanel();
        fb.Children.Add(Btn(L.P("Palitan", "Change"), ChangeFolder));
        fb.Children.Add(Btn(L.P("Buksan ang folder", "Open folder"), OpenFolder));
        left.Children.Add(fb);

        foreach (var c in new[] { _quality, _fps, _monitor, _micBox }) c.SelectionChanged += (_, _) => SaveChoices();
        foreach (var c in new[] { _sysAudio, _mic }) { c.Checked += (_, _) => SaveChoices(); c.Unchecked += (_, _) => SaveChoices(); }

        var right = new StackPanel();
        _start = new Button { Style = (Style)FindResource("Btn"), FontSize = 18, Padding = new Thickness(20, 12, 20, 12), HorizontalAlignment = HorizontalAlignment.Left };
        _start.Click += async (_, _) => await ToggleAsync();
        right.Children.Add(_start);
        right.Children.Add(Muted("Ctrl+Shift+R " + L.P("para mag-start o mag-stop kahit nasa laro ka.", "starts or stops it, even inside a game.")));
        _time = new TextBlock { FontSize = 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 0) };
        right.Children.Add(_time);
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        right.Children.Add(_status);
        _bar = new ProgressBar { Height = 8, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        right.Children.Add(_bar);
        _engine = Muted("");
        right.Children.Add(_engine);

        var live = new Border
        {
            Background = (Brush)FindResource("PanelHi"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(0, 16, 0, 0),
        };
        var lp = new StackPanel();
        lp.Children.Add(new TextBlock { Text = L.P("Live sa TikTok (o kahit anong RTMP)", "Live to TikTok (or any RTMP)"), FontWeight = FontWeights.SemiBold, FontSize = 14 });
        lp.Children.Add(Muted(L.P(
            "Kunin ang Server URL at Stream Key sa TikTok LIVE Producer (tiktok.com, LIVE). Binibigay lang ito ng TikTok sa mga account na may LIVE access (18+ at sapat na followers), at madalas nagbabago ang key bawat live. Kung wala pa, mag-Record muna at i-upload ang video.",
            "Get the Server URL and Stream Key from TikTok LIVE Producer (tiktok.com, LIVE). TikTok only gives them to accounts with LIVE access (18+ and enough followers), and the key often changes for each live. If you don't have one yet, Record and upload the video.")));
        lp.Children.Add(Label("Server URL"));
        _server = new TextBox { Text = s.LiveServer, Margin = new Thickness(0, 0, 0, 4) };
        _server.LostFocus += (_, _) => SaveChoices();
        lp.Children.Add(_server);
        lp.Children.Add(Label("Stream key"));
        _key = new PasswordBox { Password = UnprotectKey(s.LiveKeyProtected) };
        _key.LostFocus += (_, _) => SaveChoices();
        lp.Children.Add(_key);
        lp.Children.Add(Label(L.P("Bilis ng upload para sa live", "Live upload speed")));
        _kbps = Combo(320, (L.P("2.5 Mbps (mabagal na internet)", "2.5 Mbps (slow internet)"), 2500), (L.P("4.5 Mbps (inirerekomenda)", "4.5 Mbps (recommended)"), 4500), (L.P("6 Mbps (pinakamalinaw)", "6 Mbps (clearest)"), 6000));
        Select(_kbps, s.LiveKbps);
        _kbps.SelectionChanged += (_, _) => SaveChoices();
        lp.Children.Add(_kbps);
        live.Child = lp;
        right.Children.Add(live);

        var ls = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var rs = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(rs, 1);
        grid.Children.Add(ls);
        grid.Children.Add(rs);
        Content = grid;

        RefreshMics();
        UpdateLive();
    }

    private static TextBlock Title(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeights.SemiBold };
    private TextBlock Muted(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 2, 0, 4) };
    private static TextBlock Label(string t) => new() { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };
    private static RadioButton Radio(string t, string group) => new() { Content = t, GroupName = group, Margin = new Thickness(0, 0, 14, 0) };
    private static CheckBox Check(string t, bool on) => new() { Content = t, IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
    private Button Btn(string t, Action click)
    {
        var b = new Button { Content = t, Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }
    private static ComboBox Combo(double width, params (string text, object tag)[] items)
    {
        var c = new ComboBox { Width = width, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var (text, tag) in items) c.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        c.SelectedIndex = 0;
        return c;
    }
    private static void Select(ComboBox c, object tag)
    {
        foreach (ComboBoxItem i in c.Items)
            if (Equals(i.Tag, tag)) { c.SelectedItem = i; return; }
    }
    private static T Tag<T>(ComboBox c, T fallback) => (c.SelectedItem as ComboBoxItem)?.Tag is T v ? v : fallback;

    // ---------- settings ----------

    private bool _loadingMics;

    private void SaveChoices()
    {
        if (_loadingMics || _key is null) return;
        var s = App.Settings;
        s.RecMode = _modeLive.IsChecked == true ? "Live" : _modeBoth.IsChecked == true ? "Both" : "Record";
        s.RecLight = Tag(_quality, false);
        s.RecFps = Tag(_fps, 30);
        s.RecMonitor = Tag(_monitor, 0);
        s.RecSystemAudio = _sysAudio.IsChecked == true;
        s.RecMic = _mic.IsChecked == true ? (_micBox.SelectedItem as string ?? s.RecMic) : null;
        s.LiveServer = _server.Text.Trim();
        s.LiveKeyProtected = ProtectKey(_key.Password);
        s.LiveKbps = Tag(_kbps, 4500);
        App.SaveSettings();
    }

    private static string? ProtectKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        try { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser)); }
        catch { return null; }
    }

    private static string UnprotectKey(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }

    private async void RefreshMics()
    {
        if (!FfmpegTool.IsReady)
        {
            _micBox.Items.Clear();
            _micBox.Items.Add(L.P("(lalabas pagkatapos ng unang record)", "(listed after the first recording)"));
            _micBox.SelectedIndex = 0;
            _micBox.IsEnabled = false;
            return;
        }
        try { _mics = await FfmpegTool.ListMicsAsync(); } catch { _mics = new(); }
        _loadingMics = true;
        _micBox.Items.Clear();
        foreach (var m in _mics) _micBox.Items.Add(m);
        _micBox.IsEnabled = _mics.Count > 0;
        if (_mics.Count == 0) _micBox.Items.Add(L.P("(walang mikropono)", "(no microphone found)"));
        _micBox.SelectedItem = _mics.Contains(App.Settings.RecMic ?? "") ? App.Settings.RecMic : _mics.FirstOrDefault();
        if (_micBox.SelectedIndex < 0) _micBox.SelectedIndex = 0;
        _loadingMics = false;
    }

    private void ChangeFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(FolderPath) ? FolderPath : null };
        if (d.ShowDialog() != true) return;
        App.Settings.RecFolder = d.FolderName;
        App.SaveSettings();
        _folder.Text = FolderPath;
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{FolderPath}\"") { UseShellExecute = true })?.Dispose();
        }
        catch { }
    }

    // ---------- start / stop ----------

    public async Task ToggleAsync()
    {
        if (_busy) return;
        if (_rec.IsRunning) await StopAsync();
        else await StartAsync();
    }

    private async Task StartAsync()
    {
        SaveChoices();
        var s = App.Settings;
        var mode = s.RecMode switch { "Live" => RecordMode.Live, "Both" => RecordMode.Both, _ => RecordMode.Record };
        string? rtmp = null;
        if (mode != RecordMode.Record)
        {
            rtmp = RecorderPlan.RtmpUrl(s.LiveServer, _key.Password);
            if (!RecorderPlan.LooksLikeRtmp(rtmp) || _key.Password.Trim().Length == 0)
            {
                MessageBox.Show(Window.GetWindow(this), L.P("Ilagay muna ang Server URL (nagsisimula sa rtmp://) at ang Stream key mula sa TikTok.", "Enter the Server URL (starts with rtmp://) and the Stream key from TikTok first."), "Game Booster");
                return;
            }
        }

        _busy = true;
        _start.IsEnabled = false;
        try
        {
            if (!FfmpegTool.IsReady)
            {
                _status.Text = L.P("Dina-download ang recorder engine na FFmpeg (isang beses lang, mga 130 MB)...", "Downloading the FFmpeg recorder engine (one time only, about 130 MB)...");
                _bar.Visibility = Visibility.Visible;
                await FfmpegTool.EnsureAsync(new Progress<double>(v => _bar.Value = v), CancellationToken.None);
                _bar.Visibility = Visibility.Collapsed;
                RefreshMics();
            }

            var key = $"{s.RecFps}|{s.RecLight}|{s.RecMonitor}";
            var pipeline = s.RecPipelineKey == key ? RecorderPlan.Find(s.RecPipeline) : null;
            if (pipeline is null)
            {
                _status.Text = L.P("Hinahanap ang pinakamagaang paraan sa PC mo...", "Finding the lightest way on your PC...");
                pipeline = await FfmpegTool.ProbeAsync(s.RecMonitor, s.RecFps, s.RecLight, new Progress<string>(t => _status.Text = t), CancellationToken.None);
                if (pipeline is null) throw new InvalidOperationException(L.P("Walang gumanang paraan ng pag-record sa PC na ito. Tingnan ang crash.log.", "No recording method worked on this PC. See crash.log."));
                s.RecPipeline = pipeline.Id;
                s.RecPipelineKey = key;
                App.SaveSettings();
            }
            _engine.Text = L.P("Encoder: ", "Encoder: ") + pipeline.Label;

            var mic = s.RecMic is not null && _mics.Contains(s.RecMic) ? s.RecMic : null;
            var options = new RecordOptions
            {
                Mode = mode, Monitor = s.RecMonitor, Fps = s.RecFps, Light720 = s.RecLight,
                MicName = mic, RtmpUrl = rtmp, LiveKbps = s.LiveKbps,
            };
            _status.Text = L.P("Nagsisimula...", "Starting...");
            try
            {
                await _rec.StartAsync(options, pipeline, s.RecSystemAudio, FolderPath);
            }
            catch when (s.RecPipelineKey == key)
            {
                // The saved encoder stopped working (driver update?): test again next time.
                s.RecPipeline = null;
                App.SaveSettings();
                throw;
            }
            _indicator ??= new RecIndicator();
            _indicator.Show();
            _ui.Start();
            _status.Text = mode switch
            {
                RecordMode.Live => L.P("Naka-live.", "You're live."),
                RecordMode.Both => L.P("Nire-record at naka-live.", "Recording and live."),
                _ => L.P("Nire-record ang screen.", "Recording the screen."),
            };
            Notify?.Invoke("Game Booster", _status.Text + " Ctrl+Shift+R " + L.P("para huminto.", "to stop."));
        }
        catch (Exception ex)
        {
            _bar.Visibility = Visibility.Collapsed;
            CrashLog.Write("Recorder start", ex);
            _status.Text = L.P("Hindi nakapagsimula: ", "Couldn't start: ") + ex.Message;
        }
        finally
        {
            _busy = false;
            _start.IsEnabled = true;
            UpdateLive();
        }
    }

    private async Task StopAsync()
    {
        _busy = true;
        _start.IsEnabled = false;
        _status.Text = L.P("Sine-save ang video...", "Saving the video...");
        try { OnStopped(await _rec.StopAsync()); }
        finally
        {
            _busy = false;
            _start.IsEnabled = true;
            UpdateLive();
        }
    }

    private void OnStopped(RecordResult r)
    {
        _ui.Stop();
        _indicator?.Hide();
        _status.Text = r.Message;
        Notify?.Invoke(L.P("Tapos ang recording", "Recording finished"), r.Message);
        UpdateLive();
    }

    private void UpdateLive()
    {
        if (_start is null) return;
        var on = _rec.IsRunning;
        _start.Content = on ? L.P("■  Ihinto", "■  Stop") : L.P("●  Simulan", "●  Start");
        _start.Foreground = on ? (Brush)FindResource("Bad") : (Brush)FindResource("Text");
        if (!on) { _time.Text = ""; return; }
        var t = _rec.Elapsed;
        var size = _rec.FileBytes > 0 ? $"  ·  {_rec.FileBytes / 1048576.0:0} MB" : "";
        var fps = _rec.Fps is double f ? $"  ·  {f:0} fps" : "";
        _time.Text = $"● {(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        _engine.Text = (_engine.Text.Split("  ·  ")[0]) + fps + size;
        _indicator?.SetTime(t);
    }

    /// <summary>Called when the app closes: finish the file instead of losing it.</summary>
    public async Task StopIfRunningAsync()
    {
        if (_rec.IsRunning) await _rec.StopAsync();
        _indicator?.Close();
    }
}

/// <summary>Small "● REC 00:12" in the corner. Kept out of the video itself.</summary>
internal sealed class RecIndicator : Window
{
    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold };

    public RecIndicator()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x10, 0x14)), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new TextBlock { Text = "● ", Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x3B)), FontSize = 13 }, _text },
            },
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Services.Native.MakeClickThroughToolWindow(h);
            Services.Native.ExcludeFromCapture(h);
        };
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 16;
            Top = wa.Top + 12;
        };
        SetTime(TimeSpan.Zero);
    }

    public void SetTime(TimeSpan t) => _text.Text = $"REC {(int)t.TotalMinutes:00}:{t.Seconds:00}";
}
