using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameBooster.Core;
using GameBooster.Services;
using Microsoft.Win32;

namespace GameBooster;

public sealed record StartupEntry(string Name, string Command, string Source, RegistryKey Hive, string ApprovedKey, string ValueName, bool Enabled, string? Publisher)
{
    public bool IsMachine => Hive == Registry.LocalMachine;
    public bool IsGameBooster => Name.Equals("GameBooster", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Lists apps that start with Windows and turns them on or off with Windows' own switch (like Task Manager).</summary>
public static class StartupApps
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupEntry> List()
    {
        var list = new List<StartupEntry>();
        void FromRun(RegistryKey hive, string path, string approvedName, string source)
        {
            try
            {
                using var k = hive.OpenSubKey(path);
                if (k is null) return;
                foreach (var v in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(v)) continue;
                    var cmd = k.GetValue(v)?.ToString() ?? "";
                    list.Add(new(v, cmd, source, hive, Approved + approvedName, v, IsOn(hive, approvedName, v), Publisher(StartupRules.ExeOf(cmd))));
                }
            }
            catch { }
        }
        FromRun(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", L.P("Para sa iyo", "Your account"));
        FromRun(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", L.P("Para sa lahat (admin)", "All users (admin)"));
        FromRun(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", L.P("Para sa lahat (admin)", "All users (admin)"));

        foreach (var (dir, hive) in new[] { (Environment.GetFolderPath(Environment.SpecialFolder.Startup), Registry.CurrentUser), (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine) })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    var file = Path.GetFileName(f);
                    if (file.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new(Path.GetFileNameWithoutExtension(f), f, L.P("Startup folder", "Startup folder"), hive, Approved + "StartupFolder", file,
                        IsOn(hive, "StartupFolder", file), null));
                }
            }
            catch { }
        }
        return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static bool IsOn(RegistryKey hive, string approvedName, string value)
    {
        try
        {
            using var k = hive.OpenSubKey(Approved + approvedName);
            return StartupRules.IsEnabled(k?.GetValue(value) as byte[]);
        }
        catch { return true; }
    }

    private static string? Publisher(string? exe)
    {
        try { return exe is not null && File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).CompanyName : null; } catch { return null; }
    }

    public static void Set(StartupEntry e, bool on)
    {
        using var k = e.Hive.CreateSubKey(e.ApprovedKey, true);
        k.SetValue(e.ValueName, StartupRules.Make(on, DateTime.UtcNow), RegistryValueKind.Binary);
    }

    /// <summary>How long the last start of Windows took, from Windows' own record (needs admin). Null if unknown.</summary>
    public static TimeSpan? LastBootTime()
    {
        try
        {
            var q = new EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true };
            using var r = new EventLogReader(q);
            using var ev = r.ReadEvent();
            if (ev?.Properties.Count > 5 && long.TryParse(ev.Properties[5].Value?.ToString(), out var ms)) return TimeSpan.FromMilliseconds(ms);
        }
        catch { }
        return null;
    }
}

public sealed class StartupWindow : Window
{
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status;

    public StartupWindow(Window owner)
    {
        Owner = owner.IsVisible ? owner : null;
        Title = L.P("Startup apps", "Startup apps");
        Width = 780; Height = 600; MinWidth = 560; MinHeight = 400;
        WindowStartupLocation = Owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        Icon = owner.Icon;
        var root = new DockPanel { Margin = new Thickness(16) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = Title, FontSize = 16, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock
        {
            Text = L.P("Mga app na kusang bumubukas pag-start ng Windows. Bawat isa ay nagpapabagal ng pagbukas ng PC. I-off ang hindi mo kailangan agad; hindi ito binubura, bubuksan mo na lang kapag kailangan.",
                       "Apps that open by themselves when Windows starts. Each one slows down startup. Turn off what you don't need right away; nothing is deleted, you just open it when you need it."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
        }.WithMuted());
        root.Children.Add(top);
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }.WithMuted();
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _status.Text = L.P("Kinukuha...", "Loading...");
        var (items, boot) = await Task.Run(() => (StartupApps.List(), StartupApps.LastBootTime()));
        _rows.Children.Clear();
        var admin = Admin.IsAdmin();
        foreach (var e in items)
        {
            var locked = e.IsMachine && !admin;
            var toggle = new CheckBox { IsChecked = e.Enabled, IsEnabled = !locked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                ToolTip = locked ? L.P("Kailangan ng Run as Admin", "Needs Run as Admin") : null };
            var item = e;
            toggle.Checked += (_, _) => Switch(item, true, toggle);
            toggle.Unchecked += (_, _) => Switch(item, false, toggle);
            var dock = new DockPanel();
            DockPanel.SetDock(toggle, Dock.Left);
            dock.Children.Add(toggle);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = e.Name + (e.Publisher is { Length: > 0 } p ? $"  ·  {p}" : "") + (e.IsGameBooster ? L.P("  (Game Booster, naka-delay)", "  (Game Booster, delayed)") : ""), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = $"{e.Source}  ·  {e.Command}", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }.WithMuted());
            dock.Children.Add(text);
            _rows.Children.Add(new Border { Child = dock, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(8), Background = (Brush)FindResource("Panel"), Opacity = locked ? 0.6 : 1 });
        }
        var on = items.Count(i => i.Enabled);
        _status.Text = L.P($"{on} sa {items.Count} ang naka-on.", $"{on} of {items.Count} are on.")
            + (boot is { } b ? L.P($"  Huling pag-start ng Windows: {b.TotalSeconds:0} segundo.", $"  Last Windows startup took {b.TotalSeconds:0} seconds.")
                             : L.P("  (I-Run as Admin para makita kung ilang segundo ang huling pag-start.)", "  (Run as Admin to see how many seconds the last startup took.)"))
            + L.P("  Magkakabisa sa susunod na restart.", "  Changes apply on the next restart.");
    }

    private bool _reverting;

    private void Switch(StartupEntry e, bool on, CheckBox box)
    {
        if (_reverting) return;
        try { StartupApps.Set(e, on); }
        catch (Exception ex)
        {
            _status.Text = ErrorText.Explain(ex, e.Name);
            _reverting = true;
            box.IsChecked = !on;
            _reverting = false;
        }
    }
}
