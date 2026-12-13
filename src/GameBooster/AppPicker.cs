using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

/// <summary>
/// "Pick an app" window: every installed app and game (Steam included) with its icon and a search box,
/// so nobody has to dig through folders. "Browse..." is still there for anything not listed.
/// </summary>
public sealed class AppPicker : Window
{
    public enum Mode { App, Folder, Uninstall }

    private static Task<List<InstalledApp>>? _cache;
    private readonly Mode _mode;
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly TextBlock _status;
    private List<InstalledApp> _all = new();

    public InstalledApp? Picked { get; private set; }
    /// <summary>True when the user chose to browse by hand instead.</summary>
    public bool Browse { get; private set; }

    public static void Forget() => _cache = null;

    public AppPicker(Window owner, string title, Mode mode)
    {
        _mode = mode;
        Owner = owner.IsVisible ? owner : null;
        Title = title;
        Width = 560; Height = 600;
        MinWidth = 420; MinHeight = 400;
        WindowStartupLocation = Owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        Icon = owner.Icon;
        Topmost = Owner is null; // opened from the tray or edge panel: keep it in front

        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock
        {
            Text = mode == Mode.Folder
                ? L.P("Mga laro at app na nasa C:. Piliin ang ililipat.", "Games and apps on C:. Pick the one to move.")
                : mode == Mode.Uninstall
                ? L.P("Piliin ang app o laro na tuluyang buburahin (uninstall + mga natirang file).", "Pick the app or game to fully delete (uninstall + leftover files).")
                : L.P("Lahat ng naka-install na app at laro, pati Steam. I-type ang pangalan para hanapin.", "Every installed app and game, Steam included. Type a name to search."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
        }.WithMuted());
        _search = new TextBox { FontSize = 14 };
        _search.TextChanged += (_, _) => Filter();
        header.Children.Add(_search);
        root.Children.Add(header);

        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var browse = new Button { Style = (Style)FindResource("Btn"), Content = mode != Mode.App ? L.P("Pumili ng ibang folder...", "Pick another folder...") : L.P("Hanapin ang .exe...", "Browse for .exe...") };
        browse.Click += (_, _) => { Browse = true; DialogResult = true; };
        DockPanel.SetDock(browse, Dock.Left);
        footer.Children.Add(browse);
        var refresh = new Button { Style = (Style)FindResource("Btn"), Content = "⟳", ToolTip = L.P("Hanapin ulit", "Search again") };
        refresh.Click += async (_, _) => { Forget(); await LoadAsync(); };
        DockPanel.SetDock(refresh, Dock.Left);
        footer.Children.Add(refresh);
        var pick = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Piliin", "Choose"), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        pick.Click += (_, _) => Choose();
        footer.Children.Add(pick);
        root.Children.Add(footer);

        _status = new TextBlock { Margin = new Thickness(0, 8, 0, 0) }.WithMuted();
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        _list = new ListBox
        {
            Margin = new Thickness(0, 10, 0, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        _list.MouseDoubleClick += (_, _) => Choose();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Choose(); };
        root.Children.Add(_list);

        Content = root;
        Loaded += async (_, _) => { _search.Focus(); await LoadAsync(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _search.IsKeyboardFocused && _list.Items.Count > 0) { _list.SelectedIndex = 0; ((ListBoxItem)_list.ItemContainerGenerator.ContainerFromIndex(0))?.Focus(); e.Handled = true; }
        };
        UiText.Translate(this);
    }

    private async Task LoadAsync()
    {
        _status.Text = L.P("Hinahanap ang mga app at laro...", "Finding apps and games...");
        _cache ??= Task.Run(AppCatalog.Find);
        try { _all = await _cache; }
        catch { _all = new(); _cache = null; }
        if (_mode == Mode.Folder)
            _all = _all.Where(a => a.Folder is not null && a.Folder.StartsWith("C:", StringComparison.OrdinalIgnoreCase)
                                   && !AppMover.IsLink(a.Folder)
                                   && MoveRules.WhyNot(a.Folder, Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) is null).ToList();
        else if (_mode == Mode.Uninstall)
            _all = _all.Where(a => a.Uninstall is not null || a.SteamAppId is not null || a.Folder is not null).ToList();
        else
            _all = _all.Where(a => a.Exe is not null).ToList();
        Filter();
    }

    private void Filter()
    {
        var q = _search.Text.Trim();
        var shown = string.IsNullOrEmpty(q) ? _all : _all.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.Items.Clear();
        foreach (var a in shown) _list.Items.Add(Row(a));
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _status.Text = L.P($"{shown.Count} na nakita", $"{shown.Count} found");
    }

    private ListBoxItem Row(InstalledApp a)
    {
        var icon = a.Exe is not null ? IconHelper.Get(a.Exe) : null;
        var grid = new DockPanel { Margin = new Thickness(2) };
        var pic = icon is not null
            ? (FrameworkElement)new Image { Source = icon, Width = 28, Height = 28 }
            : new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Background = EdgeColors.Gradient(EdgeColors.For(new QuickApp { Name = a.Name }, Math.Abs(a.Name.GetHashCode()))),
                Child = new TextBlock { Text = a.Name[..1].ToUpperInvariant(), Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        pic.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(pic, Dock.Left);
        grid.Children.Add(pic);

        var badge = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(a.Source == AppCatalog.SteamSource ? Color.FromRgb(0x1B, 0x6B, 0xA8) : Color.FromArgb(0x60, 0x80, 0x80, 0x90)),
            Child = new TextBlock
            {
                Text = a.Source switch { AppCatalog.SteamSource => "Steam", AppCatalog.StartSource => L.P("Start menu", "Start menu"), _ => L.P("Naka-install", "Installed") },
                Foreground = Brushes.White, FontSize = 11,
            },
        };
        DockPanel.SetDock(badge, Dock.Right);
        grid.Children.Add(badge);

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = a.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = (_mode == Mode.App ? a.Exe : a.Folder ?? a.Exe) ?? "", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }.WithMuted());
        grid.Children.Add(text);
        return new ListBoxItem { Content = grid, Tag = a, Padding = new Thickness(6, 5, 6, 5) };
    }

    private void Choose()
    {
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not InstalledApp a) return;
        Picked = a;
        DialogResult = true;
    }
}

internal static class TextBlockExt
{
    public static TextBlock WithMuted(this TextBlock t)
    {
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }
}
