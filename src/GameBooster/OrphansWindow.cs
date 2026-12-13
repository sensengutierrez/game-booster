using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

/// <summary>"Leftovers of removed apps": a list like File Explorer (Name, Date, Type, Size) to delete for good.</summary>
public sealed class OrphansWindow : Window
{
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status;
    private readonly Button _scan, _delete;
    private readonly CheckBox _all;
    private readonly Dictionary<CheckBox, Orphan> _checks = new();
    private Dictionary<string, string> _failed = new(StringComparer.OrdinalIgnoreCase);

    public OrphansWindow(Window owner)
    {
        Owner = owner.IsVisible ? owner : null;
        Title = L.P("Natira ng mga nabura nang apps", "Leftovers of removed apps");
        Width = 900; Height = 600; MinWidth = 640; MinHeight = 420;
        WindowStartupLocation = Owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        Icon = owner.Icon;

        var root = new DockPanel { Margin = new Thickness(16) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = Title, FontSize = 16, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock
        {
            Text = L.P("Mga shortcut na wala nang app (gaya ng blangkong icon), lumang entry sa Apps & features, at naiwang folder. Hindi kasama ang apps na naka-install pa. Tuluyang mabubura ang mga ito.",
                       "Shortcuts whose app is gone (like blank icons), old Apps & features entries, and leftover folders. Apps that are still installed are never listed. These are deleted for good."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
        }.WithMuted());
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        _scan = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Scan", "Scan") };
        _scan.Click += async (_, _) => await ScanAsync();
        _delete = new Button { Style = (Style)FindResource("Btn"), Content = L.P("🗑 Burahin nang tuluyan", "🗑 Delete permanently"), IsEnabled = false };
        _delete.Click += async (_, _) => await DeleteAsync();
        bar.Children.Add(_scan);
        bar.Children.Add(_delete);
        top.Children.Add(bar);
        root.Children.Add(top);

        _status = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap }.WithMuted();
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        // Header like File Explorer
        var header = Row(_all = new CheckBox { VerticalAlignment = VerticalAlignment.Center }, L.P("Name", "Name"), L.P("Date modified", "Date modified"), L.P("Type", "Type"), L.P("Size", "Size"), L.P("Location", "Location"), bold: true);
        _all.Checked += (_, _) => { foreach (var c in _checks.Keys) c.IsChecked = true; };
        _all.Unchecked += (_, _) => { foreach (var c in _checks.Keys) c.IsChecked = false; };
        header.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Loaded += async (_, _) => await ScanAsync();
    }

    private Grid Row(UIElement first, string name, string date, string type, string size, string location, bool bold = false, string? tip = null)
    {
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1), ToolTip = tip };
        foreach (var w in new[] { 30.0, 220, 140, 120, 80 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(first);
        var i = 1;
        foreach (var t in new[] { name, date, type, size, location })
        {
            var tb = new TextBlock { Text = t, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            if (i == 4) tb.TextAlignment = TextAlignment.Right;
            if (i == 5) tb.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetColumn(tb, i++);
            g.Children.Add(tb);
        }
        return g;
    }

    private async Task ScanAsync()
    {
        _scan.IsEnabled = _delete.IsEnabled = false;
        _rows.Children.Clear();
        _checks.Clear();
        _status.Text = L.P("Sinusuri...", "Scanning...");
        List<Orphan> found;
        try { found = await Task.Run(OrphanScan.Run); }
        catch (Exception ex) { _status.Text = ex.Message; _scan.IsEnabled = true; return; }
        var admin = Admin.IsAdmin();
        foreach (var o in found.OrderBy(o => o.Kind).ThenBy(o => o.Name))
        {
            var locked = o.NeedsAdmin && !admin;
            var cb = new CheckBox { IsChecked = !locked, IsEnabled = !locked, VerticalAlignment = VerticalAlignment.Center };
            cb.Checked += (_, _) => Update();
            cb.Unchecked += (_, _) => Update();
            var type = o.Kind switch
            {
                OrphanKind.Shortcut => L.P("Shortcut", "Shortcut"),
                OrphanKind.Registry => L.P("Registry entry", "Registry entry"),
                _ => L.P("File folder", "File folder"),
            };
            var size = o.Kind == OrphanKind.Registry ? "" : o.Bytes < 1024 * 1024 ? $"{Math.Max(1, (o.Bytes + 1023) / 1024):N0} KB" : AppMover.Gb(o.Bytes);
            var row = Row(cb, (o.Kind == OrphanKind.Shortcut ? "🔗 " : o.Kind == OrphanKind.Registry ? "🧾 " : "📁 ") + o.Name,
                o.Modified?.ToString("g") ?? "", type, size, _failed.TryGetValue(o.Location, out var why) ? "⚠ " + why : o.Location,
                tip: o.Location + "\n" + o.Why + (locked ? L.P("\nKailangan ng Run as Admin.", "\nNeeds Run as Admin.") : ""));
            if (_failed.ContainsKey(o.Location)) { row.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x4D, 0x6D)); cb.IsChecked = false; }
            if (locked) row.Opacity = 0.5;
            _checks[cb] = o;
            _rows.Children.Add(row);
        }
        if (found.Count == 0)
            _rows.Children.Add(new TextBlock { Text = L.P("Walang natira. Malinis na!", "Nothing left over. All clean!"), Margin = new Thickness(30, 10, 0, 0) }.WithMuted());
        _scan.IsEnabled = true;
        Update();
        if (found.Any(o => o.NeedsAdmin) && !admin)
            _status.Text += L.P("  ·  Ang iba ay kailangan ng Run as Admin.", "  ·  Some need Run as Admin.");
    }

    private void Update()
    {
        var n = _checks.Count(kv => kv.Key.IsChecked == true);
        _delete.IsEnabled = n > 0;
        _status.Text = L.P($"{_checks.Count} ang nakita, {n} ang napili. I-hover ang bawat isa para makita kung bakit.", $"{_checks.Count} found, {n} selected. Hover each one to see why.");
    }

    private async Task DeleteAsync()
    {
        var sel = _checks.Where(kv => kv.Key.IsChecked == true).Select(kv => kv.Value).ToList();
        if (sel.Count == 0) return;
        var list = string.Join("\n", sel.Take(12).Select(o => "• " + o.Name + "  (" + o.Location + ")")) + (sel.Count > 12 ? $"\n... +{sel.Count - 12}" : "");
        if (MessageBox.Show(this, L.P($"Tuluyang buburahin ang {sel.Count}:\n{list}\n\nHINDI na ito maibabalik. Ituloy?", $"Permanently delete {sel.Count}:\n{list}\n\nThis CAN'T be undone. Continue?"),
                "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _scan.IsEnabled = _delete.IsEnabled = false;
        var errors = await Task.Run(() => OrphanScan.Delete(sel));
        _failed = errors;
        AppPicker.Forget();
        // Taskbar pins refresh when Explorer restarts.
        if (sel.Any(o => o.Location.StartsWith(ShortcutCheck.TaskbarDir, StringComparison.OrdinalIgnoreCase)))
            await Repair.RebuildIconCacheAsync(new Progress<string>());
        await ScanAsync();
        _status.Text = errors.Count == 0
            ? L.P($"Nabura ang {sel.Count}. Kung may blangkong icon pa sa taskbar: right-click > Unpin from taskbar.", $"Deleted {sel.Count}. If a blank taskbar icon is still there: right-click > Unpin from taskbar.")
            : L.P($"{errors.Count} ang hindi nabura. Nakapula sila sa listahan at nakasulat kung bakit at ano ang gagawin.", $"{errors.Count} couldn't be deleted. They're marked red in the list with why and what to do.");
    }
}
